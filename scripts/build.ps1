param([switch]$Test, [string]$OutputDirectory = 'build/native')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $root
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$vs = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vs) { throw 'MSVC x64 tools are required.' }
$vcvars = Join-Path $vs 'VC\Auxiliary\Build\vcvars64.bat'
$env:Path = (Split-Path -Parent $vswhere) + ';' + $env:Path
# Import the developer environment; no permanent machine changes.
New-Item -ItemType Directory -Force -Path 'build' | Out-Null
@("@echo off", "call `"$vcvars`" >nul", 'if errorlevel 1 exit /b 1', 'set') | Set-Content -LiteralPath 'build\environment.cmd' -Encoding Ascii
$environment = & $env:ComSpec /d /c build\environment.cmd
if ($LASTEXITCODE -ne 0) { throw 'vcvars64 failed' }
foreach ($entry in $environment) { if ($entry -match '^([^=]+)=(.*)$') { [Environment]::SetEnvironmentVariable($matches[1], $matches[2], 'Process') } }
Write-Host "MSVC environment: $vs"
Write-Host "Compiler: $((Get-Command cl.exe).Source)"
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$flags = @('/nologo','/std:c++20','/O2','/EHsc','/W4','/permissive-','/DUNICODE','/D_UNICODE','/DNOMINMAX','/DWIN32_LEAN_AND_MEAN','/D_WIN32_WINNT=0x0A00','/Inative',"/Fo$OutputDirectory/","/Fd$OutputDirectory/")
$sources = @('native/main.cpp','native/capture.cpp','native/graphics.cpp','native/codec.cpp','native/pipeline.cpp','native/compositor.cpp')
$libs = @('d3d11.lib','d3dcompiler.lib','dxgi.lib','mfplat.lib','mf.lib','mfuuid.lib','wmcodecdspuuid.lib','ole32.lib','oleaut32.lib','user32.lib','psapi.lib','pdh.lib')
& cl.exe @flags @sources "/Fe$OutputDirectory/3TView.MediaProbe.exe" '/link' @libs
if ($LASTEXITCODE -ne 0) { throw 'Native build failed' }
& cl.exe @flags 'tests/native_tests.cpp' "/Fe$OutputDirectory/3TView.NativeTests.exe" '/link' @libs
if ($LASTEXITCODE -ne 0) { throw 'Native test build failed' }
& cl.exe @flags 'tests/gpu_tests.cpp' "$OutputDirectory/graphics.obj" "$OutputDirectory/capture.obj" "$OutputDirectory/compositor.obj" "/Fe$OutputDirectory/3TView.GpuTests.exe" '/link' @libs
if ($LASTEXITCODE -ne 0) { throw 'GPU test build failed' }
if ($Test) { & (Join-Path $OutputDirectory '3TView.NativeTests.exe'); if ($LASTEXITCODE -ne 0) { throw 'Native tests failed' } }
