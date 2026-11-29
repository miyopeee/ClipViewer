using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClipViewer
{
    /// <summary>
    /// 画像PDF（1ページ＝1画像の単純構造。スキャン本・自炊PDF・画像を並べただけのPDF）から
    /// 各ページの画像を取り出す（F59, v0.8.21）。
    ///
    /// 方針:
    /// - 外部ライブラリを使わず、必要最小限の PDF 構文解析だけを自前で持つ
    ///   （xref 表 / xref ストリーム / オブジェクトストリーム / 増分更新 / xref 破損時の全走査復旧）
    /// - ページの並びはページツリー（/Pages の /Kids）の順＝PDFの読み順
    /// - 各ページで実際に描画される画像（コンテンツストリームの <c>/名前 Do</c>）のうち最大のものを採用。
    ///   Form XObject に包まれた画像も辿る。画像の無いページ（文字だけのページ等）は飛ばす
    /// - 画像以外の要素（文字・図形・注釈・ページ回転・切り抜き）は関知しない
    /// - 開く時点ではページの一覧（どのオブジェクトがそのページの画像か）を作るだけで、
    ///   画像データには触れない。実体化は <see cref="ExtractTo"/> で1ページずつ（遅延展開）
    ///
    /// 画像の取り出し方:
    /// - DCTDecode（JPEG）… ストリームの中身をそのまま .jpg として書き出す（再圧縮なし＝無劣化）
    /// - 生ピクセル（Flate/LZW/RunLength/ASCII系/無圧縮）… 色空間を解釈して .png に書き出す
    ///   （DeviceGray / RGB / CMYK / ICCBased / Indexed / Separation、1/2/4/8/16bit、ImageMask）
    /// - CCITTFaxDecode（白黒2値のスキャン）… 最小限の TIFF に包んで WIC に復号させ .png に書き出す
    /// - JPXDecode（JPEG 2000）/ JBIG2Decode … 復号器が無いため未対応（NotSupportedException）
    /// - 暗号化（パスワード保護）された PDF は開かない（NotSupportedException）
    ///
    /// スレッド: 公開メソッドは内部ロックで直列化されるので、UI/背景どちらから呼んでもよい。
    /// </summary>
    internal sealed class PdfImageSource : IDisposable
    {
        /// <summary>1ページ分の画像。</summary>
        public sealed class PageImage
        {
            /// <summary>PDF 上のページ番号（1始まり）。画像の無いページを飛ばすので連番とは限らない。</summary>
            public int    PageNumber { get; internal set; }
            /// <summary>書き出すときのファイル名（例: p0001.jpg）。閲覧位置履歴の照合キーにもなる。</summary>
            public string FileName   { get; internal set; }
            internal PdfStream Image;
        }

        public IReadOnlyList<PageImage>   Pages     => _pages;
        public EpubReader.PageDirection   Direction { get; private set; } = EpubReader.PageDirection.Unspecified;

        private readonly object _sync = new object();
        private string     _path;       // 開いたファイル（ReleaseFile 後の一時的な開き直し用。v0.8.27）
        private bool       _released;   // ReleaseFile 済み（Dispose とは別。解析結果は保持している）
        private FileStream _fs;
        private ByteReader _br;
        private Parser     _p;
        private readonly Dictionary<int, XEntry>  _xref   = new Dictionary<int, XEntry>();
        private readonly Dictionary<int, object>  _cache  = new Dictionary<int, object>();
        private readonly Dictionary<int, ObjStm>  _objStm = new Dictionary<int, ObjStm>();
        private Dictionary<string, object>        _trailer;
        private bool _rebuilt;
        private readonly List<PageImage> _pages = new List<PageImage>();

        private PdfImageSource() { }

        /// <summary>
        /// PDF を開いてページ一覧を作る。画像データはまだ読まない。
        /// PDF でない・構造が読めない → FileFormatException、暗号化 → NotSupportedException。
        /// </summary>
        public static PdfImageSource Open(string path)
        {
            var src = new PdfImageSource();
            try
            {
                src._path = path;
                src.AttachFile();
                src.Initialize();
                return src;
            }
            catch
            {
                src.Dispose();
                throw;
            }
        }

        /// <summary>
        /// 読み取り専用で開く。読み取り中も他のアプリから「名前変更・移動・削除」はできるよう
        /// FileShare.Delete を付ける（中身の書き換えは許さない。v0.8.27）。
        /// </summary>
        internal static FileStream OpenShared(string path)
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        }

        private void AttachFile()
        {
            _fs = OpenShared(_path);
            _br = new ByteReader(_fs);
            _p  = new Parser(_br);
        }

        private void DetachFile()
        {
            try { _fs?.Dispose(); } catch { }
            _fs = null;
            _br = null;
            _p  = null;
        }

        /// <summary>
        /// ファイルを閉じてロックを外す。ページ一覧・解析結果は保持し、以後の <see cref="ExtractTo"/> は
        /// その都度ファイルを一瞬開き直して取り出す（全ページ展開済みの後に呼ぶ想定。v0.8.27）。
        /// 同じファイルのままかの確認は呼び出し側の責任。
        /// </summary>
        public void ReleaseFile()
        {
            lock (_sync)
            {
                if (_fs == null) return;
                DetachFile();
                _released = true;
            }
        }

        public void Dispose()
        {
            lock (_sync)
            {
                DetachFile();
                _released = false;
            }
        }

        /// <summary>
        /// 指定ページの画像を destPath へ書き出す（DCT は .jpg そのまま、それ以外は .png）。
        /// 未対応の圧縮形式 → NotSupportedException、画像データが壊れている → FileFormatException。
        /// </summary>
        public void ExtractTo(PageImage page, string destPath)
        {
            lock (_sync)
            {
                if (_fs == null && !_released) throw new ObjectDisposedException(nameof(PdfImageSource));
                bool reopened = false;
                try
                {
                    if (_fs == null) { AttachFile(); reopened = true; }  // ReleaseFile 後: 一瞬だけ開き直す
                    WriteImage(page.Image, destPath);
                }
                catch (Exception ex) when (!(ex is IOException || ex is NotSupportedException
                                           || ex is ObjectDisposedException || ex is OutOfMemoryException
                                           || ex is UnauthorizedAccessException))
                {
                    // 想定外の例外（壊れたデータでの範囲外アクセス等）は「何度読んでも失敗する」ものとして
                    // FileFormatException に揃える（読み込み側が壊れ扱いにし、無限再試行しない）
                    throw new FileFormatException("PDF 内の画像を読み取れません: " + ex.Message, ex);
                }
                finally
                {
                    if (reopened) DetachFile();
                }
            }
        }

        // =========================================================
        // 初期化（xref → ルート → ページツリー）
        // =========================================================

        private void Initialize()
        {
            // ヘッダ確認（先頭 1024 バイト以内に %PDF- があればよい。前置きゴミのある PDF もある）
            byte[] head = _br.ReadBytes(0, 1024);
            if (IndexOf(head, Encoding.ASCII.GetBytes("%PDF-"), 0, head.Length) < 0)
                throw new FileFormatException("PDF ファイルではありません");

            try { LoadXref(); }
            catch { Rebuild(); }

            var root = Resolve(Get(_trailer, "Root")) as Dictionary<string, object>;
            if (root == null && !_rebuilt)
            {
                Rebuild();
                root = Resolve(Get(_trailer, "Root")) as Dictionary<string, object>;
            }
            if (root == null) throw new FileFormatException("PDF の構造を読み取れません");

            if (Get(_trailer, "Encrypt") != null)
                throw new NotSupportedException("暗号化（パスワード保護）された PDF は未対応です");

            // 綴じ方向（/ViewerPreferences /Direction /R2L は右綴じ）。明示があるときだけ採用する
            if (Resolve(Get(root, "ViewerPreferences")) is Dictionary<string, object> vp
                && Resolve(Get(vp, "Direction")) is PdfName dir)
            {
                if (dir.V == "R2L")      Direction = EpubReader.PageDirection.RightToLeft;
                else if (dir.V == "L2R") Direction = EpubReader.PageDirection.LeftToRight;
            }

            var leaves = new List<KeyValuePair<Dictionary<string, object>, Dictionary<string, object>>>();
            CollectPages(Get(root, "Pages"), null, leaves, new HashSet<int>(), 0);
            if (leaves.Count == 0 && !_rebuilt)
            {
                Rebuild();
                root = Resolve(Get(_trailer, "Root")) as Dictionary<string, object>;
                if (root != null) CollectPages(Get(root, "Pages"), null, leaves, new HashSet<int>(), 0);
            }

            int digits = Math.Max(4, leaves.Count.ToString(CultureInfo.InvariantCulture).Length);
            string fmt = "p{0:D" + digits + "}{1}";
            for (int i = 0; i < leaves.Count; i++)
            {
                PdfStream img;
                try { img = FindPageImage(leaves[i].Key, leaves[i].Value); }
                catch { img = null; }  // 1ページの解析失敗で本全体を落とさない
                if (img == null) continue;

                string ext = (TerminalImageFilter(img) == "DCTDecode") ? ".jpg" : ".png";
                _pages.Add(new PageImage
                {
                    PageNumber = i + 1,
                    FileName   = string.Format(CultureInfo.InvariantCulture, fmt, i + 1, ext),
                    Image      = img,
                });
            }
        }

        private void CollectPages(object node, Dictionary<string, object> inheritedRes,
            List<KeyValuePair<Dictionary<string, object>, Dictionary<string, object>>> output,
            HashSet<int> visited, int depth)
        {
            if (depth > 64) return;
            if (node is PdfRef r && !visited.Add(r.Num)) return;  // 循環参照ガード
            var d = Resolve(node) as Dictionary<string, object>;
            if (d == null) return;

            var res = Resolve(Get(d, "Resources")) as Dictionary<string, object> ?? inheritedRes;
            string type = (Resolve(Get(d, "Type")) as PdfName)?.V;
            var kids = Resolve(Get(d, "Kids")) as List<object>;

            if (kids != null && type != "Page")
            {
                foreach (object kid in kids)
                    CollectPages(kid, res, output, visited, depth + 1);
            }
            else
            {
                output.Add(new KeyValuePair<Dictionary<string, object>, Dictionary<string, object>>(d, res));
            }
        }

        // =========================================================
        // ページの画像を決める
        // =========================================================

        private static readonly Regex _doOperator =
            new Regex(@"/([^\s/\[\]()<>{}%]+)\s+Do(?![^\s/\[\]()<>{}%])", RegexOptions.Compiled);

        /// <summary>
        /// ページで描画される画像のうち最大のもの。コンテンツストリームの Do 命令から辿る
        /// （リソース辞書には使われない画像が並んでいることがある＝全ページ共通リソースの PDF など）。
        /// Do が読み取れない場合はリソース辞書の画像から選ぶ。
        /// </summary>
        private PdfStream FindPageImage(Dictionary<string, object> page, Dictionary<string, object> res)
        {
            var found = new List<PdfStream>();
            byte[] content = ReadContents(Get(page, "Contents"));
            CollectDrawnImages(content, res, found, new HashSet<int>(), 0);

            // コンテンツを読めなかったときだけリソース辞書から推測する。
            // 読めて Do が無い＝画像を描かないページ（文字だけ等）。継承された共通リソースから
            // 拾うと、無関係な画像のページが紛れ込む
            if (content == null)
                CollectResourceImages(res, found, new HashSet<int>(), 0);

            PdfStream best = null;
            long bestArea = -1;
            foreach (var s in found)
            {
                long area = (long)ToInt(Resolve(Get(s.Dict, "Width")), 0) * ToInt(Resolve(Get(s.Dict, "Height")), 0);
                if (area > bestArea) { best = s; bestArea = area; }
            }
            return best;
        }

        private void CollectDrawnImages(byte[] content, Dictionary<string, object> res,
            List<PdfStream> found, HashSet<int> visitedForms, int depth)
        {
            if (content == null || content.Length == 0 || depth > 8) return;
            var xobjs = Resolve(Get(res, "XObject")) as Dictionary<string, object>;
            if (xobjs == null) return;

            string text = Encoding.GetEncoding(28591).GetString(content);  // Latin1（バイト値を保つ）
            foreach (Match m in _doOperator.Matches(text))
            {
                string name = DecodeName(m.Groups[1].Value);
                var xo = Resolve(Get(xobjs, name)) as PdfStream;
                if (xo == null) continue;
                string sub = (Resolve(Get(xo.Dict, "Subtype")) as PdfName)?.V;
                if (sub == "Image")
                {
                    if (!found.Contains(xo)) found.Add(xo);
                }
                else if (sub == "Form" && visitedForms.Add(xo.ObjNum))
                {
                    var formRes = Resolve(Get(xo.Dict, "Resources")) as Dictionary<string, object> ?? res;
                    byte[] formContent;
                    try { formContent = DecodeAll(xo); } catch { continue; }
                    CollectDrawnImages(formContent, formRes, found, visitedForms, depth + 1);
                }
            }
        }

        private void CollectResourceImages(Dictionary<string, object> res, List<PdfStream> found,
            HashSet<int> visitedForms, int depth)
        {
            if (depth > 8) return;
            var xobjs = Resolve(Get(res, "XObject")) as Dictionary<string, object>;
            if (xobjs == null) return;
            foreach (var kv in xobjs)
            {
                var xo = Resolve(kv.Value) as PdfStream;
                if (xo == null) continue;
                string sub = (Resolve(Get(xo.Dict, "Subtype")) as PdfName)?.V;
                if (sub == "Image") { if (!found.Contains(xo)) found.Add(xo); }
                else if (sub == "Form" && visitedForms.Add(xo.ObjNum))
                    CollectResourceImages(Resolve(Get(xo.Dict, "Resources")) as Dictionary<string, object>,
                        found, visitedForms, depth + 1);
            }
        }

        private byte[] ReadContents(object contents)
        {
            contents = Resolve(contents);
            if (contents is PdfStream s)
            {
                try { return DecodeAll(s); } catch { return null; }
            }
            if (contents is List<object> arr)
            {
                var ms = new MemoryStream();
                foreach (object o in arr)
                {
                    if (!(Resolve(o) is PdfStream part)) continue;
                    try
                    {
                        byte[] b = DecodeAll(part);
                        ms.Write(b, 0, b.Length);
                        ms.WriteByte((byte)'\n');  // ストリームの継ぎ目でトークンがくっつかないように
                    }
                    catch { }
                }
                return ms.ToArray();
            }
            return null;
        }

        private static string DecodeName(string raw)
        {
            if (raw.IndexOf('#') < 0) return raw;
            var sb = new StringBuilder();
            for (int i = 0; i < raw.Length; i++)
            {
                if (raw[i] == '#' && i + 2 < raw.Length
                    && int.TryParse(raw.Substring(i + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int v))
                {
                    sb.Append((char)v);
                    i += 2;
                }
                else sb.Append(raw[i]);
            }
            return sb.ToString();
        }

        // =========================================================
        // 画像の書き出し
        // =========================================================

        private void WriteImage(PdfStream img, string destPath)
        {
            var d = img.Dict;
            byte[] data = DecodeStream(img, out string terminal, out var termParms);

            switch (terminal)
            {
                case "DCTDecode":
                    // JPEG はそのまま（再圧縮しない＝無劣化）
                    File.WriteAllBytes(destPath, data);
                    return;
                case "JPXDecode":
                    throw new NotSupportedException("JPEG 2000 形式の画像は未対応です");
                case "JBIG2Decode":
                    throw new NotSupportedException("JBIG2 形式の画像は未対応です");
                case null:
                case "CCITTFaxDecode":
                    break;
                default:
                    throw new NotSupportedException("未対応の画像圧縮形式です: " + terminal);
            }

            int w   = ToInt(Resolve(Get(d, "Width")), 0);
            int h   = ToInt(Resolve(Get(d, "Height")), 0);
            if (w <= 0 || h <= 0) throw new FileFormatException("画像サイズが不正です");
            bool isMask = Resolve(Get(d, "ImageMask")) is bool im && im;
            var decode = Resolve(Get(d, "Decode")) as List<object>;
            bool decodeInverted = decode != null && decode.Count >= 2
                && ToDouble(Resolve(decode[0]), 0) > ToDouble(Resolve(decode[1]), 1);

            BitmapSource bmp;
            if (terminal == "CCITTFaxDecode")
            {
                bmp = DecodeCcitt(data, termParms, w, h, decodeInverted);
            }
            else
            {
                int bpc = isMask ? 1 : ToInt(Resolve(Get(d, "BitsPerComponent")), 8);
                var cs  = isMask ? ColorSpace.GrayCs : ResolveColorSpace(Get(d, "ColorSpace"), 0);
                bmp = BuildRawImage(data, w, h, bpc, cs, decodeInverted);
            }

            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var fs = new FileStream(destPath, FileMode.Create, FileAccess.Write))
                enc.Save(fs);
        }

        /// <summary>画像ストリームの最終段（画像形式そのもの）の圧縮名。生ピクセルなら null。</summary>
        private string TerminalImageFilter(PdfStream s)
        {
            foreach (string f in FilterNames(s))
                if (IsImageFilter(f)) return f;
            return null;
        }

        private static bool IsImageFilter(string f)
            => f == "DCTDecode" || f == "JPXDecode" || f == "CCITTFaxDecode" || f == "JBIG2Decode";

        private List<string> FilterNames(PdfStream s)
        {
            var names = new List<string>();
            object f = Resolve(Get(s.Dict, "Filter"));
            if (f is PdfName n) names.Add(NormalizeFilter(n.V));
            else if (f is List<object> arr)
                foreach (object o in arr)
                    if (Resolve(o) is PdfName an) names.Add(NormalizeFilter(an.V));
            return names;
        }

        private static string NormalizeFilter(string f)
        {
            switch (f)
            {
                case "AHx": return "ASCIIHexDecode";
                case "A85": return "ASCII85Decode";
                case "LZW": return "LZWDecode";
                case "Fl":  return "FlateDecode";
                case "RL":  return "RunLengthDecode";
                case "CCF": return "CCITTFaxDecode";
                case "DCT": return "DCTDecode";
                default:    return f;
            }
        }

        // ---------------------------------------------------------
        // 色空間
        // ---------------------------------------------------------

        private enum CsKind { Gray, Rgb, Cmyk, Indexed, Separation }

        private sealed class ColorSpace
        {
            public CsKind     Kind;
            public int        Components = 1;
            public ColorSpace Base;      // Indexed の基底
            public int        HiVal;     // Indexed の最大インデックス
            public byte[]     Lookup;    // Indexed のパレット（基底の成分を並べたもの）

            public static readonly ColorSpace GrayCs = new ColorSpace { Kind = CsKind.Gray, Components = 1 };
            public static readonly ColorSpace RgbCs  = new ColorSpace { Kind = CsKind.Rgb,  Components = 3 };
            public static readonly ColorSpace CmykCs = new ColorSpace { Kind = CsKind.Cmyk, Components = 4 };
        }

        private ColorSpace ResolveColorSpace(object o, int depth)
        {
            o = Resolve(o);
            if (depth > 4) return ColorSpace.GrayCs;

            if (o is PdfName n)
            {
                switch (n.V)
                {
                    case "DeviceGray": case "G": case "CalGray": return ColorSpace.GrayCs;
                    case "DeviceRGB":  case "RGB": case "CalRGB": case "Lab": return ColorSpace.RgbCs;
                    case "DeviceCMYK": case "CMYK": return ColorSpace.CmykCs;
                    default: return ColorSpace.GrayCs;  // 名前付き色空間（リソース参照）は単純化して灰色扱い
                }
            }
            if (o is List<object> arr && arr.Count > 0 && Resolve(arr[0]) is PdfName head)
            {
                switch (head.V)
                {
                    case "ICCBased":
                    {
                        var iccStm = arr.Count > 1 ? Resolve(arr[1]) as PdfStream : null;
                        int nComp = iccStm != null ? ToInt(Resolve(Get(iccStm.Dict, "N")), 3) : 3;
                        return nComp == 1 ? ColorSpace.GrayCs : nComp == 4 ? ColorSpace.CmykCs : ColorSpace.RgbCs;
                    }
                    case "Indexed": case "I":
                    {
                        if (arr.Count < 4) return ColorSpace.GrayCs;
                        var baseCs = ResolveColorSpace(arr[1], depth + 1);
                        int hival  = ToInt(Resolve(arr[2]), 255);
                        object lk  = Resolve(arr[3]);
                        byte[] lookup = lk is PdfString ps ? ps.Bytes
                                      : lk is PdfStream lst ? DecodeAll(lst)
                                      : new byte[0];
                        return new ColorSpace { Kind = CsKind.Indexed, Components = 1, Base = baseCs, HiVal = hival, Lookup = lookup };
                    }
                    case "Separation":
                        return new ColorSpace { Kind = CsKind.Separation, Components = 1 };
                    case "CalGray": return ColorSpace.GrayCs;
                    case "CalRGB": case "Lab": return ColorSpace.RgbCs;
                    case "DeviceN":
                        throw new NotSupportedException("DeviceN 色空間の画像は未対応です");
                }
            }
            return ColorSpace.GrayCs;
        }

        // ---------------------------------------------------------
        // 生ピクセル → BitmapSource
        // ---------------------------------------------------------

        private static BitmapSource BuildRawImage(byte[] data, int w, int h, int bpc, ColorSpace cs, bool inverted)
        {
            if (bpc != 1 && bpc != 2 && bpc != 4 && bpc != 8 && bpc != 16)
                throw new FileFormatException("未対応のビット深度です: " + bpc);

            int comps    = cs.Components;
            int rowBytes = (int)(((long)w * comps * bpc + 7) / 8);
            long need    = (long)rowBytes * h;
            if (need > int.MaxValue) throw new FileFormatException("画像が大きすぎます");
            if (data.Length < need)
            {
                // 途中で切れているデータは足りない分を 0 で埋めて表示できるところまで見せる
                var padded = new byte[need];
                Buffer.BlockCopy(data, 0, padded, 0, data.Length);
                data = padded;
            }

            // 2値の灰色（白黒スキャン）は 1bit のまま PNG にする（容量・速度とも有利）
            // PDF の DeviceGray は 0=黒・1=白で、WPF の BlackWhite と同じ向き
            if (bpc == 1 && (cs.Kind == CsKind.Gray || cs.Kind == CsKind.Separation))
            {
                bool flip = inverted ^ (cs.Kind == CsKind.Separation);  // Separation は 1=インク（黒）
                byte[] px = new byte[need];
                Buffer.BlockCopy(data, 0, px, 0, (int)need);
                if (flip) for (int i = 0; i < px.Length; i++) px[i] = (byte)~px[i];
                return Freeze(BitmapSource.Create(w, h, 96, 96, PixelFormats.BlackWhite, null, px, rowBytes));
            }

            int maxv = (1 << Math.Min(bpc, 8)) - 1;

            if (cs.Kind == CsKind.Gray || cs.Kind == CsKind.Separation)
            {
                bool flip = inverted ^ (cs.Kind == CsKind.Separation);
                var px = new byte[(long)w * h];
                for (int y = 0; y < h; y++)
                {
                    int rowOff = y * rowBytes;
                    for (int x = 0; x < w; x++)
                    {
                        int v = Scale8(Sample(data, rowOff, x, bpc), bpc);
                        px[(long)y * w + x] = (byte)(flip ? 255 - v : v);
                    }
                }
                return Freeze(BitmapSource.Create(w, h, 96, 96, PixelFormats.Gray8, null, px, w));
            }

            int stride = w * 3;
            var bgr = new byte[(long)stride * h];

            if (cs.Kind == CsKind.Indexed)
            {
                var bs = cs.Base ?? ColorSpace.RgbCs;
                int nb = bs.Components;
                for (int y = 0; y < h; y++)
                {
                    int rowOff = y * rowBytes;
                    for (int x = 0; x < w; x++)
                    {
                        int idx = Sample(data, rowOff, x, bpc);
                        if (bpc == 16) idx >>= 8;
                        if (idx > cs.HiVal) idx = cs.HiVal;
                        int p = idx * nb;
                        int c0 = p     < cs.Lookup.Length ? cs.Lookup[p]     : 0;
                        int c1 = p + 1 < cs.Lookup.Length ? cs.Lookup[p + 1] : 0;
                        int c2 = p + 2 < cs.Lookup.Length ? cs.Lookup[p + 2] : 0;
                        int c3 = p + 3 < cs.Lookup.Length ? cs.Lookup[p + 3] : 0;
                        WriteBgr(bgr, (long)y * stride + x * 3, bs.Kind, c0, c1, c2, c3);
                    }
                }
            }
            else
            {
                for (int y = 0; y < h; y++)
                {
                    int rowOff = y * rowBytes;
                    for (int x = 0; x < w; x++)
                    {
                        int b0 = x * comps;
                        int c0 = Scale8(Sample(data, rowOff, b0, bpc), bpc);
                        int c1 = Scale8(Sample(data, rowOff, b0 + 1, bpc), bpc);
                        int c2 = Scale8(Sample(data, rowOff, b0 + 2, bpc), bpc);
                        int c3 = comps >= 4 ? Scale8(Sample(data, rowOff, b0 + 3, bpc), bpc) : 0;
                        if (inverted) { c0 = 255 - c0; c1 = 255 - c1; c2 = 255 - c2; c3 = 255 - c3; }
                        WriteBgr(bgr, (long)y * stride + x * 3, cs.Kind, c0, c1, c2, c3);
                    }
                }
            }
            return Freeze(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr24, null, bgr, stride));
        }

        private static void WriteBgr(byte[] dst, long o, CsKind kind, int c0, int c1, int c2, int c3)
        {
            int r, g, b;
            switch (kind)
            {
                case CsKind.Gray:
                case CsKind.Separation:
                    r = g = b = (kind == CsKind.Separation) ? 255 - c0 : c0;
                    break;
                case CsKind.Cmyk:
                    // 素朴な CMYK→RGB（ICC プロファイルは見ない）
                    r = (255 - c0) * (255 - c3) / 255;
                    g = (255 - c1) * (255 - c3) / 255;
                    b = (255 - c2) * (255 - c3) / 255;
                    break;
                default:
                    r = c0; g = c1; b = c2;
                    break;
            }
            dst[o] = (byte)b; dst[o + 1] = (byte)g; dst[o + 2] = (byte)r;
        }

        /// <summary>行頭 rowOff から数えて index 番目の成分値（bpc ビット、16bit は上位8bitを返さず原値）。</summary>
        private static int Sample(byte[] data, int rowOff, int index, int bpc)
        {
            switch (bpc)
            {
                case 8:  return data[rowOff + index];
                case 16: return data[rowOff + index * 2];  // 上位バイトだけ使う
                default:
                {
                    int bit = index * bpc;
                    int b   = data[rowOff + (bit >> 3)];
                    int sh  = 8 - bpc - (bit & 7);
                    return (b >> sh) & ((1 << bpc) - 1);
                }
            }
        }

        private static int Scale8(int v, int bpc)
        {
            switch (bpc)
            {
                case 1:  return v * 255;
                case 2:  return v * 85;
                case 4:  return v * 17;
                default: return v;  // 8 / 16（16 は Sample が上位バイトを返す）
            }
        }

        private static BitmapSource Freeze(BitmapSource b) { b.Freeze(); return b; }

        // ---------------------------------------------------------
        // CCITT G3/G4（白黒2値）: 最小限の TIFF に包んで WIC に復号させる
        // ---------------------------------------------------------

        private BitmapSource DecodeCcitt(byte[] data, Dictionary<string, object> parms, int w, int h, bool decodeInverted)
        {
            int  k        = ToInt(Resolve(Get(parms, "K")), 0);
            int  cols     = ToInt(Resolve(Get(parms, "Columns")), w > 0 ? w : 1728);
            bool blackIs1 = Resolve(Get(parms, "BlackIs1")) is bool b1 && b1;
            bool align    = Resolve(Get(parms, "EncodedByteAlign")) is bool ba && ba;

            int compression = k < 0 ? 4 : 3;  // 4=T.6(G4) / 3=T.4(G3)
            int t4Options   = (k > 0 ? 1 : 0) | (align ? 4 : 0);

            var entries = new List<int[]>  // {tag, type(3=SHORT,4=LONG), value}
            {
                new[] { 256, 4, cols },
                new[] { 257, 4, h },
                new[] { 258, 3, 1 },
                new[] { 259, 3, compression },
                new[] { 262, 3, 0 },          // WhiteIsZero（CCITT の慣例。白黒の意味は符号語側が持つ）
                new[] { 273, 4, 0 },          // StripOffsets（後で埋める）
                new[] { 277, 3, 1 },
                new[] { 278, 4, h },
                new[] { 279, 4, data.Length },
            };
            if (compression == 3) entries.Add(new[] { 292, 4, t4Options });
            else                  entries.Add(new[] { 293, 4, 0 });

            int ifdSize    = 2 + entries.Count * 12 + 4;
            int dataOffset = 8 + ifdSize;
            entries[5][2]  = dataOffset;

            var ms = new MemoryStream();
            var bw = new BinaryWriter(ms);
            bw.Write((byte)'I'); bw.Write((byte)'I'); bw.Write((ushort)42); bw.Write(8u);
            bw.Write((ushort)entries.Count);
            foreach (var e in entries)
            {
                bw.Write((ushort)e[0]);
                bw.Write((ushort)e[1]);
                bw.Write(1u);
                if (e[1] == 3) { bw.Write((ushort)e[2]); bw.Write((ushort)0); }
                else bw.Write((uint)e[2]);
            }
            bw.Write(0u);
            bw.Write(data);
            bw.Flush();
            ms.Position = 0;

            BitmapSource frame;
            try
            {
                var dec = new TiffBitmapDecoder(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                frame = dec.Frames[0];
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException))
            {
                throw new FileFormatException("CCITT 画像を復号できません: " + ex.Message);
            }

            // WIC は PhotometricInterpretation=WhiteIsZero を見ずに、復号した生ビット（黒の符号＝1）を
            // そのまま BlackWhite（1＝白）として返す＝白黒が逆になる（v0.8.21 実測）。まずこれを戻す。
            // PDF ではさらに BlackIs1 と Decode [1 0] で白黒が反転し得る
            bool invert = !(blackIs1 ^ decodeInverted);
            var bwFrame = frame.Format == PixelFormats.BlackWhite
                ? frame
                : new FormatConvertedBitmap(frame, PixelFormats.BlackWhite, null, 0);
            if (!invert) return Freeze(bwFrame);

            int stride = (bwFrame.PixelWidth + 7) / 8;
            var px = new byte[(long)stride * bwFrame.PixelHeight];
            bwFrame.CopyPixels(px, stride, 0);
            for (int i = 0; i < px.Length; i++) px[i] = (byte)~px[i];
            return Freeze(BitmapSource.Create(bwFrame.PixelWidth, bwFrame.PixelHeight, 96, 96,
                PixelFormats.BlackWhite, null, px, stride));
        }

        // =========================================================
        // ストリームの復号
        // =========================================================

        /// <summary>全段の圧縮を解いたデータ（コンテンツストリーム・パレット等、画像以外に使う）。</summary>
        private byte[] DecodeAll(PdfStream s)
        {
            byte[] data = DecodeStream(s, out string terminal, out _);
            if (terminal != null) throw new NotSupportedException(terminal);
            return data;
        }

        /// <summary>
        /// ストリームの圧縮を順に解く。画像形式そのものの段（DCT/JPX/CCITT/JBIG2）に来たら
        /// そこで止め、その名前と DecodeParms を返す。
        /// </summary>
        private byte[] DecodeStream(PdfStream s, out string terminal, out Dictionary<string, object> terminalParms)
        {
            terminal = null;
            terminalParms = null;
            byte[] data = ReadRaw(s);

            var names = FilterNames(s);
            object parmsObj = Resolve(Get(s.Dict, "DecodeParms")) ?? Resolve(Get(s.Dict, "DP"));
            for (int i = 0; i < names.Count; i++)
            {
                // DecodeParms は Filter と同じ並びの配列が正式。配列でなく辞書1つだけの雑な PDF もあるので、
                // その場合は全段に同じ辞書を渡す（各段は自分に関係するキーしか見ないので害がない）
                Dictionary<string, object> parms = null;
                if (parmsObj is List<object> pa) parms = i < pa.Count ? Resolve(pa[i]) as Dictionary<string, object> : null;
                else parms = parmsObj as Dictionary<string, object>;

                string f = names[i];
                if (IsImageFilter(f))
                {
                    terminal = f;
                    terminalParms = parms;
                    return data;
                }
                switch (f)
                {
                    case "FlateDecode":     data = ApplyPredictor(Inflate(data), parms); break;
                    case "LZWDecode":       data = ApplyPredictor(LzwDecode(data, ToInt(Resolve(Get(parms, "EarlyChange")), 1)), parms); break;
                    case "ASCIIHexDecode":  data = AsciiHexDecode(data); break;
                    case "ASCII85Decode":   data = Ascii85Decode(data); break;
                    case "RunLengthDecode": data = RunLengthDecode(data); break;
                    case "Crypt":           throw new NotSupportedException("暗号化されたストリームは未対応です");
                    default:                throw new NotSupportedException("未対応の圧縮形式です: " + f);
                }
            }
            return data;
        }

        private byte[] ReadRaw(PdfStream s)
        {
            if (s.Length < 0) FixStreamLength(s);
            if (s.Length > int.MaxValue) throw new FileFormatException("ストリームが大きすぎます");
            return _br.ReadBytes(s.Offset, (int)s.Length);
        }

        private static byte[] Inflate(byte[] data)
        {
            int start = 0;
            // zlib ヘッダ（2バイト）があれば飛ばして素の deflate として解く
            if (data.Length >= 2 && (data[0] & 0x0F) == 8 && ((data[0] << 8) | data[1]) % 31 == 0) start = 2;
            using (var input  = new MemoryStream(data, start, data.Length - start))
            using (var ds     = new DeflateStream(input, CompressionMode.Decompress))
            using (var output = new MemoryStream())
            {
                var buf = new byte[81920];
                try
                {
                    int n;
                    while ((n = ds.Read(buf, 0, buf.Length)) > 0) output.Write(buf, 0, n);
                }
                catch (InvalidDataException)
                {
                    // 末尾が壊れているストリームは、解けたところまでを使う
                    if (output.Length == 0) throw new FileFormatException("圧縮データが壊れています");
                }
                return output.ToArray();
            }
        }

        private static byte[] ApplyPredictor(byte[] data, Dictionary<string, object> parms)
        {
            if (parms == null) return data;
            int pred = ToInt(parms.TryGetValue("Predictor", out var po) ? po : null, 1);
            if (pred < 2) return data;
            int colors = Math.Max(1, ToInt(parms.TryGetValue("Colors", out var co) ? co : null, 1));
            int bpc    = Math.Max(1, ToInt(parms.TryGetValue("BitsPerComponent", out var bo) ? bo : null, 8));
            int cols   = Math.Max(1, ToInt(parms.TryGetValue("Columns", out var cl) ? cl : null, 1));
            int bpp    = Math.Max(1, (colors * bpc + 7) / 8);
            int rowLen = (colors * bpc * cols + 7) / 8;

            if (pred == 2)
            {
                // TIFF 予測子（8bit のみ対応。それ以外は実用上ほぼ無い）
                if (bpc != 8) return data;
                for (int rowStart = 0; rowStart + rowLen <= data.Length; rowStart += rowLen)
                    for (int i = bpp; i < rowLen; i++)
                        data[rowStart + i] = (byte)(data[rowStart + i] + data[rowStart + i - bpp]);
                return data;
            }

            // PNG 予測子（行ごとに先頭1バイトが種類）
            var output = new MemoryStream(data.Length);
            var prev = new byte[rowLen];
            var cur  = new byte[rowLen];
            int pos = 0;
            while (pos < data.Length)
            {
                int type = data[pos++];
                int n = Math.Min(rowLen, data.Length - pos);
                Array.Clear(cur, 0, rowLen);
                Buffer.BlockCopy(data, pos, cur, 0, n);
                pos += n;
                for (int i = 0; i < rowLen; i++)
                {
                    int left = i >= bpp ? cur[i - bpp] : 0;
                    int up   = prev[i];
                    int ul   = i >= bpp ? prev[i - bpp] : 0;
                    switch (type)
                    {
                        case 1: cur[i] = (byte)(cur[i] + left); break;
                        case 2: cur[i] = (byte)(cur[i] + up); break;
                        case 3: cur[i] = (byte)(cur[i] + ((left + up) >> 1)); break;
                        case 4:
                        {
                            int p = left + up - ul;
                            int pa = Math.Abs(p - left), pb = Math.Abs(p - up), pc = Math.Abs(p - ul);
                            int pr = (pa <= pb && pa <= pc) ? left : (pb <= pc ? up : ul);
                            cur[i] = (byte)(cur[i] + pr);
                            break;
                        }
                    }
                }
                output.Write(cur, 0, rowLen);
                var t = prev; prev = cur; cur = t;
            }
            return output.ToArray();
        }

        private static byte[] LzwDecode(byte[] data, int earlyChange)
        {
            var output = new MemoryStream();
            var table  = new List<byte[]>(4096);
            int codeLen = 9;
            void Reset()
            {
                table.Clear();
                for (int i = 0; i < 256; i++) table.Add(new[] { (byte)i });
                table.Add(null);  // 256 = Clear
                table.Add(null);  // 257 = EOD
                codeLen = 9;
            }
            Reset();

            long bitPos = 0, totalBits = (long)data.Length * 8;
            byte[] prevEntry = null;
            while (bitPos + codeLen <= totalBits)
            {
                int code = 0;
                for (int i = 0; i < codeLen; i++, bitPos++)
                    code = (code << 1) | ((data[bitPos >> 3] >> (7 - (int)(bitPos & 7))) & 1);

                if (code == 256) { Reset(); prevEntry = null; continue; }
                if (code == 257) break;

                byte[] entry;
                if (code < table.Count && table[code] != null) entry = table[code];
                else if (code == table.Count && prevEntry != null)
                {
                    entry = new byte[prevEntry.Length + 1];
                    Buffer.BlockCopy(prevEntry, 0, entry, 0, prevEntry.Length);
                    entry[prevEntry.Length] = prevEntry[0];
                }
                else break;  // 壊れた符号

                output.Write(entry, 0, entry.Length);
                if (prevEntry != null && table.Count < 4096)
                {
                    var add = new byte[prevEntry.Length + 1];
                    Buffer.BlockCopy(prevEntry, 0, add, 0, prevEntry.Length);
                    add[prevEntry.Length] = entry[0];
                    table.Add(add);
                }
                prevEntry = entry;
                if (table.Count + earlyChange >= (1 << codeLen) && codeLen < 12) codeLen++;
            }
            return output.ToArray();
        }

        private static byte[] AsciiHexDecode(byte[] data)
        {
            var output = new MemoryStream();
            int hi = -1;
            foreach (byte b in data)
            {
                if (b == '>') break;
                int v = HexVal(b);
                if (v < 0) continue;
                if (hi < 0) hi = v;
                else { output.WriteByte((byte)((hi << 4) | v)); hi = -1; }
            }
            if (hi >= 0) output.WriteByte((byte)(hi << 4));
            return output.ToArray();
        }

        private static byte[] Ascii85Decode(byte[] data)
        {
            var output = new MemoryStream();
            int count = 0;
            long acc = 0;
            int start = 0;
            if (data.Length >= 2 && data[0] == '<' && data[1] == '~') start = 2;
            for (int i = start; i < data.Length; i++)
            {
                byte b = data[i];
                if (b == '~') break;
                if (b == 'z' && count == 0) { output.Write(new byte[4], 0, 4); continue; }
                if (b < '!' || b > 'u') continue;
                acc = acc * 85 + (b - '!');
                if (++count == 5)
                {
                    output.WriteByte((byte)(acc >> 24)); output.WriteByte((byte)(acc >> 16));
                    output.WriteByte((byte)(acc >> 8));  output.WriteByte((byte)acc);
                    acc = 0; count = 0;
                }
            }
            if (count > 1)
            {
                for (int i = count; i < 5; i++) acc = acc * 85 + 84;
                for (int i = 0; i < count - 1; i++) output.WriteByte((byte)(acc >> (24 - 8 * i)));
            }
            return output.ToArray();
        }

        private static byte[] RunLengthDecode(byte[] data)
        {
            var output = new MemoryStream();
            int i = 0;
            while (i < data.Length)
            {
                int len = data[i++];
                if (len == 128) break;
                if (len < 128)
                {
                    int n = Math.Min(len + 1, data.Length - i);
                    output.Write(data, i, n);
                    i += n;
                }
                else if (i < data.Length)
                {
                    byte v = data[i++];
                    for (int k = 0; k < 257 - len; k++) output.WriteByte(v);
                }
            }
            return output.ToArray();
        }

        private static int HexVal(int c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }

        // =========================================================
        // オブジェクトの解決（xref / オブジェクトストリーム）
        // =========================================================

        private struct XEntry
        {
            public int  Type;    // 1=ファイル内オフセット / 2=オブジェクトストリーム内
            public long Offset;
            public int  StmNum;
        }

        private sealed class ObjStm
        {
            public byte[] Data;
            public int    First;
            public Dictionary<int, int> Offsets = new Dictionary<int, int>();
        }

        private object Resolve(object o) => o is PdfRef r ? GetObject(r.Num) : o;

        private static object Get(Dictionary<string, object> d, string key)
            => d != null && d.TryGetValue(key, out object v) ? v : null;

        private object GetObject(int num)
        {
            if (_cache.TryGetValue(num, out object v)) return v;
            _cache[num] = null;  // 再帰ガード（自己参照する壊れたPDF対策）

            v = LoadObject(num, out bool ok);
            if (!ok && !_rebuilt)
            {
                // xref が実体とずれている → 全走査で作り直して一度だけ再試行
                Rebuild();
                _cache[num] = null;
                v = LoadObject(num, out ok);
            }
            _cache[num] = v;
            return v;
        }

        private object LoadObject(int num, out bool ok)
        {
            ok = false;
            if (!_xref.TryGetValue(num, out XEntry e)) return null;
            try
            {
                if (e.Type == 1)
                {
                    object v = ReadIndirectAt(e.Offset, num, out ok);
                    if (ok && v is PdfStream s) FixStreamLength(s);
                    return v;
                }
                if (e.Type == 2)
                {
                    var stm = GetObjStm(e.StmNum);
                    if (stm == null || !stm.Offsets.TryGetValue(num, out int off)) return null;
                    var p = new Parser(new ByteReader(new MemoryStream(stm.Data, false)));
                    p.Pos = stm.First + off;
                    object v = p.ParseObject();
                    ok = true;
                    return v is Kw ? null : v;
                }
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException)) { ok = false; }
            return null;
        }

        private ObjStm GetObjStm(int stmNum)
        {
            if (_objStm.TryGetValue(stmNum, out ObjStm cached)) return cached;
            _objStm[stmNum] = null;  // 再帰ガード

            var s = GetObject(stmNum) as PdfStream;
            if (s == null) return null;
            int n     = ToInt(Resolve(Get(s.Dict, "N")), 0);
            int first = ToInt(Resolve(Get(s.Dict, "First")), 0);
            byte[] data = DecodeAll(s);

            var stm = new ObjStm { Data = data, First = first };
            var p = new Parser(new ByteReader(new MemoryStream(data, false)));
            for (int i = 0; i < n; i++)
            {
                object a = p.ReadToken(), b = p.ReadToken();
                if (!(a is long objNum) || !(b is long off)) break;
                if (!stm.Offsets.ContainsKey((int)objNum)) stm.Offsets[(int)objNum] = (int)off;
            }
            _objStm[stmNum] = stm;
            return stm;
        }

        /// <summary>offset にある「n g obj ... 」を読む。番号が違えば失敗（ok=false）。</summary>
        private object ReadIndirectAt(long offset, int expectNum, out bool ok)
        {
            ok = false;
            if (offset < 0 || offset >= _br.Length) return null;
            _p.Pos = offset;
            object t1 = _p.ReadToken(), t2 = _p.ReadToken(), t3 = _p.ReadToken();
            if (!(t1 is long n) || !(t2 is long) || !(t3 is Kw k) || k.V != "obj") return null;
            if (expectNum >= 0 && n != expectNum) return null;

            object v = _p.ParseObject();
            if (v is Dictionary<string, object> d)
            {
                long save = _p.Pos;
                object t = _p.ReadToken();
                if (t is Kw ks && ks.V == "stream")
                {
                    // "stream" の直後の改行（CRLF / LF。壊れたPDFでは CR のみもある）を飛ばす
                    int c = _br.Peek();
                    if (c == '\r') { _br.Pos++; if (_br.Peek() == '\n') _br.Pos++; }
                    else if (c == '\n') _br.Pos++;
                    ok = true;
                    return new PdfStream(d, _br.Pos, (int)n);
                }
                _p.Pos = save;
            }
            ok = true;
            return v is Kw ? null : v;
        }

        /// <summary>/Length が正しいか（その先に endstream があるか）を確かめ、だめなら endstream を探す。</summary>
        private void FixStreamLength(PdfStream s)
        {
            if (s.Length >= 0) return;
            long len = -1;
            object lo = Get(s.Dict, "Length");
            if (lo is PdfRef)
            {
                long save = _p.Pos;
                lo = Resolve(lo);
                _p.Pos = save;
            }
            if (lo is long l) len = l;
            else if (lo is double dl) len = (long)dl;

            if (len >= 0 && s.Offset + len <= _br.Length && EndstreamAt(s.Offset + len))
                s.Length = len;
            else
                s.Length = SearchEndstream(s.Offset);
        }

        private static readonly byte[] _endstream = Encoding.ASCII.GetBytes("endstream");

        private bool EndstreamAt(long pos)
        {
            byte[] b = _br.ReadBytes(pos, 32);
            int i = 0;
            while (i < b.Length && (b[i] == '\r' || b[i] == '\n' || b[i] == ' ' || b[i] == '\t' || b[i] == 0 || b[i] == 12)) i++;
            return IndexOf(b, _endstream, i, Math.Min(b.Length, i + _endstream.Length)) == i;
        }

        private long SearchEndstream(long start)
        {
            const int chunk = 1 << 20;
            long pos = start;
            while (pos < _br.Length)
            {
                byte[] b = _br.ReadBytes(pos, chunk + _endstream.Length);
                int idx = IndexOf(b, _endstream, 0, b.Length);
                if (idx >= 0)
                {
                    long end = pos + idx;
                    // endstream 直前の改行はデータに含めない
                    byte[] tail = _br.ReadBytes(Math.Max(start, end - 2), (int)Math.Min(2, end - start));
                    int trim = 0;
                    if (tail.Length >= 1 && tail[tail.Length - 1] == '\n')
                    {
                        trim = 1;
                        if (tail.Length >= 2 && tail[tail.Length - 2] == '\r') trim = 2;
                    }
                    else if (tail.Length >= 1 && tail[tail.Length - 1] == '\r') trim = 1;
                    return Math.Max(0, end - start - trim);
                }
                if (b.Length <= _endstream.Length) break;
                pos += b.Length - _endstream.Length;
            }
            return Math.Max(0, _br.Length - start);
        }

        // ---------------------------------------------------------
        // xref の読み込み
        // ---------------------------------------------------------

        private void LoadXref()
        {
            long off = FindStartXref();
            var visited = new HashSet<long>();
            while (off >= 0 && off < _br.Length && visited.Add(off))
            {
                var trailer = ReadXrefSection(off);
                if (trailer == null) throw new FileFormatException("xref");

                if (_trailer == null) _trailer = trailer;
                else
                    foreach (var kv in trailer)
                        if (!_trailer.ContainsKey(kv.Key)) _trailer[kv.Key] = kv.Value;

                // ハイブリッド形式（表 + /XRefStm）
                long xso = trailer.TryGetValue("XRefStm", out object xs) ? ToLong(xs, -1) : -1;
                if (xso >= 0 && visited.Add(xso))
                    ReadXrefSection(xso);

                off = trailer.TryGetValue("Prev", out object pv) ? ToLong(pv, -1) : -1;
            }
            if (_trailer == null || !_trailer.ContainsKey("Root")) throw new FileFormatException("trailer");
        }

        private long FindStartXref()
        {
            int tailLen = (int)Math.Min(_br.Length, 4096);
            byte[] tail = _br.ReadBytes(_br.Length - tailLen, tailLen);
            byte[] key  = Encoding.ASCII.GetBytes("startxref");
            int idx = -1;
            for (int i = tail.Length - key.Length; i >= 0; i--)
                if (IndexOf(tail, key, i, i + key.Length) == i) { idx = i; break; }
            if (idx < 0) throw new FileFormatException("startxref");
            _p.Pos = _br.Length - tailLen + idx + key.Length;
            object t = _p.ReadToken();
            if (!(t is long off)) throw new FileFormatException("startxref");
            return off;
        }

        /// <summary>offset の xref 区画（表 or ストリーム）を読み、トレーラ辞書を返す。新しい区画の項目が優先。</summary>
        private Dictionary<string, object> ReadXrefSection(long offset)
        {
            _p.Pos = offset;
            object t = _p.ReadToken();
            if (t is Kw k && k.V == "xref")
            {
                while (true)
                {
                    object a = _p.ReadToken();
                    if (a is Kw ka && ka.V == "trailer")
                        return _p.ParseObject() as Dictionary<string, object>;
                    if (!(a is long start)) return null;
                    if (!(_p.ReadToken() is long count)) return null;
                    for (long i = 0; i < count; i++)
                    {
                        object o = _p.ReadToken(), g = _p.ReadToken(), f = _p.ReadToken();
                        if (!(f is Kw fk)) return null;
                        int num = (int)(start + i);
                        // 'f'（空き）は記録しない。ハイブリッド形式で /XRefStm 側の圧縮オブジェクトを隠さないため
                        if (fk.V == "n" && o is long ofs && ofs > 0 && !_xref.ContainsKey(num))
                            _xref[num] = new XEntry { Type = 1, Offset = ofs };
                    }
                }
            }

            // xref ストリーム
            object v = ReadIndirectAt(offset, -1, out bool ok);
            if (!ok || !(v is PdfStream xs)) return null;
            FixStreamLength(xs);
            var w = Resolve(Get(xs.Dict, "W")) as List<object>;
            if (w == null || w.Count < 3) return null;
            int w0 = ToInt(w[0], 0), w1 = ToInt(w[1], 0), w2 = ToInt(w[2], 0);
            int size = ToInt(Resolve(Get(xs.Dict, "Size")), 0);
            var index = Resolve(Get(xs.Dict, "Index")) as List<object>;
            if (index == null || index.Count < 2) index = new List<object> { 0L, (long)size };

            byte[] data = DecodeAll(xs);
            int rec = w0 + w1 + w2, pos = 0;
            for (int s = 0; s + 1 < index.Count; s += 2)
            {
                int start = ToInt(index[s], 0), count = ToInt(index[s + 1], 0);
                for (int i = 0; i < count && pos + rec <= data.Length; i++, pos += rec)
                {
                    long type = w0 == 0 ? 1 : ReadField(data, pos, w0);
                    long f2 = ReadField(data, pos + w0, w1);
                    int num = start + i;
                    if (_xref.ContainsKey(num)) continue;
                    if (type == 1 && f2 > 0) _xref[num] = new XEntry { Type = 1, Offset = f2 };
                    else if (type == 2)      _xref[num] = new XEntry { Type = 2, StmNum = (int)f2 };
                }
            }
            return xs.Dict;
        }

        private static long ReadField(byte[] d, int pos, int width)
        {
            long v = 0;
            for (int i = 0; i < width; i++) v = (v << 8) | d[pos + i];
            return v;
        }

        // ---------------------------------------------------------
        // xref 破損時の復旧（ファイル全体から "n g obj" を拾い直す）
        // ---------------------------------------------------------

        private void Rebuild()
        {
            if (_rebuilt) return;
            _rebuilt = true;

            var found = new Dictionary<int, long>();
            long trailerPos = -1;
            const int chunk = 1 << 20, back = 32;
            byte[] trailerKey = Encoding.ASCII.GetBytes("trailer");
            long fileLen = _br.Length;

            for (long basePos = 0; basePos < fileLen; basePos += chunk)
            {
                long s = Math.Max(0, basePos - back);
                byte[] buf = _br.ReadBytes(s, (int)Math.Min(chunk + back + 16, fileLen - s));
                int from = (int)(basePos - s);
                int to   = (int)Math.Min(buf.Length, from + chunk);
                for (int i = from; i < to; i++)
                {
                    if (buf[i] == 'o' && i + 2 < buf.Length && buf[i + 1] == 'b' && buf[i + 2] == 'j')
                    {
                        if (i + 3 < buf.Length && IsRegular(buf[i + 3])) continue;
                        int numStart = BackParseObjHeader(buf, i, out int num);
                        if (numStart >= 0) found[num] = s + numStart;  // 後ろにあるもの（新しい版）が勝つ
                    }
                    else if (buf[i] == 't' && IndexOf(buf, trailerKey, i, Math.Min(buf.Length, i + trailerKey.Length)) == i)
                    {
                        trailerPos = s + i;
                    }
                }
            }

            _xref.Clear();
            _cache.Clear();
            _objStm.Clear();
            foreach (var kv in found) _xref[kv.Key] = new XEntry { Type = 1, Offset = kv.Value };

            // オブジェクトストリームの中身も登録し、ルート（Catalog）の候補を探す
            int catalogNum = -1;
            Dictionary<string, object> xrefStmDict = null;
            foreach (int num in new List<int>(found.Keys))
            {
                object o = LoadObject(num, out bool ok);
                if (!ok) continue;
                var dict = o as Dictionary<string, object> ?? (o as PdfStream)?.Dict;
                string type = (Get(dict, "Type") as PdfName)?.V;
                if (type == "Catalog") catalogNum = num;
                else if (type == "XRef" && dict.ContainsKey("Root")) xrefStmDict = dict;
                else if (type == "ObjStm")
                {
                    ObjStm stm = null;
                    try { stm = GetObjStm(num); } catch { }
                    if (stm == null) continue;
                    foreach (int inner in stm.Offsets.Keys)
                        if (!_xref.ContainsKey(inner)) _xref[inner] = new XEntry { Type = 2, StmNum = num };
                }
            }
            _cache.Clear();

            Dictionary<string, object> trailer = null;
            if (trailerPos >= 0)
            {
                _p.Pos = trailerPos + trailerKey.Length;
                trailer = _p.ParseObject() as Dictionary<string, object>;
            }
            if (trailer == null || !trailer.ContainsKey("Root")) trailer = xrefStmDict;
            if ((trailer == null || !trailer.ContainsKey("Root")) && _trailer != null && _trailer.ContainsKey("Root")) trailer = _trailer;
            if ((trailer == null || !trailer.ContainsKey("Root")) && catalogNum >= 0)
                trailer = new Dictionary<string, object> { ["Root"] = new PdfRef(catalogNum, 0) };
            if (trailer != null) _trailer = trailer;
        }

        /// <summary>buf[objPos] の "obj" の手前が "数字 空白 数字 空白" なら番号の先頭位置を返す。</summary>
        private static int BackParseObjHeader(byte[] buf, int objPos, out int num)
        {
            num = -1;
            int j = objPos - 1;
            int ws = 0;
            while (j >= 0 && IsWhiteByte(buf[j])) { j--; ws++; }
            if (ws == 0) return -1;
            int genEnd = j;
            while (j >= 0 && buf[j] >= '0' && buf[j] <= '9') j--;
            if (j == genEnd || genEnd - j > 5) return -1;
            ws = 0;
            while (j >= 0 && IsWhiteByte(buf[j])) { j--; ws++; }
            if (ws == 0) return -1;
            int numEnd = j;
            while (j >= 0 && buf[j] >= '0' && buf[j] <= '9') j--;
            if (j == numEnd || numEnd - j > 10) return -1;
            if (j >= 0 && IsRegular(buf[j])) return -1;
            if (!long.TryParse(Encoding.ASCII.GetString(buf, j + 1, numEnd - j), out long n) || n > int.MaxValue) return -1;
            num = (int)n;
            return j + 1;
        }

        // =========================================================
        // 汎用ヘルパー
        // =========================================================

        private static int IndexOf(byte[] hay, byte[] needle, int start, int end)
        {
            for (int i = start; i + needle.Length <= end; i++)
            {
                int k = 0;
                while (k < needle.Length && hay[i + k] == needle[k]) k++;
                if (k == needle.Length) return i;
            }
            return -1;
        }

        private static bool IsWhiteByte(int c) => c == 0 || c == 9 || c == 10 || c == 12 || c == 13 || c == 32;

        private static bool IsDelimByte(int c)
            => c == '(' || c == ')' || c == '<' || c == '>' || c == '[' || c == ']' || c == '{' || c == '}' || c == '/' || c == '%';

        private static bool IsRegular(int c) => !IsWhiteByte(c) && !IsDelimByte(c);

        private static int ToInt(object o, int def)
        {
            if (o is long l) return (int)l;
            if (o is double d) return (int)d;
            return def;
        }

        private static long ToLong(object o, long def)
        {
            if (o is long l) return l;
            if (o is double d) return (long)d;
            return def;
        }

        private static double ToDouble(object o, double def)
        {
            if (o is long l) return l;
            if (o is double d) return d;
            return def;
        }

        // =========================================================
        // PDF オブジェクト表現と字句解析
        // =========================================================

        internal sealed class PdfName
        {
            public readonly string V;
            public PdfName(string v) { V = v; }
            public override string ToString() => "/" + V;
        }

        internal sealed class PdfString
        {
            public readonly byte[] Bytes;
            public PdfString(byte[] b) { Bytes = b; }
        }

        internal sealed class PdfRef
        {
            public readonly int Num, Gen;
            public PdfRef(int num, int gen) { Num = num; Gen = gen; }
        }

        internal sealed class PdfStream
        {
            public readonly Dictionary<string, object> Dict;
            public readonly long Offset;   // データ先頭のファイル内位置
            public long Length = -1;       // 未確定は -1（FixStreamLength で確定）
            public readonly int ObjNum;
            public PdfStream(Dictionary<string, object> dict, long offset, int objNum)
            { Dict = dict; Offset = offset; ObjNum = objNum; }
        }

        /// <summary>キーワード・区切り記号（obj, R, stream, &lt;&lt;, ] など）。</summary>
        private sealed class Kw
        {
            public readonly string V;
            public Kw(string v) { V = v; }
        }

        private static readonly Kw Eof = new Kw("\0EOF");

        /// <summary>位置指定で読めるバッファ付きリーダ（FileStream / MemoryStream 共通）。</summary>
        private sealed class ByteReader
        {
            private readonly Stream _s;
            private readonly byte[] _buf = new byte[65536];
            private long _bufStart = -1;
            private int  _bufLen;
            public long Pos;
            public long Length { get; }

            public ByteReader(Stream s) { _s = s; Length = s.Length; }

            public int Peek()
            {
                if (Pos < 0 || Pos >= Length) return -1;
                if (_bufStart < 0 || Pos < _bufStart || Pos >= _bufStart + _bufLen)
                {
                    _bufStart = Pos;
                    _s.Position = Pos;
                    _bufLen = 0;
                    int n;
                    while (_bufLen < _buf.Length && (n = _s.Read(_buf, _bufLen, _buf.Length - _bufLen)) > 0) _bufLen += n;
                    if (_bufLen == 0) return -1;
                }
                return _buf[Pos - _bufStart];
            }

            public int Read() { int b = Peek(); if (b >= 0) Pos++; return b; }

            public byte[] ReadBytes(long pos, int count)
            {
                if (pos < 0) pos = 0;
                if (pos + count > Length) count = (int)Math.Max(0, Length - pos);
                var r = new byte[count];
                _s.Position = pos;
                int t = 0, n;
                while (t < count && (n = _s.Read(r, t, count - t)) > 0) t += n;
                if (t < count) Array.Resize(ref r, t);
                return r;
            }
        }

        private sealed class Parser
        {
            private readonly ByteReader _r;
            public Parser(ByteReader r) { _r = r; }
            public long Pos { get => _r.Pos; set => _r.Pos = value; }

            private void SkipWs()
            {
                while (true)
                {
                    int c = _r.Peek();
                    if (c < 0) return;
                    if (IsWhiteByte(c)) { _r.Pos++; continue; }
                    if (c == '%')
                    {
                        while ((c = _r.Peek()) >= 0 && c != '\r' && c != '\n') _r.Pos++;
                        continue;
                    }
                    return;
                }
            }

            /// <summary>トークン1つ: long / double / PdfName / PdfString / Kw（Eof 含む）。</summary>
            public object ReadToken()
            {
                SkipWs();
                int c = _r.Peek();
                if (c < 0) return Eof;

                if (c == '/')
                {
                    _r.Pos++;
                    var sb = new StringBuilder();
                    while ((c = _r.Peek()) >= 0 && IsRegular(c))
                    {
                        _r.Pos++;
                        if (c == '#')
                        {
                            int h1 = HexVal(_r.Peek());
                            if (h1 >= 0)
                            {
                                _r.Pos++;
                                int h2 = HexVal(_r.Peek());
                                if (h2 >= 0) { _r.Pos++; sb.Append((char)((h1 << 4) | h2)); }
                                else sb.Append((char)h1);
                                continue;
                            }
                        }
                        sb.Append((char)c);
                    }
                    return new PdfName(sb.ToString());
                }
                if (c == '(') { _r.Pos++; return ReadLiteralString(); }
                if (c == '<')
                {
                    _r.Pos++;
                    if (_r.Peek() == '<') { _r.Pos++; return new Kw("<<"); }
                    return ReadHexString();
                }
                if (c == '>')
                {
                    _r.Pos++;
                    if (_r.Peek() == '>') { _r.Pos++; return new Kw(">>"); }
                    return new Kw(">");
                }
                if (c == '[' || c == ']' || c == '{' || c == '}' || c == ')')
                {
                    _r.Pos++;
                    return new Kw(((char)c).ToString());
                }

                var tok = new StringBuilder();
                while ((c = _r.Peek()) >= 0 && IsRegular(c)) { tok.Append((char)c); _r.Pos++; }
                string s = tok.ToString();
                if (s.Length == 0) { _r.Pos++; return new Kw(""); }

                char f = s[0];
                if ((f >= '0' && f <= '9') || f == '+' || f == '-' || f == '.')
                {
                    if (s.IndexOf('.') < 0
                        && long.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long lv))
                        return lv;
                    if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double dv))
                        return dv;
                }
                return new Kw(s);
            }

            public object ParseObject() => ParseFrom(ReadToken());

            private object ParseFrom(object t)
            {
                if (t is Kw k)
                {
                    switch (k.V)
                    {
                        case "<<":    return ParseDict();
                        case "[":     return ParseArray();
                        case "true":  return true;
                        case "false": return false;
                        case "null":  return null;
                        default:      return k;
                    }
                }
                if (t is long n)
                {
                    // "n g R" なら間接参照
                    long save = _r.Pos;
                    object t2 = ReadToken();
                    if (t2 is long g)
                    {
                        object t3 = ReadToken();
                        if (t3 is Kw k3 && k3.V == "R" && n >= 0 && n <= int.MaxValue)
                            return new PdfRef((int)n, (int)g);
                    }
                    _r.Pos = save;
                    return n;
                }
                return t;
            }

            private Dictionary<string, object> ParseDict()
            {
                var d = new Dictionary<string, object>();
                while (true)
                {
                    long before = _r.Pos;
                    object t = ReadToken();
                    if (ReferenceEquals(t, Eof)) break;
                    if (t is Kw kk)
                    {
                        if (kk.V == ">>") break;
                        // ">>" が欠けた壊れた辞書: ファイル末尾まで読み進めないよう、ここで打ち切る
                        if (kk.V == "stream" || kk.V == "endobj" || kk.V == "obj") { _r.Pos = before; break; }
                    }
                    if (!(t is PdfName key)) continue;  // 壊れたキーは読み飛ばす
                    object v = ParseObject();
                    if (v is Kw kv)
                    {
                        if (kv.V == ">>") { d[key.V] = null; break; }
                        if (ReferenceEquals(kv, Eof)) break;
                        v = null;
                    }
                    d[key.V] = v;
                }
                return d;
            }

            private List<object> ParseArray()
            {
                var a = new List<object>();
                while (true)
                {
                    object t = ReadToken();
                    if (ReferenceEquals(t, Eof)) break;
                    if (t is Kw kk && kk.V == "]") break;
                    object v = ParseFrom(t);
                    if (v is Kw) continue;
                    a.Add(v);
                }
                return a;
            }

            private PdfString ReadLiteralString()
            {
                var b = new List<byte>();
                int depth = 1;
                while (true)
                {
                    int c = _r.Read();
                    if (c < 0) break;
                    if (c == '\\')
                    {
                        int e = _r.Read();
                        if (e < 0) break;
                        switch (e)
                        {
                            case 'n': b.Add(10); break;
                            case 'r': b.Add(13); break;
                            case 't': b.Add(9);  break;
                            case 'b': b.Add(8);  break;
                            case 'f': b.Add(12); break;
                            case '\r': if (_r.Peek() == '\n') _r.Pos++; break;  // 行継続
                            case '\n': break;
                            default:
                                if (e >= '0' && e <= '7')
                                {
                                    int v = e - '0';
                                    for (int i = 0; i < 2 && _r.Peek() >= '0' && _r.Peek() <= '7'; i++)
                                        v = v * 8 + (_r.Read() - '0');
                                    b.Add((byte)v);
                                }
                                else b.Add((byte)e);  // \( \) \\ ほか
                                break;
                        }
                        continue;
                    }
                    if (c == '(') depth++;
                    else if (c == ')' && --depth == 0) break;
                    b.Add((byte)c);
                }
                return new PdfString(b.ToArray());
            }

            private PdfString ReadHexString()
            {
                var b = new List<byte>();
                int hi = -1;
                while (true)
                {
                    int c = _r.Read();
                    if (c < 0 || c == '>') break;
                    int v = HexVal(c);
                    if (v < 0) continue;
                    if (hi < 0) hi = v;
                    else { b.Add((byte)((hi << 4) | v)); hi = -1; }
                }
                if (hi >= 0) b.Add((byte)(hi << 4));
                return new PdfString(b.ToArray());
            }
        }
    }
}
