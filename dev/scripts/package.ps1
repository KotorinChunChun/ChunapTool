param(
    [string]$Version,
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9_-]*$')]
    [string]$RunId = (Get-Date -Format 'yyyyMMdd-HHmmss')
)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path (Split-Path $PSScriptRoot)
$projectFile = Join-Path $projectRoot 'src/ChunapTool/ChunapTool.csproj'
[xml]$project = Get-Content -LiteralPath $projectFile -Raw
$baseVersion = [string]$project.Project.PropertyGroup.Version
. (Join-Path $PSScriptRoot 'version.ps1')
if (-not $Version) { $Version = $baseVersion }
Assert-ChunapVersion $Version

$runDirectory = Join-Path $projectRoot "dev/history/v$baseVersion/logs/$RunId"
$packageDirectory = Join-Path $runDirectory 'package'
if (Test-Path -LiteralPath $packageDirectory) { throw '既存の配布物は上書きしません。別のRunIdを指定してください。' }
$publishDirectory = Join-Path $packageDirectory 'ChunapTool'
New-Item -ItemType Directory -Path $publishDirectory -Force | Out-Null
dotnet publish $projectFile -c Release -r win-x64 --self-contained true `
    --artifacts-path (Join-Path $runDirectory 'build') -p:DebugType=None -p:DebugSymbols=false "-p:Version=$Version" `
    -o $publishDirectory --nologo 2>&1 | Tee-Object -FilePath (Join-Path $runDirectory 'publish.log') | Out-Host
if ($LASTEXITCODE) { throw '配布用ビルドに失敗しました。' }
# コマンドライン（chunap.exe）を同じフォルダーへ発行し、GUIとランタイムを共有する。
$cliProjectFile = Join-Path $projectRoot 'src/ChunapTool.Cli/ChunapTool.Cli.csproj'
dotnet publish $cliProjectFile -c Release -r win-x64 --self-contained true `
    --artifacts-path (Join-Path $runDirectory 'build') -p:DebugType=None -p:DebugSymbols=false "-p:Version=$Version" `
    -o $publishDirectory --nologo 2>&1 | Tee-Object -FilePath (Join-Path $runDirectory 'publish-cli.log') | Out-Host
if ($LASTEXITCODE) { throw 'コマンドラインの配布用ビルドに失敗しました。' }
foreach ($name in @('ChunapTool.exe', 'ChunapTool.dll', 'chunap.exe', 'chunap.dll', 'coreclr.dll', 'hostfxr.dll', 'System.Windows.Forms.dll')) {
    if (-not (Test-Path -LiteralPath (Join-Path $publishDirectory $name))) { throw "配布ファイルが不足しています: $name" }
}
foreach ($exe in @('ChunapTool.exe', 'chunap.exe')) {
    $exeVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $publishDirectory $exe)).FileVersion
    if ([version]$exeVersion -ne [version]::new(([version]$Version).Major, ([version]$Version).Minor, ([version]$Version).Build, [Math]::Max(0, ([version]$Version).Revision))) { throw "配布EXEのバージョンが一致しません: $exe" }
}
# 発行したCLIが起動でき、製品と同じ版を返すことを確かめる（ウィンドウは操作しない）。
$cliVersion = (& (Join-Path $publishDirectory 'chunap.exe') version --json | ConvertFrom-Json).version
if ($LASTEXITCODE -or $cliVersion -ne $version) { throw "chunap.exeの版を確認できません: $cliVersion" }
$runtimeConfig = Get-Content -LiteralPath (Join-Path $publishDirectory 'ChunapTool.runtimeconfig.json') -Raw | ConvertFrom-Json
$assets = Get-Content -LiteralPath (Join-Path $runDirectory 'build/obj/ChunapTool/project.assets.json') -Raw | ConvertFrom-Json
foreach ($framework in $runtimeConfig.runtimeOptions.includedFrameworks) {
    $packageId = $framework.name.ToLowerInvariant() + '.runtime.win-x64'
    $runtimePackage = $assets.packageFolders.PSObject.Properties.Name |
        ForEach-Object { Join-Path $_ "$packageId/$($framework.version)" } |
        Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    if (-not $runtimePackage) { throw "ランタイムのライセンスが見つかりません: $packageId" }
    $noticesDirectory = Join-Path $publishDirectory "licenses/$($framework.name)"
    New-Item -ItemType Directory -Path $noticesDirectory -Force | Out-Null
    $licenses = @(Get-ChildItem -LiteralPath $runtimePackage -File | Where-Object Name -Match '^LICENSE(\.TXT)?$')
    if (-not $licenses.Count) { throw "ランタイムのライセンスが不足しています: $packageId" }
    foreach ($license in $licenses) { Copy-Item -LiteralPath $license.FullName -Destination $noticesDirectory }
    $notices = Join-Path $runtimePackage 'THIRD-PARTY-NOTICES.TXT'
    if (Test-Path -LiteralPath $notices) { Copy-Item -LiteralPath $notices -Destination $noticesDirectory }
}
$definition = Get-Content (Join-Path $projectRoot 'tool.json') -Raw | ConvertFrom-Json
if ($definition.version -ne $baseVersion -or $definition.appId -ne 'KotorinToys.ChunapTool') { throw '製品定義と現行版が一致しません。' }
$definition.version = $Version
if ($Version -cne $baseVersion) { $definition.distributionStatus = 'unpublished' }
$definition | ConvertTo-Json -Depth 10 | Set-Content (Join-Path $publishDirectory 'tool.json') -Encoding utf8
Copy-Item -LiteralPath (Join-Path $projectRoot 'LICENSE') -Destination (Join-Path $publishDirectory 'LICENSE')
Copy-Item -LiteralPath (Join-Path $projectRoot 'docs/guide.md') -Destination (Join-Path $publishDirectory '利用ガイド.md')
@"
ChunapTool v$version ポータブル版

Windows 11 x64向け。.NET 10ランタイムを同梱しています。
ZIPをすべて展開し、ChunapTool.exeを起動してください。
既に起動している場合は、終了してから新版を起動してください。
インストールやPython・FFmpegの導入は不要です。

同じフォルダーのchunap.exeは、位置・サイズ・最大化・プリセット・設定を
操作できるコマンドラインです（chunap help で使い方を表示）。
設定とプリセットは %LOCALAPPDATA%\KotorinToys\ChunapTool\settings.json に保存します。

詳しい操作は「利用ガイド.md」を参照してください。
未署名の配布物です。SHA256SUMS.txtでZIPのハッシュを照合できます。
インストーラー版とKotorinToys本体からの導入はGitHub Releasesのsetupを使用してください。
"@ | Set-Content -LiteralPath (Join-Path $publishDirectory 'はじめに.txt') -Encoding utf8
$archive = Join-Path $runDirectory "ChunapTool-$version-win-x64.zip"
Compress-Archive -LiteralPath $publishDirectory -DestinationPath $archive -CompressionLevel Optimal
$digest = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
"$digest  $([IO.Path]::GetFileName($archive))" | Set-Content -LiteralPath (Join-Path $runDirectory 'SHA256SUMS.txt') -Encoding utf8
Write-Output "配布ZIP: $archive"
Write-Output "SHA-256: $digest"

[ordered]@{schemaVersion=1; id=$definition.id; appId=$definition.appId; version=$Version; kind='portable'; distributionStatus='unpublished'; file=[IO.Path]::GetFileName($archive); sha256=$digest} | ConvertTo-Json | Set-Content (Join-Path $runDirectory 'ChunapTool-portable.json') -Encoding utf8