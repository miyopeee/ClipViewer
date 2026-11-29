# Third-Party Notices / サードパーティ通知

The ClipViewer release zip bundles the following third-party components.
The license of ClipViewer itself (MIT, see `LICENSE`) does not apply to them.

ClipViewer の配布 zip には、以下のサードパーティ製コンポーネントが同梱されています。
ClipViewer 本体のライセンス（MIT、`LICENSE` を参照）はこれらには及びません。

---

## System.Data.SQLite

| Item / 項目 | Details / 内容 |
| --- | --- |
| Files / ファイル | `System.Data.SQLite.dll`, `x64\SQLite.Interop.dll`, `x86\SQLite.Interop.dll` |
| Version / 版数 | 1.0.118.0 (NuGet: `Stub.System.Data.SQLite.Core.NetFramework`) |
| Source / 出どころ | https://system.data.sqlite.org/ |
| License / ライセンス | Public Domain / パブリックドメイン |
| Purpose / 用途 | Reads the preview image stored in the SQLite database inside `.clip` files. / `.clip` ファイル内の SQLite データベースからプレビュー画像を読み出す |

---

## libwebp

| Item / 項目 | Details / 内容 |
| --- | --- |
| Files / ファイル | `libwebp.dll`, `libwebpdemux.dll`, `libsharpyuv.dll` |
| Version / 版数 | Not recorded in the DLLs / DLL に版数情報なし |
| Source / 出どころ | https://developers.google.com/speed/webp (https://github.com/webmproject/libwebp) |
| License / ライセンス | BSD 3-Clause License |
| Purpose / 用途 | Decodes animated WebP. / アニメーション WebP のデコード |

The BSD 3-Clause License requires binary redistributions to reproduce the notice below.
It is copied verbatim from libwebp's `COPYING`.

BSD 3-Clause License は、バイナリで再配布する際に以下の表示を同梱文書に載せることを求めています。
以下は libwebp の `COPYING` の原文そのままです。

```text
Copyright (c) 2010, Google Inc. All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are
met:

  * Redistributions of source code must retain the above copyright
    notice, this list of conditions and the following disclaimer.

  * Redistributions in binary form must reproduce the above copyright
    notice, this list of conditions and the following disclaimer in
    the documentation and/or other materials provided with the
    distribution.

  * Neither the name of Google nor the names of its contributors may
    be used to endorse or promote products derived from this software
    without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
"AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR
A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT
HOLDER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT
LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY
THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```
