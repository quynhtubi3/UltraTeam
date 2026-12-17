param([ValidateRange(2,25)][int]$Cycles=10,[string]$OutputDirectory='artifacts/network/stabilization/isolation-after',[switch]$SignalingOnly)
$ErrorActionPreference='Stop';Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
New-Item -ItemType Directory -Force $OutputDirectory|Out-Null
$probe=Join-Path (Get-Location) 'build/network/bin/Release/3TView.ResourceProbe.exe'
foreach($mode in $(if($SignalingOnly){@()}else{@('com','mf','gpu','encoder','encoder-shared','decoder','rtc')})) {
    & $probe $mode $Cycles (Join-Path $OutputDirectory "$mode.csv") > (Join-Path $OutputDirectory "$mode.log") 2>&1
    if($LASTEXITCODE -ne 0){throw "Component probe failed: $mode"}
}
$secrets=Join-Path (Get-Location) ('.tools/resource-isolation/'+[Guid]::NewGuid().ToString('N'))
$dotnet=Join-Path (Get-Location) '.tools/dotnet10/dotnet.exe';if(!(Test-Path $dotnet)){$dotnet=(Get-Command dotnet.exe -ErrorAction Stop).Source}
$dll=Join-Path (Get-Location) 'server/ThreeTView.Signaling/bin/Release/net10.0/ThreeTView.Signaling.dll'
& $dotnet $dll --provision $secrets;if($LASTEXITCODE -ne 0){throw 'Secure probe provisioning failed'}
$listener=New-Object Net.Sockets.TcpListener ([Net.IPAddress]::Loopback),0;$listener.Start();$port=$listener.LocalEndpoint.Port;$listener.Stop()
$settings=Get-Content (Join-Path $secrets 'server.json') -Raw|ConvertFrom-Json;$settings.port=$port;$settings|ConvertTo-Json -Depth 8|Set-Content (Join-Path $secrets 'server.json') -Encoding UTF8
$device=Get-Content (Join-Path $secrets 'host.json') -Raw|ConvertFrom-Json;$device.url="wss://localhost:$port/ws";$device|ConvertTo-Json -Depth 8|Set-Content (Join-Path $secrets 'host.json') -Encoding UTF8
$serverProcess=$null
try {
    $env:NOVA_SIGNAL_CONFIG=Join-Path $secrets 'server.json'
    $serverProcess=Start-Process -FilePath $dotnet -ArgumentList ('"'+$dll+'"') -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $OutputDirectory 'server.log') -RedirectStandardError (Join-Path $OutputDirectory 'server.err.log')
    Start-Sleep -Seconds 2;if($serverProcess.HasExited){throw 'Isolation signaling service failed'}
    & $probe signaling $Cycles (Join-Path $OutputDirectory 'signaling.csv') (Join-Path $secrets 'host.json') > (Join-Path $OutputDirectory 'signaling.log') 2>&1
    if($LASTEXITCODE -ne 0){throw 'Secure signaling isolation failed'}
}finally{if($serverProcess -and !$serverProcess.HasExited){Stop-Process -Id $serverProcess.Id};Remove-Item Env:NOVA_SIGNAL_CONFIG -ErrorAction SilentlyContinue}
Write-Host 'Component isolation complete: no desktop capture or fake video used. Inspect handle type snapshots and event lifetimes.'
