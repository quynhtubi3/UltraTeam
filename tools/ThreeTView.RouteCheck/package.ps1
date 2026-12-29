# Run from the project's native build environment after configuring build/network.
# Only write to a fresh diagnostic directory. Do not use the release publisher.
[CmdletBinding()]
param([string]$CMake='cmake.exe',[string]$DotNet='dotnet.exe')
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath "$PSScriptRoot\..\..").Path
$network=Join-Path $root 'build\network'
$bin=Join-Path $network 'bin\Release'
$work=Join-Path $root ('build\routecheck-'+[Guid]::NewGuid().ToString('N'))
$publish=Join-Path $work 'published'
$stage=Join-Path $work 'bundle'
$zip=Join-Path $work '3TViewer-RouteCheck.zip'
[void](New-Item -Path $stage -ItemType Directory)
& $CMake --build $network --config Release --target ThreeTView.RouteCheckTests ThreeTView.RouteEngine -j 2
if ($LASTEXITCODE) { throw 'Route diagnostic build failed' }
& "$bin\ThreeTView.RouteCheckTests.exe"
if ($LASTEXITCODE) { throw 'Route diagnostic checks failed' }
& $DotNet publish "$PSScriptRoot\ThreeTView.RouteCheck.csproj" -c Release -r win-x64 --self-contained true -o $publish -p:PublishSingleFile=false
if ($LASTEXITCODE) { throw 'Route diagnostic publish failed' }
$include=@('3TViewer-RouteCheck.exe','3TViewer-RouteCheck.deps.json','3TViewer-RouteCheck.runtimeconfig.json','DOC-TRUOC.txt','THIRD_PARTY_NOTICES.md')
foreach ($item in $include) { Copy-Item -LiteralPath (Join-Path $publish $item) -Destination $stage }
Get-ChildItem -LiteralPath $publish -File -Filter '*.dll' | Copy-Item -Destination $stage
Set-Content -LiteralPath "$stage\B-THU-VOI-A-THUONG.cmd" -Encoding ASCII -Value @(
    '@echo off',
    '"%~dp03TViewer-RouteCheck.exe" --host-probe'
)
foreach ($item in @('engine','licenses','cs','de','es','fr','it','ja','ko','pl','pt-BR','ru','tr','zh-Hans','zh-Hant')) {
    Copy-Item -LiteralPath (Join-Path $publish $item) -Destination $stage -Recurse
}
if ((Get-FileHash -LiteralPath "$stage\engine\3TViewer.Network.exe").Hash -ne
    (Get-FileHash -LiteralPath "$bin\ThreeTView.RouteEngine.exe").Hash) { throw 'Wrong engine' }
$check=Start-Process -FilePath "$stage\3TViewer-RouteCheck.exe" -WorkingDirectory $stage -WindowStyle Hidden -ArgumentList '--self-test' -PassThru
if (!$check.WaitForExit(12000) -or $check.ExitCode -ne 0) { throw 'UI check failed' }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($stage,$zip,[IO.Compression.CompressionLevel]::Fastest,$false)
Get-FileHash -LiteralPath $zip
