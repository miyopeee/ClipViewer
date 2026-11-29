# ClipViewer

![Downloads](https://img.shields.io/github/downloads/miyopeee/ClipViewer/total) ![Release](https://img.shields.io/github/v/release/miyopeee/ClipViewer) ![License](https://img.shields.io/github/license/miyopeee/ClipViewer)

A Windows image viewer for reading your work-in-progress `.clip` manga pages the way a reader would,
without exporting them. It also reads ordinary images, archives (zip / cbz / rar / 7z) and image-only EPUB / PDF books.

描きかけの `.clip` 原稿を、書き出さずにそのまま「読者視点」で読むための Windows 用画像ビューワーです。
普通の画像やアーカイブ（zip / cbz / rar / 7z など）、画像だけでできた EPUB / PDF の本も読めます。

> **Version 0.8.28 (beta)** — usable, but see [Known limitations](#known-limitations--既知の制限).
> **v0.8.28（β版）** — 実用可能ですが [既知の制限](#known-limitations--既知の制限) を確認してください。

**Author / 作者**: miyopeee

---

## Concept / コンセプト

When you draw manga in Clip Studio Paint (CSP), sooner or later you want to reread the pages you are
working on with a reader's eyes. But:

- Opening them in CSP gives you an editing screen, not a reading experience.
- Reading them as a reader means exporting to PNG or similar, and exporting again after every fix is not realistic.
- General-purpose viewers that open `.clip` directly are hard to find.

ClipViewer fills that gap. **It pages through the numbered `.clip` files in your manuscript folder as they
are — full screen, two-page spreads, right-to-left binding.** When you spot a panel you want to fix, Ctrl+E
opens that page in CSP. It is a tool for making the "read → fix" loop as short as possible.

Beyond manuscripts, it suits **any keyboard-driven browsing of many images**: checking batches of
AI-generated images (embedded prompt preview, moire reduction when scaled down), or reading books you have
zipped (archives opened directly, resuming where you left off).

CSP でマンガを描いていると、「いま描いている原稿を、読者と同じ目線で読み直したい」という欲求が必ず発生します。しかし——

- CSP で開くと、それは「編集画面」であって「読書体験」ではない
- 読者目線で読むには PNG 等への書き出しが必要で、修正のたびに書き出し直すのは現実的でない
- そもそも `.clip` を直接開ける汎用ビューワーが見当たらない

ClipViewer はこの隙間を埋めるために作られました。**原稿フォルダの `.clip` 連番を、そのまま全画面・見開き・右綴じでめくる。**
気になるコマを見つけたら Ctrl+E でそのページが CSP で開く。「読む → 直す」のループを最短にするための道具です。

原稿ビューに限らず、AI 生成画像の大量チェック（埋め込みプロンプトのプレビュー、縮小時のモアレ軽減）、
zip 化した既刊の読書（アーカイブ直読み＋前回の続きから再開）など、**キーボード主体で画像を大量に流し見る用途**全般に向きます。

---

## What it does / 何ができるか

| Feature / 機能 | Description / 説明 |
| --- | --- |
| `.clip` / `.psd` direct display<br>`.clip` / `.psd` の直接表示 | Shows the canvas preview CSP stores in `.clip` files and the merged image in `.psd` files, without exporting.<br>`.clip` は CSP がファイル内に保存しているキャンバスプレビューを、`.psd` は統合画像を、書き出さずに表示します。 |
| Image formats<br>画像形式 | jpg / png / gif / webp / avif. Plays animated GIF and WebP, with adjustable speed and reverse playback.<br>jpg / png / gif / webp / avif。アニメ GIF・アニメ WebP を再生します（再生速度の調整・逆再生つき）。 |
| Spread view<br>見開き表示 | Two pages side by side with right or left binding. Optional single cover page (F4). Wide images and animations are shown alone automatically.<br>右綴じ/左綴じで2ページを並べて表示。表紙の単独表示（F4）。横長の画像やアニメは自動で単ページ表示になります。 |
| Archives, EPUB and PDF<br>アーカイブと EPUB・PDF | Reads images inside zip / cbz / epub / pdf / rar / lzh / 7z directly and resumes where you left off.<br>zip / cbz / epub / pdf / rar / lzh / 7z の中の画像をそのまま閲覧し、前回の位置から再開します。 |
| Seek bar<br>シークバー | Appears when the mouse reaches the bottom edge; click or drag to jump to any page.<br>画面下端にマウスを寄せると現れ、クリックやドラッグで任意のページへ移動できます。 |
| Moire reduction and sharpening<br>モアレ軽減とシャープ化 | Reduces the interference patterns of screen tones when pages are scaled down (F9 / F10).<br>縮小表示時のスクリーントーンの干渉縞を抑えます（F9 / F10）。 |
| Zoom, rotate, flip<br>ズーム・回転・反転 | Mouse-wheel zoom that snaps to 100% and to Fit. Rotation and flip stay on across pages.<br>ホイールでズームし、原寸100%と Fit に吸着します。回転・反転はページを移動しても保ちます。 |
| Editor integration<br>外部エディタ連携 | Ctrl+E opens the current file in CSP (or any editor you set).<br>Ctrl+E で表示中のファイルを CSP（または設定したエディタ）で開きます。 |
| Long paths<br>長いパス | Opens images whose full path is longer than 260 characters.<br>フルパスが260文字を超える画像も表示できます。 |
| Reload<br>再読み込み | `R` rescans the folder and discards cached images, so outside changes appear without restarting.<br>`R` でフォルダを読み直して画像キャッシュを捨て、外部での変更を再起動せずに反映します。 |
| Settings in a text file<br>テキストファイルで設定 | Every key and mouse button can be reassigned in `ClipViewer.ini`. Edits apply when you return to the window.<br>`ClipViewer.ini` ですべてのキーとマウスボタンを割り当て直せます。編集はウィンドウに戻った時点で反映されます。 |

The full specification and the complete key list are in
[docs/ClipViewer_統合要件定義書.md](https://github.com/miyopeee/ClipViewer/blob/main/docs/ClipViewer_統合要件定義書.md) (Japanese).

機能の完全な仕様と全キーの一覧は
[docs/ClipViewer_統合要件定義書.md](https://github.com/miyopeee/ClipViewer/blob/main/docs/ClipViewer_統合要件定義書.md) にあります。

---

## Requirements / 動作環境

| Item / 項目 | Details / 内容 |
| --- | --- |
| OS | Windows 10 / 11, 64-bit<br>Windows 10 / 11（64ビット） |
| Runtime / ランタイム | .NET Framework 4.6 or later (built into Windows 10 and later)<br>.NET Framework 4.6 以降（Windows 10 以降は標準搭載） |
| AVIF | "HEIF Image Extensions" and "AV1 Video Extension" from the Microsoft Store<br>Microsoft Store の「HEIF 画像拡張機能」と「AV1 Video Extension」 |
| rar / lzh / 7z | 7-Zip must be installed (zip / cbz / epub / pdf do not need it)<br>7-Zip のインストールが必要（zip / cbz / epub / pdf は不要） |
| Bundled / 同梱 | System.Data.SQLite, libwebp (see [License](#license--ライセンス))<br>System.Data.SQLite、libwebp（[ライセンス](#license--ライセンス)を参照） |
| Recommended / 推奨 | Clip Studio Paint, as the editor opened by Ctrl+E<br>Ctrl+E で開くエディタとして Clip Studio Paint |

---

## Installation / インストール

1. Download `ClipViewer_v<version>.zip` from [Releases](https://github.com/miyopeee/ClipViewer/releases).
   [Releases](https://github.com/miyopeee/ClipViewer/releases) から `ClipViewer_v<版数>.zip` をダウンロードします。
2. Extract it into any folder. **Keep all the files in the same folder.**
   任意のフォルダに展開します。**すべてのファイルを同じフォルダに置いてください。**
3. Drag an image or archive onto `ClipViewer.exe`, or associate file types with it.
   画像やアーカイブを `ClipViewer.exe` にドラッグ&ドロップするか、拡張子を関連付けます。

| File / ファイル | Role / 役割 |
| --- | --- |
| `ClipViewer.exe` | The application / 本体 |
| `ClipViewer.exe.config` | Enables long paths (over 260 characters) / 長いパス（260文字超）を有効にする |
| `System.Data.SQLite.dll`, `x64\SQLite.Interop.dll`, `x86\SQLite.Interop.dll` | Reads `.clip` files / `.clip` の読み取り |
| `libwebp.dll`, `libwebpdemux.dll`, `libsharpyuv.dll` | Plays animated WebP / アニメ WebP の再生 |
| `README_ClipViewer.md`, `LICENSE`, `THIRD-PARTY-NOTICES.md` | Documents (no need to copy) / 文書（コピー不要） |

> ⚠ **`ClipViewer.exe.config` is required.** Without it, files with paths longer than 260 characters cannot be opened.
> When updating, overwrite every file from the zip, but keep your `ClipViewer.ini` (it is not in the zip).
> Your settings carry over, and settings added in the new version are appended to the ini at startup.
>
> ⚠ **`ClipViewer.exe.config` は必須です。** 無いとパスが260文字を超えるファイルを開けません。
> 更新するときは zip の中身をすべて上書きし、`ClipViewer.ini` はそのまま残してください（zip には入っていません）。
> 設定は引き継がれ、新しい版で増えた設定項目は起動時に ini へ自動で追記されます。

---

## Usage / 使い方

Open an image or archive. All images in the same folder (or in the archive) become one book, sorted in
natural order (`2` before `10`). Turn pages with the arrow keys. With the default right-to-left binding,
**← goes forward**, as in Japanese manga.

画像かアーカイブを開くと、同じフォルダ（またはアーカイブ）内の画像全体が1冊の本になり、自然順（`2` が `10` より先）に並びます。
矢印キーでページをめくります。既定の右綴じでは、日本のマンガと同じく **← で先へ進みます**。

Default keys. All except Ctrl+E can be changed in the ini; for Ctrl+ and Alt+ keys, only the letter or
arrow can be changed, not the modifier.
既定のキーです。Ctrl+E 以外は ini で変更できます。Ctrl+ と Alt+ のキーは、文字や矢印の部分だけを変えられます（修飾キーは固定）。

| Key / キー | Action / 操作 |
| --- | --- |
| ← / → | Next / previous page<br>次 / 前のページ |
| Space | Single page ↔ spread<br>単ページ ↔ 見開き |
| \ (the "\ _ ろ" key on a Japanese keyboard) | Shift the spread by one page<br>見開きを1ページずらす（日本語配列の「\ _ ろ」キー） |
| F3 | Right binding ↔ left binding<br>右綴じ ↔ 左綴じ |
| F4 | Show the first page alone (cover)<br>先頭ページを単独で表示（表紙） |
| Home / End | First / last page<br>最初 / 最後のページ |
| PageDown / PageUp | Skip forward / back (10 pages by default)<br>先 / 前へスキップ（既定10ページ） |
| ↑ / ↓ | Previous / next folder (or archive)<br>前 / 次のフォルダ（またはアーカイブ） |
| Mouse wheel, drag<br>ホイール、ドラッグ | Zoom, pan<br>ズーム、移動 |
| Alt+→ / Alt+← | Rotate clockwise / counterclockwise<br>右回転 / 左回転 |
| Alt+↑ / Alt+↓ | Flip horizontally / vertically<br>左右反転 / 上下反転 |
| Tab | Info display: cycle Off → Basic → Detailed<br>情報表示: Off → Basic → Detailed の切り替え |
| NumPad 0 / 1 / 2 / 3 | Animation: play-pause / step forward / step back / reverse playback (step forward and back swap during reverse playback)<br>アニメ: 再生・一時停止 / コマ送り / コマ戻し / 逆再生（逆再生中は送りと戻しが入れ替わる） |
| NumPad + / − / . | Animation: fast / slow (both together = normal speed) / play mode<br>アニメ: 加速再生 / スロー再生（同時押しで通常速度）/ 再生モード |
| F9 / F10 | Moire reduction / sharpening on/off<br>モアレ軽減 / シャープ化の ON/OFF |
| Enter | Full screen ↔ window<br>全画面 ↔ ウィンドウ |
| R | Reload the folder and cache<br>フォルダとキャッシュの再読み込み |
| F1 | Open `ClipViewer.ini` in the text editor<br>`ClipViewer.ini` をテキストエディタで開く |
| Ctrl+E | Open the current file in the external editor<br>表示中のファイルを外部エディタで開く |
| Ctrl+C | Copy the image to the clipboard<br>画像をクリップボードへコピー |
| Ctrl+S | Save a copy (choose where)<br>コピーを保存（保存先を指定） |
| Insert | Copy the file to `SaveDirectory`<br>ファイルを `SaveDirectory` へコピー |
| Delete | Move the file to the Recycle Bin<br>ファイルをごみ箱へ送る |
| Esc | Exit<br>終了 |

Mouse: Back button = previous page, Forward button = next page, wheel click = exit.
Move the mouse to the bottom edge to show the seek bar.

マウス: 戻るボタン＝前のページ、進むボタン＝次のページ、ホイールクリック＝終了。
画面下端にマウスを寄せるとシークバーが出ます。

---

## Archives, EPUB and PDF / アーカイブと EPUB・PDF

- zip / cbz / epub / pdf open at once; images are extracted when needed into `%TEMP%\ClipViewer`.
  rar / lzh / 7z are extracted all at once with 7-Zip.
  zip / cbz / epub / pdf はすぐに開き、画像は必要になった時点で `%TEMP%\ClipViewer` へ展開します。
  rar / lzh / 7z は 7-Zip でまとめて展開します。
- Archives with several folders are read folder by folder (folder order, then file name).
  複数のフォルダを含むアーカイブは、フォルダごとに読み進めます（フォルダ順、次にファイル名順）。
- The reading position is saved when you leave an archive, and the archive reopens at that page
  (press Home to go to the start). Up to 30 archives are remembered (`ArchiveHistoryCount`).
  アーカイブを離れるときに閲覧位置を保存し、次に開くとそのページから再開します（先頭へは Home）。
  記憶する件数は最大30（`ArchiveHistoryCount`）です。
- EPUB: only manga made of one image per page is supported. Pages follow the reading order written in
  the EPUB, and the binding direction follows the EPUB for that book only (your saved setting is not changed).
  EPUB: 1ページ＝1画像で構成された漫画だけが対象です。ページは EPUB に記された読み順で並び、
  綴じ方向もその本を開いている間だけ EPUB の指定に合わせます（保存された設定は変えません）。
- PDF: only books made of one image per page (scanned books and the like) are supported. Pages follow the
  page order of the PDF, and the largest image drawn on each page is shown; text, page rotation and other
  elements are ignored, and pages without an image are skipped. JPEG images are shown as they are, without
  re-compression. The binding direction follows the PDF for that book only, as with EPUB.
  PDF: 1ページ＝1画像で構成された本（スキャンした本など）だけが対象です。ページは PDF のページ順で並び、
  各ページに描かれた画像のうち最大のものを表示します。文字・ページの回転などそれ以外の要素は無視し、画像の無いページは飛ばします。
  JPEG の画像は再圧縮せずそのまま表示します。綴じ方向は EPUB と同じく、その本を開いている間だけ PDF の指定に合わせます。
- Images inside an archive cannot be deleted.
  アーカイブ内の画像は削除できません。
- File locking: an open zip / cbz / epub / pdf can still be renamed, moved or deleted by other programs.
  Overwriting it in place becomes possible once all its pages have been extracted in the background
  (a few seconds to a few tens of seconds after opening). rar / lzh / 7z and single image files are not locked.
  ファイルのロック: 開いている zip / cbz / epub / pdf も、他のアプリから名前変更・移動・削除ができます。
  その場での上書きは、裏で全ページの展開が終わった後（開いてから数秒〜数十秒）からできます。
  rar / lzh / 7z と単体の画像ファイルはロックしません。

---

## Editor integration and saving / エディタ連携と保存

- **Ctrl+E** opens the current file in `ExternalEditor` (default: Clip Studio Paint 1.5). For an image inside
  an archive, the image is first exported next to the archive as `<name>_export.<ext>` and that file is passed
  to the editor. After the editor has started, the exported file is moved to the Recycle Bin after
  `ExportCleanupDelay` seconds — unless it was changed, so edits you saved are kept. If a file with the
  same name already exists, nothing is exported and an error is shown.
  **Ctrl+E** で表示中のファイルを `ExternalEditor`（既定は Clip Studio Paint 1.5）で開きます。アーカイブ内の画像は、
  アーカイブと同じ場所へ `<名前>_export.<拡張子>` として書き出してから渡します。エディタの起動を確認したあと、
  `ExportCleanupDelay` 秒後に書き出したファイルをごみ箱へ送ります。ただし変更されていれば送らないので、
  保存した編集結果は残ります。同じ名前のファイルが既にあれば書き出さず、エラーを表示します。
- **Ctrl+S** saves a copy wherever you choose. The dialog opens in the folder of the current image, or in the
  folder of the archive for an image inside an archive.
  **Ctrl+S** で好きな場所にコピーを保存します。ダイアログは表示中の画像のフォルダ（アーカイブ内の画像ならアーカイブのフォルダ）で開きます。
- **Insert** copies the current file to `SaveDirectory` in one key press (a file with the same name is overwritten).
  **Insert** で表示中のファイルを `SaveDirectory` へワンキーでコピーします（同名のファイルは上書きします）。
- **Ctrl+C** copies the image to the clipboard (in spread view, the right page; not available for `.clip` / `.psd`).
  **Ctrl+C** で画像をクリップボードへコピーします（見開きでは右ページ。`.clip` / `.psd` は対象外）。

---

## Configuration / 設定項目

There is no settings screen. **All settings are in `ClipViewer.ini`, created next to `ClipViewer.exe`**
(press F1 to open it). Each item has a comment. Changes apply as soon as you save the file, without restarting.
If you break the file, delete it; it is recreated with default values.

設定画面はありません。**設定はすべて `ClipViewer.exe` と同じ場所に作られる `ClipViewer.ini` で行います**（F1 で開けます）。
各項目にはコメントが付いています。編集は保存した時点で反映されます（再起動不要）。
壊してしまったら削除すれば、既定値で作り直されます。

If the same key is assigned to two actions, a warning appears in the middle of the screen at startup and when the
ini is saved. Press F1 there to open the ini; the warning disappears when you save it without duplicates.

同じキーを2つの操作に割り当てると、起動時と ini の保存時に画面中央へ警告が出ます。そこで F1 を押すと ini が開き、
重複を直して保存すると警告は消えます。

| Section / セクション | Contents / 内容 |
| --- | --- |
| `[KeyBindings]` | Keys for each action. Several keys separated by commas (`NextPage=Left,A`). Names are WPF key names (PageDown is `Next`, Enter is `Return`).<br>各操作のキー。カンマ区切りで複数指定可（`NextPage=Left,A`）。名前は WPF のキー名（PageDown は `Next`、Enter は `Return`）。 |
| `[MouseBindings]` | Actions for `XButton1` / `XButton2` / `Middle` / `Right`, using the action names from `[KeyBindings]`.<br>`XButton1` / `XButton2` / `Middle` / `Right` に割り当てる操作。名前は `[KeyBindings]` の操作名。 |
| `[Filters]` | Moire reduction and sharpening.<br>モアレ軽減とシャープ化。 |
| `[Settings]` | Behavior settings.<br>動作設定。 |
| `[State]` | Saved by ClipViewer itself (mode, binding, window position...). Edits made while it is running are not applied.<br>ClipViewer が自動で保存する状態（モード・綴じ方向・ウィンドウ位置など）。起動中の手動編集は反映されません。 |

Main items / 主な項目:

| Item / 項目 | Default / 既定値 | Description / 説明 |
| --- | --- | --- |
| `TargetScreen` | `0` | Monitor number for full screen when there is no saved one (0 = primary)<br>記録が無いときに全画面表示するモニタ番号（0＝プライマリ） |
| `ExternalEditor` | CSP 1.5 path / CSP 1.5 のパス | Editor opened by Ctrl+E<br>Ctrl+E で開くエディタ |
| `SaveDirectory` | `Pictures\ClipViewer` | Destination of Insert<br>Insert のコピー先 |
| `PageSkipCount` | `10` | Pages skipped by PageDown / PageUp<br>PageDown / PageUp で飛ばすページ数 |
| `KeepZoomOnNavigate` | `False` | Keep the zoom level when changing pages<br>ページを移動してもズーム倍率を保つ |
| `SeekBarZonePercent` | `15` | Height of the area that shows the seek bar, as a percentage of the window height from the bottom (1–100)<br>シークバーが現れる領域の高さ。画面下端からウィンドウの高さの何%か（1〜100） |
| `AnimSpeedStep` | `15` | Animation speed change per key press (%)<br>アニメ再生速度の1押しあたりの変化（%） |
| `AnimSpeedHoldTime` | `1.5` | Seconds of holding the key to go from normal speed to the maximum or minimum<br>キーを押し続けて通常速度から最大／最小に達するまでの秒数 |
| `AnimSpeedRemember` | `False` | Keep the animation speed and reverse playback after restarting<br>アニメの再生速度と逆再生を、再起動後も引き継ぐ |
| `ArchiveHistoryEnabled` | `True` | Resume archives where you left off<br>アーカイブを前回の位置から再開する |
| `ArchiveHistoryCount` | `30` | Number of archives remembered<br>記憶するアーカイブの件数 |
| `ExportCleanupDelay` | `60` | Seconds before an exported file is moved to the Recycle Bin (0 = at once, -1 = keep)<br>書き出したファイルをごみ箱へ送るまでの秒数（0＝すぐ、-1＝残す） |
| `MoireFilterStrength` | `40` | Moire reduction strength (0–100)<br>モアレ軽減の強さ（0〜100） |
| `MoireDownscaleThreshold` | `0.95` | Filters apply only when the image is shown smaller than this ratio<br>この倍率より小さく表示するときだけフィルタを掛ける |
| `SharpenRadius` / `SharpenAmount` / `SharpenThreshold` | `1.0` / `100` / `20` | Unsharp-mask radius (px), amount (%), threshold (0–255)<br>アンシャープマスクの半径（px）・強さ（%）・閾値（0〜255） |

Playback tags in file names: an animation can carry tags at the end of its file name (before the extension)
that set how that one file plays. Tags can be combined in any order, for example `walk_once_reve_s150.webp`.

| Tag | Effect |
|---|---|
| `_loop` | Keeps looping until you turn the page (turning the page waits for the end of the loop; press again to go at once) |
| `_loopN` | Plays N loops (N is a number), then goes to the next page |
| `_once` | When the play mode is Loop, plays once and then goes to the next page |
| `_reve` / `_forw` | Starts in reverse / forward playback |
| `_sN` | Starts at N% of normal speed (`_s150` = 1.5×, `_s80` = 0.8×). Values outside 29–350 are set to the nearest limit |

Only tags at the very end of the name count. If two tags of the same kind are given (`_loop` and `_once`,
`_reve` and `_forw`, or two `_s`), the later one is ignored. Tags apply only when the animation starts: you can
still change the speed, direction and play mode with the keys, and when you move to another file everything goes
back to how it was before that file, including the changes you made on it. Tags are never saved to the ini.

ファイル名の再生識別子: アニメのファイル名の末尾（拡張子の前）に識別子を付けると、そのファイルだけ再生のしかたを変えられます。
順不同で組み合わせられます（例: `walk_once_reve_s150.webp`）。

| 識別子 | 動作 |
|---|---|
| `_loop` | ページを送るまでループ再生（ページ送りはループの切れ目まで待つ。もう一度押すとすぐ移る） |
| `_loopN` | N 回（N は数字）再生してから次のページへ |
| `_once` | 再生モードがループのとき、1回再生してから次のページへ |
| `_reve` / `_forw` | 逆再生／順再生で始める |
| `_sN` | 等倍に対する N% の速度で始める（`_s150`＝1.5倍、`_s80`＝0.8倍）。29〜350 の範囲外は近い方の端の値になる |

有効なのはファイル名の一番後ろに並んだ識別子だけです。同じ種類が重なったとき（`_loop` と `_once`、`_reve` と `_forw`、`_s` が2つ）は後ろの方を無視します。
識別子が効くのは再生の開始時だけで、再生中は速度・向き・再生モードをキーで自由に変えられます。
別のファイルへ移ると、そのファイルで行った操作も含めて、入る前の状態に戻ります。識別子の指定が ini に保存されることはありません。

Animation controls are on the numeric keypad by default. The speed can be changed up to ±250% (+250% = 3.5
times as fast, −250% = 1/3.5 as fast) with NumPad + and −: each press changes it by `AnimSpeedStep`, holding the
key changes it smoothly, and pressing both keys together returns to normal speed. The speed stays the same when
you move to another page. During reverse playback (NumPad 3), step forward (NumPad 1) and step back (NumPad 2)
follow the playback direction, so their roles are swapped. With Num Lock off, the keypad sends other keys
(for example . becomes Delete), so keep Num Lock on.

Note on the first loop: so that an animation starts playing as soon as it opens, frames are decoded while it
plays. During the first loop, playback can only go as far as the frames decoded so far, so its speed is limited
by how fast the frames can be decoded. Small files on a fast PC play at the set speed from the start, but large
files may not reach the set speed in the first loop and can stay at about normal speed (or even slower). From the
second loop on, all frames are ready and the set speed applies to every file. Slowing down works from the start.

アニメの操作は既定でテンキーにまとめてあります。速度はテンキーの + と − で ±250%（+250%＝3.5倍速、−250%＝1/3.5倍速）まで変えられます。
1回押すごとに `AnimSpeedStep` ずつ、押し続けると滑らかに変わり、両方を同時に押すと通常速度に戻ります。ページを移っても速度はそのままです。
逆再生（テンキー3）中は、コマ送り（テンキー1）とコマ戻し（テンキー2）が再生の向きに合わせて入れ替わります。
Num Lock が OFF だとテンキーは別のキーとして送られる（例: . が Delete になる）ので、Num Lock は ON にしておいてください。

1周目の再生速度について: アニメは開いてすぐ動き出すよう、再生しながら各フレームを展開しています。
1周目は展開が済んだフレームまでしか進めないため、速さは展開の速さが上限になります。
小さいファイルや速いPCなら1周目から指定どおりに加速しますが、大きなファイルでは速度を上げても1周目は等倍程度（重ければ等倍以下）になることがあります。
2周目からは全フレームが揃うので、どのファイルでも指定どおりの速さで再生されます。スロー再生は1周目から効きます。

---

## Known limitations / 既知の制限

- **Reading `.clip` relies on unofficial analysis of the file format.** ClipViewer has no connection with
  CELSYS, and a CSP update could break it.
  **`.clip` の読み取りは非公式なフォーマット解析に基づきます。** CELSYS 社とは無関係で、CSP の更新で動かなくなる可能性があります。
- **Only `.clip` files from CSP Ver.1.x (perpetual license) have been tested.** Files from Ver.2.x–4.x
  (subscription) are reported to have the same internal structure (SQLite + preview PNG) and will probably
  work, but this is unverified. Files that cannot be read are skipped (ClipViewer does not crash).
  **動作確認は CSP Ver.1.x（買い切り版）の `.clip` だけです。** Ver.2.x〜4.x（サブスク版）も同じ内部構造（SQLite＋プレビュー PNG）
  と報告されており読める見込みですが、未検証です。読めないファイルは飛ばします（異常終了はしません）。
- **rar / lzh / 7z need 7-Zip.** `7z.exe` is looked for in `Program Files\7-Zip` and in `PATH`.
  **rar / lzh / 7z には 7-Zip が必要です。** `7z.exe` を `Program Files\7-Zip` と `PATH` から探します。
- **AVIF needs the Windows extensions, and animated AVIF is not supported.**
  **AVIF には Windows の拡張機能が必要で、アニメ AVIF には対応していません。**
- **Only simple EPUBs with one image per page are supported.** For EPUBs with text or complex layouts, use an EPUB reader.
  **EPUB は1ページ＝1画像の単純なものだけが対象です。** 文章や複雑な段組みの EPUB は EPUB リーダーをお使いください。
- **Only image PDFs with one image per page are supported.** Password-protected (encrypted) PDFs cannot be
  opened, and pages whose image is JPEG 2000 or JBIG2 are shown as unreadable. For other PDFs, use a PDF viewer.
  **PDF は1ページ＝1画像の画像 PDF だけが対象です。** パスワード保護（暗号化）された PDF は開けず、
  画像が JPEG 2000 や JBIG2 形式のページは読めないページになります。それ以外の PDF は PDF ビューワーをお使いください。
- **With the filters on, zooming far in shows less detail than the original.** The filtered image is made at
  display size (with headroom up to 2x zoom). Turn the filters off (F9 / F10) to check pixels at 100%.
  **フィルタが ON のまま大きく拡大すると、原寸より細部が劣ります。** フィルタ済みの画像は表示サイズに合わせて作るためです
  （2倍ズームまでは余裕を持たせています）。原寸で確認するときはフィルタを OFF（F9 / F10）にしてください。
- **Moving a file to the Recycle Bin fails when its path is longer than 260 characters.** The Windows API
  used for it does not accept long paths. An error notification is shown.
  **パスが260文字を超えるファイルはごみ箱へ送れません。** 使っている Windows の API が長いパスを受け付けないためです。エラーは通知されます。
- **There is no settings screen.** Edit `ClipViewer.ini`.
  **設定画面はありません。** `ClipViewer.ini` を編集してください。
- **No warranty and no user support.** Issues may be read, but do not expect replies.
  **無保証・ユーザーサポートなしです。** Issue は読むかもしれませんが、返信は期待しないでください。

---

## For developers / 開発者向け仕様解説

This chapter is for people — and AIs — who read the source. It describes the current design and the reasons
for it. The history of changes is in [CHANGELOG.md](https://github.com/miyopeee/ClipViewer/blob/main/CHANGELOG.md),
and the detailed specification, implementation notes and a list of pitfalls are in
[docs/](https://github.com/miyopeee/ClipViewer/tree/main/docs) (Japanese).
ClipViewer has been developed and maintained through conversation with an AI (Claude). **The quickest way to
add features or fix bugs is to give the whole repository to a coding AI and ask it to read `docs/` first.**

この章はソースを読む人（と AI）のためのもので、今の設計とその理由を書きます。変更の経緯は
[CHANGELOG.md](https://github.com/miyopeee/ClipViewer/blob/main/CHANGELOG.md) に、詳しい仕様・実装の説明・地雷リストは
[docs/](https://github.com/miyopeee/ClipViewer/tree/main/docs) にあります。
ClipViewer は AI（Claude）との対話で開発・保守されてきました。**機能追加や修正は、リポジトリ一式をコーディング AI に渡して
「`docs/` を読んでから作業して」と頼むのが最短です。**

### Architecture / 構成

A single-window WPF application (.NET Framework 4.6, x64). `App.xaml.cs` passes the first command-line
argument to `MainWindow`, which holds almost all of the logic.

1. **Open** — a folder: list the image files and sort them naturally. An archive: list its entries
   (zip / cbz / epub / pdf without extracting; rar / lzh / 7z through 7-Zip).
2. **Decide the layout** — `SpreadStepSize` decides whether the current page is shown alone or paired with
   the next one (cover, last page, wide image, animation).
3. **Load** — from the cache, or decode: WPF/WIC for common formats, `ClipFileReader` for `.clip`,
   `PsdFileReader` for `.psd`, libwebp for animated WebP. When an image is scaled down, `ImageFilters`
   runs the filter pipeline. Neighboring pages are prefetched in the background.
4. **Show** — single page or spread, with zoom, pan, rotation and flip applied to the container.

ウィンドウ1枚の WPF アプリです（.NET Framework 4.6、x64）。`App.xaml.cs` がコマンドライン引数の1つ目を `MainWindow` に渡し、
処理のほとんどは `MainWindow` にあります。

1. **開く** — フォルダなら画像ファイルを列挙して自然順に並べる。アーカイブならエントリを列挙する
   （zip / cbz / epub / pdf は展開せずに、rar / lzh / 7z は 7-Zip で）
2. **配置を決める** — `SpreadStepSize` が、今のページを単独で出すか次のページと並べるかを決める（表紙・最終ページ・横長・アニメ）
3. **読み込む** — キャッシュから、または デコードする: 一般形式は WPF/WIC、`.clip` は `ClipFileReader`、`.psd` は `PsdFileReader`、
   アニメ WebP は libwebp。縮小表示なら `ImageFilters` がフィルタを掛ける。前後のページは裏で先読みする
4. **表示する** — 単ページか見開きで表示し、ズーム・移動・回転・反転は表示コンテナに掛ける

### Source map / ソースの地図

| File / ファイル | Role / 役割 |
| --- | --- |
| `AppInfo.cs` | Name, version and author: **the only place the version number is written**<br>名前・版数・名義。**版数を書く唯一の場所** |
| `App.xaml(.cs)` | Startup; passes the command-line argument to `MainWindow`<br>起動処理。コマンドライン引数を `MainWindow` に渡す |
| `MainWindow.xaml(.cs)` | Layout and almost all behavior: file list, navigation, layout decision, loading, cache, animation, archives, zoom, info panel, seek bar, input<br>画面構成とほぼすべての動作: ファイル一覧・ページ移動・配置判定・読み込み・キャッシュ・アニメ・アーカイブ・ズーム・情報表示・シークバー・入力 |
| `AppSettings.cs` | Settings model, one property per ini item<br>設定のモデル（ini の項目と1対1） |
| `IniFileManager.cs` | Reads and writes `ClipViewer.ini`; detects outside edits<br>`ClipViewer.ini` の読み書きと、外部での編集の検知 |
| `ImageFilters.cs` | Filter pipeline: Lanczos-3 downscaling and unsharp mask<br>フィルタ: Lanczos-3 縮小とアンシャープマスク |
| `ClipFileReader.cs` | Gets the preview PNG from the SQLite database inside `.clip`<br>`.clip` 内の SQLite データベースからプレビュー PNG を取り出す |
| `PsdFileReader.cs` | Reads the merged image of `.psd`<br>`.psd` の統合画像を読む |
| `EpubReader.cs` | Lists the images of an EPUB in reading order (does not decode images)<br>EPUB の画像を読み順に列挙する（画像のデコードはしない） |
| `PdfImageSource.cs` | Minimal PDF parser: lists the image of each page and extracts it on demand (JPEG as is, other formats to PNG)<br>最小限の PDF 解析: 各ページの画像を列挙し、必要なときに取り出す（JPEG はそのまま、それ以外は PNG へ） |
| `KeyBindingTable.cs` | List of key actions used to detect duplicate key assignments (add a line here when adding a key action)<br>キーの重複割り当てを調べるための操作一覧（キー操作を足したらここにも1行足す） |
| `ArchiveHistory.cs` | Reading positions in archives (`ClipViewer_history.txt`)<br>アーカイブの閲覧位置（`ClipViewer_history.txt`） |
| `NaturalSort.cs` | Natural sort, folder first and then file name<br>自然順ソート（フォルダ→ファイル名） |
| `LongPath.cs` | Adds `\\?\` to long paths<br>長いパスに `\\?\` を付ける |
| `Properties/AssemblyInfo.cs` | Assembly attributes, taken from `AppInfo`<br>アセンブリ属性（`AppInfo` から取る） |
| `App.config` | Long-path switches (copied to `ClipViewer.exe.config`)<br>長いパスのスイッチ（`ClipViewer.exe.config` になる） |
| `libs/` | libwebp DLLs, copied to the output at build time<br>libwebp の DLL（ビルド時に出力へコピー） |
| `Resources/` | Application icon<br>アプリのアイコン |
| `tools/make-release.ps1` | Builds the release zip<br>配布 zip を作る |
| `docs/` | Specification, implementation notes, pitfalls (Japanese)<br>仕様書・実装の説明・地雷リスト |

Text files are UTF-8. Some have a BOM and some do not, and most use LF while a few use CRLF:
**keep each file's current encoding and line endings when editing.** `LICENSE` uses CRLF, and `.ps1` files need a BOM.

テキストファイルは UTF-8 です。BOM の有無と改行（大半は LF、一部 CRLF）はファイルごとに異なるので、
**編集するときは各ファイルの今のエンコーディングと改行を保ってください。** `LICENSE` は CRLF、`.ps1` は BOM 付きです。

### Data formats / 保存形式

| File / ファイル | Location / 場所 | Contents / 内容 |
| --- | --- | --- |
| `ClipViewer.ini` | Next to the exe<br>exe と同じ場所 | Settings, in `[KeyBindings]` `[MouseBindings]` `[Filters]` `[Settings]` `[State]`<br>設定（`[KeyBindings]` `[MouseBindings]` `[Filters]` `[Settings]` `[State]`） |
| `ClipViewer_history.txt` | Next to the exe<br>exe と同じ場所 | One line per archive: `ticks <TAB> archive path <TAB> path inside the archive`, newest first<br>1行1アーカイブ: `ticks <TAB> アーカイブのパス <TAB> アーカイブ内のパス`。新しい順 |
| `%TEMP%\ClipViewer\<archive>_<id>\` | Temp folder<br>一時フォルダ | Extracted images. Deleted when you leave the archive; leftovers older than 24 hours are deleted at startup<br>展開した画像。アーカイブを離れるときに削除し、24時間より古い残骸は起動時に削除 |
| `%TEMP%\ClipViewer\startup.log` | Temp folder<br>一時フォルダ | Startup timings and load failures<br>起動の所要時間と読み込み失敗の記録 |
| `<name>_export.<ext>` | Next to the archive<br>アーカイブと同じ場所 | Image exported by Ctrl+E; moved to the Recycle Bin automatically<br>Ctrl+E で書き出した画像（自動でごみ箱へ） |

The ini has no format version. A missing item is added with its default value at startup, so an ini from an
older version keeps working. The version shown in the ini header comment is only informational.

ini に形式の版数はありません。足りない項目は起動時に既定値で追記されるので、古い版の ini もそのまま使えます。
ini 冒頭のコメントにある版数は表示用で、読み取りには使いません。

### Interfaces / 外部との接点

- **Command line**: `ClipViewer.exe <path to an image or archive>`. Only the first argument is used.
  Without an argument, a usage message is shown.
  **コマンドライン**: `ClipViewer.exe <画像またはアーカイブのパス>`。使うのは1つ目の引数だけです。引数が無ければ使い方を表示します。
- **External editor**: started as `ExternalEditor "<file path>"`. The exported file is cleaned up after the
  editor's process is found by name, because editors such as CSP hand the file to an already running
  instance and exit.
  **外部エディタ**: `ExternalEditor "<ファイルパス>"` として起動します。CSP のように、起動済みのインスタンスへファイルを渡して
  自分は終了するエディタがあるため、書き出したファイルの後始末はエディタのプロセスを名前で見つけてから行います。
- **Do not change after release**: the ini file name and its section and item names (users' settings depend
  on them), the name and line format of `ClipViewer_history.txt`, the `_loop` / `_loopN` file-name rule,
  the `_export` suffix (users recognize leftover files by it), and the command-line form.
  **公開後に変えてはいけないもの**: ini のファイル名とセクション名・項目名（ユーザーの設定がこれに依存する）、
  `ClipViewer_history.txt` の名前と行の形式、`_loop` / `_loopN` のファイル名規則、`_export` の接尾辞
  （ユーザーが取り残されたファイルを見分ける目印）、コマンドラインの形式。

### Design decisions / 設計上の判断

- **Decide early whether heavy work is needed.** Checks that pick the display path are made as cheaply and
  as early as possible: animated WebP is detected from 21 header bytes, so the first display already takes
  the right path. Checks that are expensive (GIF) run in the background and redraw when done.
  **重い処理が要るかどうかを先に決める。** 表示経路を分ける判定はできるだけ安く早く確定させます。アニメ WebP はヘッダ21バイトで判定し、
  初回表示から正しい経路に入ります。判定が重いもの（GIF）は裏で判定し、確定したら描き直します。
- **Extract archives lazily.** zip / cbz / epub / pdf list their entries and extract each image just before it is
  read, with a background sweep for the rest. The time to the first page does not depend on the archive size.
  **アーカイブは遅延展開する。** zip / cbz / epub / pdf はエントリを列挙するだけで表示を始め、画像は読む直前に1つずつ展開し、残りは裏で展開します。
  最初のページが出るまでの時間はアーカイブの大きさに左右されません。
- **Hold archives as loosely as possible.** An archive is opened with delete sharing, so it can be renamed,
  moved or deleted while open, but not rewritten while pages are still being read from it. When the background
  sweep finishes, the file is closed. If a page is needed again after that, the archive is reopened only for a
  moment, and only if its size and modified time are unchanged; otherwise the page is not extracted.
  **アーカイブはできるだけ緩く持つ。** 削除共有付きで開くので、開いている間も名前変更・移動・削除はできますが、
  ページを読み出している間の書き換えは許しません。裏の展開が終わったらファイルを閉じます。その後にページが要る時は、
  サイズと更新日時が開いた時と同じ場合に限って一瞬だけ開き直します。違っていれば取り出しません。
- **Background results are tied to the file list they were made for.** On reload or when switching folders,
  the file list is replaced with a new instance; background tasks compare references before writing back,
  so results for an old list never reach the new one.
  **裏の処理の結果は、それを作ったときのファイル一覧に結び付ける。** 再読み込みやフォルダ切り替えではファイル一覧を新しいインスタンスに
  差し替えます。裏の処理は書き戻す前に参照を比べるので、古い一覧の結果が新しい一覧に紛れ込みません。
- **Jumps keep the current pairing.** After a jump (seek bar, page skip, mode switch, reload), the spread is
  aligned with the pairing shown most recently, not with a fixed even/odd rule. The single cover option only
  affects the first page.
  **ジャンプは今の組み合わせを保つ。** ジャンプ（シークバー・ページスキップ・モード切り替え・再読み込み）の後は、決まった偶奇ではなく
  直前に表示していた組み合わせに合わせます。表紙の単独表示が作用するのは先頭ページだけです。
- **Tell temporary load failures from broken files.** Only format errors mark a page as broken; I/O errors,
  missing files during a switch and memory pressure are retried.
  **一時的な読み込み失敗と、壊れたファイルを区別する。** ページを壊れ扱いにするのは形式エラーだけで、入出力エラー・切り替え中の
  ファイル欠如・メモリ不足は再試行します。
- **Settings live in a text file.** No GUI to maintain; the ini is reloaded when the window is activated,
  so editing it needs no restart.
  **設定はテキストファイルに置く。** 保守する GUI が要りません。ウィンドウがアクティブになったときに ini を読み直すので、編集に再起動は要りません。

### Pitfalls / 落とし穴

Found by measurement during development. / 開発中に実測で分かったものです。

- **Long paths need two fixes.** The long-path switch in `App.config` opens only .NET's check; Win32
  `CreateFile` still rejects paths over 260 characters. Paths are given the `\\?\` prefix (`LongPath.Fix`),
  and still images are decoded from a `FileStream`, because `BitmapImage.UriSource` cannot take long paths.
  **長いパスは2か所を直す必要がある。** `App.config` のスイッチで開くのは .NET 側の確認だけで、Win32 の `CreateFile` は260文字を超える
  パスを拒否します。パスに `\\?\` を付け（`LongPath.Fix`）、静止画は `FileStream` からデコードします（`BitmapImage.UriSource` は長いパス不可）。
- **Do not put unlimited text in a wrapping `TextBlock`.** The huge metadata of AI-generated images froze the
  UI for tens of seconds; metadata is truncated before display.
  **折り返しのある `TextBlock` に無制限の文字列を渡さない。** AI 生成画像の巨大なメタデータで UI が数十秒固まりました。表示前に切り詰めています。
- **Changing `WindowState` fires `LocationChanged` / `SizeChanged`.** Save the values you are restoring
  before you change it, or they are overwritten by the default position.
  **`WindowState` を変えると `LocationChanged` / `SizeChanged` が発火する。** 復元する値は変える前に控えておかないと、既定位置で上書きされます。
- **F10 is the Windows menu key.** If it is not marked as handled, the window enters menu mode and ignores keys.
  **F10 は Windows のメニューキー。** 処理済みにしないとメニューモードに入り、キー入力を受け付けなくなります。
- **`Microsoft.VisualBasic.FileSystem.DeleteFile` can show a dialog even with `OnlyErrorDialogs`.**
  Background deletion uses `SHFileOperation` with `FOF_NOERRORUI` so that no modal dialog can appear.
  **`Microsoft.VisualBasic.FileSystem.DeleteFile` は `OnlyErrorDialogs` でもダイアログを出すことがある。**
  裏での削除は `SHFileOperation` に `FOF_NOERRORUI` を渡し、モーダルが出ないようにしています。
- **Do not rewrite source files with PowerShell `Get-Content` / `Set-Content`.** Windows PowerShell 5.1 reads
  UTF-8 without a BOM as the ANSI code page, and the garbled Japanese is written back into the file.
  **ソースを PowerShell の `Get-Content` / `Set-Content` で書き換えない。** Windows PowerShell 5.1 は BOM の無い UTF-8 を ANSI として読み、
  化けた日本語がそのままファイルに書き戻されます。
- **For UI automation, keys sent with `PostMessage` reach WPF, but mouse messages do not.**
  **UI の自動操作では、`PostMessage` で送ったキーは WPF に届くが、マウスのメッセージは届かない。**

---

## Building from source / ソースからのビルド

**Requirements**: Visual Studio 2022 (or its Build Tools) with the .NET Framework 4.6 targeting pack.

**必要なもの**: Visual Studio 2022（または Build Tools）と .NET Framework 4.6 の Targeting Pack。

**Not in the repository**: the NuGet packages (System.Data.SQLite 1.0.118.0). They are restored from
`packages.config`. The libwebp DLLs are in `libs/`.

**リポジトリに入っていないもの**: NuGet パッケージ（System.Data.SQLite 1.0.118.0）。`packages.config` から復元します。
libwebp の DLL は `libs/` に入っています。

1. Restore the packages: open `ClipViewer.sln` in Visual Studio (restored automatically) or run `nuget restore ClipViewer.sln`.
   パッケージを復元する: Visual Studio で `ClipViewer.sln` を開く（自動で復元）か、`nuget restore ClipViewer.sln` を実行する。
2. Build the Release configuration. The output is `bin\Release\` (x64).
   Release 構成でビルドする。出力は `bin\Release\`（x64）。
   ```
   msbuild ClipViewer.csproj /p:Configuration=Release
   ```
3. To make the release zip, run the script. It writes `release\ClipViewer_v<version>.zip` and stops if a check fails.
   配布 zip を作るときはスクリプトを実行する。`release\ClipViewer_v<版数>.zip` を作り、検査に失敗すれば止まる。
   ```
   powershell -NoProfile -ExecutionPolicy Bypass -File tools\make-release.ps1
   ```

To change the version, edit `Version` in `AppInfo.cs` only, then update the version notice at the top of this
README and add the new version at the top of `CHANGELOG.md`. The script checks that all three agree.

版数を変えるときは `AppInfo.cs` の `Version` だけを書き換え、この README 冒頭の版数の囲みと `CHANGELOG.md` の先頭に新しい版を書き足します。
3つが一致しているかはスクリプトが検査します。

---

## Credits / クレジット

| Role / 役割 | Name / 名前 |
| --- | --- |
| Planning, specification, testing / 企画・仕様・テスト | miyopeee |
| Implementation / 実装 | Claude (Anthropic), through conversation with miyopeee / Claude（Anthropic）、miyopeee との対話による |

Thanks to the System.Data.SQLite and libwebp projects.
System.Data.SQLite と libwebp の各プロジェクトに感謝します。

---

## License / ライセンス

[MIT License](LICENSE). The MIT License covers only ClipViewer's own source code.
The bundled third-party files keep their own licenses; the full notices are in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

[MIT License](LICENSE)。MIT License が及ぶのは ClipViewer 自身のソースコードだけです。
同梱しているサードパーティ製のファイルはそれぞれのライセンスに従います。表示の全文は [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) にあります。

### Bundled files / 同梱物

| Name / 名前 | Source / 出どころ | License / ライセンス |
| --- | --- | --- |
| System.Data.SQLite (`System.Data.SQLite.dll`, `SQLite.Interop.dll`) | https://system.data.sqlite.org/ | Public Domain |
| libwebp (`libwebp.dll`, `libwebpdemux.dll`, `libsharpyuv.dll`) | https://github.com/webmproject/libwebp | BSD 3-Clause |
