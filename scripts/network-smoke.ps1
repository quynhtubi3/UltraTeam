param([ValidateSet('Basic','Loss','Interruption','Expiry')][string]$Mode='Basic', [ValidateRange(4,3592)][int]$Seconds=10,
      [ValidateSet('Static','WindowDrag','DocumentScroll')][string]$Workload='Static', [int]$Width=1280,[int]$Height=720,
      [ValidateSet('low-latency','balanced','high-quality')][string]$Profile='low-latency',
      [string]$OutputDirectory='', [string]$Binary='build/network/bin/Release/3TViewer.Network.exe',
      [string]$LanLocalAddress='',
      [ValidateRange(0,5)][int]$LossPercent=1,[int]$BurstLength=1,[int]$DelayMs=0,[int]$JitterMs=0,[int]$BlackoutMs=0,[int]$ReconnectCuts=0,[switch]$CancelViewer,[switch]$ResourceDiagnostics,[switch]$GpuTimings,[switch]$LegacyBaseline)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
$root=(Get-Location).Path
$output=Join-Path $root ('artifacts/network/'+$Mode.ToLowerInvariant())
if($OutputDirectory){$output=[IO.Path]::GetFullPath($OutputDirectory)}
New-Item -ItemType Directory -Force $output | Out-Null
$secrets=Join-Path $root ('.tools/network-tests/'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $secrets | Out-Null
$identity=[System.Security.Principal.WindowsIdentity]::GetCurrent().Name
& icacls.exe $secrets /inheritance:r /grant:r ('{0}:(OI)(CI)F' -f $identity) | Out-Null
if($LASTEXITCODE -ne 0){throw 'Cannot restrict test credential directory'}
$dotnet=Join-Path $root '.tools/dotnet10/dotnet.exe'
if(!(Test-Path $dotnet)) {$dotnet=(Get-Command dotnet.exe -ErrorAction Stop).Source}
$serverDll=Join-Path $root 'server/ThreeTView.Signaling/bin/Release/net10.0/ThreeTView.Signaling.dll'
$binary=[IO.Path]::GetFullPath($Binary)
if($LanLocalAddress){
    if(!(Get-NetIPAddress -AddressFamily IPv4|Where-Object IPAddress -eq $LanLocalAddress)){throw 'LAN-local diagnostic requires an assigned local address'}
    $plannedPeer='10.254.254.254';if($plannedPeer -eq $LanLocalAddress){$plannedPeer='10.254.254.253'}
    & $dotnet $serverDll --provision-lan $secrets $LanLocalAddress $plannedPeer 8443
    if($LASTEXITCODE -ne 0){throw 'LAN provisioning failed'}
    $localViewer=Get-Content (Join-Path $secrets 'viewer-package/viewer.json') -Raw|ConvertFrom-Json
    $localViewer.bindAddress=$LanLocalAddress;$localViewer.trustedRootFile=Join-Path $secrets 'root.cer'
    $localViewer|ConvertTo-Json -Depth 8|Set-Content (Join-Path $secrets 'viewer.json') -Encoding UTF8
    Write-Host 'LOCAL TWO-PROCESS DIAGNOSTIC on one physical computer using its assigned non-loopback address. NOT physical LAN acceptance. Planned peer address is not contacted.'
}else{& $dotnet $serverDll --provision $secrets}
if($LASTEXITCODE -ne 0){throw 'Provisioning failed'}
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class NovaWindowTest {
 [DllImport("user32.dll")] public static extern IntPtr GetDlgItem(IntPtr parent,int id);
 [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr window);
 [DllImport("user32.dll")] public static extern bool IsWindowEnabled(IntPtr window);
 [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr window,uint message,IntPtr wp,IntPtr lp);
 [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);
}
'@
$processes=New-Object System.Collections.Generic.List[System.Diagnostics.Process]
function Launch([string]$Name,[string]$Config,[int]$Duration) {
    $arguments=@('--config',('"'+$Config+'"'),'--allow-software','--seconds',"$Duration",'--width',"$Width",'--height',"$Height",'--csv',('"'+(Join-Path $output "$Name.csv")+'"'))
    if(!$LegacyBaseline){$arguments+=@('--profile',$Profile)}
    $p=Start-Process -FilePath $binary -ArgumentList $arguments -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $output "$Name.log") -RedirectStandardError (Join-Path $output "$Name.err.log")
    $null=$p.Handle # Retain the process handle so PowerShell can retrieve ExitCode after exit.
    $processes.Add($p);return $p
}
function Wait-Log([string]$Name,[string]$Pattern,[int]$Timeout=30) {
    $limit=[DateTime]::UtcNow.AddSeconds($Timeout)
    while([DateTime]::UtcNow -lt $limit) {
        if((Test-Path (Join-Path $output "$Name.log")) -and (Select-String -LiteralPath (Join-Path $output "$Name.log") -Pattern $Pattern -Quiet)) {return}
        Start-Sleep -Milliseconds 100
    }
    throw "Timeout waiting for $Name / $Pattern; inspect $output"
}
$server=$null
$documentWindow=$null
try {
    $env:NOVA_SIGNAL_CONFIG=Join-Path $secrets 'server.json'
    if($Mode -eq 'Expiry') {
        $settings=Get-Content $env:NOVA_SIGNAL_CONFIG -Raw | ConvertFrom-Json
        $settings.sessionSeconds=3
        $settings | ConvertTo-Json -Depth 8 | Set-Content $env:NOVA_SIGNAL_CONFIG -Encoding UTF8
    }
    $server=Start-Process -FilePath $dotnet -ArgumentList ('"'+$serverDll+'"') -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $output 'server.log') -RedirectStandardError (Join-Path $output 'server.err.log')
    Start-Sleep -Seconds 2
    if($server.HasExited){throw 'Signaling server failed to start; inspect server logs (port 8443 must be free)'}
    $config=Get-Content (Join-Path $secrets 'host.json') -Raw | ConvertFrom-Json
    $rate=0;if($Mode -eq 'Loss'){$rate=$LossPercent}
    foreach($field in @{testLossPercent=$rate;testBurstLength=$BurstLength;testDelayMs=$DelayMs;testJitterMs=$JitterMs;testBlackoutStartMs=3000;testBlackoutDurationMs=$BlackoutMs;diagnosticOwnership=[bool]$ResourceDiagnostics;diagnosticGpuTiming=[bool]$GpuTimings}.GetEnumerator()){$config|Add-Member -Force -NotePropertyName $field.Key -NotePropertyValue $field.Value}
    $config | ConvertTo-Json -Depth 8 | Set-Content (Join-Path $secrets 'host.json') -Encoding UTF8
    $v=Get-Content (Join-Path $secrets 'viewer.json') -Raw | ConvertFrom-Json;$v|Add-Member -Force -NotePropertyName diagnosticOwnership -NotePropertyValue ([bool]$ResourceDiagnostics);$v|Add-Member -Force -NotePropertyName testSignalingCuts -NotePropertyValue $ReconnectCuts;$v|ConvertTo-Json -Depth 8|Set-Content (Join-Path $secrets 'viewer.json') -Encoding UTF8
    $hostProcess=Launch 'host' (Join-Path $secrets 'host.json') ($Seconds+8)
    Wait-Log 'host' 'AUTHENTICATED'
    $viewerProcess=Launch 'viewer' (Join-Path $secrets 'viewer.json') $Seconds
    Wait-Log 'host' 'HOST_APPROVAL_REQUIRED'
    Start-Sleep -Seconds 1
    if(Select-String -LiteralPath (Join-Path $output 'host.log') -Pattern 'Encoder:|SESSION_APPROVED|PEER_AUTHENTICATED' -Quiet){throw 'Unexpected pre-approval media initialization'}
    # Exercise the visible local approval button, never an auto-approval protocol bypass.
    $hostProcess.Refresh();$window=$hostProcess.MainWindowHandle
    $button=[NovaWindowTest]::GetDlgItem($window,100)
    if(!$button -or ![NovaWindowTest]::IsWindowVisible($button) -or ![NovaWindowTest]::IsWindowEnabled($button)){throw 'Host approval button unavailable'}
    [void][NovaWindowTest]::PostMessage($window,0x111,[IntPtr]100,[IntPtr]::Zero)
    Wait-Log 'viewer' 'PEER_AUTHENTICATED'
    if($Workload -eq 'WindowDrag' -or $Workload -eq 'DocumentScroll') {
        Write-Host "Workload: $Workload on the actual local desktop; DXGI remains the sole video source. No remote input."
        $viewerProcess.Refresh()
        [void][NovaWindowTest]::SetWindowPos($viewerProcess.MainWindowHandle,[IntPtr]::Zero,760,30,1000,620,0x14)
        $documentWindow=$null
        if($Workload -eq 'DocumentScroll') {
            Add-Type -AssemblyName System.Windows.Forms,System.Drawing
            $documentWindow=New-Object Windows.Forms.Form;$documentWindow.Text='ThreeTView LOCAL document-scrolling benchmark';$documentWindow.StartPosition='Manual';$documentWindow.Location=New-Object Drawing.Point 20,480;$documentWindow.Size=New-Object Drawing.Size 680,420
            $documentBox=New-Object Windows.Forms.RichTextBox;$documentBox.Dock='Fill';$documentBox.ReadOnly=$true;$documentBox.Font=New-Object Drawing.Font 'Consolas',12
            $documentBox.Text=(1..1000|ForEach-Object{"Line $_ : ThreeTView documented desktop scrolling workload. Capture actual Windows text, preserve geometry and glyph clarity."}) -join "`r`n"
            $documentWindow.Controls.Add($documentBox);$documentWindow.Show();[Windows.Forms.Application]::DoEvents()
        }
        $end=[DateTime]::UtcNow.AddSeconds($Seconds);$interrupt=[DateTime]::UtcNow.AddSeconds(3);$step=0
        while(!$viewerProcess.HasExited -and [DateTime]::UtcNow -lt $end) {
            if($CancelViewer -and [DateTime]::UtcNow -ge $interrupt){[void][NovaWindowTest]::PostMessage($viewerProcess.MainWindowHandle,0x10,[IntPtr]::Zero,[IntPtr]::Zero);break}
            if($Mode -eq 'Interruption' -and $server -and [DateTime]::UtcNow -ge $interrupt){Stop-Process -Id $server.Id;$server.WaitForExit();$server=$null}
            if($Workload -eq 'DocumentScroll'){[void][NovaWindowTest]::PostMessage($documentBox.Handle,0x115,[IntPtr]1,[IntPtr]::Zero);[Windows.Forms.Application]::DoEvents()}
            else {[void][NovaWindowTest]::SetWindowPos($window,[IntPtr]::Zero,(20+[int](100*(1+[Math]::Sin($step/10.0)))),30,680,420,0x14)}
            ++$step;Start-Sleep -Milliseconds 33
        }
        if($documentWindow){$documentWindow.Close();$documentWindow.Dispose()}
    } elseif($Mode -eq 'Interruption') {
        Start-Sleep -Seconds 3
        Stop-Process -Id $server.Id; $server.WaitForExit();$server=$null
    }
    if(!$viewerProcess.WaitForExit(($Seconds+35)*1000)){throw 'Viewer cleanup timeout'}
    if(!$hostProcess.WaitForExit(25000)){throw 'Host cleanup timeout'}
    if($Mode -eq 'Interruption') {
        foreach($p in @($hostProcess,$viewerProcess)){if($p.ExitCode -ne 0 -and $p.ExitCode -ne 2){throw 'Unexpected interruption exit code'}}
        foreach($name in @('host','viewer')){if((Get-Content (Join-Path $output "$name.err.log") -Raw) -match 'NETWORK FAILED:' -and (Get-Content (Join-Path $output "$name.err.log") -Raw) -notmatch 'retry budget exhausted|deadline reached|reconnection was not authorized'){throw 'Unexpected server-loss failure'}}
        if(Select-String -LiteralPath (Join-Path $output 'host.log') -Pattern 'AUTHENTICATED' -Quiet){Write-Host 'Server loss: resumption requires server-side authorization state; absent state safely times out.'}
    } elseif($viewerProcess.ExitCode -ne 0 -or $hostProcess.ExitCode -ne 0){throw "Network process failed: host=$($hostProcess.ExitCode), viewer=$($viewerProcess.ExitCode); inspect peer logs"}
    $result=Get-Content (Join-Path $output 'viewer.log') -Raw
    if($result -notmatch 'NETWORK_RESULT.*presented=([1-9][0-9]*)'){throw 'No real decoded desktop frames were presented'}
    $presented=$Matches[1]
    if($ReconnectCuts -and ([regex]::Matches($result,'PEER_AUTHENTICATED').Count -lt ($ReconnectCuts+1))){throw 'Not all authenticated reconnections succeeded'}
    if($Mode -eq 'Loss' -and $LossPercent -gt 0 -and (Get-Content (Join-Path $output 'host.log') -Raw) -notmatch 'synthetic_drops=([1-9][0-9]*)'){throw 'Impairment was not exercised'}
    if($Mode -eq 'Expiry' -and $result -notmatch 'SESSION_ENDED reason="expired"|AUTHORIZATION_EXPIRED'){throw 'Session expiration was not exercised'}
    if($Mode -eq 'Loss' -and $LossPercent -gt 0){
        if($result -notmatch 'repaired_packets=[1-9][0-9]*'){throw 'No successful NACK repair observed'}
        $presentations=@(Import-Csv (Join-Path $output 'viewer.presentations.csv'))
        if(!$presentations -or [double]$presentations[-1].active_ms -lt ($Seconds-1)*1000){throw 'Video did not remain recovered through the end of the loss test'}
    }
    foreach($name in @('host','viewer')) {
        $resourceRows=@(Import-Csv (Join-Path $output "$name.resources.csv"))
        if($resourceRows | Where-Object {[double]$_.interval_bitrate_bps -gt 1000000000 -or [double]$_.interval_bitrate_bps -lt 0}) {throw "$name bitrate counter is invalid"}
    }
    Write-Host "PASS: $Mode approved real-desktop H264/DTLS-SRTP test; $presented frames presented. Artifacts: $output"
    if($Mode -eq 'Loss'){Write-Host "Synthetic pre-SRTP RTP impairment: $LossPercent percent, burst $BurstLength, delay $DelayMs ms, jitter $JitterMs ms; includes retransmissions. Not a physical network test."}
} finally {
    if($documentWindow){$documentWindow.Dispose()}
    foreach($p in $processes){$p.Refresh();if(!$p.HasExited){[void][NovaWindowTest]::PostMessage($p.MainWindowHandle,0x10,[IntPtr]::Zero,[IntPtr]::Zero);if(!$p.WaitForExit(5000)){Stop-Process -Id $p.Id}}}
    if($server){$server.Refresh();if(!$server.HasExited){Stop-Process -Id $server.Id}}
    Remove-Item Env:NOVA_SIGNAL_CONFIG -ErrorAction SilentlyContinue
    # Credentials remain ACL-restricted and ignored, to permit diagnosis; never copied to reports.
}
