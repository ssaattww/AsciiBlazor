# Windows 初版：メニューと文書領域の受け入れ確認

[Issue #22](https://github.com/ssaattww/AsciiBlazor/issues/22) ／ [PR #31・検証状況](https://github.com/ssaattww/AsciiBlazor/pull/31/checks)

メニューはタイトルバー直下の1行に固定し、文書は右端・下端まで使う。フォルダを開くと左に一覧が加わる。「挿入 → コード引用」で引用を追加し、「設定 → 引用元の設定」で登録済みプラグインの設定を開く。

## 実装前後

以前の Windows 実画面でも5つの見出しと全幅の表示を確認できた。一方、開いたメニューの末尾から Tab で次の見出しへ移動しても前のメニューが画面を覆い、矢印キーでは項目を選べなかった。今回は配置を維持し、メニューを離れた時点で閉じるようにした。展開中は左右キーで見出し、上下キーで有効な項目を切り替え、Enter で実行、Esc で見出しへ戻れる。

## Windows CI の操作と証拠

同じ EXE を起動し、実ファイルを使って操作する。PR の Windows app ジョブから成果物 `asciiblazor-windows-verification` を取得できる。

| 確認対象 | 実際の操作と合格条件 | 成果物 |
| --- | --- | --- |
| 上部メニュー | 通常幅で開閉しても本文の寸法を保持。Esc の後、Space で同じ見出しを開ける | `windowed.png`、`menu-open.png` |
| 狭い幅 | 設定の項目から Tab でヘルプへ移る。ヘルプの項目が画面内に収まり、矢印と Enter で登録済み引用元の設定を開ける | `compact.png`、`compact-menu.png` |
| 本文・最大化 | 文書末尾までスクロールしても見出しが同じ位置に残る。最大化すると本文が新しい枠に追従する | `maximized.png` |
| フォルダ・画像 | 実フォルダから文書・画像を選ぶ。展開または折りたたんだ一覧の残りを本文が使う | `folder-workspace.png` |
| 執筆・保存 | 見出し、段落、表・引用を直接編集。ソース切替と保存・再読込で内容を確認 | `document-direct-edit.png`、`document-table-quote-edit.png` |
| コード引用・HTML | ローカル範囲と固定コミットの引用を表示し、保存した HTML を Edge で開いて画像・コード・本文を照合 | `export.html` |

クラウド Chromium では、幅 380 px のメニューで5つの展開領域が表示幅に収まること、矢印移動、無効項目のスキップ、Esc と領域外へのフォーカス移動を確認した。Windows 実アプリの合否は上記 CI で判定する。非公開 GitHub の確認範囲は[認証の検証記録](issue-15-github-auth.md)に従う。初版の配布は技術検証とは別に判断する。
