param([string]$OutputDirectory='artifacts/network/security')
# Negative tests use the real WinHTTP client and TLS server; no media substitute.
$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
$root=(Get-Location).Path
$output=[IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Force $output | Out-Null
$secrets=Join-Path $root ('.tools/network-tests/'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $secrets | Out-Null
& icacls.exe $secrets /inheritance:r /grant:r ('{0}:(OI)(CI)F' -f [System.Security.Principal.WindowsIdentity]::GetCurrent().Name) | Out-Null
if($LASTEXITCODE -ne 0){throw 'Credential ACL failed'}
$dotnet=Join-Path $root '.tools/dotnet10/dotnet.exe'
if(!(Test-Path $dotnet)) {$dotnet=(Get-Command dotnet.exe -ErrorAction Stop).Source}
$dll=Join-Path $root 'server/ThreeTView.Signaling/bin/Release/net10.0/ThreeTView.Signaling.dll'
& $dotnet $dll --provision $secrets
if($LASTEXITCODE -ne 0){throw 'Provisioning failed'}
$other=Join-Path $secrets 'other'
& $dotnet $dll --provision $other
if($LASTEXITCODE -ne 0){throw 'Second CA provisioning failed'}
$server=$null;$client=$null
try {
    $env:NOVA_SIGNAL_CONFIG=Join-Path $secrets 'server.json'
    $server=Start-Process -FilePath $dotnet -ArgumentList ('"'+$dll+'"') -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $output 'server.log') -RedirectStandardError (Join-Path $output 'server.err.log')
    Start-Sleep -Seconds 2
    if($server.HasExited){throw 'Server startup failed (port 8443 must be free)'}
    foreach($case in @('wrong-pin','untrusted-chain','wrong-hostname','wrong-root','invalid-token')) {
        $config=Get-Content (Join-Path $secrets 'host.json') -Raw | ConvertFrom-Json
        switch($case) {
            'wrong-pin' {$config.certificateSha256='0'*64}
            'untrusted-chain' {$config.PSObject.Properties.Remove('trustedRootFile')}
            'wrong-hostname' {$config.url='wss://127.0.0.2:8443/ws'}
            'wrong-root' {$config.trustedRootFile=Join-Path $other 'root.cer'}
            'invalid-token' {$config.token='deliberately-invalid-test-token'}
        }
        $path=Join-Path $secrets ($case+'.json');$config | ConvertTo-Json -Depth 8 | Set-Content $path -Encoding UTF8
        $client=Start-Process -FilePath (Join-Path $root 'build/network/bin/Release/3TViewer.Network.exe') -ArgumentList @('--config',('"'+$path+'"'),'--allow-software','--seconds','1','--csv',('"'+(Join-Path $output ($case+'.csv'))+'"')) -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $output ($case+'.log')) -RedirectStandardError (Join-Path $output ($case+'.err.log'))
        $null=$client.Handle
        if(!$client.WaitForExit(15000)){throw "$case failed to reject promptly"}
        if($client.ExitCode -eq 0 -or $null -eq $client.ExitCode){throw "$case did not fail closed"}
        $log=Get-Content (Join-Path $output ($case+'.log')) -Raw
        if($log -match 'AUTHENTICATED|SESSION_APPROVED|ACTIVE encoder'){throw "$case allowed authentication/capture"}
        Write-Host "PASS ${case}: rejected, no device authentication or capture"
        $client=$null
    }
} finally {
    if($client -and !$client.HasExited){Stop-Process -Id $client.Id}
    if($server -and !$server.HasExited){Stop-Process -Id $server.Id}
    Remove-Item Env:NOVA_SIGNAL_CONFIG -ErrorAction SilentlyContinue
}
