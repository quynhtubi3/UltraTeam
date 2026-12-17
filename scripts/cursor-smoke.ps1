param([string]$Binary = '.\build\native\3TView.MediaProbe.exe', [string]$OutputDirectory = 'artifacts/engine')
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class NovaCursorSmoke {
    [StructLayout(LayoutKind.Sequential)] public struct Point { public int X; public int Y; }
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out Point p);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr w, int command);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr w, uint m, IntPtr a, IntPtr b);
}
'@
$saved = New-Object NovaCursorSmoke+Point
if (-not [NovaCursorSmoke]::GetCursorPos([ref]$saved)) { throw 'Cannot read local cursor for restoration' }
$csv = Join-Path $OutputDirectory 'cursor.csv'
$logPath = Join-Path $OutputDirectory 'cursor.log'
Write-Host 'Local cursor test: temporarily moves the OS pointer without clicks/keys; restores its position afterward.'
$process = Start-Process -FilePath $Binary -ArgumentList @('--allow-software','--seconds','20','--csv',"`"$csv`"") -WindowStyle Hidden -PassThru -RedirectStandardOutput $logPath -RedirectStandardError (Join-Path $OutputDirectory 'cursor-error.log')
$null = $process.Handle
try {
    $until = [DateTime]::UtcNow.AddSeconds(8)
    do {
        Start-Sleep -Milliseconds 50; $process.Refresh()
        if ($process.HasExited) { throw 'Cursor media run exited during startup' }
    } until (($process.MainWindowHandle -ne [IntPtr]::Zero -and $process.MainWindowTitle -match '\d+ decoded frames') -or [DateTime]::UtcNow -gt $until)
    $window = $process.MainWindowHandle
    if ($window -eq [IntPtr]::Zero) { throw 'No visible local capture preview' }
    $null = [NovaCursorSmoke]::ShowWindow($window,6)
    Start-Sleep -Milliseconds 300
    for ($i=0; $i -lt 50; $i++) {
        if (-not [NovaCursorSmoke]::SetCursorPos((100+($i*13)%400),(150+($i*7)%200))) { throw 'Local pointer move failed' }
        Start-Sleep -Milliseconds 40
    }
    $null = [NovaCursorSmoke]::ShowWindow($window,9)
    Start-Sleep -Milliseconds 700
    $null = [NovaCursorSmoke]::PostMessage($window,0x10,[IntPtr]::Zero,[IntPtr]::Zero)
    if (-not $process.WaitForExit(5000)) { throw 'Cursor smoke close exceeded deadline' }
    if ($process.ExitCode -ne 0) { throw "Cursor smoke failed: $($process.ExitCode)" }
    $log = Get-Content -Raw -LiteralPath $logPath
    if ($log -notmatch 'separate_cursor_frames=([1-9]\d*) ') { throw 'No separate DXGI cursor was composed; this driver path needs separate investigation' }
    if ($log -notmatch 'pointer_only_acquired=([1-9]\d*) ') { throw 'No real pointer-only DXGI event was processed' }
    $pointerEvents = $matches[1]
    . "$PSScriptRoot/test-support.ps1"
    Assert-MediaCsv $csv $log
    "Cursor smoke PASSED: actual DXGI pointer-only events=$pointerEvents; composed GPU frames and real H264 decode verified. Minimized frames are not claimed as presentations." | Tee-Object -FilePath (Join-Path $OutputDirectory 'cursor-result.log')
} finally {
    $null = [NovaCursorSmoke]::SetCursorPos($saved.X,$saved.Y)
    $process.Refresh()
    if (-not $process.HasExited) { Stop-Process -Id $process.Id -Force }
    $process.Dispose()
}
