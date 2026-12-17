[CmdletBinding()]
param([Parameter(Mandatory=$true)][ValidatePattern('^[A-Fa-f0-9]{64}$')][string]$ExpectedManifestSha256,[switch]$Apply)
$ErrorActionPreference='Stop'
$package='C:\3TView-Server166-preview129'
$private='C:\3TView-IIS443\private'
$state=Join-Path $private 'backend-state'
$config=Join-Path $private 'backend-cloudflare.json'
$pidFile=Join-Path $private 'backend.pid'
$newExe=Join-Path $package 'app\ThreeTView.Signaling.exe'
if($PSScriptRoot -ne $package){throw 'Extract ONLY to C:\3TView-Server166-preview129. No change made.'}
function NoLinks([string]$root){
    $queue=New-Object 'System.Collections.Generic.Queue[string]';$queue.Enqueue($root);$count=0
    while($queue.Count){$current=Get-Item -LiteralPath $queue.Dequeue() -Force
        if($current.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Linked file/directory rejected.'}
        if(++$count -gt 65536){throw 'Unexpected tree size; review required.'}
        if($current.PSIsContainer){foreach($item in Get-ChildItem -LiteralPath $current.FullName -Force){$queue.Enqueue($item.FullName)}}
    }
}
if((Get-Item -LiteralPath (Split-Path $private -Parent)).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Private parent is linked.'}
NoLinks $package;NoLinks $private
NoLinks $state
$acl=Get-Acl -LiteralPath $private
$allowed=@([Security.Principal.WindowsIdentity]::GetCurrent().User.Value,'S-1-5-18','S-1-5-32-544')
if(!$acl.AreAccessRulesProtected){throw 'Private directory ACL is not protected.'}
foreach($rule in $acl.Access){if($rule.AccessControlType -eq 'Allow' -and $rule.IdentityReference.Translate([Security.Principal.SecurityIdentifier]).Value -notin $allowed){throw 'Review private directory ACL before continuing.'}}
$manifestPath=Join-Path $package 'PAYLOAD.json'
if((Get-FileHash -LiteralPath $manifestPath -Algorithm SHA256).Hash -ne $ExpectedManifestSha256){throw 'Manifest SHA256 mismatch.'}
$manifest=Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
function Assert-PackageIntegrity {
$listed=@{}
foreach($file in $manifest.files){
    $path=[IO.Path]::GetFullPath((Join-Path $package $file.path))
    if(!$path.StartsWith($package+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Package path rejected.'}
    $listed[$path]=$true
    if((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $file.sha256){throw 'Package file hash mismatch.'}
}
foreach($item in Get-ChildItem -LiteralPath (Join-Path $package 'app') -File -Recurse -Force){
    if(!$listed.ContainsKey($item.FullName)){throw 'Unexpected file in app folder.'}
}
}
Assert-PackageIntegrity
if((Get-Item -LiteralPath $newExe).VersionInfo.ProductVersion.Trim() -ne '1.0.0-preview.129'){throw 'Incorrect new server version.'}
$configHash=(Get-FileHash -LiteralPath $config -Algorithm SHA256).Hash
$settings=Get-Content -LiteralPath $config -Raw | ConvertFrom-Json
if($settings.stateDirectory -ne $state -or $settings.listenAddress -ne '127.0.0.1' -or $settings.port -ne 18081 -or !$settings.cloudflareTurn){throw 'Existing private configuration differs; stop for review.'}
if($settings.cloudflareTurn.enableTlsFallback -eq $true){throw 'Unexpected TLS pilot setting.'}
if($settings.renewableSessions -ne $true -or $settings.sessionSeconds -ne 600){throw 'Pilot requires a 600-second renewable lease.'}
$raw=[IO.File]::ReadAllText($config)
$pattern=[regex]'(?i)"cloudflareTurn"\s*:\s*\{'
if($pattern.Matches($raw).Count -ne 1 -or $raw -match '"renewableCredentialSeconds"\s*:'){throw 'Review custom relay configuration.'}
$pilotJson=$pattern.Replace($raw,'$0"renewableCredentialSeconds":21600,')
if(($pilotJson|ConvertFrom-Json).cloudflareTurn.renewableCredentialSeconds -ne 21600){throw 'Relay trial settings invalid.'}
# Preview126 generated this exact private copy, changing just one field.
$matchesTrial=@(Get-ChildItem -LiteralPath $private -Directory -Filter 'before-preview126-*' | ForEach-Object {
    $candidate=Join-Path $_.FullName 'trial-cloudflare.json'
    if((Test-Path -LiteralPath $candidate -PathType Leaf) -and [IO.File]::ReadAllText($candidate) -ceq $pilotJson){$candidate}
})
if(!$matchesTrial.Count){throw 'No matching preview126 trial config. Verify active settings before update.'}
$priorTrial=$matchesTrial[0]
$priorHash=(Get-FileHash -LiteralPath $priorTrial).Hash
$listeners=@(Get-NetTCPConnection -State Listen -LocalPort 18081)
if($listeners.Count -ne 1 -or $listeners[0].LocalAddress -ne '127.0.0.1'){throw 'Expected exactly one owned loopback listener.'}
$oldPid=[int][IO.File]::ReadAllText($pidFile)
if($oldPid -ne $listeners[0].OwningProcess){throw 'Recorded PID/listener mismatch.'}
$owner=Get-Process -Id $oldPid;$oldExe=$owner.Path;$started=$owner.StartTime
if($oldExe -notmatch '^C:\\3TView-(TURN166|P2P166|Server166(-preview[0-9]+)?)\\app\\ThreeTView\.Signaling\.exe$'){throw 'Unknown current executable location; do not stop it.'}
if($oldExe -ne 'C:\3TView-Server166-preview126\app\ThreeTView.Signaling.exe' -or $owner.MainModule.FileVersionInfo.ProductVersion.Trim() -ne '1.0.0-preview.126'){throw 'Pilot only supports the reviewed preview126 backend.'}
if($oldExe -eq $newExe){throw 'Preview129 is already the active backend; no update required.'}
foreach($path in @($oldExe,(Split-Path $oldExe -Parent),(Split-Path (Split-Path $oldExe -Parent) -Parent))){if((Get-Item -LiteralPath $path).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Current backend path is linked.'}}
& $newExe --validate-config $priorTrial
if($LASTEXITCODE -ne 0){throw 'Config validation failed; running backend unchanged.'}
$seconds=if($null -eq $settings.sessionSeconds){300}else{[int]$settings.sessionSeconds}
Write-Host "CURRENT_BACKEND PID=$oldPid VERSION=$((Get-Item -LiteralPath $oldExe).VersionInfo.ProductVersion.Trim())"
Write-Host "CURRENT_EXE=$oldExe"
Write-Host "LEASE_MINUTES=$($seconds/60) (unchanged by this update)"
Write-Host 'MATCHED_PREVIEW126_CONFIG. Renewable TURN credential up to 21600 seconds. Original config unchanged.'
Write-Host 'PLAN: backup private config and quiesced state, then switch ONLY the verified loopback backend to preview129.'
Write-Host 'No IIS, TLS, firewall, trust store, TURN token, session duration, service or scheduled-task changes.'
if(!$Apply){Write-Host 'PLAN_OK. No files/processes/config changed. Review this output before running 2-CAP-NHAT.cmd.';return}
$answer=Read-Host 'Disconnect active 3TView sessions and switch backend? Type UPDATE-RENEW129'
if(([string]$answer).Trim() -cne 'UPDATE-RENEW129'){Write-Host 'CANCELLED. Current backend unchanged.';exit 2}
$lock=$null;$child=$null;$stopped=$false;$backup=$null
try{
    $lock=[IO.File]::Open((Join-Path $private 'chat-update.lock'),[IO.FileMode]::OpenOrCreate,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
    # Re-read everything that identifies the live process immediately before stopping it.
    $check=Get-Process -Id $oldPid
    $bound=@(Get-NetTCPConnection -State Listen -LocalPort 18081)
    if($check.Path -ne $oldExe -or $check.StartTime -ne $started -or $bound.Count -ne 1 -or $bound[0].LocalAddress -ne '127.0.0.1' -or $bound[0].OwningProcess -ne $oldPid -or [int][IO.File]::ReadAllText($pidFile) -ne $oldPid){throw 'Backend changed during review; nothing stopped.'}
    if((Get-FileHash -LiteralPath $config -Algorithm SHA256).Hash -ne $configHash){throw 'Config changed during update; stop for review.'}
    NoLinks $state
    $backup=Join-Path $private ('before-preview129-'+[Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $backup | Out-Null
    Copy-Item -LiteralPath $config -Destination (Join-Path $backup 'backend-cloudflare.json')
    Copy-Item -LiteralPath $pidFile -Destination (Join-Path $backup 'backend.pid')
    [IO.File]::WriteAllText((Join-Path $backup 'old-executable.txt'),$oldExe)
    $trial=Join-Path $backup 'trial-cloudflare.json'
    Copy-Item -LiteralPath $priorTrial -Destination $trial
    if((Get-FileHash -LiteralPath $trial).Hash -ne $priorHash){throw 'Private config changed.'}
    NoLinks $package
    Assert-PackageIntegrity
    & $newExe --validate-config $trial
    if($LASTEXITCODE -ne 0){throw 'Trial validation failed; existing process unchanged.'}
    if((Get-FileHash -LiteralPath $config).Hash -ne $configHash -or $owner.HasExited){throw 'Backend changed; abort.'}
    $bound=@(Get-NetTCPConnection -State Listen -LocalPort 18081)
    if($bound.Count -ne 1 -or $bound[0].LocalAddress -ne '127.0.0.1' -or $bound[0].OwningProcess -ne $oldPid -or $owner.HasExited -or $owner.StartTime -ne $started -or [int][IO.File]::ReadAllText($pidFile) -ne $oldPid){throw 'Backend identity changed.'}
    $owner.Kill();$stopped=$true
    if(!$owner.WaitForExit(10000)){throw 'Old backend has not exited.'}
    if((Get-FileHash -LiteralPath $config -Algorithm SHA256).Hash -ne $configHash){throw 'Config changed during update; stop for review.'}
    NoLinks $state
    Copy-Item -LiteralPath $state -Destination (Join-Path $backup 'backend-state') -Recurse -Force
    foreach($file in Get-ChildItem -LiteralPath $state -File -Force -Recurse){$copy=Join-Path (Join-Path $backup 'backend-state') $file.FullName.Substring($state.Length+1);if((Get-FileHash -LiteralPath $file.FullName).Hash -ne (Get-FileHash -LiteralPath $copy).Hash){throw 'State backup mismatch.'}}
    if(@(Get-NetTCPConnection -State Listen -LocalPort 18081 -ErrorAction SilentlyContinue).Count){throw 'Port taken by another process.'}
    $saved=[Environment]::GetEnvironmentVariable('NOVA_SIGNAL_CONFIG','Process')
    try{$env:NOVA_SIGNAL_CONFIG=$trial;$child=Start-Process -FilePath $newExe -WorkingDirectory (Join-Path $package 'app') -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $backup 'new.stdout.log') -RedirectStandardError (Join-Path $backup 'new.stderr.log')}
    finally{[Environment]::SetEnvironmentVariable('NOVA_SIGNAL_CONFIG',$saved,'Process')}
    $ready=$false
    for($i=0;$i -lt 60;$i++){
        if($child.HasExited){throw 'New backend exited; inspect private logs locally.'}
        $bound=@(Get-NetTCPConnection -State Listen -LocalPort 18081 -ErrorAction SilentlyContinue)
        if($bound.Count -eq 1 -and $bound[0].LocalAddress -eq '127.0.0.1' -and $bound[0].OwningProcess -eq $child.Id){try{$health=Invoke-RestMethod 'http://127.0.0.1:18081/ready' -TimeoutSec 2;if($health.status -eq 'ready' -and $health.persistence -eq 'persistent' -and $health.iceMode -eq 'cloudflare-udp'){$ready=$true;break}}catch{}}
        Start-Sleep -Milliseconds 250
    }
    if(!$ready){throw 'New backend readiness failed.'}
    [IO.File]::WriteAllText($pidFile,[string]$child.Id)
    Write-Host "PREVIEW129_BACKEND_READY PID=$($child.Id)"
    Write-Host "PILOT_CONFIG=$trial"
    Write-Host "BACKUP: $backup"
    Write-Host 'Existing websites/config/credentials preserved. Verify public health, then test a real session.'
}catch{
    if($child -and !$child.HasExited){$child.Kill();[void]$child.WaitForExit(10000)}
    if($stopped){Write-Warning "Backend stopped. Protected backup: $backup. Do not run an old binary against new state without review."}
    throw
}finally{if($lock){$lock.Dispose()};if($child){$child.Dispose()};$owner.Dispose()}
