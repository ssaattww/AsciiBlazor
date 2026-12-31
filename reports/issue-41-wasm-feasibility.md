# ブラウザー版と Sites 配布の成立性

対象は [Issue #41](https://github.com/ssaattww/AsciiBlazor/issues/41)。Windows 版は現行のままとし、独立した試作で判定する。

## 試作と再現

試作の場所は [experiments/wasm-feasibility](../experiments/wasm-feasibility)。.NET SDK 10.0.405、Microsoft.AspNetCore.Components.WebAssembly 10.0.16 を使用し、依存を試作用 lock ファイルに固定した。Windows 製品のソリューション・起動・配布工程は変更していない。

C# の Razor コンポーネントから既存の `file-preview.js` の `prepareDocument` → `render` を呼び出す。同じ Asciidoctor.js 4.4.0、構造の許可リスト、プレビュー側の CSP と sandbox を利用する。新規製品 JS や独立した変換器は追加していない。画像・外部引用・作図・色付けの実体を試作から渡さないため、それらは現行 Windows 版と同等には表示できない。

```sh
dotnet restore experiments/wasm-feasibility/WasmFeasibility.csproj --locked-mode
dotnet publish experiments/wasm-feasibility/WasmFeasibility.csproj --no-restore -c Release -o artifacts/wasm-publish
CHROMIUM=google-chrome node experiments/wasm-feasibility/verify.mjs artifacts/wasm-publish/wwwroot artifacts/wasm-verification
```

Node.js 24 と Chromium が試験用に必要。本番配布物に Node.js サーバーは含まない。検証スクリプトは静的ファイルの応答だけを行い、実 Chromium のクリックとキー操作、ファイル選択結果、ダウンロード、HTTP 応答を観測する。

## 確認状況

| 項目 | 結果 |
| --- | --- |
| クラウド .NET 10.0.405 の公式 NuGet 復元 | 成功（21.65 秒、固定依存解決） |
| Razor/C# コンパイル | `dotnet msbuild WasmFeasibility.csproj -t:Compile -p:Configuration=Release -m:1 -nr:false` 成功、Release DLL 生成 |
| クラウド Release publish | 環境の Unix ローカル IPC 制限で未完了。GitHub Actions では成功 |
| 静的 HTTP 配信、実ブラウザーのクリック・日本語描画 | Ubuntu CI で実 iframe の DOM・寸法を確認。キーボードは再検証待ち |
| 選択したファイルのプレビュー、HTML 持ち出し、異常入力時の旧表示維持 | CI で各検査通過。最終一括合格は再検証待ち |
| ルート再読込 | CI で再表示および Tab フォーカス確認 |
| MIME、未知パス、配布容量、読み込み容量 | 最終集計再検証待ち |
| 実 Sites への展開 | 未実施 |

クラウドの `dotnet publish` は WebAssembly SDK の `ComputeWasmBuildAssets` で MSB4216、続いて MSB4027 が発生した。`DOTNET_ROOT` の明示と、ローカル名付きパイプを含むコマンド単位の許可での再試行でも変化なし。MSBuild の実行ファイルは `-version` に正常応答する。MSBuild の失敗ログの原因行は以下。

```
System.Net.Sockets.SocketException (13): Permission denied
   at System.Net.Sockets.Socket..ctor(AddressFamily addressFamily, SocketType socketType, ProtocolType protocolType)
   at System.IO.Pipes.NamedPipeServerStream.SharedServer..ctor(...)
   at Microsoft.Build.BackEnd.NodeEndpointOutOfProcBase.InternalConstruct(...)
```

.NET のパッケージ `microsoft.net.sdk.webassembly.pack/10.0.16/build/Microsoft.NET.Sdk.WebAssembly.Browser.targets` 69 行はこの処理を `TaskHostFactory` と指定している。SDK・パッケージ・権限を変更せず、[WASM feasibility](../.github/workflows/wasm-feasibility.yml) の ubuntu-latest CI で標準の publish を実行して結果を回収する。ZIP や公開サイトは生成済みと判定しない。

[CI 53019720349](https://github.com/ssaattww/AsciiBlazor/actions/runs/53019720349) では Release publish、実 Chromium 上の日本語見出し・太字・リスト・コード表示、入力ファイルの描画、ダウンロード HTML 一致、異常入力時の旧表示維持まで通過。再読み込み後の Enter キー操作で停止した。試験用の合成ボタンで CDP イベント列を比較し、従来の Enter keyDown/keyUp は trusted keydown/keyup のみ、text/unmodifiedText に CR を付与すると trusted keypress と click が発生することを確認した。試験コードを修正して再検証する。

試験では、初回のアプリ表示までに HTTP で返した内容のバイト合計、確認文書の初回表示までの累計、配布フォルダ内の全ファイル数・総容量を区別する。ローカル HTTP は圧縮配信を行わず、応答ヘッダー・TLS 等の転送費用は含まない。配布総容量は圧縮済みの配布候補ファイルも含む。実 Sites の転送量・キャッシュ性能を意味しない。

## 共用・置換の判断

| 範囲 | 現在の構成 | ブラウザー版での対応 |
| --- | --- | --- |
| Razor UI | `Components/Pages/FilePreview.razor` | 表示部・編集状態の共有候補。MAUI のファイル選択・起動引数・終了確認から分離し、Razor Class Library に置く |
| 変換・DOM 編集 | `wwwroot/js/file-preview.js`、`visual-document.js` 等 | 同じブラウザー DOM と JS 相互運用を用いる。試作は読み取り経路のみ。本体の直接編集、IME、原文位置、取り消しは別検証 |
| C# 編集処理 | `SourceRegions.cs`、`ListStructure.cs`、`VisualTextEdit.cs` 等 | ファイルシステムに依存しない原文編集処理を共有候補とする。WASM で同一テストを追加し実証する |
| ファイル入出力 | `DocumentEditBuffer`、`DocumentExport`、`FolderWorkspace`、`DocumentImages` | ブラウザーの標準選択 UI とストリーム、ダウンロードを実装。ローカル任意パスや既存ファイルへの原子的置換は Windows 固有。フォルダ選択・相対参照・競合検出はブラウザーの機能と許可を別途確認 |
| プラグイン | `AsciiBlazor.QuotePlugins`、`InstalledQuotePlugins` | 契約の共有候補。現行はローカル DLL と enabled.txt、独立した AssemblyLoadContext を利用。WASM では配布時に登録した managed プラグインを第一候補とし、遅延ロード・トリミング・AOT・ネイティブ依存を別評価 |
| GitHub | `AsciiBlazor.GitHub`、Owner 別トークン、固定 SHA | URL 解釈・行/タグ指定を共用候補。HTTP transport はブラウザー制約 (CORS、リダイレクト、認証ヘッダー) を検証。本試作は公開/非公開リポジトリへのアクセスを行わない |

試作は UTF-8 の単一文書（1 MiB 以下）だけを入力し、同じサニタイズ済み HTML をプレビューとダウンロードに使用。ファイル名以外のローカルパス、上書き権限、保存先を取得しない。長大な HTML の連続保存では data URL の追加メモリが課題になるため、製品化前には Blob URL・ストリームの方式を検討する。

### 資格情報の境界

現在の `PluginSecretStore` は MAUI の SecureStorage を使用する。静的 WASM のコード、設定、ダウンロード済みアセンブリは利用端末から閲覧可能なため、共通の PAT、OAuth client secret を配布物に埋め込まない。ブラウザーの localStorage や IndexedDB を OS キーチェーンと同等には扱わない。

利用者個人の短命・最小権限の認証を採用する場合、同一オリジンのコードが資格情報に触れられる範囲と、第三者プラグインの信頼境界を定義する必要がある。サーバー保管型ならユーザー単位の認証とアクセス検証を別途設計し、固定 SHA と Owner ごとのアクセス境界を維持する。静的試作にはそのサーバーも実アカウントも含まない。

## Sites の成立条件

公式 Sites スキルの静的配布では、登録した Site ID を持つ `.openai/hosting.json` に `"static":{"directory":"dist"}` を指定でき、`dist/index.html` と配布資産を置く。standalone Blazor WebAssembly の publish フォルダ直下ではなく、その `wwwroot` の内容を `dist` に配置する想定。作成・登録・manifest の Site ID 設定・実公開は今回の対象外。

- 静的配布ならサーバーで .NET ランタイムを動かす必要はない。ブラウザーが WASM を実行する。Sites の Workers 128 MB 制限はサーバー Worker の条件であり、静的資産全体またはブラウザー RAM の制限とは別。
- 静的ホストが fingerprinted な `_framework` 資産、`application/wasm`、JavaScript MIME を配ることが必要。圧縮済み資産、個別/総容量上限、Content-Encoding、ベースパスと未知パス、Site の CSP は実際の配置前の確認事項。
- 本試作のベースパスは `/` で単一ページ。実 Sites の公開ルートで成立するかは未検証。複数ルートを導入するならフォールバック設定を別途調べる。
- Sites の HTTP Worker は raw TCP を直接使えない。GitHub の資格情報を扱うサーバー案を採る場合は、利用可能なサーバー機能や secret 保管・認可を別の検証として扱う。

### 参照

- [Microsoft: Blazor のホストと配置（.NET 10）](https://learn.microsoft.com/en-us/aspnet/core/blazor/host-and-deploy/?view=aspnetcore-10.0)
- [Microsoft: Blazor のファイルアップロード（.NET 10）](https://learn.microsoft.com/en-us/aspnet/core/blazor/file-uploads?view=aspnetcore-10.0)
- [Microsoft: Blazor WebAssembly のアセンブリ遅延読み込み（.NET 10）](https://learn.microsoft.com/en-us/aspnet/core/blazor/webassembly-lazy-load-assemblies?view=aspnetcore-10.0)
- [GitHub REST API の認証](https://docs.github.com/en/rest/authentication/authenticating-to-the-rest-api)
- Sites 公式配布手順の Hosting manifest セクション（2027-01-01 照合）。
