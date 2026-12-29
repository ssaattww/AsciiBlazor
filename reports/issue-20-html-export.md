# TASK-010：プレビューを1個の HTML として保存

[Issue #20](https://github.com/ssaattww/AsciiBlazor/issues/20) / [PR #21](https://github.com/ssaattww/AsciiBlazor/pull/21) / [HTML 出力の仕様](../docs/specification.md#html-出力)

表示中の文書と出力は同じ HTML 文字列を使う。画像のデータ・スタイル・抽出した行は展開済みのため、保存の際に引用元を取得し直す必要がない。編集中の引用候補は「文書末尾に引用を保存」した後、文書プレビューとともに出力対象になる。

| 環境 | 確認したこと |
| --- | --- |
| Linux、.NET SDK 10.0.401、`DocumentQuoteChecks` | 開いた文書と異なるファイルに同じ本文を保存し、既存 HTML の上書き拒否と明示的な置換を確認。模擬認証付き GitHub は共有注意が必要、公開取得は不要、分類情報のない別プラグインは注意が必要。外部引用のエラーから認証情報付き URL やプラグイン内部のエラー本文を除くことを確認。 |
| 同、`QuoteHostChecks` | 実際の Blazor 保存ボタンをテストレンダラーで操作。注意の有無、取り消し時に未出力、確定後の内容一致・原文保全を確認。 |
| 同、`DocumentImageChecks` と Razor ビルド | 5画像のバイト一致と6件の参照エラー。Windows 固有 API をスタブにしたアプリ画面のビルドは警告・エラー0件。 |
| Windows / [Actions](../.github/workflows/windows-ci.yml) | [実アプリ](../tests/Verify-FilePicker.ps1)で固定 SHA の公開引用、ローカルタグ、4画像のある文書を開く。取り消しと保存先拒否を経て HTML を書き出す。[別プロセスの Edge](../tests/Verify-PreviewInEdge.ps1)で保存ファイル自体を開き、見出し・指定範囲・画像の形式と寸法・スタイル・外部引用エラーの秘匿を照合する。結果はこの PR の Windows app チェックで確認する。 |

非公開側は模擬 HTTP と模擬資格情報を使用した。実利用者の資格情報を使う試験、本機 FA780 の手操作、公開アプリの配布は対象外。

既存の入力試験では、引用追記ボタンを押した直後、アプリが排他書き込み中に検証側が読み取りを試みる場合がある。元の排他書き込みを維持し、テスト側だけが共有・ロック違反を期限内に再試行し、固定参照の完全な行を照合する。

中間 CI [52504799162](https://github.com/ssaattww/AsciiBlazor/actions/runs/52504799162) では4画像の描画寸法が一致し、欠落画像の案内は UI Automation の両方の文書ツリーで `offscreen=True` だった。画面操作試験は案内文そのものをスクロールして表示し、同じ完全一致の名前で可視になったことを確認する。認証付き fixture は模擬 GitHub の2行目を読み、Blazor の保存確認、取り消し、出力ファイルまで通す。実トークンは使わない。
