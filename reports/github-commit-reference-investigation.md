# GitHubのPRコミット固定参照の調査

## 目的

AsciiBlazor が設計文書から Squash マージ前の PR コミットを参照する場合、マージと元ブランチの削除後も元のファイルを取得できるか確認する。

## 結果（2026-12-29）

GitHub API を使用し、PR の head SHA でファイルを取得した。マージコミット SHA と同じファイルも取得し、ファイルを識別する blob SHA を照合した。

| PR | マージ日 | 元の head SHA | 確認したファイル | 結果 |
| --- | --- | --- | --- | --- |
| [CPython #1](https://github.com/python/cpython/pull/1) | 2017-02-10 | [02a87ce98d14f4d9d6e72ade7b4146201657bb33](https://github.com/python/cpython/commit/02a87ce98d14f4d9d6e72ade7b4146201657bb33) | [Doc/tools/extensions/pyspecific.py](https://github.com/python/cpython/blob/02a87ce98d14f4d9d6e72ade7b4146201657bb33/Doc/tools/extensions/pyspecific.py) | 取得成功・blob 一致 |
| [CPython #9](https://github.com/python/cpython/pull/9) | 2017-02-11 | [d9c09b533707a4194781c39aac1fdf2796a3d5ac](https://github.com/python/cpython/commit/d9c09b533707a4194781c39aac1fdf2796a3d5ac) | [Doc/conf.py](https://github.com/python/cpython/blob/d9c09b533707a4194781c39aac1fdf2796a3d5ac/Doc/conf.py) | 取得成功・blob 一致 |
| [CPython #12](https://github.com/python/cpython/pull/12) | 2017-02-12 | [1739bb7f44a9c995d90b808da5d82f388bb5e2a7](https://github.com/python/cpython/commit/1739bb7f44a9c995d90b808da5d82f388bb5e2a7) | [Objects/call.c](https://github.com/python/cpython/blob/1739bb7f44a9c995d90b808da5d82f388bb5e2a7/Objects/call.c) | 取得成功・blob 一致 |

#1 は元ブランチの検索結果が空、#9・#12 は PR の元リポジトリ情報が null。
#1 の元の3コミットはマージ後の1コミットと分岐しており、元の SHA での取得を確認した。#9 の元2コミットもマージコミットの祖先に含まれていない。

## 仕様判断

GitHub は PR 専用の読み取り参照を保持する。[公式ドキュメント](https://docs.github.com/ja/pull-requests/how-tos/review-pull-requests/checking-out-pull-requests-locally) は、元の fork が削除されても PR の参照から変更を取得できる手順を示す。[GitHub の技術ブログ](https://github.blog/engineering/architecture-optimization/scaling-gits-garbage-collection/) も通常は到達不能データを削除しない方針を説明する。
初版では SHA 固定とし、Squash マージ・ブランチ削除を理由に引用コードを重複保存する仕組みを追加しない。
認証の失効、リポジトリや PR データの明示的な消去などは通常のマージと区別し、取得失敗を表示する。
