# ブラウザー版と Sites 配布の成立性

対象は [Issue #41](https://github.com/ssaattww/AsciiBlazor/issues/41)。Windows 版は現行のままとし、独立した試作で判定する。

**判定:** .NET 10 Blazor WebAssembly の静的 HTTP 配布、既存 Asciidoctor.js の日本語プレビュー、単一文書入力、HTML ダウンロードが実ブラウザーで成立した。日本語の表示字形も画面で確認した。Windows 版の現行機能を段階的に移植する前提が整った。Sites の実公開と製品機能の同等性は別途検証が必要。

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
| クラウド Release publish | 環境の Unix ローカル IPC 制限で未完了。GitHub Actions で復元・Release publish 成功（最終復元 2.45 秒） |
| 静的 HTTP 配信、クリック・日本語 DOM | 実 iframe 内の日本語見出し、太字、リスト 2 項目、コードおよび表示寸法を確認 |
| 日本語の画面字形 | Noto Sans CJK JP 導入後の実 PNG を目視し、漢字・ひらがな・カタカナが読めることを確認 |
| 入力ファイルのプレビュー・HTML 出力 | UTF-8 BOM 付き入力を表示、スクリプト除去、sandbox/CSP 維持、ダウンロード内容がプレビュー HTML と完全一致（1,054 B） |
| 負例 | 不正 UTF-8 と 1 MiB 超の入力は読み込みを拒否し、従前のプレビュー・出力を保持 |
| 再読み込み・キーボード | ルートで再起動し文書非永続を確認、Tab で確認文書ボタンに焦点、Enter で実 iframe に日本語文書描画 |
| 静的公開条件 | 未知パス HTTP 404、WASM MIME application/wasm、同梱 Asciidoctor.js の JavaScript MIME、Runtime を有効にした親ページで未処理 JS 例外 0（sandbox 内のスクリプト実行は禁止） |
| 実 Sites への展開 | 未実施 |

クラウドの `dotnet publish` は WebAssembly SDK の `ComputeWasmBuildAssets` で MSB4216、続いて MSB4027 が発生した。`DOTNET_ROOT` の明示と、ローカル名付きパイプを含むコマンド単位の許可での再試行でも変化なし。MSBuild の実行ファイルは `-version` に正常応答する。MSBuild の失敗ログの原因行は以下。

```
System.Net.Sockets.SocketException (13): Permission denied
   at System.Net.Sockets.Socket..ctor(AddressFamily addressFamily, SocketType socketType, ProtocolType protocolType)
   at System.IO.Pipes.NamedPipeServerStream.SharedServer..ctor(...)
   at Microsoft.Build.BackEnd.NodeEndpointOutOfProcBase.InternalConstruct(...)
```

.NET のパッケージ `microsoft.net.sdk.webassembly.pack/10.0.16/build/Microsoft.NET.Sdk.WebAssembly.Browser.targets` 69 行はこの処理を `TaskHostFactory` と指定している。SDK・パッケージ・権限を変更せず、[WASM feasibility](../.github/workflows/wasm-feasibility.yml) の ubuntu-latest CI で標準の publish を実行して結果を回収する。最終 Ubuntu CI で静的配布物を生成した。実公開サイトは対象外。

### 最終確認記録

2027-01-01 03:57 JST、[CI 53020975550 / job 164173875160](https://github.com/ssaattww/AsciiBlazor/actions/runs/53020975550/job/164173875160)。PR #70 の head `516865e903632c6dc10e0423b5cb2002a9195568`。ubuntu-latest、.NET SDK 10.0.405、Node.js 24、Google Chrome 159.0.8154.112、Noto Sans CJK JP。全 12 手順とブラウザー検査 15 項目が成功。

[再現結果・画面証拠（wasm-feasibility-evidence）](https://github.com/ssaattww/AsciiBlazor/actions/runs/53020975550/artifacts/18352723610) に検証結果 JSON、`issue-41-wasm-preview.png`、SDK/ブラウザー版、日本語フォント、復元・publish・ブラウザーログを保存した。ZIP 49,373 B、SHA-256 `c8be658f800e4ba7115ce3815d452b65038610caea2ef12dae8984be830c1e7c`。画面証拠 PNG 50,385 B、SHA-256 `9ed8f2170d9e8ae9ab1f83907520b0989d0bde2be35d6be2e5be2b63ee324942`。保持期間は 7 日間（終了後も CI ジョブログと以下の実測表を参照できる）。配布アプリ本体の ZIP ではない。

試験では実ブラウザーのファイル選択結果を CDP から設定し、その後の Blazor イベント、ファイル読み取り、描画を操作した。ネイティブ OS のファイル選択ダイアログそのものは未確認。ダウンロードはブラウザーの一時ダウンロードフォルダーに保存したファイルと、実プレビューの srcdoc を全文照合した。

### 画面字形の確認条件

[初回の操作合格 CI 53020345798](https://github.com/ssaattww/AsciiBlazor/actions/runs/53020345798) では DOM・操作の検査 15 項目は成功したが、添付 PNG の日本語が四角形だった。Ubuntu 公式の fonts-noto-cjk を試験 runner に追加し、Fontconfig の Noto Sans CJK JP と ja 対応の判定に成功。親担当は最終 CI の実 Chromium 画像を目視して、見出し「ブラウザーでの表示確認」、本文の太字と 2 項目のリスト、コード内の「こんにちは」、日本語 UI の字形が読めることを確認した。フォントは CI の試験環境だけに追加した。静的配布物や Windows 製品にフォントを同梱する変更は行っていない。利用端末のフォント環境は製品化時の検証項目とする。

### 読み込み・配布容量の実測

| 測定区間 | HTTP 応答数 | 内容のバイト数 |
| --- | ---: | ---: |
| 初回起動完了まで | 40 | 6,930,064 B (6.61 MiB) |
| 確認文書の初回描画完了まで（累計） | 47 | 8,103,207 B (7.73 MiB) |
| 初回クリックによる増分 | 7 | 1,173,143 B (1.12 MiB) |
| 各操作・再読み込み・未知パス照会まで（累計） | 95 | 16,206,414 B (15.46 MiB) |

配布フォルダー `wwwroot` は 156 ファイル、16,831,952 B (16.05 MiB)。静的試験サーバーは圧縮配信を行わず、応答ヘッダー・TLS 等の転送費用は含まない。配布総容量は圧縮済みの配布候補ファイルも含む。HTTP 応答数は静的試験サーバー側の記録（404 応答を含む）。本文バイト数の合計は成功応答のみで、未知パスの 404 本文「Not found」（9 B）は 0 B として記録した。95 応答のすべての本文を数える場合は 16,206,423 B（実測表の記録値に 9 B 加算）となる。表は最終 CI の一回の値。初回の操作合格 CI は配布総容量 16,831,916 B で、最終 CI は 36 B 増えた（ファイル数と各 HTTP 応答数・内容バイト数・ダウンロード容量は一致）。差の内訳は未調査で、フォントを配布物へ追加したという意味ではない。実 Sites の転送量・キャッシュ性能とは区別する。

### 確認過程で特定した原因

- クラウドでは MSBuild の IPC 制約。標準 SDK は Ubuntu CI の publish で成立。
- [CI 53018462146](https://github.com/ssaattww/AsciiBlazor/actions/runs/53018462146) では HTML が生成済みでも親フレームの一覧から sandbox iframe が見えず、検証が停止。合成の静的 HTTP fixture で iframe の別プロセス化（OOPIF）を再現し、CDP の子セッションから実 DOM を取得する方法を確認した。sandbox/CSP は維持。最終 CI の frame transport は oopif と記録された。
- [CI 53019720349](https://github.com/ssaattww/AsciiBlazor/actions/runs/53019720349) は Tab での焦点移動後に Enter のネイティブ起動で停止。実 Chromium の合成ボタンで従来の Enter keyDown/keyUp は trusted keydown/keyup のみ、text/unmodifiedText に CR を付与すると trusted keypress と click が発生すると確認した。試験コードのみ修正し、最終 CI で Enter 後の実 DOM 描画に成功した。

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
