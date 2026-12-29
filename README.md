# AsciiBlazor

AsciiDoc の編集・閲覧用デスクトップアプリケーションです。設計書などの技術文書の執筆と、ソースコードの範囲引用に対応します。

- [仕様書](docs/specification.md)
- [開発工程](docs/phases-status.md)
- [作業一覧](docs/tasks-status.md)

初版の対象は Windows です。

## 開発版の実行（Windows）

.NET 10 SDK と MAUI Windows ワークロードが必要です。

```powershell
dotnet workload install maui-windows
dotnet run --project src/AsciiBlazor/AsciiBlazor.csproj -f net10.0-windows10.0.19041.0
```

起動基盤の段階では、ホーム画面と「AsciiBlazor について」を表示できます。
