# AsciiBlazor

AsciiDoc の編集・閲覧用デスクトップアプリケーションです。設計書などの技術文書の執筆と、ソースコードの範囲引用に対応します。

- [仕様書](docs/specification.md)
- [開発工程](docs/phases-status.md)
- [作業一覧](docs/tasks-status.md)

初版の対象は Windows です。文書の操作はタイトルバー直下の「ファイル／表示／挿入／設定／ヘルプ」にまとまっています。Tab で見出しへ移り、左右キーでメニュー、上下キーで項目を選び、Enter で実行できます。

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

## カーソル位置に表や図を挿入する

「文書を直接編集」で本文の文字と文字の間をクリックし、「挿入 → 表」を選びます。行数と列数を入力して「表を挿入」を押すと、その位置に表が入り、前後の文章は残ります。本文で右クリックして「表を挿入」を選ぶ場合も同じです。画像・見出し・箇条書き・番号付きリスト・コード・引用も選べます。「要素の種類」は現在の段落を別の種類にする操作です。

ブロック画像、または文中の目的の画像をクリックすると、通常の `image::fig.svg[説明,160,80]`／`image:fig.svg[説明]` では、参照先・代替テキスト・表示幅・表示高さをその場で変更できます。別の箇所をクリックすると描画に戻り、「文書を保存」で文書の画像指定を書き込みます。引用符や名前付き属性を含む指定は、同じ位置の元構文で編集します。画像ファイルはそのままです。

「ファイル → 文書を開く」から[代表構文の文書例](tests/fixtures/standard/sample.adoc)を選ぶと、見出し・属性を使った強調・リスト・表・C# コードを確認できます。変換にインターネット接続や Node.js のインストールは不要です。
確認したい要素を選んで試すには、[要素の操作見本](samples/element-catalog/README.md)のフォルダをまとめてコピーし、`element-catalog.adoc` を同じ操作で開きます。表・画像・ローカル引用・コメント・条件分岐などを一つの文書で見比べられます。


「ファイル → 文書を開く」でローカルの `.adoc` を選ぶと、文書と同じフォルダや、その配下に置いた SVG（.dio.svg を含む）・PNG・JPEG も表示します。[画像付きの文書例](tests/fixtures/local-images/first/images.adoc)は、隣の `figures/` と一緒に開いてください。

複数のファイルを扱うときは「ファイル → フォルダを開く」を選びます。左の一覧でフォルダをたどり、`.adoc` を選ぶと編集・閲覧、画像を選ぶと読み取り専用で表示します。「‹」で一覧を折りたたみ、「›」で再表示できます。試すには [画像付きのフォルダ例](tests/fixtures/local-images)を開き、`first/images.adoc` と `second/images.adoc` のタイルを見比べてください。

公開 GitHub のコードを入れるには、文書を開き、「挿入 → コード引用」の「GitHub からコードを引用」にファイルの URL を貼り付けます。たとえば [MainPage.xaml.cs の7行目](https://github.com/ssaattww/AsciiBlazor/blob/main/src/AsciiBlazor/MainPage.xaml.cs#L7) は、そのまま「引用をプレビュー」で確認できます。「文書末尾に引用を保存」で、その時点のコミットと行番号を含む標準の AsciiDoc を追記します。次回も同じコミットから取得します。

URL が手元にない場合は、「挿入 → コード引用」→「GitHub からコードを引用」→「一覧から引用元を選ぶ」でリポジトリ、版、ファイル、引用範囲を選べます。たとえば `ssaattww/AsciiBlazor` → ブランチ `main` → `src/AsciiBlazor/MainPage.xaml.cs` → `lines=7` の順に選び、「選択した範囲をプレビュー」で内容を確かめてから保存します。非公開リポジトリは、次の設定を済ませてから所有者/リポジトリ名で検索します。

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
