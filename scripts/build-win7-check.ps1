# Run in an x86 Native Tools environment. Without ModernRelease this builds a diagnostic only.
[CmdletBinding()]
param(
    [string]$Compiler = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    [switch]$CheckPublic,
    [string]$ModernRelease,
    [switch]$Win7Only,
    [string]$MbedX86
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path $root 'build\win7'
$media = Join-Path $work 'media'
$dotnet = Join-Path $root '.tools\dotnet10\dotnet.exe'
$cmake = Join-Path $root '.tools\cmake\cmake\data\bin\cmake.exe'
$ninja = Join-Path $root '.tools\ninja-venv\Scripts\ninja.exe'
if (!(Test-Path -LiteralPath $dotnet)) { $dotnet = (Get-Command dotnet.exe).Source }
if (!(Test-Path -LiteralPath $cmake)) { $cmake = (Get-Command cmake.exe).Source }
if (!(Test-Path -LiteralPath $ninja)) { $ninja = (Get-Command ninja.exe).Source }
$ctest = Join-Path (Split-Path -Parent $cmake) 'ctest.exe'
if (!(Test-Path -LiteralPath $Compiler -PathType Leaf)) { throw "Inno Setup compiler missing. Specify -Compiler." }

function Invoke-CheckedTool([string]$Tool, [string[]]$Parameters) {
    & $Tool @Parameters
    if ($LASTEXITCODE -ne 0) { throw "$Tool failed with code $LASTEXITCODE" }
}

function Test-CheckProcess([string]$Exe, [string]$Arguments, [bool]$RequireSteps) {
    $start = New-Object System.Diagnostics.ProcessStartInfo
    $start.FileName = $Exe
    $start.WorkingDirectory = Split-Path -Parent $Exe
    $start.Arguments = $Arguments
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.WindowStyle = 'Hidden'
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $proc = [Diagnostics.Process]::Start($start)
    try {
        $output = $proc.StandardOutput.ReadToEndAsync()
        $errors = $proc.StandardError.ReadToEndAsync()
        if (!$proc.WaitForExit(60000)) { throw "Timed out waiting for $Exe" }
        if ($proc.ExitCode -ne 0) { throw "Diagnostic failed with code $($proc.ExitCode) at $Exe" }
        if ($RequireSteps) {
            $lines = $output.Result -split '\r?\n'
            foreach ($step in 'WPF','IDENTITY','PIPE','H264') {
                if ($lines -notcontains "$step=OK") { throw "$step check missing" }
                Write-Host "$step=OK"
            }
            if ($session -and $lines -notcontains 'ENGINE=OK') { throw 'Session worker loader check failed' }
            if (!$session -and ($lines -match '^ENGINE=')) { throw 'Unexpected session build in diagnostic package' }
            $summary = $lines -match '^MEDIA_INPUT=90 ENCODED=\d+ DECODED=\d+ COLORS=\d+$'
            if (!$summary) { throw 'Missing synthetic video counts' }
            Write-Host $summary
        }
    } finally { $proc.Dispose() }
}

Invoke-CheckedTool $cmake @('-S',"$root\native\win7",'-B',$media,'-G','Ninja',"-DCMAKE_MAKE_PROGRAM=$ninja",'-DCMAKE_BUILD_TYPE=Release')
Invoke-CheckedTool $cmake @('--build',$media)
Invoke-CheckedTool $ctest @('--test-dir',$media,'--output-on-failure','--no-tests=error')
$session = [bool]$ModernRelease
if ($Win7Only -and !$session) { throw 'Win7Only requires a matching ModernRelease.' }
if ($session) {
    $ModernRelease = (Resolve-Path -LiteralPath $ModernRelease).Path
    if (!$MbedX86) { $MbedX86 = "$root\build\universal\mbed-x86" }
    $MbedX86 = (Resolve-Path -LiteralPath $MbedX86).Path
    $net = "$work\network"
    Invoke-CheckedTool $cmake @('-S',$root,'-B',$net,'-G','Ninja',"-DCMAKE_MAKE_PROGRAM=$ninja",'-DCMAKE_BUILD_TYPE=Release',
        '-DNOVA_BUILD_NETWORK=ON','-DNOVA_WIN7=ON','-DNOVA_TURN_TLS_PILOT=OFF',"-DNOVA_MBED_ROOT=$MbedX86")
    Invoke-CheckedTool $cmake @('--build',$net,'--target','ThreeTView.Network','Win7IpcTest','Win7SurfaceTest','-j','3')
    Invoke-CheckedTool $ctest @('--test-dir',$net,'-R','^win7_','--output-on-failure','--no-tests=error')
}
Invoke-CheckedTool $dotnet @('build',"$root\tests\Win7Interop",'-c','Release','--nologo','-m:1',"-p:Win7Session=$session")
$interop = "$root\tests\Win7Interop\bin\Release"
Invoke-CheckedTool $dotnet @("$interop\net10.0-windows\Win7Interop.dll","$interop\net48\Win7Interop.exe")
if ($CheckPublic) { Invoke-CheckedTool "$interop\net48\Win7Interop.exe" @('--probe-service') }

$project = "$root\desktop\ThreeTView.Win7"
$bin = "$project\bin\Release\net48"
$dest = Join-Path $work ('package-' + [guid]::NewGuid().ToString('N'))
$stage = Join-Path $dest 'payload'
$null = New-Item -Path $stage -ItemType Directory
$files = @(
    '3TViewer.exe','3TViewer.exe.config','Win7Media.exe',
    'BouncyCastle.Cryptography.dll','Microsoft.Bcl.AsyncInterfaces.dll',
    'System.Buffers.dll','System.IO.Pipelines.dll','System.Memory.dll',
    'System.Net.Http.Json.dll','System.Net.WebSockets.WebSocketProtocol.dll',
    'System.Numerics.Vectors.dll','System.Runtime.CompilerServices.Unsafe.dll',
    'System.Text.Encodings.Web.dll','System.Text.Json.dll',
    'System.Threading.Channels.dll','System.Threading.Tasks.Extensions.dll'
)
foreach ($file in $files) { Copy-Item -LiteralPath "$bin\$file" -Destination $stage }
$assets = Get-Content -LiteralPath "$project\obj\project.assets.json" -Raw -Encoding UTF8 | ConvertFrom-Json
$packages = $assets.packageFolders.PSObject.Properties.Name | Select-Object -First 1
$mit = (Get-Content "$root\licenses\json.txt" -Encoding UTF8 | Select-Object -Skip 4) -join [Environment]::NewLine
@(
    $assets.libraries.PSObject.Properties.Name
    'Microsoft .NET packages and Polyfill - MIT License'
    'Copyright (c) .NET Foundation and Contributors, Microsoft Corporation'
    'Polyfill - Copyright (c) Simon Cropp and contributors'
    $mit
    (Get-Content -LiteralPath "$packages\bouncycastle.cryptography\2.7.0\LICENSE.md" -Raw -Encoding UTF8)
    (Get-Content -LiteralPath "$packages\system.text.json\10.0.16\THIRD-PARTY-NOTICES.TXT" -Raw -Encoding UTF8)
) | Set-Content -LiteralPath "$stage\THIRD-PARTY-NOTICES.txt" -Encoding UTF8

if($session) {
    $null=New-Item -ItemType Directory -Path "$stage\engine"
    $engine="$net\native\win7\session\3TViewer.Network.exe"
    $imports=(& dumpbin.exe /imports $engine) -join ' '
    if($LASTEXITCODE -or !$imports.Contains('KERNEL32.dll') -or
        $imports -match 'MMDevAPI\.dll|WinHttpWebSocket|MFCreateDXGI|CreateDXGIFactory2|SetThreadDescription|GetDpiFor|GetThreadDpiAwareness|api-ms-win-core-winrt'){
        throw 'Review imports for Windows 7 compatibility.'
    }
    Copy-Item -LiteralPath $engine -Destination "$stage\engine"
}
Test-CheckProcess "$stage\3TViewer.exe" '--self-test' $true
$version = [Diagnostics.FileVersionInfo]::GetVersionInfo("$stage\3TViewer.exe").FileVersion
if ($session) {
    Invoke-CheckedTool "$interop\net48\Win7Interop.exe" @('--worker',"$net\native\win7\session\Win7IpcTest.exe")
    & "$PSScriptRoot\package-win7-preview.ps1" -Win7Only:$Win7Only -ModernRelease $ModernRelease -Stage $stage -Dest $dest -Compiler $Compiler -Version $version -Engine "$net\native\win7\session\3TViewer.Network.exe"
    return
}
Invoke-CheckedTool $Compiler @('/Q',"/DStageDir=$stage","/DOutputDir=$dest","/DFileVersion=$version","$root\installer\Win7Check.iss")
$exe = Join-Path $dest '3TViewer-KiemTra-Win7-SP1-x86.exe'
Test-CheckProcess $exe '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SELFTEST=1' $false
Write-Host 'PACKAGE_SELF_TEST=OK'
Write-Host "EXE=$exe"
Write-Host "SHA256=$((Get-FileHash -Algorithm SHA256 -LiteralPath $exe).Hash)"
