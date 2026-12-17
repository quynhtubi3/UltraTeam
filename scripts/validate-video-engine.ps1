param([switch]$SkipBuild, [ValidateRange(15,3600)][int]$StabilitySeconds = 120,
      [ValidateRange(3,300)][int]$ProfileSeconds = 10, [string]$OutputDirectory = 'artifacts/engine')
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
function Invoke-Check([string]$Script,[string[]]$Parameters) {
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot $Script) @Parameters
    if ($LASTEXITCODE -ne 0) { throw "$Script failed with exit $LASTEXITCODE" }
}
if (-not $SkipBuild) { Invoke-Check 'build.ps1' @('-Test') }
$cmake = Join-Path (Get-Location) '.tools/cmake/cmake/data/bin/cmake.exe'
if (-not (Test-Path -LiteralPath $cmake)) {
    $installed = Get-Command cmake.exe -ErrorAction SilentlyContinue
    if ($installed) { $cmake = $installed.Source }
}
if (Test-Path -LiteralPath $cmake) {
    & $cmake -S . -B build/cmake -A x64 -DCMAKE_RUNTIME_OUTPUT_DIRECTORY=bin
    if ($LASTEXITCODE -ne 0) { throw 'CMake configure failed' }
    & $cmake --build build/cmake --config Release
    if ($LASTEXITCODE -ne 0) { throw 'CMake build failed' }
    & (Join-Path (Split-Path -Parent $cmake) 'ctest.exe') --test-dir build/cmake -C Release --output-on-failure
    if ($LASTEXITCODE -ne 0) { throw 'CTest failed' }
} else { Write-Host 'CTEST NOT EXECUTED: CMake/CTest is not installed; native and real-media scripts still run.' }
Invoke-Check 'smoke.ps1' @('-OutputDirectory',(Join-Path $OutputDirectory 'smoke'))
Invoke-Check 'cancellation-smoke.ps1' @('-OutputDirectory',(Join-Path $OutputDirectory 'lifecycle'))
Invoke-Check 'cursor-smoke.ps1' @('-OutputDirectory',$OutputDirectory)
Invoke-Check 'benchmark-profiles.ps1' @('-Seconds',"$ProfileSeconds",'-OutputDirectory',$OutputDirectory)
Invoke-Check 'stability-smoke.ps1' @('-Seconds',"$StabilitySeconds",'-OutputDirectory',$OutputDirectory)
Write-Host "Available checks completed. Inspect hardware/GPU counter exclusions and results under $OutputDirectory. This does not close unverified Phase 1 hardware gates."
