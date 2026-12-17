[CmdletBinding()]
param([switch]$Apply)
$ErrorActionPreference='Stop'
Set-StrictMode -Version 2
$siteName='3TView-Signaling443'
$poolName='3TView-Signaling443'
$server='C:\3TView-Server166'
$target='C:\3TView-IIS443'
$hostName='3tview.ezsoft.vn'
$pin='EEAEC24D52AC712761CE13DD31A129C7EFF711C6CEEAFB108A1CB1D13D0ECF9A'
$installers=@(
    @{name='rewrite_amd64_en-US.msi';hash='37342FF2F585F263F34F48E9DE59EB1051D61015A8E967DBDE4075716230A32A'},
    @{name='requestRouter_amd64.msi';hash='FB61FDB7101795A34D5129CB37EEE43AB675C7ED76BA3A3B23B039D8C90C2A4B'}
)
Write-Host 'PLAN: Microsoft URL Rewrite + ARR, IIS WebSocket feature, a NEW 3TView HTTPS SNI site on 443.'
Write-Host 'PLAN: Import ONLY the 3TView TLS identity into LocalMachine/My; no Root trust-store change.'
Write-Host 'PLAN: Separate localhost:18081 backend/state. Keep the original 8443 server/config intact.'
Write-Host 'NO Hosting Bundle/.NET/ANCM upgrade, firewall change, old-site binding edit, IIS reset or reboot command.'
Write-Host 'Installing shared IIS extensions may affect live requests. Existing-site metadata will be compared.'
foreach($item in $installers){
    $file=Join-Path $PSScriptRoot ('packages\'+$item.name)
    if((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -cne $item.hash){throw 'Installer SHA256 mismatch.'}
    $signature=Get-AuthenticodeSignature -LiteralPath $file
    if($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation'){throw 'Microsoft signature rejected.'}
}
if(!$Apply){Write-Host 'PLAN_ONLY. No system change. Applying requires -Apply and typed SETUP-443.';return}
if(![Environment]::Is64BitProcess){throw 'Use 64-bit PowerShell.'}
$identity=[Security.Principal.WindowsIdentity]::GetCurrent()
$principal=New-Object Security.Principal.WindowsPrincipal($identity)
if(!$principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw 'Administrator PowerShell required.'}
if(!@(Get-NetIPAddress -AddressFamily IPv4 | Where-Object IPAddress -eq '123.30.158.166').Count){throw 'This setup is only for server 123.30.158.166.'}
if(Test-Path -LiteralPath $target){throw 'Target already exists; preserve it and stop. No overwrite/retry.'}
$sourceConfig=Join-Path $server 'private\server.json'
$binary=Join-Path $server 'app\ThreeTView.Signaling.exe'
if(!(Test-Path -LiteralPath $binary -PathType Leaf) -or !(Test-Path -LiteralPath $sourceConfig -PathType Leaf)){throw 'Prepared server package is missing.'}
if(@(Get-NetTCPConnection -State Listen -ErrorAction Stop | Where-Object LocalPort -eq 18081).Count){throw 'Port 18081 is already used.'}
Add-Type -Path "$env:windir\System32\inetsrv\Microsoft.Web.Administration.dll"
$redirectFile="$env:windir\System32\inetsrv\config\redirection.config"
if(Test-Path -LiteralPath $redirectFile){
    [xml]$redirect=Get-Content -LiteralPath $redirectFile -Raw
    $redirectSection=$redirect.SelectSingleNode('/configuration/configurationRedirection')
    if($redirectSection -and $redirectSection.GetAttribute('enabled') -ieq 'true'){throw 'Shared IIS configuration requires separate review. No changes.'}
}
function Get-SitesSnapshot {
    $m=New-Object Microsoft.Web.Administration.ServerManager
    try {
        $rows=foreach($s in $m.Sites){if($s.Name -eq $siteName){continue}
            [ordered]@{name=$s.Name;id=$s.Id;state=[string]$s.State;autoStart=$s.ServerAutoStart
                bindings=@($s.Bindings | ForEach-Object {
                    $certificate='';$store=''
                    if($_.Protocol -eq 'https'){
                        if($_.CertificateHash){$certificate=[Convert]::ToBase64String($_.CertificateHash)}
                        $store=$_.CertificateStoreName
                    }
                    [ordered]@{protocol=$_.Protocol;binding=$_.BindingInformation;flags=[int]$_.SslFlags;certificate=$certificate;store=$store}
                })
                apps=@($s.Applications | ForEach-Object {
                    $oldPool=$m.ApplicationPools[$_.ApplicationPoolName]
                    [ordered]@{path=$_.Path;pool=$_.ApplicationPoolName;clr=$oldPool.ManagedRuntimeVersion;bit32=$oldPool.Enable32BitAppOnWin64
                        dirs=@($_.VirtualDirectories | ForEach-Object { [ordered]@{path=$_.Path;physical=$_.PhysicalPath} })}
                })}
        }
        return ($rows | ConvertTo-Json -Depth 10 -Compress)
    }finally{$m.Dispose()}
}
$manager=New-Object Microsoft.Web.Administration.ServerManager
try {
    if($manager.Sites[$siteName] -or $manager.ApplicationPools[$poolName]){throw '3TView IIS name already exists. Preserve it.'}
    foreach($s in $manager.Sites){foreach($b in $s.Bindings){if($b.Protocol -eq 'https' -and $b.Host -ieq $hostName){throw 'Hostname already bound. Stop for review.'}}}
    $existingNames=@($manager.GetApplicationHostConfiguration().GetSection('system.webServer/globalModules').GetCollection() | ForEach-Object {$_.GetAttributeValue('name')})
    if('RewriteModule' -in $existingNames -or 'ApplicationRequestRouting' -in $existingNames){throw 'Proxy modules already exist; this fresh-install plan must be reviewed, not reapplied.'}
}finally{$manager.Dispose()}
$existingSsl=& "$env:windir\System32\netsh.exe" http show sslcert ('hostnameport='+$hostName+':443')
if($LASTEXITCODE -eq 0){throw 'SNI certificate mapping already exists; do not overwrite it.'}
$before=Get-SitesSnapshot
$ownedSite=$false;$backendProcess=$null
$ancmPath=Join-Path $env:ProgramFiles 'IIS\Asp.Net Core Module\V2\aspnetcorev2.dll'
$ancmHash=(Get-FileHash -LiteralPath $ancmPath -Algorithm SHA256).Hash
$cfg=Get-Content -LiteralPath $sourceConfig -Raw | ConvertFrom-Json
if(!$cfg.enableDesktopEnrollment -or $cfg.allowLegacyCredentials){throw 'Existing enrollment security settings rejected.'}
$password=ConvertTo-SecureString -String $cfg.certificatePassword -AsPlainText -Force
$sha=[Security.Cryptography.SHA256]::Create()
try {
    $pfx=Get-PfxData -FilePath $cfg.certificateFile -Password $password
    if(@($pfx.EndEntityCertificates).Count -ne 1){throw 'Expected a single TLS leaf.'}
    $leaf=$pfx.EndEntityCertificates[0]
    if(([BitConverter]::ToString($sha.ComputeHash($leaf.RawData))).Replace('-','') -cne $pin){throw 'TLS leaf pin mismatch.'}
    if($leaf.NotBefore.ToUniversalTime() -gt [DateTime]::UtcNow -or $leaf.NotAfter.ToUniversalTime() -le [DateTime]::UtcNow){throw 'TLS certificate outside validity period.'}
    $thumb=$leaf.Thumbprint
    Write-Host 'Verified public TLS pin. Private files/passwords will not be printed.'
    if((Read-Host 'Apply the listed IIS changes now? Type SETUP-443') -cne 'SETUP-443'){throw 'Cancelled; no system changes.'}
    # Create a new protected work area. No user/website directory is deleted.
    [IO.Directory]::CreateDirectory($target) | Out-Null
    $acl=New-Object Security.AccessControl.DirectorySecurity
    $acl.SetAccessRuleProtection($true,$false)
    foreach($sid in @($identity.User,[Security.Principal.SecurityIdentifier]'S-1-5-18')){
        $acl.AddAccessRule((New-Object Security.AccessControl.FileSystemAccessRule($sid,'FullControl','ContainerInherit,ObjectInherit','None','Allow')))
    }
    ([IO.DirectoryInfo]$target).SetAccessControl($acl)
    $private=Join-Path $target 'private';[IO.Directory]::CreateDirectory($private) | Out-Null
    $before | Set-Content -LiteralPath (Join-Path $private 'sites-before.json') -Encoding UTF8
    $backup='3TView-before443-'+[Guid]::NewGuid().ToString('N')
    & "$env:windir\System32\inetsrv\appcmd.exe" add backup $backup
    if($LASTEXITCODE -ne 0){throw 'IIS configuration backup failed.'}
    [IO.File]::WriteAllText((Join-Path $private 'iis-backup-name.txt'),$backup)
    # Feature install never requests an OS restart. A pending restart stops setup.
    $feature=Get-WindowsFeature -Name Web-WebSockets
    if($feature.InstallState -ne 'Installed'){
        Write-Host 'Installing the Windows WebSocket feature (no automatic reboot).'
        $result=Install-WindowsFeature -Name Web-WebSockets
        if(!$result.Success -or [string]$result.RestartNeeded -ne 'No'){throw 'WebSocket feature needs review/restart. No automatic restart; stop here.'}
    }
    foreach($item in $installers){
        Write-Host ('Installing signed Microsoft package: '+$item.name)
        $file=Join-Path $PSScriptRoot ('packages\'+$item.name)
        $log=Join-Path $private ($item.name+'.log')
        $msiArguments='/i "'+$file+'" /qn /norestart REBOOT=ReallySuppress MSIRESTARTMANAGERCONTROL=Disable /L*v "'+$log+'"'
        $process=Start-Process -FilePath "$env:windir\System32\msiexec.exe" -ArgumentList $msiArguments -WindowStyle Hidden -Wait -PassThru
        try{if($process.ExitCode -ne 0){throw ('Installer exit '+$process.ExitCode+'. Stop for review; never restart IIS automatically.')}}finally{$process.Dispose()}
        if((Get-FileHash -LiteralPath $ancmPath -Algorithm SHA256).Hash -cne $ancmHash){throw 'Existing ANCM changed unexpectedly. Stop for operator review.'}
        if((Get-SitesSnapshot) -cne $before){throw 'Existing-site metadata differs. Stop for operator review; do not restore global configuration blindly.'}
    }
    $manager=New-Object Microsoft.Web.Administration.ServerManager
    try {
        Write-Host 'Creating only the new 3TView site, pool and protected backend configuration.'
        $nativeModules=$manager.GetApplicationHostConfiguration().GetSection('system.webServer/globalModules').GetCollection()
        $names=@($nativeModules | ForEach-Object { $_.GetAttributeValue('name') })
        if('RewriteModule' -notin $names -or 'ApplicationRequestRouting' -notin $names){throw 'Proxy modules not registered. Stop for review.'}
        # Persist proxy-only config outside both web roots. No credential reuse/state race.
        $backendState=Join-Path $private 'backend-state';[IO.Directory]::CreateDirectory($backendState) | Out-Null
        $backend=[ordered]@{port=18081;certificateFile='';certificatePassword='';devices=@();pendingSeconds=30;sessionSeconds=600
            listenAddress='127.0.0.1';allowPublicListener=$false;enableDesktopEnrollment=$true;allowLegacyCredentials=$false
            desktopPasswordSeconds=600;stateDirectory=$backendState;ice=$null;behindProxy=$true;trustedProxies=@('127.0.0.1')}
        $backendConfig=Join-Path $private 'backend.json'
        [IO.File]::WriteAllText($backendConfig,($backend | ConvertTo-Json -Depth 6),(New-Object Text.UTF8Encoding($false)))
        $webroot=Join-Path $target 'site';[IO.Directory]::CreateDirectory($webroot) | Out-Null
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'proxy.web.config') -Destination (Join-Path $webroot 'web.config')
        $pool=$manager.ApplicationPools.Add($poolName);$pool.ManagedRuntimeVersion='';$pool.Enable32BitAppOnWin64=$false
        $site=$manager.Sites.Add($siteName,'https',('*:443:'+$hostName),$webroot)
        $site.ServerAutoStart=$false;$site.Applications['/'].ApplicationPoolName=$poolName
        $site.LogFile.LogExtFileFlags=[Microsoft.Web.Administration.LogExtFileFlags]'Date,Time,ClientIP,Method,UriStem,HttpStatus,TimeTaken'
        $site.Bindings[0].SslFlags=[Microsoft.Web.Administration.SslFlags]::Sni
        # Certificate identity installation is explicit; never add a CA to Root.
        $storePath='Cert:\LocalMachine\My\'+$thumb
        if(!(Test-Path -LiteralPath $storePath)){Import-PfxCertificate -FilePath $cfg.certificateFile -Password $password -CertStoreLocation 'Cert:\LocalMachine\My' | Out-Null}
        $stored=Get-Item -LiteralPath $storePath
        if(!$stored.HasPrivateKey){throw 'TLS identity lacks private key. Stop.'}
        # Do not set CertificateHash/CertificateStoreName on a pending binding.
        # On the operator's IIS this removed the pre-existing fallback 443 SSL
        # map. Commit the SNI binding first; register only its hostname below.
        $proxy=$manager.GetApplicationHostConfiguration().GetSection('system.webServer/proxy')
        $proxy.SetAttributeValue('enabled',$true);$proxy.SetAttributeValue('preserveHostHeader',$true)
        # This section is locked for distributed web.config on the target IIS.
        # Set it as administrator at this site's apphost location, not globally.
        $webSocket=$manager.GetApplicationHostConfiguration().GetSection('system.webServer/webSocket',$siteName)
        $webSocket.SetAttributeValue('enabled',$true)
        foreach($name in @('HTTP_X_FORWARDED_PROTO','HTTP_X_FORWARDED_FOR')){
            $allowed=$manager.GetApplicationHostConfiguration().GetSection('system.webServer/rewrite/allowedServerVariables',$siteName).GetCollection()
            if(!@($allowed | Where-Object {$_.GetAttributeValue('name') -eq $name}).Count){$element=$allowed.CreateElement('add');$element.SetAttributeValue('name',$name);$allowed.Add($element)}
        }
        $anonymous=$manager.GetApplicationHostConfiguration().GetSection('system.webServer/security/authentication/anonymousAuthentication',$siteName)
        $anonymous.SetAttributeValue('enabled',$true);$anonymous.SetAttributeValue('userName','')
        $manager.CommitChanges()
        $ownedSite=$true
    }finally{$manager.Dispose()}
    $sniResult=& "$env:windir\System32\netsh.exe" http add sslcert ('hostnameport='+$hostName+':443') `
        ('certhash='+$thumb) certstorename=My 'appid={4dc3e181-e14b-4a21-b022-59fc669b0914}'
    if($LASTEXITCODE -ne 0){throw 'Could not register the new hostname-only SNI certificate; no fallback SSL map is overwritten.'}
    if((Get-SitesSnapshot) -cne $before){throw 'Existing-site metadata differs immediately after SNI registration. Stop for review.'}
    $poolAccount=New-Object Security.Principal.NTAccount('IIS AppPool\'+$poolName)
    $poolSid=$poolAccount.Translate([Security.Principal.SecurityIdentifier])
    # Root traversal only; private child retains protected inheritance.
    $privateAcl=[IO.Directory]::GetAccessControl($private,[Security.AccessControl.AccessControlSections]::Access);$privateAcl.SetAccessRuleProtection($true,$true);([IO.DirectoryInfo]$private).SetAccessControl($privateAcl)
    $rootAcl=[IO.Directory]::GetAccessControl($target,[Security.AccessControl.AccessControlSections]::Access)
    $rootAcl.AddAccessRule((New-Object Security.AccessControl.FileSystemAccessRule($poolSid,'ReadAndExecute','None','None','Allow')))
    ([IO.DirectoryInfo]$target).SetAccessControl($rootAcl)
    $webAcl=[IO.Directory]::GetAccessControl($webroot,[Security.AccessControl.AccessControlSections]::Access)
    $webAcl.AddAccessRule((New-Object Security.AccessControl.FileSystemAccessRule($poolSid,'ReadAndExecute','ContainerInherit,ObjectInherit','None','Allow')))
    ([IO.DirectoryInfo]$webroot).SetAccessControl($webAcl)
    $savedEnvironment=[Environment]::GetEnvironmentVariable('NOVA_SIGNAL_CONFIG','Process')
    Write-Host 'Starting the separate loopback backend; checking its ownership and health.'
    try {
        $env:NOVA_SIGNAL_CONFIG=$backendConfig
        $backendProcess=Start-Process -FilePath $binary -WorkingDirectory $server -WindowStyle Hidden -PassThru `
            -RedirectStandardOutput (Join-Path $private 'backend.stdout.log') -RedirectStandardError (Join-Path $private 'backend.stderr.log')
    }finally{[Environment]::SetEnvironmentVariable('NOVA_SIGNAL_CONFIG',$savedEnvironment,'Process')}
    [IO.File]::WriteAllText((Join-Path $private 'backend.pid'),[string]$backendProcess.Id)
    $ready=$false
    for($attempt=0;$attempt -lt 20;$attempt++){
        if($backendProcess.HasExited){throw 'Backend exited. Keep private logs; do not send private config.'}
        try{
            $listener=@(Get-NetTCPConnection -State Listen -LocalPort 18081 -ErrorAction Stop | Where-Object {$_.LocalAddress -eq '127.0.0.1' -and $_.OwningProcess -eq $backendProcess.Id})
            $check=Invoke-RestMethod -Uri 'http://127.0.0.1:18081/health' -TimeoutSec 2
            if($listener.Count -eq 1 -and $check.status -eq 'ok' -and $check.service -eq 'ThreeTView signaling' -and $check.protocol -eq 2){$ready=$true;break}
        }catch{}
        Start-Sleep -Milliseconds 250
    }
    if(!$ready){throw 'Backend health not ready. Stop for review.'}
    if((Get-SitesSnapshot) -cne $before){throw 'Old-site metadata mismatch; new site remains stopped.'}
    $manager=New-Object Microsoft.Web.Administration.ServerManager
    try{[void]$manager.Sites[$siteName].Start()}finally{$manager.Dispose()}
    Write-Host 'Checking frontend TLS chain/name/pin, health and real WebSocket upgrade.'
    if(!('ThreeTViewDeployment.TlsPinCheck' -as [type])){Add-Type -Path (Join-Path $PSScriptRoot 'TlsPinCheck.cs')}
    [ThreeTViewDeployment.TlsPinCheck]::Validate('127.0.0.1',443,$hostName,$pin)
    $health=& curl.exe --noproxy '*' --silent --show-error --fail --connect-timeout 5 --max-time 15 `
        --resolve ($hostName+':443:127.0.0.1') ('https://'+$hostName+'/health')
    if($LASTEXITCODE -ne 0 -or ($health | ConvertFrom-Json).status -ne 'ok'){throw 'Frontend HTTPS health failed. New site will be stopped.'}
    # Upgrade-only probe: no registration, credentials, session or media.
    $key=[Convert]::ToBase64String([Guid]::NewGuid().ToByteArray())
    $headers=Join-Path $private 'wss-upgrade.headers'
    & curl.exe --noproxy '*' --silent --http1.1 --connect-timeout 5 --max-time 3 `
        --resolve ($hostName+':443:127.0.0.1') --dump-header $headers --output NUL `
        --header 'Connection: Upgrade' --header 'Upgrade: websocket' --header 'Sec-WebSocket-Version: 13' `
        --header ('Sec-WebSocket-Key: '+$key) ('https://'+$hostName+'/ws')
    # A timeout waiting for unauthenticated WebSocket data is expected; require
    # the actual 101 and matching RFC6455 accept value, never the curl exit alone.
    $upgrade=Get-Content -LiteralPath $headers -Raw
    $acceptHash=[Security.Cryptography.SHA1]::Create()
    try{$accept=[Convert]::ToBase64String($acceptHash.ComputeHash([Text.Encoding]::ASCII.GetBytes($key+'258EAFA5-E914-47DA-95CA-C5AB0DC85B11')))}finally{$acceptHash.Dispose()}
    if($upgrade -notmatch '(?m)^HTTP/1\.1 101\b' -or $upgrade -notmatch ('(?im)^Sec-WebSocket-Accept:\s*'+[regex]::Escape($accept)+'\s*$')){throw 'Real WebSocket upgrade not verified. New site will be stopped.'}
    if((Get-SitesSnapshot) -cne $before -or (Get-FileHash -LiteralPath $ancmPath -Algorithm SHA256).Hash -cne $ancmHash){throw 'Existing IIS baseline changed. Stop for review.'}
    Write-Host 'IIS443_STARTED. New hostname only; verify public TLS, pin and WSS from A next.'
    Write-Host 'This is signaling only. TURN, Internet video and unattended service qualification remain incomplete.'
} catch {
    # Fail closed for this new deployment only; do not reset IIS, restore the
    # global backup blindly, uninstall shared modules or delete user files.
    $setupError=$_
    if($ownedSite){try{
        $rollback=New-Object Microsoft.Web.Administration.ServerManager
        try{
            $ours=$rollback.Sites[$siteName]
            if($ours -and $ours.Applications['/'].VirtualDirectories['/'].PhysicalPath -eq (Join-Path $target 'site')){[void]$ours.Stop()}
        }finally{$rollback.Dispose()}
    }catch{Write-Warning 'Could not stop the new 3TView site. Inspect it locally; do not reset all IIS.'}}
    try{if($backendProcess -and !$backendProcess.HasExited){$backendProcess.Kill();$backendProcess.WaitForExit()}}catch{Write-Warning 'Could not stop the new backend. Inspect its recorded PID locally.'}
    throw $setupError
} finally {
    if($backendProcess){$backendProcess.Dispose()}
    $password.Dispose();$sha.Dispose();$cfg=$null;$pfx=$null
}
