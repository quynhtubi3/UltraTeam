param([Parameter(Mandatory)][string]$LocalAddress,[string]$OutputDirectory='artifacts/network/phase2b/launcher')
$ErrorActionPreference='Stop';Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
if(Test-Path $OutputDirectory){throw 'Choose a fresh output directory'}
New-Item -ItemType Directory -Force $OutputDirectory|Out-Null
$out=[IO.Path]::GetFullPath($OutputDirectory)
$secrets=Join-Path (Get-Location) ('.tools/lan-launcher/'+[Guid]::NewGuid().ToString('N'))
$dotnet=Join-Path (Get-Location) '.tools/dotnet10/dotnet.exe';if(!(Test-Path $dotnet)){$dotnet='dotnet'}
$listener=New-Object Net.Sockets.TcpListener ([Net.IPAddress]::Loopback),0;$listener.Start();$port=$listener.LocalEndpoint.Port;$listener.Stop()
& $dotnet server/ThreeTView.Signaling/bin/Release/net10.0/ThreeTView.Signaling.dll --provision-lan $secrets $LocalAddress 10.254.254.253 $port
if($LASTEXITCODE -ne 0){throw 'Provision failed'}
$v=Get-Content (Join-Path $secrets 'viewer-package/viewer.json') -Raw|ConvertFrom-Json
$v.bindAddress=$LocalAddress;$v.trustedRootFile=Join-Path $secrets 'root.cer'
$v|ConvertTo-Json -Depth 8|Set-Content (Join-Path $secrets 'viewer.json') -Encoding UTF8
Write-Host 'LOCAL ONLY: both roles deliberately bind the same assigned IP. No physical LAN qualification; planned peer is not contacted.'
Add-Type @'
using System;using System.Runtime.InteropServices;
public static class NovaLanApprovalTest {
 [DllImport("user32.dll")] public static extern IntPtr GetDlgItem(IntPtr h,int id);
 [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h,uint m,IntPtr w,IntPtr l);
}
'@
$processes=New-Object Collections.Generic.List[Diagnostics.Process]
function Launch([string]$Role,[int]$Seconds){
    $launchArguments=@('-NoProfile','-ExecutionPolicy','Bypass','-File',('"'+(Join-Path $PSScriptRoot 'run-lan.ps1')+'"'),'-Role',$Role,'-Config',('"'+(Join-Path $secrets ($Role.ToLowerInvariant()+'.json'))+'"'),'-Seconds',"$Seconds",'-AllowSoftware','-OutputDirectory',('"'+(Join-Path $out $Role)+'"'))
    $p=Start-Process powershell.exe -ArgumentList $launchArguments -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $out "$Role.wrapper.log") -RedirectStandardError (Join-Path $out "$Role.wrapper.err.log")
    $null=$p.Handle;$processes.Add($p);return $p
}
function WaitText([string]$Path,[string]$Pattern){$clock=[Diagnostics.Stopwatch]::StartNew();while($clock.Elapsed.TotalSeconds -lt 35){if((Test-Path $Path) -and (Select-String -Path $Path -Pattern $Pattern -Quiet)){return};Start-Sleep -Milliseconds 100};throw "Timeout: $Path / $Pattern"}
try{
    $serverRun=Launch 'Server' 20;WaitText (Join-Path $out 'Server.wrapper.log') 'Now listening'
    $hostRun=Launch 'Host' 16;WaitText (Join-Path $out 'Host/host.log') 'AUTHENTICATED'
    $viewerRun=Launch 'Viewer' 8;WaitText (Join-Path $out 'Host/host.log') 'HOST_APPROVAL_REQUIRED'
    $child=Get-CimInstance Win32_Process -Filter "Name='3TViewer.Network.exe'"|Where-Object ParentProcessId -eq $hostRun.Id
    if(@($child).Count -ne 1){throw 'Expected one owned host process'}
    $native=Get-Process -Id $child.ProcessId;$window=$native.MainWindowHandle
    if(![NovaLanApprovalTest]::IsWindowVisible([NovaLanApprovalTest]::GetDlgItem($window,100))){throw 'Visible approval control missing'}
    [void][NovaLanApprovalTest]::PostMessage($window,0x111,[IntPtr]100,[IntPtr]::Zero)
    foreach($p in $viewerRun,$hostRun){if(!$p.WaitForExit(45000) -or $p.ExitCode -ne 0){throw 'Role launcher failed; inspect wrapper logs'}}
    if(!(Select-String -Path (Join-Path $out 'Viewer/viewer.log') -Pattern 'NETWORK_RESULT.*presented=[1-9][0-9]*' -Quiet)){throw 'No real presented video'}
    Write-Host 'PASS: server/host/viewer launchers, inventory, approved actual H264 and bounded cleanup. One physical computer only.'
}finally{
    foreach($p in $processes){
        Get-CimInstance Win32_Process|Where-Object ParentProcessId -eq $p.Id|ForEach-Object {Stop-Process -Id $_.ProcessId -ErrorAction SilentlyContinue}
        if(!$p.HasExited){Stop-Process -Id $p.Id -ErrorAction SilentlyContinue};$p.Dispose()
    }
}
