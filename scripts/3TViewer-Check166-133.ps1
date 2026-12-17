# Read-only preflight for the preview.129 launch reported on server 166.
$ErrorActionPreference = 'Stop'
function Get-RelayFileSummary($settings) {
    $turn = $settings.cloudflareTurn
    if (!$turn -or $settings.listenAddress -ne '127.0.0.1' -or $settings.port -ne 18081) {
        throw 'unexpected configuration'
    }
    foreach ($flag in 'enableTlsFallback','relayOnly') {
        if ($turn.PSObject.Properties[$flag] -and $turn.$flag -isnot [bool]) { throw 'invalid flag' }
    }
    if ($settings.renewableSessions -isnot [bool] -or $settings.sessionSeconds -isnot [int] -and $settings.sessionSeconds -isnot [long]) {
        throw 'invalid lease'
    }
    "FILE_TLS_FALLBACK=$($turn.enableTlsFallback -eq $true)"
    "FILE_RELAY_ONLY=$($turn.relayOnly -eq $true)"
    "FILE_RENEWABLE=$($settings.renewableSessions)"
    "FILE_LEASE_SECONDS=$($settings.sessionSeconds)"
}
try {
    $step = 'LISTENER'
    $listeners = @(Get-NetTCPConnection -State Listen -LocalPort 18081)
    if ($listeners.Count -ne 1 -or $listeners[0].LocalAddress -ne '127.0.0.1') { throw 'listener' }
    $owner = Get-Process -Id $listeners[0].OwningProcess
    $step = 'SERVER_VERSION'
    $app = 'C:\3TView-Server166-preview129\app'
    if ($owner.Path -ne "$app\ThreeTView.Signaling.exe" -or
        $owner.MainModule.FileVersionInfo.ProductVersion.Trim() -ne '1.0.0-preview.129') { throw 'version' }
    $step = 'SERVER_HASH'
    if ((Get-FileHash -LiteralPath "$app\ThreeTView.Signaling.dll" -Algorithm SHA256).Hash -ne
        '7DF1E9D525B4F344CF449D34139389A224437940D64A938E6EB1F2A60577302E') { throw 'hash' }
    "SERVER=preview.129 PID=$($owner.Id)"
    $step = 'READY'
    if ((Invoke-RestMethod 'http://127.0.0.1:18081/ready' -TimeoutSec 10).status -ne 'ready') { throw 'ready' }
    'LOCAL_READY=True'
    $step = 'PUBLIC_HEALTH'
    $health = Invoke-RestMethod 'https://3tview.ezsoft.vn/health' -TimeoutSec 10 -MaximumRedirection 0
    if ($health.status -ne 'ok' -or $health.protocol -ne 2 -or $health.service -ne 'ThreeTView signaling') { throw 'health' }
    'PUBLIC_HEALTH=True'
    $step = 'PILOT_FILE'
    $file = Get-Item -LiteralPath 'C:\3TView-IIS443\private\before-preview129-9af57f2e00c6477cbd9205991a26dd71\trial-cloudflare.json'
    if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'linked' }
    $summary = Get-RelayFileSummary (Get-Content -LiteralPath $file.FullName -Raw -Encoding UTF8 | ConvertFrom-Json)
    if ($owner.HasExited) { throw 'process changed' }
    $summary
    "SAME_REPORTED_PID=$($owner.Id -eq 29488)"
    "FILE_CHANGED_AFTER_START=$($file.LastWriteTimeUtc -gt $owner.StartTime.ToUniversalTime())"
    'CHECK_OK. File settings only. Live TLS grant and video not tested. No changes made.'
} catch {
    Write-Output "CHECK_FAILED stage=$step. No changes made."
    exit 1
}
