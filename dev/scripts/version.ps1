# 公開版は3成分、訂正版は正の第4成分。実ファイル版の上限も事前検査する。
function Assert-ChunapVersion([string]$Value) {
    if ($Value -cnotmatch '\A(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)(?:\.[1-9][0-9]*)?\z') { throw '版は3成分、または第4成分が正の4成分で指定してください。' }
    $number = $null
    if (-not [version]::TryParse($Value, [ref]$number) -or @($Value.Split('.') | Where-Object { [long]$_ -gt 65534 }).Count) { throw '版の各成分は65534以下で指定してください。' }
}