# Local provisioning/import/plan tests only. Never opens a firewall or installs trust.
$ErrorActionPreference='Stop';Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
$root=Join-Path (Get-Location) ('.tools/lan-tool-tests/'+[Guid]::NewGuid().ToString('N'))
$provision=Join-Path $root 'server';$imported=Join-Path $root 'viewer'
$dotnet=Join-Path (Get-Location) '.tools/dotnet10/dotnet.exe';if(!(Test-Path $dotnet)){$dotnet='dotnet'}
& $dotnet server/ThreeTView.Signaling/bin/Release/net10.0/ThreeTView.Signaling.dll --provision-lan $provision 192.168.30.10 192.168.30.20 9443 3tview-test.lan
if($LASTEXITCODE -ne 0){throw 'Provision fixture failed'}
$source=Join-Path $provision 'viewer-package'
$rootHash=(Get-FileHash (Join-Path $source 'root.cer') -Algorithm SHA256).Hash
$pin=(Get-FileHash (Join-Path $source 'server.cer') -Algorithm SHA256).Hash
$rejected=$false
try{& "$PSScriptRoot/import-lan-viewer.ps1" -Source $source -Destination "$imported-wrong" -ExpectedRootSha256 ('0'*64) -ExpectedServerPin $pin}catch{$rejected=$true}
if(!$rejected -or (Test-Path "$imported-wrong")){throw 'Wrong trust fingerprint was not rejected before import'}
& "$PSScriptRoot/import-lan-viewer.ps1" -Source $source -Destination $imported -ExpectedRootSha256 $rootHash -ExpectedServerPin $pin
if(@(Get-ChildItem -LiteralPath $imported -File).Count -ne 3){throw 'Import violated allowlist'}
$viewer=Get-Content (Join-Path $imported 'viewer.json') -Raw|ConvertFrom-Json
if($viewer.trustedRootFile -ne (Join-Path $imported 'root.cer')){throw 'Viewer trust path not relocated'}
& "$PSScriptRoot/lan-firewall.ps1" -Computer A -LocalAddress 192.168.30.10 -PeerAddress 192.168.30.20 -Port 9443
& "$PSScriptRoot/lan-firewall.ps1" -Computer B -LocalAddress 192.168.30.20 -PeerAddress 192.168.30.10
$rejected=$false
try{& "$PSScriptRoot/lan-firewall.ps1" -Computer B -LocalAddress 192.168.30.20 -PeerAddress 8.8.8.8}catch{$rejected=$true}
if(!$rejected){throw 'Public firewall peer accepted'}
foreach($file in @('run-lan.ps1','lan-firewall.ps1','import-lan-viewer.ps1','lan-workload.ps1','test-lan-tools.ps1','network-smoke.ps1','lan-launcher-smoke.ps1')){
    $tokens=$null;$errors=$null;[void][Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot $file),[ref]$tokens,[ref]$errors)
    if($errors){throw "PowerShell parse failed: $file : $errors"}
}
Write-Host 'PASS LAN tool checks: SAN provisioning, correct/wrong fingerprints, allowlist, relocated trust, private-only firewall plans, seven script parsers. Physical LAN UNVERIFIED.'
