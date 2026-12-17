param([switch]$Test,[switch]$SkipNative,[switch]$FetchDependencies,[string]$Generator='Visual Studio 16 2019')
$ErrorActionPreference='Stop';Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
if(!$SkipNative){& "$PSScriptRoot/build-network.ps1" -Generator $Generator -FetchDependencies:$FetchDependencies -Test:$Test}
if(!(Test-Path build/network/bin/Release/3TViewer.Network.exe)){throw 'Build the native engine first'}
$dotnet=Join-Path (Get-Location) '.tools/dotnet10/dotnet.exe';if(!(Test-Path $dotnet)){$dotnet=(Get-Command dotnet.exe -ErrorAction Stop).Source}
& $dotnet build desktop/ThreeTView.Desktop -c Release --nologo
if($LASTEXITCODE -ne 0){throw 'Desktop build failed'}
if($Test){& $dotnet test desktop/ThreeTView.Desktop.Tests -c Release --nologo;if($LASTEXITCODE -ne 0){throw 'Desktop tests failed'}}
Write-Host 'Desktop build complete. Native media remains approval-gated. This is not commercial release qualification.'
