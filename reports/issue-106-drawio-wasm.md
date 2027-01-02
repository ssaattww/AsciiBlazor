# Draw.io を Windows 以外で編集するための成立性調査（#106）

対象はブラウザー版の試作。Windows 版の導入や通常の編集操作はそのままにする。検証用の初期値は main `ee5a510` と公式エディター v33.0.9。過去に Chromium で iframe 単体が動いたことと、公開用 WASM アプリで編集できることを区別する。

| 機能 | 現状（ソースを確認） | 今回の判定方法 |
| --- | --- | --- |
| 編集可能な SVG | [既存の C# 処理](../src/AsciiBlazor/Preview/EditableDiagramSvg.cs) がモデルを扱う。 | 日本語を含む二ページ図の再編集、可視部分の画像比較 |
| エディターを開く | [DrawioEditor](../src/AsciiBlazor.Drawio/DrawioEditor.cs) がインストールディレクトリを調べ、[Windows の Surface](../src/AsciiBlazor/Platforms/Windows/DiagramSurface.cs) に引き渡す。 | ブラウザーでは同じ操作を生成済み静的資産と隔離した配信元で試す。キャンセル時の元ファイルのバイト一致を調べる。 |
| 保存・再読込 | [ブラウザー版](../src/AsciiBlazor.Web/FilePreview.Browser.cs) と Windows ではファイルの入出力が異なる。 | 新しい図を作り、変更をダウンロードして開き直す。元のディスクファイルへの暗黙の上書きと区別する。 |
| プラグインの読み込み | [WASM の起動処理](../src/AsciiBlazor.Web/Program.cs) は Windows の DLL 探索を呼ばない。 | 公開時に含めたアセンブリと後から与えた DLL を別々に測る。モデルを外部に送らずに動く範囲を記録する。 |

## 受け入れ条件

1. [既存の個別導入](issue-100-drawio-plugin.md)と同じ固定アーカイブの SHA-256 を照合する。上流コードと図形等の資産の利用条件を区別し、試作リポジトリやアプリ配布物には上流資産を同梱しない。
2. 実際の WASM 上で新規・既存図の編集、取消、保存、再読込を操作する。ブラウザーで観測した送信先・保存物・スクリーンショットに基づき判定する。
3. DLL 後付けの成否と前提を編集経路とは独立に示す。ブラウザー単体の試験しか通った箇所は WASM 対応済みとして扱わない。

この時点の確認はソース境界と検証条件まで。ブラウザー版の動作結果はこれから測定する。

## 分離した試作の使い方

[試験ワークフロー](../.github/workflows/drawio-wasm-probe.yml)は Ubuntu に二つの WASM を発行する。前者の `/?drawio` は Razor にファイル読込、モデル確認、ダウンロード、取消時の状態を持たせる。公式 embed との `postMessage` だけを JS で接続する。後者は変更を加えない AsciiBlazor.Web。前者から取得した `diagram.adoc` と `edited.drawio.svg` を同じフォルダに置き、新しいブラウザーセッションで後者からフォルダを開く。ブラウザーのファイル選択とダウンロードなので、入力ファイルそのものは上書きしない。

公式エディターは[上流 v33.0.9](https://github.com/jgraph/drawio/tree/v33.0.9)の検証済みアーカイブから試験時だけ展開する。コードの Apache-2.0 と図形等の条件は[上流 README の License](https://github.com/jgraph/drawio/blob/v33.0.9/README.md#license)を参照。生成された証拠だけを CI に残し、エディター資産は配布しない。ブラウザーと公式エディターは別のループバック配信元とし、既存の編集用 CSP と iframe の制限を用いる。公開 Sites 上の二つの信頼済み配信元や応答ヘッダーの設定はこの試験の対象外。

DLL は製品の `AsciiBlazor.Drawio.dll` と `AsciiBlazor.QuotePlugins.dll` を使う。トリミングを無効にした試作の初期成果物から外し、公開後に同じサイトから取得する。未ロードを確認 → 共通のロードコンテキストに追加 → 既存モジュールの `Register` を呼ぶ → 独立した DI コンテナーで編集処理の登録とブラウザー用 Surface が必要なことを確認する。起動済みアプリへの自動組込、任意 DLL の安全な隔離、AOT やネイティブ依存は別の問題。

試作の新規参照元は `image::edited.drawio.svg[作図]` を持つ最小文書で、既存の編集中文書へ挿入する製品 UI は含まない。図も文書もブラウザー内で処理する。上流 README では、アイコン・ステンシル等の Atlassian 製品向け利用に個別条件があり、エンドユーザーが出力した図とは扱いが異なる。

## 最初の実測

[Ubuntu CI 53262617830](https://github.com/ssaattww/AsciiBlazor/actions/runs/53262617830/job/164944849387)（`4c017c7`）で公式 v33.0.9 のアーカイブ照合、Chromium の次の操作がすべて成功した。

| 試したこと | 結果 |
| --- | --- |
| 既存の二ページ図を編集 → 取消 | 入力 SVG のデータ URI が編集前と完全一致 |
| 日本語ラベルを書き換えて保存 → 再編集 | 変更したラベルと、二ページ目の元のラベルを表示 |
| 新規の空図を保存 → 参照元と SVG を取得 → 両方を製品 WASM で開く | 新しいブラウザーセッションのプレビューで幅 1 px の空図を読み込み。編集済みの図でも、保存 SVG と製品プレビューの画像がピクセル一致 |
| 編集中の HTTP 送信先 | ループバックの三配信元のみ。外部への HTTP 要求 0 件 |
| 初期成果物にない依存なしの管理 DLL を後から指定 | 未ロードからメソッドを実行。実製品のプラグイン DLL は別に試験する |

画素比較・再読込用ファイルは、この run の `drawio-wasm-evidence`。結果は Chromium での成立性を示す。Sites への公開、Safari、Windows 専用実装の無変更移植は未確認。

## 最終実測（最新 main 追従前の `cdcd2cd`）

[専用 CI](https://github.com/ssaattww/AsciiBlazor/actions/runs/53265599042)・[製品 WASM](https://github.com/ssaattww/AsciiBlazor/actions/runs/53265599028)・[WASM 成立性](https://github.com/ssaattww/AsciiBlazor/actions/runs/53265599041)・[Windows](https://github.com/ssaattww/AsciiBlazor/actions/runs/53265599039) は全4件成功。専用試験では実 DLL の後付け `Register` で `ILocalDiagramEditor` を登録し、ブラウザー用 `ILocalDiagramSurface` が必要と確認した。独立試作で新規図（幅1 px）と編集済み二ページ図（幅162 px）の保存・製品再読込を確認し、後者は可視 SVG の画素が一致。観測された外部 HTTP 要求は0件（証拠 artifact `18452428738`）。製品への編集 Surface / ファイル I/O 統合、任意 DLL の隔離、正式配布・公開は別途検討する。
