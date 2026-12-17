param([ValidateRange(15,3600)][int]$Seconds = 60,
      [string]$Binary = '.\build\native\3TView.MediaProbe.exe', [string]$OutputDirectory = 'artifacts/review')
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
. "$PSScriptRoot/test-support.ps1"
$csv = Join-Path $OutputDirectory 'stability.csv'
$logPath = Join-Path $OutputDirectory 'stability.log'
$process = Start-Process -FilePath $Binary -ArgumentList @('--allow-software','--seconds',"$Seconds",'--csv',"`"$csv`"") -WindowStyle Hidden -PassThru -RedirectStandardOutput $logPath -RedirectStandardError (Join-Path $OutputDirectory 'stability-error.log')
$null = $process.Handle
$watch = [Diagnostics.Stopwatch]::StartNew()
$samples = New-Object 'Collections.Generic.List[object]'
try {
    while (-not $process.HasExited) {
        $process.Refresh()
        if ($process.HasExited) { break }
        $samples.Add([PSCustomObject]@{elapsed_ms=$watch.ElapsedMilliseconds; private_bytes=$process.PrivateMemorySize64; working_set_bytes=$process.WorkingSet64})
        if ($watch.Elapsed.TotalSeconds -gt ($Seconds+15)) { throw 'Stability run exceeded its deadline' }
        Start-Sleep -Milliseconds 500
    }
    $process.WaitForExit()
    if ($process.ExitCode -ne 0) { throw "Stability run exit $($process.ExitCode)" }
    $samples | Export-Csv -NoTypeInformation -LiteralPath (Join-Path $OutputDirectory 'stability-memory.csv')
    $log = Get-Content -Raw -LiteralPath $logPath
    Assert-MediaCsv $csv $log
    $warm = @($samples | Where-Object elapsed_ms -ge 10000)
    if ($warm.Count -eq 0) { throw 'No post-warmup memory observations' }
    $memory = $warm | Measure-Object private_bytes -Minimum -Maximum
    "Real local media stability run PASSED: duration_target_s=$Seconds; memory_samples=$($samples.Count); after_10s_private_min=$($memory.Minimum); after_10s_private_max=$($memory.Maximum). This short run does not establish leak freedom." | Tee-Object -FilePath (Join-Path $OutputDirectory 'stability-result.log')
    $resourceFile = [IO.Path]::ChangeExtension($csv,'resources.csv')
    if (Test-Path -LiteralPath $resourceFile) {
        $resources = @(Import-Csv -LiteralPath $resourceFile | Where-Object { [double]::Parse($_.elapsed_s,[Globalization.CultureInfo]::InvariantCulture) -ge 10 })
        if (-not $resources.Count) { throw 'No post-warmup native resource observations' }
        $ranges = foreach ($column in @('process_handles','gdi_objects','user_objects','private_bytes')) {
            $range = $resources | Measure-Object $column -Minimum -Maximum
            [PSCustomObject]@{resource=$column;first=$resources[0].$column;last=$resources[-1].$column;minimum=$range.Minimum;maximum=$range.Maximum}
        }
        $ranges | Export-Csv -NoTypeInformation -LiteralPath (Join-Path $OutputDirectory 'stability-resource-ranges.csv')
        $ranges | Format-Table -AutoSize
        Write-Host 'Resource ranges are observations, not proof of leak freedom; inspect sustained growth over longer controlled runs.'
    }
} finally {
    $process.Refresh()
    if (-not $process.HasExited) { Stop-Process -Id $process.Id -Force }
    $process.Dispose()
}
