namespace ClipViewer
{
    /// <summary>
    /// アプリ名・版数・名義の唯一の置き場（汎用ツール開発規則 §1・§2）。
    ///
    /// アセンブリ属性（Properties\AssemblyInfo.cs）・ウィンドウタイトル・ini ヘッダ・
    /// 配布 zip 名（tools\make-release.ps1 がこのファイルを読む）はすべてここから取る。
    /// **版数を上げるときは Version だけを書き換える。** 他の箇所に版数を直書きしないこと。
    /// </summary>
    internal static class AppInfo
    {
        public const string Name    = "ClipViewer";

        /// <summary>Major.Minor.Patch。tools\make-release.ps1 が正規表現で読むので書式を崩さない。</summary>
        public const string Version = "0.8.28";

        /// <summary>.NET のアセンブリバージョンは4桁を要求するため Hotfix 桁を付ける。</summary>
        public const string AssemblyVersion = Version + ".0";

        /// <summary>機械が読む名義は ASCII の miyopeee のみ（規則 §1）。</summary>
        public const string Author    = "miyopeee";
        public const string Copyright = "Copyright (c) 2026 " + Author;
    }
}
