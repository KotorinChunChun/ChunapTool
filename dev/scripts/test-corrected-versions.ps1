param([string]$RunId = ('corrections-' + [guid]::NewGuid().ToString('N')), [switch]$Resume)
$ErrorActionPreference = 'Stop'
if ($RunId -notmatch '^[A-Za-z0-9_-]+$') { throw '実行識別子が不正です。' }
$root = Split-Path (Split-Path $PSScriptRoot)
$current = (Get-Content (Join-Path $root 'tool.json') -Raw | ConvertFrom-Json).version
. (Join-Path $PSScriptRoot 'version.ps1')
foreach ($valid in @('0.1.3','0.1.3.1','0.1.3.10')) { Assert-ChunapVersion $valid }
foreach ($invalid in @('0.1','0.1.3.0','0.1.3.01','0.1.3.1.1','0.1.3-beta','0.1.65535')) {
    $rejected = $false
    try { Assert-ChunapVersion $invalid } catch { $rejected = $true }
    if (-not $rejected) { throw "不正な版を受理しました: $invalid" }
}
$record = Join-Path $root "dev/history/v$current/logs/$RunId"
if ((Test-Path $record) -and -not $Resume) { throw '既存試験は上書きしません。再開は-Resumeを指定してください。' }
New-Item -ItemType Directory $record -Force | Out-Null
$settings = Join-Path $record 'settings'
$parsed = [version]$current
$series = $parsed.ToString(3)
$next = [Math]::Max(0, $parsed.Revision) + 1
$versions = @($current, "$series.$next", "$series.$($next + 1)")
$results = @()
foreach ($version in $versions) {
    $packageId = "$RunId-" + $version.Replace('.', '-')
    if (-not ($Resume -and (Test-Path (Join-Path $root "dev/history/v$current/logs/$packageId/ChunapTool-portable.json")))) {
        & (Join-Path $PSScriptRoot 'package.ps1') -Version $version -RunId $packageId
    }
    $packageRun = Join-Path $root "dev/history/v$current/logs/$packageId"
    $payload = Join-Path $packageRun 'package/ChunapTool'
    $cli = Join-Path $payload 'chunap.exe'
    $definition = Get-Content (Join-Path $payload 'tool.json') -Raw | ConvertFrom-Json
    $manifest = Get-Content (Join-Path $packageRun 'ChunapTool-portable.json') -Raw | ConvertFrom-Json
    if ($definition.version -cne $version -or $manifest.version -cne $version -or
        $definition.appId -cne 'KotorinToys.ChunapTool' -or $manifest.appId -cne $definition.appId -or
        $manifest.sha256 -ne (Get-FileHash (Join-Path $packageRun $manifest.file)).Hash.ToLowerInvariant()) { throw '製品定義・台帳・SHA-256の不一致' }
    $build = Join-Path $record "tests-$version"
    & dotnet build (Join-Path $root 'tests/ChunapTool.Tests/ChunapTool.Tests.csproj') -c Release "-p:Version=$version" --artifacts-path $build --nologo
    if ($LASTEXITCODE) { throw '検証ビルド失敗' }
    $test = Join-Path $build 'bin/ChunapTool.Tests/release/ChunapTool.Tests.exe'
    $contract = & $test --version-contract | ConvertFrom-Json
    if ($LASTEXITCODE -or $contract.version -cne $version -or $contract.title -cne "ChunapTool - ver $version") { throw '表示版の不一致' }
    & $test --management-tests (Join-Path $record "ipc-$version") | Tee-Object (Join-Path $record "ipc-$version.log") -Append
    if ($LASTEXITCODE) { throw '管理IPC検証失敗' }
    if ($version -eq $current -and -not (Test-Path (Join-Path $settings 'settings.json'))) {
        & $cli config set gui.autoRead false --settings-dir $settings --json | Out-Null
        if ($LASTEXITCODE) { throw '隔離設定の保存失敗' }
        & $cli preset add 保持検証 --width 704 --height 396 --settings-dir $settings --json | Out-Null
        if ($LASTEXITCODE) { throw '隔離プリセットの保存失敗' }
    }
    $instance = 'correction-' + [guid]::NewGuid().ToString('N')
    $app = Start-Process (Join-Path $payload 'ChunapTool.exe') -ArgumentList @('--startup','--instance',$instance,'--settings-dir',$settings) -WindowStyle Hidden -PassThru
    function Request([string]$Command) {
        $pipeName = 'KotorinToys.' + [Security.Principal.WindowsIdentity]::GetCurrent().User.Value + '.chunap-tool.' + $instance
        $pipe = [IO.Pipes.NamedPipeClientStream]::new('.', $pipeName, [IO.Pipes.PipeDirection]::InOut)
        try {
            $pipe.Connect(30000)
            $writer = [IO.StreamWriter]::new($pipe); $writer.AutoFlush = $true
            $reader = [IO.StreamReader]::new($pipe)
            $writer.WriteLine((@{command=$Command;expectedPid=$app.Id;requestId='correction-test'} | ConvertTo-Json -Compress))
            $pending = $reader.ReadLineAsync()
            if (-not $pending.Wait(5000)) { throw '管理IPC応答のタイムアウト' }
            return ($pending.Result | ConvertFrom-Json)
        } finally { $pipe.Dispose() }
    }
    try {
        $status = Request status
        $app.Refresh()
        if ($status.version -cne $version -or -not $status.ready -or $app.MainWindowHandle -ne 0) { throw '実GUIの管理版・無表示起動が不一致' }
        if ((Request stop).result -ne 'accepted' -or -not $app.WaitForExit(5000)) { throw '正常停止失敗' }
    } finally {
        if (-not $app.HasExited) { [void]$app.CloseMainWindow(); if (-not $app.WaitForExit(5000)) { $app.Kill(); $app.WaitForExit() } }
        $app.Dispose()
    }
    $config = & $cli config get --settings-dir $settings --json | ConvertFrom-Json
    if ($LASTEXITCODE -or $config.values.'gui.autoRead' -ne $false) { throw '設定を保持しませんでした' }
    $presets = & $cli preset list --settings-dir $settings --json | ConvertFrom-Json
    if ($LASTEXITCODE -or @($presets.presets | Where-Object name -eq '保持検証').Count -ne 1) { throw 'プリセットを保持しませんでした' }
    $results += @{version=$version;title=$contract.title;ipc=$status.version;settingsPreserved=$true;appId=$definition.appId;sha256=$manifest.sha256}
    $results | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $record 'results.json') -Encoding utf8
    Write-Output "成功: $version の配布・表示・IPC・設定保持"
}
if ((Get-Content (Join-Path $root 'tool.json') -Raw | ConvertFrom-Json).version -cne $current) { throw '現行版が変化しました' }
