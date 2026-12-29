# TASK-004: 単独の AsciiDoc 文書を開く

対象: [仕様書の「文書の閲覧」](../docs/specification.md#文書の閲覧)。

Windows の「文書を開く」から UTF-8 の `.adoc` を選ぶ。画面にファイル名と変換結果を表示し、続けて別の文書を開くと表示を切り替える。取消やエラーのときは理由を表示し、直前に開けた文書を保持する。

選択文書は同梱の Asciidoctor.js を secure モードで変換する。取得した HTML を非活性のテンプレートで読み、許可した構造とテキストだけを作り直す。表示先は親アプリからオリジンを分離した sandbox 付き iframe とし、コンテンツポリシーで外部リソースの読み込みを遮断する。画像や引用の参照先は案内を表示し、取得機能は後続の TASK-005/006/007 で実装する。

## 検証結果

- 検証対象コミット: `eed48a83a0ea52642f884999aa7858ce2e9e6886`
- ツリー: `1ab7048626c8ced65dd550230aada3f0881b0319`
- 環境: GitHub Actions Windows ランナー（.NET SDK 10.0.405、MAUI、実アプリ、Edge）
- 2026年12月29日 16:53 JST: [Windows CI #52476186199](https://github.com/ssaattww/AsciiBlazor/actions/runs/52476186199/job/162339388345) 全工程成功。

| 確認した操作・条件 | 結果 |
| --- | --- |
| Windows アプリを Release で公開用ビルドし、起動 | 合格 |
| About の表示・非表示、同梱サンプル表示 | 合格 |
| 実際のファイル選択画面で first.adoc を開く | ファイル名・日本語の文書タイトル・見出しを表示 |
| second.adoc を開く | ファイル名・本文が切り替わり、最初の文書のタイトルが消える |
| ファイル選択の取消 | 取消メッセージを表示し、second.adoc の本文を保持 |
| 不正 UTF-8 の invalid.adoc を選ぶ | 読み取りエラーを表示し、second.adoc のファイル名・本文を保持 |
| Edge で同梱サンプルを変換 | HTML のアサーション 8/8 合格 |
| Edge で選択用文書を変換 | HTML のアサーション 13/13 合格（見出し、強調、番号・書式・逆順付きリスト、表、コード、引用、参照案内、許可構造の保持、非活性化、制限ポリシー） |

実アプリの再実行は [Verify-WindowsApp.ps1](../tests/Verify-WindowsApp.ps1)（[ファイル選択の確認](../tests/Verify-FilePicker.ps1) を含む）、Edge の再実行は [Verify-PreviewInEdge.ps1](../tests/Verify-PreviewInEdge.ps1)（[サンプル](../tests/Verify-SamplePreview.html)・[選択文書](../tests/Verify-FilePreview.html)）を使用する。

Linux クラウドでは同梱の Asciidoctor.js 4.4.0 に検証文書を入力し、代表構文の変換と include の未取得時の参照表記を確認した。この変換中の fetch 呼び出しは 0 件。一時 Razor ホスト（.NET 10.0.401、Windows 固有 API はスタブ）でコンパイルし、警告・エラーは各 0 件だった。実アプリの操作結果は上記の Windows CI を根拠とする。

## 検証中に見つかった問題と修正

| 検証 | 問題 | 修正 |
| --- | --- | --- |
| [231d39f / CI 52473176318](https://github.com/ssaattww/AsciiBlazor/actions/runs/52473176318/job/162329517221) | ネイティブ選択画面は開いたが前景ウィンドウだけを探索していたため、試験がタイムアウト | 固定したアプリの UIA ツリー配下を探索する |
| [0f4d99a / CI 52474348626](https://github.com/ssaattww/AsciiBlazor/actions/runs/52474348626/job/162333331834) | 選択画面が見つからず、Edge の選択文書試験は結果欄が「未実行」のまま終了 | 選択画面の PID と所有関係を診断し、Edge の専用プロファイルに接続して実 DOM の完了を待つ |
| [46ffa74 / CI 52475590557](https://github.com/ssaattww/AsciiBlazor/actions/runs/52475590557/job/162337412229) | 実アプリの選択操作は全成功。Edge の対象一覧から WebSocket URL を得る際、配列を単一 URI に変換しようとして失敗 | 対象一覧を一件ずつ列挙し、検証するファイル URL と一致する一件に限定する |
| [eed48a8 / CI 52476186199](https://github.com/ssaattww/AsciiBlazor/actions/runs/52476186199/job/162339388345) | 全工程成功 | 修正した試験を維持 |

選択画面の根本原因は Windows の選択画面がアプリとは別のプロセスで動くためだった。最終 CI ではアプリの PID 4544 に対し、4回の選択画面の PID は 6456、10116、8952、9676。それぞれ UIA 親・ネイティブ所有元・ルート所有元はアプリの HWND 197124 と一致した。選択画面の探索は固定アプリ配下かつネイティブ所有関係を条件とし、操作対象は選択画面と同じ PID・そのネイティブ子コントロール・可視性・クラスで限定する。ファイル名欄は ComboBoxEx32 と Edit の ID 1148 を確認する。既に開いている選択画面への操作は拒否する。

番号付きリストは通常レビューの指摘を受け、開始番号、書式、逆順指定のみを保持するよう修正した。最終 CI の DOM 試験で loweralpha の開始番号 7、upperroman の開始番号 9、逆順の HTML を確認した。

Edge は独立プロファイルで起動し、自身の DevTools 接続から結果欄を取得する。40秒以内に全アサーションが成功した場合を合格とする。最終 CI ではサンプルの PASS と、選択文書の RUNNING → PASS を確認した。FA780 の PowerShell で、2件の JSON 対象一覧から検証 URL に一致する単一のスカラー URI を選ぶ処理も確認した（ブラウザ起動なし）。

## 後続・検証範囲

画像、include 引用、GitHub 認証、フォルダ一覧、編集、HTML 出力は後続の作業で扱う。安全性の確認では未取得の参照表示、許可構造への再構成、入力属性や操作部品の除去、制限ポリシーを検証した。実通信を伴う外部サイトとの試験と FA780 でのアプリ画面操作は今回の検証範囲外。
