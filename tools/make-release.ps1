<#
.SYNOPSIS
  ClipViewer の配布 zip（ClipViewer_v<版数>.zip）を作る。

.DESCRIPTION
  汎用ツール開発規則 §2（版数）・§4.4（配布物）に沿って、以下を順に行う。
  どれか1つでも満たさなければ、zip を作らずに止める。

    1. AppInfo.cs から版数を読む（版数の唯一の置き場）
    2. README.md の版数の囲みと、CHANGELOG.md の先頭の版が、その版数と一致するか検査
    3. 配布用の設定（pdb なし）でビルドする。出力と中間ファイルは obj\release-build\ に分け、
       開発用のビルド出力（bin\Release\）には一切触れない
    4. exe に個人情報（ユーザー名・ユーザープロファイル・プロジェクトの絶対パス）や
       .pdb への参照が残っていないか検査
    5. exe の版数と、同梱する SQLite の DLL の版数（packages.config と一致するか）を検査
    6. zip を作る（README.md は README_ClipViewer.md に改名して入れる）

  このスクリプトは BOM 付き UTF-8 で保存すること（Windows PowerShell 5.1 は BOM の無い
  ファイルを CP932 として読み、日本語が化ける）。

.PARAMETER OutDir
  zip の出力先。省略時はプロジェクト直下の release\（Git に入れない）。

.PARAMETER Force
  同じ名前の zip が既にあれば上書きする。省略時は止める。

.PARAMETER MSBuild
  MSBuild.exe のパス。省略時は vswhere で Visual Studio の MSBuild を探す。

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\make-release.ps1
#>
[CmdletBinding()]
param(
    [string]$OutDir,
    [switch]$Force,
    [string]$MSBuild
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2

$root = Split-Path -Parent $PSScriptRoot
if (-not $OutDir) { $OutDir = Join-Path $root 'release' }

function Fail([string]$msg) {
    Write-Host "[ERROR] $msg" -ForegroundColor Red
    exit 1
}
function Step([string]$msg) { Write-Host "- $msg" }
function ReadUtf8([string]$path) { [IO.File]::ReadAllText($path, [Text.Encoding]::UTF8) }

# ---------------------------------------------------------------
# 1. 版数（AppInfo.cs の定数が唯一の正）
# ---------------------------------------------------------------
$appInfo = Join-Path $root 'AppInfo.cs'
if (-not (Test-Path $appInfo)) { Fail "AppInfo.cs が見つかりません: $appInfo" }
$m = [regex]::Match((ReadUtf8 $appInfo), 'public\s+const\s+string\s+Version\s*=\s*"(\d+\.\d+\.\d+)"')
if (-not $m.Success) { Fail 'AppInfo.cs から Version（"X.Y.Z" 形式）を読めません' }
$ver = $m.Groups[1].Value
$ma = [regex]::Match((ReadUtf8 $appInfo), 'public\s+const\s+string\s+Author\s*=\s*"([^"]+)"')
if (-not $ma.Success) { Fail 'AppInfo.cs から Author を読めません' }
$author = $ma.Groups[1].Value
Step "版数: $ver / 名義: $author（AppInfo.cs）"

# ---------------------------------------------------------------
# 2. 手書きの版数の照合（README の版数の囲み / CHANGELOG の先頭の版）
# ---------------------------------------------------------------
$readme = Join-Path $root 'README.md'
if (-not (Test-Path $readme)) { Fail "README.md が見つかりません" }
# 版数の囲み: "> **Version X.Y.Z ..." と "> **vX.Y.Z（..." の英日2行
$boxes = [regex]::Matches((ReadUtf8 $readme), '(?m)^>\s*\*\*(?:Version\s+|v)(\d+\.\d+\.\d+)')
if ($boxes.Count -lt 2) { Fail 'README.md に版数の囲み（英日2行: "> **Version X.Y.Z" と "> **vX.Y.Z"）が見つかりません' }
foreach ($b in $boxes) {
    if ($b.Groups[1].Value -ne $ver) { Fail "README.md の版数 $($b.Groups[1].Value) が AppInfo.Version $ver と一致しません" }
}
Step "README.md の版数の囲み: 一致"

$changelog = Join-Path $root 'CHANGELOG.md'
if (-not (Test-Path $changelog)) { Fail "CHANGELOG.md が見つかりません" }
# 見出しの書式: "## vX.Y.Z — YYYY-MM-DD"（— は U+2014）。新しい版が一番上
$first = [regex]::Match((ReadUtf8 $changelog), '(?m)^##\s+v(\d+\.\d+\.\d+)\s+—\s+\d{4}-\d{2}-\d{2}')
if (-not $first.Success) { Fail 'CHANGELOG.md に "## vX.Y.Z — YYYY-MM-DD" 形式の見出しがありません' }
if ($first.Groups[1].Value -ne $ver) { Fail "CHANGELOG.md の先頭の版 v$($first.Groups[1].Value) が v$ver ではありません（新しい版を一番上に書く）" }
Step "CHANGELOG.md の先頭の版: 一致"

# 出力先の確認はビルド前に済ませる（既存 zip で止まるならビルドは無駄になるため）
$zipPath = Join-Path $OutDir "ClipViewer_v$ver.zip"
if ((Test-Path $zipPath) -and -not $Force) { Fail "既に存在します: $zipPath（上書きするなら -Force）" }

# ---------------------------------------------------------------
# 3. 配布用ビルド（pdb なし。出力・中間ファイルを開発用ビルドと分ける）
# ---------------------------------------------------------------
if (-not $MSBuild) {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (Test-Path $vswhere) {
        $MSBuild = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild `
                              -find 'MSBuild\**\Bin\amd64\MSBuild.exe' | Select-Object -First 1
    }
}
if (-not $MSBuild -or -not (Test-Path $MSBuild)) { Fail 'MSBuild.exe が見つかりません。-MSBuild でパスを指定してください' }
if (-not (Test-Path (Join-Path $root 'packages'))) {
    Fail 'NuGet パッケージが未復元です。Visual Studio で ClipViewer.sln を開くか、nuget restore ClipViewer.sln を実行してください'
}

# 相対パスで渡す（絶対パスに空白があると MSBuild の引数で末尾の \ が " をエスケープしてしまうため）
$buildRel = 'obj\release-build'
$buildDir = Join-Path $root $buildRel
if (Test-Path $buildDir) { Remove-Item $buildDir -Recurse -Force }

Step "ビルド中（$MSBuild）"
Push-Location $root
try {
    & $MSBuild 'ClipViewer.csproj' /nologo /v:minimal /t:Rebuild `
        /p:Configuration=Release /p:DebugType=none /p:DebugSymbols=false `
        "/p:OutputPath=$buildRel\bin\" "/p:IntermediateOutputPath=$buildRel\obj\"
    $code = $LASTEXITCODE
} finally {
    Pop-Location
}
if ($code -ne 0) { Fail "ビルドに失敗しました（MSBuild 終了コード $code）" }
$bin = Join-Path $buildDir 'bin'
$exe = Join-Path $bin 'ClipViewer.exe'
if (-not (Test-Path $exe)) { Fail "ビルド出力に ClipViewer.exe がありません: $exe" }
if (Test-Path (Join-Path $bin 'ClipViewer.pdb')) { Fail 'ビルド出力に ClipViewer.pdb ができています（DebugType=none が効いていない）' }

# ---------------------------------------------------------------
# 4. 消毒チェック（exe に個人情報・pdb への参照が残っていないか）
# ---------------------------------------------------------------
$bytes  = [IO.File]::ReadAllBytes($exe)
$latin1 = [Text.Encoding]::GetEncoding(28591).GetString($bytes)          # 1バイト = 1文字
$utf16a = [Text.Encoding]::Unicode.GetString($bytes)                     # UTF-16LE（偶数境界）
$utf16b = [Text.Encoding]::Unicode.GetString($bytes, 1, $bytes.Length - 1) # UTF-16LE（奇数境界）

$forbidden = New-Object System.Collections.Generic.List[string]
$forbidden.Add('.pdb')
$forbidden.Add($root)
# 名前の候補: アカウント名と、ユーザープロファイルのフォルダ名（両者は一致しないことがある）。
# 公開名義と同じ語は、exe の著作権表示に正当に入っているので検査しない
# （アカウント名を公開名義と同じにしている環境で誤検出になる。実測済み）。
# 短すぎる語は無関係なバイト列に偶然一致しうるので4文字以上のときだけ調べる。
$names = @()
if ($env:USERPROFILE) { $forbidden.Add($env:USERPROFILE); $names += (Split-Path -Leaf $env:USERPROFILE) }
if ($env:USERNAME)    { $names += $env:USERNAME }
foreach ($n in ($names | Select-Object -Unique)) {
    if ($n.Length -ge 4 -and $n -ine $author) { $forbidden.Add($n) }
}

foreach ($s in $forbidden) {
    foreach ($hay in @($latin1, $utf16a, $utf16b)) {
        if ($hay.IndexOf($s, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
            Fail "exe に配布してはいけない文字列が含まれています（$($s.Length) 文字の検査語。ユーザー名・パス・.pdb のいずれか）"
        }
    }
}
Step "消毒チェック: exe に個人情報・pdb 参照なし（検査語 $($forbidden.Count) 件）"

# ---------------------------------------------------------------
# 5. 版数の検査（exe のメタデータ / 同梱 DLL）
# ---------------------------------------------------------------
$vi = (Get-Item $exe).VersionInfo
if ($vi.FileVersion -ne "$ver.0") { Fail "exe の FileVersion $($vi.FileVersion) が $ver.0 ではありません" }
if ($vi.ProductVersion -ne $ver)  { Fail "exe の ProductVersion $($vi.ProductVersion) が $ver ではありません" }
if ($vi.CompanyName -ne 'miyopeee') { Fail "exe の CompanyName が miyopeee ではありません: $($vi.CompanyName)" }
Step "exe のメタデータ: 版数 $($vi.FileVersion) / 名義 $($vi.CompanyName)"

[xml]$pkgs = ReadUtf8 (Join-Path $root 'packages.config')
$sqliteVer = ($pkgs.packages.package | Where-Object { $_.id -eq 'Stub.System.Data.SQLite.Core.NetFramework' }).version
if (-not $sqliteVer) { Fail 'packages.config に Stub.System.Data.SQLite.Core.NetFramework がありません' }
foreach ($rel in 'System.Data.SQLite.dll', 'x64\SQLite.Interop.dll', 'x86\SQLite.Interop.dll') {
    $p = Join-Path $bin $rel
    if (-not (Test-Path $p)) { Fail "ビルド出力に $rel がありません" }
    $dv = (Get-Item $p).VersionInfo.FileVersion
    if ($dv -ne $sqliteVer) { Fail "$rel の版数 $dv が packages.config の $sqliteVer と一致しません" }
}
Step "同梱 SQLite の版数: $sqliteVer（packages.config と一致）"

# ---------------------------------------------------------------
# 6. zip 作成
# ---------------------------------------------------------------
# 左: zip 内のパス（区切りは / に統一） / 右: 元ファイル
$entries = [ordered]@{
    'ClipViewer.exe'         = $exe
    'ClipViewer.exe.config'  = Join-Path $bin  'ClipViewer.exe.config'
    'System.Data.SQLite.dll' = Join-Path $bin  'System.Data.SQLite.dll'
    'x64/SQLite.Interop.dll' = Join-Path $bin  'x64\SQLite.Interop.dll'
    'x86/SQLite.Interop.dll' = Join-Path $bin  'x86\SQLite.Interop.dll'
    'libwebp.dll'            = Join-Path $bin  'libwebp.dll'
    'libwebpdemux.dll'       = Join-Path $bin  'libwebpdemux.dll'
    'libsharpyuv.dll'        = Join-Path $bin  'libsharpyuv.dll'
    'README_ClipViewer.md'   = $readme
    'LICENSE'                = Join-Path $root 'LICENSE'
    'THIRD-PARTY-NOTICES.md' = Join-Path $root 'THIRD-PARTY-NOTICES.md'
}
foreach ($k in $entries.Keys) {
    if (-not (Test-Path $entries[$k])) { Fail "同梱ファイルがありません: $k（$($entries[$k])）" }
}

New-Item -ItemType Directory -Force $OutDir | Out-Null
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }  # ここに来るのは -Force 指定時のみ

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$fs  = [IO.File]::Open($zipPath, [IO.FileMode]::CreateNew)
$zip = New-Object IO.Compression.ZipArchive($fs, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($k in $entries.Keys) {
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
            $zip, $entries[$k], $k, [IO.Compression.CompressionLevel]::Optimal)
    }
} finally {
    $zip.Dispose()
    $fs.Dispose()
}

$hash = (Get-FileHash $zipPath -Algorithm SHA256).Hash
$size = (Get-Item $zipPath).Length
Write-Host ''
Write-Host "完成: $zipPath"
Write-Host ("  サイズ {0:N0} バイト / SHA256 {1}" -f $size, $hash)
foreach ($k in $entries.Keys) { Write-Host "  $k" }
