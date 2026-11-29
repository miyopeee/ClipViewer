using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ClipViewer
{
    /// <summary>
    /// 画像ベースの漫画EPUB（1ページ＝1画像の単純構造）から、読み順に並んだ
    /// 画像エントリ名リストを取り出すヘルパー（v0.8.17）。
    /// EPUB は実体が ZIP なので、ClipViewer の既存 ZIP 遅延展開機構にそのまま乗せる。
    /// 変わるのは「どのエントリを・どの順で並べるか」だけ。
    ///
    /// 読み順の正は OPF の spine。各 spine 項目（通常は XHTML/SVG のページ）が
    /// 参照している画像を辿る。固定レイアウト漫画で多用される SVG ラッパーの
    /// &lt;image xlink:href="..."&gt; にも対応する。
    /// 解析できない／画像が 1 枚も拾えない複雑な構造のときは null を返し、
    /// 呼び出し側の従来処理（全画像を自然順ソート）へフォールバックさせる。
    /// </summary>
    internal static class EpubReader
    {
        public enum PageDirection { Unspecified, LeftToRight, RightToLeft }

        private static readonly HashSet<string> _imageExts =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".jpg", ".jpeg", ".png", ".gif", ".webp", ".avif", ".bmp" };

        private static readonly HashSet<string> _docExts =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".xhtml", ".html", ".htm", ".svg" };

        /// <summary>
        /// 読み順に並んだ画像エントリ（ZIP の FullName）のリストを返す。
        /// EPUB として解釈できない／画像が拾えない場合は null。
        /// direction には OPF の page-progression-direction を返す（未指定なら Unspecified）。
        /// </summary>
        public static List<string> GetOrderedImageEntries(ZipArchive zip, out PageDirection direction)
        {
            direction = PageDirection.Unspecified;
            try
            {
                // ZIP エントリの大小無視ルックアップ表（OPF の href は大小・URLエンコードの揺れがある）
                var byName = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
                foreach (var e in zip.Entries)
                    if (!string.IsNullOrEmpty(e.FullName))
                        byName[e.FullName.Replace('\\', '/')] = e;

                // 1) META-INF/container.xml → OPF パス
                string opfPath = FindOpfPath(byName);
                if (opfPath == null) return null;

                // 2) OPF を解析
                XDocument opf = LoadXml(Lookup(byName, opfPath));
                if (opf == null || opf.Root == null) return null;

                string opfDir = DirOf(opfPath);

                // manifest: id → href / media-type（OPF ディレクトリ基準の相対）
                var manifestHref      = new Dictionary<string, string>(StringComparer.Ordinal);
                var manifestMedia     = new Dictionary<string, string>(StringComparer.Ordinal);
                var manifestOrderImgs = new List<string>();  // フォールバック用（記載順の画像）
                XElement manifest = FirstLocal(opf.Root, "manifest");
                if (manifest != null)
                {
                    foreach (var item in LocalElements(manifest, "item"))
                    {
                        string id    = AttrLocal(item, "id");
                        string href  = AttrLocal(item, "href");
                        string media = AttrLocal(item, "media-type") ?? "";
                        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(href)) continue;
                        manifestHref[id]  = href;
                        manifestMedia[id] = media;

                        string full = ResolveEntry(byName, opfDir, href);
                        if (full != null && IsImage(full, media))
                            manifestOrderImgs.Add(full);
                    }
                }

                // 3) spine: 読み順
                var result = new List<string>();
                var seen   = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                XElement spine = FirstLocal(opf.Root, "spine");
                if (spine != null)
                {
                    string ppd = AttrLocal(spine, "page-progression-direction");
                    if (!string.IsNullOrEmpty(ppd))
                    {
                        if (ppd.Equals("rtl", StringComparison.OrdinalIgnoreCase))
                            direction = PageDirection.RightToLeft;
                        else if (ppd.Equals("ltr", StringComparison.OrdinalIgnoreCase))
                            direction = PageDirection.LeftToRight;
                    }

                    foreach (var itemref in LocalElements(spine, "itemref"))
                    {
                        string idref = AttrLocal(itemref, "idref");
                        if (string.IsNullOrEmpty(idref)) continue;
                        if (!manifestHref.TryGetValue(idref, out string href)) continue;
                        string media = manifestMedia.TryGetValue(idref, out var m) ? m : "";

                        string full = ResolveEntry(byName, opfDir, href);
                        if (full == null) continue;

                        if (IsImage(full, media))
                        {
                            AddUnique(result, seen, full);
                        }
                        else if (IsDoc(full, media))
                        {
                            foreach (string img in ExtractImagesFromDoc(byName, full))
                                AddUnique(result, seen, img);
                        }
                    }
                }

                // spine から拾えなければ manifest 記載順の画像でフォールバック
                if (result.Count == 0)
                    foreach (string img in manifestOrderImgs)
                        AddUnique(result, seen, img);

                return result.Count > 0 ? result : null;
            }
            catch
            {
                direction = PageDirection.Unspecified;
                return null;
            }
        }

        // ---- OPF/ページ解析 ----

        private static string FindOpfPath(Dictionary<string, ZipArchiveEntry> byName)
        {
            var container = Lookup(byName, "META-INF/container.xml");
            if (container == null) return null;
            XDocument doc = LoadXml(container);
            if (doc == null) return null;
            foreach (var rf in doc.Descendants().Where(x => x.Name.LocalName == "rootfile"))
            {
                string fp = AttrLocal(rf, "full-path");
                if (!string.IsNullOrEmpty(fp)) return fp.Replace('\\', '/').TrimStart('/');
            }
            return null;
        }

        private static IEnumerable<string> ExtractImagesFromDoc(
            Dictionary<string, ZipArchiveEntry> byName, string docFull)
        {
            var found = new List<string>();
            if (!byName.TryGetValue(docFull.Replace('\\', '/'), out var entry) || entry == null)
                return found;
            string text = ReadText(entry);
            if (string.IsNullOrEmpty(text)) return found;

            string docDir = DirOf(docFull);

            // 構造解析を試みる（SVG ラッパー等は DOCTYPE 無しで素直に通ることが多い）
            XDocument xdoc = null;
            try { xdoc = XDocument.Parse(text); } catch { xdoc = null; }

            if (xdoc != null && xdoc.Root != null)
            {
                foreach (var el in xdoc.Descendants())
                {
                    string ln = el.Name.LocalName;
                    string href = null;
                    if (ln.Equals("img", StringComparison.OrdinalIgnoreCase))
                        href = AttrLocal(el, "src");
                    else if (ln.Equals("image", StringComparison.OrdinalIgnoreCase))
                        href = AttrLocal(el, "href");  // xlink:href も LocalName は "href"
                    if (string.IsNullOrEmpty(href)) continue;

                    string full = ResolveEntry(byName, docDir, href);
                    if (full != null && _imageExts.Contains(ExtOf(full))) found.Add(full);
                }
            }

            // 構造解析不可（XHTML の DOCTYPE/実体参照で落ちる等）／取りこぼし → 正規表現フォールバック
            if (found.Count == 0)
            {
                foreach (Match mt in Regex.Matches(text,
                    @"(?:src|href)\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase))
                {
                    string href = mt.Groups[1].Value;
                    if (!_imageExts.Contains(ExtOf(StripFragment(href)))) continue;
                    string full = ResolveEntry(byName, docDir, href);
                    if (full != null) found.Add(full);
                }
            }
            return found;
        }

        // ---- 判定・パス処理 ----

        private static void AddUnique(List<string> list, HashSet<string> seen, string item)
        {
            if (item != null && seen.Add(item)) list.Add(item);
        }

        private static bool IsImage(string full, string media)
        {
            if (!string.IsNullOrEmpty(media))
            {
                if (media.StartsWith("image/svg", StringComparison.OrdinalIgnoreCase)) return false;  // SVG はページ扱い
                if (media.StartsWith("image/", StringComparison.OrdinalIgnoreCase))    return true;
            }
            return _imageExts.Contains(ExtOf(full));
        }

        private static bool IsDoc(string full, string media)
        {
            if (!string.IsNullOrEmpty(media))
            {
                if (media.IndexOf("html", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                if (media.IndexOf("svg",  StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return _docExts.Contains(ExtOf(full));
        }

        private static string ExtOf(string path)
        {
            int slash = path.LastIndexOf('/');
            int dot   = path.LastIndexOf('.');
            return (dot <= slash) ? "" : path.Substring(dot);
        }

        private static string StripFragment(string href)
        {
            int h = href.IndexOf('#'); if (h >= 0) href = href.Substring(0, h);
            int q = href.IndexOf('?'); if (q >= 0) href = href.Substring(0, q);
            return href;
        }

        private static string DirOf(string path)
        {
            path = path.Replace('\\', '/');
            int i = path.LastIndexOf('/');
            return i < 0 ? "" : path.Substring(0, i);
        }

        /// <summary>baseDir 基準で相対 href を解決し、実在する ZIP エントリの FullName を返す（無ければ null）。</summary>
        private static string ResolveEntry(Dictionary<string, ZipArchiveEntry> byName, string baseDir, string href)
        {
            if (string.IsNullOrEmpty(href)) return null;
            href = StripFragment(href);
            try { href = Uri.UnescapeDataString(href); } catch { }
            href = href.Replace('\\', '/');

            string combined = href.StartsWith("/")
                ? href.TrimStart('/')
                : (baseDir.Length == 0 ? href : baseDir + "/" + href);

            // ./ ../ を正規化
            var parts = new List<string>();
            foreach (string seg in combined.Split('/'))
            {
                if (seg.Length == 0 || seg == ".") continue;
                if (seg == "..") { if (parts.Count > 0) parts.RemoveAt(parts.Count - 1); continue; }
                parts.Add(seg);
            }
            string norm = string.Join("/", parts);
            return byName.TryGetValue(norm, out var e) ? e.FullName : null;
        }

        private static ZipArchiveEntry Lookup(Dictionary<string, ZipArchiveEntry> byName, string name)
            => byName.TryGetValue(name.Replace('\\', '/'), out var e) ? e : null;

        private static XDocument LoadXml(ZipArchiveEntry entry)
        {
            if (entry == null) return null;
            try
            {
                using (var s  = entry.Open())
                using (var sr = new StreamReader(s, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
                    return XDocument.Parse(sr.ReadToEnd());
            }
            catch { return null; }
        }

        private static string ReadText(ZipArchiveEntry entry)
        {
            try
            {
                using (var s  = entry.Open())
                using (var sr = new StreamReader(s, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
                    return sr.ReadToEnd();
            }
            catch { return null; }
        }

        private static XElement FirstLocal(XElement parent, string localName)
            => parent?.Elements().FirstOrDefault(x => x.Name.LocalName == localName)
               ?? parent?.Descendants().FirstOrDefault(x => x.Name.LocalName == localName);

        private static IEnumerable<XElement> LocalElements(XElement parent, string localName)
            => parent.Elements().Where(x => x.Name.LocalName == localName);

        private static string AttrLocal(XElement el, string localName)
        {
            foreach (var a in el.Attributes())
                if (a.Name.LocalName == localName) return a.Value;
            return null;
        }
    }
}
