[CmdletBinding()]
param([ValidateSet('Check','Apply','Rollback')][string]$Mode='Check')
$ErrorActionPreference='Stop'
$private='C:\3TView-IIS443\private'
$base=Join-Path $private 'before-preview129-9af57f2e00c6477cbd9205991a26dd71'
$original=Join-Path $base 'trial-cloudflare.json'
$archive=Join-Path $private 'routes133'
$next=Join-Path $archive 'routes.json'
$pidFile=Join-Path $private 'backend.pid'
$package='C:\3TView-Server166-preview129'
$exe=Join-Path $package 'app\ThreeTView.Signaling.exe'
$probe=Join-Path $PSScriptRoot 'ThreeTView.RelayCheck.exe'
$revert=$Mode -eq 'Rollback'
$stage='preflight'
$lock=$null
function Assert-PrivateFolder($path){
    $acl=Get-Acl -LiteralPath $path
    $allowed=@([Security.Principal.WindowsIdentity]::GetCurrent().User.Value,'S-1-5-18','S-1-5-32-544')
    foreach($rule in $acl.Access){
        if($rule.AccessControlType -eq 'Allow' -and $rule.IdentityReference.Translate([Security.Principal.SecurityIdentifier]).Value -notin $allowed){throw 'acl'}
    }
}
function Assert-Plain($path){
    if((Get-Item -LiteralPath $path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'link'}
}
function Assert-Hash($path,$hash){
    if((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $hash){throw 'hash'}
}
function Assert-Payload {
    $manifest=Join-Path $package 'PAYLOAD.json'
    Assert-Hash $manifest '586DB1DEA9288C95D74880320BD0471E8068B31CFE1AD9095949EFA063760A7E'
    $listed=@{}
    foreach($file in (Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json).files){
        $path=[IO.Path]::GetFullPath((Join-Path $package $file.path))
        if(!$path.StartsWith($package+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'path'}
        Assert-Plain $path
        Assert-Hash $path $file.sha256
        $listed[$path]=$true
    }
    foreach($item in Get-ChildItem -LiteralPath "$package\app" -Force -Recurse){
        Assert-Plain $item.FullName
        if(!$item.PSIsContainer -and !$listed.ContainsKey($item.FullName)){throw 'unlisted'}
    }
    if(!$listed[$exe]){throw 'missing'}
}
function New-RouteJson([string]$raw){
    $cfg=$raw|ConvertFrom-Json
    $turn=$cfg.cloudflareTurn
    if($cfg.port -ne 18081 -or $cfg.listenAddress -ne '127.0.0.1' -or $cfg.stateDirectory -ne "$private\backend-state" -or
       $cfg.sessionSeconds -ne 600 -or $cfg.renewableSessions -ne $true -or $turn.renewableCredentialSeconds -ne 21600 -or
       $turn.relayOnly -ne $true -or $turn.enableTlsFallback -eq $true){throw 'settings'}
    $relay=[regex]'(?i)("relayOnly"\s*:\s*)true\b'
    $tls=[regex]'(?i)("enableTlsFallback"\s*:\s*)false\b'
    $block=[regex]'(?i)"cloudflareTurn"\s*:\s*\{'
    if($relay.Matches($raw).Count -ne 1 -or $block.Matches($raw).Count -ne 1){throw 'duplicate'}
    $json=$relay.Replace($raw,'$1false')
    if($turn.PSObject.Properties['enableTlsFallback']){
        if($tls.Matches($raw).Count -ne 1){throw 'tls'}
        $json=$tls.Replace($json,'$1true')
    }else{$json=$block.Replace($json,'$0"enableTlsFallback":true,')}
    $after=($json|ConvertFrom-Json).cloudflareTurn
    if($after.relayOnly -ne $false -or $after.enableTlsFallback -ne $true){throw 'flags'}
    return $json
}
function Test-Listener($process){
    $bound=@(Get-NetTCPConnection -State Listen -LocalPort 18081 -ErrorAction SilentlyContinue)
    return (!$process.HasExited -and $bound.Count -eq 1 -and $bound[0].LocalAddress -eq '127.0.0.1' -and $bound[0].OwningProcess -eq $process.Id)
}
function Assert-Live($process){
    if(!(Test-Listener $process) -or $process.Path -ne $exe -or [int][IO.File]::ReadAllText($pidFile) -ne $process.Id){throw 'changed'}
    $ready=Invoke-RestMethod 'http://127.0.0.1:18081/ready' -TimeoutSec 5
    if($ready.status -ne 'ready' -or $ready.persistence -ne 'persistent'){throw 'ready'}
}
function Assert-Config($path){
    & $exe --validate-config $path | Out-Null
    if($LASTEXITCODE -ne 0){throw 'config'}
}
function Start-VerifiedBackend($path,$work){
    if(@(Get-NetTCPConnection -State Listen -LocalPort 18081 -ErrorAction SilentlyContinue).Count){throw 'busy'}
    $saved=[Environment]::GetEnvironmentVariable('NOVA_SIGNAL_CONFIG','Process')
    $child=$null
    try{
        $env:NOVA_SIGNAL_CONFIG=$path
        $log=Join-Path $work ([guid]::NewGuid().ToString('N'))
        $child=Start-Process -FilePath $exe -WorkingDirectory "$package\app" -WindowStyle Hidden -PassThru -RedirectStandardOutput "$log.stdout.log" -RedirectStandardError "$log.stderr.log"
        for($i=0;$i -lt 60;$i++){
            if($child.HasExited){throw 'exit'}
            if(Test-Listener $child){
                try{$r=Invoke-RestMethod 'http://127.0.0.1:18081/ready' -TimeoutSec 2}catch{$r=$null}
                if($r.status -eq 'ready' -and $r.persistence -eq 'persistent' -and (Test-Listener $child)){
                    [IO.File]::WriteAllText($pidFile,[string]$child.Id)
                    return $child
                }
            }
            Start-Sleep -Milliseconds 350
        }
        throw 'timeout'
    }catch{
        if($child -and !$child.HasExited){$child.Kill();[void]$child.WaitForExit(10000)}
        throw
    }finally{[Environment]::SetEnvironmentVariable('NOVA_SIGNAL_CONFIG',$saved,'Process')}
}
try{
    foreach($path in @('C:\3TView-IIS443',$private,$base,$original,$pidFile,$package,"$package\app")){Assert-Plain $path}
    Assert-PrivateFolder $private
    if(!(Get-Acl -LiteralPath $private).AreAccessRulesProtected){throw 'private'}
    $stage='package'
    Assert-Payload
    $stage='live-129'
    $owner=Get-Process -Id ([int][IO.File]::ReadAllText($pidFile))
    Assert-Live $owner
    $started=$owner.StartTime
    $stage='config'
    $digest=(Get-FileHash -LiteralPath $original).Hash
    $json=New-RouteJson ([IO.File]::ReadAllText($original))
    $source=$original
    $target=$next
    if($revert){
        Assert-Plain $archive
        Assert-PrivateFolder $archive
        Assert-Plain $next
        $record=Get-Content -LiteralPath "$archive\active.json" -Raw|ConvertFrom-Json
        if($owner.Id -ne $record.id -or $started.ToUniversalTime().Ticks -ne $record.started -or $digest -ne $record.original -or [IO.File]::ReadAllText($next) -cne $json){throw 'rollback mismatch'}
        $source=$next
        $target=$original
    }else{
        if($owner.Id -ne 29488 -or (Get-Item -LiteralPath $original).LastWriteTime -gt $started -or (Test-Path -LiteralPath $archive)){throw 'baseline changed'}
    }
    Assert-Config $source
    if(!$revert){
        $stage='public-health'
        $health=Invoke-RestMethod 'https://3tview.ezsoft.vn/health' -TimeoutSec 10 -MaximumRedirection 0
        if($health.status -ne 'ok' -or $health.protocol -ne 2){throw 'health'}
        $stage='media-probe'
        Assert-Hash $probe '7B36C8FF128892E32FB7E2FACA9DE62846A4586CD15FE88FE20E20026787A5C9'
        Assert-Hash "$PSScriptRoot\ThreeTView.RelayMedia.exe" '6AFCEF808475B479F7F92B65BFBE74AC4B5F3C9BFD0D4CC9028D16755D6BF275'
        & $probe --check-tls-media $original
        if($LASTEXITCODE -ne 0){throw 'probe'}
        Write-Host 'PLAN: allow direct P2P (peer IPs may be visible), keep TURN UDP, offer TURN TLS to capable clients. Lease remains renewable at 600 seconds.'
    }
    if($Mode -eq 'Check'){Write-Host 'PLAN_OK. Synthetic TLS video only. Running server unchanged.';return}
    $confirm=if($revert){'RESTORE-129'}else{'ROUTES-133'}
    if((Read-Host "Restart signaling and disconnect active sessions? Type $confirm").Trim() -cne $confirm){Write-Host 'CANCELLED';exit 2}
    $stage='lock'
    $lockPath=Join-Path $private 'chat-update.lock'
    if(Test-Path -LiteralPath $lockPath){Assert-Plain $lockPath}
    $lock=[IO.File]::Open($lockPath,[IO.FileMode]::OpenOrCreate,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
    $stage='stage-config'
    Assert-Payload
    Assert-Hash $original $digest
    Assert-Live $owner
    if(!$revert){
        New-Item -ItemType Directory -Path $archive|Out-Null
        Assert-PrivateFolder $archive
        [IO.File]::WriteAllText($next,$json)
    }
    Assert-Plain $next
    if([IO.File]::ReadAllText($next) -cne $json){throw 'copy'}
    Assert-Config $target
    $stage='recheck'
    Assert-Hash $original $digest
    Assert-Live $owner
    if($owner.HasExited -or $owner.StartTime -ne $started){throw 'stale'}
    $stage='stop'
    $owner.Kill()
    if(!$owner.WaitForExit(10000)){throw 'wait'}
    $stage='start'
    try{
        $active=Start-VerifiedBackend $target $archive
    }catch{
        $stage='restore-previous'
        $previous=Start-VerifiedBackend $source $archive
        Write-Host "PREVIOUS_CONFIG_RESTORED PID=$($previous.Id)"
        exit 1
    }
    $stage='record'
    if(!$revert){
        @{id=$active.Id;started=$active.StartTime.ToUniversalTime().Ticks;original=$digest}|ConvertTo-Json|Set-Content -LiteralPath "$archive\active.json" -Encoding ascii
    }
    Write-Host "BACKEND_READY PID=$($active.Id) MODE=$Mode"
    Write-Host "CONFIG=$target"
    $stage='public-after'
    $health=Invoke-RestMethod 'https://3tview.ezsoft.vn/health' -TimeoutSec 10 -MaximumRedirection 0
    if($health.status -ne 'ok' -or $health.protocol -ne 2){throw 'public'}
    Write-Host 'PUBLIC_HEALTH_OK. Check real clients separately.'
}catch{
    Write-Host "FAILED stage=$stage. Review listener before retrying. Do not send private files."
    exit 1
}finally{if($lock){$lock.Dispose()}}
