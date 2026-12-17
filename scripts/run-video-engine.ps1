param([ValidateSet('LowLatency','Balanced','HighQuality')][string]$Mode = 'Balanced',
      [ValidateRange(1,3600)][int]$Seconds = 30, [switch]$AllowSoftware, [switch]$CpuDecoder, [switch]$VerifyContent,
      [string]$Binary = '.\build\native\3TView.MediaProbe.exe', [string]$OutputDirectory = 'artifacts/engine')
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
if (-not (Test-Path -LiteralPath $Binary)) { throw 'Build first: powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build.ps1 -Test' }
if ($CpuDecoder -and -not $AllowSoftware) { throw 'CpuDecoder requires AllowSoftware' }
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
$profile = @{LowLatency='low-latency';Balanced='balanced';HighQuality='high-quality'}[$Mode]
$runArguments = @('--profile',$profile,'--seconds',"$Seconds",'--csv',(Join-Path $OutputDirectory "$profile-live.csv"))
if ($AllowSoftware) { $runArguments += '--allow-software' }
if ($CpuDecoder) { $runArguments += '--software-decoder' }
if ($VerifyContent) { $runArguments += '--verify-content' }
Write-Host "Local desktop capture: $Mode; close window / Esc to stop. CSV: $OutputDirectory"
& $Binary @runArguments
if ($LASTEXITCODE -ne 0) { throw "Video engine exited with code $LASTEXITCODE" }
