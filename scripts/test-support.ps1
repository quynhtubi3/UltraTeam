function Invoke-MediaTest {
    param([string]$Binary, [string]$Name, [string[]]$MediaArguments, [string]$OutputDirectory,
          [int]$ExpectedExit = 0, [int]$TimeoutSeconds = 30)
    $info = New-Object Diagnostics.ProcessStartInfo
    $info.FileName = (Resolve-Path -LiteralPath $Binary).Path
    # Direct process launch, no shell. These test arguments contain no embedded quotes.
    $quoted = foreach ($argument in $MediaArguments) {
        if ($argument.Contains('"') -or $argument.EndsWith('\')) { throw 'Unsupported test argument quoting' }
        '"' + $argument + '"'
    }
    $info.Arguments = $quoted -join ' '
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $process = New-Object Diagnostics.Process
    $process.StartInfo = $info
    try {
        if (-not $process.Start()) { throw "$Name could not start" }
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        $timedOut = -not $process.WaitForExit($TimeoutSeconds * 1000)
        if ($timedOut) {
            $process.Kill()
            if (-not $process.WaitForExit(5000)) { throw "$Name could not be reaped after termination; Windows driver recovery may be required" }
        }
        $output = $stdout.GetAwaiter().GetResult() + $stderr.GetAwaiter().GetResult()
        $output | Set-Content -LiteralPath (Join-Path $OutputDirectory "$Name.log") -Encoding UTF8
        Write-Host $output
        if ($timedOut) { throw "$Name exceeded its $TimeoutSeconds second test timeout; partial output retained" }
        if ($process.ExitCode -ne $ExpectedExit) { throw "$Name failed: exit $($process.ExitCode), expected $ExpectedExit" }
        return $output
    } finally { $process.Dispose() }
}
function Assert-MediaCsv([string]$Path, [string]$Log) {
    $rows = @(Import-Csv -LiteralPath $Path)
    if (-not $rows.Count) { throw "No frame samples in $Path" }
    if ($Log -notmatch 'RESULT frames=(\d+)') { throw "No result summary for $Path" }
    if ([int]$matches[1] -ne $rows.Count) { throw "CSV/summary frame count mismatch for $Path" }
    $lastPts = -1L
    foreach ($row in $rows) {
        $pts = [long]$row.pts_100ns
        if ($pts -le $lastPts) { throw "Nonmonotonic sample timestamps in $Path" }
        $lastPts = $pts
        if ([long]$row.desktop_qpc -gt [long]$row.acquired_qpc -or [long]$row.acquired_qpc -gt [long]$row.present_return_qpc) { throw "Invalid QPC order in $Path" }
        foreach ($column in @('acquire_wait_ms','gpu_convert_submit_ms','prepare_input_ms','encode_output_ms','decode_output_ms','render_present_ms','desktop_to_present_return_ms')) {
            $value = [double]::Parse($row.$column,[Globalization.CultureInfo]::InvariantCulture)
            if ([double]::IsNaN($value) -or [double]::IsInfinity($value) -or $value -lt 0) { throw "Invalid timing $column in $Path" }
        }
        if ([long]$row.h264_bytes -le 0) { throw "Empty H264 sample in $Path" }
    }
}
