param([ValidateRange(3,300)][int]$Seconds = 10, [switch]$SummarizeOnly,
      [string]$Binary = '.\build\native\3TView.MediaProbe.exe', [string]$OutputDirectory = 'artifacts/engine')
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
. "$PSScriptRoot/test-support.ps1"
$results = @()
foreach ($profile in @('low-latency','balanced','high-quality')) {
    $csv = Join-Path $OutputDirectory "$profile.csv"
    if ($SummarizeOnly) { $log = Get-Content -Raw -LiteralPath (Join-Path $OutputDirectory "$profile.log") }
    else { $log = Invoke-MediaTest $Binary $profile @('--allow-software','--profile',$profile,'--seconds',"$Seconds",'--csv',$csv) $OutputDirectory 0 ($Seconds+20) }
    Assert-MediaCsv $csv $log
    $resources = @(Import-Csv -LiteralPath ([IO.Path]::ChangeExtension($csv,'resources.csv')))
    if (-not $resources.Count) { throw "$profile has no actual resource observations" }
    foreach ($sample in $resources) {
        foreach ($column in @('interval_fps','interval_bitrate_bps','cpu_machine_pct','private_bytes','working_set_bytes','process_handles')) {
            $value = [double]::Parse($sample.$column,[Globalization.CultureInfo]::InvariantCulture)
            if ([double]::IsNaN($value) -or [double]::IsInfinity($value) -or $value -lt 0) { throw "Invalid $profile resource value $column" }
        }
        if ($sample.gpu_busiest_process_engine_pct -ne '') {
            $gpu = [double]::Parse($sample.gpu_busiest_process_engine_pct,[Globalization.CultureInfo]::InvariantCulture)
            if ($gpu -lt 0 -or $gpu -gt 100 -or [double]::IsNaN($gpu)) { throw 'Invalid GPU utilization measurement' }
        }
        if ($sample.max_inflight_frames -ne '1') { throw 'Unbounded media queue policy reported' }
    }
    $rows = @(Import-Csv -LiteralPath $csv)
    $latencies = @($rows | ForEach-Object { [double]::Parse($_.desktop_to_present_return_ms,[Globalization.CultureInfo]::InvariantCulture) } | Sort-Object)
    $log -match 'RESULT frames=(\d+) elapsed_s=([\d.]+) actual_fps=([\d.]+)' | Out-Null
    $p50 = $latencies[[math]::Ceiling(.50*$latencies.Count)-1].ToString('F4',[Globalization.CultureInfo]::InvariantCulture)
    $p95 = $latencies[[math]::Ceiling(.95*$latencies.Count)-1].ToString('F4',[Globalization.CultureInfo]::InvariantCulture)
    $results += [PSCustomObject]@{profile=$profile;frames=$rows.Count;actual_fps=$matches[3];p50_source_event_to_present_ms=$p50;p95_source_event_to_present_ms=$p95;resource_samples=$resources.Count}
}
$results | Export-Csv -NoTypeInformation -LiteralPath (Join-Path $OutputDirectory 'profiles-summary.csv')
$results | Format-Table -AutoSize
Write-Host 'Measured local desktop data only. GPU encode is reported by the actual codec; target FPS is not a measured guarantee. Present return is not photon latency.'
