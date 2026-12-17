[CmdletBinding()]
param([switch]$Apply,[Parameter(Mandatory=$true)][ValidatePattern('^[A-Fa-f0-9]{64}$')][string]$ExpectedManifestSha256)
$ErrorActionPreference='Stop'
$package='C:\3TView-Server166-preview39'
$private='C:\3TView-IIS443\private'
$state=Join-Path $private 'backend-state'
$config=Join-Path $private 'backend-cloudflare.json'
$pidFile=Join-Path $private 'backend.pid'
$newExe=Join-Path $package 'app\ThreeTView.Signaling.exe'
if($PSScriptRoot -ne 'C:\3TView-UpdateContinuous-preview39'){throw 'Extract updater ONLY to C:\3TView-UpdateContinuous-preview39. No change made.'}
function New-ContinuousConfiguration([string]$Json) {
    $value=$Json | ConvertFrom-Json -ErrorAction Stop
    if($null -eq $value -or $value.GetType() -ne [System.Management.Automation.PSCustomObject]){throw 'Expected a configuration object.'}
    $original=$Json | ConvertFrom-Json
    if($value.liveControlHandoff -eq $true){throw 'Live control handoff and renewal cannot be combined.'}
    if($value.enableDesktopEnrollment -ne $true -or $value.allowLegacyCredentials -ne $false -or [string]::IsNullOrWhiteSpace($value.stateDirectory)){throw 'Persistent product enrollment with legacy credentials disabled is required.'}
    $seconds=if($null -eq $value.sessionSeconds){300}else{[int]$value.sessionSeconds}
    if($seconds -lt 60 -or $seconds -gt 3600){throw 'Lease interval must remain 60..3600 seconds.'}
    $value | Add-Member -NotePropertyName renewableSessions -NotePropertyValue $true -Force
    $result=$value | ConvertTo-Json -Depth 64
    $roundTrip=$result | ConvertFrom-Json
    foreach($property in $original.PSObject.Properties){
        if($property.Name -eq 'renewableSessions'){continue}
        $before=ConvertTo-Json -InputObject $property.Value -Depth 64 -Compress
        $after=ConvertTo-Json -InputObject $roundTrip.($property.Name) -Depth 64 -Compress
        if($before -cne $after){throw 'An unrelated configuration value changed; nothing stopped.'}
    }
    return $result
}
function NoLinks([string]$root){
    $queue=New-Object 'System.Collections.Generic.Queue[string]';$queue.Enqueue($root);$count=0
    while($queue.Count){$current=Get-Item -LiteralPath $queue.Dequeue() -Force
        if($current.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Linked file/directory rejected.'}
        if(++$count -gt 65536){throw 'Unexpected tree size; review required.'}
        if($current.PSIsContainer){foreach($item in Get-ChildItem -LiteralPath $current.FullName -Force){$queue.Enqueue($item.FullName)}}
    }
}
NoLinks $PSScriptRoot;NoLinks $package;NoLinks $private
$acl=Get-Acl -LiteralPath $private
$allowed=@([Security.Principal.WindowsIdentity]::GetCurrent().User.Value,'S-1-5-18','S-1-5-32-544')
if(!$acl.AreAccessRulesProtected){throw 'Private directory ACL is not protected.'}
foreach($rule in $acl.Access){if($rule.AccessControlType -eq 'Allow' -and $rule.IdentityReference.Translate([Security.Principal.SecurityIdentifier]).Value -notin $allowed){throw 'Review private directory ACL before continuing.'}}
$manifestPath=Join-Path $package 'PAYLOAD.json'
if((Get-FileHash -LiteralPath $manifestPath -Algorithm SHA256).Hash -ne $ExpectedManifestSha256){throw 'Manifest SHA256 mismatch.'}
$manifest=Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
foreach($file in $manifest.files){
    $path=[IO.Path]::GetFullPath((Join-Path $package $file.path))
    if(!$path.StartsWith($package+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Package path rejected.'}
    if((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $file.sha256){throw 'Package file hash mismatch.'}
}
if((Get-Item -LiteralPath $newExe).VersionInfo.ProductVersion.Trim() -ne '1.0.0-preview.39'){throw 'Incorrect new server version.'}
$appFiles=@($manifest.files | Where-Object { $_.path -like 'app/*' } | ForEach-Object { [IO.Path]::GetFullPath((Join-Path $package $_.path)) })
foreach($item in Get-ChildItem -LiteralPath (Join-Path $package 'app') -Recurse -File -Force){if($item.FullName -notin $appFiles){throw 'Unexpected app file; stop for review.'}}
$configHash=(Get-FileHash -LiteralPath $config -Algorithm SHA256).Hash
$settings=Get-Content -LiteralPath $config -Raw | ConvertFrom-Json
if($settings.stateDirectory -ne $state -or $settings.listenAddress -ne '127.0.0.1' -or $settings.port -ne 18081 -or !$settings.cloudflareTurn){throw 'Existing private configuration differs; stop for review.'}
$listeners=@(Get-NetTCPConnection -State Listen -LocalPort 18081)
if($listeners.Count -ne 1 -or $listeners[0].LocalAddress -ne '127.0.0.1'){throw 'Expected exactly one owned loopback listener.'}
$oldPid=[int][IO.File]::ReadAllText($pidFile)
if($oldPid -ne $listeners[0].OwningProcess){throw 'Recorded PID/listener mismatch.'}
$owner=Get-Process -Id $oldPid;$oldExe=$owner.Path;$started=$owner.StartTime
if($oldExe -notmatch '^C:\\3TView-(TURN166|P2P166|Server166(-preview[0-9]+)?)\\app\\ThreeTView\.Signaling\.exe$'){throw 'Unknown current executable location; do not stop it.'}
if($oldExe -eq $newExe){throw 'Preview39 is already the active backend; stop for quota review.'}
foreach($path in @($oldExe,(Split-Path $oldExe -Parent),(Split-Path (Split-Path $oldExe -Parent) -Parent))){if((Get-Item -LiteralPath $path).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Current backend path is linked.'}}
& $newExe --validate-config $config
if($LASTEXITCODE -ne 0){throw 'Config validation failed; running backend unchanged.'}
$candidateJson=New-ContinuousConfiguration ([IO.File]::ReadAllText($config))
$seconds=if($null -eq $settings.sessionSeconds){300}else{[int]$settings.sessionSeconds}
Write-Host "CURRENT_BACKEND PID=$oldPid VERSION=$((Get-Item -LiteralPath $oldExe).VersionInfo.ProductVersion.Trim())"
Write-Host "CURRENT_EXE=$oldExe"
Write-Host "LEASE_SECONDS=$seconds (same interval; renewed only by both fresh authenticated peers before expiry)"
Write-Host 'DURATION_CHANGE: renewableSessions=true. Updated clients request continuous duration after manual Host approval.'
Write-Host 'PLAN: backup private config and quiesced state, then switch ONLY the verified loopback backend to preview39.'
Write-Host 'Only renewableSessions changes. Quotas, lease interval, IIS, TLS, firewall, trust, TURN token, services and tasks remain unchanged.'
if(!$Apply){Write-Host 'PLAN_OK. No files/processes/config changed. Review this output before running 2-CAP-NHAT.cmd.';return}
if((Read-Host 'Disconnect active 3TView sessions and enable continuous approved sessions? Type UPDATE-CONTINUOUS') -cne 'UPDATE-CONTINUOUS'){return}
$lock=$null;$child=$null;$stopped=$false;$backup=$null
try{
    $lock=[IO.File]::Open((Join-Path $private 'chat-update.lock'),[IO.FileMode]::OpenOrCreate,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
    # Re-read everything that identifies the live process immediately before stopping it.
    $check=Get-Process -Id $oldPid
    $bound=@(Get-NetTCPConnection -State Listen -LocalPort 18081)
    if($check.Path -ne $oldExe -or $check.StartTime -ne $started -or $bound.Count -ne 1 -or $bound[0].LocalAddress -ne '127.0.0.1' -or $bound[0].OwningProcess -ne $oldPid -or [int][IO.File]::ReadAllText($pidFile) -ne $oldPid){throw 'Backend changed during review; nothing stopped.'}
    if((Get-FileHash -LiteralPath $config -Algorithm SHA256).Hash -ne $configHash){throw 'Config changed during update; stop for review.'}
    NoLinks $state
    $backup=Join-Path $private ('before-preview39-'+[Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $backup | Out-Null
    Copy-Item -LiteralPath $config -Destination (Join-Path $backup 'backend-cloudflare.json')
    Copy-Item -LiteralPath $pidFile -Destination (Join-Path $backup 'backend.pid')
    [IO.File]::WriteAllText((Join-Path $backup 'old-executable.txt'),$oldExe)
    $candidate=Join-Path $backup 'candidate-preview39.json'
    [IO.File]::WriteAllText($candidate,$candidateJson,(New-Object Text.UTF8Encoding($false)))
    & $newExe --validate-config $candidate
    if($LASTEXITCODE -ne 0){throw 'Candidate config rejected; running backend unchanged.'}
    $owner.Kill();$stopped=$true
    if(!$owner.WaitForExit(10000)){throw 'Old backend has not exited.'}
    if((Get-FileHash -LiteralPath $config -Algorithm SHA256).Hash -ne $configHash){throw 'Config changed during update; stop for review.'}
    NoLinks $state
    Copy-Item -LiteralPath $state -Destination (Join-Path $backup 'backend-state') -Recurse
    foreach($file in Get-ChildItem -LiteralPath $state -File -Force -Recurse){$copy=Join-Path (Join-Path $backup 'backend-state') $file.FullName.Substring($state.Length+1);if((Get-FileHash -LiteralPath $file.FullName).Hash -ne (Get-FileHash -LiteralPath $copy).Hash){throw 'State backup mismatch.'}}
    $staged=Join-Path $private ('config-preview39-'+[Guid]::NewGuid().ToString('N')+'.json')
    [IO.File]::Copy($candidate,$staged,$false)
    # Windows PowerShell 5.1 marshals $null to an empty string for this overload.
    # Supply a real, fresh backup path; otherwise replacement throws after stop.
    [IO.File]::Replace($staged,$config,(Join-Path $backup 'config-before-replace.json'))
    $saved=[Environment]::GetEnvironmentVariable('NOVA_SIGNAL_CONFIG','Process')
    try{$env:NOVA_SIGNAL_CONFIG=$config;$child=Start-Process -FilePath $newExe -WorkingDirectory (Join-Path $package 'app') -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $backup 'new.stdout.log') -RedirectStandardError (Join-Path $backup 'new.stderr.log')}
    finally{[Environment]::SetEnvironmentVariable('NOVA_SIGNAL_CONFIG',$saved,'Process')}
    $ready=$false
    for($i=0;$i -lt 30;$i++){
        if($child.HasExited){throw 'New backend exited; inspect private logs locally.'}
        $bound=@(Get-NetTCPConnection -State Listen -LocalPort 18081 -ErrorAction SilentlyContinue)
        if($bound.Count -eq 1 -and $bound[0].LocalAddress -eq '127.0.0.1' -and $bound[0].OwningProcess -eq $child.Id){try{$health=Invoke-RestMethod 'http://127.0.0.1:18081/ready' -TimeoutSec 2;if($health.status -eq 'ready' -and $health.persistence -eq 'persistent' -and $health.iceMode -eq 'cloudflare-udp'){$ready=$true;break}}catch{}}
        Start-Sleep -Milliseconds 250
    }
    if(!$ready){throw 'New backend readiness failed.'}
    [IO.File]::WriteAllText($pidFile,[string]$child.Id)
    Write-Host "PREVIEW39_BACKEND_READY PID=$($child.Id)"
    Write-Host "BACKUP: $backup"
    Write-Host 'Continuous renewal enabled; websites/credentials/quotas/lease interval preserved. Update BOTH clients, verify health, then manually approve a session longer than 10 minutes.'
}catch{
    if($child -and !$child.HasExited){$child.Kill();[void]$child.WaitForExit(10000)}
    if($stopped){Write-Warning "Backend stopped. Protected backup: $backup. Do not run an old binary against new state without review."}
    throw
}finally{if($lock){$lock.Dispose()};if($child){$child.Dispose()};$owner.Dispose()}
