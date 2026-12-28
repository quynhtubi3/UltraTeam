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
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        $samples = while (!$process.WaitForExit(500)) {
            $process.Refresh()
            if ($process.HasExited) { break }
            if ($timer.Elapsed.TotalSeconds -ge $limit) {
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
        if ($process.ExitCode -ne 0 -or @($lines -match '^SIBLING frames=').Count -ne $expected -or
            !($lines -match '^VIDEO_OK ') -or !($lines -match '^TLS_REPAIR ') -or
            ($case -eq 'audio-switch' -and @($lines -match '^AUDIO route=').Count -ne 2)) {
            throw "Failed $case. Inspect $log"
        }
        $lines -match '^(AUDIO |UDP_CUT|TLS_REPAIR|MEDIA_TIMING|UDP_TO_FIXTURE|VIDEO_OK)'
    } finally {
        $process.Dispose()
    }
}
