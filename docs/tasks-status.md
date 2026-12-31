# 作業一覧

[仕様書](specification.md) | [開発工程](phases-status.md)

| 作業 | 工程 | 完了条件（利用者から確認できる結果） | 状態 |
| --- | --- | --- | --- |
| TASK-001 | P01 | 仕様書、工程・作業一覧を取り込む | 完了 |
| TASK-002 | P01 | .NET 10 MAUI + Blazor アプリを Windows で起動できる | 完了 |
| TASK-003 | P01 | Asciidoctor.js による代表構文の変換結果を表示できる | [完了](../reports/issue-5-sample-preview.md) |
| TASK-004 | P02 | 単独ファイルを開き標準構文を閲覧できる | [完了](../reports/issue-7-file-preview.md) |
| TASK-005 | P02 | SVG、.dio.svg、PNG、JPEG を文書内に表示できる | [完了](../reports/issue-9-local-images.md) |
| TASK-006 | P03 | ローカル引用の行・タグ範囲だけを表示できる | [完了](../reports/issue-11-local-quotes.md) |
| TASK-007 | P03 | GitHub URL から固定 SHA のコードを引用し再取得できる | [完了](../reports/issue-13-github-quotes.md) |
| TASK-008 | P03 | 登録した資格情報で非公開コードを引用し、資格情報が文書・HTML・ログに含まれない | [完了（実アカウント未検証）](../reports/issue-15-github-auth.md) |
| TASK-009 | P03 | リポジトリ・版・ファイル・範囲を画面から選びプレビューできる。本体の引用プラグイン登録口を利用する | [完了](../reports/issue-18-quote-plugin-picker.md) |
| TASK-010 | P04 | HTML を保存し、プレビューと同じ本文・図・引用を閲覧できる | [完了](../reports/issue-20-html-export.md) |
| TASK-011 | P05 | ソース表示への切替、編集、.adoc 保存、再読込ができる | [完了](../reports/issue-23-source-editing.md) |
| TASK-012 | P05 | 対応する書式を直接編集し、未編集部・未対応記法が保持される | [完了](../reports/issue-25-visual-editing.md) |
| TASK-013 | P05 | 表の通常テキストセルと自文書の引用本文を直接編集・保存できる | [完了](../reports/issue-27-table-quote-editing.md) |
| TASK-014 | P06 | フォルダ内の文書・画像を一覧し、対象文書を開き保存できる | [完了](../reports/issue-29-folder-workspace.md) |
| TASK-015 | P07 | Windows の実アプリで仕様を検証し、レビューと初版公開判断を行う | [技術受入完了・初版配布判断待ち](../reports/issue-22-desktop-menu.md) |
| TASK-016 | P05 | 選択要素の構文を直接・GUIで変更し、要素を追加して保存できる | [実装・Windows検証](../reports/issue-32-element-syntax.md) |
| TASK-017 | P05 | [Issue #34](https://github.com/ssaattww/AsciiBlazor/issues/34)：クリックした文字位置で編集、Enter で段落分割、現在位置で見出し追加、フォーカス移動、取消・やり直し、保存再読込。IME と未編集範囲も確認 | [完了（実OSの日本語IME未検証）](../reports/issue-34-live-editing.md) |
| TASK-018 | P08 | [Issue #17](https://github.com/ssaattww/AsciiBlazor/issues/17)：外部引用プラグインDLLを追加・無効化・再導入し、GitHub 機能を個別に配布できる | [検証記録](../reports/issue-17-installed-quote-plugins.md) |
| TASK-019 | P03 | [Issue #46](https://github.com/ssaattww/AsciiBlazor/issues/46)：GitHubの引用にOwner別の資格情報を使用する | [Owner別認証](../reports/issue-46-owner-credentials.md)・[旧共通トークンの削除（#48）](../reports/issue-48-legacy-token.md) |
| TASK-020 | P08 | [#44](https://github.com/ssaattww/AsciiBlazor/issues/44)・[#55](https://github.com/ssaattww/AsciiBlazor/issues/55)：引用と文書内のコードを色分けし、選んだ行にマーカーを表示する | [検証記録](../reports/issue-44-code-highlighting.md) |

検証・レビューの結果は reports/ に記録する。技術要件を守り、各作業の具体的な実装方式は対応範囲に合わせて決める。
