param(
    [int]$StreamSeconds=20,
    [switch]$KeepWorkspace,
    [switch]$SkipBuild,
    [switch]$MultiSessionOnly,
    [switch]$NToOneOnly,
    [switch]$RenewableSessionOnly,
    [switch]$ManualApproval
)
$ErrorActionPreference='Stop'
if(!$ManualApproval -or @(@($MultiSessionOnly,$NToOneOnly,$RenewableSessionOnly)|Where-Object {[bool]$_}).Count -ne 1){throw 'Choose exactly one scenario plus -ManualApproval. Host approval is never automated.'}
if($RenewableSessionOnly -and ($StreamSeconds -lt 150 -or $StreamSeconds -gt 28800)){throw 'Renewable diagnostic requires StreamSeconds 150..28800. This changes only the local fixture.'}
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
public static class NovaE2E {
    public delegate bool EnumProc(IntPtr hwnd, IntPtr extra);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, EnumProc callback, IntPtr extra);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT point);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, IntPtr process);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint attach, uint attachTo, bool value);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    public static IntPtr FindChildByClass(IntPtr parent, string className) {
        IntPtr found = IntPtr.Zero;
        EnumChildWindows(parent, (hwnd, extra) => {
            var name = new StringBuilder(256);
            GetClassName(hwnd, name, 256);
            if (string.Equals(name.ToString(), className, StringComparison.Ordinal)) { found = hwnd; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }
    public static bool ForceForeground(IntPtr hwnd) {
        if (GetForegroundWindow() == hwnd) return true;
        uint foreground = GetWindowThreadProcessId(GetForegroundWindow(), IntPtr.Zero);
        uint current = GetCurrentThreadId();
        bool attached = foreground != 0 && foreground != current && AttachThreadInput(current, foreground, true);
        bool raised = SetForegroundWindow(hwnd);
        if (attached) AttachThreadInput(current, foreground, false);
        return GetForegroundWindow() == hwnd || raised;
    }
}
public sealed class InputSink : Form {
    private readonly List<string> events = new List<string>();
    public InputSink() {
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        Text = "ThreeTView E2E input sink";
        TopMost = true;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Width = 360; Height = 240; KeyPreview = true;
    }
    protected override void WndProc(ref Message message) {
        lock (events) {
            if (message.Msg == 0x0100 || message.Msg == 0x0101) events.Add((message.Msg == 0x0100 ? "keydown:" : "keyup:") + (((long)message.LParam >> 16) & 0xFF).ToString("X2"));
            else if (message.Msg == 0x0201) events.Add("lbuttondown");
            else if (message.Msg == 0x0200 && events.Count < 32) events.Add("mousemove");
        }
        base.WndProc(ref message);
    }
    public string[] Drain() { lock (events) { var copy = events.ToArray(); events.Clear(); return copy; } }
}
'@ -ReferencedAssemblies 'System.Windows.Forms','System.Drawing'

$stamp=Get-Date -Format 'yyyyMMdd-HHmmss'
$work=Join-Path (Get-Location) ".tools/desktop-e2e/$stamp"
$evidence=Join-Path (Get-Location) "artifacts/desktop/e2e-$stamp"
New-Item -ItemType Directory -Path $work,$evidence -Force | Out-Null
$log=Join-Path $evidence 'e2e.log'
function Note([string]$text){$line="[{0:HH:mm:ss.fff}] {1}" -f (Get-Date),$text;Add-Content -LiteralPath $log -Value $line;Write-Host $line}
$dotnet=Join-Path (Get-Location) '.tools/dotnet10/dotnet.exe'
if(!(Test-Path $dotnet)){$dotnet=(Get-Command dotnet.exe -ErrorAction Stop).Source}
$server=Join-Path (Get-Location) 'server/ThreeTView.Signaling/bin/Release/net10.0/ThreeTView.Signaling.dll'
$desktop=Join-Path (Get-Location) 'desktop/ThreeTView.Desktop/bin/Release/net10.0-windows/3TViewer.exe'
if(!$SkipBuild){
    & $dotnet build server/ThreeTView.Signaling -c Release --nologo | Out-Null
    if($LASTEXITCODE){throw 'Signaling build failed'}
    & $dotnet build desktop/ThreeTView.Desktop -c Release --nologo | Out-Null
    if($LASTEXITCODE){throw 'Desktop build failed'}
}
foreach($required in @($server,$desktop,(Join-Path (Get-Location) 'desktop/ThreeTView.Desktop/bin/Release/net10.0-windows/engine/3TViewer.Network.exe'))){if(!(Test-Path $required)){throw "Missing build output: $required"}}

$serverProcess=$null
function KillTree($process){if($process -and !$process.HasExited){try{& "$env:SystemRoot\System32\taskkill.exe" /T /F /PID $process.Id 2>$null | Out-Null}catch{};Start-Sleep -Milliseconds 300;if(!$process.HasExited){try{Stop-Process -Id $process.Id -Force -ErrorAction Stop}catch{}};try{$process.WaitForExit(5000)}catch{}}}
function Wait-Until([scriptblock]$probe,[string]$what,[int]$seconds=20){
    $clock=[Diagnostics.Stopwatch]::StartNew()
    while($clock.Elapsed.TotalSeconds -lt $seconds){
        $value=& $probe
        if($value){return $value}
        Start-Sleep -Milliseconds 200
    }
    throw "Timeout waiting for $what"
}
function Pump([int]$milliseconds=200){
    $clock=[Diagnostics.Stopwatch]::StartNew()
    while($clock.Elapsed.TotalMilliseconds -lt $milliseconds){[System.Windows.Forms.Application]::DoEvents();Start-Sleep -Milliseconds 10}
}
function Pump-Until([scriptblock]$probe,[string]$what,[int]$seconds=8){
    $clock=[Diagnostics.Stopwatch]::StartNew()
    while($clock.Elapsed.TotalSeconds -lt $seconds){
        [System.Windows.Forms.Application]::DoEvents()
        $value=& $probe
        if($value){return $value}
        Start-Sleep -Milliseconds 50
    }
    throw "Timeout waiting for $what"
}
function Find-Window([int]$processId,[string]$title){
    $root=[System.Windows.Automation.AutomationElement]::RootElement
    $condition=New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$processId)
    foreach($candidate in $root.FindAll([System.Windows.Automation.TreeScope]::Children,$condition)){
        if($candidate.Current.Name -like "*$title*"){return $candidate}
    }
    return $null
}
function Window-Titles([int]$processId){
    $root=[System.Windows.Automation.AutomationElement]::RootElement
    $condition=New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$processId)
    return @($root.FindAll([System.Windows.Automation.TreeScope]::Children,$condition)|ForEach-Object{$_.Current.Name})
}
function Find-ViewerWindow([int]$processId){
    $root=[System.Windows.Automation.AutomationElement]::RootElement
    $condition=New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$processId)
    foreach($candidate in $root.FindAll([System.Windows.Automation.TreeScope]::Children,$condition)){
        $name=$candidate.Current.Name
        if($name -notlike '3TViewer — *'){continue}
        if($name -like '*Yêu cầu kết nối*' -or $name -like '*Chat trong phiên*' -or $name -like '*Nhắn tin*' -or $name -like '*Cài đặt*' -or $name -like '*Đối tác gần đây*'){continue}
        return $candidate
    }
    return $null
}
function Find-Id($element,[string]$id){
    if(!$element){return $null}
    return $element.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty,$id)))
}
function Wait-Id([int]$processId,[string]$title,[string]$id,[int]$seconds=25){
    return Wait-Until { $window=Find-Window $processId $title; if(!$window){return $null}; $element=Find-Id $window $id; if($element){return @($window,$element)}; return $null } "$title / $id" $seconds
}
function Text-Of($element){if(!$element){return ''};return $element.Current.Name}
function Wait-DeviceId([int]$processId,[int]$seconds=60){
    return Wait-Until {
        $window=Find-Window $processId '3TViewer'
        if(!$window){return $null}
        $element=Find-Id $window 'LocalDeviceId'
        if(!$element){return $null}
        $text=(Text-Of $element) -replace '\s',''
        if($text -match '^(?:[0-9A-Fa-f]{24}|[1-9][0-9]{7})$'){return @($window,$element,$text)}
        return $null
    } '3TViewer / LocalDeviceId value' $seconds
}
function Set-Value($element,[string]$value){
    $pattern=$element.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
    $pattern.SetValue($value)
}
function Read-Value($element){return $element.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value}
function Invoke($element){$element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()}
function Toggle($element){$element.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()}
function Read-HostPassword([int]$processId){
    $window,$passwordElement=Wait-Id $processId '3TViewer' 'LocalSessionPassword' 20
    $showElement=Find-Id $window 'ShowSessionPassword'
    for($attempt=0;$attempt -lt 30;$attempt++){
        $text=Text-Of $passwordElement
        if($text -match '^(?:[A-Z2-9]{12}|[1-9][0-9]{3})$'){return $text}
        if($showElement -and $text -notlike '*Chưa*'){
            Toggle $showElement;Start-Sleep -Milliseconds 250
            $passwordElement=Find-Id (Find-Window $processId '3TViewer') 'LocalSessionPassword'
        }
        Start-Sleep -Milliseconds 300
    }
    throw 'Host did not expose a valid temporary password'
}
function Connect-Viewer([int]$processId,[string]$hostId,[string]$password){
    $remoteIdElement=Wait-Until { Find-IdAll $processId 'RemoteDeviceId' } 'RemoteDeviceId' 20
    $remotePasswordElement=Wait-Until { Find-IdAll $processId 'RemotePassword' } 'RemotePassword' 15
    Wait-Until { $element=Find-IdAll $processId 'Connect'; if($element -and $element.Current.IsEnabled){return $element}; return $null } 'enabled Connect button' 40 | Out-Null
    # Changing the ID clears the remembered password, so re-assert both after
    # the text handlers have run or the connect can go out without a secret.
    Set-Value $remoteIdElement $hostId
    Start-Sleep -Milliseconds 250
    Set-Value $remotePasswordElement $password
    Start-Sleep -Milliseconds 250
    if((Read-Value $remoteIdElement) -ne $hostId){Set-Value $remoteIdElement $hostId;Start-Sleep -Milliseconds 250}
    if((Read-Value $remotePasswordElement) -ne $password){Set-Value $remotePasswordElement $password;Start-Sleep -Milliseconds 250}
    $connectElement=Wait-Until { $element=Find-IdAll $processId 'Connect'; if($element -and $element.Current.IsEnabled){return $element}; return $null } 'enabled Connect button' 10
    Invoke $connectElement
}
function Get-CursorPoint(){
    $point=[NovaE2E+POINT]::new()
    if(![NovaE2E]::GetCursorPos([ref]$point)){throw 'GetCursorPos failed'}
    return $point
}
# The physical pointer is shared with the operator and other software. Sample it
# without posting anything so a moving pointer is not misread as remote input;
# host-side injection counters remain the authoritative assertion.
function Measure-CursorDrift([int]$milliseconds=700){
    $first=Get-CursorPoint
    $clock=[Diagnostics.Stopwatch]::StartNew()
    while($clock.Elapsed.TotalMilliseconds -lt $milliseconds){[System.Windows.Forms.Application]::DoEvents();Start-Sleep -Milliseconds 20}
    $second=Get-CursorPoint
    return ([Math]::Abs($second.X-$first.X)+[Math]::Abs($second.Y-$first.Y))
}
function Post-Mouse([IntPtr]$window,[int]$message,[int]$x,[int]$y){
    $packed=(($y -band 0xFFFF) -shl 16) -bor ($x -band 0xFFFF)
    [void][NovaE2E]::PostMessage($window,[uint32]$message,[IntPtr]::Zero,[IntPtr]$packed)
}
function Get-ClientPoint([IntPtr]$window,[double]$nx,[double]$ny,[int]$sourceWidth,[int]$sourceHeight){
    $rect=[NovaE2E+RECT]::new()
    if(![NovaE2E]::GetClientRect($window,[ref]$rect)){throw 'GetClientRect failed'}
    $targetWidth=$rect.Right-$rect.Left;$targetHeight=$rect.Bottom-$rect.Top
    if($targetWidth -lt 2 -or $targetHeight -lt 2){throw "Native video surface too small ($targetWidth x $targetHeight)"}
    $w=$targetWidth;$h=$targetHeight
    if(([uint64]$targetWidth*[uint64]$sourceHeight) -gt ([uint64]$targetHeight*[uint64]$sourceWidth)){$w=[Math]::Max(1,[int](([uint64]$targetHeight*[uint64]$sourceWidth)/[uint64]$sourceHeight))}
    else{$h=[Math]::Max(1,[int](([uint64]$targetWidth*[uint64]$sourceHeight)/[uint64]$sourceWidth))}
    $left=[int](($targetWidth-$w)/2);$top=[int](($targetHeight-$h)/2)
    return [pscustomobject]@{X=[int][Math]::Round($left+$nx*$w);Y=[int][Math]::Round($top+$ny*$h)}
}
# Windows foreground lock can reject a single SetForegroundWindow, especially
# while another window is topmost. Retry through UI Automation before failing.
function Focus-Viewer($window,[IntPtr]$handle,[int]$seconds=6){
    $clock=[Diagnostics.Stopwatch]::StartNew()
    while($clock.Elapsed.TotalSeconds -lt $seconds){
        if([NovaE2E]::ForceForeground($handle)){return $true}
        if($window){try{$window.SetFocus()}catch{}}
        Pump 250
    }
    return [NovaE2E]::ForceForeground($handle)
}
function Paste-Connect-Viewer([int]$processId,[string]$hostId,[string]$password){
    $window,$remoteIdElement=Wait-Id $processId '3TViewer' 'RemoteDeviceId' 20
    $clipboard=Get-Clipboard -Raw
    if($null -eq $clipboard){throw 'Combined copy did not put text on the clipboard'}
    $copied=$clipboard.Trim() -replace "`r`n","`n"
    $expected="3TViewer`nID: $hostId`nMật khẩu: $password"
    if($copied -ne $expected){throw 'Combined copy payload did not contain both the host ID and password'}
    if(!(Focus-Viewer $window ([IntPtr]$window.Current.NativeWindowHandle))){throw 'Viewer could not take foreground focus for credential paste'}
    $remoteIdElement.SetFocus();Pump 250
    [System.Windows.Forms.SendKeys]::SendWait('^v')
    $pasted=Wait-Until {
        $element=Find-Id (Find-Window $processId '3TViewer') 'RemoteDeviceId'
        if($element -and (Read-Value $element) -eq $hostId){return $element}
        return $null
    } 'single-paste remote ID' 10
    if(!$pasted){throw 'A single paste did not fill both credential fields'}
}
function Find-IdAll([int]$processId,[string]$id){
    $root=[System.Windows.Automation.AutomationElement]::RootElement
    $condition=New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$processId)
    foreach($candidate in $root.FindAll([System.Windows.Automation.TreeScope]::Children,$condition)){
        $element=Find-Id $candidate $id
        if($element){return $element}
    }
    return $null
}
function Find-Status([int]$processId){
    $element=Find-IdAll $processId 'MainStatus'
    if($element){return $element}
    return $null
}
function Wait-Status([int]$processId,[string]$pattern,[int]$seconds=20){
    return Wait-Until {
        $element=Find-Status $processId
        if($element){$text=Text-Of $element;if($text -match $pattern){return $text}}
        return $null
    } "main status /$pattern/" $seconds
}
function Wait-Presentation([int]$processId,[string]$what,[int]$seconds=60){
    return Wait-Until {
        $window=Find-ViewerWindow $processId
        if(!$window){return $null}
        $all=$window.FindAll([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::Text)))
        foreach($element in $all){
            $match=[regex]::Match($element.Current.Name,'^([0-9]+[.,][0-9]+) FPS')
            if($match.Success -and [double]($match.Groups[1].Value -replace ',','.') -gt 0){return $element.Current.Name}
        }
        return $null
    } $what $seconds
}
function Start-AppPair([string]$tag,[string]$scenarioProfile){
    $hostRoot=Join-Path $work "$tag-host"
    $viewerRoot=Join-Path $work "$tag-viewer"
    New-Item -ItemType Directory -Path $hostRoot,$viewerRoot -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $hostRoot 'service-profile.json') -Value $scenarioProfile -Encoding UTF8
    Set-Content -LiteralPath (Join-Path $viewerRoot 'service-profile.json') -Value $scenarioProfile -Encoding UTF8
    $hostProcess=Start-Process $desktop -ArgumentList @('--diagnostic-profile',$hostRoot) -PassThru
    $hostWindow,$hostIdElement,$hostId=Wait-DeviceId $hostProcess.Id 40
    $password=Read-HostPassword $hostProcess.Id
    Note "[$tag] host id=$hostId; temporary password available (not logged)"
    $viewerProcess=Start-Process $desktop -ArgumentList @('--diagnostic-profile',$viewerRoot) -PassThru
    $viewerWindow,$viewerIdElement,$viewerId=Wait-DeviceId $viewerProcess.Id 40
    if($viewerId -eq $hostId){throw "Unexpected viewer device id '$viewerId'"}
    Note "[$tag] viewer id=$viewerId"
    return [pscustomobject]@{Host=$hostProcess;Viewer=$viewerProcess;HostId=$hostId;ViewerId=$viewerId;Password=$password}
}
function Get-MediaSummary([string]$root){
    $best=$null;$bestCount=-1;$bestRows=@()
    foreach($file in (Get-ChildItem -Path (Join-Path $root 'diagnostics') -Recurse -Filter media.csv -ErrorAction SilentlyContinue)){
        try{$rows=@(Import-Csv -LiteralPath $file.FullName);if($rows.Count -gt $bestCount){$best=$file;$bestCount=$rows.Count;$bestRows=$rows}}catch{}
    }
    if(!$best){throw "No media telemetry under $root"}
    return @{File=$best;Rows=$bestRows}
}
function Max-Column($rows,[string]$column){
    $maximum=0
    foreach($row in $rows){$value=0;if([int]::TryParse([string]$row.$column,[ref]$value) -and $value -gt $maximum){$maximum=$value}}
    return $maximum
}
# The viewer FPS overlay is opt-in since the title-bar redesign, so presentation
# is proven from native media telemetry instead of on-screen text.
function Max-Presented([string]$file){
    if(!$file){return 0}
    try{return Max-Column @(Import-Csv -LiteralPath $file) 'presented_frames'}catch{return 0}
}
function Wait-PresentedGrowth([string]$file,[long]$baseline,[string]$what,[int]$seconds=20){
    return Wait-Until { $now=Max-Presented $file; if($now -gt $baseline){return $now}; return $null } $what $seconds
}

function Invoke-Scenario([string]$mode,[string]$scenarioProfile,[string]$tag){
    $hostRoot=Join-Path $work "$tag-host"
    $viewerRoot=Join-Path $work "$tag-viewer"
    New-Item -ItemType Directory -Path $hostRoot,$viewerRoot -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $hostRoot 'service-profile.json') -Value $scenarioProfile -Encoding UTF8
    Set-Content -LiteralPath (Join-Path $viewerRoot 'service-profile.json') -Value $scenarioProfile -Encoding UTF8
    $hostProcess=$null;$viewerProcess=$null;$sink=$null
    try {
        $hostProcess=Start-Process $desktop -ArgumentList @('--diagnostic-profile',$hostRoot) -PassThru
        $hostWindow,$hostIdElement,$hostId=Wait-DeviceId $hostProcess.Id 40
        $password=Read-HostPassword $hostProcess.Id
        Note "[$tag] host id=$hostId; temporary password available (not logged)"

        $viewerProcess=Start-Process $desktop -ArgumentList @('--diagnostic-profile',$viewerRoot) -PassThru
        $viewerWindow,$viewerIdElement,$viewerId=Wait-DeviceId $viewerProcess.Id 40
        if($viewerId -eq $hostId){throw "Unexpected viewer device id '$viewerId'"}
        $windowPattern=$viewerWindow.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern)
        if($windowPattern.Current.CanMaximize){throw 'Main window still offers the maximize frame'}
        if(!$windowPattern.Current.CanMinimize){throw 'Main window lost the minimize button'}
        Note "[$tag] viewer id=$viewerId"
        $copyElement=Wait-Until {
            $candidate=Find-Window $hostProcess.Id '3TViewer';$element=Find-Id $candidate 'CopyCredentials'
            if($element -and $element.Current.IsEnabled){return $element}
            return $null
        } 'enabled combined copy button' 15
        Invoke $copyElement
        Paste-Connect-Viewer $viewerProcess.Id $hostId $password
        Note "[$tag] host copied ID+password once; viewer requested the session from a single paste"

        $approveButton='ApproveViewOnly'
        if($mode -eq 'view-control'){$approveButton='ApproveControl'}
        $approveWindow,$approveElement=Wait-Id $hostProcess.Id 'Yêu cầu kết nối' $approveButton 30
        $identity=Find-Id $approveWindow 'IncomingIdentity'
        Note "[$tag] host received approval prompt from $(Text-Of $identity)"
        Invoke $approveElement
        Note "[$tag] host explicitly approved $mode access"

        $viewerSurface=Wait-Until { $window=Find-Window $viewerProcess.Id 'Màn hình từ xa'; if($window){return $window};return $null } 'viewer window' 40
        Note "[$tag] viewer window opened"
        $fpsText=Wait-Until {
            $window=Find-Window $viewerProcess.Id 'Màn hình từ xa';if(!$window){return $null}
            $all=$window.FindAll([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::Text)))
            foreach($element in $all){
                $match=[regex]::Match($element.Current.Name,'^([0-9]+[.,][0-9]+) FPS')
                if($match.Success -and [double]($match.Groups[1].Value -replace ',','.') -gt 0){return $element.Current.Name}
            }
            return $null
        } 'positive viewer presentation metrics' 60
        Note "[$tag] viewer metrics: $fpsText"

        $permissionText=Wait-Until { $window=Find-Window $viewerProcess.Id 'Màn hình từ xa'; $element=Find-Id $window 'ControlPermission'; if($element){$text=Text-Of $element;if($text.Length -gt 0){return $text}}; return $null } 'viewer permission label' 20
        if($mode -eq 'view-control'){
            if($permissionText -notlike '*ĐIỀU KHIỂN*'){throw "Unexpected permission label '$permissionText'"}
        }else{
            if($permissionText -notlike '*CHỈ XEM*'){throw "Unexpected permission label '$permissionText'"}
        }
        Note "[$tag] viewer permission label: $permissionText"

        $codecText=Wait-Until { $window=Find-Window $viewerProcess.Id 'Màn hình từ xa'; $element=Find-Id $window 'CodecInfo'; if($element){$text=Text-Of $element;if($text -match 'H\.264 ([0-9]+)×([0-9]+)'){return $text}}; return $null } 'viewer codec resolution' 20
        $codecMatch=[regex]::Match($codecText,'H\.264 ([0-9]+)×([0-9]+)')
        $sourceWidth=[int]$codecMatch.Groups[1].Value;$sourceHeight=[int]$codecMatch.Groups[2].Value
        Note "[$tag] viewer codec: $codecText"

        Start-Sleep -Seconds ([Math]::Max(3,[Math]::Min($StreamSeconds,8)))
        $rect=$viewerSurface.Current.BoundingRectangle
        if($rect.Width -gt 10 -and $rect.Height -gt 10){
            $bitmap=New-Object System.Drawing.Bitmap ([int]$rect.Width),([int]$rect.Height)
            $graphics=[System.Drawing.Graphics]::FromImage($bitmap)
            try{
                $graphics.CopyFromScreen([int]$rect.X,[int]$rect.Y,0,0,$bitmap.Size)
                $colors=@{}
                for($y=0;$y -lt $bitmap.Height;$y+=[Math]::Max(1,[int]($bitmap.Height/60))){
                    for($x=0;$x -lt $bitmap.Width;$x+=[Math]::Max(1,[int]($bitmap.Width/80))){
                        $colors[$bitmap.GetPixel($x,$y).ToArgb()]=$true
                    }
                }
                if($colors.Count -lt 8){throw "Viewer surface appears blank (distinct sampled colors: $($colors.Count))"}
                $bitmap.Save((Join-Path $evidence "viewer-window-$tag.png"),[System.Drawing.Imaging.ImageFormat]::Png)
                Note "[$tag] viewer surface non-blank: $($colors.Count) distinct sampled colors"
            } finally {$graphics.Dispose();$bitmap.Dispose()}
        }

        $viewerHandle=[IntPtr]$viewerSurface.Current.NativeWindowHandle
        $native=[NovaE2E]::FindChildByClass($viewerHandle,'ThreeTViewNetworkVideo')
        if($native -eq [IntPtr]::Zero){throw 'Viewer native video window not found'}
        Note "[$tag] viewer native video window located"

        if($mode -eq 'view-control'){
            $screens=[System.Windows.Forms.Screen]::AllScreens
            $single=($screens.Count -eq 1)
            $bounds=[System.Windows.Forms.Screen]::PrimaryScreen.Bounds
            $nx=0.5;$ny=0.8
            $sink=New-Object InputSink
            $sink.Location=New-Object System.Drawing.Point ([int]([Math]::Round($bounds.X+($bounds.Width-1)*$nx)-180)),([int]([Math]::Round($bounds.Y+($bounds.Height-1)*$ny)-120))
            $sink.Show();Pump 300
            $targetX=$sink.Left+[int]($sink.Width/2);$targetY=$sink.Top+[int]($sink.Height/2)

            $client=Get-ClientPoint $native $nx $ny $sourceWidth $sourceHeight
            $ambientBefore=Measure-CursorDrift 600
            for($attempt=0;$attempt -lt 3;$attempt++){Post-Mouse $native 0x0200 $client.X $client.Y;Start-Sleep -Milliseconds 120}
            $moved=$null
            try{
                $moved=Wait-Until {
                    $point=Get-CursorPoint
                    if($single){if([Math]::Abs($point.X-$targetX) -le 5 -and [Math]::Abs($point.Y-$targetY) -le 5){return $point}}
                    else{$delta=[Math]::Abs($point.X-$targetX)+[Math]::Abs($point.Y-$targetY);if($delta -le 320){return $point}}
                    return $null
                } 'authorized cursor movement' 10
            }catch{
                if($ambientBefore -gt 1 -or (Measure-CursorDrift 800) -gt 1){
                    Note "[$tag] ambient pointer movement (drift $ambientBefore px) made the cursor-position assertion inconclusive; host mouse counter remains authoritative"
                }else{throw}
            }
            if($moved){Note "[$tag] authorized mouse move: cursor=$($moved.X),$($moved.Y) target=$targetX,$targetY"}
            if(!$single){Note "[$tag] UNVERIFIED multi-monitor mapping: only approximate movement asserted"}
            $sinkEvents=$sink.Drain()
            if($sinkEvents -contains 'mousemove'){Note "[$tag] injected movement reached the foreground sink"}else{Note "[$tag] sink saw no direct movement; host mouse counter remains authoritative"}

            if(!(Focus-Viewer (Find-Window $viewerProcess.Id 'Màn hình từ xa') $viewerHandle)){throw 'Viewer could not take foreground focus for keyboard forwarding'}
            Pump 250
            # TranslateMessage queues WM_CHAR behind anything already posted, so
            # posting up immediately would deliver key-up before the character.
            # Pump between the two messages, as real typing does.
            [void][NovaE2E]::PostMessage($viewerHandle,0x0100,[IntPtr]0x41,[IntPtr]0x001E0001)
            Pump 300
            [void][NovaE2E]::PostMessage($viewerHandle,0x0101,[IntPtr]0x41,[IntPtr]([int64]0xC01E0001))
            Start-Sleep -Milliseconds 700
            Note "[$tag] keyboard forwarding requested (A down/up); host key counters verified after shutdown"

            Post-Mouse $native 0x0201 $client.X $client.Y
            Post-Mouse $native 0x0202 $client.X $client.Y
            $clickEvents=$null
            try{$clickEvents=Pump-Until { $events=$sink.Drain(); if($events -contains 'lbuttondown'){return $events}; return $null } 'injected click at foreground sink' 10}
            catch{if((Measure-CursorDrift 800) -gt 1){Note "[$tag] ambient pointer movement prevented sink click capture; host mouse counter remains authoritative"}else{throw}}
            if($clickEvents){Note "[$tag] authorized mouse click delivered to foreground sink ($($clickEvents -join ','))"}
            $sink.Close();$sink.Dispose();$sink=$null
            Start-Sleep -Milliseconds 1500
            Note "[$tag] input telemetry settled for final counters"
        } else {
            if([NovaE2E]::ForceForeground($viewerHandle)){Pump 200}
            $ambientBefore=Measure-CursorDrift 600
            $before=Get-CursorPoint
            $client=Get-ClientPoint $native 0.5 0.5 $sourceWidth $sourceHeight
            for($attempt=0;$attempt -lt 3;$attempt++){Post-Mouse $native 0x0200 $client.X $client.Y;Start-Sleep -Milliseconds 150}
            [void][NovaE2E]::PostMessage($viewerHandle,0x0100,[IntPtr]0x41,[IntPtr]0x001E0001)
            Pump 300
            [void][NovaE2E]::PostMessage($viewerHandle,0x0101,[IntPtr]0x41,[IntPtr]([int64]0xC01E0001))
            Start-Sleep -Milliseconds 1500
            $after=Get-CursorPoint
            $delta=[Math]::Abs($after.X-$before.X)+[Math]::Abs($after.Y-$before.Y)
            if($delta -gt 1){
                if($ambientBefore -gt 1 -or (Measure-CursorDrift 800) -gt 1){
                    Note "[$tag] physical pointer moved independently (drift $ambientBefore px, delta $delta px); host input counters remain authoritative"
                }else{throw "View-only session moved the host cursor by $delta px"}
            }else{
                Note "[$tag] view-only input remained inert: cursor unchanged at $($after.X),$($after.Y)"
            }
        }

        $disconnect=Wait-Until { $window=Find-Window $viewerProcess.Id 'Màn hình từ xa'; $element=Find-Id $window 'CloseRemoteSession'; if($element -and $element.Current.IsEnabled){return $element}; return $null } 'enabled Disconnect button' 10
        Invoke $disconnect
        Wait-Until { !(Find-Window $viewerProcess.Id 'Màn hình từ xa') } 'viewer window closure' 20 | Out-Null
        Note "[$tag] viewer disconnected; session window closed"

        Start-Sleep -Seconds 2
        $viewerMedia=Get-MediaSummary $viewerRoot
        $hostMedia=Get-MediaSummary $hostRoot
        $presented=Max-Column $viewerMedia.Rows 'presented_frames'
        $decoded=Max-Column $viewerMedia.Rows 'decoded_frames'
        $encoded=Max-Column $hostMedia.Rows 'encoded_frames'
        $applied=Max-Column $hostMedia.Rows 'input_applied'
        $keyApplied=Max-Column $hostMedia.Rows 'input_key_applied'
        $mouseApplied=Max-Column $hostMedia.Rows 'input_mouse_applied'
        if($presented -le 0){throw 'Viewer did not present decoded frames'}
        if($encoded -le 0){throw 'Host did not encode frames'}
        if($mode -eq 'view-control'){
            if($keyApplied -ne 2){throw "Expected exactly one forwarded key pair, got input_key_applied=$keyApplied (synthetic input must never echo)"}
            if($mouseApplied -lt 5){throw "Control session did not apply all forwarded mouse events (input_mouse_applied=$mouseApplied)"}
        }else{
            if($applied -ne 0){throw "View-only session applied remote input (input_applied=$applied)"}
        }
        Note "[$tag] media verified: host encoded=$encoded viewer decoded=$decoded viewer presented=$presented"
        Note "[$tag] input verified: applied=$applied keys=$keyApplied mouse=$mouseApplied"
        Copy-Item $viewerMedia.File.FullName (Join-Path $evidence "$tag-viewer-media.csv")
        Copy-Item $hostMedia.File.FullName (Join-Path $evidence "$tag-host-media.csv")

        $autoOnline=Wait-Status $hostProcess.Id 'Sẵn sàng nhận yêu cầu' 30
        Note "[$tag] host returned to listening automatically after the session ended: $autoOnline"
        $viewerOnline=Wait-Status $viewerProcess.Id 'Sẵn sàng nhận yêu cầu' 40
        Note "[$tag] viewer app also returned to host listening automatically: $viewerOnline"

        if($mode -eq 'view-only'){
            Wait-Until { $window=Find-Window $hostProcess.Id '3TViewer'; Find-Id $window 'ResumeHost' } 'ResumeHost present' 20 | Out-Null
            Note "[$tag] host is already listening; reconnecting without pressing Resume"
            Connect-Viewer $viewerProcess.Id $hostId $password
            $approveWindow,$approveElement=Wait-Id $hostProcess.Id 'Yêu cầu kết nối' 'ApproveViewOnly' 30
            Invoke $approveElement
            Wait-Until { $window=Find-Window $viewerProcess.Id 'Màn hình từ xa'; if($window){return $window};return $null } 'reconnected viewer window' 40 | Out-Null
            $reconnectMetrics=Wait-Presentation $viewerProcess.Id 'reconnected presentation metrics' 60
            Note "[$tag] reconnect verified with a fresh host approval: $reconnectMetrics"

            # Ending a session from the host's own "Ngắt kết nối" must also leave the
            # machine reachable; no manual "Kết nối lại máy chủ" is allowed here.
            # The disconnect control lives in the expandable session dock.
            $openDock=Wait-Until { $element=Find-IdAll $hostProcess.Id 'OpenSession'; if($element -and $element.Current.IsEnabled){return $element}; return $null } 'enabled host session dock opener' 15
            Invoke $openDock
            Start-Sleep -Milliseconds 400
            $hostDisconnect=Wait-Until { $element=Find-IdAll $hostProcess.Id 'DisconnectChatRecipient'; if($element -and $element.Current.IsEnabled){return $element}; return $null } 'enabled host recipient disconnect' 15
            Invoke $hostDisconnect
            Wait-Until { !(Find-Window $viewerProcess.Id 'Màn hình từ xa') } 'viewer closure after host disconnect' 40 | Out-Null
            $hostRelisten=Wait-Status $hostProcess.Id 'Sẵn sàng nhận yêu cầu' 30
            $viewerRelisten=Wait-Status $viewerProcess.Id 'Sẵn sàng nhận yêu cầu' 45
            Note "[$tag] host ended the session; both re-listened without a manual resume: host='$hostRelisten' viewer='$viewerRelisten'"
            Connect-Viewer $viewerProcess.Id $hostId $password
            $approveWindow,$approveElement=Wait-Id $hostProcess.Id 'Yêu cầu kết nối' 'ApproveViewOnly' 30
            Invoke $approveElement
            Wait-Until { Find-Window $viewerProcess.Id 'Màn hình từ xa' } 'viewer window after host-ended session' 40 | Out-Null
            $hostEndMetrics=Wait-Presentation $viewerProcess.Id 'presentation after host-ended session' 60
            Note "[$tag] reconnect after a host-initiated end verified: $hostEndMetrics"

            $regenerate=Wait-Until { $element=Find-IdAll $hostProcess.Id 'RegeneratePassword'; if($element -and $element.Current.IsEnabled){return $element}; return $null } 'enabled RegeneratePassword' 20
            Invoke $regenerate
            $confirm=Wait-Until { $element=Find-IdAll $hostProcess.Id 'ConfirmRegenerate'; if($element){return $element}; return $null } 'regenerate confirmation' 10
            Invoke $confirm
            Wait-Until { !(Find-Window $viewerProcess.Id 'Màn hình từ xa') } 'viewer closure after password rotation' 30 | Out-Null
            $showElement=Find-IdAll $hostProcess.Id 'ShowSessionPassword'
            if($showElement){
                $toggleState=$showElement.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState
                if($toggleState -eq [System.Windows.Automation.ToggleState]::Off){Toggle $showElement}
            }
            $rotated=Wait-Until {
                $element=Find-IdAll $hostProcess.Id 'LocalSessionPassword'
                if($element){$text=Text-Of $element;if($text -match '^(?:[A-Z2-9]{12}|[1-9][0-9]{3})$' -and $text -ne $password){return $text}}
                return $null
            } 'rotated password display' 40
            if(!$rotated){throw 'Password rotation did not produce a new password'}
            Note "[$tag] password rotation revoked the live session and issued a new password"

            Connect-Viewer $viewerProcess.Id $hostId $password
            $stale=Wait-Status $viewerProcess.Id 'Không thể kết nối|Không thể hoàn tất|Phiên không thể tiếp tục|Mật khẩu' 30
            Start-Sleep -Seconds 1
            if(Find-Window $hostProcess.Id 'Yêu cầu kết nối'){throw 'Rotated password still authorized a new approval prompt'}
            Wait-Until { !(Find-Window $viewerProcess.Id 'Màn hình từ xa') } 'viewer closure after stale password' 20 | Out-Null
            Note "[$tag] old password rejected after rotation: $stale"
        }
        return [pscustomobject]@{Mode=$mode;Encoded=$encoded;Decoded=$decoded;Presented=$presented;Applied=$applied;Keys=$keyApplied;Mouse=$mouseApplied}
    }
    finally {
        if($sink){try{$sink.Close()}catch{};try{$sink.Dispose()}catch{}}
        KillTree $viewerProcess
        KillTree $hostProcess
    }
}

function Invoke-RejectionScenario([string]$scenarioProfile){
    $tag='reject'
    $pair=Start-AppPair $tag $scenarioProfile
    try{
        $wrongPassword=if($pair.Password -eq '1234'){'5678'}else{'1234'}
        Connect-Viewer $pair.Viewer.Id $pair.HostId $wrongPassword
        $failure=Wait-Status $pair.Viewer.Id 'Không thể kết nối|Không thể hoàn tất|Phiên không thể tiếp tục|Mật khẩu' 30
        Start-Sleep -Seconds 2
        if(Find-Window $pair.Host.Id 'Yêu cầu kết nối'){throw 'Wrong password produced a host approval prompt'}
        Wait-Until { !(Find-Window $pair.Viewer.Id 'Màn hình từ xa') } 'viewer closure after wrong password' 20 | Out-Null
        Note "[$tag] wrong password rejected without a host prompt: $failure"

        Connect-Viewer $pair.Viewer.Id $pair.HostId $pair.Password
        $approveWindow,$rejectElement=Wait-Id $pair.Host.Id 'Yêu cầu kết nối' 'RejectSession' 30
        Invoke $rejectElement
        Start-Sleep -Seconds 3
        $observed=Find-Status $pair.Viewer.Id
        Note "[$tag] viewer status after rejection: '$(Text-Of $observed)'"
        $denied=Wait-Status $pair.Viewer.Id 'từ chối|Từ chối|denied' 20
        Wait-Until { !(Find-Window $pair.Viewer.Id 'Màn hình từ xa') } 'viewer closure after rejection' 20 | Out-Null
        Wait-Until { !(Find-Window $pair.Host.Id 'Yêu cầu kết nối') } 'host approval dismissal' 20 | Out-Null
        Note "[$tag] host rejection propagated to viewer: $denied"
    } finally {
        KillTree $pair.Viewer
        KillTree $pair.Host
    }
}
function Get-SessionTabs([int]$processId){
    $list=Find-IdAll $processId 'RemoteSessions'
    if(!$list){return}
    $condition=New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::ListItem)
    foreach($item in $list.FindAll([System.Windows.Automation.TreeScope]::Children,$condition)){Write-Output $item}
}
function Find-SessionTab([int]$processId,[string]$deviceId){
    foreach($item in @(Get-SessionTabs $processId)){
        $texts=$item.FindAll([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::Text)))
        foreach($text in $texts){if(($text.Current.Name -replace '\s','') -eq $deviceId){return $item}}
    }
    return $null
}
function Select-SessionTab([int]$processId,[string]$deviceId){
    $item=Wait-Until { Find-SessionTab $processId $deviceId } 'target session tab' 15
    $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Wait-Until { $tab=Find-SessionTab $processId $deviceId; $tab -and $tab.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected } 'selected session tab' 10 | Out-Null
    $window=Find-ViewerWindow $processId
    if(!$window -or !(Focus-Viewer $window ([IntPtr]$window.Current.NativeWindowHandle))){throw 'Could not focus selected tab window'}
    Wait-Presentation $processId 'selected tab presentation' 60 | Out-Null
}
# Tab labels show the peer computer name (all local apps share one machine name),
# so the manual scenario addresses tabs by connect order instead of label text.
function Select-SessionTabAt([int]$processId,[int]$index){
    $item=Wait-Until { $tabs=@(Get-SessionTabs $processId); if($tabs.Count -gt $index){return $tabs[$index]}; return $null } "session tab #$index" 15
    $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Wait-Until { $tabs=@(Get-SessionTabs $processId); $tabs.Count -gt $index -and $tabs[$index].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected } "selected session tab #$index" 10 | Out-Null
    $window=Find-ViewerWindow $processId
    if(!$window -or !(Focus-Viewer $window ([IntPtr]$window.Current.NativeWindowHandle))){throw "Could not focus viewer window for tab #$index"}
}
function Get-ChildEngineIds([int]$processId){
    @(Get-CimInstance Win32_Process -Filter "ParentProcessId=$processId AND Name='3TViewer.Network.exe'" | ForEach-Object { [int]$_.ProcessId })
}
function Wait-NewViewerMedia([string]$root,[string[]]$excluded){
    Wait-Until {
        foreach($file in @(Get-ChildItem -Path (Join-Path $root 'diagnostics') -Recurse -Filter media.csv -ErrorAction SilentlyContinue)){
            if($file.FullName -in $excluded){continue}
            try{if((Max-Column @(Import-Csv -LiteralPath $file.FullName) 'presented_frames') -gt 0){return $file.FullName}}catch{}
        }
        return $null
    } 'new viewer media telemetry' 60
}
function Invoke-MultiSessionScenario([string]$scenarioProfile){
    $apps=@{};$roots=@{};$ids=@{};$passwords=@{}
    try{
        foreach($name in @('A','B','C')){
            $roots[$name]=Join-Path $work "multi-$name"
            New-Item -ItemType Directory -Path $roots[$name] -Force | Out-Null
            Set-Content -LiteralPath (Join-Path $roots[$name] 'service-profile.json') -Value $scenarioProfile -Encoding UTF8
            if($name -eq 'B'){Set-Content -LiteralPath (Join-Path $roots[$name] 'settings.json') -Value '{"StayOnline":true,"MaxRemoteSessions":2}' -Encoding UTF8}
            $apps[$name]=Start-Process $desktop -ArgumentList @('--diagnostic-profile',$roots[$name]) -PassThru
            $window,$element,$deviceId=Wait-DeviceId $apps[$name].Id 40
            $ids[$name]=$deviceId;$passwords[$name]=Read-HostPassword $apps[$name].Id
            Wait-Status $apps[$name].Id 'Sẵn sàng nhận yêu cầu' 40 | Out-Null
        }
        $viewerPid=$apps['B'].Id
        $hostEngine=Wait-Until { $engines=@(Get-ChildEngineIds $viewerPid);if($engines.Count -eq 1){return $engines[0]};return $null } 'B original host engine' 20
        Connect-Viewer $viewerPid $ids['A'] $passwords['A']
        $window,$approve=Wait-Id $apps['A'].Id 'Yêu cầu kết nối' 'ApproveViewOnly' 30
        Invoke $approve
        Select-SessionTab $viewerPid $ids['A']
        $mediaA=Wait-NewViewerMedia $roots['B'] @()
        Note '[multi] B -> A approved view-only and presenting'

        Connect-Viewer $viewerPid $ids['C'] $passwords['C']
        $window,$approve=Wait-Id $apps['C'].Id 'Yêu cầu kết nối' 'ApproveViewOnly' 30
        Select-SessionTab $viewerPid $ids['A']
        Invoke $approve
        $mediaC=Wait-NewViewerMedia $roots['B'] @($mediaA)
        Select-SessionTab $viewerPid $ids['C']
        Wait-Until { @(Get-SessionTabs $viewerPid).Count -eq 2 } 'two simultaneous tabs' 15 | Out-Null
        Wait-Until { $button=Find-IdAll $viewerPid 'Connect';$button -and !$button.Current.IsEnabled } 'configured two-session limit' 15 | Out-Null
        $engines=@(Get-ChildEngineIds $viewerPid)
        if($engines.Count -ne 3 -or $hostEngine -notin $engines){throw 'B did not retain its host engine alongside both viewer engines'}
        foreach($deviceId in @($ids['A'],$ids['C'],$ids['A'],$ids['C'])){Select-SessionTab $viewerPid $deviceId}
        Note '[multi] two independently presenting tabs; limit=2 enforced; original host engine retained'

        Connect-Viewer $apps['C'].Id $ids['B'] $passwords['B']
        $window,$reject=Wait-Id $viewerPid 'Yêu cầu kết nối' 'RejectSession' 30
        Invoke $reject
        Wait-Until { !(Find-Window $apps['C'].Id 'Màn hình từ xa') } 'rejected C -> B window closure' 30 | Out-Null
        $denied=Wait-Until {
            foreach($file in @(Get-ChildItem -LiteralPath (Join-Path $roots['C'] 'diagnostics') -Recurse -Filter session-events.jsonl)){
                foreach($line in @(Get-Content -LiteralPath $file.FullName)){
                    $row=$line | ConvertFrom-Json
                    if($row.type -eq 'session-ended' -and $row.reason -eq 'denied'){return $line}
                }
            }
            return $null
        } 'C outgoing session denial journal' 15
        $denied | Set-Content -LiteralPath (Join-Path $evidence 'multi-rejection.jsonl') -Encoding UTF8
        if(@(Get-SessionTabs $viewerPid).Count -ne 2){throw 'Incoming rejection disturbed outgoing sessions'}
        Select-SessionTab $viewerPid $ids['A']
        Select-SessionTab $viewerPid $ids['C']
        Note '[multi] B received and explicitly rejected an incoming request while both outgoing tabs survived'

        $tab=Find-SessionTab $viewerPid $ids['A']
        Invoke (Find-Id $tab 'CloseRemoteSession')
        Wait-Until { @(Get-SessionTabs $viewerPid).Count -eq 1 } 'only C remains after closing A' 25 | Out-Null
        Select-SessionTab $viewerPid $ids['C']
        Wait-Status $apps['A'].Id 'Sẵn sàng nhận yêu cầu' 30 | Out-Null
        Wait-Until { $button=Find-IdAll $viewerPid 'Connect';$button -and $button.Current.IsEnabled } 'session slot released' 15 | Out-Null
        if($hostEngine -notin @(Get-ChildEngineIds $viewerPid)){throw 'B host engine restarted after tab closure'}
        Connect-Viewer $viewerPid $ids['A'] $passwords['A']
        $window,$approve=Wait-Id $apps['A'].Id 'Yêu cầu kết nối' 'ApproveViewOnly' 30
        Invoke $approve
        Select-SessionTab $viewerPid $ids['A']
        $mediaReconnected=Wait-NewViewerMedia $roots['B'] @($mediaA,$mediaC)
        if(@(Get-SessionTabs $viewerPid).Count -ne 2){throw 'Reconnecting A did not restore two tabs'}
        Note '[multi] closing and reconnecting A preserved C and required fresh approval'

        foreach($deviceId in @($ids['A'],$ids['C'])){
            $tab=Find-SessionTab $viewerPid $deviceId
            Invoke (Find-Id $tab 'CloseRemoteSession')
            Wait-Until { !(Find-SessionTab $viewerPid $deviceId) } 'individual tab closure' 25 | Out-Null
        }
        Wait-Until { !(Find-Window $viewerPid 'Màn hình từ xa') } 'last tab closes viewer window' 20 | Out-Null
        Wait-Status $viewerPid 'Sẵn sàng nhận yêu cầu' 30 | Out-Null
        $engines=@(Get-ChildEngineIds $viewerPid)
        if($engines.Count -ne 1 -or $engines[0] -ne $hostEngine){throw 'Last tab closure did not preserve exactly the original host engine'}
        $results=@('PASS','Scope: three isolated apps on localhost; not physical or Internet qualification')
        foreach($entry in @(@{Name='A';Path=$mediaA},@{Name='C';Path=$mediaC},@{Name='A-reconnect';Path=$mediaReconnected})){
            $rows=@(Import-Csv -LiteralPath $entry.Path)
            $presented=Max-Column $rows 'presented_frames';$decoded=Max-Column $rows 'decoded_frames'
            if($presented -le 0 -or $decoded -le 0){throw 'Missing decoded/presented media evidence for an outgoing session'}
            Copy-Item -LiteralPath $entry.Path -Destination (Join-Path $evidence "multi-viewer-$($entry.Name)-media.csv")
            $results+="$($entry.Name): decoded=$decoded presented=$presented"
        }
        foreach($name in @('A','C')){
            $media=Get-MediaSummary $roots[$name]
            $encoded=Max-Column $media.Rows 'encoded_frames';$applied=Max-Column $media.Rows 'input_applied'
            if($encoded -le 0 -or $applied -ne 0){throw 'Host media or view-only input isolation failed'}
            Copy-Item -LiteralPath $media.File.FullName -Destination (Join-Path $evidence "multi-host-$name-media.csv")
            $results+="host ${name}: encoded=$encoded input_applied=$applied"
        }
        $results+=@('two tabs and background approval: PASS','incoming approval/rejection while viewing: PASS','individual close/reconnect and original host PID: PASS','configured two-session limit: PASS')
        $results | Set-Content -LiteralPath (Join-Path $evidence 'multi-session-result.txt') -Encoding UTF8
        Note '[multi] PASS: two sessions, tab selection, independent reconnect, capacity and host survival'
    }finally{foreach($app in $apps.Values){KillTree $app}}
}
function Wait-ManualViewApproval([int]$processId,[string]$label){
    $clock=[Diagnostics.Stopwatch]::StartNew();$button=$null
    while(!$button){
        $window=Find-Window $processId 'Yêu cầu kết nối'
        if($window){$button=Find-Id $window 'ApproveControl'}
        if($button){break}
        if($clock.Elapsed.TotalSeconds -ge 75){throw "Timeout waiting for approval dialog on $label; windows: $((Window-Titles $processId) -join ' | ')"}
        Start-Sleep -Milliseconds 250
    }
    Note "MANUAL_APPROVAL_REQUIRED: $label. Operator must click Cho phép điều khiển + nhắn tin; no automation will approve."
    Wait-Until {
        if(!(Find-Window $processId 'Yêu cầu kết nối')){return $true}
        $status=Find-Status $processId
        if($status -and (Text-Of $status) -match 'Đã từ chối|hết hạn'){throw 'Operator rejected or approval expired; no media acceptance'}
        return $null
    } "MANUAL control approval $label" 115 | Out-Null
}
function Invoke-ManualMultiSessionScenario([string]$scenarioProfile){
    $apps=@{};$roots=@{};$ids=@{};$passwords=@{};$media=@{};$presented=@{'A'=0;'C'=0}
    $phases=New-Object 'System.Collections.Generic.List[object]'
    $resources=New-Object 'System.Collections.Generic.List[object]'
    try{
        foreach($name in @('A','B','C')){
            $roots[$name]=Join-Path $work "manual-$name"
            New-Item -ItemType Directory -Path $roots[$name] | Out-Null
            Set-Content -LiteralPath (Join-Path $roots[$name] 'service-profile.json') -Value $scenarioProfile -Encoding UTF8
            if($name -eq 'B'){Set-Content -LiteralPath (Join-Path $roots[$name] 'settings.json') -Value '{"StayOnline":true,"MaxRemoteSessions":2}' -Encoding UTF8}
            $apps[$name]=Start-Process $desktop -ArgumentList @('--diagnostic-profile',$roots[$name]) -PassThru
            $window,$element,$ids[$name]=Wait-DeviceId $apps[$name].Id 40
            $passwords[$name]=Read-HostPassword $apps[$name].Id
            Wait-Until { @(Get-ChildEngineIds $apps[$name].Id).Count -ge 1 } "host engine for $name" 40 | Out-Null
        }
        Note 'SCOPE: three isolated local apps on ONE physical computer. Not physical LAN/Internet evidence. Manual control approval, no synthetic input.'
        $viewerPid=$apps['B'].Id
        $hostEngine=Wait-Until { $children=@(Get-ChildEngineIds $viewerPid);if($children.Count -eq 1){return $children[0]};return $null } 'original local Host listener' 20
        foreach($name in @('A','C')){
            Connect-Viewer $viewerPid $ids[$name] $passwords[$name]
            Wait-ManualViewApproval $apps[$name].Id "LOCAL HOST $name (viewer B)"
            $media[$name]=Wait-NewViewerMedia $roots['B'] @($media.Values)
            $tabIndex=if($name -eq 'A'){0}else{1}
            Select-SessionTabAt $viewerPid $tabIndex
            # The consent dialog's only approve action grants control; the tab's
            # permission badge is a non-text border now, so live frames are the check.
            $presented[$name]=Wait-PresentedGrowth $media[$name] $presented[$name] "live presentation from LOCAL HOST $name" 20
            Note "[manual-multi] real video presenting from LOCAL HOST $name (presented=$($presented[$name]))"
        }
        Note ("[manual-multi] tab labels (connect order A,C): "+((@(Get-SessionTabs $viewerPid)|ForEach-Object{$_.Current.Name}) -join ' | '))
        if(@(Get-SessionTabs $viewerPid).Count -ne 2){throw 'Two outgoing tabs did not survive'}
        $engineIds=@(Get-ChildEngineIds $viewerPid)
        if($engineIds.Count -ne 3 -or $hostEngine -notin $engineIds){throw 'Local Host engine was not preserved'}
        $hardware=[ordered]@{scope='single-physical-machine local process stress test';os=(Get-CimInstance Win32_OperatingSystem|Select-Object Caption,Version,BuildNumber);cpu=(Get-CimInstance Win32_Processor|Select-Object Name,NumberOfLogicalProcessors);logicalProcessors=[Environment]::ProcessorCount;ramBytes=(Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory;gpu='Use recorded active codec/path; no GPU acceleration inferred';workload='uncontrolled real desktop and visible application windows'}
        $hardware|ConvertTo-Json -Depth 5|Set-Content (Join-Path $evidence 'manual-hardware.json') -Encoding UTF8
        $processRoles=@{}
        foreach($name in @('A','B','C')){
            $processRoles[$apps[$name].Id]="WPF-$name"
            foreach($child in @(Get-CimInstance Win32_Process -Filter "ParentProcessId=$($apps[$name].Id) AND Name='3TViewer.Network.exe'")){
                $role="Native-$name"
                if($name -eq 'B'){
                    $role='Native-B-listener'
                    foreach($remote in @('A','C')){if($child.CommandLine.IndexOf($media[$remote],[StringComparison]::OrdinalIgnoreCase) -ge 0){$role="Viewer-$remote"}}
                }
                $processRoles[[int]$child.ProcessId]=$role
            }
        }
        $cpuBefore=@{};$lastTick=@{}
        foreach($step in @(@('A',0),@('C',1),@('A',0))){
            $active=$step[0]
            Select-SessionTabAt $viewerPid $step[1]
            $start=[Diagnostics.Stopwatch]::GetTimestamp();$clock=[Diagnostics.Stopwatch]::StartNew()
            Note "[manual-multi] measurement: active=$active, both sessions alive, duration=${StreamSeconds}s; uncontrolled desktop"
            while($clock.Elapsed.TotalSeconds -lt $StreamSeconds){
                foreach($processId in @($processRoles.Keys)){
                    $p=Get-Process -Id $processId -ErrorAction SilentlyContinue
                    if(!$p){continue}
                    $now=[Diagnostics.Stopwatch]::GetTimestamp();$cpuTicks=$p.TotalProcessorTime.Ticks;$cpu=$null
                    if($cpuBefore.ContainsKey($processId)){
                        $seconds=($now-$lastTick[$processId])/[double][Diagnostics.Stopwatch]::Frequency
                        if($seconds -gt 0){$cpu=[Math]::Round(100*($cpuTicks-$cpuBefore[$processId])/1e7/$seconds/[Environment]::ProcessorCount,3)}
                    }
                    $cpuBefore[$processId]=$cpuTicks;$lastTick[$processId]=$now
                    $resources.Add([pscustomobject]@{qpc_us=[Math]::Truncate($now*1e6/[Diagnostics.Stopwatch]::Frequency);active=$active;role=$processRoles[$processId];processId=$processId;cpu_percent_machine=$cpu;private_bytes=$p.PrivateMemorySize64;working_set=$p.WorkingSet64;handles=$p.HandleCount;threads=$p.Threads.Count})
                }
                Start-Sleep -Milliseconds 1000
            }
            $end=[Diagnostics.Stopwatch]::GetTimestamp()
            $presented[$active]=Wait-PresentedGrowth $media[$active] $presented[$active] "new presented frames on tab $active" 15
            $phases.Add([pscustomobject]@{active=$active;start_us=[Math]::Truncate($start*1e6/[Diagnostics.Stopwatch]::Frequency);end_us=[Math]::Truncate($end*1e6/[Diagnostics.Stopwatch]::Frequency);seconds=($end-$start)/[double][Diagnostics.Stopwatch]::Frequency})
        }
        $phases|Export-Csv (Join-Path $evidence 'manual-phases.csv') -NoTypeInformation -Encoding UTF8
        $resources|Export-Csv (Join-Path $evidence 'manual-resources.csv') -NoTypeInformation -Encoding UTF8
        $tab=Wait-Until { $tabs=@(Get-SessionTabs $viewerPid); if($tabs.Count -eq 2){return $tabs[0]}; return $null } 'two session tabs before cleanup' 15
        Invoke (Find-Id $tab 'CloseRemoteSession')
        Wait-Until { @(Get-SessionTabs $viewerPid).Count -eq 1 } 'only C remains after closing A' 25|Out-Null
        Select-SessionTabAt $viewerPid 0
        $presented['C']=Wait-PresentedGrowth $media['C'] $presented['C'] 'C still presenting after closing A' 20
        Note '[manual-multi] closed A independently; C still presenting'
        $tab=@(Get-SessionTabs $viewerPid)[0]
        Invoke (Find-Id $tab 'CloseRemoteSession')
        Wait-Until { @(Get-SessionTabs $viewerPid).Count -eq 0 } 'all session tabs closed' 25|Out-Null
        Wait-Until { !(Find-ViewerWindow $viewerPid) } 'viewer window closed after tab cleanup' 30|Out-Null
        $remaining=@(Get-ChildEngineIds $viewerPid)
        if($remaining.Count -ne 1 -or $remaining[0] -ne $hostEngine){throw 'Viewer engine cleanup or original listener ownership failed'}
        foreach($name in @('A','C')){
            $destination=Join-Path $evidence "manual-viewer-$name";New-Item -ItemType Directory -Path $destination|Out-Null
            Get-ChildItem -LiteralPath (Split-Path -Parent $media[$name]) -File -Filter '*.csv'|Copy-Item -Destination $destination
            $hostSummary=Get-MediaSummary $roots[$name]
            if((Max-Column $hostSummary.Rows 'input_applied') -ne 0){throw 'Unexpected OS input applied during view-only diagnostic'}
            Copy-Item -LiteralPath $hostSummary.File.FullName -Destination (Join-Path $evidence "manual-host-$name.csv")
        }
        @('PASS','Scope: local processes on ONE computer; not physical LAN/Internet','Two manual control approvals, real decoded/presented desktop','No synthetic input; host input_applied=0','Tab switching and independent close: PASS','Original local Host listener preserved; only it remains: PASS','No automatically approved session')|Set-Content (Join-Path $evidence 'manual-result.txt') -Encoding UTF8
        Note '[manual-multi] PASS: manual approval, two real videos, independent close, native viewer process cleanup'
    }finally{foreach($app in $apps.Values){KillTree $app};$passwords.Clear()}
}
# Password expiry is intentionally not exercised here: since preview.13 the
# application password is stable for one app run and the server renews its
# authenticated lease; closing the run (not a countdown) revokes it. Rotation
# and revocation are covered by the reconnect scenario above.
function Invoke-ManualNToOneScenario([string]$scenarioProfile){
    $apps=@{};$roots=@{};$ids=@{};$passwords=@{};$media=@{};$samples=New-Object 'System.Collections.Generic.List[object]'
    try{
        foreach($name in @('H','V1','V2','V3','V4')){
            $roots[$name]=Join-Path $work "n1-$name";New-Item -ItemType Directory -Path $roots[$name]|Out-Null
            Set-Content -LiteralPath (Join-Path $roots[$name] 'view-only-test.flag') -Value 'Manual view-only diagnostic; no implicit approval' -Encoding ASCII
            Set-Content -LiteralPath (Join-Path $roots[$name] 'service-profile.json') -Value $scenarioProfile -Encoding UTF8
            $apps[$name]=Start-Process $desktop -ArgumentList @('--diagnostic-profile',$roots[$name]) -PassThru
            $window,$element,$ids[$name]=Wait-DeviceId $apps[$name].Id 50
            $passwords[$name]=Read-HostPassword $apps[$name].Id
            Wait-Status $apps[$name].Id 'Sẵn sàng nhận yêu cầu' 50|Out-Null
        }
        Note 'N:1 SCOPE: five local WPF processes, ONE physical desktop; four operator-approved view-only viewers, no automated input.'
        Wait-Until {if(@(Get-ChildEngineIds $apps['H'].Id).Count -eq 4){return $true};return $null} 'four independent Host slots' 40|Out-Null
        foreach($name in @('V1','V2','V3','V4')){
            Connect-Viewer $apps[$name].Id $ids['H'] $passwords['H']
            Note "N1_MANUAL_APPROVAL_REQUIRED: $name. Operator click Cho xem + nhan tin on H (first dialog or additional participants panel)."
            Wait-Until {
                $element=Find-IdAll $apps[$name].Id 'ControlPermission'
                if($element){$text=Text-Of $element;if($text -match '^\s*ĐIỀU KHIỂN'){throw 'View-only diagnostic received CONTROL approval; stopping'} }
                foreach($journal in Get-ChildItem -LiteralPath (Join-Path $roots[$name] 'diagnostics') -Filter session-events.jsonl -Recurse -ErrorAction SilentlyContinue){
                    foreach($line in Get-Content -LiteralPath $journal.FullName -Tail 12){try{$entry=$line|ConvertFrom-Json;if($entry.type -eq 'video-progress' -and $entry.presented -gt 0){return $true}}catch{}}
                }
                return $null
            } "MANUAL view-only approval and real presentation $name" 115|Out-Null
            Note "N1_REAL_VIDEO_PRESENTING $name"
        }
        $clock=[Diagnostics.Stopwatch]::StartNew();$previous=@{};$previousTime=@{}
        $owned=@($apps.Values.Id);foreach($app in $apps.Values){$owned+=@(Get-ChildEngineIds $app.Id)}
        # A fully static desktop yields no capture frames, so viewers present
        # nothing new and per-frame telemetry stays empty. Nudge the Host
        # window by a few pixels each second to create real desktop change;
        # this never injects OS input and does not touch viewer windows.
        if(-not ('Win32.Wiggle' -as [type])){Add-Type -Namespace Win32 -Name Wiggle -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool GetWindowRect(System.IntPtr h, out RECT r);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool MoveWindow(System.IntPtr h, int x, int y, int w, int ht, bool repaint);
public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }
'@}
        $wiggleElement=Find-Window $apps['H'].Id '3TViewer'
        $wiggleWindow=if($wiggleElement){$wiggleElement.Current.NativeWindowHandle}else{[IntPtr]::Zero}
        $wiggleOffset=0;$wiggleRect=New-Object Win32.Wiggle+RECT
        while($clock.Elapsed.TotalSeconds -lt $StreamSeconds){
            $now=[Diagnostics.Stopwatch]::GetTimestamp()
            if($wiggleWindow -and [Win32.Wiggle]::GetWindowRect($wiggleWindow,[ref]$wiggleRect)){
                $wiggleOffset=if($wiggleOffset -eq 0){12}else{0}
                [void][Win32.Wiggle]::MoveWindow($wiggleWindow,$wiggleRect.Left+$wiggleOffset,$wiggleRect.Top,$wiggleRect.Right-$wiggleRect.Left,$wiggleRect.Bottom-$wiggleRect.Top,$true)
            }
            foreach($processId in $owned){
                $process=Get-Process -Id $processId -ErrorAction SilentlyContinue;if(!$process){continue}
                $cpu=$null;if($previous.ContainsKey($processId)){$seconds=($now-$previousTime[$processId])/[double][Diagnostics.Stopwatch]::Frequency;if($seconds -gt 0){$cpu=100*($process.TotalProcessorTime.TotalSeconds-$previous[$processId])/$seconds/[Environment]::ProcessorCount}}
                $previous[$processId]=$process.TotalProcessorTime.TotalSeconds;$previousTime[$processId]=$now
                $samples.Add([pscustomobject]@{qpc_us=[Math]::Truncate($now*1e6/[Diagnostics.Stopwatch]::Frequency);process_id=$processId;name=$process.ProcessName;cpu_percent_machine=$cpu;private_bytes=$process.PrivateMemorySize64;handles=$process.HandleCount;threads=$process.Threads.Count})
            }
            Start-Sleep -Milliseconds 1000
        }
        $samples|Export-Csv (Join-Path $evidence 'n1-resources.csv') -NoTypeInformation -Encoding UTF8
        foreach($name in @('V1','V2','V3','V4')){$media[$name]=Wait-NewViewerMedia $roots[$name] @()}
        foreach($name in @('V1','V2','V3','V4')){if(!(Find-SessionTab $apps[$name].Id $ids['H'])){throw "Lost session $name during bounded run"}}
        $tab=Find-SessionTab $apps['V2'].Id $ids['H'];Invoke (Find-Id $tab 'CloseRemoteSession')
        Wait-Until {!(Find-SessionTab $apps['V2'].Id $ids['H'])} 'independent Viewer2 teardown' 30|Out-Null
        foreach($name in @('V1','V3','V4')){Wait-Presentation $apps[$name].Id "remaining $name" 30|Out-Null}
        Note 'N1_INDEPENDENT_DISCONNECT_PASS: V2 closed, three other viewers survive'
        Invoke (Find-IdAll $apps['H'].Id 'Disconnect')
        foreach($name in @('V1','V3','V4')){Wait-Until {!(Find-SessionTab $apps[$name].Id $ids['H'])} "Host stop revoked $name" 30|Out-Null}
        $result=@('PASS','Scope: ONE physical computer, isolated local processes; NOT physical LAN/Internet','Four manual view-only approvals; decoded/presented real desktop','Independent V2 disconnect: PASS','Host stop revokes remaining viewers: PASS')
        foreach($name in @('V1','V2','V3','V4')){
            $destination=Join-Path $evidence "n1-$name";New-Item -ItemType Directory -Path $destination|Out-Null
            Get-ChildItem -LiteralPath (Split-Path -Parent $media[$name]) -Filter '*.csv' -File|Copy-Item -Destination $destination
            $summary=Get-MediaSummary $roots[$name];$result+="$name presented=$(Max-Column $summary.Rows 'presented_frames') decoded=$(Max-Column $summary.Rows 'decoded_frames')"
        }
        $hostCount=0
        foreach($file in Get-ChildItem (Join-Path $roots['H'] 'diagnostics') -Filter media.csv -Recurse){
            $rows=@(Import-Csv -LiteralPath $file.FullName)
            if((Max-Column $rows 'encoded_frames') -le 0){continue}
            if((Max-Column $rows 'input_applied') -ne 0){throw 'Unexpected SendInput during view-only run'}
            ++$hostCount;Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $evidence "n1-host-$hostCount.csv")
        }
        if($hostCount -ne 4){throw "Expected four real host encoders, found $hostCount"}
        $result+='Host input_applied=0 in all four workers; no autoapproval';$result|Set-Content (Join-Path $evidence 'n1-result.txt') -Encoding UTF8
        Note 'N1_PASS: four real streams, isolated disconnect and Host revocation'
    }finally{foreach($app in $apps.Values){KillTree $app};$passwords.Clear()}
}

function Read-SafeEvents([string]$profileRoot){
    foreach($file in @(Get-ChildItem -LiteralPath (Join-Path $profileRoot 'diagnostics') -Filter session-events.jsonl -Recurse -ErrorAction SilentlyContinue)){
        foreach($line in Get-Content -LiteralPath $file.FullName){try{$line|ConvertFrom-Json}catch{}}
    }
}
function Invoke-ManualRenewableScenario([string]$scenarioProfile){
    $apps=@{};$roots=@{};$ids=@{};$passwords=@{};$samples=New-Object 'System.Collections.Generic.List[object]'
    try{
        foreach($name in @('H','V')){
            $roots[$name]=Join-Path $work "renew-$name";New-Item -ItemType Directory -Path $roots[$name]|Out-Null
            Set-Content (Join-Path $roots[$name] 'view-only-test.flag') 'Manual view-only renewable diagnostic' -Encoding ASCII
            Set-Content (Join-Path $roots[$name] 'service-profile.json') $scenarioProfile -Encoding UTF8
            $apps[$name]=Start-Process $desktop -ArgumentList @('--diagnostic-profile',$roots[$name]) -PassThru
            $window,$element,$ids[$name]=Wait-DeviceId $apps[$name].Id 50
            $passwords[$name]=Read-HostPassword $apps[$name].Id
            Wait-Status $apps[$name].Id 'Sẵn sàng nhận yêu cầu' 50|Out-Null
        }
        Connect-Viewer $apps['V'].Id $ids['H'] $passwords['H']
        Note 'RENEWABLE_MANUAL_APPROVAL_REQUIRED: Host operator clicks Cho xem + nhan tin. Duration is continuous by default; no checkbox. Approval is never automated.'
        Wait-Until {
            $events=@(Read-SafeEvents $roots['V'])
            foreach($event in $events){if($event.type -eq 'lease-progress' -and $event.stage -eq 'granted' -and !$event.renewable){throw 'Finite grant received despite continuous-mode support; inspect the manual decision path. Host approval is never automatic.'}}
            if(@($events|Where-Object {$_.type -eq 'video-progress' -and $_.presented -gt 0}).Count){return $true};return $null
        } 'MANUAL Host approval and first real continuous-session video' 115|Out-Null
        Note 'RENEWABLE_REAL_VIDEO_PRESENTING generation=0; 60-second LOCAL leases, no public server/config change'
        $owned=@($apps.Values.Id);foreach($app in $apps.Values){$owned+=@(Get-ChildEngineIds $app.Id)}
        $previous=@{};$previousTime=@{};$generations=@{};$clock=[Diagnostics.Stopwatch]::StartNew()
        while($clock.Elapsed.TotalSeconds -lt $StreamSeconds){
            $events=@(Read-SafeEvents $roots['V'])
            foreach($event in $events){
                if($event.type -in @('session-ended','failure')){throw 'Renewable session ended/failed before the diagnostic duration; inspect protected evidence'}
                if($event.type -eq 'video-progress' -and $event.presented -gt 0){
                    $generation=[long]$event.leaseGeneration
                    if(!$generations.ContainsKey($generation)){Note "RENEWABLE_REAL_VIDEO_PRESENTING generation=$generation"}
                    $generations[$generation]=[math]::Max([long]$event.presented,[long]$generations[$generation])
                }
            }
            if(!(Find-SessionTab $apps['V'].Id $ids['H'])){throw 'Viewer tab disappeared during renewable run'}
            $now=[Diagnostics.Stopwatch]::GetTimestamp()
            foreach($processId in $owned){
                $process=Get-Process -Id $processId -ErrorAction SilentlyContinue;if(!$process){throw 'An owned fixture process exited unexpectedly'}
                $cpu=$null;if($previous.ContainsKey($processId)){$seconds=($now-$previousTime[$processId])/[double][Diagnostics.Stopwatch]::Frequency;if($seconds -gt 0){$cpu=100*($process.TotalProcessorTime.TotalSeconds-$previous[$processId])/$seconds/[Environment]::ProcessorCount}}
                $previous[$processId]=$process.TotalProcessorTime.TotalSeconds;$previousTime[$processId]=$now
                $samples.Add([pscustomobject]@{qpc_us=[math]::Truncate($now*1e6/[Diagnostics.Stopwatch]::Frequency);process_id=$processId;name=$process.ProcessName;cpu_percent_machine=$cpu;private_bytes=$process.PrivateMemorySize64;handles=$process.HandleCount;threads=$process.Threads.Count})
            }
            Start-Sleep -Milliseconds 1000
        }
        $samples|Export-Csv (Join-Path $evidence 'renewable-resources.csv') -NoTypeInformation -Encoding UTF8
        if(@($generations.Keys|Where-Object {$_ -ge 2}).Count -eq 0){throw 'Real video after two lease renewals was not observed'}
        Invoke (Find-IdAll $apps['H'].Id 'Disconnect')
        Wait-Until {!(Find-SessionTab $apps['V'].Id $ids['H'])} 'Host explicit stop revoked renewable viewer' 30|Out-Null
        foreach($name in @('H','V')){
            $destination=Join-Path $evidence "renew-$name";New-Item -ItemType Directory -Path $destination|Out-Null
            foreach($file in Get-ChildItem (Join-Path $roots[$name] 'diagnostics') -Filter '*.csv' -Recurse){
                if($name -eq 'H' -and $file.Name -eq 'media.csv' -and (Max-Column @(Import-Csv $file.FullName) 'input_applied') -ne 0){throw 'Unexpected input in view-only diagnostic'}
                Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $destination ($file.Directory.Name+'-'+$file.Name))
            }
        }
        $generations.GetEnumerator()|Sort-Object Key|ForEach-Object {"generation=$($_.Key) presented=$($_.Value)"}|Set-Content (Join-Path $evidence 'renewable-video-generations.txt') -Encoding ASCII
        @('PASS','ONE physical computer: local real desktop, not physical LAN/Internet','One MANUAL renewable view-only approval','Real video after at least TWO renewals, no native process replacement','Host stop revoked viewer','No actual remote input','150-second run is NOT 10-minute/60-minute/8-hour qualification')|Set-Content (Join-Path $evidence 'renewable-result.txt') -Encoding UTF8
        Note 'RENEWABLE_PASS: real rekeyed video and Host revocation. Longer/physical/TURN gates remain open.'
    }finally{
        if($samples.Count){$samples|Export-Csv (Join-Path $evidence 'renewable-resources.csv') -NoTypeInformation -Encoding UTF8}
        foreach($app in $apps.Values){KillTree $app};$passwords.Clear()
    }
}

function New-SignalingFixture([string]$tag,[int]$passwordSeconds=600){
    $serverDir=Join-Path $work $tag
    & $dotnet $server '--provision' $serverDir | Out-Null
    if($LASTEXITCODE){throw "Provisioning failed for $tag"}
    $listener=[System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback,0);$listener.Start();$port=($listener.LocalEndpoint).Port;$listener.Stop()
    $configPath=Join-Path $serverDir 'server.json'
    $settings=Get-Content -LiteralPath $configPath -Raw | ConvertFrom-Json
    $settings.port=$port;$settings.enableDesktopEnrollment=$true;$settings.allowLegacyCredentials=$false
    # Test-only opt-in; existing public configurations keep legacy 1:1 quotas.
    if($tag -in @('server-multi','server-n1')){$settings | Add-Member -NotePropertyName maxSessionsPerViewer -NotePropertyValue 4 -Force}
    if($tag -eq 'server-n1'){$settings | Add-Member -NotePropertyName maxViewersPerHost -NotePropertyValue 4 -Force;$settings.sessionSeconds=600} # Defined local fixture, matches current production duration; no live grant extension.
    if($tag -eq 'server-renewable'){$settings|Add-Member -NotePropertyName renewableSessions -NotePropertyValue $true -Force;$settings.sessionSeconds=60;$settings|Add-Member -NotePropertyName stateDirectory -NotePropertyValue (Join-Path $serverDir 'state') -Force}
    if($ManualApproval){$settings | Add-Member -NotePropertyName pendingSeconds -NotePropertyValue 120 -Force} # Approval window ONLY; authorization duration unchanged.
    $settings | Add-Member -NotePropertyName desktopPasswordSeconds -NotePropertyValue $passwordSeconds -Force
    $settings | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $configPath -Encoding UTF8
    $pin=(Get-Content -LiteralPath (Join-Path $serverDir 'host.json') -Raw | ConvertFrom-Json).certificateSha256
    $env:NOVA_SIGNAL_CONFIG=$configPath
    try {
        $serverProcess=Start-Process $dotnet -ArgumentList @($server) -PassThru -WindowStyle Hidden -RedirectStandardOutput (Join-Path $serverDir 'server.log') -RedirectStandardError (Join-Path $serverDir 'server.err.log')
    } finally { Remove-Item Env:NOVA_SIGNAL_CONFIG -ErrorAction SilentlyContinue }
    Wait-Until { $client=[System.Net.Sockets.TcpClient]::new();try{$client.Connect('127.0.0.1',$port);$client.Close();$true}catch{$false} } "signaling TCP listener $tag" 25 | Out-Null
    $fixtureProfile=@{url="wss://localhost:$port/ws";certificateSha256=$pin;trustedRootFile=(Join-Path $serverDir 'root.cer');development=$true} | ConvertTo-Json
    Note "Signaling $tag ready on wss://localhost:$port/ws (local development CA, password lifetime ${passwordSeconds}s)"
    return [pscustomobject]@{Process=$serverProcess;Profile=$fixtureProfile}
}

$serverProcess=$null
try {
    if(!$MultiSessionOnly -and !$NToOneOnly -and !$RenewableSessionOnly){
        $main=New-SignalingFixture 'server' 600
        $serverProcess=$main.Process
        $viewOnly=Invoke-Scenario 'view-only' $main.Profile 'view-only'
        $control=Invoke-Scenario 'view-control' $main.Profile 'view-control'
        $intoWindow=((Get-Date)-$main.Process.StartTime).TotalSeconds
        if($intoWindow -lt 65){Start-Sleep -Seconds ([int][Math]::Ceiling(65-$intoWindow))}
        Invoke-RejectionScenario $main.Profile
        $summary="PASS`nview-only: encoded=$($viewOnly.Encoded) decoded=$($viewOnly.Decoded) presented=$($viewOnly.Presented) input_applied=$($viewOnly.Applied)`nview-control: encoded=$($control.Encoded) decoded=$($control.Decoded) presented=$($control.Presented) input_applied=$($control.Applied) keys=$($control.Keys) mouse=$($control.Mouse)`nreconnect: same password plus fresh approval, no manual Resume`nrotation: live session revoked, old password rejected`nreject: numeric wrong password denied without approval prompt; explicit host rejection propagated"
        $summary | Set-Content -LiteralPath (Join-Path $evidence 'baseline-result.txt') -Encoding UTF8
        KillTree $serverProcess;$serverProcess=$null
    }
    $tag=if($RenewableSessionOnly){'server-renewable'}elseif($NToOneOnly){'server-n1'}else{'server-multi'}
    $multi=New-SignalingFixture $tag 600
    $serverProcess=$multi.Process
    if($RenewableSessionOnly){Invoke-ManualRenewableScenario $multi.Profile}elseif($NToOneOnly){Invoke-ManualNToOneScenario $multi.Profile}else{Invoke-ManualMultiSessionScenario $multi.Profile}
    'PASS' | Set-Content -LiteralPath (Join-Path $evidence 'result.txt') -Encoding UTF8
    Note 'PASS: all requested local desktop scenarios'
}
catch {
    $message=$_.Exception.Message
    Note "FAILED: $message"
    "FAILED: $message" | Set-Content -LiteralPath (Join-Path $evidence 'result.txt') -Encoding UTF8
    throw
}
finally {
    try{KillTree $serverProcess}catch{}
    if(!$KeepWorkspace -and (Test-Path $work)){
        $base=[IO.Path]::GetFullPath((Join-Path (Get-Location) '.tools/desktop-e2e'))
        $full=[IO.Path]::GetFullPath($work)
        if($full.StartsWith($base,[StringComparison]::OrdinalIgnoreCase)){Remove-Item $work -Recurse -Force}
    }
    Note "Evidence: $evidence"
}
