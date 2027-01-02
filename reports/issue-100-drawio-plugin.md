# Draw.io の個別導入（#100）

[仕様と配布境界](../docs/specification.md#ローカル図の直接編集) ／ [ユーザーの導入手順](../README.md#図を編集する) ／ [PR #117・Windows CI](https://github.com/ssaattww/AsciiBlazor/pull/117/checks)

| 確認した経路 | 環境・結果 |
| --- | --- |
| 公式 v33.0.9 の取得 → 照合 → ローカル展開 → 同じ場所に再実行 | 実装 `72ce3e9`、Linux・.NET 10.0.405（C# セットアップの管理ビルド）。SHA-256 `21e68f4e4d480c6913541ca11021229d6647d9eb64cd18fb19e8e88b48e33b53` と一致。3,307ファイル、公式 README・LICENSE・エディター本体を確認。2回目は存在しないアーカイブを指定しても既存の導入を認識した。 |
| 同意なし／ハッシュ不一致 | 同じ環境でそれぞれ終了コード 2／1。いずれも有効な資産や一時展開物を残さなかった。 |
| 個別 ZIP → SDK を呼ばない Windows x64 導入 → 図の編集 | Windows CI の `Exercise the locally installed official draw.io editor` が確認する。有効一覧に名前があるのに DLL がない状態で、一般画像と図を表示し、文書編集・保存・HTML 出力を確認。その後ホストに生成 ZIP だけを展開し、ネイティブ EXE を直接起動する。公式資産導入前、保存・再編集・取消、新規作図、無効化後の表示を同じホストで比較する。実行結果は対象コミットの Checks、画面は `asciiblazor-windows-verification` の `drawio-windows-*.png` を参照。 |

セットアップが接続するのは初回の公式資産取得時。編集時は従来と同じローカル WebView2 経路で、ブリッジは専用のローカル配信元と CSP を確認した後に図モデルを渡す。この変更は編集 UI、SVG の保存形式、WASM の表示、正式リリース（#37）から独立する。個人の Windows 実機は未確認。
