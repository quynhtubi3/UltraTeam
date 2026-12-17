param([Parameter(Mandatory)][ValidateSet('Server','Host','Viewer')][string]$Role,
      [Parameter(Mandatory)][string]$Config,[string]$OutputDirectory='artifacts/network/lan',
      [ValidateSet(720,1080)][int]$Height=720,[ValidateRange(5,240)][int]$Seconds=60,
      [switch]$AllowSoftware,[string]$TestId='manual',[string]$Notes='UNRECORDED')
$ErrorActionPreference='Stop';Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
$path=(Resolve-Path -LiteralPath $Config).Path;$settings=Get-Content -LiteralPath $path -Raw|ConvertFrom-Json
$address=$settings.bindAddress;if($Role -eq 'Server'){$address=$settings.listenAddress}
if(!$address -or !(Get-NetIPAddress -AddressFamily IPv4|Where-Object {$_.IPAddress -eq $address})){throw 'Configured interface is not assigned to this computer'}
$ip=[Net.IPAddress]::Parse($address);$b=$ip.GetAddressBytes()
if(!($b[0] -eq 10 -or ($b[0] -eq 172 -and $b[1] -ge 16 -and $b[1] -le 31) -or ($b[0] -eq 192 -and $b[1] -eq 168))){throw 'RFC1918 LAN interface required'}
if($Role -ne 'Server'){
    $uri=[Uri]$settings.url
    if($uri.Scheme -ne 'wss' -or $uri.IsLoopback){throw 'Non-loopback WSS signaling required'}
    if($uri.UserInfo -or $uri.Query -or $uri.Fragment){throw 'LAN signaling URL must not contain credentials, query or fragment'}
    if($settings.iceServers.Count -ne 0 -or $settings.relayOnly){throw 'Direct LAN baseline requires empty iceServers and no relayOnly'}
    if($settings.icePortBegin -ne 50000 -or $settings.icePortEnd -ne 50009){throw 'LAN helper/firewall baseline requires ICE UDP 50000..50009'}
    $targets=@([Net.Dns]::GetHostAddresses($uri.DnsSafeHost));if(!$targets.Count){throw 'Signaling hostname did not resolve'}
    foreach($target in $targets){$bytes=$target.GetAddressBytes();if($bytes.Length -ne 4 -or !($bytes[0] -eq 10 -or ($bytes[0] -eq 172 -and $bytes[1] -ge 16 -and $bytes[1] -le 31) -or ($bytes[0] -eq 192 -and $bytes[1] -eq 168))){throw 'All signaling DNS results must be RFC1918 IPv4 for this LAN workflow'}}
    if(!(Test-Path -LiteralPath $settings.trustedRootFile)){throw 'Provision/import the file-scoped trusted CA first'}
    if($settings.role -ne $Role.ToLowerInvariant()){throw 'Role/configuration mismatch'}
}
$dotnet=Join-Path (Get-Location) '.tools/dotnet10/dotnet.exe';if(!(Test-Path $dotnet)){$dotnet='dotnet'}
if($Role -eq 'Server'){
    $env:NOVA_SIGNAL_CONFIG=$path
    try{& $dotnet server/ThreeTView.Signaling/bin/Release/net10.0/ThreeTView.Signaling.dll;if($LASTEXITCODE -ne 0){throw 'Server failed'}}finally{Remove-Item Env:NOVA_SIGNAL_CONFIG -ErrorAction SilentlyContinue}
    return
}
if(Test-Path -LiteralPath $OutputDirectory){throw 'Choose a fresh output directory for each role/run'}
New-Item -ItemType Directory -Force $OutputDirectory|Out-Null
$inventory=[ordered]@{schema=1;physicalTwoComputerAcceptance='UNVERIFIED';testId=$TestId;notes=$Notes;role=$Role;utc=[DateTime]::UtcNow.ToString('o');computer=$env:COMPUTERNAME;source=(git rev-parse HEAD);height=$Height;seconds=$Seconds;softwarePermission=[bool]$AllowSoftware}
$inventory.cpu=@(Get-CimInstance Win32_Processor|Select-Object Name,NumberOfCores,NumberOfLogicalProcessors)
$inventory.os=Get-CimInstance Win32_OperatingSystem|Select-Object Caption,Version,BuildNumber,TotalVisibleMemorySize
$inventory.gpu=@(Get-CimInstance Win32_VideoController|Select-Object Name,DriverVersion,AdapterRAM)
$inventory.adapters=@(Get-NetAdapter|Where-Object Status -eq Up|Select-Object Name,InterfaceDescription,LinkSpeed)
$inventory.localAddress=$address;$inventory.signalingUrl=$settings.url
$inventory.icePortBegin=$settings.icePortBegin;$inventory.icePortEnd=$settings.icePortEnd
$inventory.sourceDirty=(@(git status --porcelain).Count -gt 0)
$inventory.nativeSha256=(Get-FileHash build/network/bin/Release/3TViewer.Network.exe -Algorithm SHA256).Hash
$inventory|ConvertTo-Json -Depth 6|Set-Content (Join-Path $OutputDirectory 'inventory.json') -Encoding UTF8
$csv=Join-Path ([IO.Path]::GetFullPath($OutputDirectory)) ($Role.ToLowerInvariant()+'.csv')
$width=1280;if($Height -eq 1080){$width=1920}
$arguments=@('--config',('"'+$path+'"'),'--seconds',"$Seconds",'--profile','balanced','--width',"$width",'--height',"$Height",'--csv',('"'+$csv+'"'))
if($AllowSoftware){$arguments+='--allow-software'}
$native=(Resolve-Path build/network/bin/Release/3TViewer.Network.exe).Path
$process=Start-Process -FilePath $native -ArgumentList $arguments -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $OutputDirectory ($Role.ToLowerInvariant()+'.log')) -RedirectStandardError (Join-Path $OutputDirectory ($Role.ToLowerInvariant()+'.err.log'))
$null=$process.Handle # Native diagnostic window explicitly shows itself; only the extra console is hidden.
try{
    if(!$process.WaitForExit(($Seconds+60)*1000)){throw 'Native LAN diagnostic exceeded bounded runtime/cleanup budget'}
    if($process.ExitCode -ne 0){throw 'Native LAN diagnostic failed; inspect retained logs'}
}finally{
    if(!$process.HasExited){[void]$process.CloseMainWindow();if(!$process.WaitForExit(5000)){Stop-Process -Id $process.Id}}
    $process.Dispose()
}
Write-Host 'Process completed. Inspect authorization, ICE candidates and actual decoded/presented counts; this does not auto-certify physical acceptance.'
