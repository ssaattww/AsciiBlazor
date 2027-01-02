# 表生成の実MAUI計測

この比較は旧iframeフォームを含む [#54計測版](https://github.com/ssaattww/AsciiBlazor/commit/942b580fe4c19b98cb343dbbd4c503efa33a53da) に固定して再現する。浅いクローンでは対象コミットを先に取得する。現在のRazor表設定の実操作はWindows CIとWASM CIで確認する。

目的は、C#の純計算だけを速くすることと、実アプリで表の確定操作が速くなることを区別すること。

Windowsで.NET 10とMAUI Windowsワークロードが利用可能な状態で、リポジトリルートから次を実行する。

```powershell
./tests/Measure-EditingInterop.ps1
```

GitHub Actionsの `Editing interop benchmark` は必要なときに手動実行する。通常のWindows CIと配布用アプリは変更しない。試験はコミット済みのソースを一時フォルダに展開し、そこだけに試験用ルートと生成方式の切替を追加してMAUIを別ビルドする。試験が終了したら自分の一時ビルドを片付ける。

- 既存JS方式とC#試作方式を、同じBlazorWebView、同じ編集フレームと表フォーム、同じAsciidoctorによる再描画で比較する。
- フォームを確定するクリックから期待行列のDOMを得るまでと、次のアニメーションフレームまでを別々に記録。実際の画面ピクセルの表示時刻とは区別する。
- C#の試作方式は確定時のMessageChannel、`invokeMethodAsync`、結果の転送を通る。C#内の計算時間と親フレーム内の往復時間は別に記録し、引数と結果のJSONのバイト数と呼出回数も記録する。バイト数はWebView通信プロトコル全体の計測値と区別する。
- 新規2×2/32×32、見出しと空白のある表の拡張3×3/32×32と縮小1×1。4回暖機後、交互に各30回。生成した原文の完全一致と要求した行列数を毎回確認する。検出予定の呼出はJS方式0、C#方式1。
- 結果は `artifacts/verification/editing-interop.json`。全標本を保存し、中央値（偶数標本では中央2値の平均）・p95（nearest rank）を比較できる。4回の暖機は除外するため初回起動時間は測定対象外。試験用アプリの配布物は公開しない。

この試作は逐次の確定操作の計測専用。方式を採用する場合、確定ボタンの重複発火、遅延応答、フォーカス離脱、別文書への切替、Undo/Redoの同時操作に対して、古い応答を無視する製品上の取り決めと検証を別途加える。

Cloudで確認した範囲：純C#試作の作成・拡縮10ケースの期待原文一致、同じ編集フォームとMessageChannelを使うブラウザ試験の5ケース（各方式2標本）の原文・行列数・呼出数一致。後者のdotnet側は事前に実行したC#の結果を使う代替ホストなので、そこで得た通信時間は実MAUIの値として扱わない。

Windowsでの実MAUI計測は[CI 52971402702](https://github.com/ssaattww/AsciiBlazor/actions/runs/52971402702)で5ケース・両方式各30標本を確認した。結果と採否は[計測レポート](../../reports/issue-54-editing-boundary.md)に記録した。
