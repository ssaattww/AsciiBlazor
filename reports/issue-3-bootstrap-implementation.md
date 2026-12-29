# Windows MAUI Blazor 起動基盤

公式 Microsoft.Maui.Templates.net10 10.0.120 の maui-blazor / empty をクラウドの隔離テンプレート環境から生成し、対象を Windows・.NET 10 に限定した。
生成したテンプレートのパッケージ SHA-256:
`e7512ae0c81e8713da6087c7cef2da4478ac1274ad995d6307638d1dec2e0d7e`

- Linux 環境では .NET 10.0.401。ソリューションとアプリを生成。
- Windows 検証端末では .NET 10.0.405、MAUI ワークロード未導入を確認。端末への追加インストールは行っていない。
- Windows CI でワークロードを利用してビルドし、生成した実アプリを起動する。操作確認スクリプトはアプリのウィンドウ名、Blazor ボタン、情報の表示・非表示を UI Automation で確認する。
- 実行・操作結果は CI および対象 Windows 環境で確認後に記録する。現時点では実操作合格を宣言しない。
