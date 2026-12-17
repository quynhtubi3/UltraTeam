param([ValidateRange(8,60)][int]$Seconds=12,[ValidateRange(10,120)][int]$BaselineSeconds=60,[switch]$SkipBaseline,[string]$OutputDirectory='artifacts/network/reliability')
$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
$base=$OutputDirectory
function Run([string]$Name,[string[]]$Arguments) {
    Write-Host "RUN $Name"
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/network-smoke.ps1 -Workload WindowDrag -OutputDirectory "$base/$Name" @Arguments
    if($LASTEXITCODE -ne 0){throw "$Name failed"}
}
if(!$SkipBaseline){Run 'after-1080-60' @('-Seconds',"$BaselineSeconds",'-Width','1920','-Height','1080');Run 'after-720-60' @('-Seconds',"$BaselineSeconds")}
foreach($rate in 0,1,3,5){Run "loss-$rate" @('-Mode','Loss','-Seconds',"$Seconds",'-LossPercent',"$rate")}
foreach($rate in 1,3,5){Run "burst-$rate" @('-Mode','Loss','-Seconds',"$Seconds",'-LossPercent',"$rate",'-BurstLength','3')}
Run 'delay-jitter' @('-Mode','Loss','-Seconds',"$Seconds",'-LossPercent','1','-DelayMs','20','-JitterMs','10')
Run 'blackout' @('-Seconds',"$Seconds",'-BlackoutMs','1000')
Run 'reconnect-3' @('-Seconds','18','-ReconnectCuts','3')
Run 'expired' @('-Mode','Expiry','-Seconds','8')
Run 'cancel' @('-Seconds','10','-CancelViewer')
Run 'server-loss' @('-Mode','Interruption','-Seconds','10')
Write-Host 'Completed synthetic/local suite. Physical-computer, Internet, STUN/TURN tests remain UNVERIFIED.'
