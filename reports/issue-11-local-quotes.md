# ローカルコード引用（Issue #11）

Windows の「文書を開く」で、次の文書を順番に開く。各文書は隣の `src/Example.cs` を参照する。

| 文書 | 画面で確認する結果 |
| --- | --- |
| [最初の文書](../tests/fixtures/quotes/a/docs/sample.adoc) | 12～25行、example タグ、first と second のタグを別々のコードブロックに表示する。範囲外の行とタグのマーカーは混ざらない。 |
| [別の場所の同名文書](../tests/fixtures/quotes/b/docs/sample.adoc) | 同名の `Example.cs` を新しい文書の場所から読み、2件目の文言に切り替わる。 |
| [取得できない引用](../tests/fixtures/quotes/a/docs/errors.adoc) | 該当箇所にファイル名と、見つからないファイル・行の範囲外・未知のタグの各理由を表示する。 |

## 検証

- Linux / .NET SDK 10.0.401：引用の15ケース＋ドライブ直下の子とルートの境界2ケースが期待する文字列と一致。既存の画像5点の内容と取得できない6件の案内も一致。
- 同梱の Asciidoctor.js 4.4.0 と jsdom 26.1.0 で、引用・既存の文書表示の両 fixture が PASS。文書属性や条件分岐は Asciidoctor.js が解決する。引用本文に含まれる改行、比較演算子、区切り線、別の include 記法はコードの文字として表示される。
- Linux の Razor コンパイル用ホスト（MAUI の型をスタブ化）で警告・エラー 0件。
- Windows実アプリの検証は [Windows CI](../.github/workflows/windows-ci.yml) で実施する。上の3文書を実際のファイル選択画面から開き、UI Automation で表示結果を照合する。Edge では指定したコードが各ブロックの本文と完全に一致することを確認する。上記の Linux 検証と Windows 実行結果は区別する。

- 修正前のコミット `218c47c8`：[Windows CI 52486999376](https://github.com/ssaattww/AsciiBlazor/actions/runs/52486999376) で Windows 実アプリ、Edge、C# 検証、ビルドおよび成果物保存のすべてが成功した。
- レビュー後に、ドライブ直下の文書フォルダから隣の src を参照できるようにし、同じフォルダのドット名ファイルも対象とした。修正後の Windows 確認は同じ CI で再実施する。
