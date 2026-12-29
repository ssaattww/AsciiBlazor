# Windows MAUI Blazor 起動基盤

公式 Microsoft.Maui.Templates.net10 10.0.120 の maui-blazor / empty をクラウドの隔離テンプレート環境から生成し、対象を Windows・.NET 10 に限定した。
生成したテンプレートのパッケージ SHA-256:
`e7512ae0c81e8713da6087c7cef2da4478ac1274ad995d6307638d1dec2e0d7e`

## 検証結果

- 実行対象: `c27bea55e4354821cb816b08a3c84572815f83fa`
- 環境: GitHub Actions Windows runner、.NET SDK 10.0.405、MAUI Windows workload 10.0.0。
- [実行結果](https://github.com/ssaattww/AsciiBlazor/actions/runs/52468091718): Release の非パッケージ版 Windows アプリの生成と実操作に成功。
- 操作: 実アプリを起動し、ウィンドウ名と Blazor のボタンが表示されることを確認。「AsciiBlazor について」を実際に2回クリックし、情報が非表示から表示、再び非表示へ変化することを確認した。

| 観測項目 | 結果 |
| --- | --- |
| ネイティブ Windows ウィンドウ起動 | 合格 |
| WebView2 内の Blazor ボタン表示 | 合格 |
| 1回目のクリック後に情報を表示 | 合格 |
| 2回目のクリック後に情報を非表示 | 合格 |

操作確認スクリプトは、テスト専用の WebView2 データ領域を作成し、起動したアプリとその領域を使用する WebView2 の HWND から UI Automation の要素を取得する。InvokePattern が利用できないときは、ボタンの画面座標と前景ウィンドウ・クリック先の所有プロセスを確認して実マウス入力を送る。テスト終了時には自分が開始したアプリを閉じる。

## 失敗の切り分け

- 初回の MAUI XAML SourceGen は Razor の生成型を解決できずビルド失敗。.NET 10 の既定 XAML コンパイルへ戻し、Release 生成に成功した。依存パッケージ Microsoft.Extensions.Validation は [公式修正版 10.0.16](https://github.com/advisories/GHSA-rqwp-67g9-2w53) を参照する。
- ホストの UI Automation ツリーだけでは Blazor 側の要素を取得できなかった。WebView2 の別 HWND に文書とボタンが存在することを確認した。
- CI では WebView2 のリモートデバッグ引数が子プロセスに存在せず、ポートの待ち受けもなかった。最終テストはリモートデバッグに依存せず、実アプリの表示と操作を確認する。

## 未確認事項

FA780 の .NET 10.0.405 は確認済み。MAUI ワークロードの追加インストールや FA780 上の個別 GUI 操作は行っていない。今回の実操作証拠は上記の Windows runner で取得した。
AsciiDoc 変換、文書の閲覧・引用・編集は後続の作業で確認する。
