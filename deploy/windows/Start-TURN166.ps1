[CmdletBinding()]
param([switch]$Apply,[switch]$Stop,[switch]$Restart,[switch]$RelayOnly)
$ErrorActionPreference='Stop'
$target='C:\3TView-TURN166'
$runtime='C:\3TView-IIS443'
$private=Join-Path $runtime 'private'
$original='C:\3TView-Server166\app\ThreeTView.Signaling.exe'
$p2p='C:\3TView-P2P166\app\ThreeTView.Signaling.exe'
$binary=Join-Path $target 'app\ThreeTView.Signaling.exe'
$pidFile=Join-Path $private 'backend.pid'
$config=Join-Path $private 'backend-cloudflare.json'
$tokenFile=Join-Path $private 'cloudflare-turn.token'
if($PSScriptRoot -ne $target){throw 'Extract to C:\3TView-TURN166; do not overwrite old deployments.'}
Write-Host 'PLAN: separate Cloudflare TURN UDP signaling backend on existing loopback 18081.'
Write-Host 'No IIS binding/firewall/trust/policy/.NET changes. Original apps/config/state preserved.'
Write-Host 'Token is entered locally and stored ONLY in protected server private directory.'
Write-Host 'API probe issues short-lived credentials; later relay traffic may incur Cloudflare usage charges.'
Write-Host 'Policy: P2P-first with TURN fallback (relayOnly=false). Pass -RelayOnly only for relay qualification.'
if($Restart){
    if($Apply -or $Stop){throw 'Use -Restart alone or -Apply/-Stop, not both.'}
    if(!(Test-Path -LiteralPath $config) -or !(Test-Path -LiteralPath $tokenFile)){throw 'No existing TURN publication to restart.'}
    if((Read-Host 'Restart ONLY the TURN backend with its existing config? Type RESTART-TURN') -cne 'RESTART-TURN'){return}
    $listeners=@(Get-NetTCPConnection -State Listen -LocalPort 18081 -ErrorAction SilentlyContinue)
    if($listeners.Count -ne 1 -or $listeners[0].LocalAddress -ne '127.0.0.1' -or !(Test-Path -LiteralPath $pidFile) -or $listeners[0].OwningProcess -ne [int][IO.File]::ReadAllText($pidFile)){throw 'Backend PID/listener mismatch.'}
    $current=Get-Process -Id $listeners[0].OwningProcess
    if($current.Path -ne $binary){throw 'Backend executable mismatch.'}
    & $binary --validate-config $config
    if($LASTEXITCODE -ne 0){throw 'Config validation failed; running backend untouched.'}
    $current.Kill();if(!$current.WaitForExit(10000)){throw 'Backend did not exit.'}
    $child=$null
    try{
        $saved=[Environment]::GetEnvironmentVariable('NOVA_SIGNAL_CONFIG','Process')
        try{
            $env:NOVA_SIGNAL_CONFIG=$config
            $stamp=[DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss-fff')
            $child=Start-Process -FilePath $binary -WorkingDirectory (Join-Path $target 'app') -WindowStyle Hidden -PassThru `
                -RedirectStandardOutput (Join-Path $private ('turn-'+$stamp+'.stdout.log')) `
                -RedirectStandardError (Join-Path $private ('turn-'+$stamp+'.stderr.log'))
            [IO.File]::WriteAllText($pidFile,[string]$child.Id)
        }finally{[Environment]::SetEnvironmentVariable('NOVA_SIGNAL_CONFIG',$saved,'Process')}
        $ready=$false
        for($attempt=0;$attempt -lt 30;$attempt++){
            if($child.HasExited){throw 'TURN backend exited; inspect private logs locally.'}
            $bound=@(Get-NetTCPConnection -State Listen -LocalPort 18081 -ErrorAction SilentlyContinue)
            if($bound.Count -eq 1 -and $bound[0].LocalAddress -eq '127.0.0.1' -and $bound[0].OwningProcess -eq $child.Id){
                try{$health=Invoke-RestMethod -Uri 'http://127.0.0.1:18081/ready' -TimeoutSec 2;if($health.status -eq 'ready' -and $health.persistence -eq 'persistent' -and $health.iceMode -eq 'cloudflare-udp'){$ready=$true;break}}catch{}
            }
            Start-Sleep -Milliseconds 250
        }
        if(!$ready){throw 'Restarted backend readiness failed.'}
        Write-Host 'TURN_BACKEND_RESTARTED. Existing config interpreted as edited; no IIS/firewall/trust changes.'
    }catch{
        if($child -and !$child.HasExited){try{$child.Kill();$child.WaitForExit(10000)}catch{}}
        Write-Warning 'Restart failed; config preserved. If 18081 stays down, start original signaling with C:\3TView-Setup443\Run-IIS443.ps1.'
        throw
    }finally{if($child){$child.Dispose()}}
    return
}
if(!$Apply){Write-Host 'PLAN ONLY. -Apply requires manual START-TURN approval; -Apply -Stop stops only this backend.';return}
$manifest=Get-Content -LiteralPath (Join-Path $target 'PAYLOAD.json') -Raw | ConvertFrom-Json
foreach($file in $manifest.files){
    $path=[IO.Path]::GetFullPath((Join-Path $target $file.path))
    if(!$path.StartsWith($target+'\',[StringComparison]::OrdinalIgnoreCase) -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $file.sha256){throw 'Payload hash/path mismatch.'}
}
$owner=$null;$child=$null
try {
    $listeners=@(Get-NetTCPConnection -State Listen -LocalPort 18081 -ErrorAction SilentlyContinue)
    if($listeners.Count -gt 1){throw 'Ambiguous backend ownership.'}
    if($listeners.Count){
        if($listeners[0].LocalAddress -ne '127.0.0.1' -or !(Test-Path -LiteralPath $pidFile) -or $listeners[0].OwningProcess -ne [int][IO.File]::ReadAllText($pidFile)){throw 'Backend PID/listener mismatch.'}
        $owner=Get-Process -Id $listeners[0].OwningProcess
        if($owner.Path -notin @($original,$p2p,$binary)){throw 'Backend executable mismatch.'}
    }
    if($Stop){
        if(!$owner -or $owner.Path -ne $binary){throw 'No owned TURN backend to stop.'}
        if((Read-Host 'Stop ONLY TURN backend? Type STOP-TURN') -cne 'STOP-TURN'){return}
        $owner.Kill();if(!$owner.WaitForExit(10000)){throw 'Backend did not exit.'}
        Write-Host 'TURN backend stopped; original app/config preserved.';return
    }
    if($owner -and $owner.Path -eq $binary){throw 'TURN backend already running. Do not duplicate.'}
    if((Test-Path -LiteralPath $config) -or (Test-Path -LiteralPath $tokenFile)){throw 'TURN config/token already exists. Stop for review; no overwrite.'}
    $acl=Get-Acl -LiteralPath $private
    $allowed=@([Security.Principal.WindowsIdentity]::GetCurrent().User.Value,'S-1-5-18','S-1-5-32-544')
    if(!$acl.AreAccessRulesProtected){throw 'Private directory inheritance must be protected.'}
    foreach($rule in $acl.Access){if($rule.AccessControlType -eq 'Allow' -and $rule.IdentityReference.Translate([Security.Principal.SecurityIdentifier]).Value -notin $allowed){throw 'Private directory ACL rejected.'}}
    # Same persistent device directory, never run two writers concurrently.
    $base=Join-Path $private 'backend.json'
    if($owner -and $owner.Path -eq $p2p){$base=Join-Path $private 'backend-p2p.json'}
    $settings=Get-Content -LiteralPath $base -Raw | ConvertFrom-Json
    if(!$settings.behindProxy -or $settings.listenAddress -ne '127.0.0.1' -or $settings.port -ne 18081 -or !$settings.enableDesktopEnrollment -or $settings.allowLegacyCredentials -or
        @($settings.trustedProxies).Count -ne 1 -or $settings.trustedProxies[0] -ne '127.0.0.1' -or
        ![IO.Path]::IsPathRooted($settings.stateDirectory) -or !(Test-Path -LiteralPath $settings.stateDirectory -PathType Container)){throw 'Original backend security/state rejected.'}
    if($settings.cloudflareTurn -or ($settings.ice -and @($settings.ice.turnUrls).Count)){throw 'Existing relay configuration present; refuse to overwrite.'}
    if((Read-Host 'Probe Cloudflare and replace ONLY 18081 backend, disconnecting its sessions? Type START-TURN') -cne 'START-TURN'){return}
    $keyId=(Read-Host 'Turn Token ID (32 hex; NOT the account ID)').Trim()
    if($keyId -notmatch '^[a-fA-F0-9]{32}$'){throw 'TURN key ID format rejected.'}
    $secure=Read-Host 'TURN API Token (local only; never send to chat)' -AsSecureString
    $pointer=[IntPtr]::Zero;$secret=$null
    try {
        $pointer=[Runtime.InteropServices.Marshal]::SecureStringToGlobalAllocUnicode($secure)
        $secret=[Runtime.InteropServices.Marshal]::PtrToStringUni($pointer).Trim()
        if($secret -notmatch '^[a-fA-F0-9]{64}$'){throw 'TURN API token format rejected.'}
        $stream=[IO.File]::Open($tokenFile,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
        try{$bytes=[Text.Encoding]::ASCII.GetBytes($secret);$stream.Write($bytes,0,$bytes.Length);[Array]::Clear($bytes,0,$bytes.Length)}finally{$stream.Dispose()}
    }finally{if($pointer -ne [IntPtr]::Zero){[Runtime.InteropServices.Marshal]::ZeroFreeGlobalAllocUnicode($pointer)};$secure.Dispose();$secret=$null}
    $settings|Add-Member -NotePropertyName ice -NotePropertyValue $null -Force
    $settings|Add-Member -NotePropertyName cloudflareTurn -NotePropertyValue @{keyId=$keyId;apiTokenFile=$tokenFile;relayOnly=[bool]$RelayOnly} -Force
    $stream=[IO.File]::Open($config,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
    try{$bytes=[Text.UTF8Encoding]::new($false).GetBytes(($settings|ConvertTo-Json -Depth 20));$stream.Write($bytes,0,$bytes.Length)}finally{$stream.Dispose()}
    & $binary --validate-config $config
    if($LASTEXITCODE -ne 0){throw 'Config validation failed; old backend untouched.'}
    & $binary --probe-cloudflare $config
    if($LASTEXITCODE -ne 0){throw 'Cloudflare API probe failed; old backend untouched. Keep private files, stop for review.'}
    if($owner){$owner.Kill();if(!$owner.WaitForExit(10000)){throw 'Old backend did not exit.'}}
    $saved=[Environment]::GetEnvironmentVariable('NOVA_SIGNAL_CONFIG','Process')
    try {
        $env:NOVA_SIGNAL_CONFIG=$config
        $stamp=[DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss-fff')
        $child=Start-Process -FilePath $binary -WorkingDirectory (Join-Path $target 'app') -WindowStyle Hidden -PassThru `
            -RedirectStandardOutput (Join-Path $private ('turn-'+$stamp+'.stdout.log')) `
            -RedirectStandardError (Join-Path $private ('turn-'+$stamp+'.stderr.log'))
        [IO.File]::WriteAllText($pidFile,[string]$child.Id)
    }finally{[Environment]::SetEnvironmentVariable('NOVA_SIGNAL_CONFIG',$saved,'Process')}
    $ready=$false
    for($attempt=0;$attempt -lt 30;$attempt++){
        if($child.HasExited){throw 'TURN backend exited; inspect private logs locally.'}
        $bound=@(Get-NetTCPConnection -State Listen -LocalPort 18081 -ErrorAction SilentlyContinue)
        if($bound.Count -eq 1 -and $bound[0].LocalAddress -eq '127.0.0.1' -and $bound[0].OwningProcess -eq $child.Id){
            try{$health=Invoke-RestMethod -Uri 'http://127.0.0.1:18081/ready' -TimeoutSec 2;if($health.status -eq 'ready' -and $health.persistence -eq 'persistent' -and $health.iceMode -eq 'cloudflare-udp'){$ready=$true;break}}catch{}
        }
        Start-Sleep -Milliseconds 250
    }
    if(!$ready){throw 'New backend readiness failed.'}
    Write-Host 'CLOUDFLARE_BACKEND_READY. No IIS/firewall/trust changes. Check public health, then operator-approved video.'
    Write-Host 'Credential issuance is NOT TURN allocation/video acceptance. Long-term key remains server-only.'
}catch{
    if($child){try{if(!$child.HasExited){$child.Kill();[void]$child.WaitForExit(10000)}}catch{}}
    Write-Warning 'Stop for review; original binary/config retained. If 18081 was stopped, restore original signaling with C:\3TView-Setup443\Run-IIS443.ps1.'
    throw
}finally{if($owner){$owner.Dispose()};if($child){$child.Dispose()}}
