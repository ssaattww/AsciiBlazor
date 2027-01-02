# プラグイン有効一覧の並行保存（#128）

## 現象と調査対象
Windows CI [53275116445](https://github.com/ssaattww/AsciiBlazor/actions/runs/53275116445) と [53277392188](https://github.com/ssaattww/AsciiBlazor/actions/runs/53277392188) で、別ウィンドウ相当の管理インスタンスが異なるプラグインを無効化すると、enabled.txt の置換が UnauthorizedAccessException で失敗した。どちらも 20 回の並行保存テスト内。失敗ログからファイルを開いていた主体までは特定できない。

## 合格条件
- 別々の管理画面から同時に保存しても、成功した変更はどちらも残る。競合で拒否された変更と無関係な行は元のまま。
- 一覧表示と保存が重なっても、不完全な有効一覧を表示しない。保存は同一ディレクトリ内の一時ファイルからの原子的置換を維持する。
- 保存先を開けない場合は理由を通知し、元データを保持する。既存のリンク拒否と外部プロセスとの排他を維持する。

既存の QuoteHostChecks の二者同時保存・ロック保持・置換失敗を残し、実際の共有モードとロック取得前後のアクセスで再現条件を切り分ける。製品変更と Windows CI の結果はこの記録に追記する。

## 検証で判明したこと
- 3件目の [Windows CI 53278580122](https://github.com/ssaattww/AsciiBlazor/actions/runs/53278580122) も、一覧表示や起動処理を伴わない2インスタンスの無効化で同じ行が失敗した。
- [.NET の Windows 実装](https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/System.Private.CoreLib/src/System/IO/FileSystem.Windows.cs) は、通常のファイルでも LinkTarget の判定でメタデータ用ハンドルを一時的に開く。削除共有も許可している。
- 製品変更前の [Windows CI 53278469884](https://github.com/ssaattww/AsciiBlazor/actions/runs/53278469884/job/164995446294) で同じアクセス権・共有・フラグのハンドルを固定し、同じディレクトリのファイルで比較した。保持中は File.Move が UnauthorizedAccessException（0x80070005）になり、新旧ファイルの内容は保持された。解放後は置換できた。元の3件の失敗時にどのハンドルが開いていたかは未採取。
- 変更前は別の更新者が .manager.lock を取る前に enabled.txt のメタデータを調べる区間があった。変更後は各更新者が先に保存ディレクトリとロックファイルを検査し、排他取得後に enabled.txt を検査する。原子的置換、リンク拒否、外部ロックの競合通知は維持する。
- 対象は管理画面同士の更新。表示・起動は従来どおり書き込み権限を要求しない。第三者によるファイル使用やアクセス権エラーは引き続き呼び出し元に伝える。
