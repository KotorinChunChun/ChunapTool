# 訂正版の作成と検証

軽微な不具合・配布物の不備は同じ `vX.Y.Z` ブランチで修正します。3成分版の最初の訂正は `vX.Y.Z.1`、既存の4成分版は直前に公開した第4成分を1つ増やします。公開済み番号は再利用せず、公開前の作り直しは同じ番号で続けます。機能追加や互換性変更は通常の次版です。

## ローカル検証

通常のビルドは現在の製品版を使います。訂正版の試作は次のように指定できます。ソースの版・製品定義を更新せず、生成物の版だけを指定します。これは番号の予約や公開を行いません。

```powershell
pwsh -File dev/scripts/build.ps1 -Version 0.1.3.1
pwsh -File dev/scripts/package.ps1 -Version 0.1.3.1 -RunId correction-candidate
pwsh -File dev/scripts/test-corrected-versions.ps1
```

出力と生ログは現行版の `dev/history/vX.Y.Z/logs/<実行識別子>/` に置きます。既存の配布出力は上書きしません。同じソースで中断した試験は、同じ `-RunId` と `-Resume` を指定すると完成済みZIPの台帳・ハッシュを再確認して再開します。ソースを変更した場合は新しいRunIdで配布物から作り直してください。通常の引数なし起動は画面表示、`--startup` は無表示です。試験は専用の `--instance` と `--settings-dir` を使い、利用者の設定や正式導入には触れません。

配布ZIP名、EXEのファイル版、CLI、タイトル、管理IPC、同梱 `tool.json` と `ChunapTool-portable.json` に同じ版を使います。初回版 `0.1.3` のWindowsファイル版は `0.1.3.0`、訂正版 `0.1.3.1` は `0.1.3.1` です。第4成分0・先頭0付き・範囲外の配布番号は拒否します。

## 実際に訂正公開するとき

公開は別途の明示指示を受けてから行います。共通手順の正本は [KotorinToysの訂正公開手順](https://github.com/KotorinChunChun/KotorinToys/blob/main/docs/development/corrected-releases.md) です。

1. 旧Release本文、タグ、通常版・開発版の区分を控え、同じ系列・区分の旧Releaseを先に取り下げます。旧Gitタグは保持します。
2. 親の `config/withdrawn-releases.json` と公開索引を更新して、旧版が候補から消えたことを確認します。これは親リポジトリ側の作業です。
3. 製品・CLI・テストのVersionと `tool.json` を確定した訂正版へ揃えます。修正は同じ系列ブランチで行い、将来版のためmainにも反映します。生成するAssemblyVersion/FileVersionはVersionへ追従します。
4. 共通Inno方式では親の4成分対応済みスクリプトでsetupと製品別配布台帳を作ります。CLIの4ファイルも同梱し、実際の配布物で署名状態・SHA-256、初回導入・上書き更新・版検出・データ保持を検証します。
5. [共通テンプレート](https://github.com/KotorinChunChun/KotorinToys/blob/main/docs/development/release-notes-template.md)に沿って訂正後の仕様と配布情報を記載します。通常版・開発版を引き継ぎ、Windowsインストーラーを添付するときは [Edge向けダウンロード手順](https://github.com/KotorinChunChun/KotorinToys/blob/main/docs/github-release-download-edge.md) を本文に含めます。
6. 新タグのReleaseを公開して索引を更新し、GitHubとKotorinToysで訂正版が選ばれることを確認します。4成分非MSIX版の初回公開前には、親の対応版が利用者へ届いていることも確認します。

## 製品固有の保持条件

製品IDは `chunap-tool`、Inno AppIdは `KotorinToys.ChunapTool` のままです。ChunapToolはInnoとポータブルZIPで配布し、MSIXやPublisherの変更はありません。未署名配布を署名済みと扱わず、署名を導入する場合は別途確認します。

設定・プリセットは導入先外の `%LOCALAPPDATA%\KotorinToys\ChunapTool\settings.json` を維持します。設定スキーマは1、版番号変更による移行やリセットは行いません。Undo履歴は実行中のみで、更新に伴う終了をまたいでは保持しません。

隔離試験での設定・プリセット保持は、実インストール・上書き・削除・署名・公開索引の確認を代替しません。これらは実公開時に確認します。
