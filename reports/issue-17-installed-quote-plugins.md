# Issue #17：引用プラグインをDLL単位で導入する

## 変更と使い方

従来は引用機能を本体へ再コンパイルしていた。今回から、ホストと同じ契約版で作られたDLLを利用者が配置し、一覧で有効にすると、次回起動時にその取得処理・引用画面・設定画面を登録する。GitHub DLLは既定で同梱し、個別にも入れ替えられる。[導入手順と信頼境界](../docs/specification.md#引用プラグイン)を参照。

| 対象 | 確認する利用者側の結果 |
| --- | --- |
| 別配布のGitHub DLL | 有効時は同じ認証設定・引用画面が開く。一覧から外したとき、DLLが無いとき、破損時はローカル引用が読める。再導入すると設定・引用画面が戻る。 |
| 別の作者を想定した[サンプルDLL](../tests/ExampleQuotePlugin/) | ホストから実装型を参照せず、表示した入力画面を使ってコードをプレビュー・保存・再読込できる。 |
| 固定引用・資格情報 | 公開・模擬認証付きの取得、固定 SHA、行・タグ範囲、非公開の可能性を伝える HTML 書き出し確認を維持する。 |
| Windowsでの導入 | CIで配布ZIPを展開し、無効・欠落で文書を編集して保存し、単体ZIPを展開して同じ本体を再起動する。使い捨ての資格情報を設定・削除し、既存のGUI経路を実行する。 |

## 再現と証拠

クラウド Linux、.NET SDK 10.0.405 の Release で以下を実行した。

```sh
dotnet run --project tests/DocumentImageChecks -c Release
dotnet run --project tests/DocumentQuoteChecks -c Release
dotnet publish tests/QuoteHostChecks -c Release -o /tmp/quote-host-check
dotnet /tmp/quote-host-check/QuoteHostChecks.dll src/AsciiBlazor.GitHub/bin/Release/net10.0/AsciiBlazor.GitHub.dll
```

- 画像・フォルダ3群、文書・引用等14群が成功。認証付き取得はダミーの応答と資格情報を使用した。
- 同じ発行ターゲットで `plugins/ExampleQuotePlugin.dll` が生成され、別DLLから引用画面・取得処理の登録、保存・再読込が成功した。GitHub DLLの追加・無効・欠落・破損・復元、設定と入力画面の表示、HTMLの共有確認も成功した。
- 通常レビューで、登録の遅延解決時に依存不足があると正常な引用機能も表示できなくなる問題が見つかった。異常DLL単独と、正常GitHub DLLとの混在（両方の登録順）で、異常モジュールだけを除外し、正常な機能・ローカル引用の保存・再読込が成功した。
- Windows 固有の検証はPRの [Windows app ワークフロー](../.github/workflows/windows-ci.yml) が対象。クラウドLinuxの結果は、Windows実アプリや実非公開アカウントでの検証とは区別する。新しい正式リリース、OS上のプラグイン隔離、プラグイン自動更新は対象外。
