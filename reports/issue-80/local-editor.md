# Draw.ioの図をローカルで編集する：先行検証

## 結果

LinuxのChromiumで、実際のDraw.ioをローカル資産から開き、[Duckの公開図](https://github.com/ibis-ssl/Duck/blob/d9eb5add62d65a595132c93dcdefc41763b541e8/Tracker/Design/Testing/aspire-apphost-communication.dio.svg)の「ブラウザー」をダブルクリックし「動作確認ブラウザー」へ変更した。Ctrl+Sで公式の編集可能SVGを書き出し、エディターを開き直して編集済みラベルが図として復元された。元のDuckファイルには書き戻していない。

![編集して保存した図を公式エディターで開き直した画面](reopened.png)

これは公式エディターの動作実証。AsciiBlazorのプラグイン・WindowsのWebView・WASM製品版の合格判定とは別に扱う。

## 対象と配布上の判断

- [Draw.io v33.0.9](https://github.com/jgraph/drawio/tree/v33.0.9)、tagのcommitは `2d3afea00f8ebb725f041f00d84f2a00575c0a30`。[公式アーカイブ](https://codeload.github.com/jgraph/drawio/tar.gz/refs/tags/v33.0.9)は56,470,641バイト、SHA-256 `21e68f4e4d480c6913541ca11021229d6647d9eb64cd18fb19e8e88b48e33b53`。
- webapp全体は3,304ファイル・134,709,743バイト。今回の日本語編集で取得した14ファイルは計23,503,929バイト。これを全機能の最小構成とはみなさない。固定資産をビルド時に別途取得・検証し、アプリ実行時はネットワークから取得しない方式を評価する。
- [同版のREADME](https://github.com/jgraph/drawio/blob/v33.0.9/README.md#license)と[LICENSE](https://github.com/jgraph/drawio/blob/v33.0.9/LICENSE)：コードはApache-2.0。アイコン・ステンシル・テンプレートには別条件があり、Atlassian製品／マーケットプレイス向けの組込み等は書面許諾の対象。配布時は上流のライセンス・通知を同梱し、商標を自製品のブランドに使わない。上流はこのソースを評価版と位置付けている。
- [公式embed仕様](https://www.drawio.com/docs/reference/embed-mode/)のサポート対象は公式hostedサービス。本検証は同梱資産と公式JSONメッセージを使った独自ホストでの動作確認であり、上流によるサポートを示さない。

## 再現

Nodeとリポジトリの `tests/BrowserAppChecks` に固定したPlaywrightを使用する。上記アーカイブを取得しSHA-256を照合して展開する。上記のDuck図を別途取得して原本のSHA-256 `408778dc72739833e1d0913e59a5cfdae9aaaa17b518dd88c44a5f18b8f39088` を確認する。

```sh
cd tests/BrowserAppChecks
npm ci
CHROMIUM=/path/to/chromium node drawio-embed.mjs /path/to/drawio-33.0.9/src/main/webapp /path/to/aspire-apphost-communication.dio.svg /tmp/issue-80-output
```

試験の2つの専用originに対する要求はPlaywrightがローカルファイルから応答し、それ以外の要求は記録して遮断する。Service Workerも無効にする。この基本編集経路では外部要求0件、公式プロトコルの `init → load → save → export` を観測した。製品での通信遮断やメニュー全般の保証は別途確認する。

## 編集面と共有ファイルの確認

- 本番のブリッジと固定版に対し、Duck 図のラベルをマウスで編集し「図を保存」から再開。書き出しは公式 API の `xmlsvg` を使う（応答の `format` は `svg`）。空の新規図も保存できた。エディターに対する通信制約を有効にし、外部への要求は 0 件。Linux Chromium で WebView2 のネイティブ通知だけを置き換えた。再現スクリプト：`tests/BrowserAppChecks/drawio-surface.mjs`（上記と同じ引数）。
- 公式エディターで作った [2 ページ図](../../samples/element-catalog/drawio.adoc)を再度開き、2 ページ目の識別文字を確認。文書と図を WASM 版の「フォルダを開く」で読み、「ファイル → HTML をダウンロード」を実行。外部通信を無効にした Chromium で開き、太字の日本語が表示された。画像部分のスクリーンショットは元の SVG の描画と同一。HTML 内の画像を復号し、編集モデル・メタデータ・2 ページ目の識別文字が含まれないことも確認した。
- ローカルファイルの競合、取消、既存ファイルの上書き拒否は `tests/DocumentImageChecks` で確認。Windows のアプリ内操作は `tests/Verify-DrawioPackage.ps1` で別に判定する。通常の配布 ZIP に公式資産は含めず、ネット接続が必要なのは明示的な初回導入時だけ。

| ローカルで再編集できる 2 ページ目 | オフラインで開いた共有用 HTML |
| --- | --- |
| ![ローカルで開いた内部の図](local-second-page.png) | ![共有用HTMLには公開する図だけを表示](offline-html.png) |

## Windows の資源配送の切り分け

Windows CI [53130324654](https://github.com/ssaattww/AsciiBlazor/actions/runs/53130324654) の診断では、WebView2・監視登録・ナビゲーション・公式エディターの初期化は成功し、CSP 応答とローカル資源の監視だけが未確認だった。図モデルを渡す前に停止した。

[Microsoft の公式文書](https://learn.microsoft.com/en-us/microsoft-edge/webview2/how-to/webresourcerequested)で、仮想ホスト名の URL に対する WebResourceRequested がサポート対象外と説明されている。そこで[公式の WebResourceRequested によるローカル応答方式](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/working-with-local-content#loading-local-content-by-handling-the-webresourcerequested-event)に変更し、別々の HTTPS オリジンを維持した。許可したファイルを C# から正しい形式・CSP・キャッシュ無効の応答で渡す。外部・非許可の要求にはエラー応答を返す。CSP と公式 iframe のローカル資源捕捉を確認してからモデルを渡す。

Cloud で実公式エディターの編集、保存、再開、取消を操作して得た 14 種類の公開資源 URL に対し、新しい C# 資源解決で取得した 23,503,929 バイトが固定版の元ファイルと一致した。通信外部要求 0 件。相対・絶対・リンクの境界、外部オリジン、MIME、容量とヘッダー注入拒否の実ファイル試験も合格した。ネイティブ Windows の同じ操作は新しい候補の CI で確認する。

明示応答後の Windows 実操作では最初のモデル表示・ラベル編集・保存が成功し、同じアプリから二度目の編集画面を開くと初期化画面で停止した。保存済みの図は別プロセス・新しい WebView プロファイルで再び開いて編集後のラベルを確認できた（[比較 CI](https://github.com/ssaattww/AsciiBlazor/actions/runs/53133239830)）。この比較は同一プロセスでの失敗を合格に置き換えない。

次の候補は[WinUI 3 の公式カスタムコントローラー設定](https://learn.microsoft.com/en-us/microsoft-edge/webview2/platforms/winui3-windows-app-sdk#winappsdk-supports-custom-webview2-environments)を使い、作図画面ごとに固有の InPrivate プロファイルを作成する。名前と InPrivate を確認してから初期化し、画面終了時に確認済みの専用プロファイルだけを削除対象にする。既定のプロファイルや本体の認証情報には触れない。通信制限を変更せず、同一アプリで連続して開く検証を続ける。

別の環境インスタンスを作成した場合、[Windows 診断 CI](https://github.com/ssaattww/AsciiBlazor/actions/runs/53134979847) で同じデータフォルダーが選ばれ、WinUI の初期化通知が `COMException/0x8007139F` となり、Core が取得できなかった。Microsoft の [WebView2Feedback #5356](https://github.com/MicrosoftEdge/WebView2Feedback/issues/5356) に報告された同じ失敗と一致する。[MAUI の Windows Blazor ハンドラー](https://github.com/dotnet/maui/blob/main/src/BlazorWebView/src/Maui/Windows/BlazorWebViewHandler.Windows.cs) はネイティブ WinUI WebView2 を公開するため、その Core が持つ環境ハンドルだけを利用する。図編集画面の固有 InPrivate プロファイル、名前照合、通信制限、保存条件は維持する。初回と連続再開の成立は次の Windows CI で判定する。

## 空の図を再編集する操作

Windows の実アプリ試験で既存図の編集・保存・同一プロセスからの再開と取消、新規図・文書末尾への挿入が成功した。次の再起動直後だけ図のクリックから原文編集へ入った。固定版エディターで白紙を実際に保存すると `width="1px" height="1px" viewBox="0 0 1 1"` の透明 SVG だった。

同じ SVG と `:imagesdir: ./assets/` を使った Chromium の文書編集面で、クリック対象の寸法が 1×1 CSS ピクセル、整数座標の中心が画像の外の DIV に当たり、図の編集要求 0 件で原文入力欄が開くことを再現した。編集モデルを含む 1×1 SVG の場合のみ、文書編集面に「図を編集」ボタンを出す。共有用 HTML の SVG サイズと元ファイル、通常の画像と非空図はそのままにする。

実際のマウスと Enter キーで新しいボタン（試験環境で 68×25 CSS ピクセル）を選ぶと、それぞれ正しい `./assets/blank.drawio.svg` への編集要求が 1 件発生し、原文入力欄は開かなかった。取消後もボタンを使え、可視図への更新後はボタンが消える。C# の画像読み込みとブラウザーの挿入・再開回帰を実行した。Windows の再起動後の空図操作は更新したネイティブ CI 試験で確認する。

![空の図の編集操作（Chromium）](empty-figure-handle.png)

保存の反映後に原文を Enter で開き Esc で戻った場合、未保存の挿入ブロックが保持していた旧パーサー描画から 1×1 の画像が復元されることも再現した。図の保存は原文を変えないため、同じ参照の解析済み描画にも保存結果を反映する。原文・履歴・別の画像はそのままにする。実際の公式出力（日本語を含む 162×82 と透明な 1×1）で、空→可視図→取消→空→取消→可視図の各操作後に原文の Enter/Esc を試し、画像寸法とボタンの表示が正しいことを確認した。原文の Undo/Redo と最新の HTML 出力も試験した。
