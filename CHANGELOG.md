# Changelog / 変更履歴

All notable changes to ClipViewer are recorded here, newest first.
Dates are the dates each version was completed. Published versions have a Git tag `v<version>`
and a GitHub Release; versions without a release are included in the next published one.

ClipViewer の主な変更を、新しい版から順に記録します。
日付は各版の完成日です。公開した版には Git タグ `v<版数>` と GitHub Release があります。
Release の無い版は、次に公開した版にまとめて含まれています。

---

## v0.8.28 — 2026-11-27

### Fixed / 修正

- When a spread was rotated by 90° / 270°, it was not fitted to the window (two tall pages stayed a thin strip).
  Rotated spreads are now fitted the same way as single pages.
  見開きを 90° / 270° 回転すると画面に合わせて拡大されていませんでした（縦長2枚が細い帯のままになっていた）。
  単ページと同じように画面に合わせるようにしました。
- While rotated by 90° / 270°, the "Fit (nn%)" zoom shown in the info panel and the 100% snap point of wheel zoom
  ignored the rotation fit. They now include it.
  90° / 270° 回転中、情報表示の「Fit (nn%)」の倍率とホイールズームの原寸100%の吸着点が、回転時の拡大を含んでいませんでした。含めるようにしました。

---

## v0.8.27 — 2026-11-26

### Changed / 変更

- Less file locking for zip / cbz / epub / pdf: while open they can be renamed, moved or deleted by other
  programs, and once all pages have been extracted in the background the file is closed, so it can also be
  overwritten. If a page is needed again after that, the archive is reopened briefly, but only if its size and
  modified time have not changed.
  zip / cbz / epub / pdf のロックを緩めました: 開いている間も他のアプリから名前変更・移動・削除ができ、
  裏で全ページの展開が終わるとファイルを閉じるので上書きもできます。その後にページが要る時は、
  サイズと更新日時が変わっていない場合に限って一瞬だけ開き直します。

### Fixed / 修正

- Up / Down (previous / next archive) did nothing if the open archive had been renamed, moved or deleted.
  They now go to the neighbours of the position where its old name was.
  開いているアーカイブが名前変更・移動・削除されていると、Up / Down（前後のアーカイブへ移動）が無反応になっていました。
  元の名前があった位置を基準に前後へ移動するようにしました。

---

## v0.8.26 — 2026-11-26

### Added / 追加

- Playback tags in animation file names: besides `_loop` / `_loopN`, `_once` (with the Loop play mode, play once
  and go to the next page), `_reve` / `_forw` (start in reverse / forward) and `_sN` (start at N% of normal
  speed, 29–350) can be added at the end of a file name, in any order and combined. A later tag of the same kind
  is ignored. Tags apply only at the start; on moving to another file, speed, direction and play mode go back to
  how they were before that file, and tags are never saved to the ini.
  アニメのファイル名の再生識別子を追加しました: `_loop` / `_loopN` に加えて、`_once`（再生モードがループのとき1回再生して次へ）、
  `_reve` / `_forw`（逆再生／順再生で始める）、`_sN`（等倍に対する N% の速度で始める、29〜350）を、ファイル名の末尾に順不同で組み合わせて付けられます。
  同じ種類が重なったら後ろを無視します。識別子が効くのは開始時だけで、別のファイルへ移ると速度・向き・再生モードは入る前の状態に戻ります。
  識別子の指定は ini に保存しません。

### Changed / 変更

- README / specification: noted that during the first loop of an animation the playback speed is limited by how
  fast the frames can be decoded (from the second loop on, the set speed applies).
  README・仕様書に、アニメの1周目は再生速度がフレームの展開速度に縛られること（2周目からは指定どおり）を明記しました。

---

## v0.8.25 — 2026-11-22

### Changed / 変更

- Default keys: animation controls are now on the numeric keypad (0 play/pause, 1 step forward, 2 step back,
  3 reverse, + fast, − slow, . play mode; previously F5–F8, with fast/slow/reverse unassigned). Opening the ini
  moves from F2 to F1, the info on/off toggle (was F1) is unassigned, and shifting the spread by one page moves
  from NumPad0 to the "\ _ ろ" key of a Japanese keyboard. Existing ini files keep their own assignments.
  既定のキーを変更しました: アニメ操作をテンキーへ（0 再生・一時停止、1 コマ送り、2 コマ戻し、3 逆再生、+ 加速、− スロー、. 再生モード。
  従来は F5〜F8 で、加速・スロー・逆再生は未割り当て）。ini を開くキーを F2 から F1 へ、情報表示の ON/OFF（従来 F1）は未割り当てに、
  見開きを1ページずらすキーを NumPad0 から日本語配列の「\ _ ろ」キーへ。既存の ini はその割り当てのまま使えます。

---

## v0.8.24 — 2026-11-22

### Added / 追加

- Changes saved to `ClipViewer.ini` apply immediately, even while ClipViewer stays in the background
  (previously they applied when you returned to the window).
  `ClipViewer.ini` を保存した瞬間に反映されるようにしました（ClipViewer が裏にあっても。従来はウィンドウに戻った時点）。
- When the same key is assigned to two actions, a warning is shown in the middle of the screen, at startup and
  whenever the ini is saved. The key for opening the ini (F2 by default) opens it from the warning. The warning
  disappears when the ini is saved without duplicates, or when you press any other key.
  同じキーが2つの操作に割り当てられていると、起動時と ini の保存時に画面中央へ警告を出します。ini を開くキー（既定 F2）で
  そのまま開けます。重複を直して保存するか、ほかのキーを押すと消えます。

---

## v0.8.23 — 2026-11-22

### Changed / 変更

- During reverse playback, step forward (F7) and step back (F8) follow the playback direction, so their roles are swapped.
  逆再生中は、コマ送り（F7）とコマ戻し（F8）が再生の向きに合わせて入れ替わるようにしました。
- The animation items in `ClipViewer.ini` now use common terms (play/pause, fast playback, slow playback, reverse
  playback, step forward, step back) and are listed in that order. Item names are unchanged.
  `ClipViewer.ini` のアニメ関連の説明を一般的な呼び方（再生・一時停止、加速再生、スロー再生、逆再生、コマ送り、コマ戻し）に揃え、
  その順に並べました。項目名は変わりません。

---

## v0.8.22 — 2026-11-22

### Added / 追加

- Animation speed control for animated GIF / WebP: up to ±250% (+250% = 3.5 times as fast, −250% = 1/3.5 as fast).
  Each key press changes the speed by 15% (`AnimSpeedStep`); holding the key changes it smoothly and reaches the
  limit in 1.5 seconds from normal speed (`AnimSpeedHoldTime`). Pressing the speed-up and speed-down keys together
  returns to normal speed. At high speeds, frames shorter than the screen refresh are skipped so the speed is kept.
  アニメ GIF / WebP の再生速度調整: ±250%（+250%＝3.5倍速、−250%＝1/3.5倍速）まで。1回押すごとに15%（`AnimSpeedStep`）、
  押し続けると滑らかに変わり、通常速度から1.5秒（`AnimSpeedHoldTime`）で端に届きます。加速と減速のキーの同時押しで通常速度に戻ります。
  高速時は画面の更新より短いフレームを飛ばして、指定の速さを保ちます。
- Reverse playback of animations (works together with the speed control).
  アニメの逆再生（再生速度の調整もそのまま効きます）。
- Keys `AnimSpeedUp`, `AnimSpeedDown` and `ToggleAnimReverse` (not assigned by default), and the setting
  `AnimSpeedRemember` (default `False`) to keep the speed and reverse playback after restarting.
  キー `AnimSpeedUp`・`AnimSpeedDown`・`ToggleAnimReverse`（既定は未割り当て）と、速度・逆再生を再起動後も引き継ぐ設定
  `AnimSpeedRemember`（既定 `False`）。

### Fixed / 修正

- The animation play mode was always back to "1 loop → next page" after restarting, even if you had switched it
  to "endless loop" with F5.
  F5 で「無限ループ」にしても、再起動すると必ず「1ループ→自動遷移」に戻っていました。

---

## v0.8.21 — 2026-11-22

### Added / 追加

- Image PDF (.pdf) support: PDFs made of one image per page (scanned books and the like) open like an archive.
  Pages follow the page order of the PDF. JPEG images are shown as they are; other image formats
  (uncompressed / Flate / LZW, black-and-white fax compression, CMYK, indexed colors) are converted to PNG.
  The binding direction written in the PDF is applied for that book only. Encrypted PDFs and JPEG 2000 / JBIG2
  images are not supported.
  画像 PDF（.pdf）に対応しました: 1ページ＝1画像で構成された PDF（スキャンした本など）をアーカイブと同じように開けます。
  ページは PDF のページ順で並びます。JPEG の画像はそのまま表示し、それ以外の形式（無圧縮 / Flate / LZW、白黒ファクス圧縮、
  CMYK、インデックスカラー）は PNG に変換します。PDF に書かれた綴じ方向はその本を開いている間だけ反映します。
  暗号化された PDF と、JPEG 2000 / JBIG2 形式の画像には対応していません。

### Fixed / 修正

- The binding direction specified by an EPUB was saved as your own setting when ClipViewer exited.
  It now applies only while that book is open, as intended.
  EPUB が指定した綴じ方向が、終了時に利用者自身の設定として保存されていました。意図どおり、その本を開いている間だけ反映するようにしました。

---

## v0.8.20 — 2026-11-22

### Added / 追加

- `SeekBarZonePercent` setting: the height of the area where the seek bar appears, as a percentage
  of the window height measured from the bottom (1–100, default 15).
  `SeekBarZonePercent` 設定: シークバーが現れる画面下端の領域の高さを、ウィンドウの高さに対する割合で指定できます（1〜100、既定 15）。

### Changed / 変更

- `ClipViewer.ini` is now divided into blocks by function, with a heading comment for each block.
  Setting names and values are unchanged; existing files are reformatted automatically on the next start.
  `ClipViewer.ini` を機能ごとのブロックに分け、それぞれに見出しのコメントを付けました。
  項目名と値は変わりません。既存のファイルは次回起動時に自動で整え直されます。

---

## v0.8.19 — 2026-11-22

### Changed / 変更

- The area at the bottom of the window where the seek bar appears is twice as tall (100 px, was 50 px).
  シークバーが現れる画面下端の領域の高さを倍（50px → 100px）にしました。

---

## v0.8.18 — 2026-11-19

### Added / 追加

- `tools/make-release.ps1` builds the release zip. It stops if the version numbers in `AppInfo.cs`,
  `README.md` and `CHANGELOG.md` disagree, or if the executable contains personal paths.
  配布 zip を作る `tools/make-release.ps1` を追加しました。`AppInfo.cs`・`README.md`・`CHANGELOG.md` の
  版数が食い違うときや、exe に個人のパスが残っているときは止まります。
- `CHANGELOG.md` (this file).
  `CHANGELOG.md`（このファイル）を追加しました。

### Changed / 変更

- The "first page single" option (F4) now affects only the first page. The pairing of later pages follows
  how you actually paged through, and jumps (seek bar, page skip, switching single/spread, reload) no longer
  re-pair the whole book.
  先頭単独表示（F4）が作用するのは先頭ページだけになりました。2ページ目以降の組み合わせは実際のページ送りの
  成り行きに従い、ジャンプ（シークバー・ページスキップ・単ページ/見開きの切り替え・再読み込み）で
  本全体の組み合わせが組み替えられることはなくなりました。
- Toggling F4 shows an ON/OFF notification, because pages other than the cover look the same either way.
  F4 を切り替えると ON/OFF を通知します（表紙以外では見た目が変わらないため）。
- Ctrl+S (save a copy) opens the dialog in the folder of the current image, or in the folder of the archive
  when the image is inside an archive.
  Ctrl+S（コピーを保存）のダイアログが、表示中の画像のフォルダ（アーカイブ内の画像ならアーカイブ本体のフォルダ）で
  開くようになりました。
- File properties: the company is now `miyopeee` and the copyright line includes the author name.
  ファイルのプロパティ: 会社名を `miyopeee` にし、著作権表示に名義を入れました。
- Release zip: the README is now `README_ClipViewer.md` and the license file is `LICENSE`.
  `THIRD-PARTY-NOTICES.md` now includes the full license text of libwebp.
  配布 zip: README を `README_ClipViewer.md`、ライセンスファイルを `LICENSE` にしました。
  `THIRD-PARTY-NOTICES.md` に libwebp のライセンス全文を載せました。
- The README is now in English and Japanese.
  README を英日併記にしました。

### Fixed / 修正

- In spread view, going back after shifting by one page (NumPad0) could return to the pairing from before
  the shift and skip pages.
  見開きで単ページ送り（NumPad0）をした後に前へ戻ると、ずらす前の組み合わせへ戻ってページを飛ばす可能性がありました。

---

## v0.8.17 — 2026-11-05

### Added / 追加

- Opens image-only manga EPUB files (`.epub`) the same way as zip/cbz. Pages follow the reading order
  written in the EPUB, and the binding direction (right/left) follows the EPUB for that book only
  (your saved setting is not changed). EPUBs with complex layouts are not supported; use an EPUB reader for those.
  画像だけで構成された漫画 EPUB（`.epub`）を zip/cbz と同じように開けるようになりました。ページは EPUB に
  記された読み順に並び、綴じ方向（右/左）もその本を開いている間だけ EPUB の指定に合わせます
  （保存された設定は変えません）。複雑な段組みの EPUB は対象外です（EPUB リーダーをお使いください）。

### Changed / 変更

- Images exported for editing from an archive (Ctrl+E) are named `<name>_export.<ext>` instead of
  `_export_<name>`, so they no longer sort to the top of the folder.
  アーカイブ内の画像を編集用に書き出すときのファイル名（Ctrl+E）を `_export_<名前>` から
  `<名前>_export.<拡張子>` に変え、フォルダの先頭に並ばないようにしました。

---

## v0.8.16 — 2026-09-03

### Fixed / 修正

- A page that failed to load once (for example while switching archives or under heavy load) stayed black
  until you reloaded. Temporary failures are now retried; only files that are really broken are skipped.
  一度読み込みに失敗したページ（アーカイブの切り替え中や高負荷時など）が、再読み込みするまで真っ黒のままでした。
  一時的な失敗は再試行し、本当に壊れているファイルだけを飛ばすようにしました。
- If a page still cannot be loaded, a notification is shown instead of a silent black page.
  それでも読み込めないときは、黙って黒く表示せずに通知を出すようにしました。

---

## v0.8.15 — 2026-08-21

### Added / 追加

- Ctrl+E on an image inside an archive first exports the image next to the archive and then passes it to
  the editor, so your edits are no longer saved into a temporary folder and lost. The exported file is moved
  to the Recycle Bin after `ExportCleanupDelay` seconds (default 60; 0 = at once; -1 = keep it),
  unless it was changed after export.
  アーカイブ内の画像で Ctrl+E を押すと、アーカイブと同じ場所へ画像を書き出してからエディタに渡すようにしました。
  編集結果が一時フォルダに保存されて失われることがなくなります。書き出したファイルは `ExportCleanupDelay` 秒後
  （既定60、0=すぐ、-1=残す）にごみ箱へ送ります。書き出し後に変更されたファイルは送りません。

---

## v0.8.14 — 2026-08-20

### Changed / 変更

- Detailed info shows the full path of an image inside an archive as the archive path plus the path inside
  the archive, instead of the temporary extraction folder.
  詳細情報表示で、アーカイブ内の画像のフルパスを、一時展開先ではなく「アーカイブのパス」と「アーカイブ内のパス」の
  2行で表示するようにしました。

---

## v0.8.13 — 2026-08-18

### Added / 追加

- Drag and drop an image or archive onto the window to open it.
  画像やアーカイブをウィンドウへドラッグ&ドロップすると、その場で開くようになりました。
- The monitor in use at exit is remembered and used at the next start (`[State] LastScreen`).
  Full screen (Enter) now uses the monitor the window is on.
  終了時に表示していたモニタを記憶し、次の起動で使うようにしました（`[State] LastScreen`）。
  全画面化（Enter）も、ウィンドウが今あるモニタで行います。

### Changed / 変更

- Seek bar: the read part is 70% opaque (was 85%).
  シークバー: 既読部分の不透明度を 85% から 70% にしました。

### Fixed / 修正

- The saved window position and size were not restored correctly (most visible on a secondary monitor).
  保存したウィンドウの位置と大きさが正しく復元されていませんでした（サブモニタで顕著）。
- A window restored outside every monitor (after the monitor setup changed) is moved back on screen.
  モニタ構成が変わり、どのモニタにも映らない位置にウィンドウが復元された場合は、画面内へ戻すようにしました。

---

## v0.8.12 — 2026-07-28

### Changed / 変更

- Dragging (panning) a zoomed image is limited so the image cannot be moved off screen.
  拡大した画像のドラッグ移動（パン）を、画像が画面外へ飛んでいかない範囲に制限しました。

---

## v0.8.11 — 2026-07-27

### Changed / 変更

- Seek bar: the unread part is tinted a slightly orange red (`#FF3300`).
  シークバー: 未読部分の色を少しオレンジ寄りの赤（`#FF3300`）にしました。

---

## v0.8.10 — 2026-07-27

### Changed / 変更

- Seek bar: the unread part has a faint red background (15% opacity), so the bar is visible on black images.
  シークバー: 未読部分に薄い赤（不透明度15%）の下地を付け、黒い画像の上でもバーが見えるようにしました。
- The default key for the sharpen filter changed from F11 to F10. An existing `ClipViewer.ini` keeps its own setting.
  シャープ化フィルタの既定キーを F11 から F10 に変えました。既存の `ClipViewer.ini` は、その中の設定がそのまま使われます。

---

## v0.8.9 — 2026-07-27

### Added / 追加

- Reload key (default `R`): rescans the folder and discards cached images, so files added, deleted or edited
  outside ClipViewer appear without restarting. The current page is kept.
  再読み込みキー（既定 `R`）: フォルダを読み直して画像キャッシュを捨て、外部で追加・削除・編集したファイルを
  再起動せずに反映します。表示中のページは維持します。

### Changed / 変更

- Updated icon.
  アイコンを更新しました。

---

## v0.8.8 — 2026-07-23

### Added / 追加

- When the info display is on, animated images show the frame number and the play mode, and "paused" while paused.
  情報表示がオンのとき、アニメ画像ではフレーム番号と再生モードを、一時停止中はその旨も表示します。
- Animations whose file name ends with `_loopN` (N is a number) play N loops and then go to the next page.
  ファイル名の末尾が `_loopN`（N は数字）のアニメは、N 回再生したあと次のページへ進みます。

### Changed / 変更

- The loop-lock rule applies only when the file name ends with `_loop` (previously, any name containing "loop").
  ループ固定の対象を、ファイル名の末尾が `_loop` のものだけにしました（従来は名前に loop を含めば対象）。

### Fixed / 修正

- In windowed mode, the seek bar appeared only when the cursor was below the bar.
  ウィンドウモードで、カーソルをバーより下に置かないとシークバーが出ませんでした。

---

## v0.8.7 — 2026-07-19

### Added / 追加

- Application icon.
  アプリのアイコンを付けました。

### Changed / 変更

- New seek bar design: vivid yellow with a thin black outline, a larger thumb, and a page number label with a shadow.
  シークバーの意匠を変更しました: 鮮やかな黄色に黒の細い縁取り、大きめのつまみ、影付きのページ番号。

---

## v0.8.6 — 2026-07-18

### Added / 追加

- Edits to `ClipViewer.ini` made while ClipViewer is running are applied when you return to the window (no restart).
  起動中に `ClipViewer.ini` を編集すると、ClipViewer のウィンドウに戻った時点で反映されます（再起動不要）。

### Fixed / 修正

- Images whose full path is longer than 260 characters were shown black.
  フルパスが260文字を超える画像が真っ黒に表示されていました。
- Editing the ini while ClipViewer was running and then closing it could overwrite your edits.
  起動中に ini を編集してから ClipViewer を閉じると、編集内容が上書きされる可能性がありました。

---

## v0.8.5 — 2026-07-17

### Added / 追加

- Animations whose file name contains "loop" keep looping regardless of the play mode. Paging waits until
  the current loop ends (press again to go at once).
  ファイル名に loop を含むアニメは、再生モードに関係なくループ再生します。ページ送りは今のループの終わりまで待ちます
  （もう一度押すとすぐ進みます）。
- The info display shows the current animation frame and the rotation/flip state.
  情報表示に、アニメの再生中のフレームと、回転・反転の状態を表示します。

### Changed / 変更

- The default animation play mode is AutoAdvance (go to the next page after playing).
  アニメの既定の再生モードを AutoAdvance（再生後に次のページへ進む）にしました。
- Filter toggles (F9/F11) respond at once; the image is rebuilt in the background.
  フィルタの切り替え（F9/F11）をすぐ反応させ、画像は裏で作り直すようにしました。
- Mode toggles are saved to the ini as soon as you switch them, not only at exit.
  各種モードの切り替えを、終了時だけでなく切り替えた時点で ini に保存するようにしました。

### Fixed / 修正

- Opening a folder that contains a file whose full path is longer than 260 characters crashed ClipViewer.
  `ClipViewer.exe.config` is now part of the release and is required.
  フルパスが260文字を超えるファイルを含むフォルダを開くと異常終了していました。
  配布物に `ClipViewer.exe.config` が加わり、これが必要です。

---

## v0.8.4 — 2026-07-13

### Changed / 変更

- zip/cbz archives start showing at once; images are extracted when needed and in the background,
  instead of extracting everything first.
  zip/cbz はすぐに表示を始めるようにしました。すべてを展開してから表示するのではなく、必要な画像から裏で展開します。
- Temporary folders left behind by a forced exit are removed at startup.
  強制終了で残った一時フォルダを、起動時に片付けるようにしました。

---

## v0.8.3 — 2026-07-12

### Added / 追加

- `KeepZoomOnNavigate` setting: keep the zoom level when changing pages.
  `KeepZoomOnNavigate` 設定: ページを移動してもズーム倍率を保ちます。

### Changed / 変更

- Rotation and flip are kept when changing pages.
  回転・反転を、ページを移動しても保つようにしました。
- Images rotated by 90° or 270° are fitted to the screen using their rotated size.
  90°・270° 回転した画像を、回転後の大きさで画面にフィットさせるようにしました。

---

## v0.8.2 — 2026-07-12

### Changed / 変更

- Large animated WebP/GIF files start playing as soon as the first frame is decoded, instead of freezing
  until every frame is ready.
  大きなアニメ WebP/GIF を、全フレームのデコードを待って固まることなく、最初のフレームができた時点で再生し始めるようにしました。
- Animated WebP starts faster in spread view and inside archives.
  見開き表示やアーカイブ内でのアニメ WebP の再生開始を速くしました。

---

## v0.8.1 — 2026-07-11

### Fixed / 修正

- In archives with several folders, pages from different folders were interleaved (A/01, B/01, A/02, ...).
  Pages are now sorted by folder first, then by file name.
  複数のフォルダを含むアーカイブで、別フォルダのページが交互に並んでいました（A/01, B/01, A/02, ...）。
  フォルダ順、次にファイル名順で並べるようにしました。

---

## v0.8.0 — 2026-07-09

First public release.
最初の公開版です。

### Added / 追加

- Seek bar: move the mouse to the bottom edge to show a reading-progress bar; click or drag to jump to a page.
  シークバー: 画面下端にマウスを寄せると読了バーが現れ、クリックやドラッグで任意のページへ移動できます。
- The reading position in an archive is remembered and restored when you open it again.
  アーカイブの閲覧位置を記憶し、次に開いたときにそこから再開します。
- Main features at the first release: direct display of `.clip` / `.psd`; jpg / png / gif / webp / avif;
  animated GIF and WebP; spread view with right or left binding, a single cover page and automatic single pages
  for wide images; archives (zip / cbz / rar / lzh / 7z); moire reduction and sharpen filters; zoom, rotation
  and flip; choosing the monitor; opening the current file in an external editor (Ctrl+E); all settings in
  `ClipViewer.ini`, including several keys per action and mouse button bindings.
  最初の公開時点の主な機能: `.clip` / `.psd` の直接表示、jpg / png / gif / webp / avif、アニメ GIF・WebP、
  右綴じ/左綴じの見開き表示（表紙の単独表示・横長画像の自動単ページ化）、アーカイブ（zip / cbz / rar / lzh / 7z）、
  モアレ軽減とシャープ化のフィルタ、ズーム・回転・反転、表示モニタの指定、表示中のファイルを外部エディタで開く（Ctrl+E）、
  `ClipViewer.ini` による設定（1つの操作に複数キー、マウスボタンへの割り当てを含む）。

---

## Before v0.8.0 / v0.8.0 より前

Versions v0.1 to v0.7.0 were developed privately and were not released.
v0.1〜v0.7.0 は非公開で開発しており、公開していません。
