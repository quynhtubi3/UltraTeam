param([Parameter(Mandatory)][ValidateSet('Host','Viewer')][string]$Role,
      [Parameter(Mandatory)][string]$Config,
      [Parameter(Mandatory)][ValidatePattern('^[A-Fa-f0-9]{64}$')][string]$ExpectedServerPin,
      [ValidateSet(720,1080)][int]$Height=720,[ValidateRange(5,240)][int]$Seconds=60,
      [string]$OutputDirectory='artifacts/network/internet',
      [string]$TestId='manual-internet',[switch]$AllowSoftware,
      [switch]$RequireRelay,[switch]$ValidateOnly)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
$path=(Resolve-Path -LiteralPath $Config).Path
try{$settings=Get-Content -LiteralPath $path -Raw|ConvertFrom-Json}
catch{throw 'Cannot read a valid protected client JSON config (content omitted)'}
try{$uri=[Uri]$settings.url}catch{throw 'Invalid signaling URL (content omitted)'}
if(!$uri.IsAbsoluteUri -or $uri.Scheme -ne 'wss' -or $uri.IsLoopback -or $uri.UserInfo -or $uri.Query -or $uri.Fragment -or $uri.AbsolutePath -ne '/ws'){
    throw 'Use the approved non-loopback WSS signaling URL ending in /ws, without URL credentials/query/fragment'
}
if($settings.role -ne $Role.ToLowerInvariant() -or $settings.deviceId -notmatch '^[A-Za-z0-9_-]{1,64}$' -or $settings.token -notmatch '^[A-Fa-f0-9]{64}$'){
    throw 'Use a separately authorized role/device token from the signaling administrator; do not reuse LAN credentials on an unrelated server'
}
if($settings.PSObject.Properties.Name -contains 'relayOnly' -and !($settings.relayOnly -is [bool])){throw 'relayOnly must be a JSON boolean'}
if($Role -eq 'Viewer' -and $settings.hostId -notmatch '^[A-Za-z0-9_-]{1,64}$'){throw 'Viewer requires an authorized hostId'}
if($settings.certificateSha256 -ne $ExpectedServerPin){throw 'Configured signaling leaf pin differs from independently verified pin'}
if($settings.trustedRootFile){
    if(![IO.Path]::IsPathRooted($settings.trustedRootFile) -or !(Test-Path -LiteralPath $settings.trustedRootFile)){throw 'Private CA file must exist at an absolute local path; import it securely first'}
}
# Configs contain credentials. Accept current account, SYSTEM and local admins,
# never broad inherited read access. This check does not change the source ACL.
$allowedSids=@([Security.Principal.WindowsIdentity]::GetCurrent().User.Value,'S-1-5-18','S-1-5-32-544')
$rules=(Get-Acl -LiteralPath $path).GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier])
if(@($rules|Where-Object {$_.AccessControlType -eq 'Allow' -and $_.IdentityReference.Value -notin $allowedSids}).Count){throw 'Credential file grants access beyond the current account/SYSTEM/Administrators; provision a protected copy before use'}
if($settings.bindAddress -and !(Get-NetIPAddress|Where-Object IPAddress -eq $settings.bindAddress)){throw 'Configured bindAddress is not assigned to this computer; obtain the correct protected configuration'}
if($settings.PSObject.Properties.Name -contains 'icePortBegin' -or $settings.PSObject.Properties.Name -contains 'icePortEnd'){
    if($null -eq $settings.icePortBegin -or $null -eq $settings.icePortEnd -or $settings.icePortBegin -lt 1024 -or $settings.icePortEnd -gt 65535 -or $settings.icePortEnd -lt $settings.icePortBegin -or $settings.icePortEnd-$settings.icePortBegin -ge 32){throw 'ICE range must contain 1..32 ports above 1023'}
}
if(!($settings.iceServers -is [Array]) -or $settings.iceServers.Count -gt 3){throw 'Configure at most one STUN and two authenticated UDP TURN servers'}
$stun=0;$turn=0
foreach($entry in $settings.iceServers){
    $url=$entry.url;if($entry -is [string]){$url=$entry}
    $match=[regex]::Match([string]$url,'^(stun|turn):(?:[A-Za-z0-9.-]+|\[[0-9A-Fa-f:]+\])(?::([0-9]{1,5}))?(?:\?transport=udp)?$')
    if(!$url -or $url.Length -gt 1024 -or !$match.Success){
        throw 'This launcher requires explicit STUN/TURN UDP URLs; TURN TCP/TLS is unsupported in the qualified libjuice build. Put TURN credentials in separate fields'
    }
    if($match.Groups[2].Success -and ([int]$match.Groups[2].Value -lt 1 -or [int]$match.Groups[2].Value -gt 65535)){throw 'ICE port must be 1..65535'}
    if($url.StartsWith('stun:')){$stun++;if($entry.username -or $entry.password){throw 'STUN credentials are not supported'}}
    else{
        $turn++
        if($entry -is [string] -or !$entry.username -or !$entry.password -or $entry.username.Length -gt 512 -or $entry.password.Length -gt 512){throw 'TURN requires separate bounded nonempty username/password fields'}
    }
}
if($turn -lt 1 -or $turn -gt 2 -or $stun -gt 1){throw 'Internet qualification requires one or two authenticated UDP TURN entries, and at most one STUN entry'}
if($settings.PSObject.Properties.Name -contains 'turnCredentialsExpiresUnix'){
    try{$expires=[long]$settings.turnCredentialsExpiresUnix}catch{throw 'TURN credential expiry must be Unix UTC seconds'}
    if($expires -le ([DateTimeOffset]::UtcNow.ToUnixTimeSeconds()+2*$Seconds+95)){
        throw 'TURN credentials have insufficient remaining startup/run lifetime; obtain fresh credentials from their issuer'
    }
}
if($RequireRelay -and $settings.relayOnly -ne $true){throw 'Relay qualification requires relayOnly=true in the protected config on both peers'}
Write-Host 'OFFLINE CONFIG VALIDATION PASSED. No TLS, TURN allocation, Internet reachability or media acceptance is implied.'
if($ValidateOnly){return}
$native=(Resolve-Path build/network/bin/Release/3TViewer.Network.exe).Path
if(Test-Path -LiteralPath $OutputDirectory){throw 'Choose a fresh output directory'}
New-Item -ItemType Directory -Path $OutputDirectory|Out-Null
$identity=[Security.Principal.WindowsIdentity]::GetCurrent().Name
& icacls.exe ([IO.Path]::GetFullPath($OutputDirectory)) /inheritance:r /grant:r ('{0}:(OI)(CI)F' -f $identity)|Out-Null
if($LASTEXITCODE -ne 0){throw 'Cannot protect diagnostic output directory'}
$source=$null;$dirty=$null
if(Test-Path .git){$source=git rev-parse HEAD;$dirty=(@(git status --porcelain).Count -gt 0)}
$inventory=[ordered]@{testId=$TestId;role=$Role;computer=$env:COMPUTERNAME;utc=[DateTime]::UtcNow.ToString('o');source=$source;sourceDirty=$dirty;
    physicalInternetAcceptance='UNVERIFIED';height=$Height;seconds=$Seconds;relayOnly=($settings.relayOnly -eq $true);nativeSha256=(Get-FileHash $native -Algorithm SHA256).Hash;
    cpu=@(Get-CimInstance Win32_Processor|Select-Object Name,NumberOfCores,NumberOfLogicalProcessors);
    gpu=@(Get-CimInstance Win32_VideoController|Select-Object Name,DriverVersion);
    os=(Get-CimInstance Win32_OperatingSystem|Select-Object Caption,Version,BuildNumber,TotalVisibleMemorySize)}
$inventory|ConvertTo-Json -Depth 6|Set-Content (Join-Path $OutputDirectory 'inventory.json') -Encoding UTF8
$name=$Role.ToLowerInvariant();$csv=Join-Path ([IO.Path]::GetFullPath($OutputDirectory)) ($name+'.csv')
$width=1280;if($Height -eq 1080){$width=1920}
$arguments=@('--config',('"'+$path+'"'),'--profile','balanced','--width',"$width",'--height',"$Height",'--seconds',"$Seconds",'--csv',('"'+$csv+'"'))
if($AllowSoftware){$arguments+='--allow-software'}
$log=Join-Path $OutputDirectory ($name+'.log')
$process=Start-Process -FilePath $native -ArgumentList $arguments -WindowStyle Hidden -PassThru -RedirectStandardOutput $log -RedirectStandardError (Join-Path $OutputDirectory ($name+'.err.log'))
$null=$process.Handle # Native window explicitly shows itself before authentication/capture.
try{
    # Native permits a bounded manual-approval wait before its active run budget.
    if(!$process.WaitForExit((2*$Seconds+95)*1000)){throw 'Internet diagnostic exceeded its bounded startup/run/cleanup budget'}
    if($process.ExitCode -ne 0){throw 'Native Internet diagnostic failed; inspect retained logs'}
    if($RequireRelay -and !(Select-String -LiteralPath $log -Pattern '^ICE_SELECTED local=relay(?:\s|$)' -Quiet)){throw 'Relay-only run did not record a selected local relay candidate; qualification failed'}
}finally{
    if(!$process.HasExited){[void]$process.CloseMainWindow();if(!$process.WaitForExit(5000)){Stop-Process -Id $process.Id}}
    $process.Dispose()
}
Write-Host 'Diagnostic completed. Review paired real-device logs and operator observations; Internet acceptance remains UNVERIFIED until reviewed.'
