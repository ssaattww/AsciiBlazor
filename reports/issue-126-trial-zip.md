# #126　試用 ZIP の通常起動検証

対象は Windows CI が利用者向けに保管する `asciiblazor-windows-test-build`。publish 直後のディレクトリでの操作試験は維持し、それとは別に次の経路を検証する。

1. 同一 run の artifact ID から ZIP を取得し、SHA-256 と対象コミット（PR の先端と CI が checkout したコミットを区別）を記録する。書込可能な別フォルダに全体を展開する。
2. 展開した `AsciiBlazor.exe` にローカル文書のパスを渡して起動する。アプリのテスト用 WebView2 プロファイルやアクセシビリティ引数を設定せず、相対参照の画像が実際に描画されたことを画面で確認する。
3. 画面から本文を変更・保存し、ディスク上の結果と、同じ文書を別プロセスで開き直したときの本文・画像の両方を照合する。
4. 実行時の Windows トークンとランタイム、対象 ZIP と照合結果、アプリ画面を証拠に残す。途中で失敗した場合はその操作を特定できる形で CI を失敗させる。

GitHub-hosted Windows には開発 SDK がある。SDK のない一般利用者 PC での確認、正式版のタグ・配布の判断は親 #37 で扱う。

## 試用 ZIP を使った実測（PR 先端 `46d2921`）

[Windows run 53274915457](https://github.com/ssaattww/AsciiBlazor/actions/runs/53274915457) の PR 検証用 checkout は `eba012a`。試用 artifact `18457300635` の SHA-256 は `0ae5038aed4f40374467ee62a9d4cd2ba68fac8f56d05368031c09d7f31282b8` で、別ランナーが取得した ZIP と一致した。

- [試用 ZIP ジョブ](https://github.com/ssaattww/AsciiBlazor/actions/runs/53274915457/job/164988809030) 成功。PID 1252 で開いて編集・保存した資料を PID 9196 で再読込。証拠 artifact `18457281711` の2枚の画面で本文が「Startup body」から「Saved body」へ変わり、相対 SVG が両方とも赤い 30 × 10 px として表示された。
- 両プロセスの実行トークンは昇格済み。ZIP に同梱した CoreCLR（ファイル版 10,0,1626,57010）とシステムの WebView2 158.0.4370.61 を使用。ランナーには SDK が12本あり、一般権限または SDK 未導入環境での動作は親 #37 の確認事項。
- 同 run の既存 Edge 履歴フォーカステストは失敗したため、Windows 全体の結果は失敗。試用 ZIP ジョブの合格と区別する。
