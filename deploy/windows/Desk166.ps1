[CmdletBinding()]
param(
    [ValidateSet('Plan','Apply','Rollback','Start','Verify')][string]$Action = 'Plan',
    [string]$Config
)
$ErrorActionPreference = 'Stop'
$private = 'C:\3TView-IIS443\private'
$sql = Join-Path $private 'support-settings.json'
$record = Join-Path $private 'desk166-switch.json'
$pidFile = Join-Path $private 'backend.pid'
$newExe = Join-Path $PSScriptRoot 'app\ThreeTView.Signaling.exe'
$env:NOVA_SUPPORT_CONFIG = $sql
$local = 'http://127.0.0.1:18081'

function Get-StaffListener {
    $ports = @(Get-NetTCPConnection -State Listen -LocalPort 18081 -ErrorAction SilentlyContinue)
    if (!$ports.Count) { return $null }
    if ($ports.Count -ne 1 -or $ports[0].LocalAddress -ne '127.0.0.1') { throw 'Unexpected listener. No switch.' }
    $p = Get-Process -Id $ports[0].OwningProcess
    if ([IO.Path]::GetFileName($p.Path) -ne 'ThreeTView.Signaling.exe') { throw 'Unknown process.' }
    return $p
}
function Test-StaffReady([string]$base, [bool]$requireStaff) {
    $health = Invoke-RestMethod "$base/health" -TimeoutSec 5 -MaximumRedirection 0
    if ($health.service -ne 'ThreeTView signaling' -or $health.status -ne 'ok' -or $health.protocol -ne 2) { throw 'Health failed.' }
    if ($requireStaff -and $health.supportDesk -ne 1) { throw "Desk protocol not enabled." }
    if ($requireStaff -and $health.supportPresence -ne 1) { throw 'Staff protocol not enabled.' }
}
function Start-StaffBackend([string]$exe,[string]$configFile,[bool]$staffMode) {
    if (Get-StaffListener) { throw 'Port still in use.' }
    $env:NOVA_SIGNAL_CONFIG = $configFile
    $log = Join-Path $private ('staff-' + [Guid]::NewGuid().ToString('N'))
    $p = Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe -Parent) -WindowStyle Hidden -PassThru -RedirectStandardOutput "$log.out" -RedirectStandardError "$log.err"
    try {
        foreach ($i in 1..50) {
            if ($p.HasExited) { throw "Backend stopped. Inspect $log.err locally." }
            Start-Sleep -Milliseconds 350
            $listener = Get-StaffListener
            if ($null -ne $listener -and $listener.Id -eq $p.Id) {
                Test-StaffReady $local $staffMode
                $ready = Invoke-RestMethod "$local/ready" -TimeoutSec 5
                if ($ready.status -ne 'ready' -or $ready.persistence -ne 'persistent') { throw 'Readiness failed.' }
                [IO.File]::WriteAllText($pidFile,[string]$p.Id)
                Write-Host "READY PID=$($p.Id) Staff=$staffMode"
                return
            }
        }
        throw 'Startup timeout.'
    } catch {
        if (!$p.HasExited) { $p.Kill(); [void]$p.WaitForExit(10000) }
        throw
    }
}

if ($Action -eq 'Verify') {
    Test-StaffReady $local $true
    Test-StaffReady 'https://3tview.ezsoft.vn' $true
    Write-Host 'LOCAL_AND_PUBLIC_DESK_OK'
    exit 0
}
if (!(Test-Path -LiteralPath $private -PathType Container)) { throw 'Private IIS directory not found.' }
$acl = Get-Acl -LiteralPath $private
$allowed = @([Security.Principal.WindowsIdentity]::GetCurrent().User.Value,'S-1-5-18','S-1-5-32-544')
if (!$acl.AreAccessRulesProtected) { throw 'Check private folder ACL.' }
foreach ($rule in $acl.Access) {
    if ($rule.AccessControlType -eq 'Allow' -and $rule.IdentityReference.Translate([Security.Principal.SecurityIdentifier]).Value -notin $allowed) { throw 'Private folder has unexpected permissions.' }
}
$owner = Get-StaffListener
if ($owner) { Write-Host "CURRENT PID=$($owner.Id) EXE=$($owner.Path)" }
if ($Action -eq 'Start' -or $Action -eq 'Rollback') {
    $saved = Get-Content -LiteralPath $record -Raw -Encoding UTF8 | ConvertFrom-Json
    $Config = $saved.config
    if ($saved.newExe -ne $newExe) { throw 'Wrong package folder.' }
    if ($Action -eq 'Start' -and $owner) { throw 'Already listening.' }
}
if (!$Config) { throw 'Pass -Config with the active NOVA_SIGNAL_CONFIG path.' }
$Config = (Resolve-Path -LiteralPath $Config).Path
if (!$Config.StartsWith($private + '\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Expected config in private folder.' }
$cfg = Get-Content -LiteralPath $Config -Raw -Encoding UTF8 | ConvertFrom-Json
if ($cfg.port -ne 18081 -or $cfg.listenAddress -ne '127.0.0.1' -or $cfg.behindProxy -ne $true) { throw 'Unexpected proxy configuration.' }
if ($Action -ne 'Rollback') {
    & $newExe --validate-config $Config
    if ($LASTEXITCODE -ne 0) { throw 'Existing config is not compatible.' }
    & $newExe --check-desk $sql
    if ($LASTEXITCODE -ne 0) { throw 'SQL or desk validation failed. No switch.' }
}
if ($Action -eq 'Start') { Start-StaffBackend $newExe $Config $true; exit 0 }
if ($Action -eq 'Rollback') {
    if (!(Test-Path -LiteralPath $saved.oldExe -PathType Leaf)) { throw 'Missing rollback executable.' }
    if (!$owner) { Start-StaffBackend $saved.oldExe $Config $false; exit 0 }
    if ($owner.Path -ne $newExe) { throw 'Not running this package.' }
} else {
    if (!$owner -or $owner.Path -eq $newExe) { throw 'Expected previous backend.' }
    if (Test-Path -LiteralPath $record) { throw 'Switch record exists, review before proceeding.' }
}
if ([int][IO.File]::ReadAllText($pidFile) -ne $owner.Id) { throw 'PID file mismatch.' }
if (Get-CimInstance Win32_Service -Filter "ProcessId=$($owner.Id)") { throw 'Managed service: use its service manager instead.' }
$ready = Invoke-RestMethod "$local/ready" -TimeoutSec 5
if ($ready.persistence -ne 'persistent' -or $ready.status -ne 'ready' -or $null -eq $ready.peers) { throw 'Backend not ready.' }
Write-Host "PEERS=$($ready.peers) CONFIG=$Config"
if ($Action -eq 'Plan') { Write-Host 'PLAN_OK. No switch.'; exit 0 }
if ($ready.peers -ne 0) { throw 'Close desktop connections before switching.' }
if ((Read-Host "Type $Action to confirm the brief signaling interruption") -cne $Action) { exit 1 }
$ready = Invoke-RestMethod "$local/ready" -TimeoutSec 5
if ($ready.peers -ne 0 -or $owner.HasExited -or (Get-StaffListener).Id -ne $owner.Id) { throw 'Backend changed or busy.' }
$old = $owner.Path
if ($Action -eq 'Apply') {
    @{oldExe=$old;newExe=$newExe;config=$Config} | ConvertTo-Json | Set-Content -LiteralPath $record -Encoding UTF8
}
$owner.Kill()
if (!$owner.WaitForExit(10000)) { throw 'Backend stop timeout.' }
if ($Action -eq 'Rollback') { Start-StaffBackend $saved.oldExe $Config $false; exit 0 }
try { Start-StaffBackend $newExe $Config $true }
catch {
    Write-Warning 'New backend failed. Attempting previous executable with unchanged state.'
    Start-StaffBackend $old $Config $false
    throw
}
Write-Host 'Run -Action Verify, then test staff login and watch.'

