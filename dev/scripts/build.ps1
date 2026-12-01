param([string]$Version)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'version.ps1')
$baseVersion = ([xml](Get-Content (Join-Path $PSScriptRoot '../../src/ChunapTool/ChunapTool.csproj') -Raw)).Project.PropertyGroup.Version
$extra = @()
if ($Version) { Assert-ChunapVersion $Version; $extra = @("-p:Version=$Version", '--artifacts-path', (Join-Path $PSScriptRoot "../../dev/history/v$baseVersion/logs/build-$Version")) }
$projectRoot = Split-Path (Split-Path $PSScriptRoot)
dotnet build (Join-Path $projectRoot 'tests/ChunapTool.Tests/ChunapTool.Tests.csproj') -c Debug --nologo @extra
if ($LASTEXITCODE) { throw 'ChunapToolのビルドに失敗しました。' }
dotnet build (Join-Path $projectRoot 'src/ChunapTool.Cli/ChunapTool.Cli.csproj') -c Debug --nologo @extra
if ($LASTEXITCODE) { throw 'chunap（CLI）のビルドに失敗しました。' }
