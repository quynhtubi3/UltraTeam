[CmdletBinding()]
param([switch]$Stop)
$ErrorActionPreference='Stop'
$target='C:\3TView-IIS443'
$siteName='3TView-Signaling443'
$binary='C:\3TView-Server166\app\ThreeTView.Signaling.exe'
$config=Join-Path $target 'private\backend.json'
$pidFile=Join-Path $target 'private\backend.pid'
Add-Type -Path "$env:windir\System32\inetsrv\Microsoft.Web.Administration.dll"
$manager=New-Object Microsoft.Web.Administration.ServerManager
try {
    $site=$manager.Sites[$siteName]
    if(!$site -or $site.Applications['/'].VirtualDirectories['/'].PhysicalPath -ne (Join-Path $target 'site') -or $site.Bindings.Count -ne 1 -or $site.Bindings[0].Host -ne '3tview.ezsoft.vn' -or $site.Bindings[0].Protocol -ne 'https'){throw 'Owned 3TView site does not match; stop for review.'}
    if($Stop){
        if((Read-Host 'Stop ONLY the new 3TView site/backend? Type STOP-3TVIEW') -cne 'STOP-3TVIEW'){return}
        [void]$site.Stop()
        $listeners=@(Get-NetTCPConnection -State Listen -LocalPort 18081 -ErrorAction SilentlyContinue | Where-Object LocalAddress -eq '127.0.0.1')
        if($listeners.Count -eq 1 -and (Test-Path -LiteralPath $pidFile)){
            $ownedPid=[int][IO.File]::ReadAllText($pidFile)
            if($listeners[0].OwningProcess -ne $ownedPid){throw 'Backend ownership mismatch. Site stopped; no process killed.'}
            $p=Get-Process -Id $ownedPid
            if($p.Path -ne $binary){throw 'Backend image mismatch. No process killed.'}
            $p.Kill();$p.WaitForExit();$p.Dispose()
        }
        Write-Host '3TView site stopped. Existing websites and original 8443 server unchanged.';return
    }
    $settings=Get-Content -LiteralPath $config -Raw | ConvertFrom-Json
    if(!$settings.behindProxy -or $settings.listenAddress -ne '127.0.0.1' -or $settings.port -ne 18081 -or !$settings.enableDesktopEnrollment -or $settings.allowLegacyCredentials){throw 'Backend security settings rejected.'}
    $listeners=@(Get-NetTCPConnection -State Listen -LocalPort 18081 -ErrorAction SilentlyContinue)
    if(!$listeners.Count){
        $saved=[Environment]::GetEnvironmentVariable('NOVA_SIGNAL_CONFIG','Process')
        try{
            $env:NOVA_SIGNAL_CONFIG=$config
            $stamp=[DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss-fff')
            $p=Start-Process -FilePath $binary -WindowStyle Hidden -PassThru `
                -RedirectStandardOutput (Join-Path $target ('private\backend-'+$stamp+'.stdout.log')) `
                -RedirectStandardError (Join-Path $target ('private\backend-'+$stamp+'.stderr.log'))
            [IO.File]::WriteAllText($pidFile,[string]$p.Id)
        }finally{[Environment]::SetEnvironmentVariable('NOVA_SIGNAL_CONFIG',$saved,'Process')}
        $deadline=[DateTime]::UtcNow.AddSeconds(15)
        do{
            if($p.HasExited){throw 'Backend exited. Inspect private logs locally.'}
            $listeners=@(Get-NetTCPConnection -State Listen -LocalPort 18081 -ErrorAction SilentlyContinue)
            if($listeners.Count){break};Start-Sleep -Milliseconds 250
        }while([DateTime]::UtcNow -lt $deadline)
    }
    if($listeners.Count -ne 1 -or $listeners[0].LocalAddress -ne '127.0.0.1' -or !(Test-Path -LiteralPath $pidFile) -or $listeners[0].OwningProcess -ne [int][IO.File]::ReadAllText($pidFile)){throw 'Loopback backend ownership not verified.'}
    $p=Get-Process -Id $listeners[0].OwningProcess
    try{if($p.Path -ne $binary){throw 'Backend image mismatch.'}}finally{$p.Dispose()}
    [void]$site.Start()
    if(!('ThreeTViewDeployment.TlsPinCheck' -as [type])){Add-Type -Path (Join-Path $PSScriptRoot 'TlsPinCheck.cs')}
    [ThreeTViewDeployment.TlsPinCheck]::Validate('127.0.0.1',443,'3tview.ezsoft.vn','EEAEC24D52AC712761CE13DD31A129C7EFF711C6CEEAFB108A1CB1D13D0ECF9A')
    Write-Host '3TView site running; no service/autostart installation. Verify public health/WSS next.'
}catch{
    if($site -and $site.Applications['/'].VirtualDirectories['/'].PhysicalPath -eq (Join-Path $target 'site')){[void]$site.Stop()}
    throw
}finally{$manager.Dispose()}
