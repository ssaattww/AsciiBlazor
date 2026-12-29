# TASK-012：見出し・段落の直接編集

[Issue #25](https://github.com/ssaattww/AsciiBlazor/issues/25) / [PR #26](https://github.com/ssaattww/AsciiBlazor/pull/26) / [操作方法](../docs/specification.md#文書内で直接編集する)

## 利用者から見える変更

| 変更前 | 変更後 |
| --- | --- |
| ソース表示で文書を編集 | 「表示 → 文書を直接編集」で文書タイトル・節見出し・一行の段落をその場で書き換える |
| ソースの変更をプレビューに反映 | 直接編集した文章を標準 AsciiDoc に反映し、ソース表示とプレビューを切り替える |
| 文書全体の変更をソース上で管理 | 同じ文章が複数あっても対象の行だけを更新。Esc で入力中の行を元に戻せる |

本文・ソース・HTML 出力は同じ AsciiDoc 文書を扱う。未編集部分の記法・BOM・改行を維持し、明示保存でディスク上の原文を更新する。表・引用等の直接編集の拡張は TASK-013 で扱う。

## 最終検証

対象コミット [6586586e927d13760609bdcf76c408285a6da2e6](https://github.com/ssaattww/AsciiBlazor/commit/6586586e927d13760609bdcf76c408285a6da2e6)、実装ツリー `23829a55b7d7e69a0717d84408db100e92bc1d63`。通常レビュー・独立レビューともに必須指摘0件。Windows の [CI 52525103109](https://github.com/ssaattww/AsciiBlazor/actions/runs/52525103109) は [ジョブ 162504074972](https://github.com/ssaattww/AsciiBlazor/actions/runs/52525103109/job/162504074972) の全ステップ成功。

### Windows 実アプリ

公開用の架空文書をネイティブファイル選択画面から開き、画面内の見出し・段落をクリックして入力した。

| 操作 | 確認結果 |
| --- | --- |
| 見出しと繰り返す段落の直接編集 | 文書の見た目のまま対象行だけを編集 |
| 未保存でのウィンドウ終了・終了取消 | 変更の確認を表示し、取消後も編集を継続 |
| Esc で一行を取り消す | 対象行だけを直接編集開始時の文面へ戻した |
| ソース切替、保存、文書の再読込 | 変更後の AsciiDoc と、保存ファイル全体のバイト列が期待値に一致 |
| 外部から元文書を変更してから保存、別文書を開く操作の取消 | 元文書の外部変更を保護し、画面に編集中の内容を保持して編集を再開 |
| 従来のソース編集・引用・画像・HTML 保存 | ソース編集で BOM と CRLF 等の保持を確認。別プロセスの Edge で直接編集を含む検証用文書4件と、実アプリが保存した export.html を確認 |

[Windows ビルド成果物](https://github.com/ssaattww/AsciiBlazor/actions/runs/52525103109/artifacts/18145079933) / [実画面と HTML の検証証拠](https://github.com/ssaattww/AsciiBlazor/actions/runs/52525103109/artifacts/18145768559)（`document-direct-edit.png`、証拠アーカイブ SHA-256 `d4c57e58dc3201856b5e78274e743cb7172787bbdfaf172b8fc92317d11cc1ea`）。

### クラウド Linux とブラウザの確認

| 内容 | 確認結果 |
| --- | --- |
| .NET 共有テスト | DocumentImageChecks、DocumentQuoteChecks（10群）、QuoteHostChecks の3組成功 |
| 直接編集の対応付けと保存用ソース | 同文の段落を別々の行に対応付け、先頭コメント後の文書タイトルと和文括弧を保持。書き換えた行以外の原文・BOM・混在する CRLF/LF が一致 |
| 実ブラウザ入力 | Chromium で実ポインター・キー入力。編集結果を採取する間は入力を止め、採取後は再開。Esc で一行だけ取り消し、通常のプレビュー・画像・引用の回帰試験4件も成功（独立検証で2巡） |
| 補助面の漢字・数字 | C# は旧版で「𠮷田」を拒否する例外を再現。文字種判定を Unicode コードポイント単位に改め、修正版で保存用ソースに反映した。Chromium の実入力でも「𠮷」を入力、採取、再変換して同じ行に反映できた |
| 日本語入力の変換中操作 | 模擬 IME イベントで Enter・Esc を押しても変換中の文字とフォーカスを保持し、確定した「𠮷田」を取得して再変換できた |
| 誤入力と原文の保護 | 不正なサロゲート、先頭の結合文字、絵文字、改行、記法への変化、対象外の行は原文に反映する前に検出 |

途中の旧版 [85482eb](https://github.com/ssaattww/AsciiBlazor/commit/85482eb1d071c2ea61b64d8d8cf2ba9f688bd530) でも [Windows CI 52523831623](https://github.com/ssaattww/AsciiBlazor/actions/runs/52523831623) が全成功した。独立レビューで補助面の漢字に関する不一致を発見し、修正後の実装版を上記の最終 CI で再検証した。

## 未検証・後続

- Windows OS の日本語 IME を利用した実入力（模擬 IME 試験との区別）。
- FA780 での手操作および実利用者の非公開リポジトリを使った確認。
- 表・引用等を文書内で直接編集する機能は TASK-013、初版のメニュー整理は [Issue #22](https://github.com/ssaattww/AsciiBlazor/issues/22) で扱う。
