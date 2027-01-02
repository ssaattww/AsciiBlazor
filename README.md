# AsciiBlazor

AsciiDoc の編集・閲覧用デスクトップアプリケーションです。設計書などの技術文書の執筆と、ソースコードの範囲引用に対応します。

- [仕様書](docs/specification.md)
- [開発工程](docs/phases-status.md)
- [作業一覧](docs/tasks-status.md)

初版の対象は Windows です。文書の操作はタイトルバー直下の「ファイル／表示／挿入／設定／ヘルプ」にまとまっています。Tab で見出しへ移り、左右キーでメニュー、上下キーで項目を選び、Enter で実行できます。

## Windows x64 で試す

1. GitHub にログインし、[Windows app の実行一覧](https://github.com/ssaattww/AsciiBlazor/actions/workflows/windows-ci.yml?query=branch%3Amain)で成功した `main` の実行を開きます。**Artifacts** にある `asciiblazor-windows-test-build`（保持期間 7 日）をダウンロードします。
2. 書き込みできる新しいフォルダに ZIP を**すべて展開**して、`AsciiBlazor.exe` を起動します。試用版には .NET と Windows App SDK のランタイムが同梱され、表示には PC の Microsoft Edge WebView2 Runtime を使います。
3. [同じ版の操作カタログを開く](samples/element-catalog/README.md#試用-zip-と同じ版のカタログを開く)と、サンプルで編集・保存を試せます。更新するときはアプリを閉じ、新しい ZIP を別フォルダに展開します。文書と素材はアプリの外に保管してください。

これは正式リリース前の試用版です。[Windows CI での検証](reports/issue-126-trial-zip.md)は SDK 導入済み・管理者権限の環境で行いました。SDK のない標準ユーザーの PC は未検証です。

## ブラウザー版

.NET 10 SDK で `dotnet publish src/AsciiBlazor.Web -c Release -o artifacts/wasm` を実行し、`artifacts/wasm/wwwroot` を静的 HTTP サーバーから開きます。CI の **asciiblazor-web** 成果物には同じ配信用ファイルが入ります。

「ファイル → フォルダを開く」で [操作カタログ](samples/element-catalog) のフォルダを選び、左の一覧から `element-catalog.adoc` を開くと、画像やコード引用も一緒に表示されます。編集した文書はコピーをダウンロードして取得します。[Windows 版との違い](docs/specification.md#ブラウザーで文書を編集する)

## 開発版の実行（Windows）

.NET 10 SDK と MAUI Windows ワークロードが必要です。

```powershell
dotnet workload install maui-windows
dotnet run --project src/AsciiBlazor/AsciiBlazor.csproj -f net10.0-windows10.0.19041.0
```

配布版の実行ファイルに AsciiDoc 文書のパスを指定すると、起動時に直接編集画面で開きます。デバッグ時にも利用できます。パスに空白を含む場合は引用符で囲みます。

```powershell
.\AsciiBlazor.exe "C:\docs\sample document.adoc"
```

相対パスは実行時の作業フォルダを基準に解決します。文書は一度に1つ指定できます。引数を省略すると通常の空の画面で起動します。

## 基本操作

文書を開き、本文をクリックして編集します。右クリックから表や画像などを挿入でき、[要素の操作見本](samples/element-catalog/README.md)を開いて試せます。

詳しい操作は[文書の閲覧](docs/specification.md#文書の閲覧)、[挿入と要素の原文編集](docs/specification.md#挿入と要素の原文編集)、[コード引用](docs/specification.md#コード引用)を参照してください。

### 図を編集する

Windows x64 版では .NET SDK を入れずに図を編集できます。次の操作は初回だけです。

1. Windows CI の成果物 `asciiblazor-drawio-plugin` の中にある `AsciiBlazor.Drawio.zip` を、アプリの `plugins` フォルダへ展開します。
2. [Draw.io v33.0.9 の利用条件（コード・図形等）](https://github.com/jgraph/drawio/blob/v33.0.9/README.md#license)を確認し、アプリのフォルダで次を実行します。セットアップが公式アーカイブ（約 54 MiB）の SHA-256 を照合してから約 129 MiB を展開します。

   ```powershell
   .\plugins\AsciiBlazor.Drawio\InstallDrawio.exe . --accept-upstream-terms
   ```

3. `plugins/enabled.txt` に `AsciiBlazor.Drawio` が1行あれば有効です（既定）。その行を外して再起動すると、図は通常の SVG として閲覧できます。

直接編集画面で右クリックし「図」を選ぶと新規作成、既存の `.drawio.svg` または `.dio.svg` の「図を編集」で再編集できます。「図を保存」で図を確定し、新しく挿入した文書は Ctrl+S で保存します。通常の画像表示と HTML 共有は、編集資産を導入する前から使えます。

### GitHub 認証設定

**公開リポジトリはトークン不要です。非公開リポジトリには、対象と権限を絞れる Fine-grained personal access token（PAT）を推奨します。**

1. GitHub の **Settings → Developer settings → Personal access tokens → Fine-grained tokens** からトークンを作ります。
2. **Resource owner** で引用元の個人または Organization を選び、**Repository access → Only select repositories** で対象リポジトリを指定します。**Repository permissions → Contents** を **Read-only** にします（**Metadata** の読み取りは自動で付きます）。Organization が承認を求める場合は、承認後に使えます。
3. AsciiBlazor の **設定 → 引用元の設定 → GitHub 認証設定** で、その Owner 名とトークンを登録します。別の Owner からも非公開コードを引用する場合は、その Owner 用のトークンを追加します。

   **Owner の入力例**：GitHub の **Resource owner** と AsciiBlazor の **Owner** には、メールアドレスや本名の代わりに GitHub のユーザー名または組織名を設定します。

   - 個人：`https://github.com/ssaattww/AsciiBlazor` → Owner：`ssaattww`、リポジトリ名：`AsciiBlazor`。
   - 組織：`https://github.com/ibis-ssl/Duck` → Owner：`ibis-ssl`、リポジトリ名：`Duck`。

既存の classic PAT も対象 Owner に登録できますが、非公開コードに必要な `repo` スコープは書き込みを含む広い権限です。[GitHub のトークン作成手順](https://docs.github.com/en/authentication/keeping-your-account-and-data-secure/managing-your-personal-access-tokens)／[ファイル読み取りに必要な権限](https://docs.github.com/en/rest/repos/contents#get-repository-content)

GitHub 引用は既定で有効です。個別に入れ替えるときや、ほかの引用プラグインを追加するときは[引用プラグインの導入](docs/specification.md#引用プラグイン)を参照してください。

### 文書を編集する

1. .adoc を開き、本文の書きたい文字間をクリックします。見出しなら、その場に `== 結果` のような AsciiDoc の原文が現れます。
2. 段落の途中で Enter を押すと、後ろの文字が次の段落に移ります。その場で書き続けるか、`== 新しい見出し`、`* 項目` のように入力します。種類を選びたいときは右クリックまたは Shift+F10 を使います。
3. 別の段落に移ると、直前に入力した文章は整形された表示に戻ります。未入力の追加候補はそのまま閉じられます。Ctrl+Z／Ctrl+Y で元に戻す・やり直すことができます。
4. 「ファイル → 文書を保存」または Ctrl+S で変更を保存します。「表示 → ソース表示」で文書全体の AsciiDoc を確認できます。

文書名の `*` は未保存の変更を表します。外部引用・複雑な構文の扱いは[ライブ編集](docs/specification.md#文書を開いた位置から書く)、書き戻しは[保存時の動作](docs/specification.md#ソース編集と保存)を参照してください。

### 表示中の文書を HTML で共有する

「ファイル → HTML として保存」を押し、保存先を確認して「この場所に HTML を保存」を選びます。初期値は元文書の隣の同名 `.html` です。ファイル1個に図と表示済みの引用範囲が含まれ、受け取った人はブラウザだけで読めます。認証付きのコード引用があるときは、保存前に共有範囲の注意が表示されます。
