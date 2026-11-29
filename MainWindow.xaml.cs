using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WinForms = System.Windows.Forms;

namespace ClipViewer
{
    public partial class MainWindow : Window
    {
        // ---- ファイルリスト ----
        private List<string> _clipFiles = new List<string>();
        private int _currentIndex = -1;

        // ---- 表示状態 ----
        private DisplayMode      _displayMode;
        private BindingDirection _bindingDirection;
        private InfoDisplayMode  _infoMode;       // 情報表示モード（Off/Basic/Detailed）
        private bool             _firstSingle;    // F15 先頭単独表示
        // 見開きの「組の位相」（v0.8.18）: 直近に2枚並べて表示したアンカーの偶奇（0 or 1）。
        // ジャンプ系操作の着地点はこの位相へ丸める＝今見ている並びの成り行きに従う。
        // _firstSingle はここに関与しない（新しい本を開いた時の初期値を決めるだけ）。
        private int              _spreadPhase;

        // ---- 回転・反転 ----
        private int  _rotationAngle = 0;   // 0, 90, 180, 270
        private bool _flipH         = false;
        private bool _flipV         = false;

        // ---- 設定 ----
        private AppSettings _settings;

        // ---- 画像キャッシュ / 先読み ----
        private const int PrefetchAhead  = 6;   // 前方先読み（最大3見開き分）
        private const int PrefetchBehind = 3;   // 後方先読み
        private readonly Dictionary<int, BitmapSource> _imageCache = new Dictionary<int, BitmapSource>();
        private readonly Dictionary<int, bool>        _wideCache  = new Dictionary<int, bool>(); // true=横長
        private readonly Dictionary<int, int[]>       _srcSizeCache = new Dictionary<int, int[]>(); // ソース原寸 [w,h]（フィルタ適用後も原寸を保持）
        private readonly HashSet<int>                  _brokenFiles = new HashSet<int>();
        // 一過性の読み込み失敗をログに記録済みのページ（同じ失敗の連投を防ぐだけ。v0.8.16）
        private readonly HashSet<int>                  _loggedTransientFail = new HashSet<int>();
        private readonly object                        _cacheLock   = new object();
        private CancellationTokenSource                _prefetchCts;

        // ---- ナビゲーション履歴スタック（NavigatePrev 用）----
        private readonly Stack<int> _navHistory = new Stack<int>();

        // ---- アニメーション（GIF / WebP 共通）----
        private GifPlayMode                               _gifPlayMode;
        private readonly Dictionary<int, BitmapSource[]> _gifFrameCache = new Dictionary<int, BitmapSource[]>();
        private readonly Dictionary<int, int[]>           _gifDelayCache = new Dictionary<int, int[]>();
        // プログレッシブ再生（v0.8.2）: 配列は先頭から順に埋まり、ここが「再生可能なフレーム数」を示す。
        // 再生側は _gifAvailCache 未満のインデックスのみ参照する（それ以降は未デコード=null の可能性）。
        private readonly Dictionary<int, int>             _gifAvailCache = new Dictionary<int, int>();
        private readonly HashSet<int>                     _animDecoding  = new HashSet<int>(); // 背景デコード実行中
        private EventHandler _gifRenderingHandler;      // CompositionTarget.Rendering ハンドラ
        private long         _gifNextFrameTick;         // 次フレームの Stopwatch 目標値（ticks）
        private Image        _gifTargetImage;
        private int          _gifFrameIndex;
        private bool         _gifPaused;
        private int          _gifCurrentIdx = -1;       // アニメ中のファイルインデックス（-1=非再生）
        // _loop識別子アニメ（v0.8.5新設、v0.8.8で仕様変更）:
        // ファイル名末尾（拡張子除く）が "_loop" のアニメはページ送り操作まで強制ループ、
        // "_loopN"（N=数字）は N 回ループ再生後に自動遷移。再生モード設定より優先、設定は変更・保存しない。
        // 強制ループ中のページ送りは即時遷移せずループ末尾まで再生してから遷移（再押下で即時）
        private bool         _gifForceLoop;              // 表示中アニメが_loop識別子付きか
        private bool         _gifAdvancePending;         // ページ送りをループ末尾まで保留中か
        private int          _gifLoopLimit;              // _loopN の N（0=無制限=_loop）
        private int          _gifLoopCount;              // 完了したループ回数

        // ---- ファイル名の再生識別子（F61, v0.8.26）----
        // 末尾に _loop/_loopN・_once・_reve・_forw・_sNNN を順不同で並べられる（同じ種類が重なったら後ろを無視）。
        // 識別子が効くのは再生開始時だけ。識別子付きファイルに入るとき速度・向き・再生モードを控えておき、
        // 再生中の操作は自由にさせ、別のファイルへ移るときに控えた状態へ全部戻す（再生中の操作も捨てる）。
        // 控えている間に ini へ保存するときは、控えた値の方を書く（ファイル指定・一時操作は永続化しない）
        private string      _identPath;                  // 識別子を適用中のファイル（null=なし）
        private double      _identSnapSpeed;
        private bool        _identSnapReverse;
        private GifPlayMode _identSnapMode;
        // 情報表示の「ファイル指定」表記。利用者がその項目をキーで変えたら外す
        private bool        _identSpeedShown, _identDirShown, _identOnceShown;

        // ---- アニメ再生速度・逆再生（F60, v0.8.22）----
        // 調整値 _animSpeedAdj は -250〜+250（%）。加速側と減速側を対称に扱う:
        //   +x → (1 + x/100) 倍速、-x → 1/(1 + x/100) 倍速（+250=3.5倍速、-250=1/3.5倍速）
        // フレームの表示時間を倍率で割るだけで、デコード済みフレーム・遅延配列には手を入れない。
        // ページ・アーカイブを移っても維持する（起動をまたぐかは ini の AnimSpeedRemember）
        private const double AnimSpeedMax = 250;
        private double       _animSpeedAdj;
        private bool         _animReverse;
        private bool         _gifReverseStartPending;    // 逆再生で開いたアニメが全フレームのデコード待ち（終わったら最終フレームから始める）
        // 押し続け（長押し）の追跡: キーリピートには頼らず、KeyDown/KeyUp と押下時刻から値を計算する
        private int             _speedHoldDir;           // +1=加速中 / -1=減速中 / 0=押していない
        private Key             _speedHoldKey;           // 押し続けているキー（離し忘れ検知用）
        private double          _speedHoldStartAdj;      // 押し始めた時点の調整値
        private long            _speedHoldStartTick;
        private bool            _speedUpDown, _speedDownDown;  // 加速/減速キーそれぞれが押されているか（同時押し判定）
        private bool            _speedResetLatched;      // 同時押しでリセットした後、両方離すまで変化させない
        private DispatcherTimer _speedHoldTimer;
        // 押してからこの時間までは「1回押し」（AnimSpeedStep だけ変える）。超えたら滑らかに変化させる
        private static readonly double SpeedHoldDelaySec = 0.3;

        // vsync と frame delay のズレを吸収する早め判定幅（2ms）
        private static readonly long _earlyAdvanceTicks = Stopwatch.Frequency * 2 / 1000;

        // アニメーション判定済みキャッシュ（見開きモード時の自動単ページ切替用）
        // _clipFiles が変わるタイミング（NavigateSiblingDirectory）でクリアする
        private readonly HashSet<int> _knownAnimated = new HashSet<int>();
        private readonly HashSet<int> _knownStatic   = new HashSet<int>();

        // ---- アーカイブモード ----
        // null = 通常モード（ディレクトリ直読み）
        // 非null = アーカイブ展開モード（_clipFiles は _currentTempDir 内の展開済みパス）
        private string _currentArchivePath = null;
        private string _currentTempDir     = null;

        // ---- 遅延展開（v0.8.4）----
        // zip/cbz は開いた時点でエントリ列挙のみ行い、ファイル実体は「読む直前」にオンデマンド展開する。
        // ZipArchive はスレッド非安全のため、アクセスは _zipLock で直列化する。
        private ZipArchive                 _lazyZip;                    // 遅延展開中のZIP（null=遅延なし）
        private readonly object            _zipLock = new object();
        private Dictionary<string, string> _zipEntryByPath;             // temp先フルパス → ZIPエントリ名
        // 画像PDF（F59, v0.8.21）も同じ遅延展開の考え方で扱う。アクセスは _zipLock で直列化
        private PdfImageSource             _lazyPdf;                    // 遅延展開中のPDF（null=PDFでない）
        private Dictionary<string, PdfImageSource.PageImage> _pdfPageByPath;  // temp先フルパス → PDFページ
        // ---- アーカイブのロック緩和（v0.8.27）----
        // 開いている間も「名前変更・移動・削除」は通す（FileShare.Delete）。背景スイープが全ページを展開し終えたら
        // 本体を閉じてロックを完全に外す（_archiveReleased）。_lazyZip/_lazyPdf は「どのアーカイブか」の同一性判定に
        // 使い続けるので null にしない。解放後に未展開ページが要る時だけ一瞬開き直す（同じファイルのままか確認してから）
        private bool                       _archiveReleased;
        private string                     _lazyArchivePath;            // 遅延展開中のアーカイブ（背景スレッドから読むので _zipLock 下で更新）
        private long                       _archiveStampLen;            // 開いた時のサイズ
        private DateTime                   _archiveStampTime;           // 開いた時の更新日時(UTC)

        // EPUB/PDF の綴じ方向指定で一時的に向きを変えているときの、利用者自身の向き（null=上書きしていない）。
        // ini にはこちらを保存し、本を離れたら戻す（＝本の指定は非永続。v0.8.21）
        private BindingDirection?          _bindingBeforeBook;

        private void RestoreBindingFromBook()
        {
            if (_bindingBeforeBook == null) return;
            _bindingDirection  = _bindingBeforeBook.Value;
            _bindingBeforeBook = null;
        }

        // アーカイブ対象の画像拡張子（列挙・展開共通）
        private static readonly HashSet<string> _archiveImageExts =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".jpg", ".jpeg", ".png", ".webp", ".gif", ".avif" };

        private static readonly string[] _archiveExts =
            { ".zip", ".cbz", ".rar", ".7z", ".lzh", ".epub", ".pdf" };

        // 通常フォルダ閲覧の対象拡張子（Directory.GetFiles 用ワイルドカード、F18）。
        // 列挙箇所（初期ロード / 兄弟ディレクトリ移動 / 再読み込み）で共有する
        private static readonly string[] _viewerExtPatterns =
            { "*.clip", "*.psd", "*.jpg", "*.jpeg", "*.png", "*.webp", "*.gif", "*.avif" };

        // 上のワイルドカードから作る拡張子集合（D&D の受理判定用、v0.8.13）。
        // 対応形式を増やすときは _viewerExtPatterns だけ直せば両方に効く
        private static readonly HashSet<string> _viewerExts =
            new HashSet<string>(_viewerExtPatterns.Select(p => p.Substring(1)), StringComparer.OrdinalIgnoreCase);

        // 直近に列挙した通常フォルダ（再読み込み時のフォールバック。空フォルダで開いた場合でも
        // ファイル追加後の再読み込みができるように保持する。F55）
        private string _currentDirectory = null;

        // ---- ズーム状態 ----
        private const double ZoomMin  = 0.10;
        private const double ZoomMax  = 5.00;
        private const double ZoomStep = 0.20;
        private double _zoomFactor = 1.0; // 1.0 = Fit（変換なし）

        // ---- ウィンドウモード ----
        private bool   _isFullscreen   = true;
        private double _windowedLeft   = 100, _windowedTop    = 100;
        private double _windowedWidth  = 1280, _windowedHeight = 800;
        // 起動直後のウィンドウ位置復元が済むまで true にしない（v0.8.13）。
        // XAML の WindowState=Maximized で表示 → Window_Loaded の前に
        // LocationChanged/SizeChanged が既定位置で発火し、ini から読んだ
        // _windowed* を上書きしてしまうのを防ぐ（位置記憶が効かない原因だった）
        private bool   _windowPosRestored = false;

        // ---- ドラッグ状態 ----
        private bool   _isDragging    = false;
        private Point  _dragStart;
        private double _dragStartX;
        private double _dragStartY;

        // ---- 通知タイマー（操作エラー3秒表示） ----
        private DispatcherTimer _notifyTimer;

        // ---- F49/F50 フィルタパイプライン（モアレ軽減 / シャープ化） ----
        private int             _viewportPxW, _viewportPxH; // 表示領域サイズ（デバイスピクセル）
        private string          _filterSignature = "";       // フィルタ設定+表示条件の署名（変化でキャッシュ破棄）
        private DispatcherTimer _filterRefreshTimer;         // ウィンドウリサイズ時の再フィルタ用デバウンス

        // ---- 起動シーケンス制御 ----
        // ウィンドウ表示前はディスク/CPUを現在画像のデコードに集中させるため、
        // 先読みは Window_Loaded 後に開始する（多重起動時の遅延雪だるま対策）
        private bool _uiReady = false;
        // 現在ファイルのアニメ初回フレームを最優先にするための先読み保留フラグ（v0.8.2）
        private bool _prefetchDeferred = false;

        // ---- F51 シークバー ----
        private bool _seekBarShown = false;  // フェードイン済みか
        // シークバーが出現するマウス領域は ini の SeekBarZonePercent（クライアント領域高さの%）で決まる。
        // v0.8.8=固定50px → v0.8.19=固定100px → v0.8.20 で割合指定の設定値化（既定15%）
        private bool _seekDragging = false;  // サムをドラッグ中か

        // ---- F52 アーカイブ閲覧位置の復元 ----
        private bool _resumeNotifyPending = false;  // 復元直後の通知予約

        // ---- マウスバインド用アクション辞書 ----
        private Dictionary<string, Action> _actionMap;

        // =========================================================
        // 起動診断ログ（起動遅延問題の調査用・2026/07/07〜）
        // %TEMP%\ClipViewer\startup.log に各起動の所要時間を記録する。
        // 原因特定後に削除してよい。
        // =========================================================

        private static readonly Stopwatch _startupSw = Stopwatch.StartNew();
        private bool _startupDisplayLogged = false;

        private static void StartupLog(string message)
        {
            try
            {
                string dir = Path.Combine(Path.GetTempPath(), "ClipViewer");
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, "startup.log");
                var fi = new FileInfo(path);
                if (fi.Exists && fi.Length > 512 * 1024) fi.Delete();  // 肥大防止
                File.AppendAllText(path,
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [+{_startupSw.ElapsedMilliseconds,6}ms] {message}\r\n");
            }
            catch { /* ログ失敗は本体動作を妨げない */ }
        }

        // =========================================================
        // コンストラクタ
        // =========================================================

        public MainWindow(string initialFilePath)
        {
            // プロセス生成→ctor 到達までの時間 = exe/DLLロード・セキュリティスキャン等の環境要因
            var proc = Process.GetCurrentProcess();
            StartupLog($"==== 起動 pid={proc.Id} | プロセス生成→ctor: {(DateTime.Now - proc.StartTime).TotalMilliseconds:F0}ms | 他インスタンス: {Process.GetProcessesByName("ClipViewer").Length - 1} | exe: {proc.MainModule?.FileName} ====");
            StartupLog($"引数: {initialFilePath ?? "(なし)"}");

            InitializeComponent();
            Title = $"{AppInfo.Name} v{AppInfo.Version}";  // 版数は AppInfo の定数から（XAML に直書きしない）

            _settings = IniFileManager.Load();
            StartupLog($"ini 読み込み完了 (Mode={_settings.LastMode}, Info={_settings.LastInfoMode}, Moire={_settings.MoireFilterEnabled}, Sharpen={_settings.SharpenEnabled})");

            // [State] から前回の動作状態を復元
            _displayMode      = _settings.LastMode;
            _bindingDirection = _settings.LastBinding;
            _infoMode         = _settings.LastInfoMode;
            _firstSingle      = _settings.LastFirstSingle;
            _gifPlayMode      = _settings.LastGifPlayMode;
            if (_settings.AnimSpeedRemember)  // 既定は復元しない＝起動のたびに通常速度・順再生（F60）
            {
                _animSpeedAdj = _settings.LastAnimSpeed;
                _animReverse  = _settings.LastAnimReverse;
            }
            _isFullscreen     = _settings.LastIsFullscreen;
            _windowedLeft     = _settings.LastWindowedLeft;
            _windowedTop      = _settings.LastWindowedTop;
            _windowedWidth    = _settings.LastWindowedWidth;
            _windowedHeight   = _settings.LastWindowedHeight;

            // 情報パネルの初期 Visibility を適用
            InfoPanel.Visibility = _infoMode != InfoDisplayMode.Off ? Visibility.Visible : Visibility.Collapsed;
            // パネル幅を右20%に設定
            InfoStackPanel.MaxWidth = ActualWidth * 0.20;

            BuildActionMap();
            LoadFileList(initialFilePath);

            // ini 外部変更の自動再読み込み（F54, v0.8.6）: エディタから戻った時に発火
            Activated += Window_Activated;
            // 他のウィンドウへ移ると KeyUp が届かないので、押し続け中の速度変化をここで止める（F60）
            Deactivated += (s, e) => EndAllSpeedHold();
            StartupLog("ctor 完了");
        }

        // =========================================================
        // ファイルリスト構築
        // =========================================================

        private void LoadFileList(string initialFilePath)
        {
            if (string.IsNullOrEmpty(initialFilePath))
            {
                ShowError("使い方: ClipViewer.exe <ファイルパス>\n\nEsc で終了");
                return;
            }

            if (!File.Exists(LongPath.Fix(initialFilePath)))
            {
                ShowError($"ファイルが見つかりません:\n{initialFilePath}\n\nEsc で終了");
                return;
            }

            // アーカイブファイルは展開モードへ
            string initialExt = Path.GetExtension(initialFilePath).ToLowerInvariant();
            if (Array.IndexOf(_archiveExts, initialExt) >= 0)
            {
                LoadArchiveAsync(initialFilePath);
                return;
            }

            string directory = Path.GetDirectoryName(initialFilePath);

            // F18: .clip / .psd / .jpg / .jpeg / .png / .webp / .gif / .avif を対象とする
            _currentDirectory = directory;
            var allFiles = new List<string>();
            foreach (string ext in _viewerExtPatterns)
                allFiles.AddRange(Directory.GetFiles(LongPath.Fix(directory), ext));

            if (allFiles.Count == 0)
            {
                ShowError($"フォルダ内に表示可能なファイルが見つかりません:\n{directory}\n\nEsc で終了");
                return;
            }

            _clipFiles = allFiles;
            _clipFiles.Sort(NaturalSort.Comparer);
            StartupLog($"ファイル列挙完了: {_clipFiles.Count} 件 ({directory})");

            string normalizedInitial = Path.GetFullPath(initialFilePath);
            _currentIndex = _clipFiles.FindIndex(
                f => string.Equals(Path.GetFullPath(f), normalizedInitial, StringComparison.OrdinalIgnoreCase));

            if (_currentIndex < 0)
                _currentIndex = 0;

            ResetSpreadPhase();
            SeekFirstValid();
        }

        // =========================================================
        // ドラッグ&ドロップで開く（F56, v0.8.13）
        // 表示中のウィンドウへ画像 / アーカイブを落とすとその場で開き直す。
        // =========================================================

        private void Window_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = (PickDropTarget(e.Data) != null)
                ? DragDropEffects.Copy
                : DragDropEffects.None;
            e.Handled = true;
        }

        private void Window_Drop(object sender, DragEventArgs e)
        {
            e.Handled = true;
            string path = PickDropTarget(e.Data);
            if (path == null)
            {
                ShowNotification("エラー：対応していない形式です");
                return;
            }
            Activate();
            OpenPath(path);
        }

        /// <summary>
        /// ドロップされたデータから最初に開けるファイルを選ぶ。開けないものは無視する。
        /// 複数同時ドロップは自然順で先頭のファイルを対象にする
        /// （同フォルダの残りは通常どおり一覧に載るため、そこからページ送りできる）。
        /// </summary>
        private static string PickDropTarget(IDataObject data)
        {
            try
            {
                if (data == null || !data.GetDataPresent(DataFormats.FileDrop)) return null;
                var paths = data.GetData(DataFormats.FileDrop) as string[];
                if (paths == null || paths.Length == 0) return null;

                var candidates = paths.Where(p => !string.IsNullOrEmpty(p) && IsOpenableFile(p)).ToList();
                if (candidates.Count == 0) return null;
                candidates.Sort(NaturalSort.Comparer);
                return candidates[0];
            }
            catch { return null; }  // 他アプリからの独自形式など、解釈できないデータは黙って拒否
        }

        /// <summary>画像 or アーカイブとして開ける拡張子か。</summary>
        private static bool IsOpenableFile(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            return _viewerExts.Contains(ext) || Array.IndexOf(_archiveExts, ext) >= 0;
        }

        /// <summary>
        /// 別のファイルを開き直す（v0.8.13）。
        /// アーカイブ閲覧中に通常ファイルへ移る場合の後始末（閲覧位置の記録・一時フォルダ削除）も行う。
        /// </summary>
        private void OpenPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            if (!File.Exists(LongPath.Fix(path)))
            {
                ShowNotification("エラー：ファイルが見つかりません");
                return;
            }

            bool isArchive = Array.IndexOf(_archiveExts, Path.GetExtension(path).ToLowerInvariant()) >= 0;

            StopGifAnimation();
            _prefetchCts?.Cancel();

            // アーカイブ → 通常ファイルへ移る場合はここで後始末する
            // （アーカイブ → アーカイブは LoadArchiveAsync 側が同じ処理を行うので二重にやらない）
            if (!isArchive && _currentArchivePath != null)
            {
                SaveArchivePosition();
                CleanupTempDir();
                _currentArchivePath = null;
                RestoreBindingFromBook();  // 本（EPUB/PDF）の綴じ方向指定はその本の間だけ
            }

            // 新しい List に差し替えて、実行中の背景デコードの書き戻しを参照比較で無効化する
            // （ReloadCache と同じ手口。F55 の設計メモ参照）
            _clipFiles = new List<string>();
            ClearImageCaches();
            ClearNavHistory();
            _currentIndex = 0;
            ResetZoom();
            ErrorText.Visibility = Visibility.Collapsed;

            LoadFileList(path);
        }

        // =========================================================
        // アーカイブ展開（ZIP/CBZ/RAR/LZH/7z）
        // =========================================================

        /// <summary>
        /// アーカイブファイルを一時ディレクトリへ非同期展開し、完了後に表示を開始する。
        /// 展開中は "展開中..." メッセージを表示する。
        /// </summary>
        private void LoadArchiveAsync(string archivePath)
        {
            string archExt = Path.GetExtension(archivePath).ToLowerInvariant();
            bool   isPdf   = (archExt == ".pdf");
            ShowError((isPdf ? "PDFを読み込み中..." : "アーカイブを展開中...")
                    + $"\n{Path.GetFileName(archivePath)}");

            // 現在のアーカイブの表示位置を履歴に記録（F52、アーカイブ切替時）
            SaveArchivePosition();

            // 前回の一時ディレクトリを削除
            CleanupTempDir();

            // 今回の展開先を作成（一意なサブフォルダ名で衝突回避）
            string tempBase  = Path.Combine(Path.GetTempPath(), "ClipViewer");
            string uniqueId  = Guid.NewGuid().ToString("N").Substring(0, 8);
            string tempDir   = Path.Combine(tempBase,
                Path.GetFileNameWithoutExtension(archivePath) + "_" + uniqueId);
            Directory.CreateDirectory(tempDir);

            // EPUB も実体は ZIP なので遅延展開経路に乗せる（v0.8.17）
            bool   lazy    = (archExt == ".zip" || archExt == ".cbz" || archExt == ".epub");

            Task.Run(() =>
            {
                List<string> files = new List<string>();
                var entryMap = lazy ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) : null;
                var pdfMap   = isPdf ? new Dictionary<string, PdfImageSource.PageImage>(StringComparer.OrdinalIgnoreCase) : null;
                ZipArchive     zip = null;
                PdfImageSource pdf = null;
                long     stampLen  = 0;
                DateTime stampTime = DateTime.MinValue;
                string errorMsg = null;
                var epubDir = EpubReader.PageDirection.Unspecified;  // EPUB/PDF の綴じ方向（UIスレッドで適用）
                try
                {
                    if (isPdf)
                    {
                        // 画像PDF（F59, v0.8.21）: ページツリーを辿って「各ページの画像」の一覧だけ作る。
                        // 画像の取り出しは ZIP と同じく EnsureExtracted（オンデマンド）と背景スイープに任せる。
                        // 並びはPDFのページ順なので Sort しない
                        pdf = PdfImageSource.Open(LongPath.Fix(archivePath));
                        epubDir = pdf.Direction;
                        foreach (var page in pdf.Pages)
                        {
                            string destPath = Path.Combine(tempDir, page.FileName);
                            pdfMap[destPath] = page;
                            files.Add(destPath);
                        }
                    }
                    else if (lazy)
                    {
                        // 遅延展開（v0.8.4）: エントリ列挙のみで即表示を開始する。
                        // 実体化は EnsureExtracted（オンデマンド）と背景スイープに任せるため、
                        // 無圧縮ZIPの巨大アーカイブでも一瞬で開ける。
                        zip = OpenZipShared(LongPath.Fix(archivePath));

                        // EPUB は OPF の spine が読み順の正。ここで並び順リストを得て、
                        // 得られたらそれを採用する（自然順ソートはしない）。失敗時は従来列挙にフォールバック（v0.8.17）。
                        List<string> orderedEntries = (archExt == ".epub")
                            ? EpubReader.GetOrderedImageEntries(zip, out epubDir)
                            : null;

                        if (orderedEntries != null && orderedEntries.Count > 0)
                        {
                            foreach (string entryName in orderedEntries)
                            {
                                string safePath = SanitizeArchivePath(entryName);
                                if (string.IsNullOrEmpty(safePath)) continue;

                                string destPath = Path.Combine(tempDir, safePath);
                                if (entryMap.ContainsKey(destPath)) continue;  // サニタイズ衝突は先勝ち
                                entryMap[destPath] = entryName;
                                files.Add(destPath);
                            }
                            // OPF順を維持するため Sort しない
                        }
                        else
                        {
                            foreach (var entry in zip.Entries)
                            {
                                if (string.IsNullOrEmpty(entry.Name)) continue;
                                if (!_archiveImageExts.Contains(
                                        Path.GetExtension(entry.Name).ToLowerInvariant())) continue;

                                string safePath = SanitizeArchivePath(entry.FullName);
                                if (string.IsNullOrEmpty(safePath)) continue;

                                string destPath = Path.Combine(tempDir, safePath);
                                if (entryMap.ContainsKey(destPath)) continue;  // サニタイズ衝突は先勝ち
                                entryMap[destPath] = entry.FullName;
                                files.Add(destPath);
                            }
                            files.Sort(NaturalSort.Comparer);
                        }
                    }
                    else
                    {
                        // RAR/LZH/7z: 7z.exe による一括展開（従来どおり）
                        files = ExtractImages(archivePath, tempDir);
                    }

                    // 解放後に開き直す時の同一性確認用（開いている間は書き換え不可なので、ここで控えた値が正）
                    if (zip != null || pdf != null)
                    {
                        try
                        {
                            var fi = new FileInfo(LongPath.Fix(archivePath));
                            stampLen  = fi.Length;
                            stampTime = fi.LastWriteTimeUtc;
                        }
                        catch { stampLen = -1; }  // 控えられない → 解放後の開き直しはしない
                    }
                }
                catch (Exception ex)
                {
                    try { zip?.Dispose(); } catch { }
                    try { pdf?.Dispose(); } catch { }
                    zip      = null;
                    pdf      = null;
                    files    = new List<string>();
                    errorMsg = ex.Message;
                    try { Directory.Delete(tempDir, recursive: true); } catch { }
                }

                Dispatcher.Invoke(() =>
                {
                    if (errorMsg != null)
                    {
                        ShowError((isPdf ? "PDFを開けません:" : "アーカイブを展開できません:")
                                + $"\n{errorMsg}\n\nEsc で終了");
                        return;
                    }
                    if (files.Count == 0)
                    {
                        try { zip?.Dispose(); } catch { }
                        try { pdf?.Dispose(); } catch { }
                        ShowError((isPdf ? "PDF内に画像が見つかりません:" : "アーカイブ内に画像が見つかりません:")
                                + $"\n{Path.GetFileName(archivePath)}\n\nEsc で終了");
                        try { Directory.Delete(tempDir, recursive: true); } catch { }
                        return;
                    }

                    _currentArchivePath = archivePath;
                    _currentTempDir     = tempDir;
                    _clipFiles          = files;
                    _currentIndex       = 0;
                    lock (_zipLock)
                    {
                        _lazyZip        = zip;       // null = 遅延なし（7z系・PDF）
                        _zipEntryByPath = entryMap;
                        _lazyPdf        = pdf;       // null = PDFでない
                        _pdfPageByPath  = pdfMap;
                        _archiveReleased  = false;
                        _lazyArchivePath  = archivePath;
                        _archiveStampLen  = stampLen;
                        _archiveStampTime = stampTime;
                    }

                    // EPUB/PDF が綴じ方向を明示していれば、その向きへ自動で合わせる（v0.8.17 / PDFは v0.8.21）。
                    // 最初の描画前に反映し、実際に変わった時だけ通知。ini(LastBinding) は書き換えない（非永続）。
                    // 前の本の指定で一時的に変えていた向きは、まず利用者の向きへ戻す
                    // （旧実装は終了時にそのまま ini へ保存してしまい、「非永続」になっていなかった。v0.8.21 修正）
                    RestoreBindingFromBook();
                    string bindingNote = null;
                    if (epubDir != EpubReader.PageDirection.Unspecified)
                    {
                        var want = (epubDir == EpubReader.PageDirection.RightToLeft)
                            ? BindingDirection.Right : BindingDirection.Left;
                        if (_bindingDirection != want)
                        {
                            _bindingBeforeBook = _bindingDirection;
                            _bindingDirection  = want;
                            string src = isPdf ? "PDF" : "EPUB";
                            bindingNote = (want == BindingDirection.Right)
                                ? $"右綴じで開きました（{src}の指定）"
                                : $"左綴じで開きました（{src}の指定）";
                        }
                    }

                    // 履歴があれば前回の表示位置から再開（F52、機能ON時のみ）
                    string lastEntry = _settings.ArchiveHistoryEnabled
                        ? ArchiveHistory.Lookup(archivePath) : null;
                    if (lastEntry != null)
                    {
                        int resume = files.FindIndex(f => string.Equals(
                            GetTempRelativePath(f, tempDir), lastEntry,
                            StringComparison.OrdinalIgnoreCase));
                        if (resume > 0)
                        {
                            _currentIndex        = resume;
                            _resumeNotifyPending = true;
                        }
                    }

                    ClearImageCaches();
                    ClearNavHistory();
                    ResetSpreadPhase();
                    NormalizeAnchor();
                    SeekFirstValid();

                    if (_resumeNotifyPending)
                    {
                        _resumeNotifyPending = false;
                        ShowNotification("前回の位置から再開（Home で先頭へ）", 1.5);
                    }
                    else if (bindingNote != null)
                    {
                        ShowNotification(bindingNote, 1.5);
                    }

                    // 背景で残り全エントリを順次実体化（シークバー大ジャンプ・保存操作の先回り）
                    if (lazy)  StartLazyExtractionSweep(files, () => ReferenceEquals(_lazyZip, zip));
                    if (isPdf) StartLazyExtractionSweep(files, () => ReferenceEquals(_lazyPdf, pdf));
                });
            });
        }

        // =========================================================
        // 遅延展開（v0.8.4）
        // =========================================================

        /// <summary>
        /// 遅延展開対象のパスなら、その場でZIPから実体化する（実体化済み・対象外なら何もしない）。
        /// ファイル読み取りを行う処理の直前に呼ぶこと。UI/背景どちらのスレッドからも呼び出し可能。
        /// 「.part に展開 → 完成後リネーム」により、File.Exists=true は常に完全なファイルを意味する。
        /// </summary>
        private void EnsureExtracted(string path)
        {
            // 画像PDF（F59, v0.8.21）: そのページの画像を取り出して書き出す。
            // 未対応の圧縮形式（JPEG 2000 等）は NotSupportedException のまま上げ、
            // 読み込み側（BF06 の分類）で「壊れ扱い」＝再試行しない扱いにさせる
            var pdf  = _lazyPdf;
            var pmap = _pdfPageByPath;
            if (pdf != null && pmap != null && pmap.TryGetValue(path, out var page))
            {
                if (File.Exists(LongPath.Fix(path))) return;
                lock (_zipLock)
                {
                    if (File.Exists(LongPath.Fix(path))) return;
                    if (!ReferenceEquals(_lazyPdf, pdf)) return;  // PDF切替/終了済み → 中断
                    if (_archiveReleased) EnsureArchiveUnchanged();  // 解放後は一瞬開き直すので、別物になっていないか先に確認

                    Directory.CreateDirectory(LongPath.Fix(Path.GetDirectoryName(path)));
                    string part = path + ".part";
                    try
                    {
                        pdf.ExtractTo(page, LongPath.Fix(part));
                    }
                    catch
                    {
                        try { File.Delete(LongPath.Fix(part)); } catch { }
                        throw;
                    }
                    File.Move(LongPath.Fix(part), LongPath.Fix(path));
                }
                return;
            }

            var zip = _lazyZip;
            var map = _zipEntryByPath;
            if (zip == null || map == null) return;
            if (!map.TryGetValue(path, out string entryName)) return;  // 遅延対象外（通常ファイル等）
            if (File.Exists(LongPath.Fix(path))) return;

            lock (_zipLock)
            {
                if (File.Exists(LongPath.Fix(path))) return;
                if (!ReferenceEquals(_lazyZip, zip)) return;  // アーカイブ切替/終了済み → 中断

                if (_archiveReleased)
                {
                    // 解放後（v0.8.27）: 閉じた zip は使えないので、同じファイルのままか確認して一瞬だけ開き直す
                    EnsureArchiveUnchanged();
                    using (var z = OpenZipShared(LongPath.Fix(_lazyArchivePath)))
                        ExtractZipEntry(z, entryName, path);
                    return;
                }
                ExtractZipEntry(zip, entryName, path);
            }
        }

        /// <summary>ZIP エントリを「.part に展開 → 完成後リネーム」で path へ実体化する（無ければ何もしない）。</summary>
        private static void ExtractZipEntry(ZipArchive zip, string entryName, string path)
        {
            var entry = zip.GetEntry(entryName);
            if (entry == null) return;

            Directory.CreateDirectory(LongPath.Fix(Path.GetDirectoryName(path)));
            string part = path + ".part";
            entry.ExtractToFile(LongPath.Fix(part), overwrite: true);
            File.Move(LongPath.Fix(part), LongPath.Fix(path));
        }

        /// <summary>
        /// ZIP を読み取り専用で開く。開いている間も他のアプリから「名前変更・移動・削除」はできるよう
        /// FileShare.Delete を付ける（ZipFile.OpenRead は付けないので自前で開く。中身の書き換えは許さない。v0.8.27）。
        /// エントリ名の解釈は ZipFile.OpenRead と同じ（entryNameEncoding 未指定）。
        /// </summary>
        private static ZipArchive OpenZipShared(string path)
        {
            var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            try   { return new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: false); }
            catch { fs.Dispose(); throw; }
        }

        /// <summary>
        /// 解放済みアーカイブを開き直す前の確認。開いた時とサイズ・更新日時が違う（差し替え・書き換え）、
        /// または見つからない（名前変更・移動・削除）なら IOException。
        /// IOException は BF06 の分類で「一時的な失敗」になり、ページは壊れ扱いにならない。_zipLock 下で呼ぶ。
        /// </summary>
        private void EnsureArchiveUnchanged()
        {
            if (_lazyArchivePath == null || _archiveStampLen < 0)
                throw new IOException("アーカイブの同一性を確認できないため取り出しません");
            var fi = new FileInfo(LongPath.Fix(_lazyArchivePath));
            if (!fi.Exists)
                throw new FileNotFoundException("アーカイブが見つかりません（名前変更・移動・削除）", _lazyArchivePath);
            if (fi.Length != _archiveStampLen || fi.LastWriteTimeUtc != _archiveStampTime)
                throw new IOException("アーカイブが開いた後に変更されたため取り出しません");
        }

        /// <summary>
        /// ファイル先頭 count バイトを読む。未展開の遅延ZIPエントリは実体化せず
        /// アーカイブから直接読む（WebPアニメ判定等のヘッダスニッフ用・低コスト）。
        /// 読めなければ null。
        /// </summary>
        private byte[] ReadFileHead(string path, int count)
        {
            try
            {
                // 解放後（v0.8.27）は閉じた zip から直接読めないので、通常どおり実体化してから読む
                if (_archiveReleased && !File.Exists(LongPath.Fix(path)))
                    EnsureExtracted(path);

                if (File.Exists(LongPath.Fix(path)))
                {
                    var buf = new byte[count];
                    int n;
                    using (var fs = new FileStream(LongPath.Fix(path), FileMode.Open, FileAccess.Read, FileShare.Read))
                        n = fs.Read(buf, 0, count);
                    if (n < count) Array.Resize(ref buf, Math.Max(0, n));
                    return buf;
                }

                var zip = _lazyZip;
                var map = _zipEntryByPath;
                if (zip != null && map != null && map.TryGetValue(path, out string entryName))
                {
                    lock (_zipLock)
                    {
                        if (!ReferenceEquals(_lazyZip, zip)) return null;
                        if (_archiveReleased) return null;  // 閉じた後（上で実体化できなかった）
                        var entry = zip.GetEntry(entryName);
                        if (entry == null) return null;
                        var buf = new byte[count];
                        int total = 0, n;
                        using (var s = entry.Open())
                            while (total < count && (n = s.Read(buf, total, count - total)) > 0) total += n;
                        if (total < count) Array.Resize(ref buf, total);
                        return buf;
                    }
                }
            }
            catch { }
            return null;
        }

        /// <summary>
        /// 遅延展開の背景スイープ。先頭から順に全エントリを実体化しておく。
        /// アーカイブが切り替わったら stillCurrent が false になり自動中断する（ZIP/PDF 共通）。
        /// 最後まで回り切ったらアーカイブ本体を閉じてロックを外す（v0.8.27）。
        /// 展開に失敗したページがあっても閉じる（そのページは必要になった時に一瞬開き直して再挑戦する）。
        /// </summary>
        private void StartLazyExtractionSweep(List<string> files, Func<bool> stillCurrent)
        {
            Task.Run(() =>
            {
                Thread.Sleep(1000);  // 初回表示・アニメデコードにIOを譲る
                foreach (string f in files)
                {
                    if (!stillCurrent()) return;
                    try { EnsureExtracted(f); } catch { }
                }
                ReleaseArchiveFile(stillCurrent);
            });
        }

        /// <summary>
        /// 全ページ展開済みのアーカイブ本体を閉じる（v0.8.27）。以後は他のアプリから上書きもできる。
        /// _lazyZip/_lazyPdf は同一性判定に使うので参照は残す（ZipArchive は破棄済み、PDF は解析結果を保持）。
        /// </summary>
        private void ReleaseArchiveFile(Func<bool> stillCurrent)
        {
            string name;
            lock (_zipLock)
            {
                if (!stillCurrent() || _archiveReleased) return;
                try { _lazyZip?.Dispose(); } catch { }
                try { _lazyPdf?.ReleaseFile(); } catch { }
                _archiveReleased = true;
                name = Path.GetFileName(_lazyArchivePath ?? "");
            }
            StartupLog("アーカイブ解放（全ページ展開済み）: " + name);
        }

        /// <summary>アーカイブモード中なら現在の表示位置を履歴に記録する（F52）。機能OFF時は何もしない。</summary>
        private void SaveArchivePosition()
        {
            if (!_settings.ArchiveHistoryEnabled) return;
            if (_currentArchivePath == null) return;
            if (_currentIndex < 0 || _currentIndex >= _clipFiles.Count) return;
            ArchiveHistory.Record(_currentArchivePath,
                GetTempRelativePath(_clipFiles[_currentIndex], _currentTempDir),
                _settings.ArchiveHistoryCount);
        }

        // アーカイブ履歴機能 ON/OFF（キーは ini の ToggleArchiveHistory で割り当て。トグル時に即 ini 保存）
        private void ToggleArchiveHistory()
        {
            _settings.ArchiveHistoryEnabled = !_settings.ArchiveHistoryEnabled;
            ShowNotification("アーカイブ履歴: " + (_settings.ArchiveHistoryEnabled ? "ON" : "OFF"), 1.0);
            PersistStateNow();
        }

        /// <summary>展開先一時ディレクトリからの相対パスを返す（履歴の照合キー）。</summary>
        private static string GetTempRelativePath(string fullPath, string tempDir)
        {
            if (string.IsNullOrEmpty(tempDir)) return Path.GetFileName(fullPath);
            string full    = Path.GetFullPath(fullPath);
            string baseDir = Path.GetFullPath(tempDir).TrimEnd('\\') + "\\";
            return full.StartsWith(baseDir, StringComparison.OrdinalIgnoreCase)
                ? full.Substring(baseDir.Length)
                : Path.GetFileName(fullPath);
        }

        /// <summary>
        /// アーカイブから画像ファイルのみを展開してパスリストを返す。
        /// ZIP/CBZ は System.IO.Compression を使用。
        /// RAR/LZH/7z は 7z.exe（7-Zip）を外部プロセスで呼び出す。
        /// バックグラウンドスレッドから呼び出し可能。
        /// </summary>
        private static List<string> ExtractImages(string archivePath, string destDir)
        {
            string ext = Path.GetExtension(archivePath).ToLowerInvariant();

            var imageExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                { ".jpg", ".jpeg", ".png", ".webp", ".gif", ".avif" };

            if (ext == ".zip" || ext == ".cbz")
            {
                // 組み込みライブラリで展開（追加依存なし）
                using (var zip = ZipFile.OpenRead(LongPath.Fix(archivePath)))
                {
                    foreach (var entry in zip.Entries)
                    {
                        if (string.IsNullOrEmpty(entry.Name)) continue;
                        if (!imageExts.Contains(
                                Path.GetExtension(entry.Name).ToLowerInvariant())) continue;

                        string safePath = SanitizeArchivePath(entry.FullName);
                        if (string.IsNullOrEmpty(safePath)) continue;

                        string destPath = Path.Combine(destDir, safePath);
                        Directory.CreateDirectory(LongPath.Fix(Path.GetDirectoryName(destPath)));
                        entry.ExtractToFile(LongPath.Fix(destPath), overwrite: true);
                    }
                }
            }
            else
            {
                // RAR / LZH / 7z: 7-Zip CLI で展開
                string sevenZip = Find7ZipExe();
                if (sevenZip == null)
                    throw new Exception(
                        "7-Zip が見つかりません。\n"
                      + "https://www.7-zip.org/ からインストールしてください。\n"
                      + "（.rar / .lzh / .7z の展開に必要です）");

                var psi = new ProcessStartInfo(sevenZip,
                    $"x \"{archivePath}\" -o\"{destDir}\" -y")
                {
                    WindowStyle     = ProcessWindowStyle.Hidden,
                    CreateNoWindow  = true,
                    UseShellExecute = false
                };
                using (var p = Process.Start(psi))
                    p.WaitForExit();
            }

            // 展開されたファイルから画像のみ収集
            var files = new List<string>();
            foreach (string f in Directory.GetFiles(destDir, "*.*", SearchOption.AllDirectories))
                if (imageExts.Contains(Path.GetExtension(f).ToLowerInvariant()))
                    files.Add(f);

            files.Sort(NaturalSort.Comparer);
            return files;
        }

        /// <summary>
        /// 7z.exe のパスを検索して返す。見つからない場合は null。
        /// </summary>
        private static string Find7ZipExe()
        {
            // 一般的なインストール先を確認
            var candidates = new[]
            {
                @"C:\Program Files\7-Zip\7z.exe",
                @"C:\Program Files (x86)\7-Zip\7z.exe",
            };
            foreach (string c in candidates)
                if (File.Exists(c)) return c;

            // PATH 環境変数も確認
            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string dir in pathEnv.Split(';'))
            {
                try
                {
                    string full = Path.Combine(dir.Trim(), "7z.exe");
                    if (File.Exists(full)) return full;
                }
                catch { }
            }
            return null;
        }

        /// <summary>
        /// アーカイブエントリのパスを OS の安全なパスに変換する。
        /// パストラバーサル（../）除去・無効文字をアンダースコアに置換。
        /// </summary>
        private static string SanitizeArchivePath(string entryPath)
        {
            if (string.IsNullOrEmpty(entryPath)) return string.Empty;

            entryPath = entryPath.Replace('/', Path.DirectorySeparatorChar)
                                 .Replace('\\', Path.DirectorySeparatorChar);

            char[]     invalid   = Path.GetInvalidFileNameChars();
            var        safeParts = new List<string>();

            foreach (string part in entryPath.Split(Path.DirectorySeparatorChar))
            {
                if (part.Length == 0 || part == ".." || part == ".") continue;
                var sb = new StringBuilder(part.Length);
                foreach (char c in part)
                    sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
                safeParts.Add(sb.ToString());
            }

            return string.Join(Path.DirectorySeparatorChar.ToString(), safeParts);
        }

        /// <summary>現在の一時展開ディレクトリを削除してフィールドをクリアする。</summary>
        /// <summary>
        /// %TEMP%\ClipViewer 配下の古い展開フォルダを削除する（強制終了等の残骸対策、v0.8.4）。
        /// 24時間以内のフォルダと自プロセスの現行フォルダは残す（多重起動中の他インスタンスを保護）。
        /// startup.log などフォルダ直下のファイルには触れない。
        /// </summary>
        private void CleanupStaleTempDirs()
        {
            try
            {
                string baseDir = Path.Combine(Path.GetTempPath(), "ClipViewer");
                if (!Directory.Exists(baseDir)) return;
                foreach (string d in Directory.GetDirectories(baseDir))
                {
                    try
                    {
                        if (string.Equals(d, _currentTempDir, StringComparison.OrdinalIgnoreCase)) continue;
                        if (Directory.GetLastWriteTimeUtc(d) > DateTime.UtcNow.AddHours(-24)) continue;
                        Directory.Delete(d, recursive: true);
                    }
                    catch { /* 使用中フォルダ等は無視 */ }
                }
            }
            catch { }
        }

        private void CleanupTempDir()
        {
            // 遅延展開中のZIPを閉じる（オンデマンド展開・背景スイープは参照不一致で自動中断する）
            lock (_zipLock)
            {
                try { _lazyZip?.Dispose(); } catch { }
                _lazyZip        = null;
                _zipEntryByPath = null;
                try { _lazyPdf?.Dispose(); } catch { }
                _lazyPdf        = null;
                _pdfPageByPath  = null;
                _archiveReleased = false;
                _lazyArchivePath = null;
            }

            if (_currentTempDir != null && Directory.Exists(_currentTempDir))
            {
                try { Directory.Delete(_currentTempDir, recursive: true); }
                catch { /* ロック中は無視 */ }
            }
            _currentTempDir = null;
        }

        private void SeekFirstValid()
        {
            int start = _currentIndex;
            int count = _clipFiles.Count;

            for (int i = 0; i < count; i++)
            {
                int idx = (start + i) % count;
                if (LoadImage(idx) != null)
                {
                    _currentIndex = idx;
                    ClearNavHistory();
                    NormalizeAnchor();
                    DisplayCurrent();
                    return;
                }
            }

            ShowError("表示できるファイルがありません。\n\nEsc で終了");
        }

        // =========================================================
        // 画像表示
        // =========================================================

        private void DisplayCurrent()
        {
            // 再生識別子（F61）: 識別子付きファイルから別のファイルへ移ったら、入る前の状態へ戻す
            LeaveAnimIdent((_currentIndex >= 0 && _currentIndex < _clipFiles.Count) ? _clipFiles[_currentIndex] : null);

            if (_clipFiles.Count == 0) return;

            ErrorText.Visibility = Visibility.Collapsed;

            StopGifAnimation();

            // フィルタ設定・表示条件が変わっていたらキャッシュを作り直す（F49/F50）
            string sig = BuildFilterSignature();
            if (sig != _filterSignature)
            {
                _filterSignature = sig;
                lock (_cacheLock) { _imageCache.Clear(); }
            }

            EvictCache(_currentIndex);

            // SpreadStepSize がすべての単独表示条件を包括する:
            //   単ページモード / firstSingle+先頭 / 最終ページ / 横長 / 次が横長
            if (_displayMode == DisplayMode.Single || SpreadStepSize(_currentIndex) == 1)
                DisplaySingle();
            else
            {
                _spreadPhase = _currentIndex & 1;  // 2枚並べた時だけ位相を更新（v0.8.18）
                DisplaySpread();
            }

            UpdateInfoPanel();

            // 先読み開始（起動中はウィンドウ表示優先で Loaded 後に開始）。
            // 現在ファイルのアニメ初回フレームをデコード中の場合は、
            // CPU/ディスクをそちらに集中させるため確定まで先読みを保留する（v0.8.2）。
            if (_uiReady) StartPrefetchSmart();

            if (_seekBarShown) UpdateSeekBarVisual(_currentIndex, showLabel: false);

            if (!_startupDisplayLogged)
            {
                _startupDisplayLogged = true;
                StartupLog($"初回表示完了 idx={_currentIndex}");
            }
        }

        // ---- 単ページ表示 ----
        private void DisplaySingle()
        {
            SpreadGrid.Visibility  = Visibility.Collapsed;
            SingleImage.Visibility = Visibility.Visible;
            SingleImage.Source     = LoadImageForDisplay(_currentIndex); // まず最初のフレームを静止表示

            // アニメーション処理（v0.8.2 プログレッシブ化）:
            // フレームは背景スレッドでデコードし、先頭フレームが用意でき次第
            // OnAnimFramesReady 経由で再生を開始する（UIをブロックしない）。
            if (_currentIndex >= 0 && _currentIndex < _clipFiles.Count)
            {
                string ext = Path.GetExtension(_clipFiles[_currentIndex]).ToLowerInvariant();
                if (ext == ".gif" || ext == ".webp")
                {
                    if (IsAnimatedGif(_currentIndex))
                        StartGifAnimation(_currentIndex, SingleImage);  // デコード済み/進行中 → 即再生
                    else
                        EnsureAnimFrames(_currentIndex, _clipFiles[_currentIndex], ext);
                }
            }
        }

        // ---- 見開き表示 ----
        // DisplayCurrent から SpreadStepSize==2 のときのみ呼ばれる。
        // 単独表示への分岐は DisplayCurrent 側で完結しているため、ここでは常に2ページ表示する。
        private void DisplaySpread()
        {
            SingleImage.Visibility = Visibility.Collapsed;
            SpreadGrid.Visibility  = Visibility.Visible;

            int leftIdx, rightIdx;
            ResolveSpreadIndices(out leftIdx, out rightIdx);

            LeftImage.Source  = (leftIdx  >= 0) ? LoadImageForDisplay(leftIdx)  : null;
            RightImage.Source = (rightIdx >= 0) ? LoadImageForDisplay(rightIdx) : null;

            // 未分類の .gif / .webp があれば背景でアニメ判定し、確定次第 DisplayCurrent を再呼び出し
            TriggerAnimationCheckForSpread();
        }

        /// <summary>
        /// 見開き表示時に .gif / .webp ファイルの「アニメか否か」を背景スレッドで判定する。
        /// 判定済み（_knownAnimated / _knownStatic）のファイルはスキップ。
        /// アニメと判明した場合は Dispatcher 経由で DisplayCurrent() を再呼び出しして単独表示に切替える。
        /// </summary>
        private void TriggerAnimationCheckForSpread()
        {
            int idx  = _currentIndex;
            int next = (idx + 1 < _clipFiles.Count) ? idx + 1 : -1;

            var toCheck = new List<int>();
            lock (_cacheLock)
            {
                if (IsAnimExtFile(idx) && !_knownAnimated.Contains(idx) && !_knownStatic.Contains(idx))
                    toCheck.Add(idx);
                if (next >= 0 && IsAnimExtFile(next) && !_knownAnimated.Contains(next) && !_knownStatic.Contains(next))
                    toCheck.Add(next);
            }

            if (toCheck.Count == 0) return;

            List<string> files = _clipFiles;
            Task.Run(() =>
            {
                bool needRedraw = false;
                foreach (int i in toCheck)
                {
                    bool animated = DetectAnimation(i, files);
                    lock (_cacheLock)
                    {
                        if (animated)
                        {
                            if (!_knownAnimated.Contains(i)) { _knownAnimated.Add(i); needRedraw = true; }
                        }
                        else
                        {
                            _knownStatic.Add(i);
                        }
                    }
                }
                if (needRedraw)
                {
                    Dispatcher.Invoke(() =>
                    {
                        // ファイルリストが変わっていなければ再描画（単独表示へ自動切替）
                        if (ReferenceEquals(_clipFiles, files))
                            DisplayCurrent();
                    });
                }
            });
        }

        /// <summary>
        /// 指定インデックスのファイルが「アニメーション画像（2フレーム以上）」かどうかを判定する。
        /// ピクセルデータはデコードせずフレーム数のみチェック（軽量）。
        /// バックグラウンドスレッドから呼び出し可能。
        /// </summary>
        private bool DetectAnimation(int idx, List<string> files)
        {
            string path = files[idx];
            string ext  = Path.GetExtension(path).ToLowerInvariant();
            try
            {
                EnsureExtracted(path);  // 遅延展開ZIPのエントリなら実体化（v0.8.4）

                if (ext == ".gif")
                {
                    // GifBitmapDecoder はメタデータ読み取りのみ（ピクセルデコードなし）で軽量
                    using (var fs = File.OpenRead(LongPath.Fix(path)))
                    {
                        var dec = new GifBitmapDecoder(fs,
                            BitmapCreateOptions.DelayCreation,
                            BitmapCacheOption.None);
                        return dec.Frames.Count > 1;
                    }
                }
                else if (ext == ".webp")
                {
                    // WebPAnimDecoderGetInfo のみ呼び出し（GetNext は呼ばない = フレームデコードなし）
                    byte[]   data = File.ReadAllBytes(LongPath.Fix(path));
                    GCHandle pin  = GCHandle.Alloc(data, GCHandleType.Pinned);
                    try
                    {
                        var webpData = new WebPData
                        {
                            bytes = pin.AddrOfPinnedObject(),
                            size  = (UIntPtr)data.Length
                        };
                        var opts = new WebPAnimDecoderOptions { color_mode = 3, use_threads = 0 };
                        IntPtr dec = WebPAnimDecoderNew(ref webpData, ref opts, WebPDemuxAbiVersion);
                        if (dec == IntPtr.Zero) return false;
                        try
                        {
                            return WebPAnimDecoderGetInfo(dec, out WebPAnimInfo info) != 0
                                && info.frame_count > 1;
                        }
                        finally { WebPAnimDecoderDelete(dec); }
                    }
                    finally { pin.Free(); }
                }
            }
            catch { }
            return false;
        }

        /// <summary>指定インデックスのファイルが .gif または .webp 拡張子かどうかを返す（高速）。</summary>
        private bool IsAnimExtFile(int idx)
        {
            if (idx < 0 || idx >= _clipFiles.Count) return false;
            string ext = Path.GetExtension(_clipFiles[idx]).ToLowerInvariant();
            return ext == ".gif" || ext == ".webp";
        }

        /// <summary>
        /// 見開き時の左右インデックスを解決する。
        /// _currentIndex を起点に (_currentIndex, _currentIndex+1) をペアとする。
        /// </summary>
        private void ResolveSpreadIndices(out int leftIdx, out int rightIdx)
        {
            int count     = _clipFiles.Count;
            int secondIdx = (_currentIndex + 1 < count) ? _currentIndex + 1 : -1;

            if (_bindingDirection == BindingDirection.Right)
            {
                rightIdx = _currentIndex;
                leftIdx  = secondIdx;
            }
            else
            {
                leftIdx  = _currentIndex;
                rightIdx = secondIdx;
            }
        }

        // =========================================================
        // 情報パネル更新（F13/F14）
        // =========================================================

        private void UpdateInfoPanel()
        {
            if (_infoMode == InfoDisplayMode.Off || _clipFiles.Count == 0)
                return;

            // SpreadStepSize がすべての単独表示条件（firstSingle+先頭 / 最終 / 横長）を包括
            bool isSingleDisplay =
                (_displayMode == DisplayMode.Single) ||
                (_displayMode == DisplayMode.Spread && SpreadStepSize(_currentIndex) == 1);

            string displayFileName;
            string pageNum;
            int    detailFileIdx;

            if (isSingleDisplay)
            {
                displayFileName = Path.GetFileName(_clipFiles[_currentIndex]);
                pageNum         = $"{_currentIndex + 1} / {_clipFiles.Count}";
                detailFileIdx   = _currentIndex;
            }
            else
            {
                // F17: 見開き時は右ページのファイル名を表示
                int leftIdx, rightIdx;
                ResolveSpreadIndices(out leftIdx, out rightIdx);
                int nameIdx = (rightIdx >= 0) ? rightIdx : leftIdx;
                displayFileName = (nameIdx >= 0)
                    ? Path.GetFileName(_clipFiles[nameIdx])
                    : Path.GetFileName(_clipFiles[_currentIndex]);
                pageNum       = BuildPageNumberText();
                detailFileIdx = (nameIdx >= 0) ? nameIdx : _currentIndex;
            }

            InfoFileName.Text   = displayFileName;
            InfoPageNumber.Text = pageNum;
            InfoZoom.Text       = BuildZoomText(detailFileIdx);

            RefreshAnimFrameInfo();
            UpdateTransformInfo();

            bool detailed = (_infoMode == InfoDisplayMode.Detailed);
            var detailVis = detailed ? Visibility.Visible : Visibility.Collapsed;
            InfoPixelSize.Visibility = detailVis;
            InfoFullPath.Visibility  = detailVis;
            InfoExif.Visibility      = detailVis;

            if (detailed)
                UpdateDetailedInfo(detailFileIdx);
        }

        /// <summary>
        /// 見開き表示時のページ番号テキストを返す。
        /// 例: "3 - 4 / 20"
        /// </summary>
        private string BuildPageNumberText()
        {
            int total = _clipFiles.Count;
            int leftIdx, rightIdx;
            ResolveSpreadIndices(out leftIdx, out rightIdx);

            int pageA = (leftIdx  >= 0) ? leftIdx  + 1 : -1;
            int pageB = (rightIdx >= 0) ? rightIdx + 1 : -1;

            if (pageA >= 0 && pageB >= 0)
            {
                int lo = Math.Min(pageA, pageB);
                int hi = Math.Max(pageA, pageB);
                return $"{lo} - {hi} / {total}";
            }
            else if (pageA >= 0) return $"{pageA} / {total}";
            else if (pageB >= 0) return $"{pageB} / {total}";
            else                 return $"? / {total}";
        }

        /// <summary>
        /// 明示的な左右インデックスで情報パネルを更新する。
        /// SingleStep 表示時に使用。
        /// </summary>
        private void UpdateInfoPanelWithIndices(int leftIdx, int rightIdx)
        {
            if (_infoMode == InfoDisplayMode.Off || _clipFiles.Count == 0) return;

            int total = _clipFiles.Count;

            int nameIdx = (rightIdx >= 0) ? rightIdx
                        : (leftIdx  >= 0) ? leftIdx
                        : _currentIndex;
            InfoFileName.Text = Path.GetFileName(_clipFiles[nameIdx]);

            int pageA = leftIdx  >= 0 ? leftIdx  + 1 : -1;
            int pageB = rightIdx >= 0 ? rightIdx + 1 : -1;

            if (pageA >= 0 && pageB >= 0)
                InfoPageNumber.Text = $"{Math.Min(pageA, pageB)} - {Math.Max(pageA, pageB)} / {total}";
            else if (pageB >= 0)
                InfoPageNumber.Text = $"{pageB} / {total}";
            else if (pageA >= 0)
                InfoPageNumber.Text = $"{pageA} / {total}";
            else
                InfoPageNumber.Text = $"? / {total}";

            InfoZoom.Text = BuildZoomText(nameIdx);

            bool detailed = (_infoMode == InfoDisplayMode.Detailed);
            var detailVis = detailed ? Visibility.Visible : Visibility.Collapsed;
            InfoPixelSize.Visibility = detailVis;
            InfoFullPath.Visibility  = detailVis;
            InfoExif.Visibility      = detailVis;

            RefreshAnimFrameInfo();
            UpdateTransformInfo();

            if (detailed)
                UpdateDetailedInfo(nameIdx >= 0 ? nameIdx : _currentIndex);
        }

        /// <summary>Detailed モード時の追加情報（ピクセルサイズ・パス・EXIF）を更新する。</summary>
        private void UpdateDetailedInfo(int fileIdx)
        {
            string path = _clipFiles[fileIdx];

            // ピクセルサイズ：表示中のソースから取得（フィルタ適用時は 原寸 → 表示サイズ を併記）
            BitmapSource src = (SingleImage.Visibility == Visibility.Visible)
                ? SingleImage.Source as BitmapSource
                : (RightImage.Source ?? LeftImage.Source) as BitmapSource;
            if (src == null)
            {
                InfoPixelSize.Text = "";
            }
            else
            {
                int[] orig;
                lock (_cacheLock) { _srcSizeCache.TryGetValue(fileIdx, out orig); }
                InfoPixelSize.Text =
                    (orig != null && (orig[0] != src.PixelWidth || orig[1] != src.PixelHeight))
                    ? $"{orig[0]} × {orig[1]} px → {src.PixelWidth} × {src.PixelHeight} px (フィルタ適用)"
                    : $"{src.PixelWidth} × {src.PixelHeight} px";
            }

            // フルパス。アーカイブ閲覧中は一時展開先（%TEMP% 配下）を出しても情報にならないため、
            // 参照元アーカイブと、その中での位置を表示する（v0.8.14）
            InfoFullPath.Text = (_currentArchivePath != null)
                ? _currentArchivePath + Environment.NewLine
                  + "└ " + GetTempRelativePath(path, _currentTempDir)
                : path;

            // EXIF
            InfoExif.Text = ReadExifSummary(path);
        }

        /// <summary>
        /// JPEG / PNG 等から EXIF メタデータを簡易取得する。
        ///
        /// 🚨 各項目は必ず切り詰めること: AI生成画像（Stable Diffusion / ComfyUI 等）は
        /// メタデータに数百KB級のプロンプト/ワークフローJSONを埋め込むことがあり、
        /// 長文をそのまま TextBlock(TextWrapping=Wrap) に流すとレイアウト処理で
        /// UIスレッドが数十秒フリーズする（起動遅延問題の根本原因だった・2026/07/10判明）。
        /// </summary>
        private string ReadExifSummary(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".clip" || ext == ".psd") return "";

            try
            {
                EnsureExtracted(path);  // 遅延展開ZIPのエントリなら実体化（v0.8.4）

                using (var stream = new FileStream(LongPath.Fix(path), FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    var decoder = BitmapDecoder.Create(
                        stream,
                        BitmapCreateOptions.None,
                        BitmapCacheOption.None);
                    if (decoder.Frames.Count == 0) return "";
                    var meta = decoder.Frames[0].Metadata as BitmapMetadata;
                    if (meta == null) return "";

                    var sb = new StringBuilder();
                    try { if (!string.IsNullOrEmpty(meta.DateTaken))   sb.Append($"撮影日: {Truncate(meta.DateTaken, 40)}  "); } catch { }
                    try { if (!string.IsNullOrEmpty(meta.CameraModel)) sb.Append($"機種: {Truncate(meta.CameraModel, 60)}  "); } catch { }
                    // AI生成画像のプロンプト/ワークフローは Title（EXIF ImageDescription）に
                    // 入っていることが多い（ComfyUI 等）。Comment と同枠の 800 字まで表示する。
                    try { if (!string.IsNullOrEmpty(meta.Title))       sb.Append($"タイトル: {Truncate(meta.Title, 800)}  "); } catch { }
                    try { if (!string.IsNullOrEmpty(meta.Comment))     sb.Append($"コメント: {Truncate(meta.Comment, 800)}  "); } catch { }
                    string result = sb.ToString().TrimEnd();
                    return result.Length > 0 ? Truncate(result, 1000) : "(EXIF なし)";
                }
            }
            catch { return ""; }
        }

        /// <summary>表示用文字列を最大 max 文字に切り詰める（超過分は「…」）。</summary>
        private static string Truncate(string s, int max)
            => (s != null && s.Length > max) ? s.Substring(0, max) + "…" : s;

        /// <summary>アニメ再生フレーム表示を更新する（v0.8.5。再生ティックから値渡しで呼ぶ低コスト版）。</summary>
        private void UpdateAnimFrameInfo(int current, int total)
        {
            if (_infoMode == InfoDisplayMode.Off)
            {
                if (InfoAnimFrame.Visibility != Visibility.Collapsed)
                    InfoAnimFrame.Visibility = Visibility.Collapsed;
                return;
            }
            InfoAnimFrame.Text = $"フレーム: {current} / {total}";
            if (InfoAnimFrame.Visibility != Visibility.Visible)
                InfoAnimFrame.Visibility = Visibility.Visible;
        }

        /// <summary>
        /// アニメ再生モード・一時停止の情報表示を更新する（v0.8.8）。
        /// アニメ表示中かつ情報表示ONなら「再生モード」を必ず表示し、一時停止中のみ「一時停止中」を追加。
        /// 並びは フレーム → 再生モード → 一時停止（XAMLの定義順）。
        /// </summary>
        private void UpdateAnimStatusInfo()
        {
            if (_gifCurrentIdx < 0 || _infoMode == InfoDisplayMode.Off)
            {
                InfoAnimMode.Visibility  = Visibility.Collapsed;
                InfoAnimPause.Visibility = Visibility.Collapsed;
                InfoAnimSpeed.Visibility = Visibility.Collapsed;
                return;
            }

            string mode;
            if (_gifForceLoop)
                mode = _gifLoopLimit > 0
                    ? $"再生モード: ループ {Math.Min(_gifLoopCount + 1, _gifLoopLimit)}/{_gifLoopLimit}回→自動遷移"
                    : "再生モード: ループ固定（_loop）";
            else
                mode = _gifPlayMode == GifPlayMode.Loop
                    ? "再生モード: 無限ループ"
                    : (_identOnceShown ? "再生モード: 1ループ→自動遷移（_once）" : "再生モード: 1ループ→自動遷移");
            InfoAnimMode.Text       = mode;
            InfoAnimMode.Visibility = Visibility.Visible;

            InfoAnimPause.Text       = "一時停止中";
            InfoAnimPause.Visibility = _gifPaused ? Visibility.Visible : Visibility.Collapsed;

            // 再生速度・逆再生（F60）は通常から外れているときだけ表示する。
            // 再生識別子（F61）で決めた値は、通常どおり（_s100・_forw）でも「ファイル指定」として出す
            bool showSpeed = (int)Math.Round(_animSpeedAdj) != 0 || _identSpeedShown;
            bool showDir   = _animReverse || _identDirShown;
            if (showSpeed || showDir)
            {
                string text = showSpeed ? AnimSpeedText(_animSpeedAdj) : "";
                if (showDir) text += (text.Length > 0 ? "・" : "") + (_animReverse ? "逆再生" : "順再生");
                // どれがファイル指定かは2行目に短くまとめる（1行に入れるとパネル幅を超えるため）
                var marks = new List<string>();
                if (_identSpeedShown) marks.Add("速度");
                if (_identDirShown)   marks.Add("向き");
                if (marks.Count > 0) text += "\n（ファイル指定: " + string.Join("・", marks) + "）";
                InfoAnimSpeed.Text       = text;
                InfoAnimSpeed.Visibility = Visibility.Visible;
            }
            else InfoAnimSpeed.Visibility = Visibility.Collapsed;
        }

        /// <summary>アニメ再生フレーム表示を現在状態から更新する（パネル再構築時用）。非再生時は非表示。</summary>
        private void RefreshAnimFrameInfo()
        {
            UpdateAnimStatusInfo();
            if (_gifCurrentIdx < 0)
            {
                InfoAnimFrame.Visibility = Visibility.Collapsed;
                return;
            }
            BitmapSource[] frames;
            lock (_cacheLock) { _gifFrameCache.TryGetValue(_gifCurrentIdx, out frames); }
            if (frames == null)
            {
                InfoAnimFrame.Visibility = Visibility.Collapsed;
                return;
            }
            UpdateAnimFrameInfo(_gifFrameIndex + 1, frames.Length);
        }

        /// <summary>回転・反転ステータス表示を更新する（v0.8.5）。無変換時は非表示。</summary>
        private void UpdateTransformInfo()
        {
            if (_infoMode == InfoDisplayMode.Off || (_rotationAngle == 0 && !_flipH && !_flipV))
            {
                InfoTransform.Visibility = Visibility.Collapsed;
                return;
            }
            var parts = new List<string>();
            if (_rotationAngle != 0) parts.Add($"回転 {_rotationAngle}°");
            if (_flipH && _flipV)    parts.Add("反転 左右+上下");
            else if (_flipH)         parts.Add("反転 左右");
            else if (_flipV)         parts.Add("反転 上下");
            InfoTransform.Text       = string.Join(" / ", parts);
            InfoTransform.Visibility = Visibility.Visible;
        }

        /// <summary>
        /// ズーム率の表示文字列を作る（v0.8.0改良）。
        /// % は「オリジナル画像の原寸 = 100%」とした実表示倍率。
        /// Fit 時は "Fit (63%)" のように縮小倍率を併記する。
        /// 原寸が未取得（起動直後・読込失敗）のときは従来の Fit 基準表記にフォールバック。
        /// </summary>
        private string BuildZoomText(int fileIdx)
        {
            // ビューポート未確定（起動直後）では正しい倍率を計算できないためフォールバック
            double pct = 0;
            if (fileIdx >= 0 && _viewportPxW > 0 && _viewportPxH > 0)
            {
                int[] src = null;
                lock (_cacheLock) { _srcSizeCache.TryGetValue(fileIdx, out src); }
                if (src != null && src[0] > 0 && src[1] > 0)
                    pct = ComputeFitScale(src[0], src[1]) * RotateFitScale.ScaleX * _zoomFactor * 100.0;
            }
            if (pct <= 0)
                return _zoomFactor == 1.0 ? "Fit" : $"{_zoomFactor * 100:F0}%";
            return _zoomFactor == 1.0 ? $"Fit ({pct:F0}%)" : $"{pct:F0}%";
        }

        /// <summary>情報パネルの表示対象インデックス（見開き時は右ページ優先＝ファイル名表示と同じ対象）。</summary>
        private int GetInfoTargetIndex()
        {
            if (_clipFiles.Count == 0 || _currentIndex < 0) return -1;
            if (SingleImage.Visibility == Visibility.Visible) return _currentIndex;
            ResolveSpreadIndices(out int leftIdx, out int rightIdx);
            return rightIdx >= 0 ? rightIdx : (leftIdx >= 0 ? leftIdx : _currentIndex);
        }

        /// <summary>
        /// ホイール1ステップが「Fit（倍率1.0）」または「原寸100%相当の倍率」をまたぐ場合、
        /// 通り過ぎずにその点へ吸着させる（v0.8.0改良）。
        /// 既にスナップ点上にいるときは通過扱いにしない（次のステップで離脱できる）。
        /// 両方をまたぐ場合はスクロール方向で先に出会う方（現在値に近い方）へ吸着する。
        /// </summary>
        private double SnapZoom(double oldFactor, double newFactor)
        {
            var snaps = new List<double> { 1.0 };  // Fit

            // 原寸100% に相当するズーム倍率（= 1 / Fit縮小率）
            int idx = GetInfoTargetIndex();
            if (idx >= 0 && _viewportPxW > 0 && _viewportPxH > 0)
            {
                int[] src = null;
                lock (_cacheLock) { _srcSizeCache.TryGetValue(idx, out src); }
                if (src != null && src[0] > 0 && src[1] > 0)
                {
                    double fit = ComputeFitScale(src[0], src[1]) * RotateFitScale.ScaleX;  // 回転補正込み（v0.8.28）
                    if (fit > 0) snaps.Add(1.0 / fit);
                }
            }

            double lo = Math.Min(oldFactor, newFactor);
            double hi = Math.Max(oldFactor, newFactor);
            double best = newFactor, bestDist = double.MaxValue;
            foreach (double s in snaps)
            {
                if (Math.Abs(oldFactor - s) < 0.0001) continue;  // スナップ点上からの離脱を許可
                if (s > lo && s < hi)
                {
                    double d = Math.Abs(s - oldFactor);
                    if (d < bestDist) { bestDist = d; best = s; }
                }
            }
            return best;
        }

        // =========================================================
        // 画像ロード（キャッシュ付き）F18: 拡張子で分岐
        // =========================================================

        private BitmapSource LoadImage(int index)
        {
            if (index < 0 || index >= _clipFiles.Count) return null;

            lock (_cacheLock)
            {
                if (_brokenFiles.Contains(index)) return null;
                if (_imageCache.TryGetValue(index, out BitmapSource cached)) return cached;
            }

            BitmapSource bmp = LoadImageCore(index, _clipFiles);
            if (bmp != null)
            {
                lock (_cacheLock)
                {
                    _imageCache[index] = bmp;
                    _wideCache[index]  = bmp.PixelWidth > bmp.PixelHeight;
                }
            }
            return bmp;
        }

        /// <summary>
        /// ファイルから画像を読み込んで Freeze 済み BitmapSource を返す。
        /// フィルタ有効時はモアレ軽減 / シャープ化パイプライン（F49/F50）を適用する。
        /// UI スレッド / バックグラウンドスレッドどちらからも呼び出し可能。
        /// </summary>
        private BitmapSource LoadImageCore(int index, List<string> files)
        {
            string path = files[index];
            string ext  = Path.GetExtension(path).ToLowerInvariant();

            try
            {
                EnsureExtracted(path);  // 遅延展開ZIPのエントリなら実体化（v0.8.4）

                byte[] data = null;
                if (ext == ".clip" || ext == ".psd")
                {
                    data = (ext == ".clip")
                        ? ClipFileReader.ExtractPreviewImage(path)
                        : PsdFileReader.ExtractPreviewImage(path);

                    if (data == null || data.Length == 0)
                    {
                        // プレビューを持たないファイル自体の性質＝何度読んでも同じ
                        MarkBroken(index, files, "プレビュー画像なし");
                        return null;
                    }
                }

                return DecodeAndFilter(index, path, data);
            }
            catch (Exception ex)
            {
                // BF06(v0.8.16): 従来はあらゆる例外で恒久的に「壊れ扱い」にしていたため、
                // アーカイブ切替中の展開中断・一時フォルダ削除・メモリ逼迫といった
                // **遷移中の一過性失敗でページが永久に真っ黒**になっていた。
                // ファイル自体が画像として成立していない場合のみ壊れ扱いにする。
                if (IsPermanentDecodeFailure(ex))
                {
                    MarkBroken(index, files, ex.GetType().Name);
                }
                else
                {
                    // 一過性失敗は再試行され続けるため、記録は1ページにつき1回だけにする
                    // （読めないファイルが1つあるだけで先読みが毎回叩き、ログが溢れる）
                    bool first;
                    lock (_cacheLock) { first = _loggedTransientFail.Add(index); }
                    if (first)
                        StartupLog($"読み込み一時失敗 idx={index} {ex.GetType().Name}: {Path.GetFileName(path)}");
                }
                return null;
            }
        }

        /// <summary>
        /// ファイル自体が画像として成立していない（＝何度読み直しても失敗する）例外か。
        /// これ以外（ファイル欠如・IOエラー・メモリ不足・遷移由来）は一過性として扱い、
        /// 壊れ扱いにせず次の表示・先読みで読み直させる。
        /// </summary>
        private static bool IsPermanentDecodeFailure(Exception ex)
        {
            return ex is FileFormatException      // 画像として壊れている / 未対応の内容
                || ex is NotSupportedException;   // 対応するデコーダが無い
        }

        /// <summary>
        /// 「このページは壊れている」と記録する（v0.8.16）。
        /// **読み込みを開始したときと同じファイルリストの場合だけ記録する。**
        /// 途中でアーカイブ切替・再読み込み・D&D が入っていると、同じ番号は既に別のファイルを
        /// 指しているため、無関係なページを黒くしてしまう（先読みの書き戻しガードと同じ考え方）。
        /// </summary>
        private void MarkBroken(int index, List<string> files, string reason)
        {
            lock (_cacheLock)
            {
                if (!ReferenceEquals(_clipFiles, files)) return;  // 別のリストへ切替済み → 記録しない
                _brokenFiles.Add(index);
            }
            string name = (index >= 0 && index < files.Count) ? Path.GetFileName(files[index]) : "?";
            StartupLog($"読み込み失敗（壊れ扱い） idx={index} {reason}: {name}");
        }

        /// <summary>
        /// 表示用の画像読み込み（v0.8.16）。
        /// 壊れ扱いになっていても、**実際に表示するページは諦めずに一度だけ読み直す**。
        /// それでも駄目なときは黙って黒くせず、失敗した旨を通知する。
        /// </summary>
        private BitmapSource LoadImageForDisplay(int index)
        {
            if (index < 0 || index >= _clipFiles.Count) return null;

            BitmapSource bmp = LoadImage(index);
            if (bmp != null) return bmp;

            lock (_cacheLock) { _brokenFiles.Remove(index); }  // 壊れ扱いを解除して再挑戦
            bmp = LoadImage(index);

            if (bmp == null)
                ShowNotification("エラー：画像を読み込めませんでした（R で再読み込み）");
            return bmp;
        }

        // =========================================================
        // フィルタパイプライン（F49/F50: モアレ軽減 / シャープ化）
        // =========================================================

        /// <summary>
        /// 画像をデコードし、ダウンスケール条件を満たせばフィルタパイプラインを適用する。
        /// data が null ならファイルパスから、非 null ならメモリ上の PNG データからデコードする。
        /// バックグラウンドスレッドから呼び出し可能。
        /// </summary>
        private BitmapSource DecodeAndFilter(int index, string path, byte[] data)
        {
            // 1) ヘッダのみ読んでソース原寸を取得（フルデコードはしない）
            int srcW = 0, srcH = 0;
            try
            {
                if (data != null)
                {
                    using (var ms = new MemoryStream(data, writable: false))
                    {
                        var dec = BitmapDecoder.Create(ms, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                        srcW = dec.Frames[0].PixelWidth;
                        srcH = dec.Frames[0].PixelHeight;
                    }
                }
                else
                {
                    using (var fs = new FileStream(LongPath.Fix(path), FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        var dec = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                        srcW = dec.Frames[0].PixelWidth;
                        srcH = dec.Frames[0].PixelHeight;
                    }
                }
            }
            catch { /* 寸法取得に失敗した場合はフィルタなしの通常デコードにフォールバック */ }

            // 2) ゲーティング判定（表示スケール < 閾値 のダウンスケール時のみ適用）
            // アニメWebPの静止フレームはフィルタ対象外（直後にアニメ再生で置き換わるため無駄。
            // ヘッダ判定の副作用として _knownAnimated/_knownStatic も即時確定する。v0.8.2）
            bool animatedWebP = (data == null) && EnsureWebPAnimKnown(index, path);
            FilterParams p = SnapshotFilterParams();
            bool applyFilter = false;
            int  tw = 0, th = 0;
            if (!animatedWebP && p.AnyEnabled && srcW > 0 && srcH > 0 && _viewportPxW > 0 && _viewportPxH > 0)
            {
                double fit = ComputeFitScale(srcW, srcH);
                if (fit < _settings.MoireDownscaleThreshold && fit < 1.0)
                {
                    tw = Math.Max(1, (int)Math.Round(srcW * fit));
                    th = Math.Max(1, (int)Math.Round(srcH * fit));
                    applyFilter = true;
                }
            }

            // 3) デコード。フィルタ適用時は目標幅の2倍までコーデック側で事前縮小
            //    （WIC の高品質縮小 = 2段パイプラインの粗縮小ステージ。メモリ・速度とも大幅改善）
            BitmapImage bmp = new BitmapImage();
            if (data != null)
            {
                using (var ms = new MemoryStream(data, writable: false))
                {
                    bmp.BeginInit();
                    bmp.StreamSource = ms;
                    bmp.CacheOption  = BitmapCacheOption.OnLoad;
                    if (applyFilter && (long)tw * 2 < srcW) bmp.DecodePixelWidth = tw * 2;
                    bmp.EndInit();
                    bmp.Freeze();
                }
            }
            else
            {
                // UriSource は WPF が WIC ネイティブAPIへパスをそのまま渡すため MAX_PATH 超で失敗する。
                // FileStream(System.IO=長パス対応済み)経由の StreamSource でデコードする（BF04, v0.8.6）
                using (var fs = new FileStream(LongPath.Fix(path), FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    bmp.BeginInit();
                    bmp.StreamSource = fs;
                    bmp.CacheOption  = BitmapCacheOption.OnLoad;
                    if (applyFilter && (long)tw * 2 < srcW) bmp.DecodePixelWidth = tw * 2;
                    bmp.EndInit();
                    bmp.Freeze();
                }
            }

            // 4) ソース原寸を記録（Detailed 情報表示用）
            lock (_cacheLock)
            {
                _srcSizeCache[index] = new[]
                {
                    srcW > 0 ? srcW : bmp.PixelWidth,
                    srcH > 0 ? srcH : bmp.PixelHeight
                };
            }

            if (!applyFilter) return bmp;

            // 5) CPU パイプライン適用（Stage1: Lanczos-3 / Stage2: アンシャープマスク）
            return ImageFilters.ApplyPipeline(bmp, tw, th, p);
        }

        /// <summary>現在の AppSettings からフィルタパラメータのスナップショットを作る。</summary>
        private FilterParams SnapshotFilterParams()
        {
            AppSettings s = _settings;
            return new FilterParams
            {
                MoireEnabled     = s.MoireFilterEnabled && s.MoireFilterMode != MoireFilterAlgorithm.Off,
                MoireMode        = s.MoireFilterMode,
                MoireStrength    = s.MoireFilterStrength,
                SharpenEnabled   = s.SharpenEnabled,
                SharpenRadius    = s.SharpenRadius,
                SharpenAmount    = s.SharpenAmount,
                SharpenThreshold = s.SharpenThreshold,
            };
        }

        /// <summary>
        /// ソース原寸に対する Fit 表示時の縮小率を返す。
        /// 見開きモードでは縦長画像は半幅領域、横長画像（単独表示になる）は全幅領域で計算する。
        /// </summary>
        private double ComputeFitScale(int srcW, int srcH)
        {
            int vw = _viewportPxW, vh = _viewportPxH;
            if (vw <= 0 || vh <= 0) return 1.0;
            bool half = (_displayMode == DisplayMode.Spread) && (srcW <= srcH);
            double areaW = half ? vw / 2.0 : vw;
            return Math.Min(areaW / srcW, vh / (double)srcH);
        }

        /// <summary>フィルタ設定＋表示条件の署名。変化したらキャッシュを破棄して再フィルタする。</summary>
        private string BuildFilterSignature()
        {
            FilterParams p = SnapshotFilterParams();
            // フィルタ全OFF時は表示条件に依存しない固定署名にする。
            // ウィンドウ表示・リサイズのたびに無駄なキャッシュ破棄＝現在画像のフルデコードが
            // 走るのを防ぐ（起動遅延の一因だった）。
            if (!p.AnyEnabled) return "off";
            return $"{p.Signature}|{_settings.MoireDownscaleThreshold}|{_viewportPxW}x{_viewportPxH}|{_displayMode}";
        }

        /// <summary>表示領域サイズ（デバイスピクセル）を更新する。UI スレッドから呼ぶこと。</summary>
        private void UpdateViewportSize()
        {
            double dpiX = 1.0, dpiY = 1.0;
            var ps = PresentationSource.FromVisual(this);
            if (ps?.CompositionTarget != null)
            {
                dpiX = ps.CompositionTarget.TransformToDevice.M11;
                dpiY = ps.CompositionTarget.TransformToDevice.M22;
            }
            _viewportPxW = (int)Math.Round(ActualWidth  * dpiX);
            _viewportPxH = (int)Math.Round(ActualHeight * dpiY);
        }

        /// <summary>フィルタ署名が変わっていれば現在ページを再表示する（キャッシュは DisplayCurrent 冒頭で破棄）。</summary>
        private void RefreshFilterIfNeeded()
        {
            if (_clipFiles.Count == 0 || _currentIndex < 0) return;
            if (BuildFilterSignature() != _filterSignature)
                DisplayCurrent();
            // ビューポート寸法に依存する表示（原寸基準ズーム% 等）を確定値で再計算
            UpdateInfoPanel();
        }

        /// <summary>ウィンドウリサイズ連続発火をデバウンスして再フィルタを予約する。</summary>
        private void ScheduleFilterRefresh()
        {
            if (_filterRefreshTimer == null)
            {
                _filterRefreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
                _filterRefreshTimer.Tick += (s, e) =>
                {
                    _filterRefreshTimer.Stop();
                    RefreshFilterIfNeeded();
                };
            }
            _filterRefreshTimer.Stop();
            _filterRefreshTimer.Start();
        }

        // F9: モアレ軽減フィルタ ON/OFF（トグル時に即 ini 保存、v0.8.5）
        private void ToggleMoireFilter()
        {
            _settings.MoireFilterEnabled = !_settings.MoireFilterEnabled;
            ShowNotification("モアレ軽減フィルタ: " + (_settings.MoireFilterEnabled ? "ON" : "OFF")
                + FilterGateNote(), 1.0);
            PersistStateNow();  // 終了時保存だけだと多重起動の後閉じ・強制終了で消えるため即時保存
            ApplyFilterToggle();
        }

        // F10: シャープ化フィルタ ON/OFF（トグル時に即 ini 保存、v0.8.5 / v0.8.10 で F11→F10）
        private void ToggleSharpen()
        {
            _settings.SharpenEnabled = !_settings.SharpenEnabled;
            ShowNotification("シャープ化フィルタ: " + (_settings.SharpenEnabled ? "ON" : "OFF")
                + FilterGateNote(), 1.0);
            PersistStateNow();
            ApplyFilterToggle();
        }

        /// <summary>
        /// 現在画像がフィルタの適用対象外（縮小表示でない）場合の通知補足。
        /// 「ONにしたのに何も変わらない」の正体を通知で明示する（v0.8.5）。
        /// </summary>
        private string FilterGateNote()
        {
            if (!SnapshotFilterParams().AnyEnabled) return "";
            int idx = GetInfoTargetIndex();
            if (idx < 0) return "";
            int[] src = null;
            lock (_cacheLock) { _srcSizeCache.TryGetValue(idx, out src); }
            if (src == null || src[0] <= 0 || src[1] <= 0) return "";
            if (_viewportPxW <= 0 || _viewportPxH <= 0) return "";
            double fit = ComputeFitScale(src[0], src[1]);
            bool applies = fit < _settings.MoireDownscaleThreshold && fit < 1.0;
            return applies ? "" : "（この画像は適用外: 縮小表示時のみ有効）";
        }

        /// <summary>
        /// フィルタトグル時の再表示（v0.8.5改良）。
        /// 旧実装は UI スレッドで現在画像を同期再デコード+フィルタ計算しており、
        /// 大きい画像ではキー押下からフリーズして「反応が鈍い」体感になっていた。
        /// 新実装: 通知は即時表示し、表示中の画像は背景スレッドで新パラメータ版を
        /// 生成してから差し替える（生成完了まで旧画像を表示し続ける）。
        /// </summary>
        private void ApplyFilterToggle()
        {
            string sig = BuildFilterSignature();
            if (sig == _filterSignature) return;  // 表示結果に影響なし（全OFF→全OFF等）
            _filterSignature = sig;
            lock (_cacheLock) { _imageCache.Clear(); }

            if (_clipFiles.Count == 0 || _currentIndex < 0) return;

            // 再生成対象 = 現在表示中のインデックス（見開きなら両ページ）
            var targets = new List<int> { _currentIndex };
            if (_displayMode == DisplayMode.Spread && SpreadStepSize(_currentIndex) == 2)
            {
                ResolveSpreadIndices(out int l, out int r);
                if (l >= 0 && !targets.Contains(l)) targets.Add(l);
                if (r >= 0 && !targets.Contains(r)) targets.Add(r);
            }

            List<string> files = _clipFiles;
            Task.Run(() =>
            {
                var results = new Dictionary<int, BitmapSource>();
                foreach (int idx in targets)
                {
                    var bmp = LoadImageCore(idx, files);
                    if (bmp != null) results[idx] = bmp;
                }
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!ReferenceEquals(_clipFiles, files)) return;   // リスト切替済み
                    if (BuildFilterSignature() != _filterSignature) return;  // さらに設定が変わった
                    lock (_cacheLock)
                    {
                        foreach (var kv in results)
                        {
                            _imageCache[kv.Key] = kv.Value;
                            _wideCache[kv.Key]  = kv.Value.PixelWidth > kv.Value.PixelHeight;
                        }
                    }
                    if (!targets.Contains(_currentIndex)) return;      // 別ページへ移動済み
                    DisplayCurrent();  // キャッシュヒットで即時再表示（追加デコードなし）
                }));
            });
        }

        /// <summary>
        /// デコード済みキャッシュを全て破棄する（ファイルリストが変わる操作の共通処理）。
        /// _animDecoding は「実行中の背景デコード」を示す進行フラグでありキャッシュではないため
        /// クリアしない（消すと同一ファイルの二重デコードが走る）。
        /// </summary>
        private void ClearImageCaches()
        {
            lock (_cacheLock)
            {
                _imageCache.Clear();
                _wideCache.Clear();
                _srcSizeCache.Clear();
                _brokenFiles.Clear();
                _loggedTransientFail.Clear();
                _gifFrameCache.Clear();
                _gifDelayCache.Clear();
                _gifAvailCache.Clear();
                _knownAnimated.Clear();
                _knownStatic.Clear();
            }
        }

        /// <summary>
        /// ファイルリストとキャッシュを読み直す（F55, v0.8.9。デフォルト R キー）。
        /// 外部での追加・削除・上書き編集（外部エディタでの保存、AI生成の追加出力など）を
        /// 再起動せずに反映する。表示位置は「今見ているファイル」をパスで照合して維持し、
        /// そのファイルが消えていた場合は同じ順位付近へフォールバックする。
        /// アーカイブモードでは展開済みの中身は変化しないためリストは維持し、キャッシュのみ破棄する。
        /// </summary>
        private void ReloadCache()
        {
            string currentPath = (_currentIndex >= 0 && _currentIndex < _clipFiles.Count)
                ? _clipFiles[_currentIndex]
                : null;

            StopGifAnimation();
            _prefetchCts?.Cancel();

            int  oldCount = _clipFiles.Count;
            bool archive  = _currentArchivePath != null;

            // 常に新しい List インスタンスへ差し替える。背景デコードは書き戻し前に
            // ReferenceEquals(_clipFiles, files) を確認するため、差し替えるだけで
            // 実行中タスクの結果が新しいキャッシュを汚さなくなる（v0.8.2以降の既存ガードを利用）
            List<string> files;
            if (archive)
            {
                files = new List<string>(_clipFiles);
            }
            else
            {
                string dir = (currentPath != null)
                    ? Path.GetDirectoryName(currentPath)
                    : _currentDirectory;
                if (string.IsNullOrEmpty(dir))
                {
                    ShowNotification("エラー：再読み込み対象のフォルダがありません");
                    return;
                }
                try
                {
                    files = new List<string>();
                    foreach (string ext in _viewerExtPatterns)
                        files.AddRange(Directory.GetFiles(LongPath.Fix(dir), ext));
                    files.Sort(NaturalSort.Comparer);
                }
                catch
                {
                    ShowNotification("エラー：フォルダを読み直せませんでした");
                    return;
                }
                _currentDirectory = dir;
            }

            _clipFiles = files;
            ClearImageCaches();
            ClearNavHistory();

            if (_clipFiles.Count == 0)
            {
                _currentIndex      = -1;
                ResetZoom();
                SingleImage.Source = null;
                LeftImage.Source   = null;
                RightImage.Source  = null;
                ShowError("表示できるファイルがありません。\n\nEsc で終了");
                return;
            }

            // 表示位置の復元（ズーム倍率は同一ページの再表示のため維持する）
            int idx = (currentPath != null)
                ? _clipFiles.FindIndex(
                      f => string.Equals(f, currentPath, StringComparison.OrdinalIgnoreCase))
                : -1;
            bool kept = idx >= 0;
            if (!kept) idx = Math.Min(Math.Max(_currentIndex, 0), _clipFiles.Count - 1);
            _currentIndex = idx;
            NormalizeAnchor();

            DisplayCurrent();

            int delta = _clipFiles.Count - oldCount;
            string note = archive        ? "（アーカイブ）"
                        : delta > 0      ? $"（+{delta}）"
                        : delta < 0      ? $"（{delta}）"
                        : "";
            ShowNotification($"再読み込み: {_clipFiles.Count}件{note}"
                + (kept ? "" : " ※表示中のファイルは削除されました"), 1.0);
        }

        /// <summary>スライディングウィンドウ外の画像キャッシュを削除する。</summary>
        private void EvictCache(int anchor)
        {
            lock (_cacheLock)
            {
                var toRemove = new List<int>();
                foreach (int key in _imageCache.Keys)
                {
                    if (key < anchor - PrefetchBehind || key > anchor + PrefetchAhead)
                        toRemove.Add(key);
                }
                foreach (int key in toRemove)
                {
                    _imageCache.Remove(key);
                    _gifFrameCache.Remove(key);  // GIF フレームキャッシュも同期 evict
                    _gifDelayCache.Remove(key);
                    _gifAvailCache.Remove(key);  // 背景デコード中なら CommitAnimFrame の参照チェックで自然に中断される
                }
                // _wideCache はサイズが小さいため evict しない（ファイルリスト変更時のみクリア）
            }
        }

        /// <summary>
        /// 前後方向に非同期先読みしてキャッシュに格納する。
        /// 新たに呼ばれるたびに前回のタスクをキャンセルする。
        /// </summary>
        private void StartPrefetch(int anchor)
        {
            _prefetchCts?.Cancel();
            _prefetchCts = new CancellationTokenSource();
            CancellationToken token = _prefetchCts.Token;
            List<string>      files = _clipFiles;
            string            sig   = _filterSignature;  // 開始時点のフィルタ署名（v0.8.5）

            Task.Run(() =>
            {
                // 前方先読み（優先）
                for (int i = 1; i <= PrefetchAhead; i++)
                {
                    if (token.IsCancellationRequested) return;
                    int idx = anchor + i;
                    if (idx >= files.Count) break;
                    PrefetchOne(idx, files, token, sig);
                }
                // 後方先読み
                for (int i = 1; i <= PrefetchBehind; i++)
                {
                    if (token.IsCancellationRequested) return;
                    int idx = anchor - i;
                    if (idx < 0) break;
                    PrefetchOne(idx, files, token, sig);
                }
            }, token);
        }

        private void PrefetchOne(int idx, List<string> files, CancellationToken token, string sig)
        {
            bool skip;
            lock (_cacheLock)
                skip = _brokenFiles.Contains(idx) || _imageCache.ContainsKey(idx);
            if (skip) return;

            BitmapSource bmp = LoadImageCore(idx, files);
            if (bmp != null && !token.IsCancellationRequested)
            {
                lock (_cacheLock)
                {
                    // フィルタ署名が変わっていたら破棄（トグル直後に旧設定の画像を
                    // キャッシュへ書き戻してしまう競合の防止、v0.8.5）
                    if (ReferenceEquals(_clipFiles, files) && sig == _filterSignature)
                    {
                        _imageCache[idx] = bmp;
                        _wideCache[idx]  = bmp.PixelWidth > bmp.PixelHeight;
                    }
                }
            }
        }

        // =========================================================
        // アスペクト比・先読みルール
        // =========================================================

        /// <summary>
        /// 指定インデックスの画像が横長（幅 > 高さ）かどうかを返す。
        /// _wideCache にヒットすれば即時返却（画像ロード不要）。
        /// </summary>
        private bool IsWideImage(int idx)
        {
            if (idx < 0 || idx >= _clipFiles.Count) return false;

            lock (_cacheLock)
            {
                if (_wideCache.TryGetValue(idx, out bool wide)) return wide;
            }

            // キャッシュミス: フルロードして登録
            BitmapSource bmp = LoadImage(idx);  // LoadImage が _wideCache に登録する
            if (bmp == null) return false;

            lock (_cacheLock)
            {
                return _wideCache.TryGetValue(idx, out bool w) && w;
            }
        }

        /// <summary>
        /// 見開きモードでアンカー idx を表示する際に消費するファイル数（1 or 2）を返す。
        ///
        /// 判定順序（フローチャート準拠）:
        ///   1. _firstSingle かつ idx==0  → 1（先頭単独表示：表紙を単ページで表示）
        ///   2. idx が末尾ページ          → 1（最終ページは常に単独表示）
        ///   3. file[idx] が横長          → 1（横長は単体表示）
        ///   4. file[idx+1] が横長        → 1（次が横長なので今は単体表示）
        ///   5. それ以外                  → 2（縦長ペアとして見開き表示）
        /// </summary>
        private int SpreadStepSize(int idx)
        {
            if (idx < 0 || idx >= _clipFiles.Count) return 1;
            if (_firstSingle && idx == 0) return 1;          // 先頭表紙（firstSingle=ON のみ）

            int count = _clipFiles.Count;
            if (idx == count - 1) return 1;                  // 最終ページは常に単独表示

            if (IsWideImage(idx)) return 1;

            int next = idx + 1;
            if (IsWideImage(next)) return 1;

            // アニメGIF/WebP は単独表示。
            // WebP はヘッダで即時判定できる（v0.8.2）ため初回表示から正しく単ページになる。
            // GIF・判定不能ファイルは従来どおり背景判定（TriggerAnimationCheckForSpread）で自動切替。
            if (EnsureWebPAnimKnown(idx,  _clipFiles[idx]))  return 1;
            if (EnsureWebPAnimKnown(next, _clipFiles[next])) return 1;
            lock (_cacheLock)
            {
                if (_knownAnimated.Contains(idx))  return 1;
                if (_knownAnimated.Contains(next)) return 1;
            }

            return 2;
        }

        /// <summary>
        /// 見開きモードのアンカーを正規化する。
        /// 単ページモードから見開きモードへの切り替えや起動時に呼ぶ。
        ///
        /// v0.8.18 改定: 丸め先は「先頭単独のON/OFFで決まる固定の偶奇」ではなく、
        /// 直近に見開き表示した並びの位相（_spreadPhase）。
        ///   - 通常送り・単ページ送り（ズレ修正）・横長ページ通過で生じた今の並びを、
        ///     シーク／スキップ／モード切替／再読み込みが壊さない。
        ///   - _firstSingle はここでは一切参照しない（先頭ページ表示時の SpreadStepSize のみで作用）。
        /// 丸めは常に後退方向（idx-1）＝狙ったページが見開きに含まれる側へ寄せる。
        /// </summary>
        private void NormalizeAnchor()
        {
            if (_displayMode != DisplayMode.Spread || _clipFiles.Count == 0) return;

            // 先頭表紙 / 末尾端数ページ / 横長画像 は SpreadStepSize=1 で単独アンカーとして有効。
            // _wideCache / ファイル末尾のみで判断（画像ロードなし）。
            if (SpreadStepSizeCachedOnly(_currentIndex) == 1) return;

            if ((_currentIndex & 1) != _spreadPhase)
                _currentIndex = Math.Max(0, _currentIndex - 1);
        }

        /// <summary>
        /// 新しい本（フォルダ/アーカイブ）を開いた時の位相の初期値（v0.8.18）。
        /// 先頭から普通に送った場合の並びに合わせる:
        ///   先頭単独ON → 表紙, 1-2, 3-4...（奇数アンカー） / OFF → 0-1, 2-3...（偶数アンカー）
        /// 履歴からの途中再開などで、まだ一度も見開きを表示していない時の丸め基準になる。
        /// </summary>
        private void ResetSpreadPhase() => _spreadPhase = _firstSingle ? 1 : 0;

        /// <summary>
        /// _wideCache のみ参照（画像ロードなし）の軽量 SpreadStepSize。
        /// NormalizeAnchor での有効アンカー判定に使用する。
        /// SpreadStepSize と同じ判定順を踏襲し、キャッシュなし横長は縦長とみなす。
        /// </summary>
        private int SpreadStepSizeCachedOnly(int idx)
        {
            if (idx < 0 || idx >= _clipFiles.Count) return 1;
            if (_firstSingle && idx == 0) return 1;          // 先頭表紙

            int count = _clipFiles.Count;
            int next  = idx + 1;
            if (next >= count) return 1;                      // 末尾ページ

            lock (_cacheLock)
            {
                if (_wideCache.TryGetValue(idx,  out bool curWide)  && curWide)  return 1;
                if (_wideCache.TryGetValue(next, out bool nextWide) && nextWide) return 1;
            }

            return 2;  // キャッシュなし or 両方縦長 → デフォルト step=2
        }

        /// <summary>フルスクリーン ↔ ウィンドウモードを切替える。</summary>
        private void ToggleWindowMode()
        {
            if (_isFullscreen)
            {
                // フルスクリーン → ウィンドウ
                // WindowState を戻した時点で LocationChanged/SizeChanged が既定位置で発火し
                // _windowed* を上書きするため、先に控えを取ってから復元する（v0.8.13）
                double left = _windowedLeft,  top    = _windowedTop;
                double w    = _windowedWidth, height = _windowedHeight;

                _isFullscreen = false;
                WindowStyle   = WindowStyle.SingleBorderWindow;
                WindowState   = WindowState.Normal;
                Left          = left;
                Top           = top;
                Width         = w;
                Height        = height;
                Cursor        = Cursors.Arrow;
                EnsureWindowedPositionVisible();
            }
            else
            {
                // ウィンドウ → フルスクリーン（現サイズを記憶してから復元）
                _windowedLeft   = Left;
                _windowedTop    = Top;
                _windowedWidth  = Width;
                _windowedHeight = Height;
                _isFullscreen   = true;
                WindowStyle     = WindowStyle.None;
                // 今ウィンドウが乗っているモニタでフルスクリーン化する（v0.8.13）。
                // 従来は常に TargetScreen へ飛んでいたため、サブモニタで開いていても
                // メインモニタへ移動してしまっていた
                int sc = CurrentScreenIndex();
                ApplyTargetScreen(sc >= 0 ? sc : EffectiveScreenIndex());
                Cursor          = Cursors.None;
            }
            PersistStateNow();
        }

        /// <summary>ナビゲーション履歴スタックをクリアする。</summary>
        private void ClearNavHistory() => _navHistory.Clear();

        // =========================================================
        // libwebp P/Invoke（アニメーション WebP 対応）
        // =========================================================

        private const string LibWebP = "libwebpdemux.dll";

        [StructLayout(LayoutKind.Sequential)]
        private struct WebPData
        {
            public IntPtr  bytes; // const uint8_t*
            public UIntPtr size;  // size_t
        }

        // color_mode(4) + use_threads(4) + padding[7×4=28] = 36 bytes — 明示フィールドで確実に
        [StructLayout(LayoutKind.Sequential)]
        private struct WebPAnimDecoderOptions
        {
            public int  color_mode;                              // WEBP_CSP_MODE: 3 = MODE_BGRA
            public int  use_threads;
            private uint _p0, _p1, _p2, _p3, _p4, _p5, _p6;   // padding[7]
        }

        // canvas_width…frame_count(各4) + pad[4×4=16] = 36 bytes
        [StructLayout(LayoutKind.Sequential)]
        private struct WebPAnimInfo
        {
            public uint canvas_width;
            public uint canvas_height;
            public uint loop_count;
            public uint bgcolor;
            public uint frame_count;
            private uint _p0, _p1, _p2, _p3;                   // pad[4]
        }

        // タイマー精度向上（winmm.dll）
        [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint p);
        [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint p);

        // WebPAnimDecoderNew はヘッダー上のマクロ → 実体は WebPAnimDecoderNewInternal
        private const int WebPDemuxAbiVersion = 0x0107; // WEBP_DEMUX_ABI_VERSION (libwebp 1.x)

        [DllImport(LibWebP, CallingConvention = CallingConvention.Cdecl,
                   EntryPoint = "WebPAnimDecoderNewInternal")]
        private static extern IntPtr WebPAnimDecoderNew(
            ref WebPData webp_data, ref WebPAnimDecoderOptions dec_options, int abi_version);

        [DllImport(LibWebP, CallingConvention = CallingConvention.Cdecl)]
        private static extern int WebPAnimDecoderGetInfo(
            IntPtr dec, out WebPAnimInfo info);

        [DllImport(LibWebP, CallingConvention = CallingConvention.Cdecl)]
        private static extern int WebPAnimDecoderGetNext(
            IntPtr dec, out IntPtr buf, out int timestamp);

        [DllImport(LibWebP, CallingConvention = CallingConvention.Cdecl)]
        private static extern void WebPAnimDecoderDelete(IntPtr dec);

        // =========================================================
        // アニメーション制御（GIF / WebP 共通）
        // =========================================================

        // =========================================================
        // アニメフレームの背景デコード（v0.8.2 プログレッシブ再生）
        //
        // 旧実装は全フレームをUIスレッドで同期デコードしており、大きい
        // アニメWebP/GIFでは再生開始まで数秒フリーズしていた。
        // 新実装: Task.Run でデコードし、フレーム0確定時点でキャッシュに登録
        // → OnAnimFramesReady が即再生開始。以降のフレームは再生と並行して
        // 配列を埋めていき、_gifAvailCache が「再生可能な枚数」を通知する。
        // =========================================================

        /// <summary>
        /// WebP のアニメ有無をヘッダ（VP8X 拡張フラグ）で即時判定し、_knownAnimated/_knownStatic へ登録する。
        /// 先頭21バイトの読み取りのみでフルデコードを伴わない（v0.8.2）。
        /// これにより見開きモードでも「一旦見開き表示→背景判定→単ページへ再表示」の遠回りをせず、
        /// 最初から単ページ表示+アニメデコード開始に直行できる。
        /// 戻り値: アニメ確定なら true。webp以外・判定失敗は false（既存の背景判定フローに任せる）。
        /// </summary>
        private bool EnsureWebPAnimKnown(int index, string path)
        {
            lock (_cacheLock)
            {
                if (_knownAnimated.Contains(index)) return true;
                if (_knownStatic.Contains(index))   return false;
            }
            if (!path.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)) return false;

            // 遅延展開ZIPのエントリは実体化せずアーカイブから直接ヘッダを読む（低コスト、v0.8.4）
            var buf = ReadFileHead(path, 24);
            if (buf == null || buf.Length < 21) return false;

            // RIFF/WEBP + VP8X 拡張ヘッダのアニメーションフラグ（byte20 の 0x02）
            // VP8X でない（VP8 / VP8L 直格納の）WebP は構造上アニメ不可 → 静止確定
            bool riff =
                   buf[0]  == (byte)'R' && buf[1]  == (byte)'I' && buf[2]  == (byte)'F' && buf[3]  == (byte)'F'
                && buf[8]  == (byte)'W' && buf[9]  == (byte)'E' && buf[10] == (byte)'B' && buf[11] == (byte)'P';
            if (!riff) return false; // WebPですらない/読めない → 未登録のまま

            bool vp8x = buf[12] == (byte)'V' && buf[13] == (byte)'P' && buf[14] == (byte)'8' && buf[15] == (byte)'X';
            bool animated = vp8x && (buf[20] & 0x02) != 0;

            lock (_cacheLock)
            {
                if (animated) _knownAnimated.Add(index);
                else          _knownStatic.Add(index);
            }
            return animated;
        }

        /// <summary>
        /// アニメフレームの背景デコードを開始する（キャッシュ済み・デコード中・静止確定なら何もしない）。
        /// </summary>
        private void EnsureAnimFrames(int index, string path, string ext)
        {
            lock (_cacheLock)
            {
                if (_gifFrameCache.ContainsKey(index)) return;
                if (_knownStatic.Contains(index))      return;
                if (!_animDecoding.Add(index))         return; // 既にデコード中
            }

            List<string> files = _clipFiles;
            Task.Run(() =>
            {
                try
                {
                    if (ext == ".gif") DecodeGifFramesCore(index, path, files);
                    else               DecodeWebPFramesCore(index, path, files);
                }
                catch { /* 破損ファイル・DLL欠落など → 静止表示のまま */ }
                finally
                {
                    lock (_cacheLock) { _animDecoding.Remove(index); }
                    // 先読みを保留していた場合は再開（静止確定・失敗時もここで確実に解除される）
                    Dispatcher.BeginInvoke(new Action(ResumeDeferredPrefetch));
                }
            });
        }

        /// <summary>
        /// 背景デコードで先頭フレームが用意できたときの再生開始（Dispatcher経由でUIスレッドから呼ばれる）。
        /// ユーザーが既に別ページへ移動していた場合は何もしない。
        /// </summary>
        private void OnAnimFramesReady(int index)
        {
            ResumeDeferredPrefetch();  // 初回フレーム確定 → 保留していた先読みを再開

            if (index != _currentIndex) return;
            if (SingleImage.Visibility != Visibility.Visible) return; // 見開き時は再描画フローに任せる
            if (_gifCurrentIdx == index) return;                       // 既に再生中
            StartGifAnimation(index, SingleImage);
        }

        /// <summary>
        /// 先読みを開始する。ただし現在ファイルのアニメ初回フレームが未確定なら保留し、
        /// OnAnimFramesReady / デコード終了時に ResumeDeferredPrefetch で再開する。
        /// </summary>
        private void StartPrefetchSmart()
        {
            bool animPending;
            lock (_cacheLock)
            {
                animPending = _animDecoding.Contains(_currentIndex)
                           && !_gifFrameCache.ContainsKey(_currentIndex);
            }
            _prefetchDeferred = animPending;
            if (!animPending) StartPrefetch(_currentIndex);
        }

        /// <summary>保留していた先読みを再開する（多重呼び出し可・保留なしなら何もしない）。</summary>
        private void ResumeDeferredPrefetch()
        {
            if (!_prefetchDeferred) return;
            _prefetchDeferred = false;
            StartPrefetch(_currentIndex);
        }

        /// <summary>
        /// フレーム0確定時の初回登録。キャッシュに配列を登録して再生可能数=1とし、UIへ再生開始を通知する。
        /// ファイルリストが変わっていたら登録せず false（デコード中断）。
        /// </summary>
        private bool RegisterAnimArrays(int index, List<string> files, BitmapSource[] frames, int[] delays)
        {
            lock (_cacheLock)
            {
                if (!ReferenceEquals(_clipFiles, files)) return false;
                _gifFrameCache[index] = frames;
                _gifDelayCache[index] = delays;
                _gifAvailCache[index] = 1;
                _knownAnimated.Add(index);
            }
            Dispatcher.BeginInvoke(new Action(() => OnAnimFramesReady(index)));
            return true;
        }

        /// <summary>
        /// フレーム i（i≥1）確定時のコミット。破棄済み（evict等）なら false（デコード中断）。
        /// frames[i]・delays[i] を書き込んでから呼ぶこと。
        /// </summary>
        private bool CommitAnimFrame(int index, BitmapSource[] frames, int i)
        {
            lock (_cacheLock)
            {
                if (!_gifFrameCache.TryGetValue(index, out BitmapSource[] cur)
                    || !ReferenceEquals(cur, frames))
                    return false;
                _gifAvailCache[index] = i + 1;
            }
            return true;
        }

        /// <summary>
        /// GIF の全フレームをキャンバス合成しながらプログレッシブに登録する（背景スレッド用）。
        /// GIF の差分フレーム・disposal メソッドを正しく処理してノイズを防ぐ。
        /// </summary>
        private void DecodeGifFramesCore(int index, string path, List<string> files)
        {
            EnsureExtracted(path);  // 遅延展開ZIPのエントリなら実体化（v0.8.4）

            GifBitmapDecoder decoder;
            using (var fs = File.OpenRead(LongPath.Fix(path)))
            {
                decoder = new GifBitmapDecoder(fs,
                    BitmapCreateOptions.PreservePixelFormat,
                    BitmapCacheOption.OnLoad);
            }

            int count = decoder.Frames.Count;
            if (count <= 1)
            {
                lock (_cacheLock) { if (ReferenceEquals(_clipFiles, files)) _knownStatic.Add(index); }
                return; // 静止GIF は通常キャッシュのみで十分
            }

            // GIF 全体サイズをグローバルメタデータから取得（フォールバック: フレーム0 サイズ）
            int gifW = decoder.Frames[0].PixelWidth;
            int gifH = decoder.Frames[0].PixelHeight;
            var gm   = decoder.Metadata as BitmapMetadata;
            if (gm != null)
            {
                var qw = gm.GetQuery("/logscrdesc/Width");
                var qh = gm.GetQuery("/logscrdesc/Height");
                if (qw is ushort sw) gifW = sw;
                if (qh is ushort sh) gifH = sh;
            }

            var composited = new BitmapSource[count];
            var delays     = new int[count];
            BitmapSource canvas  = null; // 現在のキャンバス合成状態
            BitmapSource restore = null; // disposal=3 用の保存スナップショット

            for (int i = 0; i < count; i++)
            {
                var frame = decoder.Frames[i];
                var meta  = frame.Metadata as BitmapMetadata;

                int left     = GetGifMetaUShort(meta, "/imgdesc/Left",      0);
                int top      = GetGifMetaUShort(meta, "/imgdesc/Top",       0);
                int disposal = GetGifMetaByte  (meta, "/grctlext/Disposal", 0);

                delays[i] = GetGifFrameDelay(frame);

                // disposal=3: 次フレームで戻すため現在キャンバスを保存
                if (disposal == 3) restore = canvas;

                // 前フレームのキャンバスに今フレームを重ねて合成
                var dv = new DrawingVisual();
                using (var dc = dv.RenderOpen())
                {
                    if (canvas != null)
                        dc.DrawImage(canvas, new Rect(0, 0, gifW, gifH));
                    dc.DrawImage(frame,  new Rect(left, top, frame.PixelWidth, frame.PixelHeight));
                }
                var rtb = new RenderTargetBitmap(gifW, gifH, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(dv);
                rtb.Freeze();
                composited[i] = rtb;

                // disposal メソッドに従い次フレームのベースを更新
                switch (disposal)
                {
                    case 2:  canvas = null;    break; // 背景色（透明）に戻す
                    case 3:  canvas = restore; break; // 1フレーム前の状態に戻す
                    default: canvas = rtb;    break; // 合成結果をそのまま維持
                }

                // プログレッシブ登録（破棄されていたら中断）
                if (i == 0) { if (!RegisterAnimArrays(index, files, composited, delays)) return; }
                else        { if (!CommitAnimFrame(index, composited, i)) return; }
            }
        }

        /// <summary>GIF フレームのメタデータから表示時間（ms）を取得する。</summary>
        private static int GetGifFrameDelay(BitmapFrame frame)
        {
            const int defaultDelay = 100;
            const int minDelay     = 20;
            try
            {
                var meta = frame.Metadata as BitmapMetadata;
                if (meta == null) return defaultDelay;
                var obj = meta.GetQuery("/grctlext/Delay");
                if (obj is ushort cs && cs > 0)
                    return Math.Max(minDelay, (int)cs * 10); // センチ秒 → ms
                return defaultDelay;
            }
            catch { return defaultDelay; }
        }

        /// <summary>GIF メタデータから ushort 値を取得するヘルパー。</summary>
        private static int GetGifMetaUShort(BitmapMetadata meta, string query, int fallback)
        {
            try { var v = meta?.GetQuery(query); return v is ushort u ? (int)u : fallback; }
            catch { return fallback; }
        }

        /// <summary>GIF メタデータから byte 値を取得するヘルパー。</summary>
        private static int GetGifMetaByte(BitmapMetadata meta, string query, int fallback)
        {
            try { var v = meta?.GetQuery(query); return v is byte b ? (int)b : fallback; }
            catch { return fallback; }
        }

        /// <summary>
        /// アニメーション WebP の全フレームをプログレッシブに登録する（背景スレッド用）。
        /// libwebp.dll が未配置の場合は呼び出し元（EnsureAnimFrames）が例外を握りつぶし静止表示にフォールバック。
        /// </summary>
        private void DecodeWebPFramesCore(int index, string path, List<string> files)
        {
            EnsureExtracted(path);  // 遅延展開ZIPのエントリなら実体化（v0.8.4）

            byte[]   data = File.ReadAllBytes(LongPath.Fix(path));
            GCHandle pin  = GCHandle.Alloc(data, GCHandleType.Pinned);
            try
            {
                var webpData = new WebPData
                {
                    bytes = pin.AddrOfPinnedObject(),
                    size  = (UIntPtr)data.Length
                };
                var opts = new WebPAnimDecoderOptions
                {
                    color_mode  = 3, // MODE_BGRA → PixelFormats.Bgra32 と一致
                    use_threads = 1
                };

                IntPtr dec = WebPAnimDecoderNew(ref webpData, ref opts, WebPDemuxAbiVersion);
                if (dec == IntPtr.Zero) return;

                try
                {
                    if (WebPAnimDecoderGetInfo(dec, out WebPAnimInfo info) == 0) return;

                    int count = (int)info.frame_count;
                    if (count <= 1)
                    {
                        lock (_cacheLock) { if (ReferenceEquals(_clipFiles, files)) _knownStatic.Add(index); }
                        return; // 静止 WebP
                    }

                    int w = (int)info.canvas_width;
                    int h = (int)info.canvas_height;

                    var composited = new BitmapSource[count];
                    var delays     = new int[count];
                    int prevTs     = 0;

                    for (int i = 0; i < count; i++)
                    {
                        if (WebPAnimDecoderGetNext(dec, out IntPtr buf, out int ts) == 0) break;

                        delays[i] = Math.Max(1, ts - prevTs); // WebPはms精度なので下限1ms（GIFの20ms制限は不要）
                        prevTs    = ts;

                        // libwebp が出力する合成済み BGRA バッファ → BitmapSource（即時コピー）
                        int stride = w * 4;
                        var bmp = BitmapSource.Create(
                            w, h, 96, 96, PixelFormats.Bgra32, null,
                            buf, h * stride, stride);
                        bmp.Freeze();
                        composited[i] = bmp;

                        // プログレッシブ登録（破棄されていたら中断）
                        if (i == 0) { if (!RegisterAnimArrays(index, files, composited, delays)) return; }
                        else        { if (!CommitAnimFrame(index, composited, i)) return; }
                    }
                }
                finally { WebPAnimDecoderDelete(dec); }
            }
            finally { pin.Free(); }
        }

        /// <summary>
        /// 指定インデックスがアニメーション画像（GIF/WebP、2フレーム以上）かどうかを返す。
        /// </summary>
        private bool IsAnimatedGif(int index)
        {
            lock (_cacheLock)
            {
                return _gifFrameCache.TryGetValue(index, out BitmapSource[] frames)
                    && frames != null && frames.Length > 1;
            }
        }

        /// <summary>GIF アニメーションを開始する。</summary>
        private void StartGifAnimation(int fileIndex, Image targetImage)
        {
            StopGifAnimation();

            BitmapSource[] frames;
            int[]          delays;
            lock (_cacheLock)
            {
                if (!_gifFrameCache.TryGetValue(fileIndex, out frames)) return;
                if (!_gifDelayCache.TryGetValue(fileIndex, out delays)) return;
            }
            if (frames == null || frames.Length <= 1) return;

            _gifCurrentIdx  = fileIndex;
            _gifTargetImage = targetImage;
            _gifFrameIndex  = 0;
            _gifPaused      = false;
            // ファイル名の再生識別子（F61, v0.8.26。_loop 系は v0.8.8 から）: ファイル名末尾（拡張子除く）に並んだものだけ有効。
            // _loop 系は再生の作り直しのたびに毎回反映する（状態を持たない）。
            // 速度・向き・一巡再生は全体の状態を書き換えるので、このファイルに入った最初の1回だけ反映する
            // （同じファイルの再生し直し＝フィルタ変更・再読み込み等では、再生中の操作を潰さない）
            string     path = _clipFiles[fileIndex];
            AnimIdent  id   = ParseAnimIdentifiers(path);
            LeaveAnimIdent(path);
            _gifForceLoop      = id.Loop == 1;
            _gifLoopLimit      = id.Loop == 1 ? id.LoopN : 0;
            _gifLoopCount      = 0;
            _gifAdvancePending = false;
            if (id.Any && _identPath == null) EnterAnimIdent(path, id);

            // 逆再生（F60）は最終フレームから始める。最終フレームがまだデコードされていない
            // （プログレッシブ再生中の）アニメは、先頭を出したまま全フレームのデコードを待つ
            int avail;
            lock (_cacheLock) { _gifAvailCache.TryGetValue(fileIndex, out avail); }
            _gifReverseStartPending = false;
            if (_animReverse)
            {
                if (avail >= frames.Length) _gifFrameIndex = frames.Length - 1;
                else                        _gifReverseStartPending = true;
            }

            targetImage.Source = frames[_gifFrameIndex];
            UpdateAnimFrameInfo(_gifFrameIndex + 1, frames.Length);
            UpdateAnimStatusInfo();

            // vsync 駆動アニメ開始（DispatcherTimer より高精度）
            _gifNextFrameTick    = Stopwatch.GetTimestamp() + AnimDelayTicks(delays[_gifFrameIndex]);
            _gifRenderingHandler = GifRendering_Tick;
            CompositionTarget.Rendering += _gifRenderingHandler;
        }

        /// <summary>現在のアニメーションを停止してリセットする。</summary>
        private void StopGifAnimation()
        {
            if (_gifRenderingHandler != null)
            {
                CompositionTarget.Rendering -= _gifRenderingHandler;
                _gifRenderingHandler = null;
            }
            _gifCurrentIdx  = -1;
            _gifTargetImage = null;
            _gifPaused      = false;
            _gifForceLoop      = false;
            _gifAdvancePending = false;
            _gifLoopLimit      = 0;
            _gifLoopCount      = 0;
            _gifReverseStartPending = false;
            InfoAnimFrame.Visibility = Visibility.Collapsed;
            InfoAnimMode.Visibility  = Visibility.Collapsed;
            InfoAnimPause.Visibility = Visibility.Collapsed;
            InfoAnimSpeed.Visibility = Visibility.Collapsed;
        }

        /// <summary>
        /// vsync 毎に呼ばれるアニメーションフレーム更新ハンドラ。
        /// Stopwatch で実時間を計測し、期限に達したら次フレームへ進む。
        /// 2ms の早め判定で vsync 周期（16.67ms）とフレーム遅延のズレを吸収する。
        /// </summary>
        private void GifRendering_Tick(object sender, EventArgs e)
        {
            if (_gifCurrentIdx < 0 || _gifTargetImage == null || _gifPaused) return;
            long now = Stopwatch.GetTimestamp();
            if (now + _earlyAdvanceTicks < _gifNextFrameTick) return;

            BitmapSource[] frames;
            int[]          delays;
            int            avail;
            lock (_cacheLock)
            {
                if (!_gifFrameCache.TryGetValue(_gifCurrentIdx, out frames)) return;
                if (!_gifDelayCache.TryGetValue(_gifCurrentIdx, out delays)) return;
                _gifAvailCache.TryGetValue(_gifCurrentIdx, out avail);
            }
            if (avail <= 0) return;

            // 目標時刻は「前回目標 + 次フレーム遅延」で進める（誤差蓄積防止）。
            // ただしストールで大幅に遅れていた場合は現在時刻基準にリベースする
            // （遅れを取り戻そうとする高速コマ飛びを防ぐ。リベース時は1フレームだけ進む）
            long target = _gifNextFrameTick;
            if (target < now - MsToTicks(200)) target = now;

            // 高速再生（F60）では1フレームの表示時間が vsync 周期より短くなるため、
            // 期限を過ぎたフレームはまとめて進めて、表示は最後の1枚だけにする（指定どおりの速さを保つ）
            int  idx   = _gifFrameIndex;
            bool moved = false;
            for (int guard = 0; guard < 64 && now + _earlyAdvanceTicks >= target; guard++)
            {
                int  next;
                bool wrapped = false;
                if (_animReverse)
                {
                    // 逆再生は最終フレームまでデコード済みでないと折り返せないので、揃うまで待つ
                    if (avail < frames.Length) break;
                    if (_gifReverseStartPending)
                    {
                        // 逆再生で開いたアニメのデコードが揃った → 最終フレームから始める（ループ完了とは数えない）
                        _gifReverseStartPending = false;
                        next = frames.Length - 1;
                    }
                    else
                    {
                        next = idx - 1;
                        if (next < 0) { wrapped = true; next = frames.Length - 1; }
                    }
                }
                else
                {
                    next = idx + 1;
                    if (next >= frames.Length)
                    {
                        if (avail < frames.Length) break; // 最終フレーム未デコード（通常起きない）
                        wrapped = true;
                        next = 0;
                    }
                    else if (next >= avail)
                    {
                        // 次フレームが未デコード → 現フレームを維持して待つ（デコード追い付き待ちストール）
                        break;
                    }
                }

                if (wrapped)
                {
                    // 1ループ完了（逆再生では先頭フレームを過ぎたとき）。
                    // _loop識別子アニメ: 保留中のページ送りがあればここ（ループの切れ目）で遷移。
                    //   _loopN は規定回数の再生完了でも遷移。それ以外はループ継続。
                    // 通常アニメ: AutoAdvance モードなら自動遷移。
                    _gifLoopCount++;
                    bool advance = _gifForceLoop
                        ? (_gifAdvancePending || (_gifLoopLimit > 0 && _gifLoopCount >= _gifLoopLimit))
                        : (_gifPlayMode == GifPlayMode.AutoAdvance);
                    if (advance)
                    {
                        StopGifAnimation();
                        NavigateNext();
                        return;
                    }
                    UpdateAnimStatusInfo();  // _loopN の「n/N回」表示を更新（ループ毎のみ=低頻度）
                }

                idx    = next;
                moved  = true;
                target += AnimDelayTicks(delays[next]);
            }
            if (!moved) return;

            _gifFrameIndex         = idx;
            _gifTargetImage.Source = frames[idx];
            UpdateAnimFrameInfo(idx + 1, frames.Length);
            _gifNextFrameTick = target;
        }

        /// <summary>ミリ秒を Stopwatch の ticks に変換する。</summary>
        private static long MsToTicks(int ms)
            => (long)((double)ms * Stopwatch.Frequency / 1000.0);

        // =========================================================
        // アニメ再生速度・逆再生（F60, v0.8.22）
        // =========================================================

        /// <summary>調整値（-250〜+250）→ 再生倍率。加速側と減速側は対称（+x と -x で逆数）。</summary>
        private static double AnimSpeedFactor(double adj)
            => adj >= 0 ? 1.0 + adj / 100.0 : 1.0 / (1.0 - adj / 100.0);

        /// <summary>フレーム遅延（ms）を、今の再生速度での Stopwatch ticks に換算する。</summary>
        private long AnimDelayTicks(int ms)
            => (long)(ms * Stopwatch.Frequency / 1000.0 / AnimSpeedFactor(_animSpeedAdj));

        private static string AnimSpeedText(double adj)
        {
            int    a    = (int)Math.Round(adj);
            string sign = a > 0 ? "+" : a < 0 ? "−" : "±";
            return $"再生速度: {sign}{Math.Abs(a)}%（{AnimSpeedFactor(a):0.00}倍）";
        }

        // =========================================================
        // ファイル名の再生識別子（F61, v0.8.26）
        // =========================================================

        private struct AnimIdent
        {
            public bool   Any;       // 識別子が1つでもあったか
            public int    Loop;      // 0=なし / 1=_loop・_loopN / 2=_once
            public int    LoopN;     // _loopN の N（0=_loop＝無制限）
            public int    Dir;       // 0=なし / +1=_forw / -1=_reve
            public bool   HasSpeed;  // _sNNN があったか
            public double SpeedAdj;  // _sNNN を速度の調整値（-250〜+250）に換算したもの
        }

        // 末尾の識別子1つ（拡張子を除いたファイル名に対して使う）
        private static readonly System.Text.RegularExpressions.Regex AnimIdentTail =
            new System.Text.RegularExpressions.Regex(@"_(loop(\d*)|once|reve|forw|s(\d+))$",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase |
                System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        /// <summary>
        /// ファイル名末尾の再生識別子を読む。末尾から1つずつ剥がし、識別子でない語が出たところで止める
        /// （末尾に並んだものだけが有効）。同じ種類が重なったら前（左）を採り、後ろを無視する。
        /// </summary>
        private static AnimIdent ParseAnimIdentifiers(string path)
        {
            var r    = new AnimIdent();
            var toks = new List<System.Text.RegularExpressions.Match>();
            string stem = Path.GetFileNameWithoutExtension(path) ?? "";
            System.Text.RegularExpressions.Match m;
            while ((m = AnimIdentTail.Match(stem)).Success)
            {
                toks.Add(m);
                stem = stem.Substring(0, m.Index);
            }

            for (int i = toks.Count - 1; i >= 0; i--)  // 剥がした順の逆＝左から右へ
            {
                var    t    = toks[i];
                string word = t.Groups[1].Value.ToLowerInvariant();
                r.Any = true;
                if (word.StartsWith("loop") || word == "once")
                {
                    if (r.Loop != 0) continue;
                    if (word == "once") { r.Loop = 2; continue; }
                    r.Loop = 1;
                    string n = t.Groups[2].Value;
                    r.LoopN = n.Length == 0 ? 0
                            : n.Length > 6  ? 999999
                            : Math.Max(1, int.Parse(n));
                }
                else if (word == "reve" || word == "forw")
                {
                    if (r.Dir == 0) r.Dir = word == "reve" ? -1 : +1;
                }
                else  // s数字
                {
                    if (r.HasSpeed) continue;
                    string d   = t.Groups[3].Value;
                    int    pct = d.Length > 6 ? 999999 : int.Parse(d);
                    r.HasSpeed = true;
                    r.SpeedAdj = PercentToSpeedAdj(pct);
                }
            }
            return r;
        }

        /// <summary>
        /// 等倍に対する%（_s150＝1.5倍）を速度の調整値へ換算する。範囲外は端に丸める
        /// （350%超＝+250＝3.5倍、約29%未満＝−250＝1/3.5倍。ユーザー指定 2026-11-26）。
        /// </summary>
        private static double PercentToSpeedAdj(int pct)
        {
            if (pct <= 0) return -AnimSpeedMax;
            double f   = pct / 100.0;
            double adj = f >= 1 ? (f - 1) * 100 : -(1 / f - 1) * 100;
            return Math.Max(-AnimSpeedMax, Math.Min(AnimSpeedMax, adj));
        }

        /// <summary>識別子付きファイルに入った: 今の状態を控えてから、識別子の指定で上書きする。</summary>
        private void EnterAnimIdent(string path, AnimIdent id)
        {
            _identPath        = path;
            _identSnapSpeed   = _animSpeedAdj;
            _identSnapReverse = _animReverse;
            _identSnapMode    = _gifPlayMode;

            if (id.Loop == 2)  _gifPlayMode  = GifPlayMode.AutoAdvance;  // _once: Loop 設定でも1回で次へ
            if (id.Dir  != 0)  _animReverse  = id.Dir < 0;
            if (id.HasSpeed)   _animSpeedAdj = id.SpeedAdj;
            _identOnceShown  = id.Loop == 2;
            _identDirShown   = id.Dir != 0;
            _identSpeedShown = id.HasSpeed;
        }

        /// <summary>
        /// 識別子付きファイルから別のファイルへ移った: 控えておいた速度・向き・再生モードへ戻す
        /// （そのファイルの間のキー操作も捨てる）。newPath が適用中のファイルと同じなら何もしない。
        /// </summary>
        private void LeaveAnimIdent(string newPath)
        {
            if (_identPath == null) return;
            if (newPath != null && string.Equals(_identPath, newPath, StringComparison.OrdinalIgnoreCase)) return;

            _identPath = null;
            // 押し続け中なら打ち切る（押し始めの値から計算し直すので、続けると一時的な速度が戻ってきてしまう）
            _speedUpDown = _speedDownDown = false;
            _speedResetLatched = false;
            _speedHoldDir      = 0;
            StopSpeedHoldTimer();

            _animSpeedAdj = _identSnapSpeed;
            _animReverse  = _identSnapReverse;
            _gifPlayMode  = _identSnapMode;
            _identSpeedShown = _identDirShown = _identOnceShown = false;
        }

        /// <summary>
        /// 再生速度の調整値を変える。再生中なら今のフレームの残り時間を新しい速度に合わせて伸縮させる
        /// （長押しで滑らかに変えたときに、コマの切り替わりがガクつかないように）。
        /// </summary>
        private void SetAnimSpeed(double adj, bool notify)
        {
            adj = Math.Max(-AnimSpeedMax, Math.Min(AnimSpeedMax, adj));
            int before = (int)Math.Round(_animSpeedAdj);

            if (Math.Abs(adj - _animSpeedAdj) > 1e-9)
            {
                if (_gifRenderingHandler != null && !_gifPaused)
                {
                    long now    = Stopwatch.GetTimestamp();
                    long remain = _gifNextFrameTick - now;
                    if (remain > 0)
                        _gifNextFrameTick = now + (long)(remain * AnimSpeedFactor(_animSpeedAdj) / AnimSpeedFactor(adj));
                }
                _animSpeedAdj    = adj;
                _identSpeedShown = false;  // 利用者が変えた → もう「ファイル指定」ではない（F61）
                UpdateAnimStatusInfo();
            }

            // 長押し中は数十ms毎に呼ばれるので、表示の数値が変わったとき（または通知が消えているとき）だけ描き直す。
            // 端に張り付いた状態の1回押しでも、今の値を見せるために通知は出す
            if (notify && ((int)Math.Round(adj) != before || NotifyPanel.Visibility != Visibility.Visible))
                ShowNotification(AnimSpeedText(adj), 1.5);
        }

        /// <summary>加速（dir=+1）/ 減速（dir=-1）キーが押された。キーリピートの KeyDown は呼ばないこと。</summary>
        private void BeginSpeedHold(int dir, Key key)
        {
            if (dir > 0) _speedUpDown = true; else _speedDownDown = true;

            // 加速＋減速の同時押し → 通常速度に戻す。両方離すまで以降の変化は止める
            if (_speedUpDown && _speedDownDown)
            {
                StopSpeedHoldTimer();
                _speedHoldDir      = 0;
                _speedResetLatched = true;
                SetAnimSpeed(0, notify: false);
                ShowNotification("再生速度: 通常（1.00倍）", 1.5);
                return;
            }
            if (_speedResetLatched) return;

            // 1回押しの分だけ即座に変え、押し続けていれば SpeedHoldTimer_Tick が滑らかに続ける
            _speedHoldDir       = dir;
            _speedHoldKey       = key;
            _speedHoldStartAdj  = _animSpeedAdj;
            _speedHoldStartTick = Stopwatch.GetTimestamp();
            SetAnimSpeed(_speedHoldStartAdj + dir * _settings.AnimSpeedStep, notify: true);

            if (_speedHoldTimer == null)
            {
                _speedHoldTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(15) };
                _speedHoldTimer.Tick += SpeedHoldTimer_Tick;
            }
            _speedHoldTimer.Start();
        }

        /// <summary>加速/減速キーが離された。</summary>
        private void EndSpeedHold(int dir)
        {
            if (dir > 0) _speedUpDown = false; else _speedDownDown = false;
            if (_speedHoldDir == dir) { _speedHoldDir = 0; StopSpeedHoldTimer(); }
            if (!_speedUpDown && !_speedDownDown)
            {
                _speedResetLatched = false;
                if (_settings.AnimSpeedRemember) PersistStateNow();  // 長押し中は書かず、離した時に1回だけ保存
            }
        }

        /// <summary>フォーカスを失ったとき等、押し続けの状態をすべて解除する。</summary>
        private void EndAllSpeedHold()
        {
            bool held = _speedUpDown || _speedDownDown;
            _speedUpDown = _speedDownDown = false;
            _speedResetLatched = false;
            _speedHoldDir = 0;
            StopSpeedHoldTimer();
            if (held && _settings.AnimSpeedRemember) PersistStateNow();
        }

        private void StopSpeedHoldTimer() => _speedHoldTimer?.Stop();

        /// <summary>
        /// 押し続け中の速度変化。押し始めの値から「刻み＋経過時間×変化率」で毎回計算し直す（誤差が積もらない）。
        /// 変化率は「通常速度から押し始めて AnimSpeedHoldTime 秒でちょうど端に届く」ように決める
        /// （最初の SpeedHoldDelaySec までは1回押し扱いで刻み分だけ。そこから残りを一定の速さで進む）。
        /// </summary>
        private void SpeedHoldTimer_Tick(object sender, EventArgs e)
        {
            // KeyUp を取りこぼした場合の保険（IME やフォーカス移動などで届かないことがある）
            if (_speedHoldDir == 0) { StopSpeedHoldTimer(); return; }
            if (!Keyboard.IsKeyDown(_speedHoldKey)) { EndSpeedHold(_speedHoldDir); return; }
            double t = (Stopwatch.GetTimestamp() - _speedHoldStartTick) / (double)Stopwatch.Frequency;
            if (t < SpeedHoldDelaySec) return;

            double step = _settings.AnimSpeedStep;
            double span = Math.Max(0.05, _settings.AnimSpeedHoldTime - SpeedHoldDelaySec);
            double rate = Math.Max(0, AnimSpeedMax - step) / span;  // %/秒
            SetAnimSpeed(_speedHoldStartAdj + _speedHoldDir * (step + rate * (t - SpeedHoldDelaySec)), notify: true);
        }

        /// <summary>逆再生 ON/OFF。再生中なら今のフレームから向きだけを変える。</summary>
        private void ToggleAnimReverse()
        {
            _animReverse   = !_animReverse;
            _identDirShown = false;  // 利用者が変えた → もう「ファイル指定」ではない（F61）
            if (!_animReverse) _gifReverseStartPending = false;
            ShowNotification(_animReverse ? "アニメ: 逆再生" : "アニメ: 順再生", 1.5);
            UpdateAnimStatusInfo();
            if (_settings.AnimSpeedRemember) PersistStateNow();
        }

        /// <summary>GIF再生モードを切替える（Loop ↔ AutoAdvance）。</summary>
        private void ToggleGifMode()
        {
            _gifPlayMode = (_gifPlayMode == GifPlayMode.Loop)
                ? GifPlayMode.AutoAdvance
                : GifPlayMode.Loop;
            _identOnceShown = false;  // 利用者が変えた → もう「ファイル指定」ではない（F61）

            ShowNotification(_gifPlayMode == GifPlayMode.Loop
                ? "アニメ: 無限ループ"
                : "アニメ: 1ループ→自動遷移");
            PersistStateNow();
            UpdateAnimStatusInfo();  // 再生中なら情報パネルの再生モード表示も追従（v0.8.8）
        }

        /// <summary>アニメの一時停止／再生を切替える。非表示中は無視。</summary>
        private void ToggleGifPausePlay()
        {
            if (_gifCurrentIdx < 0 || _gifRenderingHandler == null) return;

            _gifPaused = !_gifPaused;
            if (!_gifPaused)
            {
                // ポーズ解除時は目標時刻をリセット（長時間停止後の高速コマ飛びを防ぐ）
                int[] delays;
                lock (_cacheLock)
                {
                    if (_gifDelayCache.TryGetValue(_gifCurrentIdx, out delays))
                        _gifNextFrameTick = Stopwatch.GetTimestamp() + AnimDelayTicks(delays[_gifFrameIndex]);
                }
            }

            ShowNotification(_gifPaused ? "アニメ: 一時停止" : "アニメ: 再生");
            UpdateAnimStatusInfo();  // 情報パネルの一時停止表示を追従（v0.8.8）
        }

        /// <summary>
        /// アニメをコマ送り（forward=true）／コマ戻し（false）する。
        /// 「送り」は再生の向きに進む＝逆再生中はフレーム番号が減る向きになる（v0.8.23、ユーザー指定）。
        /// 再生中の場合は自動的に一時停止してからステップする。非表示中は無視。
        /// </summary>
        private void GifStepFrame(bool forward)
        {
            if (_gifCurrentIdx < 0) return;
            if (_animReverse) forward = !forward;

            BitmapSource[] frames;
            int[]          delays;
            int            avail;
            lock (_cacheLock)
            {
                if (!_gifFrameCache.TryGetValue(_gifCurrentIdx, out frames)) return;
                if (!_gifDelayCache.TryGetValue(_gifCurrentIdx, out delays)) return;
                _gifAvailCache.TryGetValue(_gifCurrentIdx, out avail);
            }
            if (avail <= 0) return;

            // 再生中なら自動的に一時停止
            if (!_gifPaused) _gifPaused = true;

            // デコード済み範囲内でループ（プログレッシブ再生中は範囲が伸びていく）
            _gifFrameIndex = forward
                ? (_gifFrameIndex + 1) % avail
                : (_gifFrameIndex - 1 + avail) % avail;

            if (_gifTargetImage != null)
                _gifTargetImage.Source = frames[_gifFrameIndex];
            UpdateAnimFrameInfo(_gifFrameIndex + 1, frames.Length);
            UpdateAnimStatusInfo();  // コマ送りで自動一時停止した場合の表示追従（v0.8.8）

            // ステップ後に再生再開した場合の目標時刻をリセット
            _gifNextFrameTick = Stopwatch.GetTimestamp() + AnimDelayTicks(delays[_gifFrameIndex]);
        }

        // =========================================================
        // ナビゲーション
        // =========================================================

        private void NavigateNext()
        {
            if (_clipFiles.Count == 0) return;

            // _loop識別子アニメの再生中はページ送りを即時実行せず、
            // 現在のループを末尾まで再生してから遷移する（v0.8.5新設・v0.8.8仕様）。
            // 2回目のページ送りで即時遷移（保留のキャンセル）。一時停止中は即時。
            if (_gifForceLoop && _gifCurrentIdx >= 0 && !_gifPaused && !_gifAdvancePending)
            {
                _gifAdvancePending = true;
                ShowNotification("ループ末尾で次へ（再押下で即時）", 1.0);
                return;
            }

            if (_displayMode == DisplayMode.Single)
            {
                int next = FindNextValid(_currentIndex, forward: true, step: 1);
                if (next >= 0) _currentIndex = next;
            }
            else
            {
                // 移動前に現在位置を履歴へ積む
                _navHistory.Push(_currentIndex);

                // SpreadStepSize がすべての条件（firstSingle先頭/最終ページ/横長）を包括するため
                // 特殊ケースの個別分岐は不要。step=1 なら +1、step=2 なら +2 で進む。
                int cnt  = _clipFiles.Count;
                int step = SpreadStepSize(_currentIndex);
                int next = _currentIndex + step;

                if (next < cnt)
                    _currentIndex = next;
                else
                    _currentIndex = 0;  // 末尾を越えたら先頭へラップ
            }

            ResetZoom();
            DisplayCurrent();
        }

        private void NavigatePrev()
        {
            if (_clipFiles.Count == 0) return;

            if (_displayMode == DisplayMode.Single)
            {
                int prev = FindNextValid(_currentIndex, forward: false, step: 1);
                if (prev >= 0) _currentIndex = prev;
            }
            else
            {
                if (_navHistory.Count > 0)
                {
                    // 履歴あり: 正確に前のアンカーへ戻る
                    _currentIndex = _navHistory.Pop();
                }
                else
                {
                    // 履歴なし（Home/End/PageSkip 後など）: IsWideImage で前ステップを逆算
                    int cnt = _clipFiles.Count;

                    if (_currentIndex == 0)
                    {
                        // 先頭 → 末尾へラップ
                        _currentIndex = cnt - 1;
                    }
                    else
                    {
                        // 直前アンカーの逆算:
                        //   現在が横長 or 直前が横長 → step=1 で来た（currentIndex-1）
                        //   それ以外                 → step=2 で来た（currentIndex-2）
                        // _firstSingle && idx==1 の場合も Math.Max(0, 1-2)=0 で正しく表紙へ戻る
                        int prev;
                        if (IsWideImage(_currentIndex))
                            prev = _currentIndex - 1;
                        else if (_currentIndex > 0 && IsWideImage(_currentIndex - 1))
                            prev = _currentIndex - 1;
                        else
                            prev = _currentIndex - 2;

                        _currentIndex = Math.Max(0, prev);
                    }
                }
            }

            ResetZoom();
            DisplayCurrent();
        }

        private void SingleStep()
        {
            if (_clipFiles.Count == 0) return;

            _currentIndex = (_currentIndex + 1) % _clipFiles.Count;
            // ずらす前の並びで積んだ履歴は無効。残すと「戻る」で旧い組へ飛びページを取りこぼす（v0.8.18）
            ClearNavHistory();
            ResetZoom();
            if (_displayMode == DisplayMode.Spread)
                DisplaySpreadSingleStep();
            else
                DisplayCurrent();
        }

        /// <summary>
        /// 単ページ送り（NumPad0）用の見開き表示。
        /// _currentIndex を起点に (_currentIndex, _currentIndex+1) を
        /// スライディングウィンドウとして表示する。
        /// SpreadStepSize による先読みルールを適用。
        /// </summary>
        private void DisplaySpreadSingleStep()
        {
            int count   = _clipFiles.Count;
            int idx     = _currentIndex;
            int pairIdx = (idx + 1 < count) ? idx + 1 : -1;

            ErrorText.Visibility = Visibility.Collapsed;

            // SpreadStepSize による表示判定
            if (SpreadStepSize(idx) == 1)
            {
                SpreadGrid.Visibility  = Visibility.Collapsed;
                SingleImage.Visibility = Visibility.Visible;
                SingleImage.Source     = LoadImageForDisplay(idx);
                UpdateInfoPanel();
                return;
            }

            _spreadPhase = idx & 1;  // ずらした後の並びを以降の基準にする（v0.8.18）

            BitmapSource idxBmp  = LoadImageForDisplay(idx);
            BitmapSource pairBmp = (pairIdx >= 0) ? LoadImageForDisplay(pairIdx) : null;

            SpreadGrid.Visibility  = Visibility.Visible;
            SingleImage.Visibility = Visibility.Collapsed;

            if (_bindingDirection == BindingDirection.Right)
            {
                RightImage.Source = idxBmp;
                LeftImage.Source  = pairBmp;
                UpdateInfoPanelWithIndices(pairIdx, idx);
            }
            else
            {
                LeftImage.Source  = idxBmp;
                RightImage.Source = pairBmp;
                UpdateInfoPanelWithIndices(idx, pairIdx);
            }
        }

        private int FindNextValid(int from, bool forward, int step)
        {
            int count = _clipFiles.Count;
            int dir   = forward ? 1 : -1;

            for (int i = 1; i <= count; i++)
            {
                int idx = ((from + dir * i * step) % count + count) % count;
                if (!_brokenFiles.Contains(idx))
                    return idx;
            }
            return -1;
        }

        // =========================================================
        // ズーム操作（F19）
        // =========================================================

        /// <summary>
        /// ページ遷移時の表示リセット（v0.8.3改定）。
        /// - 回転・反転は**保持**する（連続して横倒し画像を見る用途。アニメ・静止画共通）
        /// - ズーム倍率は ini の KeepZoomOnNavigate=True のとき保持、False（既定）でリセット
        /// - パン位置は常にリセット（倍率保持時も次ページは中央から）
        /// </summary>
        private void ResetZoom()
        {
            if (!_settings.KeepZoomOnNavigate)
                _zoomFactor = 1.0;
            ZoomScale.ScaleX   = _zoomFactor;
            ZoomScale.ScaleY   = _zoomFactor;
            ApplyImageTransform();  // 保持している回転・反転と回転FIT補正を再適用
            ZoomScale.CenterX  = 0;
            ZoomScale.CenterY  = 0;
            ZoomTranslate.X    = 0;
            ZoomTranslate.Y    = 0;
        }

        // =========================================================
        // 回転・反転（F3x）
        // =========================================================

        private void ApplyImageTransform()
        {
            ImageRotate.Angle = _rotationAngle;
            FlipScale.ScaleX  = _flipH ? -1.0 : 1.0;
            FlipScale.ScaleY  = _flipV ? -1.0 : 1.0;

            // 回転時FIT補正（v0.8.3）: 90/270°回転時は縦横が入れ替わるため、
            // 回転後の見た目サイズがビューポートに収まる（かつ最大化される）倍率を掛ける。
            double k = ComputeRotateFitFactor();
            RotateFitScale.ScaleX = k;
            RotateFitScale.ScaleY = k;

            UpdateTransformInfo();  // 回転・反転ステータス表示を追従（v0.8.5）
            if (_infoMode != InfoDisplayMode.Off)
                InfoZoom.Text = BuildZoomText(GetInfoTargetIndex());  // Fit の実倍率は回転補正込み（v0.8.28）
        }

        /// <summary>
        /// 90/270°回転時の FIT 補正倍率（それ以外・寸法未確定なら 1.0）。
        /// 単ページ: 画像の幅と高さを入れ替えて画面に収める。
        /// 見開き（v0.8.28 で対象に追加。従来は補正なしで、縦長2枚が細い帯のまま回っていた）:
        /// 左右の画像は画面中央を境に並び、回転も中央基準なので、回転後に要る大きさは
        /// 横 = 高さの大きい方、縦 = 2 × 幅の大きい方（左右の幅が違う・片側が空でも中央からはみ出さない）。
        /// </summary>
        private double ComputeRotateFitFactor()
        {
            if (_rotationAngle != 90 && _rotationAngle != 270) return 1.0;
            if (ActualWidth <= 0 || ActualHeight <= 0) return 1.0;

            double w, h;
            if (SingleImage.Visibility == Visibility.Visible)
            {
                w = SingleImage.ActualWidth;
                h = SingleImage.ActualHeight;
            }
            else if (SpreadGrid.Visibility == Visibility.Visible)
            {
                w = 2.0 * Math.Max(LeftImage.ActualWidth, RightImage.ActualWidth);
                h = Math.Max(LeftImage.ActualHeight, RightImage.ActualHeight);
            }
            else return 1.0;

            if (w <= 0 || h <= 0) return 1.0;
            return Math.Min(ActualWidth / h, ActualHeight / w);
        }

        /// <summary>
        /// 表示画像のレイアウトサイズ確定時に回転FIT補正を再計算する
        /// （ページ遷移でソースが変わった直後は ActualWidth が旧値のため、ここで追従させる）。
        /// </summary>
        private void SingleImage_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (_rotationAngle == 90 || _rotationAngle == 270)
                ApplyImageTransform();
        }

        private void RotateRight()
        {
            _rotationAngle = (_rotationAngle + 90) % 360;
            ApplyImageTransform();
        }

        private void RotateLeft()
        {
            _rotationAngle = (_rotationAngle + 270) % 360;
            ApplyImageTransform();
        }

        private void ToggleFlipH()
        {
            _flipH = !_flipH;
            ApplyImageTransform();
        }

        private void ToggleFlipV()
        {
            _flipV = !_flipV;
            ApplyImageTransform();
        }

        private void ApplyZoom(double delta, Point screenCenter)
        {
            double newFactor = _zoomFactor + delta;
            // Fit(倍率1.0)と原寸100%は、ホイールで通過するとき必ず踏む（スナップ）
            newFactor = SnapZoom(_zoomFactor, newFactor);
            newFactor = Math.Max(ZoomMin, Math.Min(ZoomMax, newFactor));

            if (Math.Abs(newFactor - _zoomFactor) < 0.001) return;

            double cx = screenCenter.X;
            double cy = screenCenter.Y;

            double scaleRatio  = newFactor / _zoomFactor;
            double newTransX   = cx - scaleRatio * (cx - ZoomTranslate.X);
            double newTransY   = cy - scaleRatio * (cy - ZoomTranslate.Y);

            _zoomFactor       = newFactor;
            ZoomScale.ScaleX  = newFactor;
            ZoomScale.ScaleY  = newFactor;
            ZoomScale.CenterX = 0;
            ZoomScale.CenterY = 0;
            ZoomTranslate.X   = newTransX;
            ZoomTranslate.Y   = newTransY;
            ClampPan();  // ズームアウトで画面外に取り残されないよう可動域へ引き戻す（v0.8.12）
            // 情報パネル表示中なら拡大率を即時反映
            if (_infoMode != InfoDisplayMode.Off)
                InfoZoom.Text = BuildZoomText(GetInfoTargetIndex());
        }

        // =========================================================
        // モード切替
        // =========================================================

        private void ToggleDisplayMode()
        {
            _displayMode = (_displayMode == DisplayMode.Single)
                ? DisplayMode.Spread : DisplayMode.Single;
            lock (_cacheLock) { _imageCache.Clear(); }
            ClearNavHistory();
            NormalizeAnchor();
            ResetZoom();
            DisplayCurrent();
            PersistStateNow();  // モード系トグルは即時保存（v0.8.5）
        }

        private void ToggleBindingDirection()
        {
            _bindingDirection = (_bindingDirection == BindingDirection.Right)
                ? BindingDirection.Left : BindingDirection.Right;
            _bindingBeforeBook = null;  // 手で切り替えた向きは利用者の選択として保存する（本の指定の一時上書きを解除）
            DisplayCurrent();
            PersistStateNow();
        }

        // F1: Basic ↔ Off トグル
        private void ToggleInfoDisplay()
        {
            _infoMode = (_infoMode == InfoDisplayMode.Off)
                ? InfoDisplayMode.Basic
                : InfoDisplayMode.Off;
            InfoPanel.Visibility = _infoMode != InfoDisplayMode.Off
                ? Visibility.Visible : Visibility.Collapsed;
            if (_infoMode != InfoDisplayMode.Off) UpdateInfoPanel();
            PersistStateNow();
        }

        // Tab: Off → Basic → Detailed サイクル
        private void CycleInfoDisplay()
        {
            if      (_infoMode == InfoDisplayMode.Off)      _infoMode = InfoDisplayMode.Basic;
            else if (_infoMode == InfoDisplayMode.Basic)    _infoMode = InfoDisplayMode.Detailed;
            else                                             _infoMode = InfoDisplayMode.Off;

            InfoPanel.Visibility = _infoMode != InfoDisplayMode.Off
                ? Visibility.Visible : Visibility.Collapsed;
            if (_infoMode != InfoDisplayMode.Off) UpdateInfoPanel();
            PersistStateNow();
        }

        private void ToggleFirstSingle()
        {
            // v0.8.18 改定: この機能が作用するのは先頭ページ表示時のみ。
            // 現在の並び（アンカー・位相）には触らない。先頭ページ表示中だけ見た目が変わる。
            _firstSingle = !_firstSingle;
            ClearNavHistory();
            DisplayCurrent();
            // 先頭以外では見た目が変わらないので、切り替わったことを通知で示す
            ShowNotification(_firstSingle ? "先頭単独表示: ON" : "先頭単独表示: OFF");
            PersistStateNow();
        }

        // =========================================================
        // スクリーン配置
        // =========================================================

        private void ApplyTargetScreen(int screenIndex)
        {
            var screens = WinForms.Screen.AllScreens;

            WinForms.Screen target = (screenIndex >= 0 && screenIndex < screens.Length)
                ? screens[screenIndex]
                : WinForms.Screen.PrimaryScreen;

            var source = PresentationSource.FromVisual(this);
            double dpiX = 1.0, dpiY = 1.0;
            if (source?.CompositionTarget != null)
            {
                dpiX = source.CompositionTarget.TransformFromDevice.M11;
                dpiY = source.CompositionTarget.TransformFromDevice.M22;
            }

            WindowState = WindowState.Normal;
            Left   = target.Bounds.Left   * dpiX;
            Top    = target.Bounds.Top    * dpiY;
            Width  = target.Bounds.Width  * dpiX;
            Height = target.Bounds.Height * dpiY;
            WindowState = WindowState.Maximized;
        }

        /// <summary>
        /// ウィンドウが今乗っているモニタの番号（AllScreens のインデックス）。特定できなければ -1。
        /// </summary>
        private int CurrentScreenIndex()
        {
            try
            {
                IntPtr hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                if (hwnd == IntPtr.Zero) return -1;
                string name = WinForms.Screen.FromHandle(hwnd).DeviceName;
                var screens = WinForms.Screen.AllScreens;
                for (int i = 0; i < screens.Length; i++)
                    if (screens[i].DeviceName == name) return i;
            }
            catch { /* 取得できなければ未記録扱い */ }
            return -1;
        }

        /// <summary>
        /// フルスクリーン化に使うモニタ番号（v0.8.13）。
        /// 前回終了時のモニタ（[State] LastScreen）を優先し、モニタ構成が変わって
        /// 無効になっていれば [Settings] TargetScreen へフォールバックする。
        /// </summary>
        private int EffectiveScreenIndex()
        {
            int count = WinForms.Screen.AllScreens.Length;
            if (_settings.LastScreen >= 0 && _settings.LastScreen < count)
                return _settings.LastScreen;
            return _settings.TargetScreen;
        }

        /// <summary>
        /// 復元したウィンドウ位置がどのモニタにも掛かっていない場合に、画面内へ引き戻す（v0.8.13）。
        /// サブモニタを外した状態で起動すると、前回位置が仮想デスクトップ外になって
        /// ウィンドウが見えなくなるのを防ぐ。
        /// </summary>
        private void EnsureWindowedPositionVisible()
        {
            var source = PresentationSource.FromVisual(this);
            double sx = 1.0, sy = 1.0;
            if (source?.CompositionTarget != null)
            {
                sx = source.CompositionTarget.TransformToDevice.M11;
                sy = source.CompositionTarget.TransformToDevice.M22;
            }
            if (sx <= 0 || sy <= 0) return;

            var rect = new System.Drawing.Rectangle(
                (int)Math.Round(Left   * sx), (int)Math.Round(Top    * sy),
                Math.Max(1, (int)Math.Round(Width * sx)), Math.Max(1, (int)Math.Round(Height * sy)));

            foreach (var s in WinForms.Screen.AllScreens)
                if (s.WorkingArea.IntersectsWith(rect)) return;  // どこかのモニタに掛かっていればそのまま

            var screens = WinForms.Screen.AllScreens;
            int idx = EffectiveScreenIndex();
            var fallback = (idx >= 0 && idx < screens.Length) ? screens[idx] : WinForms.Screen.PrimaryScreen;
            Left = fallback.WorkingArea.Left / sx + 40;
            Top  = fallback.WorkingArea.Top  / sy + 40;
            _windowedLeft = Left;
            _windowedTop  = Top;
        }

        // =========================================================
        // ナビゲーション拡張（F24/F29/F30）
        // =========================================================

        // F24: 先頭ファイルへジャンプ
        private void NavigateHome()
        {
            if (_clipFiles.Count == 0) return;
            _currentIndex = 0;
            ClearNavHistory();
            ResetZoom();
            DisplayCurrent();
        }

        // F24: 末尾ファイルへジャンプ
        private void NavigateEnd()
        {
            if (_clipFiles.Count == 0) return;
            _currentIndex = _clipFiles.Count - 1;
            ClearNavHistory();
            ResetZoom();
            DisplayCurrent();
        }

        // F29: 複数ページスキップ（非ループ）
        private void NavigatePageSkip(bool forward)
        {
            if (_clipFiles.Count == 0) return;
            int skip   = _settings.PageSkipCount;
            int target = forward
                ? Math.Min(_currentIndex + skip, _clipFiles.Count - 1)
                : Math.Max(_currentIndex - skip, 0);
            if (target == _currentIndex) return;
            _currentIndex = target;
            ClearNavHistory();
            NormalizeAnchor();
            ResetZoom();
            DisplayCurrent();
        }

        // F30: 兄弟ディレクトリ（またはアーカイブモード時は兄弟アーカイブ）へ移動
        private void NavigateSiblingDirectory(bool next)
        {
            if (_clipFiles.Count == 0) return;

            // アーカイブモード: 同フォルダ内の隣接アーカイブへ移動
            if (_currentArchivePath != null)
            {
                NavigateSiblingArchive(next);
                return;
            }

            string currentDir = Path.GetDirectoryName(_clipFiles[_currentIndex]);
            if (string.IsNullOrEmpty(currentDir)) return;

            string parentDir = Path.GetDirectoryName(currentDir);
            if (string.IsNullOrEmpty(parentDir)) return;

            List<string> siblings;
            try
            {
                siblings = new List<string>(Directory.GetDirectories(parentDir));
            }
            catch { return; }

            siblings.Sort(NaturalSort.Comparer);

            int currentPos = siblings.FindIndex(
                d => string.Equals(
                    Path.GetFullPath(d),
                    Path.GetFullPath(currentDir),
                    StringComparison.OrdinalIgnoreCase));

            if (currentPos < 0) return;

            int pos = currentPos;

            while (true)
            {
                pos = next ? pos + 1 : pos - 1;

                if (next && pos >= siblings.Count)
                {
                    ShowNotification("最下位ディレクトリです");
                    return;
                }
                if (!next && pos < 0)
                {
                    ShowNotification("最上位ディレクトリです");
                    return;
                }

                try
                {
                    var files = new List<string>();
                    foreach (string ext in _viewerExtPatterns)
                        files.AddRange(Directory.GetFiles(LongPath.Fix(siblings[pos]), ext));

                    if (files.Count > 0)
                    {
                        files.Sort(NaturalSort.Comparer);
                        _clipFiles        = files;
                        _currentDirectory = siblings[pos];
                        ClearImageCaches();
                        ClearNavHistory();
                        _currentIndex = 0;
                        ResetSpreadPhase();
                        ResetZoom();
                        SeekFirstValid();
                        return;
                    }
                }
                catch { /* アクセス不能ディレクトリはスキップ */ }
            }
        }

        /// <summary>
        /// アーカイブモード時、同フォルダ内の前後アーカイブへ移動する。
        /// Up/Down キーで兄弟ディレクトリと同様に動作。
        /// </summary>
        private void NavigateSiblingArchive(bool next)
        {
            string parentDir = Path.GetDirectoryName(_currentArchivePath);
            if (string.IsNullOrEmpty(parentDir)) return;

            var archives = new List<string>();
            try
            {
                foreach (string ae in _archiveExts)
                    archives.AddRange(Directory.GetFiles(LongPath.Fix(parentDir), "*" + ae));
            }
            catch { return; }

            archives.Sort(NaturalSort.Comparer);

            int pos = archives.FindIndex(
                a => string.Equals(Path.GetFullPath(a),
                                   Path.GetFullPath(_currentArchivePath),
                                   StringComparison.OrdinalIgnoreCase));
            int newPos;
            if (pos >= 0)
            {
                newPos = next ? pos + 1 : pos - 1;
            }
            else
            {
                // 開いている間に名前変更・移動・削除されて見当たらない（v0.8.27）:
                // 元の名前が並んでいた位置を基準に前後を決める（パスの前置きの違いを避けてファイル名で比べる）
                string curName = Path.GetFileName(_currentArchivePath);
                int ins = archives.FindIndex(a => NaturalSort.Comparer(Path.GetFileName(a), curName) > 0);
                if (ins < 0) ins = archives.Count;
                newPos = next ? ins : ins - 1;
            }
            if (next  && newPos >= archives.Count) { ShowNotification("最後のアーカイブです"); return; }
            if (!next && newPos < 0)               { ShowNotification("最初のアーカイブです"); return; }

            StopGifAnimation();
            ResetZoom();
            LoadArchiveAsync(archives[newPos]);
        }

        // =========================================================
        // 外部連携（F26/F27/F28）
        // =========================================================

        // 操作対象ファイルインデックス取得（見開き時は右ページ優先）
        // SpreadStepSize==1（単独表示）の場合は _currentIndex そのものを返す
        private int GetOperationTargetIndex()
        {
            if (_displayMode == DisplayMode.Spread && SpreadStepSize(_currentIndex) == 2)
            {
                int leftIdx, rightIdx;
                ResolveSpreadIndices(out leftIdx, out rightIdx);
                return (rightIdx >= 0) ? rightIdx : (leftIdx >= 0 ? leftIdx : _currentIndex);
            }
            return _currentIndex;
        }

        // F26: 外部エディタで開く（Ctrl+E）
        private void OpenExternalEditor()
        {
            if (string.IsNullOrWhiteSpace(_settings.ExternalEditor))
            {
                ShowNotification("エラー：外部エディタが設定されていません");
                return;
            }
            if (!File.Exists(_settings.ExternalEditor))
            {
                ShowNotification("エラー：外部エディタが見つかりません");
                return;
            }

            int targetIdx = GetOperationTargetIndex();
            if (targetIdx < 0 || targetIdx >= _clipFiles.Count) return;

            try
            {
                string src = _clipFiles[targetIdx];
                EnsureExtracted(src);  // 遅延展開ZIPのエントリなら実体化（v0.8.4）

                // アーカイブ内画像をそのまま渡すと、エディタでの保存先が %TEMP% 配下＝
                // ClipViewer が消すフォルダになり、編集結果が後で黙って失われる。
                // 参照元アーカイブと同じフォルダへ実体を書き出してから渡す（F57, v0.8.15）
                bool   exported = (_currentArchivePath != null);
                string path     = exported ? ExportForEditing(src) : src;
                if (path == null) return;  // 書き出し失敗（通知済み）

                Process.Start(_settings.ExternalEditor, $"\"{path}\"");

                if (exported) ScheduleExportCleanup(path);
            }
            catch
            {
                ShowNotification("エラー：外部エディタの起動に失敗しました");
            }
        }

        // =========================================================
        // アーカイブ内画像の編集用書き出し（F57, v0.8.15）
        //
        // 「エディタが読み込み終わるまでは実体を生かし、その後は自動で片付ける」方針。
        // 削除はゴミ箱送り（SHFileOperation の FOF_ALLOWUNDO）。
        // =========================================================

        /// <summary>書き出したファイルと、その直後の状態（変更検出用）。</summary>
        private class PendingExport
        {
            public string   Path;
            public long     Size;
            public DateTime WriteUtc;
        }

        private readonly List<PendingExport> _pendingExports = new List<PendingExport>();
        private readonly object              _exportLock     = new object();

        /// <summary>
        /// アーカイブ内画像を編集用にアーカイブと同じフォルダへ書き出し、そのパスを返す。
        /// 命名は `&lt;元の名前&gt;_export&lt;拡張子&gt;`（例: `001_export.png`）。
        /// 接頭辞ではなく接尾辞にしてあるのは、`_` 始まりだとフォルダ先頭に居座って邪魔だったため。
        /// 識別子自体は残す＝クラッシュ等で残った書き出しファイルを目視で見分けられるようにするため
        /// （自動削除の追跡は `_pendingExports` のメモリ上のみで、起動時スイープが無い）。
        /// **同名ファイルが既にあればエラーで中止**（上書きも流用もしない）。失敗時は通知して null。
        /// </summary>
        private string ExportForEditing(string tempPath)
        {
            try
            {
                string dir = Path.GetDirectoryName(_currentArchivePath);
                if (string.IsNullOrEmpty(dir))
                {
                    ShowNotification("エラー：アーカイブの場所を特定できません");
                    return null;
                }

                string name = Path.GetFileNameWithoutExtension(tempPath) + "_export" + Path.GetExtension(tempPath);
                string dest = Path.Combine(dir, name);

                if (File.Exists(LongPath.Fix(dest)))
                {
                    ShowNotification($"エラー：{name} が既に存在します");
                    return null;
                }

                File.Copy(LongPath.Fix(tempPath), LongPath.Fix(dest), overwrite: false);
                ShowNotification($"編集用に書き出しました: {name}", 1.5);
                return dest;
            }
            catch
            {
                // 書き込み不可（読み取り専用メディア・権限なし等）
                ShowNotification("エラー：編集用ファイルを書き出せませんでした");
                return null;
            }
        }

        /// <summary>
        /// 書き出したファイルの自動削除を予約する。
        /// エディタのプロセスを1秒間隔・最大30秒で探し、確認できたら
        /// `ExportCleanupDelay` 秒後にゴミ箱へ送る。確認できなければ削除しない。
        /// </summary>
        private void ScheduleExportCleanup(string exportPath)
        {
            PendingExport pending;
            try
            {
                var fi = new FileInfo(LongPath.Fix(exportPath));
                pending = new PendingExport
                {
                    Path     = exportPath,
                    Size     = fi.Length,
                    WriteUtc = fi.LastWriteTimeUtc,
                };
            }
            catch { return; }

            int delay = _settings.ExportCleanupDelay;
            if (delay < 0) return;  // -1 = 自動削除しない（終了時にも対象にしない）

            lock (_exportLock) { _pendingExports.Add(pending); }

            string editorName = Path.GetFileNameWithoutExtension(_settings.ExternalEditor);
            Task.Run(async () =>
            {
                // ① エディタの起動確認。CSP のように「起動済なら既存インスタンスへ渡して
                //    自分は終了する」型があるため、Process.Start の戻り値ではなく実行ファイル名で探す
                bool running = false;
                for (int i = 0; i < 30; i++)
                {
                    if (IsProcessRunning(editorName)) { running = true; break; }
                    await Task.Delay(1000);
                }
                if (!running)
                {
                    // 起動を確認できない＝渡せていない可能性がある。消さずに残す
                    lock (_exportLock) { _pendingExports.Remove(pending); }
                    return;
                }

                if (delay > 0) await Task.Delay(delay * 1000);
                TryCleanupExport(pending);
            });
        }

        /// <summary>指定した実行ファイル名（拡張子なし）のプロセスが動いているか。</summary>
        private static bool IsProcessRunning(string exeNameWithoutExtension)
        {
            if (string.IsNullOrEmpty(exeNameWithoutExtension)) return false;
            Process[] procs = null;
            try
            {
                procs = Process.GetProcessesByName(exeNameWithoutExtension);
                return procs.Length > 0;
            }
            catch { return false; }
            finally
            {
                if (procs != null) foreach (var p in procs) p.Dispose();
            }
        }

        /// <summary>
        /// 書き出しファイルをゴミ箱へ送る。ただし**書き出した後に中身が変わっていたら残す**
        /// （エディタから上書き保存された＝生きた成果物とみなす）。
        /// </summary>
        private void TryCleanupExport(PendingExport pending)
        {
            lock (_exportLock)
            {
                if (!_pendingExports.Remove(pending)) return;  // 既に処理済み
            }
            try
            {
                string fixedPath = LongPath.Fix(pending.Path);
                if (!File.Exists(fixedPath)) return;

                var fi = new FileInfo(fixedPath);
                if (fi.Length != pending.Size || fi.LastWriteTimeUtc != pending.WriteUtc)
                    return;  // 編集されている → 消さない

                RecycleFile(pending.Path);
            }
            catch { /* 削除失敗は放置（次回以降の手動整理に任せる） */ }
        }

        /// <summary>終了時に、未処理の書き出しファイルをまとめて処理する。</summary>
        private void CleanupPendingExports()
        {
            PendingExport[] rest;
            lock (_exportLock) { rest = _pendingExports.ToArray(); }
            foreach (var p in rest) TryCleanupExport(p);
        }

        // ---- ゴミ箱送り（SHFileOperation）----
        // VB の FileSystem.DeleteFile はエラー時にダイアログを出すため、背景処理には使えない
        // （モーダルダイアログでアプリが止まる）。FOF_NOERRORUI で完全に無音にする。

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd;
            public uint   wFunc;
            public string pFrom;
            public string pTo;
            public ushort fFlags;
            public bool   fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string lpszProgressTitle;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHFileOperation(ref SHFILEOPSTRUCT lpFileOp);

        private const uint   FO_DELETE          = 0x0003;
        private const ushort FOF_SILENT         = 0x0004;
        private const ushort FOF_NOCONFIRMATION = 0x0010;
        private const ushort FOF_ALLOWUNDO      = 0x0040;
        private const ushort FOF_NOERRORUI      = 0x0400;

        /// <summary>ファイルを無音でゴミ箱へ送る（確認・エラーダイアログとも出さない）。</summary>
        private static void RecycleFile(string path)
        {
            var op = new SHFILEOPSTRUCT
            {
                wFunc  = FO_DELETE,
                pFrom  = path + "\0\0",   // ダブルNULL終端が必要
                fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI,
            };
            SHFileOperation(ref op);
        }

        // F27: ファイルを SaveDirectory にコピー（Insert）
        private void SaveCurrentFile()
        {
            if (string.IsNullOrWhiteSpace(_settings.SaveDirectory))
            {
                ShowNotification("エラー：保存先が設定されていません");
                return;
            }
            if (!Directory.Exists(_settings.SaveDirectory))
            {
                ShowNotification("エラー：保存先ディレクトリが見つかりません");
                return;
            }

            int targetIdx = GetOperationTargetIndex();
            if (targetIdx < 0 || targetIdx >= _clipFiles.Count) return;

            try
            {
                string src  = _clipFiles[targetIdx];
                EnsureExtracted(src);  // 遅延展開ZIPのエントリなら実体化（v0.8.4）
                string dest = Path.Combine(_settings.SaveDirectory, Path.GetFileName(src));
                File.Copy(LongPath.Fix(src), dest, overwrite: true);
                ShowNotification($"{Path.GetFileName(src)} を保存しました", 1.0);
            }
            catch
            {
                ShowNotification("エラー：ファイルの保存に失敗しました");
            }
        }

        // Ctrl+S: 表示中ファイルをダイアログ指定の場所へコピー
        // 見開きモードは _currentIndex（ファイル名が若い方）を対象とする
        private void SaveCurrentFileAs()
        {
            if (_clipFiles.Count == 0) return;

            string sourcePath = _clipFiles[_currentIndex];

            // 初期ディレクトリ = 表示中画像のある場所。アーカイブ時はアーカイブ本体のある場所。
            // アーカイブ内画像は _clipFiles[idx] が %TEMP% 展開先なので、
            // アーカイブのパスからフォルダを求める（v0.8.18）。
            // srcDir が無効なときのみ、前回の保存先 → マイピクチャの順でフォールバック。
            string srcDir = (_currentArchivePath != null)
                          ? Path.GetDirectoryName(_currentArchivePath)
                          : Path.GetDirectoryName(sourcePath);

            string initDir =
                  (!string.IsNullOrWhiteSpace(srcDir) && Directory.Exists(srcDir))
                      ? srcDir
                : (!string.IsNullOrWhiteSpace(_settings.SaveDirectory) && Directory.Exists(_settings.SaveDirectory))
                      ? _settings.SaveDirectory
                      : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);

            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title           = "ファイルのコピー先を指定",
                FileName        = Path.GetFileName(sourcePath),
                Filter          = "All Files (*.*)|*.*",
                InitialDirectory = initDir,
            };

            if (dlg.ShowDialog(this) != true) return;

            try
            {
                EnsureExtracted(sourcePath);  // 遅延展開ZIPのエントリなら実体化（v0.8.4）
                File.Copy(LongPath.Fix(sourcePath), dlg.FileName, overwrite: true);
            }
            catch
            {
                ShowNotification("エラー：ファイルのコピーに失敗しました");
            }
        }

        // F40: 表示中ファイルをごみ箱に送る（Delete）
        private void DeleteCurrentFile()
        {
            if (_clipFiles.Count == 0) return;

            // アーカイブモード時はガード
            if (_currentArchivePath != null)
            {
                ShowNotification("アーカイブ内画像は削除できません", 1.0);
                return;
            }

            int    targetIdx = _currentIndex;
            string filePath  = _clipFiles[targetIdx];
            string fileName  = Path.GetFileName(filePath);

            try
            {
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(
                    filePath,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            }
            catch
            {
                ShowNotification("エラー：ファイルの削除に失敗しました");
                return;
            }

            // アニメ再生中なら停止
            StopGifAnimation();

            // プリフェッチ停止 → インデックスずれを防ぐためキャッシュ全クリア
            _prefetchCts?.Cancel();
            _clipFiles.RemoveAt(targetIdx);
            ClearImageCaches();

            ShowNotification($"{fileName} を削除しました", 1.0);

            if (_clipFiles.Count == 0)
            {
                _currentIndex = -1;
                ResetZoom();
                SingleImage.Source = null;
                LeftImage.Source   = null;
                RightImage.Source  = null;
                ShowError("表示できるファイルがありません。\n\nEsc で終了");
                return;
            }

            // インデックスを有効範囲内に調整
            if (_currentIndex >= _clipFiles.Count)
                _currentIndex = _clipFiles.Count - 1;

            ResetZoom();
            DisplayCurrent();
        }

        // F28: 画像をクリップボードにコピー（Ctrl+C）
        // アニメ再生中の場合はコピー時点のフレーム静止画をコピーする
        private void CopyToClipboard()
        {
            int targetIdx = GetOperationTargetIndex();
            if (targetIdx < 0 || targetIdx >= _clipFiles.Count) return;

            string ext = Path.GetExtension(_clipFiles[targetIdx]).ToLowerInvariant();
            if (ext == ".clip" || ext == ".psd")
            {
                ShowNotification("エラー：このファイル形式はクリップボードにコピーできません");
                return;
            }

            BitmapSource copySource = null;

            // アニメ再生中（対象インデックスがアニメ再生中）なら現フレームを使用
            if (_gifCurrentIdx == targetIdx && _gifRenderingHandler != null)
            {
                lock (_cacheLock)
                {
                    if (_gifFrameCache.TryGetValue(targetIdx, out BitmapSource[] frames)
                        && frames != null && _gifFrameIndex < frames.Length)
                    {
                        copySource = frames[_gifFrameIndex];
                    }
                }
            }

            // アニメ未再生 or フレーム取得失敗 → 通常の静止画
            if (copySource == null)
                copySource = LoadImage(targetIdx);

            if (copySource == null)
            {
                ShowNotification("エラー：画像を読み込めません");
                return;
            }

            try
            {
                Clipboard.SetImage(copySource);
                ShowNotification("クリップボードにコピーしました", 1.0);
            }
            catch
            {
                ShowNotification("エラー：クリップボードへのコピーに失敗しました");
            }
        }

        // ini ファイルをエディタで開く（F32）
        private void OpenIniFile()
        {
            string iniPath = Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "ClipViewer.ini");
            if (!File.Exists(iniPath))
            {
                ShowNotification("エラー：iniファイルが見つかりません");
                return;
            }
            try
            {
                Process.Start(iniPath);
            }
            catch
            {
                ShowNotification("エラー：iniファイルを開けませんでした");
            }
        }

        // =========================================================
        // 操作エラー通知（3秒自動消去）
        // =========================================================

        private void ShowNotification(string message, double seconds = 3.0)
        {
            NotifyText.Text        = message;
            NotifyPanel.Visibility = Visibility.Visible;

            _notifyTimer?.Stop();
            _notifyTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
            _notifyTimer.Tick += (s, e) =>
            {
                NotifyPanel.Visibility = Visibility.Collapsed;
                _notifyTimer.Stop();
            };
            _notifyTimer.Start();
        }

        // =========================================================
        // エラー表示
        // =========================================================

        private void ShowError(string message)
        {
            SingleImage.Visibility = Visibility.Collapsed;
            SpreadGrid.Visibility  = Visibility.Collapsed;
            ErrorText.Text         = message;
            ErrorText.Visibility   = Visibility.Visible;
        }

        // =========================================================
        // 起動時スクリーン配置（Loaded イベント）
        // =========================================================

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            if (_isFullscreen)
            {
                // 前回終了時のモニタを優先して復元する（v0.8.13。従来は常に TargetScreen だったため
                // サブモニタで使っていてもメインモニタに戻っていた）
                ApplyTargetScreen(EffectiveScreenIndex());
            }
            else
            {
                // ini の値を控えてから適用する（WindowState を変えると
                // LocationChanged/SizeChanged が既定位置で発火して _windowed* を潰すため。v0.8.13）
                double left = _settings.LastWindowedLeft,  top    = _settings.LastWindowedTop;
                double w    = _settings.LastWindowedWidth, height = _settings.LastWindowedHeight;

                WindowStyle = WindowStyle.SingleBorderWindow;
                WindowState = WindowState.Normal;
                Left        = left;
                Top         = top;
                Width       = w;
                Height      = height;
                Cursor      = Cursors.Arrow;

                _windowedLeft  = left; _windowedTop    = top;
                _windowedWidth = w;    _windowedHeight = height;
                EnsureWindowedPositionVisible();  // モニタ構成が変わっていた場合の救済（v0.8.13）
            }
            _windowPosRestored = true;  // ここから先の移動・リサイズは記憶対象

            // 表示領域が確定したのでフィルタパイプラインを有効化（F49/F50）。
            // コンストラクタ時点では ActualWidth=0 のため初回表示はフィルタなし → ここで適用し直す。
            _uiReady = true;
            UpdateViewportSize();
            RefreshFilterIfNeeded();
            StartPrefetchSmart();  // ウィンドウ表示が済んでから先読み開始（アニメデコード中は保留）
            StartupLog("Window_Loaded 完了（起動シーケンス終了）");

            // キー重複の点検と、ini の保存の監視（即時反映）を始める（v0.8.24）
            CheckKeyConflicts();
            StartIniWatcher();

            // 強制終了などで残った古い一時展開フォルダを背景で掃除（v0.8.4）
            Task.Run(new Action(CleanupStaleTempDirs));
        }

        private void Window_LocationChanged(object sender, EventArgs e)
        {
            if (!_isFullscreen && _windowPosRestored)
            {
                _windowedLeft = Left;
                _windowedTop  = Top;
            }
        }

        private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (!_isFullscreen && _windowPosRestored)
            {
                _windowedWidth  = Width;
                _windowedHeight = Height;
            }
            InfoStackPanel.MaxWidth = ActualWidth * 0.20;

            // 表示領域変化 → フィルタ済みキャッシュのサイズが合わなくなるため再フィルタ（デバウンス付き）
            UpdateViewportSize();
            ScheduleFilterRefresh();
            ClampPan();  // ウィンドウ/フルスクリーン切替で画像が画面外に残らないように（v0.8.12）
        }

        // =========================================================
        // 終了時状態保存（F16）
        // =========================================================

        private void Window_Closing(object sender, CancelEventArgs e)
        {
            _prefetchCts?.Cancel();
            try { _iniWatcher?.Dispose(); } catch { }  // 終了処理中の自己書き込みに反応させない（v0.8.24）
            _iniWatcher = null;
            SaveArchivePosition();  // アーカイブ閲覧中なら表示位置を記録（F52）
            CleanupPendingExports();  // 未処理の編集用書き出しを片付ける（F57, v0.8.15）
            CleanupTempDir();
            // 非アクティブのまま閉じられた場合（タスクバーから閉じる等）でも、
            // 起動中に外部編集された ini を取り込んでから保存する（上書き消失防止）
            TryReloadIniConfig(notify: false);
            PersistStateNow();
        }

        // =========================================================
        // ini 外部変更の自動再読み込み（F54, v0.8.6）
        // F2でエディタ編集→保存→ウィンドウに戻った時点（Activated）で自動反映する。
        // [State] セクションはアプリが所有するため取り込まず、実行中の状態を維持する。
        // =========================================================

        private void Window_Activated(object sender, EventArgs e)
        {
            TryReloadIniConfig(notify: true);
        }

        /// <summary>外部で変更された ini を読み直して反映する。読めなかった（書き込み途中等）ときだけ false。</summary>
        private bool TryReloadIniConfig(bool notify)
        {
            if (!IniFileManager.HasExternalChange()) return true;
            AppSettings fresh = IniFileManager.TryParseForReload();
            if (fresh == null) return false;  // 読取失敗（書き込み途中等）は現状維持。呼び出し側が再試行する

            _settings = fresh;
            SyncStateToSettings();  // [State] は実行中の値で上書き（外部編集の反映対象は設定セクションのみ）
            ApplyFilterToggle();    // フィルタ設定が変わっていれば背景で再生成（署名不変なら no-op）
            if (notify) ShowNotification("iniの変更を読み込みました", 1.5);
            CheckKeyConflicts();    // 重複があれば警告を出し、直っていれば消す（v0.8.24）
            return true;
        }

        /// <summary>現在の動作状態を _settings の [State] へ反映する。</summary>
        private void SyncStateToSettings()
        {
            _settings.LastMode           = _displayMode;
            // EPUB/PDF の指定で一時的に向きを変えている間は、利用者自身の向きを保存する（非永続、v0.8.21 修正）
            _settings.LastBinding        = _bindingBeforeBook ?? _bindingDirection;
            _settings.LastInfoMode       = _infoMode;
            _settings.LastFirstSingle    = _firstSingle;
            // 再生識別子付きファイルを見ている間は、入る前に控えた値を保存する（ファイル指定・一時操作は残さない、F61）
            bool ident = _identPath != null;
            _settings.LastGifPlayMode    = ident ? _identSnapMode    : _gifPlayMode;
            _settings.LastAnimSpeed      = Math.Round(ident ? _identSnapSpeed : _animSpeedAdj, 1);
            _settings.LastAnimReverse    = ident ? _identSnapReverse : _animReverse;
            _settings.LastIsFullscreen   = _isFullscreen;
            _settings.LastWindowedLeft   = _windowedLeft;
            _settings.LastWindowedTop    = _windowedTop;
            _settings.LastWindowedWidth  = _windowedWidth;
            _settings.LastWindowedHeight = _windowedHeight;
            // 表示中のモニタを記録（v0.8.13）。取得できないときは前回値を残す
            int screen = CurrentScreenIndex();
            if (screen >= 0) _settings.LastScreen = screen;
        }

        /// <summary>
        /// 現在状態を即時に ini へ永続化する（v0.8.5）。
        /// モード系トグル操作のたびに呼ぶことで、多重起動時の
        /// 「最後に閉じたインスタンスによる巻き戻り」と強制終了での消失を防ぐ。
        /// （ウィンドウ位置・サイズは移動のたびには保存せず、トグル時・終了時に同乗する）
        /// </summary>
        private void PersistStateNow()
        {
            SyncStateToSettings();
            IniFileManager.Save(_settings);
        }

        // =========================================================
        // マウスイベント（F19 ズーム / F20 ドラッグ）
        // =========================================================

        private void Window_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            double delta  = (e.Delta > 0) ? ZoomStep : -ZoomStep;
            Point  center = new Point(ActualWidth / 2.0, ActualHeight / 2.0);
            ApplyZoom(delta, center);
        }

        private void Window_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left)
            {
                _isDragging  = true;
                _dragStart   = e.GetPosition(this);
                _dragStartX  = ZoomTranslate.X;
                _dragStartY  = ZoomTranslate.Y;
                Cursor       = Cursors.Arrow;
                CaptureMouse();
            }
            else
            {
                // Left以外のマウスボタン → MouseBindings でアクションを解決
                if (_settings.MouseBindings.TryGetValue(e.ChangedButton, out string actionName)
                    && _actionMap.TryGetValue(actionName, out Action action))
                {
                    action();
                    e.Handled = true;
                }
            }
        }

        private void Window_MouseMove(object sender, MouseEventArgs e)
        {
            // シークバーの出現/退場（クライアント領域下端から高さ SeekBarZonePercent %、F51 / v0.8.20）
            // Window.ActualHeight はウィンドウモードだとタイトルバー等の非クライアント領域を
            // 含むため判定線が見た目より下にずれる。クライアント領域（RootGrid）基準で判定する。
            // _settings を毎回参照するので ini の自動再読み込み（F54）にもそのまま追従する
            if (!_isDragging && !_seekDragging)
            {
                double zone = RootGrid.ActualHeight * _settings.SeekBarZonePercent / 100.0;
                SetSeekBarVisible(e.GetPosition(RootGrid).Y >= RootGrid.ActualHeight - zone);
            }

            if (!_isDragging) return;

            Point current   = e.GetPosition(this);
            ZoomTranslate.X = _dragStartX + (current.X - _dragStart.X);
            ZoomTranslate.Y = _dragStartY + (current.Y - _dragStart.Y);
            ClampPan();
        }

        /// <summary>
        /// パン位置（ZoomTranslate）を、画像が画面外へ飛んでいかない範囲に丸める（v0.8.12）。
        ///   画像が画面より大きい（ズームイン中）: 画像の端が画面の内側に入らない範囲まで＝余白を作らない
        ///   画像が画面より小さい（Fit 付近）    : 画像が画面からはみ出さない範囲まで
        /// 判定は「変換後のバウンディングボックス」で行うため、回転・反転・見開きにも自動で追従する。
        /// </summary>
        private void ClampPan()
        {
            FrameworkElement content = (SingleImage.Visibility == Visibility.Visible)
                ? (FrameworkElement)SingleImage
                : SpreadGrid;
            if (content == null || content.ActualWidth <= 0 || content.ActualHeight <= 0) return;

            double vw = RootGrid.ActualWidth, vh = RootGrid.ActualHeight;
            if (vw <= 0 || vh <= 0) return;

            Rect r;
            try
            {
                r = content.TransformToVisual(RootGrid)
                           .TransformBounds(new Rect(0, 0, content.ActualWidth, content.ActualHeight));
            }
            catch { return; }  // レイアウト未確定などで変換できない場合は触らない

            // r は現在の ZoomTranslate を含むため、平行移動ゼロの基準位置に戻してから可動域を求める
            double bx = r.X - ZoomTranslate.X;
            double by = r.Y - ZoomTranslate.Y;

            ZoomTranslate.X = ClampToRange(ZoomTranslate.X, -bx, vw - bx - r.Width);
            ZoomTranslate.Y = ClampToRange(ZoomTranslate.Y, -by, vh - by - r.Height);
        }

        /// <summary>端点 a / b の大小関係に依らず、その区間へ v を丸める。</summary>
        private static double ClampToRange(double v, double a, double b)
        {
            double lo = Math.Min(a, b), hi = Math.Max(a, b);
            return (v < lo) ? lo : (v > hi) ? hi : v;
        }

        private void Window_MouseLeave(object sender, MouseEventArgs e)
        {
            if (!_seekDragging) SetSeekBarVisible(false);
        }

        private void Window_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_isDragging)
            {
                _isDragging = false;
                Cursor      = _isFullscreen ? Cursors.None : Cursors.Arrow;
                ReleaseMouseCapture();
            }
        }

        // =========================================================
        // シークバー（F51）
        // 画面下端ホバーでフェード表示。読了部分をオレンジで塗り、
        // 右綴じは右起点・左綴じは左起点。ドラッグ中はページ番号のみ更新し、
        // 離した時点でジャンプする。
        // =========================================================

        private void SetSeekBarVisible(bool show)
        {
            if (_seekBarShown == show) return;
            if (show && _clipFiles.Count <= 1) return;  // 1枚以下では出さない
            _seekBarShown = show;
            SeekBarPanel.IsHitTestVisible = show;
            SeekBarPanel.BeginAnimation(OpacityProperty,
                new DoubleAnimation(show ? 1.0 : 0.0, TimeSpan.FromMilliseconds(180)));
            if (show) UpdateSeekBarVisual(_currentIndex, showLabel: false);
            // フルスクリーン時（Cursor=None）もバー操作中はカーソルを見せる
            Cursor = show ? Cursors.Arrow : (_isFullscreen ? Cursors.None : Cursors.Arrow);
        }

        /// <summary>進行率(0..1)をトラック上のX座標へ。右綴じは右起点（右→左に進む）。</summary>
        private double SeekFracToX(double frac)
            => (_bindingDirection == BindingDirection.Right)
                ? SeekTrack.ActualWidth * (1.0 - frac)
                : SeekTrack.ActualWidth * frac;

        /// <summary>トラック上のX座標からファイルインデックスを求める。</summary>
        private int SeekIndexFromX(double x)
        {
            int count = _clipFiles.Count;
            if (count <= 1) return 0;
            double w = SeekTrack.ActualWidth;
            if (w <= 0) return _currentIndex;
            double frac = x / w;
            if (_bindingDirection == BindingDirection.Right) frac = 1.0 - frac;
            if (frac < 0) frac = 0; else if (frac > 1) frac = 1;
            return (int)Math.Round(frac * (count - 1));
        }

        /// <summary>塗り・サム・ページ番号ラベルを指定インデックスの位置へ更新する。</summary>
        private void UpdateSeekBarVisual(int idx, bool showLabel)
        {
            int    count = _clipFiles.Count;
            double w     = SeekTrack.ActualWidth;
            if (count <= 0 || w <= 0) return;

            double frac   = (count <= 1) ? 1.0 : idx / (double)(count - 1);
            double thumbX = SeekFracToX(frac);  // サム中心のX

            // 読了部分の塗り（右綴じ: 右端→サム / 左綴じ: 左端→サム）
            bool rtl = (_bindingDirection == BindingDirection.Right);
            SeekFill.HorizontalAlignment = rtl ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            SeekFill.Width = Math.Max(0, Math.Min(w, rtl ? w - thumbX : thumbX));

            // サム（直径16px、中心を thumbX に合わせてクランプ）
            SeekThumbPos.X = Math.Max(0, Math.Min(w - 16, thumbX - 8));

            if (showLabel)
            {
                SeekPageLabel.Text       = $"{idx + 1} / {count}";
                SeekPageLabel.Visibility = Visibility.Visible;
                double lw = SeekPageLabel.ActualWidth;
                SeekLabelPos.X = Math.Max(0, Math.Min(w - lw, thumbX - lw / 2.0));
            }
            else
            {
                SeekPageLabel.Visibility = Visibility.Collapsed;
            }
        }

        private void SeekBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (_clipFiles.Count <= 1) return;
            _seekDragging = true;
            SeekBarPanel.CaptureMouse();
            UpdateSeekBarVisual(SeekIndexFromX(e.GetPosition(SeekTrack).X), showLabel: true);
            e.Handled = true;
        }

        private void SeekBar_MouseMove(object sender, MouseEventArgs e)
        {
            if (!_seekDragging) return;
            UpdateSeekBarVisual(SeekIndexFromX(e.GetPosition(SeekTrack).X), showLabel: true);
            e.Handled = true;
        }

        private void SeekBar_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!_seekDragging) return;
            _seekDragging = false;
            SeekBarPanel.ReleaseMouseCapture();

            int idx = SeekIndexFromX(e.GetPosition(SeekTrack).X);
            if (idx != _currentIndex && idx >= 0 && idx < _clipFiles.Count)
            {
                _currentIndex = idx;
                ClearNavHistory();
                NormalizeAnchor();
                ResetZoom();
                DisplayCurrent();  // シークバーの表示も内部で更新される
            }
            else
            {
                UpdateSeekBarVisual(_currentIndex, showLabel: false);
            }
            e.Handled = true;
        }

        private void SeekTrack_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (_seekBarShown) UpdateSeekBarVisual(_currentIndex, showLabel: false);
        }

        // =========================================================
        // アクションマップ（マウスバインド用）
        // =========================================================

        /// <summary>
        /// アクション名 → メソッドの辞書を構築する。
        /// MouseBindings でアクション名を引いた後、ここで対応メソッドを実行する。
        /// </summary>
        private void BuildActionMap()
        {
            _actionMap = new Dictionary<string, Action>(StringComparer.OrdinalIgnoreCase)
            {
                ["NextPage"]          = NavigateNext,
                ["PrevPage"]          = NavigatePrev,
                ["ToggleSpread"]      = ToggleDisplayMode,
                ["SingleStep"]        = SingleStep,
                ["ToggleBinding"]     = ToggleBindingDirection,
                ["ToggleInfo"]        = ToggleInfoDisplay,
                ["CycleInfo"]         = CycleInfoDisplay,
                ["ToggleFirstSingle"] = ToggleFirstSingle,
                ["JumpFirst"]         = NavigateHome,
                ["JumpLast"]          = NavigateEnd,
                ["PageSkipForward"]   = () => NavigatePageSkip(forward: true),
                ["PageSkipBack"]      = () => NavigatePageSkip(forward: false),
                ["FileSave"]          = SaveCurrentFile,
                ["DeleteFile"]        = DeleteCurrentFile,
                ["NavigateDirUp"]     = () => NavigateSiblingDirectory(next: false),
                ["NavigateDirDown"]   = () => NavigateSiblingDirectory(next: true),
                ["OpenIniFile"]       = OpenIniFile,
                ["ReloadCache"]       = ReloadCache,
                ["ToggleWindowMode"]  = ToggleWindowMode,
                ["ToggleMoireFilter"] = ToggleMoireFilter,
                ["ToggleSharpen"]     = ToggleSharpen,
                ["ToggleArchiveHistory"] = ToggleArchiveHistory,
                ["ToggleGifMode"]     = ToggleGifMode,
                ["GifPausePlay"]      = ToggleGifPausePlay,
                ["GifStepForward"]    = () => GifStepFrame(forward: true),
                ["GifStepBackward"]   = () => GifStepFrame(forward: false),
                // マウスボタンに割り当てた場合は1回押しの刻みだけ（押し続け・同時押しはキーボードのみ）
                ["AnimSpeedUp"]       = () => SetAnimSpeed(_animSpeedAdj + _settings.AnimSpeedStep, notify: true),
                ["AnimSpeedDown"]     = () => SetAnimSpeed(_animSpeedAdj - _settings.AnimSpeedStep, notify: true),
                ["ToggleAnimReverse"] = ToggleAnimReverse,
                ["CopyToClipboard"]   = CopyToClipboard,
                ["SaveFileAs"]        = SaveCurrentFileAs,
                ["RotateRight"]       = RotateRight,
                ["RotateLeft"]        = RotateLeft,
                ["FlipH"]             = ToggleFlipH,
                ["FlipV"]             = ToggleFlipV,
                ["Exit"]              = () => Application.Current.Shutdown(),
            };
        }

        // =========================================================
        // キー入力
        // =========================================================

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            // WPF では Alt+Key は e.Key == Key.System になるため SystemKey で実キーを取得する
            Key         k    = (e.Key == Key.System) ? e.SystemKey : e.Key;
            AppSettings s    = _settings;
            bool        ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            bool        alt  = (Keyboard.Modifiers & ModifierKeys.Alt)     != 0;

            // キー重複の警告（v0.8.24）が出ている間: ini を開くキーは最優先で ini を開く（そのキー自体が重複していても）。
            // それ以外のキーは警告を消したうえで通常どおり処理する（修飾キー単独では消さない）
            if (ConflictPanel.Visibility == Visibility.Visible)
            {
                if (s.OpenIniFile.Contains(k)) { OpenIniFile(); e.Handled = true; return; }
                if (!IsModifierKey(k)) HideConflictWarning();
            }

            if      (ctrl && k == Key.E)                   OpenExternalEditor();
            else if (ctrl && s.CopyToClipboard.Contains(k)) CopyToClipboard();
            else if (ctrl && s.SaveFileAs.Contains(k))      SaveCurrentFileAs();
            // Alt+矢印: 回転・反転
            else if (alt  && s.RotateRight.Contains(k))     RotateRight();
            else if (alt  && s.RotateLeft.Contains(k))      RotateLeft();
            else if (alt  && s.FlipH.Contains(k))           ToggleFlipH();
            else if (alt  && s.FlipV.Contains(k))           ToggleFlipV();
            else if (s.NextPage.Contains(k))
            {
                // 先頭単独表示（表紙）では IsRepeat を無視してキーリピートを止める。
                // ラップ直後のリピート発火で表紙が瞬時に通り過ぎるのを防ぐ。
                if (!e.IsRepeat || !(_firstSingle && _currentIndex == 0 && _displayMode == DisplayMode.Spread))
                    NavigateNext();
            }
            else if (s.PrevPage.Contains(k))
            {
                if (!e.IsRepeat || !(_firstSingle && _currentIndex == 0 && _displayMode == DisplayMode.Spread))
                    NavigatePrev();
            }
            else if (s.ToggleSpread.Contains(k))         ToggleDisplayMode();
            else if (s.SingleStep.Contains(k))           SingleStep();
            else if (s.ToggleBinding.Contains(k))        ToggleBindingDirection();
            else if (s.ToggleInfo.Contains(k))           ToggleInfoDisplay();
            else if (s.CycleInfo.Contains(k))            CycleInfoDisplay();
            else if (s.ToggleFirstSingle.Contains(k))    ToggleFirstSingle();
            else if (s.JumpFirst.Contains(k))            NavigateHome();
            else if (s.JumpLast.Contains(k))             NavigateEnd();
            else if (s.PageSkipForward.Contains(k))      NavigatePageSkip(forward: true);
            else if (s.PageSkipBack.Contains(k))         NavigatePageSkip(forward: false);
            else if (s.FileSave.Contains(k))             SaveCurrentFile();
            else if (s.DeleteFile.Contains(k))           DeleteCurrentFile();
            else if (s.NavigateDirUp.Contains(k))        NavigateSiblingDirectory(next: false);
            else if (s.NavigateDirDown.Contains(k))      NavigateSiblingDirectory(next: true);
            else if (s.OpenIniFile.Contains(k))          OpenIniFile();
            else if (s.ToggleWindowMode.Contains(k))     ToggleWindowMode();
            else if (s.ToggleGifMode.Contains(k))        ToggleGifMode();
            else if (s.GifPausePlay.Contains(k))         ToggleGifPausePlay();
            else if (s.GifStepForward.Contains(k))       GifStepFrame(forward: true);
            else if (s.GifStepBackward.Contains(k))      GifStepFrame(forward: false);
            // 再生速度（F60）: 押し続けはキーリピートではなく KeyDown〜KeyUp の時間で扱うので、リピートは捨てる
            else if (s.AnimSpeedUp.Contains(k))          { if (!e.IsRepeat) BeginSpeedHold(+1, k); }
            else if (s.AnimSpeedDown.Contains(k))        { if (!e.IsRepeat) BeginSpeedHold(-1, k); }
            else if (s.ToggleAnimReverse.Contains(k))    ToggleAnimReverse();
            else if (s.ToggleMoireFilter.Contains(k))    ToggleMoireFilter();
            else if (s.ToggleSharpen.Contains(k))        ToggleSharpen();
            else if (s.ToggleArchiveHistory.Contains(k)) ToggleArchiveHistory();
            else if (s.ReloadCache.Contains(k))          ReloadCache();
            else if (s.Exit.Contains(k))                 Application.Current.Shutdown();

            // F10 は Windows が「メニュー起動キー」として扱うため、放置すると押下後に
            // メニューモードへ入ってビープ・以降のキー入力無視が起きる（メニューを持たない本アプリでは
            // 実害だけが残る）。F10 割り当てを機能させるため常に消費する（v0.8.10）。
            // Alt+F4 等のシステム操作を潰さないよう、Key.System 全般ではなく F10 に限定する
            if (k == Key.F10) e.Handled = true;
        }

        private static bool IsModifierKey(Key k)
            => k == Key.LeftCtrl || k == Key.RightCtrl || k == Key.LeftAlt || k == Key.RightAlt
            || k == Key.LeftShift || k == Key.RightShift || k == Key.LWin || k == Key.RWin || k == Key.System;

        // =========================================================
        // キー重複の警告（v0.8.24）
        // 起動時と、ini の保存を検知して読み直したときに調べ、重複があれば画面中央に出す。
        // 直して保存すれば消える／何かキーを押せば一旦消える（次の保存・次の起動でまだ重複があれば再表示）
        // =========================================================

        private void CheckKeyConflicts()
        {
            var conflicts = KeyBindingTable.FindConflicts(_settings);
            if (conflicts.Count == 0) { HideConflictWarning(); return; }

            const int max = 5;
            var sb = new StringBuilder();
            foreach (string c in conflicts.Take(max)) sb.AppendLine(c);
            if (conflicts.Count > max) sb.AppendLine($"ほか {conflicts.Count - max} 件");

            Key openKey = _settings.OpenIniFile.FirstOrDefault(x => x != Key.None);
            if (openKey != Key.None)
                sb.Append($"{openKey} を押すと設定ファイルが開きます。");
            else
                sb.Append("設定ファイルを開くキーが未割り当てです。次のファイルを直接開いて直してください。\n"
                        + Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ClipViewer.ini"));

            ConflictText.Text        = sb.ToString();
            ConflictPanel.Visibility = Visibility.Visible;
            StartupLog($"キー重複 {conflicts.Count} 件を警告");
        }

        private void HideConflictWarning() => ConflictPanel.Visibility = Visibility.Collapsed;

        // =========================================================
        // ini の保存を検知して即時反映（v0.8.24）
        // 従来のウィンドウ復帰時の確認（Window_Activated）は保険として残す
        // =========================================================

        private FileSystemWatcher _iniWatcher;
        private DispatcherTimer   _iniDebounce;
        private int               _iniRetry;

        private void StartIniWatcher()
        {
            try
            {
                _iniWatcher = new FileSystemWatcher(AppDomain.CurrentDomain.BaseDirectory, "ClipViewer.ini")
                {
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                    IncludeSubdirectories = false,
                };
                // 通知は別スレッドから来るので UI スレッドへ渡す。1回の保存で何度も来る
                // （一時ファイルに書いてから差し替えるエディタもある）ので、最後の通知から 0.3秒待って1回だけ読む
                _iniWatcher.Changed += (s, e) => Dispatcher.BeginInvoke(new Action(() => KickIniReload(resetRetry: true)));
                _iniWatcher.Created += (s, e) => Dispatcher.BeginInvoke(new Action(() => KickIniReload(resetRetry: true)));
                _iniWatcher.Renamed += (s, e) => Dispatcher.BeginInvoke(new Action(() => KickIniReload(resetRetry: true)));
                _iniWatcher.EnableRaisingEvents = true;
            }
            catch
            {
                // 監視できない環境（ネットワークドライブ等）では従来のウィンドウ復帰時の確認だけで動く
                _iniWatcher = null;
            }
        }

        private void KickIniReload(bool resetRetry)
        {
            if (resetRetry) _iniRetry = 0;
            if (_iniDebounce == null)
            {
                _iniDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
                _iniDebounce.Tick += (s, e) => { _iniDebounce.Stop(); ReloadIniFromWatcher(); };
            }
            _iniDebounce.Stop();
            _iniDebounce.Start();
        }

        private void ReloadIniFromWatcher()
        {
            // 自分自身の書き込み（状態保存）は更新時刻が一致するので何もしない
            if (!IniFileManager.HasExternalChange()) return;
            if (!TryReloadIniConfig(notify: true))
            {
                // 書き込み途中などで読めなかった → 少し後にやり直す（最大5回）
                if (++_iniRetry <= 5) KickIniReload(resetRetry: false);
            }
        }

        private void Window_KeyUp(object sender, KeyEventArgs e)
        {
            // 再生速度キー（F60）の押し続け終了。同時押しリセットの解除判定にも使う
            Key k = (e.Key == Key.System) ? e.SystemKey : e.Key;
            if (_settings.AnimSpeedUp.Contains(k)   && _speedUpDown)   EndSpeedHold(+1);
            if (_settings.AnimSpeedDown.Contains(k) && _speedDownDown) EndSpeedHold(-1);
        }
    }
}
