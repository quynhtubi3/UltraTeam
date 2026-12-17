param([switch]$Benchmark, [string]$OutputDirectory = 'artifacts/review', [string]$Binary = '.\build\native\3TView.MediaProbe.exe')
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
. "$PSScriptRoot/test-support.ps1"
$binaryDirectory = Split-Path -Parent (Resolve-Path -LiteralPath $Binary).Path
& (Join-Path $binaryDirectory '3TView.NativeTests.exe')
if ($LASTEXITCODE -ne 0) { throw 'Native contracts failed' }
& (Join-Path $binaryDirectory '3TView.GpuTests.exe')
if ($LASTEXITCODE -ne 0) { throw 'Native GPU resource tests failed' }
$capabilities = Invoke-MediaTest $Binary 'capabilities' @('--probe') $OutputDirectory
$null = Invoke-MediaTest $Binary 'invalid-width' @('--width','1919') $OutputDirectory 2
$null = Invoke-MediaTest $Binary 'unknown-option' @('--unknown') $OutputDirectory 2
$null = Invoke-MediaTest $Binary 'missing-value' @('--fps') $OutputDirectory 2
$null = Invoke-MediaTest $Binary 'cpu-permission' @('--software-decoder') $OutputDirectory 2
$null = Invoke-MediaTest $Binary 'invalid-profile' @('--profile','unknown') $OutputDirectory 2
foreach ($test in @('content','cpu-decoder','padded-cpu-decoder')) {
    $csv = Join-Path $OutputDirectory "$test.csv"
    $media = @('--allow-software','--verify-content','--seconds','3','--csv',$csv)
    if ($test -ne 'content') { $media += '--software-decoder' }
    if ($test -eq 'padded-cpu-decoder') { $media += @('--width','854','--height','482') }
    $log = Invoke-MediaTest $Binary $test $media $OutputDirectory
    Assert-MediaCsv $csv $log
    if ($log -notmatch 'CONTENT_CHECK RGB_PSNR_dB=') { throw "$test did not verify actual decoded content" }
    if ($test -ne 'content' -and $log -notmatch 'dxgi_decode_frames=0 ') { throw "$test did not exercise CPU output" }
}
if ($capabilities -match 'hardware_h264_encoder_count=0') {
    $null = Invoke-MediaTest $Binary 'hardware-required' @('--seconds','1') $OutputDirectory 2
    Write-Host 'Hardware encode smoke BLOCKED: no hardware H264 encoder MFT enumerated. Strict-mode rejection passed.'
} else {
    $csv = Join-Path $OutputDirectory 'hardware.csv'
    $log = Invoke-MediaTest $Binary 'hardware-required' @('--verify-content','--seconds','3','--csv',$csv) $OutputDirectory
    Assert-MediaCsv $csv $log
    if ($log -notmatch 'hardware_encoder=1 ') { throw 'Strict test did not use hardware encoder' }
}
if ($Benchmark) {
    foreach ($trial in 1..3) {
        $csv = Join-Path $OutputDirectory "baseline-$trial.csv"
        $log = Invoke-MediaTest $Binary "baseline-$trial" @('--allow-software','--seconds','10','--csv',$csv) $OutputDirectory
        Assert-MediaCsv $csv $log
    }
}
Write-Host 'Available media smoke tests PASSED; hardware exclusions are reported above.'
