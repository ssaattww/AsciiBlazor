# AsciiBlazor

AsciiDoc の編集・閲覧用デスクトップアプリケーションです。設計書などの技術文書の執筆と、ソースコードの範囲引用に対応します。

- [仕様書](docs/specification.md)
- [開発工程](docs/phases-status.md)
- [作業一覧](docs/tasks-status.md)

初版の対象は Windows です。

## 開発版の実行（Windows）

.NET 10 SDK と MAUI Windows ワークロードが必要です。

```powershell
dotnet workload install maui-windows
dotnet run --project src/AsciiBlazor/AsciiBlazor.csproj -f net10.0-windows10.0.19041.0
```

「ファイル → 文書を開く」から[代表構文の文書例](tests/fixtures/standard/sample.adoc)を選ぶと、見出し・属性を使った強調・リスト・表・C# コードを確認できます。変換にインターネット接続や Node.js のインストールは不要です。

「ファイル → 文書を開く」でローカルの `.adoc` を選ぶと、文書と同じフォルダや、その配下に置いた SVG（.dio.svg を含む）・PNG・JPEG も表示します。[画像付きの文書例](tests/fixtures/local-images/first/images.adoc)は、隣の `figures/` と一緒に開いてください。

公開 GitHub のコードを入れるには、文書を開き、「挿入 → コード引用」の「GitHub からコードを引用」にファイルの URL を貼り付けます。たとえば [MainPage.xaml.cs の7行目](https://github.com/ssaattww/AsciiBlazor/blob/main/src/AsciiBlazor/MainPage.xaml.cs#L7) は、そのまま「引用をプレビュー」で確認できます。「文書末尾に引用を保存」で、その時点のコミットと行番号を含む標準の AsciiDoc を追記します。次回も同じコミットから取得します。

URL が手元にない場合は、「挿入 → コード引用」→「GitHub からコードを引用」→「一覧から引用元を選ぶ」でリポジトリ、版、ファイル、引用範囲を選べます。たとえば `ssaattww/AsciiBlazor` → ブランチ `main` → `src/AsciiBlazor/MainPage.xaml.cs` → `lines=7` の順に選び、「選択した範囲をプレビュー」で内容を確かめてから保存します。非公開リポジトリは「設定 → 引用元の設定」の「GitHub 認証設定」に読み取り用トークンを登録し、所有者/リポジトリ名で検索します。

### 文書を編集する

「表示 → ソース表示」で編集し、「表示 → 文書のプレビュー」で結果を確認します。「ファイル → 文書を保存」で .adoc を上書きします。文書名の `*` は未保存の変更を表します。外部変更や保存に失敗した場合の扱いは[仕様書](docs/specification.md#ソース編集と保存)を参照してください。

### 表示中の文書を HTML で共有する

「ファイル → HTML として保存」を押し、保存先を確認して「この場所に HTML を保存」を選びます。初期値は元文書の隣の同名 `.html` です。ファイル1個に図と表示済みの引用範囲が含まれ、受け取った人はブラウザだけで読めます。認証付きのコード引用があるときは、保存前に共有範囲の注意が表示されます。
