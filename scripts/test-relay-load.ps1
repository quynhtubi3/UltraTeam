# Synthetic H.264 only. No live credentials, screen capture, mic or input.
[CmdletBinding()]
param(
    [ValidateSet('load-8','load-12','load-12-soak','audio-switch')]
    [string[]]$Mode = @('load-8','load-12'),
    [string]$Build = (Join-Path $PSScriptRoot '..\build\network')
)
$ErrorActionPreference = 'Stop'
$exe = (Get-Item -LiteralPath (Join-Path $Build 'bin\Release\ThreeTView.RelayMediaFixture.exe')).FullName
$out = Join-Path $Build ('relay-load-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $out | Out-Null
Write-Host "Log directory $out"
foreach ($case in ($Mode | Select-Object -Unique)) {
    $log = Join-Path $out "$case.log"
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $limit = if ($case -eq 'load-12-soak') { 300 } else { 90 }
    $start = [Diagnostics.ProcessStartInfo]::new($exe, "--$case")
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $process = [Diagnostics.Process]::Start($start)
    try {
        $timedOut = $false
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        $samples = while (!$process.WaitForExit(500)) {
            $process.Refresh()
            if ($process.HasExited) { break }
            if ($timer.Elapsed.TotalSeconds -ge $limit) {
                $timedOut = $true
                Write-Warning "Timeout after $limit seconds in $case"
                $process.Kill()
                $process.WaitForExit()
                break
            }
            [pscustomobject]@{
                elapsedMs = $timer.ElapsedMilliseconds
                cpuMs = $process.TotalProcessorTime.TotalMilliseconds
                workingSetBytes = $process.WorkingSet64
                handles = $process.HandleCount
            }
        }
        [IO.File]::WriteAllText($log, $stdout.Result)
        [IO.File]::WriteAllText((Join-Path $out "$case.err"), $stderr.Result)
        $samples | Export-Csv -LiteralPath (Join-Path $out "$case.csv") -NoTypeInformation
        $lines = Get-Content -LiteralPath $log
        $expected = switch ($case) { 'load-8' {7} 'audio-switch' {3} default {11} }
        $frames = if ($case -eq 'load-12-soak') { 5400 } else { 150 }
        # Compare timestamps from the same receiver clock. Each duration
        # is truncated separately, so their sum can be 1 ms short.
        $cut = @($lines -match '^UDP_CUT ')
        $resumed = @($lines -match '^UDP_TO_FIXTURE ')
        $timingOk = $false
        if ($cut.Count -eq 1 -and $resumed.Count -eq 1 -and
            $cut[0] -match ' detect_ms=(\d+) threshold_s=') {
            $detection = [long]$Matches[1]
            if ($resumed[0] -match '^UDP_TO_FIXTURE first_frame_ms=(\d+) after_detect_ms=(\d+)$') {
                $difference = [long]$Matches[1] - $detection - [long]$Matches[2]
                $timingOk = $difference -in 0,1
            }
        }
        $audioOk = $true
        if ($case -eq 'audio-switch') {
            foreach ($route in 'udp','tls-fixture') {
                foreach ($stream in 10,14,16) {
                    $pattern = "^AUDIO route=$route stream=$stream received=100 played=(98|99|100) invalid=0 "
                    if (@($lines -match $pattern).Count -ne 1) { $audioOk = $false }
                }
            }
        }
        if ($timedOut -or $process.ExitCode -ne 0 -or @($lines -match '^SIBLING frames=').Count -ne $expected -or
            @($lines -match '^MEDIA_TIMING .*slow_submissions=.*slow_delivery=').Count -ne $expected -or
            !($lines -match "^VIDEO_OK frames=$frames ") -or !($lines -match '^TLS_REPAIR .*unrecoverable=0 queued=0$') -or
            !($lines -match '^DIRECT_OK frames=30 reverse=ok') -or !$timingOk -or !$audioOk) {
            $lastStage = $lines -match '^(LOAD slot=|VIDEO_FAILED|UDP_CUT|DIRECT_OK|FRAME_INVALID|REPAIR_DETAIL)' | Select-Object -Last 1
            throw "Failed $case. Timeout=$timedOut. Last stage $lastStage. Inspect $log"
        }
        $peak = ($samples | Measure-Object workingSetBytes -Maximum).Maximum
        $cpu = 100 * $samples[-1].cpuMs / [Math]::Max(1, $samples[-1].elapsedMs)
        'LOAD_RESULT mode={0} cpu_pct_one_core={1:F1} peak_MiB={2:F1}' -f $case,$cpu,($peak / 1MB)
        $lines -match '^(AUDIO |UDP_CUT|TLS_REPAIR|MEDIA_TIMING|UDP_TO_FIXTURE|VIDEO_OK)'
    } finally {
        $process.Dispose()
    }
}
