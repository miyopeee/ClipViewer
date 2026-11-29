using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;

// 名義・版数は AppInfo.cs の定数から取る（直書きしない。汎用ツール開発規則 §1・§2）
[assembly: AssemblyTitle(ClipViewer.AppInfo.Name)]
[assembly: AssemblyDescription(".clip file viewer")]
[assembly: AssemblyCompany(ClipViewer.AppInfo.Author)]
[assembly: AssemblyProduct(ClipViewer.AppInfo.Name)]
[assembly: AssemblyCopyright(ClipViewer.AppInfo.Copyright)]
[assembly: ComVisible(false)]
[assembly: AssemblyVersion(ClipViewer.AppInfo.AssemblyVersion)]
[assembly: AssemblyFileVersion(ClipViewer.AppInfo.AssemblyVersion)]
[assembly: AssemblyInformationalVersion(ClipViewer.AppInfo.Version)]  // エクスプローラーの「製品バージョン」

[assembly: ThemeInfo(
    ResourceDictionaryLocation.None,
    ResourceDictionaryLocation.SourceAssembly
)]


