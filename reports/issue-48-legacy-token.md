# GitHub共通トークンの片付け（Issue #48）

以前の版がWindowsの暗号化ストレージに保存したキーは `github-read-token`。GitHub引用プラグインが通常画面で初期化される際、このキーだけを削除する。端末の保存値の削除と、GitHubで発行したトークン自体の失効は別の操作である。

| 操作 | クラウド .NET 10 Releaseで確認した結果 |
| --- | --- |
| 模擬ストアで旧キー削除を失敗させ、引用する | 模擬の2 Ownerで各Ownerの認証、未登録Ownerで匿名引用に成功。エラーの秘密値は診断に出ない |
| 同じストアで次の起動、さらにもう一度起動 | 旧値を一度も読まずに削除し、削除済みでも成功。Owner別の索引・値と他プラグインの値は完全一致 |
| 実際のGitHub DLLを有効化・無効化・再導入 | 有効時だけ削除を試行。失敗しても設定・引用画面は使え、ローカル引用を保存して再表示できる |

共有部分は `tests/DocumentQuoteChecks` と、生成したGitHub DLLを引数に渡す `tests/QuoteHostChecks` で再現する。[Windows CI](https://github.com/ssaattww/AsciiBlazor/pull/49/checks)ではこれらに加え、使い捨てのOwner別資格情報を用いて実アプリを操作する。実利用者の資格情報は検証に使っていない。
