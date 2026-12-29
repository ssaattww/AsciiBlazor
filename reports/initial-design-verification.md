# 初期設計文書の確認

2026-12-29、クラウド Linux で初期文書を作成。

- ローカル相対 Markdown リンク 11/11 解決。
- `architecture.dio.svg` と `rendering-flow.dio.svg`：SVG XML と埋め込み mxfile を読み込み、各8頂点（題名含む）、6接続、接続先・ID整合を確認。
- Inkscape で2図の独立SVG画像化に成功。両図を目視し、日本語ラベル、矢印、収まりを確認。
- 公式 Draw.io の固定 Web アプリおよび Chromium Headless Shell の既存配置を確認できなかったため、Draw.io によるモデル再描画と編集往復は未検証。後続の設計レビューで確認する。
- .NET 10 の検証用単独スクリプトで XML とリンクを照合した。SDK の暗黙の ILCompiler 10.0.12 に NU1903 警告が出た。検証スクリプトのみで、製品依存には含めていない。
- 実装、Windows 実動、製品の CI、独立最終レビューは未実施。初期設計文書と計画のレビュー対象。
