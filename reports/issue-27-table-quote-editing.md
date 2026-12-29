# TASK-013：表のセルと引用本文の直接編集

[Issue #27](https://github.com/ssaattww/AsciiBlazor/issues/27) / [PR #28](https://github.com/ssaattww/AsciiBlazor/pull/28) / [直接編集の仕様](../docs/specification.md#文書内で直接編集する)

「表示 → 文書を直接編集」で、表の通常セルと文書内の引用段落を選んで書き換える。表の同じ行に「Same」が三つ並んでいても、中央を選ぶと中央の文字だけが変わる。Esc は選択中の一箇所を戻す。

## 実装と範囲

表は原文のセル区切り、Asciidoctor が解析したセルの順番・原文行、実際に表示する文字の三つを照合する。保存では編集前の位置を使って対象セルの文字だけを置き換える。見出し・段落と同様に、書き換えた原文は再解析し、同じ種類の箇所に入力した文字が残ることを確認する。

引用は、自文書の引用ブロック内に直接書かれた一行の段落が対象。出典の編集にはソース表示を使い、外部コードの引用には既存の読み取り処理を使う。

## 検証

クラウド Linux、実装版 [cbc40a0](https://github.com/ssaattww/AsciiBlazor/commit/cbc40a0a3995127c496eadb570e0a3491c570baf)。

| 操作 | 確認した結果 |
| --- | --- |
| Chromium の隔離フレーム内でセルと引用段落をそれぞれポインターで選び、キー入力 | セルの「New cell」と引用の「New quote」を別々の編集として取得。引用を再度編集して Esc を押すと、セルだけが変更として残った |
| 表の見出し・本文に同じ文字がある文書を変換し、同一行の二セルと引用本文を書き換えて再解析 | 行・セルの順番・本文が一致。結合、装飾、複数行、include 記法を含む表はソース編集対象となった |
| .NET 共有テストで隣接セルに異なる長さの文章を逆順で入力し、引用本文と合わせて原文に反映 | 期待したソースと全文一致。BOM、混在改行、区切り、空白、第三のセルを保持。セルの区切り追加・引用の include 記法を拒否 |
| 既存機能の回帰 | DocumentImageChecks、DocumentQuoteChecks、QuoteHostChecks、およびブラウザの直接編集・ファイル表示・画像・引用の4検証文書が成功 |

### Windows 実アプリ

対象版 [698c704efc3c8034288d29cfbcce693381aef929](https://github.com/ssaattww/AsciiBlazor/commit/698c704efc3c8034288d29cfbcce693381aef929)、ツリー `f8214d13108581856000d8f0e3e08c1a29c1488d`。通常レビューと独立レビューは必須指摘0件。[Windows CI 52532542596](https://github.com/ssaattww/AsciiBlazor/actions/runs/52532542596) の [ジョブ 162529444280](https://github.com/ssaattww/AsciiBlazor/actions/runs/52532542596/job/162529444280) は全ステップ成功した。

[Verify-FilePicker.ps1](../tests/Verify-FilePicker.ps1) で公開用の架空文書をネイティブファイル選択画面から開き、表のセルと引用本文の位置をクリックして入力した。

| 操作 | 確認結果 |
| --- | --- |
| 左のセルを編集して Esc、中央セルを編集 | 左のセルは元の値に戻り、中央セルに変更が残った |
| 引用本文を編集して Esc、再編集 | 最初の入力を取り消し、更新後の引用本文が残った |
| 第三のセルに装飾記法を入力して保存 | 入力内容の修正を案内し、元ファイルは変更せず、直接編集中の画面を保持。対象セルの Esc で正常に保存できた |
| 保存、ファイル選択による再読込 | BOM、CRLF/LF、セル区切り、前後空白、引用属性と区切り行を含む全バイトが期待値と一致。再読込時の表のセルは順に「Same」「Updated cell」「Same」。引用本文「Updated quote」と著者「— Author」を表示 |
| 既存機能 | 見出し・繰り返す段落、未保存時の終了と取消、ソース切替、保存競合と文書を開く操作の取消を確認。共有テスト3組、Edge の4検証用文書と実アプリが出力した export.html の確認も成功 |

[Windows ビルド成果物](https://github.com/ssaattww/AsciiBlazor/actions/runs/52532542596/artifacts/18148683340) / [実画面・HTML 出力の検証証拠](https://github.com/ssaattww/AsciiBlazor/actions/runs/52532542596/artifacts/18148768005)（`document-table-quote-edit.png`、証拠アーカイブ SHA-256 `4af1ea6ee33cb89c40a1b35dbf771e969b0daead82d0f5a3b5ccf09dd29ac7d6`）。

### Windows 試験の修正経緯

製品コードはクラウドで検証した版から変更せず、Windows の試験で利用する表示要素の認識を2点修正した。

| 旧版の CI | 確認した原因と修正 |
| --- | --- |
| [52530037387](https://github.com/ssaattww/AsciiBlazor/actions/runs/52530037387)、[52530547285](https://github.com/ssaattww/AsciiBlazor/actions/runs/52530547285) | 保存ファイルのバイト一致後に再読込した実画面で、表の3セルと引用本文・著者は表示済みだった。表のセルが UIA の DataItem として公開される一方、旧試験は Text のみを調べていた。修正版は一つの表内のセルを順序・件数・値で照合する。 |
| [52531562084](https://github.com/ssaattww/AsciiBlazor/actions/runs/52531562084) | 最初のファイル選択画面でファイル名欄の識別に失敗した。UIA のクラスが ComboBox で、旧試験は ComboBoxEx32 に限定していた。ファイル名の識別子1148と Edit のクラス、所有者・可視性を確認する条件を維持したうえで、コンボボックス2形状を検索するよう修正した。最終成功版の CI は ComboBoxEx32 を経由した。修正後の ComboBox 経由の実操作は未確認。 |

## 未検証・後続

- Windows OS の実際の日本語 IME を利用した変換入力（既存の模擬 IME 試験とは別）。
- FA780 での手操作、実利用者の非公開リポジトリを使った確認。
- 対応範囲外の記法はソース表示で編集できる。続く TASK-014（フォルダ内の文書・画像一覧）は別作業で扱う。
