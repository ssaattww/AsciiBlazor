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

「ファイル → 文書を開く」から[代表構文の文書例](tests/fixtures/standard/sample.adoc)を選ぶと、見出し・属性を使った強調・リスト・表・C# コードを確認できます。変換にインターネット接続や Node.js のインストールは不要です。

「ファイル → 文書を開く」でローカルの `.adoc` を選ぶと、文書と同じフォルダや、その配下に置いた SVG（.dio.svg を含む）・PNG・JPEG も表示します。[画像付きの文書例](tests/fixtures/local-images/first/images.adoc)は、隣の `figures/` と一緒に開いてください。

複数のファイルを扱うときは「ファイル → フォルダを開く」を選びます。左の一覧でフォルダをたどり、`.adoc` を選ぶと編集・閲覧、画像を選ぶと読み取り専用で表示します。「‹」で一覧を折りたたみ、「›」で再表示できます。試すには [画像付きのフォルダ例](tests/fixtures/local-images)を開き、`first/images.adoc` と `second/images.adoc` のタイルを見比べてください。

公開 GitHub のコードを入れるには、文書を開き、「挿入 → コード引用」の「GitHub からコードを引用」にファイルの URL を貼り付けます。たとえば [MainPage.xaml.cs の7行目](https://github.com/ssaattww/AsciiBlazor/blob/main/src/AsciiBlazor/MainPage.xaml.cs#L7) は、そのまま「引用をプレビュー」で確認できます。「文書末尾に引用を保存」で、その時点のコミットと行番号を含む標準の AsciiDoc を追記します。次回も同じコミットから取得します。

URL が手元にない場合は、「挿入 → コード引用」→「GitHub からコードを引用」→「一覧から引用元を選ぶ」でリポジトリ、版、ファイル、引用範囲を選べます。たとえば `ssaattww/AsciiBlazor` → ブランチ `main` → `src/AsciiBlazor/MainPage.xaml.cs` → `lines=7` の順に選び、「選択した範囲をプレビュー」で内容を確かめてから保存します。非公開リポジトリは「設定 → 引用元の設定」の「GitHub 認証設定」に読み取り用トークンを登録し、所有者/リポジトリ名で検索します。

### 文書を編集する

1. 「ファイル → 文書を開く」で .adoc を選び、「表示 → 文書を直接編集」を選びます。
2. 文書内のタイトル・節見出し・一行の段落・表の通常テキストセル・引用ブロック内の一行の段落をクリックし、その場所で文章を書き換えます。Enter で入力を終え、Tab で次の編集箇所へ移動します。Esc で編集中の箇所だけを直接編集開始時の内容へ戻せます。
3. 「表示 → ソース表示」で編集結果の AsciiDoc を確認し、「ファイル → 文書を保存」で保存します。直接編集中のまま保存することもできます。

結合セルのある表、引用の出典、コード、装飾、複数行の段落を編集する場合は「表示 → ソース表示」を使い、「表示 → 文書のプレビュー」で結果を確認します。文書名の `*` は未保存の変更を表します。[直接編集の対応範囲](docs/specification.md#文書内で直接編集する)と[保存時の動作](docs/specification.md#ソース編集と保存)を参照してください。

### 表示中の文書を HTML で共有する

「ファイル → HTML として保存」を押し、保存先を確認して「この場所に HTML を保存」を選びます。初期値は元文書の隣の同名 `.html` です。ファイル1個に図と表示済みの引用範囲が含まれ、受け取った人はブラウザだけで読めます。認証付きのコード引用があるときは、保存前に共有範囲の注意が表示されます。
