# TASK-008：GitHub の非公開コード引用

「GitHub 認証設定」で読み取り用トークンを保存すると、文書に記録された固定コミットと引用範囲をそのまま使って、権限のある非公開ファイルも取得できる。別の PC では、その利用者の閲覧権限を使用する。

| 操作 | 資格情報の扱い |
| --- | --- |
| 設定を開く | 「未登録」「登録済み」を表示。登録済みでも入力欄は空 |
| 登録・変更 | 新しい値をマスクして入力し、現在の Windows ユーザーの MAUI SecureStorage に保存 |
| ブランチを固定 | GitHub のコミット API で SHA を取得。既に完全な SHA ならそのまま利用 |
| 固定引用を開く | トークンがあるときは GitHub Contents API に固定 SHA を指定。認証ヘッダーの送信先は `https://api.github.com` のみ。未登録なら従来の公開取得経路 |
| 取得エラー | HTTP ステータスに応じて権限、版、ファイル名などの確認箇所を表示。応答本文は表示せず、リダイレクトは追跡しない |
| 削除 | Windows の保存値を取り除く。再起動・再取得時も未登録として動作 |

GitHub の [Contents API](https://docs.github.com/en/rest/repos/contents#get-repository-content) のファイル応答から指定行・タグを抽出し、引用は標準の固定 URL のまま保存する。保存済みトークンは引用、文書、プレビュー変換に渡さない。[MAUI SecureStorage（Windows）](https://learn.microsoft.com/dotnet/maui/platform-integration/storage/secure-storage?view=net-maui-10.0#platform-differences) は unpackaged アプリでも Windows のデータ保護を使う。

## 確認範囲

- クラウド、.NET SDK 10.0.401、実装 `a6e61b6`・テスト `acca706`：文書・画像の既存チェック、公開 URL／範囲／保存と再読込が成功。ダミーの HTTP 応答でトークンの一致・権限失効・削除後の匿名アクセス・固定 SHA／行／タグ・読み取り上限・エラー応答の非露出を確認した。Razor コンポーネントは Windows API を置き換えたホストでコンパイルし、警告・エラーは 0 件。
- Windows CI の実アプリ確認手順：空の GitHub-hosted ランナーでダミートークンを登録、別の値に変更、再起動後の登録状態・空のマスク入力、削除、再起動後の未登録を確認。その後、公開 URL の保存・再読込も実行する。個人 PC の資格情報を上書きしないよう、この登録試験は専用ランナーに限定する。
- 実アカウントのトークンや実際の非公開コードは使用していない。Windows 実行結果は該当コミットの CI を参照。HTML 出力と引用元選択は後続タスク。
