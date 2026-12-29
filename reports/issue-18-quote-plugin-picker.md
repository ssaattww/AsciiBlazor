# TASK-009 引用元選択とプラグイン登録口

[Issue #18](https://github.com/ssaattww/AsciiBlazor/issues/18) / [PR #19](https://github.com/ssaattww/AsciiBlazor/pull/19) / [利用手順](../docs/specification.md#github-固定参照)

| 環境・経路 | 確認した内容 |
| --- | --- |
| クラウド Linux / .NET 10.0.401 / DocumentQuoteChecks | 公開・認証付き取得、別の引用元、未登録時の案内、UTF-8 と容量制限、固定後のタグ・行範囲の再読込を確認。模擬 GitHub API で一覧の2ページ目、スラッシュ入りブランチ名、タグ、サブフォルダを確認。 |
| 同 / QuoteHostChecks | アプリと同じ Blazor 表示部品にテスト用モジュールを登録し、その設定・入力画面の生成、別モジュールの固定参照の範囲抽出・文書追記・再取得を確認。未登録ではどちらの画面も表示されない。 |
| 同 / DocumentImageChecks | 文書相対の5画像が元ファイルと一致し、読めない6参照に案内が出ることを確認。 |
| Windows 実アプリ / GitHub Actions | 既存の URL 貼付・認証設定・ローカル画像と引用に加え、公開リポジトリで選択 → 指定範囲のプレビュー → 固定 SHA の保存 → 再読込を行う。実行結果は PR の Windows app チェックで確認する。 |

## 実行手順

`dotnet run --project tests/QuoteHostChecks -c Release`、`tests/DocumentQuoteChecks`、`tests/DocumentImageChecks` の順に実行できる。Windows の受入手順は [CI](../.github/workflows/windows-ci.yml) と [画面操作](../tests/Verify-FilePicker.ps1) を参照。クラウドの Razor コンパイルと部品のレンダリングは、Windows 実アプリ操作とは区別する。非公開リポジトリは模擬 HTTP 応答で検証し、実利用者の資格情報は使用していない。

## 次のプラグインを加えるとき

[GitHub モジュールの登録](../src/AsciiBlazor/Plugins/GitHub/GitHubQuotePlugin.cs) と [別モジュールのテスト](../tests/QuoteHostChecks/Program.cs) を参照。HTTPS の対象を判別して上限内のバイト列を返す `IQuoteSource`、`QuoteComposerContext` を受け取る入力部品、必要なら設定部品を DI に登録する。文書を開く・範囲を抽出する・保存する処理を変更する必要はない。同一プロセスで動く信頼済みモジュールが対象。外部からの導入・配布は [#17](https://github.com/ssaattww/AsciiBlazor/issues/17) で扱う。
