# TASK-009 引用元選択とプラグイン登録口

[Issue #18](https://github.com/ssaattww/AsciiBlazor/issues/18) / [PR #19](https://github.com/ssaattww/AsciiBlazor/pull/19) / [利用手順](../docs/specification.md#github-固定参照)

| 環境・経路 | 確認した内容 |
| --- | --- |
| クラウド Linux / .NET 10.0.401 / DocumentQuoteChecks | 公開・認証付き取得、別の引用元、未登録時の案内、UTF-8 と容量制限、固定後のタグ・行範囲の再読込を確認。模擬 GitHub API で一覧の2ページ目、スラッシュ入りブランチ名、タグ、サブフォルダを確認。 |
| 同 / QuoteHostChecks | アプリと同じ Blazor 表示部品にテスト用モジュールを登録し、その設定・入力画面の生成、別モジュールの固定参照の範囲抽出・文書追記・再取得を確認。未登録ではどちらの画面も表示されない。 |
| 同 / DocumentImageChecks | 文書相対の5画像が元ファイルと一致し、読めない6参照に案内が出ることを確認。 |
| Windows 実アプリ / GitHub Actions | [CI 52501517101](https://github.com/ssaattww/AsciiBlazor/actions/runs/52501517101) 全成功。既存 URL 貼付、ダミー資格情報の登録・変更・再起動・削除、ローカル画像・引用、公開リポジトリ → 固定コミット → サブフォルダ内ファイル → 行範囲の選択、プレビュー、原文不変、固定 SHA 保存、別文書経由の再読込を実アプリで確認。Edge の4つのDOM検証も成功。 |

## 実行手順

`dotnet run --project tests/QuoteHostChecks -c Release`、`tests/DocumentQuoteChecks`、`tests/DocumentImageChecks` の順に実行できる。Windows の受入手順は [CI](../.github/workflows/windows-ci.yml) と [画面操作](../tests/Verify-FilePicker.ps1) を参照。クラウドの Razor コンパイルと部品のレンダリングは、Windows 実アプリ操作とは区別する。非公開リポジトリは模擬 HTTP 応答で検証し、実利用者の資格情報は使用していない。

## 次のプラグインを加えるとき

[GitHub モジュールの登録](../src/AsciiBlazor/Plugins/GitHub/GitHubQuotePlugin.cs) と [別モジュールのテスト](../tests/QuoteHostChecks/Program.cs) を参照。HTTPS の対象を判別して上限内のバイト列を返す `IQuoteSource`、`QuoteComposerContext` を受け取る入力部品、必要なら設定部品を DI に登録する。文書を開く・範囲を抽出する・保存する処理を変更する必要はない。同一プロセスで動く信頼済みモジュールが対象。外部からの導入・配布は [#17](https://github.com/ssaattww/AsciiBlazor/issues/17) で扱う。

## 検証結果とレビュー

- 実装候補 `349784d8` は通常・独立レビューとも必須指摘0件。独立担当がクラウド3組の試験を再実行して成功。
- [初回CI 52500470493](https://github.com/ssaattww/AsciiBlazor/actions/runs/52500470493) は新しい選択画面の UIA 入力後の即時読戻しで失敗。`738fcef8` で対象 Edit/Button の型指定と値の再取得・完全一致を待つテストに修正。製品コードと後続保存・再読込判定は同一。差分両レビュー必須0件、再CI全成功。
- 実利用者の非公開リポジトリへの接続、外部 DLL の動的ロードは後続。別モジュールは実Blazor部品・保存処理の試験であり Windows GUIでの第2モジュール操作は未検証。
