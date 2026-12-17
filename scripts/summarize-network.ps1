param([string]$Directory='artifacts/network/reliability')
$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
function Value($text){$n=0.0;if([double]::TryParse([string]$text,[Globalization.NumberStyles]::Float,[Globalization.CultureInfo]::InvariantCulture,[ref]$n)){return $n};return [double]::NaN}
function Quantile($values,[double]$p){$a=@($values|Where-Object{![double]::IsNaN($_)}|Sort-Object);if(!$a.Count){return [double]::NaN};return $a[[int][Math]::Ceiling($a.Count*$p)-1]}
function Total($rows,[string]$field){$a=@($rows|Where-Object{$_.ContainsKey($field)}|ForEach-Object{$_[''+$field]}|Where-Object{![double]::IsNaN($_)});if(!$a.Count){return [double]::NaN};return ($a|Measure-Object -Sum).Sum}
function Results([string]$path){
    foreach($line in Get-Content -LiteralPath $path){if($line -notlike 'NETWORK_RESULT*'){continue};$row=@{};foreach($m in [regex]::Matches($line,'([a-zA-Z_][a-zA-Z0-9_]*)=([^\s]+)')){$row[$m.Groups[1].Value]=Value $m.Groups[2].Value};$row}
}
$summary=foreach($folder in Get-ChildItem -LiteralPath $Directory -Directory){
    $viewer=Join-Path $folder.FullName 'viewer.log';$hostLog=Join-Path $folder.FullName 'host.log'
    if(!(Test-Path $viewer) -or !(Test-Path $hostLog)){continue}
    $v=@(Results $viewer);$h=@(Results $hostLog);if(!$v.Count -or !$h.Count){continue}
    $present=@(Get-ChildItem -LiteralPath $folder.FullName -Filter 'viewer*.presentations.csv'|ForEach-Object{Import-Csv -LiteralPath $_.FullName})
    $delays=@(Get-ChildItem -LiteralPath $folder.FullName -Filter 'viewer*.delay.csv'|ForEach-Object{Import-Csv -LiteralPath $_.FullName})
    [pscustomobject]@{
        Case=$folder.Name;Presented=($v|ForEach-Object{$_['presented']}|Measure-Object -Sum).Sum
        StreamingSeconds=($v|ForEach-Object{$_['active_seconds']}|Measure-Object -Sum).Sum
        LastSegmentFPS=$v[-1]['media_fps'];PresentationGapP95ms=Quantile @($present|ForEach-Object{Value $_.gap_ms}) .95
        MaxGapMs=Quantile @($present|ForEach-Object{Value $_.gap_ms}) 1
        GapsOver250ms=if($present.Count){@($present|Where-Object{(Value $_.gap_ms)-gt 250}).Count}else{[double]::NaN}
        EstimatedPresentP95ms=Quantile @($delays|ForEach-Object{Value $_.estimated_capture_to_present_return_ms}) .95
        SyntheticDrops=Total $h 'synthetic_drops'
        Retransmissions=Total $h 'retransmissions'
        NackMessages=Total $v 'nack_messages'
        RepairedPackets=Total $v 'repaired_packets'
        Unrecoverable=Total $v 'unrecoverable_packets'
        Pli=($v|ForEach-Object{$_['pli_requests']}|Measure-Object -Sum).Sum
        DecodeErrors=($v|ForEach-Object{$_['decode_errors']}|Measure-Object -Sum).Sum
        QueueDrops=($v|ForEach-Object{$_['dropped']}|Measure-Object -Sum).Sum
        MaxReorderPackets=($v|ForEach-Object{$_['reorder_max_packets']}|Measure-Object -Maximum).Maximum
        MaxImpairmentQueue=($h|ForEach-Object{$_['impairment_max_queue']}|Measure-Object -Maximum).Maximum
        MaxRepairMs=($v|ForEach-Object{$_['max_repair_ms']}|Where-Object{![double]::IsNaN($_)}|Measure-Object -Maximum).Maximum
        Connections=@(Select-String -LiteralPath $viewer -Pattern '^PEER_AUTHENTICATED').Count
    }
}
$summary | Export-Csv -LiteralPath (Join-Path $Directory 'summary.csv') -NoTypeInformation -Encoding UTF8
$summary | Format-Table Case,Presented,LastSegmentFPS,GapsOver250ms,MaxGapMs,RepairedPackets,Unrecoverable,Connections -AutoSize
Write-Host 'Summary is local/synthetic evidence. Missing metrics stay NaN/empty; this is not an Internet benchmark.'
