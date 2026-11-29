using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Input;

namespace ClipViewer
{
    /// <summary>
    /// ClipViewer.ini の読み書きを担当する。
    ///
    /// セクション構成:
    ///   [KeyBindings]   キー割当（カンマ区切りで複数指定可）
    ///   [MouseBindings] マウスボタン割当
    ///   [Filters]       モアレ軽減 / シャープ化パイプライン設定（v0.7.0）
    ///   [Settings]      起動時固定設定
    ///   [State]         終了時保存・起動時復元する動作状態
    /// </summary>
    public static class IniFileManager
    {
        private const string FileName = "ClipViewer.ini";

        private static string IniPath =>
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, FileName);

        /// <summary>
        /// 直近に自分が書き込んだ（または再読み込みで取り込んだ）ini の更新時刻。
        /// これとファイルの実 mtime の差で「外部編集の有無」を判定する（F54, v0.8.6）。
        /// </summary>
        private static DateTime _lastWrittenUtc = DateTime.MinValue;

        // =========================================================
        // Load
        // =========================================================

        public static AppSettings Load()
        {
            var s = new AppSettings();

            if (!File.Exists(IniPath))
            {
                Save(s);
                return s;
            }

            try
            {
                ParseInto(s);
            }
            catch
            {
                return new AppSettings();
            }

            // 常に最新フォーマット（コメント・新キー）で上書きして反映
            Save(s);
            return s;
        }

        /// <summary>直近の自己書き込み（または取り込み）以降に ini が外部から変更されているか。</summary>
        public static bool HasExternalChange()
        {
            try
            {
                return File.Exists(IniPath)
                    && File.GetLastWriteTimeUtc(IniPath) != _lastWrittenUtc;
            }
            catch { return false; }
        }

        /// <summary>
        /// 実行中の設定再読み込み用パース（F54, v0.8.6）。
        /// Load() と異なりファイルへの書き戻しを行わない
        /// （エディタで開いたままのファイルを裏で書き換えない）。
        /// 読めない場合（書き込み途中のロック等）は null を返し、呼び出し側は現状維持する。
        /// </summary>
        public static AppSettings TryParseForReload()
        {
            try
            {
                if (!File.Exists(IniPath)) return null;
                var s = new AppSettings();
                ParseInto(s);
                _lastWrittenUtc = File.GetLastWriteTimeUtc(IniPath);  // この変更は取り込み済み
                return s;
            }
            catch { return null; }
        }

        private static void ParseInto(AppSettings s)
        {
            {
                string section = "";

                foreach (string rawLine in File.ReadAllLines(IniPath))
                {
                    string line = rawLine.Trim();
                    if (line.StartsWith(";") || line.StartsWith("#")) continue;

                    // セクションヘッダ
                    if (line.StartsWith("["))
                    {
                        section = line.Trim('[', ']').ToLowerInvariant();
                        continue;
                    }

                    if (!line.Contains("=")) continue;

                    int    eq  = line.IndexOf('=');
                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();

                    // [MouseBindings] セクション: MouseButton → アクション名
                    if (section == "mousebindings")
                    {
                        if (Enum.TryParse<MouseButton>(key, ignoreCase: true, out MouseButton mb))
                            s.MouseBindings[mb] = val;
                        continue;
                    }

                    // [KeyBindings] / [Settings] / [State]
                    switch (key)
                    {
                        // --- [KeyBindings] ---
                        case "NextPage":          s.NextPage          = ParseKeys(val, new[] { Key.Left });      break;
                        case "PrevPage":          s.PrevPage          = ParseKeys(val, new[] { Key.Right });     break;
                        case "ToggleSpread":      s.ToggleSpread      = ParseKeys(val, new[] { Key.Space });     break;
                        case "SingleStep":        s.SingleStep        = ParseKeys(val, new[] { Key.OemBackslash }); break;
                        case "ToggleBinding":     s.ToggleBinding     = ParseKeys(val, new[] { Key.F3 });        break;
                        case "Exit":              s.Exit              = ParseKeys(val, new[] { Key.Escape });    break;
                        case "ToggleInfo":        s.ToggleInfo        = ParseKeys(val, new[] { Key.None });      break;
                        case "CycleInfo":         s.CycleInfo         = ParseKeys(val, new[] { Key.Tab });       break;
                        case "ToggleFirstSingle": s.ToggleFirstSingle = ParseKeys(val, new[] { Key.F4 });        break;
                        case "JumpFirst":         s.JumpFirst         = ParseKeys(val, new[] { Key.Home });      break;
                        case "JumpLast":          s.JumpLast          = ParseKeys(val, new[] { Key.End });       break;
                        case "PageSkipForward":   s.PageSkipForward   = ParseKeys(val, new[] { Key.Next });      break;
                        case "PageSkipBack":      s.PageSkipBack      = ParseKeys(val, new[] { Key.PageUp });    break;
                        case "FileSave":          s.FileSave          = ParseKeys(val, new[] { Key.Insert });    break;
                        case "NavigateDirUp":     s.NavigateDirUp     = ParseKeys(val, new[] { Key.Up });        break;
                        case "NavigateDirDown":   s.NavigateDirDown   = ParseKeys(val, new[] { Key.Down });      break;
                        case "OpenIniFile":       s.OpenIniFile       = ParseKeys(val, new[] { Key.F1 });        break;
                        case "ReloadCache":       s.ReloadCache       = ParseKeys(val, new[] { Key.R });         break;
                        case "ToggleWindowMode":  s.ToggleWindowMode  = ParseKeys(val, new[] { Key.Return });    break;
                        case "ToggleMoireFilter": s.ToggleMoireFilter = ParseKeys(val, new[] { Key.F9 });        break;
                        case "ToggleSharpen":     s.ToggleSharpen     = ParseKeys(val, new[] { Key.F10 });       break;
                        case "ToggleArchiveHistory": s.ToggleArchiveHistory = ParseKeys(val, new[] { Key.None }); break;
                        case "ToggleGifMode":     s.ToggleGifMode     = ParseKeys(val, new[] { Key.Decimal });   break;
                        case "GifPausePlay":      s.GifPausePlay      = ParseKeys(val, new[] { Key.NumPad0 });   break;
                        case "GifStepForward":    s.GifStepForward    = ParseKeys(val, new[] { Key.NumPad1 });   break;
                        case "GifStepBackward":   s.GifStepBackward   = ParseKeys(val, new[] { Key.NumPad2 });   break;
                        case "AnimSpeedUp":       s.AnimSpeedUp       = ParseKeys(val, new[] { Key.Add });       break;
                        case "AnimSpeedDown":     s.AnimSpeedDown     = ParseKeys(val, new[] { Key.Subtract });  break;
                        case "ToggleAnimReverse": s.ToggleAnimReverse = ParseKeys(val, new[] { Key.NumPad3 });   break;
                        case "CopyToClipboard":   s.CopyToClipboard   = ParseKeys(val, new[] { Key.C });         break;
                        case "SaveFileAs":        s.SaveFileAs        = ParseKeys(val, new[] { Key.S });         break;
                        case "DeleteFile":        s.DeleteFile        = ParseKeys(val, new[] { Key.Delete });    break;
                        case "RotateRight":       s.RotateRight       = ParseKeys(val, new[] { Key.Right });     break;
                        case "RotateLeft":        s.RotateLeft        = ParseKeys(val, new[] { Key.Left });      break;
                        case "FlipH":             s.FlipH             = ParseKeys(val, new[] { Key.Up });        break;
                        case "FlipV":             s.FlipV             = ParseKeys(val, new[] { Key.Down });      break;

                        // --- [Filters] ---（レンジ外はクランプして黙って適用＝起動を阻害しない）
                        case "MoireFilterEnabled":
                            s.MoireFilterEnabled = ParseBool(val, true);
                            break;
                        case "MoireFilterMode":
                            s.MoireFilterMode = ParseMoireMode(val, MoireFilterAlgorithm.Lanczos);
                            break;
                        case "MoireFilterStrength":
                            s.MoireFilterStrength = Clamp(ParseInt(val, 40), 0, 100);
                            break;
                        case "MoireDownscaleThreshold":
                            s.MoireDownscaleThreshold = Clamp(ParseDouble(val, 0.95), 0.0, 1.0);
                            break;
                        case "SharpenEnabled":
                            s.SharpenEnabled = ParseBool(val, true);
                            break;
                        case "SharpenRadius":
                            s.SharpenRadius = Clamp(ParseDouble(val, 1.0), 0.1, 5.0);
                            break;
                        case "SharpenAmount":
                            s.SharpenAmount = Clamp(ParseInt(val, 100), 0, 200);
                            break;
                        case "SharpenThreshold":
                            s.SharpenThreshold = Clamp(ParseInt(val, 20), 0, 255);
                            break;

                        // --- [Settings] ---
                        case "DefaultMode":
                            s.DefaultMode = ParseDisplayMode(val, DisplayMode.Single);
                            break;
                        case "DefaultBinding":
                            s.DefaultBinding = ParseBindingDirection(val, BindingDirection.Right);
                            break;
                        case "TargetScreen":
                            s.TargetScreen = ParseInt(val, 0);
                            break;
                        case "ExternalEditor":
                            s.ExternalEditor = val.Trim('"');
                            break;
                        case "SaveDirectory":
                            s.SaveDirectory = val.Trim('"');
                            break;
                        case "PageSkipCount":
                            s.PageSkipCount = Math.Max(1, ParseInt(val, 10));
                            break;
                        case "KeepZoomOnNavigate":
                            s.KeepZoomOnNavigate = ParseBool(val, false);
                            break;
                        case "AnimSpeedStep":
                            s.AnimSpeedStep = Clamp(ParseInt(val, 15), 1, 250);
                            break;
                        case "AnimSpeedHoldTime":
                            double ht = ParseDouble(val, 1.5);
                            s.AnimSpeedHoldTime = double.IsNaN(ht) ? 1.5 : Clamp(ht, 0.5, 10.0);
                            break;
                        case "AnimSpeedRemember":
                            s.AnimSpeedRemember = ParseBool(val, false);
                            break;
                        case "SeekBarZonePercent":
                            double zp = ParseDouble(val, 15);
                            s.SeekBarZonePercent = double.IsNaN(zp) ? 15 : Clamp(zp, 1.0, 100.0);
                            break;
                        case "ArchiveHistoryEnabled":
                            s.ArchiveHistoryEnabled = ParseBool(val, true);
                            break;
                        case "ArchiveHistoryCount":
                            s.ArchiveHistoryCount = Clamp(ParseInt(val, 30), 1, 1000);
                            break;
                        case "ExportCleanupDelay":
                            // -1（自動削除しない）を許すため符号付きパース
                            s.ExportCleanupDelay = ParseIntSigned(val, 60);
                            break;

                        // --- [State] ---
                        case "LastMode":
                            s.LastMode = ParseDisplayMode(val, DisplayMode.Spread);
                            break;
                        case "LastBinding":
                            s.LastBinding = ParseBindingDirection(val, BindingDirection.Right);
                            break;
                        case "LastInfoMode":
                            s.LastInfoMode = ParseInfoMode(val, InfoDisplayMode.Basic);
                            break;
                        // 旧キー互換: LastInfoDisplay=True → Basic, False → Off
                        case "LastInfoDisplay":
                            s.LastInfoMode = ParseBool(val, true) ? InfoDisplayMode.Basic : InfoDisplayMode.Off;
                            break;
                        case "LastFirstSingle":
                            s.LastFirstSingle = ParseBool(val, false);
                            break;
                        case "LastGifPlayMode":
                            s.LastGifPlayMode = ParseGifPlayMode(val, GifPlayMode.AutoAdvance);
                            break;
                        case "LastAnimSpeed":
                            double ls = ParseDouble(val, 0);
                            s.LastAnimSpeed = double.IsNaN(ls) ? 0 : Clamp(ls, -250.0, 250.0);
                            break;
                        case "LastAnimReverse":
                            s.LastAnimReverse = ParseBool(val, false);
                            break;
                        case "LastIsFullscreen":
                            s.LastIsFullscreen = ParseBool(val, true);
                            break;
                        case "LastScreen":
                            // -1（未記録）は ParseInt が負値を弾いてフォールバックするため既定に戻る
                            s.LastScreen = ParseInt(val, -1);
                            break;
                        case "LastWindowedLeft":   s.LastWindowedLeft   = ParseDouble(val, 100);  break;
                        case "LastWindowedTop":    s.LastWindowedTop    = ParseDouble(val, 100);  break;
                        case "LastWindowedWidth":  s.LastWindowedWidth  = ParseDouble(val, 1280); break;
                        case "LastWindowedHeight": s.LastWindowedHeight = ParseDouble(val, 800);  break;
                    }
                }
            }
        }

        // =========================================================
        // Save / SaveState
        // =========================================================

        public static void Save(AppSettings s)
        {
            try
            {
                File.WriteAllLines(IniPath, BuildLines(s));
                _lastWrittenUtc = File.GetLastWriteTimeUtc(IniPath);  // 自己書き込みは外部変更と区別する
            }
            catch { }
        }

        public static void SaveState(AppSettings s) => Save(s);

        // =========================================================
        // 内部ヘルパー
        // =========================================================

        private static IEnumerable<string> BuildLines(AppSettings s)
        {
            var lines = new List<string>
            {
                "; ========================================",
                $"; {AppInfo.Name} v{AppInfo.Version} 設定ファイル",
                "; ========================================",
                "; 対応フォーマット：.clip / .psd / .jpg / .jpeg / .png / .webp / .gif / .avif",
                "; アーカイブ：.zip / .cbz / .epub（画像漫画EPUB）/ .pdf（画像PDF）は直接対応 / .rar / .lzh / .7z（7-Zip 要インストール）",
                "; 起動中でも編集保存→ClipViewerのウィンドウに戻った時点で自動反映される（再起動不要）",
                ";（[State] セクションはアプリが自動管理するため、起動中の手動編集は反映されない）",
                "; 行頭が ; の行はコメント。設定値は保持したまま、起動時にこの書式（並び順・コメント）へ整え直される",
                "",
                "; ############################################################",
                "[KeyBindings]",
                "; ############################################################",
                "; 複数キーはカンマ区切りで指定可（例: NextPage=Left,A）",
                "; None = 未割り当て",
                "",
                "; ---------- ページ移動 ----------",
                "; ページ送り（次へ）",
                $"NextPage={string.Join(",", s.NextPage)}",
                "; ページ戻り（前へ）",
                $"PrevPage={string.Join(",", s.PrevPage)}",
                "; 複数ページ送り（Next = PageDown キーのini表記。枚数は [Settings] PageSkipCount）",
                $"PageSkipForward={string.Join(",", s.PageSkipForward)}",
                "; 複数ページ戻り",
                $"PageSkipBack={string.Join(",", s.PageSkipBack)}",
                "; 先頭ファイルへジャンプ",
                $"JumpFirst={string.Join(",", s.JumpFirst)}",
                "; 末尾ファイルへジャンプ",
                $"JumpLast={string.Join(",", s.JumpLast)}",
                "; 見開き時の単ページ送り",
                $"SingleStep={string.Join(",", s.SingleStep)}",
                "",
                "; ---------- 表示モード ----------",
                "; 見開き/単ページ切替",
                $"ToggleSpread={string.Join(",", s.ToggleSpread)}",
                "; 右綴じ/左綴じ切替",
                $"ToggleBinding={string.Join(",", s.ToggleBinding)}",
                "; 先頭単独表示",
                $"ToggleFirstSingle={string.Join(",", s.ToggleFirstSingle)}",
                "; フルスクリーン／ウィンドウモード切替（Return = Enter キー）",
                $"ToggleWindowMode={string.Join(",", s.ToggleWindowMode)}",
                "",
                "; ---------- 情報表示 ----------",
                "; Basic↔Off トグル",
                $"ToggleInfo={string.Join(",", s.ToggleInfo)}",
                "; Off→Basic→Detailed サイクル",
                $"CycleInfo={string.Join(",", s.CycleInfo)}",
                "",
                "; ---------- 回転・反転（Alt+キー） ----------",
                "; 右回転",
                $"RotateRight={string.Join(",", s.RotateRight)}",
                "; 左回転",
                $"RotateLeft={string.Join(",", s.RotateLeft)}",
                "; 左右反転トグル",
                $"FlipH={string.Join(",", s.FlipH)}",
                "; 上下反転トグル",
                $"FlipV={string.Join(",", s.FlipV)}",
                "",
                "; ---------- アニメ再生（GIF/WebP共通） ----------",
                "; 再生・一時停止",
                $"GifPausePlay={string.Join(",", s.GifPausePlay)}",
                "; 加速再生（押すたびに [Settings] AnimSpeedStep 刻み。押し続けると滑らかに変化）",
                $"AnimSpeedUp={string.Join(",", s.AnimSpeedUp)}",
                "; スロー再生（加速再生と同時に押すと通常速度に戻る）",
                $"AnimSpeedDown={string.Join(",", s.AnimSpeedDown)}",
                "; 逆再生 ON/OFF（加速・スローもそのまま効く）",
                $"ToggleAnimReverse={string.Join(",", s.ToggleAnimReverse)}",
                "; コマ送り（再生の向きに1コマ進める。逆再生中は向きが入れ替わる。再生中に押すと一時停止）",
                $"GifStepForward={string.Join(",", s.GifStepForward)}",
                "; コマ戻し（再生の向きと逆に1コマ戻す）",
                $"GifStepBackward={string.Join(",", s.GifStepBackward)}",
                "; 再生モード切替（無限ループ ↔ 1ループ→自動遷移）",
                $"ToggleGifMode={string.Join(",", s.ToggleGifMode)}",
                "",
                "; ---------- フィルタ ----------",
                "; モアレ軽減フィルタ ON/OFF トグル",
                $"ToggleMoireFilter={string.Join(",", s.ToggleMoireFilter)}",
                "; シャープ化フィルタ ON/OFF トグル",
                $"ToggleSharpen={string.Join(",", s.ToggleSharpen)}",
                "",
                "; ---------- フォルダ移動・再読み込み ----------",
                "; 前の兄弟ディレクトリへ移動",
                $"NavigateDirUp={string.Join(",", s.NavigateDirUp)}",
                "; 次の兄弟ディレクトリへ移動",
                $"NavigateDirDown={string.Join(",", s.NavigateDirDown)}",
                "; 再読み込み（フォルダのファイル一覧と画像キャッシュを破棄して読み直す）",
                $"ReloadCache={string.Join(",", s.ReloadCache)}",
                "",
                "; ---------- ファイル操作 ----------",
                "; ファイル保存（[Settings] SaveDirectory へコピー）",
                $"FileSave={string.Join(",", s.FileSave)}",
                "; ファイルをダイアログ指定の場所へコピー（Ctrl+キー）",
                $"SaveFileAs={string.Join(",", s.SaveFileAs)}",
                "; 画像をクリップボードへコピー（Ctrl+キー）",
                $"CopyToClipboard={string.Join(",", s.CopyToClipboard)}",
                "; 表示中ファイルをごみ箱に送る",
                $"DeleteFile={string.Join(",", s.DeleteFile)}",
                "",
                "; ---------- アーカイブ閲覧位置履歴 ----------",
                "; 履歴機能 ON/OFF トグル（既定は None = 未割り当て。使う場合はキー名を指定 例: F12）",
                $"ToggleArchiveHistory={string.Join(",", s.ToggleArchiveHistory)}",
                "",
                "; ---------- アプリ ----------",
                "; iniファイルをエディタで開く",
                $"OpenIniFile={string.Join(",", s.OpenIniFile)}",
                "; 終了",
                $"Exit={string.Join(",", s.Exit)}",
                "",
                "",
                "; ############################################################",
                "[MouseBindings]",
                "; ############################################################",
                "; 割り当て可能ボタン: XButton1(戻る), XButton2(進む), Middle(ホイールクリック), Right(右クリック)",
                "; アクション名は [KeyBindings] のキー名と同一（NextPage, PrevPage, Exit 等）",
                "; 割り当てを解除するには行ごと削除またはコメントアウト",
                "",
            };

            // MouseBindings はエントリ数が可変のため動的追加
            foreach (var kv in s.MouseBindings)
                lines.Add($"{kv.Key}={kv.Value}");

            lines.AddRange(new[]
            {
                "",
                "",
                "; ############################################################",
                "[Filters]",
                "; ############################################################",
                "; モアレ軽減（Stage1）→ シャープ化（Stage2）の2段パイプライン",
                "; Enabled 系は ToggleMoireFilter / ToggleSharpen キーを押した瞬間にも保存される",
                "",
                "; ---------- モアレ軽減（Stage1） ----------",
                "; 有効/無効",
                $"MoireFilterEnabled={s.MoireFilterEnabled}",
                "; アルゴリズム（Off / Area / Lanczos / Gaussian）※現状 Lanczos のみ実装",
                $"MoireFilterMode={s.MoireFilterMode}",
                "; 強度（0-100、カーネル幅にマッピング）",
                $"MoireFilterStrength={s.MoireFilterStrength}",
                "; ダウンスケール判定閾値（表示解像度÷ソース解像度がこの値未満の場合のみ適用。0.95推奨）",
                $"MoireDownscaleThreshold={s.MoireDownscaleThreshold.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
                "",
                "; ---------- シャープ化 / アンシャープマスク（Stage2） ----------",
                "; 有効/無効",
                $"SharpenEnabled={s.SharpenEnabled}",
                "; 半径（px、0.1-5.0）",
                $"SharpenRadius={s.SharpenRadius.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
                "; 強度（0-200%）",
                $"SharpenAmount={s.SharpenAmount}",
                "; 閾値（0-255、リンギング防止。低コントラスト部を対象外に）",
                $"SharpenThreshold={s.SharpenThreshold}",
                "",
                "",
                "; ############################################################",
                "[Settings]",
                "; ############################################################",
                "",
                "; ---------- 起動時 ----------",
                "; 起動時の表示モード（Single / Spread）",
                $"DefaultMode={s.DefaultMode}",
                "; 起動時の綴じ方向（Right / Left）",
                $"DefaultBinding={s.DefaultBinding}",
                "; 表示スクリーン番号（0=プライマリ、1=2番目...）",
                $"TargetScreen={s.TargetScreen}",
                "",
                "; ---------- 表示・操作 ----------",
                "; PageSkipForward/Back でのスキップ数",
                $"PageSkipCount={s.PageSkipCount}",
                "; ページ移動時にズーム倍率を保持する（True/False。パン位置は常にリセット）",
                $"KeepZoomOnNavigate={s.KeepZoomOnNavigate}",
                "; シークバーが出現するマウス領域。画面（ウィンドウ内側）下端から高さの何%か（1-100、小数可）",
                $"SeekBarZonePercent={s.SeekBarZonePercent.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
                "",
                "; ---------- アニメの加速・スロー再生 ----------",
                "; 調整の幅は 通常速度から ±250%（加速 +250% = 3.5倍速 / スロー -250% = 1/3.5倍速）",
                "; 1押しあたりの刻み（%、1-250）",
                $"AnimSpeedStep={s.AnimSpeedStep}",
                "; 押し続けたとき、通常速度から最大／最小に達するまでの秒数（0.5-10、小数可）",
                $"AnimSpeedHoldTime={s.AnimSpeedHoldTime.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
                "; 再生速度と逆再生の状態を終了時に保存し、次回も引き継ぐ（True/False。False は起動のたびに通常速度・順再生）",
                $"AnimSpeedRemember={s.AnimSpeedRemember}",
                "",
                "; ---------- ファイル保存・外部エディタ ----------",
                "; ファイル保存先ディレクトリ（FileSave キー）",
                $"SaveDirectory={s.SaveDirectory}",
                "; 外部エディタのパス（Ctrl+E）",
                $"ExternalEditor={s.ExternalEditor}",
                "; アーカイブ内画像を外部エディタ（Ctrl+E）へ送ると、アーカイブと同じ場所へ",
                "; <元の名前>_export<拡張子> を書き出して渡す。その自動削除までの待ち時間（秒）",
                "; エディタの起動を確認してからこの秒数だけ待ってゴミ箱へ送る",
                "; 0=即時 / -1=自動削除しない",
                "; ※書き出した後に中身が変わったファイル（＝エディタから保存された）は削除しない",
                $"ExportCleanupDelay={s.ExportCleanupDelay}",
                "",
                "; ---------- アーカイブ閲覧位置履歴 ----------",
                "; 有効/無効（ToggleArchiveHistory キーでも切替可）",
                $"ArchiveHistoryEnabled={s.ArchiveHistoryEnabled}",
                "; 最大登録件数（古いものから自動削除）",
                $"ArchiveHistoryCount={s.ArchiveHistoryCount}",
                "",
                "",
                "; ############################################################",
                "[State]",
                "; ############################################################",
                "; アプリが自動で記録・復元する動作状態（手動編集は不要。起動中の編集は反映されない）",
                "",
                "; ---------- 表示状態 ----------",
                $"LastMode={s.LastMode}",
                $"LastBinding={s.LastBinding}",
                $"LastInfoMode={s.LastInfoMode}",
                $"LastFirstSingle={s.LastFirstSingle}",
                $"LastGifPlayMode={s.LastGifPlayMode}",
                $"LastAnimSpeed={s.LastAnimSpeed.ToString(System.Globalization.CultureInfo.InvariantCulture)}",
                $"LastAnimReverse={s.LastAnimReverse}",
                "",
                "; ---------- ウィンドウ ----------",
                $"LastIsFullscreen={s.LastIsFullscreen}",
                $"LastScreen={s.LastScreen}",
                $"LastWindowedLeft={s.LastWindowedLeft}",
                $"LastWindowedTop={s.LastWindowedTop}",
                $"LastWindowedWidth={s.LastWindowedWidth}",
                $"LastWindowedHeight={s.LastWindowedHeight}",
            });

            return lines;
        }

        /// <summary>
        /// カンマ区切りのキー文字列を Key[] にパースする（単一キーも対応）。
        /// </summary>
        private static Key[] ParseKeys(string val, Key[] fallback)
        {
            var parts = val.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            var keys  = new List<Key>();
            foreach (string p in parts)
            {
                if (Enum.TryParse<Key>(p.Trim(), ignoreCase: true, out Key k))
                    keys.Add(k);
            }
            return keys.Count > 0 ? keys.ToArray() : fallback;
        }

        private static DisplayMode ParseDisplayMode(string val, DisplayMode fallback)
            => Enum.TryParse<DisplayMode>(val, ignoreCase: true, out DisplayMode r) ? r : fallback;

        private static InfoDisplayMode ParseInfoMode(string val, InfoDisplayMode fallback)
            => Enum.TryParse<InfoDisplayMode>(val, ignoreCase: true, out InfoDisplayMode r) ? r : fallback;

        private static BindingDirection ParseBindingDirection(string val, BindingDirection fallback)
            => val.Equals("Left", StringComparison.OrdinalIgnoreCase) ? BindingDirection.Left : fallback;

        // v0.8.22 修正: 旧実装は "AutoAdvance" だけを判定して他は fallback（＝AutoAdvance）を返していたため、
        // F5 で Loop にして終了しても次回起動時は必ず AutoAdvance に戻っていた（既定値を Loop→AutoAdvance に
        // 変えた際に判定側が追随していなかった）。列挙名として素直に解釈する
        private static GifPlayMode ParseGifPlayMode(string val, GifPlayMode fallback)
            => Enum.TryParse<GifPlayMode>(val, ignoreCase: true, out GifPlayMode r) ? r : fallback;

        private static MoireFilterAlgorithm ParseMoireMode(string val, MoireFilterAlgorithm fallback)
            => Enum.TryParse<MoireFilterAlgorithm>(val, ignoreCase: true, out MoireFilterAlgorithm r) ? r : fallback;

        private static int Clamp(int v, int min, int max)
            => v < min ? min : (v > max ? max : v);

        private static double Clamp(double v, double min, double max)
            => v < min ? min : (v > max ? max : v);

        private static bool ParseBool(string val, bool fallback)
        {
            if (bool.TryParse(val, out bool r)) return r;
            return fallback;
        }

        private static int ParseInt(string val, int fallback)
        {
            if (int.TryParse(val, out int r) && r >= 0) return r;
            return fallback;
        }

        /// <summary>負値も許すパース（-1 を「無効」の意味で使う設定用）。</summary>
        private static int ParseIntSigned(string val, int fallback)
        {
            if (int.TryParse(val, out int r)) return r;
            return fallback;
        }

        private static double ParseDouble(string val, double fallback)
        {
            if (double.TryParse(val, System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture, out double r)) return r;
            return fallback;
        }
    }
}
