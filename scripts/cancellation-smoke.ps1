param([string]$Binary = '.\build\native\3TView.MediaProbe.exe', [string]$OutputDirectory = 'artifacts/review')
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class LocalPreviewTest {
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr window, int x, int y, int width, int height, bool repaint);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr window, int command);
}
'@
$results = @()
foreach ($fps in @(30,1)) {
$logPath = Join-Path $OutputDirectory "lifecycle-$fps.log"
$csv = Join-Path $OutputDirectory "lifecycle-$fps.csv"
$preview = Start-Process -FilePath $Binary -ArgumentList @('--allow-software','--seconds','60','--fps',"$fps",'--csv',"`"$csv`"") -WindowStyle Hidden -PassThru -RedirectStandardOutput $logPath -RedirectStandardError (Join-Path $OutputDirectory "lifecycle-$fps-error.log")
$null = $preview.Handle # Cache the process handle before exit (Windows PowerShell Start-Process quirk).
try {
    $deadline = [DateTime]::UtcNow.AddSeconds(8)
    do {
        Start-Sleep -Milliseconds 100
        $preview.Refresh()
        if ($preview.HasExited) { throw 'Preview exited before cancellation check' }
        $window = $preview.MainWindowHandle
    } until (($window -ne [IntPtr]::Zero -and [LocalPreviewTest]::IsWindowVisible($window) -and $preview.MainWindowTitle -match '\d+ decoded frames') -or [DateTime]::UtcNow -gt $deadline)
    if ($window -eq [IntPtr]::Zero -or -not [LocalPreviewTest]::IsWindowVisible($window)) { throw 'Capture indicator is not visible' }
    if ($preview.MainWindowTitle -notmatch '\d+ decoded frames') { throw 'Preview never presented a real frame' }
    if ($fps -eq 30) {
        if (-not [LocalPreviewTest]::MoveWindow($window,100,100,640,480,$true)) { throw 'Failed to resize preview' }
        Start-Sleep -Milliseconds 700
        $null = [LocalPreviewTest]::ShowWindow($window,6)
        Start-Sleep -Milliseconds 700
        $null = [LocalPreviewTest]::ShowWindow($window,9)
        Start-Sleep -Milliseconds 700
    } else { Start-Sleep -Milliseconds 100 }
    $watch = [Diagnostics.Stopwatch]::StartNew()
    if (-not [LocalPreviewTest]::PostMessage($window, 0x10, [IntPtr]::Zero, [IntPtr]::Zero)) { throw 'Failed to close local preview' }
    if (-not $preview.WaitForExit(5000)) { throw 'Cancellation exceeded 5 seconds' }
    if ($preview.ExitCode -ne 0) { throw "Cancellation exit code $($preview.ExitCode)" }
    if ($fps -eq 1 -and $watch.Elapsed.TotalMilliseconds -gt 750) { throw 'Low-FPS pacing delayed cancellation beyond 750 ms' }
    $log = Get-Content -Raw -LiteralPath $logPath
    if ($fps -eq 30) {
        if ($log -notmatch 'preview_resize=') { throw 'Swap chain was not resized' }
        if ($log -notmatch 'not_presented=([1-9]\d*) ') { throw 'Minimized frames were incorrectly counted as presented' }
    }
    $results += "Visible preview/close cleanup PASSED at $fps FPS target; cancellation_ms=$($watch.Elapsed.TotalMilliseconds)"
} finally {
    $preview.Refresh()
    if (-not $preview.HasExited) { Stop-Process -Id $preview.Id -Force }
    $preview.Dispose()
}
}
$results | Tee-Object -FilePath (Join-Path $OutputDirectory 'lifecycle-result.log')
