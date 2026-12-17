[CmdletBinding()]
param([switch]$Apply,[switch]$Stop)
$ErrorActionPreference='Stop'
# A separate executable publication; never overwrite the original 8443 app.
$target='C:\3TView-P2P166'
$runtime='C:\3TView-IIS443'
$original='C:\3TView-Server166\app\ThreeTView.Signaling.exe'
$binary=Join-Path $target 'app\ThreeTView.Signaling.exe'
$originalConfig=Join-Path $runtime 'private\backend.json'
$config=Join-Path $runtime 'private\backend-p2p.json'
$pidFile=Join-Path $runtime 'private\backend.pid'
$siteName='3TView-Signaling443'
if($PSScriptRoot -ne $target){throw 'Extract this package to C:\3TView-P2P166. Do not overwrite old deployments.'}
Write-Host 'PLAN: replace ONLY the owned loopback 18081 backend with a separate STUN-only build.'
Write-Host 'Original 8443 app/config, IIS bindings, firewall, trust store and websites stay unchanged.'
Write-Host 'Public STUN: stun.cloudflare.com:3478 UDP. No TURN fallback. Active 3TView sessions will disconnect.'
if(!$Apply){Write-Host 'PLAN ONLY. Use -Apply for a manually confirmed change, or -Apply -Stop to stop this backend.';return}
$manifest=Get-Content -LiteralPath (Join-Path $target 'PAYLOAD.json') -Raw | ConvertFrom-Json
foreach($entry in $manifest.files){
    $path=[IO.Path]::GetFullPath((Join-Path $target $entry.path))
    if(!$path.StartsWith($target+'\',[StringComparison]::OrdinalIgnoreCase) -or
        (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $entry.sha256){throw 'Package hash/path mismatch. No changes made.'}
}
Add-Type -Path "$env:windir\System32\inetsrv\Microsoft.Web.Administration.dll"
$manager=New-Object Microsoft.Web.Administration.ServerManager
$process=$null;$startedSite=$false
try {
    $site=$manager.Sites[$siteName]
    if(!$site -or $site.Applications['/'].VirtualDirectories['/'].PhysicalPath -ne (Join-Path $runtime 'site') -or
        $site.Bindings.Count -ne 1 -or $site.Bindings[0].Host -ne '3tview.ezsoft.vn' -or $site.Bindings[0].Protocol -ne 'https') {throw 'Owned IIS site mismatch.'}
    $listeners=@(Get-NetTCPConnection -State Listen -LocalPort 18081 -ErrorAction SilentlyContinue)
    if($listeners.Count -gt 1){throw 'Ambiguous listener ownership.'}
    $owner=$null
    if($listeners.Count){
        if($listeners[0].LocalAddress -ne '127.0.0.1' -or !(Test-Path -LiteralPath $pidFile) -or
            $listeners[0].OwningProcess -ne [int][IO.File]::ReadAllText($pidFile)){throw 'Existing backend ownership mismatch.'}
        $owner=Get-Process -Id $listeners[0].OwningProcess
        if($owner.Path -notin @($original,$binary)){throw 'Existing backend image mismatch. No process killed.'}
    }
    if($Stop){
        if(!$owner -or $owner.Path -ne $binary){throw 'No owned P2P backend to stop.'}
        if((Read-Host 'Stop ONLY P2P backend, disconnecting its sessions? Type STOP-P2P') -cne 'STOP-P2P'){return}
        $owner.Kill();if(!$owner.WaitForExit(10000)){throw 'Backend did not exit.'}
        Write-Host 'P2P backend stopped. Original deployment/config preserved. Run original Run-IIS443.ps1 to restore it.';return
    }
    if($owner -and $owner.Path -eq $binary){throw 'P2P backend already running. Do not launch duplicate peers.'}
    if(Test-Path -LiteralPath $config){throw 'P2P config already exists. Stop for review; do not overwrite.'}
    $settings=Get-Content -LiteralPath $originalConfig -Raw | ConvertFrom-Json
    if(!$settings.behindProxy -or $settings.listenAddress -ne '127.0.0.1' -or $settings.port -ne 18081 -or
        !$settings.enableDesktopEnrollment -or $settings.allowLegacyCredentials -or
        @($settings.trustedProxies).Count -ne 1 -or $settings.trustedProxies[0] -ne '127.0.0.1' -or
        ![IO.Path]::IsPathRooted($settings.stateDirectory) -or !(Test-Path -LiteralPath $settings.stateDirectory -PathType Container)) {throw 'Original security/persistence configuration rejected.'}
    if($null -ne $settings.ice){throw 'Existing ICE configuration present; refuse to replace possible TURN settings.'}
    $privateAcl=Get-Acl -LiteralPath (Join-Path $runtime 'private')
    $allowed=@([Security.Principal.WindowsIdentity]::GetCurrent().User.Value,'S-1-5-18','S-1-5-32-544')
    foreach($rule in $privateAcl.Access){
        if($rule.AccessControlType -eq 'Allow' -and $rule.IdentityReference.Translate([Security.Principal.SecurityIdentifier]).Value -notin $allowed){throw 'Private directory grants another principal access; stop for ACL review.'}
    }
    if(!$privateAcl.AreAccessRulesProtected){throw 'Private directory must have protected inheritance.'}
    if((Read-Host 'Pause ONLY 3TView loopback backend and enable public STUN? Type START-P2P') -cne 'START-P2P'){return}
    # Save only in the existing restricted private directory. Preserve state and
    # original config; no token, PFX or secret is packaged or displayed.
    $settings | Add-Member -NotePropertyName ice -NotePropertyValue @{
        stunUrls=@('stun:stun.cloudflare.com:3478');turnUrls=@();turnSecret=''
    } -Force
    $bytes=[Text.UTF8Encoding]::new($false).GetBytes(($settings | ConvertTo-Json -Depth 20))
    $stream=[IO.File]::Open($config,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
    try{$stream.Write($bytes,0,$bytes.Length)}finally{$stream.Dispose()}
    & $binary --validate-config $config
    if($LASTEXITCODE -ne 0){throw 'Candidate config rejected; old process untouched.'}
    # Never close arbitrary handles or kill all processes by name.
    if($owner){$owner.Kill();if(!$owner.WaitForExit(10000)){throw 'Old backend did not exit; no replacement started.'}}
    $saved=[Environment]::GetEnvironmentVariable('NOVA_SIGNAL_CONFIG','Process')
    try {
        $env:NOVA_SIGNAL_CONFIG=$config
        $stamp=[DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss-fff')
        $process=Start-Process -FilePath $binary -WorkingDirectory (Join-Path $target 'app') -WindowStyle Hidden -PassThru `
            -RedirectStandardOutput (Join-Path $runtime ('private\p2p-'+$stamp+'.stdout.log')) `
            -RedirectStandardError (Join-Path $runtime ('private\p2p-'+$stamp+'.stderr.log'))
        [IO.File]::WriteAllText($pidFile,[string]$process.Id)
    }finally{[Environment]::SetEnvironmentVariable('NOVA_SIGNAL_CONFIG',$saved,'Process')}
    $ready=$false
    for($attempt=0;$attempt -lt 30;$attempt++){
        if($process.HasExited){throw 'P2P backend exited. Inspect private logs locally.'}
        $bound=@(Get-NetTCPConnection -State Listen -LocalPort 18081 -ErrorAction SilentlyContinue)
        if($bound.Count -eq 1 -and $bound[0].LocalAddress -eq '127.0.0.1' -and $bound[0].OwningProcess -eq $process.Id){
            try{$health=Invoke-RestMethod -Uri 'http://127.0.0.1:18081/ready' -TimeoutSec 2
                if($health.status -eq 'ready' -and $health.persistence -eq 'persistent' -and $health.iceMode -eq 'stun-only'){$ready=$true;break}
            }catch{}
        }
        Start-Sleep -Milliseconds 250
    }
    if(!$ready){throw 'P2P backend readiness failed.'}
    if($site.State -ne 'Started'){[void]$site.Start();$startedSite=$true}
    Write-Host 'P2P_BACKEND_READY. No IIS bindings/firewall/trust changes. Check public health and real peer connection next.'
    Write-Host 'No desktop capture or approval performed. No TURN fallback; physical Internet video remains UNVERIFIED.'
} catch {
    if($startedSite){try{[void]$site.Stop()}catch{}}
    if($process){try{if(!$process.HasExited){$process.Kill();[void]$process.WaitForExit(10000)}}catch{}}
    Write-Warning 'Stop for review. Original binary/config preserved. If original backend was stopped, restore with C:\3TView-Setup443\Run-IIS443.ps1.'
    throw
} finally {
    if($owner){$owner.Dispose()}
    if($process){$process.Dispose()}
    $manager.Dispose()
}
