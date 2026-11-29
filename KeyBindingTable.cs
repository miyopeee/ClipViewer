using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;

namespace ClipViewer
{
    /// <summary>キーを押したときに一緒に押されている修飾キーの組（重複はこの組ごとに判定する）。</summary>
    internal enum KeyGroup { Plain, Ctrl, Alt }

    /// <summary>
    /// キー割り当ての重複チェック用の一覧（v0.8.24）。
    /// キー判定そのもの（MainWindow.Window_KeyDown）はこの表を使わない。
    /// **キー操作を追加したら、Window_KeyDown とこの表の両方に1行ずつ足すこと**
    /// （足し忘れると、その操作が重複チェックから漏れる）。
    /// </summary>
    internal static class KeyBindingTable
    {
        private sealed class Entry
        {
            public readonly string                   Name;   // ini の項目名
            public readonly string                   Label;  // 警告に添える日本語名
            public readonly KeyGroup                 Group;
            public readonly Func<AppSettings, Key[]> Keys;
            public Entry(string name, string label, KeyGroup group, Func<AppSettings, Key[]> keys)
            { Name = name; Label = label; Group = group; Keys = keys; }
        }

        private static readonly Entry[] Entries =
        {
            new Entry("CopyToClipboard",      "クリップボードへコピー",   KeyGroup.Ctrl,  s => s.CopyToClipboard),
            new Entry("SaveFileAs",           "名前を付けて保存",         KeyGroup.Ctrl,  s => s.SaveFileAs),

            new Entry("RotateRight",          "右回転",                   KeyGroup.Alt,   s => s.RotateRight),
            new Entry("RotateLeft",           "左回転",                   KeyGroup.Alt,   s => s.RotateLeft),
            new Entry("FlipH",                "左右反転",                 KeyGroup.Alt,   s => s.FlipH),
            new Entry("FlipV",                "上下反転",                 KeyGroup.Alt,   s => s.FlipV),

            new Entry("NextPage",             "次のページ",               KeyGroup.Plain, s => s.NextPage),
            new Entry("PrevPage",             "前のページ",               KeyGroup.Plain, s => s.PrevPage),
            new Entry("ToggleSpread",         "見開き/単ページ切替",      KeyGroup.Plain, s => s.ToggleSpread),
            new Entry("SingleStep",           "単ページ送り",             KeyGroup.Plain, s => s.SingleStep),
            new Entry("ToggleBinding",        "綴じ方向切替",             KeyGroup.Plain, s => s.ToggleBinding),
            new Entry("ToggleInfo",           "情報表示",                 KeyGroup.Plain, s => s.ToggleInfo),
            new Entry("CycleInfo",            "情報表示の切替",           KeyGroup.Plain, s => s.CycleInfo),
            new Entry("ToggleFirstSingle",    "先頭単独表示",             KeyGroup.Plain, s => s.ToggleFirstSingle),
            new Entry("JumpFirst",            "先頭へ",                   KeyGroup.Plain, s => s.JumpFirst),
            new Entry("JumpLast",             "末尾へ",                   KeyGroup.Plain, s => s.JumpLast),
            new Entry("PageSkipForward",      "複数ページ送り",           KeyGroup.Plain, s => s.PageSkipForward),
            new Entry("PageSkipBack",         "複数ページ戻り",           KeyGroup.Plain, s => s.PageSkipBack),
            new Entry("FileSave",             "ファイル保存",             KeyGroup.Plain, s => s.FileSave),
            new Entry("DeleteFile",           "ごみ箱へ送る",             KeyGroup.Plain, s => s.DeleteFile),
            new Entry("NavigateDirUp",        "前のフォルダ",             KeyGroup.Plain, s => s.NavigateDirUp),
            new Entry("NavigateDirDown",      "次のフォルダ",             KeyGroup.Plain, s => s.NavigateDirDown),
            new Entry("OpenIniFile",          "設定ファイルを開く",       KeyGroup.Plain, s => s.OpenIniFile),
            new Entry("ToggleWindowMode",     "全画面/ウィンドウ切替",    KeyGroup.Plain, s => s.ToggleWindowMode),
            new Entry("ToggleGifMode",        "再生モード切替",           KeyGroup.Plain, s => s.ToggleGifMode),
            new Entry("GifPausePlay",         "再生・一時停止",           KeyGroup.Plain, s => s.GifPausePlay),
            new Entry("GifStepForward",       "コマ送り",                 KeyGroup.Plain, s => s.GifStepForward),
            new Entry("GifStepBackward",      "コマ戻し",                 KeyGroup.Plain, s => s.GifStepBackward),
            new Entry("AnimSpeedUp",          "加速再生",                 KeyGroup.Plain, s => s.AnimSpeedUp),
            new Entry("AnimSpeedDown",        "スロー再生",               KeyGroup.Plain, s => s.AnimSpeedDown),
            new Entry("ToggleAnimReverse",    "逆再生",                   KeyGroup.Plain, s => s.ToggleAnimReverse),
            new Entry("ToggleMoireFilter",    "モアレ軽減",               KeyGroup.Plain, s => s.ToggleMoireFilter),
            new Entry("ToggleSharpen",        "シャープ化",               KeyGroup.Plain, s => s.ToggleSharpen),
            new Entry("ToggleArchiveHistory", "アーカイブ履歴",           KeyGroup.Plain, s => s.ToggleArchiveHistory),
            new Entry("ReloadCache",          "再読み込み",               KeyGroup.Plain, s => s.ReloadCache),
            new Entry("Exit",                 "終了",                     KeyGroup.Plain, s => s.Exit),
        };

        /// <summary>
        /// 同じ修飾キーの組（修飾なし／Ctrl+／Alt+）の中で、1つのキーが複数の操作に割り当てられている箇所を、
        /// 警告文の形で返す（例: 「GifStepForward（コマ送り）と AnimSpeedDown（スロー再生）のキー指定が重複しています（F7）」）。
        /// Ctrl+E（外部エディタ起動、固定）も含める。None（未割り当て）と、同じ操作の中での重複（Left,Left）は対象外。
        /// 既定の割り当てで NextPage=Left と Alt+Left（左回転）が同じキーを使っているように、組が違えば重複ではない。
        /// </summary>
        public static List<string> FindConflicts(AppSettings s)
        {
            var result = new List<string>();
            foreach (KeyGroup g in new[] { KeyGroup.Plain, KeyGroup.Ctrl, KeyGroup.Alt })
            {
                var map = new Dictionary<Key, List<string>>();  // キー（列挙値。別名は同じ値）→ 割り当てた操作
                if (g == KeyGroup.Ctrl)
                    map[Key.E] = new List<string> { "外部エディタ（Ctrl+E 固定）" };

                foreach (var e in Entries)
                {
                    if (e.Group != g) continue;
                    Key[] keys = e.Keys(s);
                    if (keys == null) continue;
                    string label = $"{e.Name}（{e.Label}）";
                    foreach (Key k in keys.Distinct())
                    {
                        if (k == Key.None) continue;
                        if (!map.TryGetValue(k, out var names)) map[k] = names = new List<string>();
                        if (!names.Contains(label)) names.Add(label);
                    }
                }

                string prefix = g == KeyGroup.Ctrl ? "Ctrl+" : g == KeyGroup.Alt ? "Alt+" : "";
                foreach (var kv in map)
                    if (kv.Value.Count >= 2)
                        result.Add($"{string.Join(" と ", kv.Value)} のキー指定が重複しています（{prefix}{kv.Key}）");
            }
            return result;
        }
    }
}
