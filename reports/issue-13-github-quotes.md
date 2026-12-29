# TASK-007 公開 GitHub のコード引用

対象は [Issue #13](https://github.com/ssaattww/AsciiBlazor/issues/13)・[PR #14](https://github.com/ssaattww/AsciiBlazor/pull/14)。公開リポジトリの URL を貼り、保存した文書を別の時点に開いても同じ版を表示する。

| 確認対象 | 確認方法・結果 |
| --- | --- |
| 行、範囲、タグ | 変更できる2版の HTTP テストデータで、単一行・両端を含む範囲・タグと複数タグを既存の抽出処理で確認。スラッシュを含むブランチ、完全 SHA、plain 表示の URL を含む。 |
| 保存後のブランチ更新 | main が A を指す状態で A の7行目を保存し、main を B に移す。保存済みの引用は A のコードのまま。新規貼り付けだけが B のコードになった。A が取得不能の場合は引用元と理由を表示し、main の検索回数は増えなかった。 |
| 文書の変更 | BOM・改行・本文を保持して追記。別の変更が先に入った場合は、元の文書を維持して再読込を案内する。 |
| 変換 | 実際の Asciidoctor.js と DOM で、固定 URL と1行の指定が維持され、引用内の記号がコードの文字として表示されることを確認。 |
| Windows 実アプリ | [CI 52491831742](https://github.com/ssaattww/AsciiBlazor/actions/runs/52491831742/job/162391648745) でファイル選択 → main の #L7 URL 入力 → 表示 → 保存 → 別文書 → 再読込を実行。40桁 SHA と行、画面のコードを照合し、旧 PR #4 の固定引用も表示できた。実入力欄の UI Automation ValuePattern で入力し値を照合した。クリップボードのキーボード操作はフォーカス確認ができず未検証。 |

[利用者が指定したリンク](https://github.com/ssaattww/AsciiBlazor/blob/main/src/AsciiBlazor/MainPage.xaml.cs#L7)の対象は `public MainPage()`。この行は比較した2版で同じため、これだけでは固定性の証明にならない。[PR #4 の元コミットの README 20行目](https://github.com/ssaattww/AsciiBlazor/blob/eb68b3b31680983680b207faf9056040ab1ec767/README.md?plain=1#L20)は「起動基盤の段階では」で始まり、[比較時の main の同じ行](https://github.com/ssaattww/AsciiBlazor/blob/ba5aefba9535041ce64d9c948fb87afa434f9a73/README.md?plain=1#L20)は「ホームで『サンプルを表示』」の説明。両方を実際に読み分けた。これはこのコミットが調査時点で取得できたという証拠であり、ホスティングの永久保存を保証するものではない。

## 検証結果

実装版 `4e0e36ae56fe24c6f603fba5ec0b80f4fe0af4f8` の Windows CI 全工程成功。ローカル引用15件・境界2件・画像11件・GitHub 固定版の一連のテスト、実アプリ操作、Edge の4文書の全 DOM 検証を確認した。初回CIは WebView2 入力欄のフォーカス所有確認で中断し、対象欄の実入力と値の読み戻しを行う CI テストへ修正した。製品コードの変更はない。通常レビュー・再レビューの必須指摘0件。FA780 の実アプリ操作は今回の検証範囲外。

GitHub 認証とリポジトリ選択画面は TASK-008・009 で扱う。
