param([ValidateRange(10,120)][int]$Seconds=30,
      [string]$OutputDirectory='artifacts/network/stabilization/matrix',
      [switch]$IncludeBaseline,
      [string]$BaselineBinary='.tools/checkpoints/74e5985.exe')
$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
function Run([string]$Name,[string[]]$Parameters) {
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/network-smoke.ps1 -Seconds $Seconds -OutputDirectory "$OutputDirectory/$Name" @Parameters
    if($LASTEXITCODE -ne 0){throw "Benchmark failed: $Name"}
}
# The verified binary supports low-latency only. Its paired comparison uses the
# same explicit 30-FPS, 6-Mbit target; it is NOT a Balanced/High Quality baseline.
if($IncludeBaseline) {
    if(!(Test-Path -LiteralPath $BaselineBinary)){throw 'Supply preserved verified 74e5985 binary; never replace it with current output'}
    foreach($height in 720,1080) {
        $width=1280;if($height -eq 1080){$width=1920}
        Run "before-$height-low-latency-window" @('-Binary',$BaselineBinary,'-LegacyBaseline','-Width',"$width",'-Height',"$height",'-Workload','WindowDrag')
        Run "after-$height-low-latency-window" @('-Width',"$width",'-Height',"$height",'-Workload','WindowDrag','-Profile','low-latency')
    }
}
foreach($mode in @(@('720-balanced',1280,720,'balanced'),@('1080-balanced',1920,1080,'balanced'),@('1080-high-quality',1920,1080,'high-quality'))) {
    foreach($workload in 'Static','WindowDrag','DocumentScroll') {
        Run "$($mode[0])-$Workload" @('-Width',"$($mode[1])",'-Height',"$($mode[2])",'-Profile',"$($mode[3])",'-Workload',$workload)
    }
}
Write-Host 'Local two-process benchmarks only. High Quality currently receives the existing 6-Mbit receiver ceiling. Physical LAN/Internet remain UNVERIFIED.'
