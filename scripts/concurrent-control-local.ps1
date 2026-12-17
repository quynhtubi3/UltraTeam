param([switch]$ManualApproval,[ValidateRange(2,4)][int]$ViewerCount=2,[ValidateRange(60,240)][int]$ObserveSeconds=120)
$ErrorActionPreference='Stop'
if(!$ManualApproval){throw 'Manual Host approval is required. No approval or remote input is automated.'}
$repo=Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $repo
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class ConcurrentFixtureTitle {
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    public static extern bool SetWindowText(IntPtr window,string text);
}
'@
$stamp=Get-Date -Format 'yyyyMMdd-HHmmss'
$work=Join-Path $repo ".tools/concurrent-local/$stamp"
$evidence=Join-Path $repo "artifacts/desktop/concurrent-$stamp"
if(Test-Path -LiteralPath $work){throw 'Fixture exists; never overwrite protected profiles'}
New-Item -ItemType Directory -Path $work,$evidence | Out-Null
$acl=New-Object Security.AccessControl.DirectorySecurity
$acl.SetAccessRuleProtection($true,$false)
foreach($sid in @([Security.Principal.WindowsIdentity]::GetCurrent().User,[Security.Principal.SecurityIdentifier]'S-1-5-18')){
    $acl.AddAccessRule((New-Object Security.AccessControl.FileSystemAccessRule($sid,'FullControl','ContainerInherit,ObjectInherit','None','Allow')))
}
([IO.DirectoryInfo]$work).SetAccessControl($acl)
function Note([string]$text){$line='[{0:HH:mm:ss}] {1}' -f (Get-Date),$text;Add-Content -LiteralPath (Join-Path $evidence 'run.log') -Value $line;Write-Host $line}
function Wait-For([scriptblock]$probe,[string]$label,[int]$seconds=120){$clock=[Diagnostics.Stopwatch]::StartNew();while($clock.Elapsed.TotalSeconds -lt $seconds){$result=& $probe;if($result){return $result};Start-Sleep -Milliseconds 250};throw "Timeout: $label"}
function Find-Id([int]$processId,[string]$id){
    $desktopRoot=[Windows.Automation.AutomationElement]::RootElement
    $match=New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ProcessIdProperty,$processId)
    foreach($window in $desktopRoot.FindAll([Windows.Automation.TreeScope]::Children,$match)){
        $item=$window.FindFirst([Windows.Automation.TreeScope]::Descendants,(New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::AutomationIdProperty,$id)))
        if($item){return $item}
    };return $null
}
function Invoke-Button($element){$element.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()}
function Label-Windows([int]$processId,[string]$label){
    $match=New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ProcessIdProperty,$processId)
    foreach($window in [Windows.Automation.AutomationElement]::RootElement.FindAll([Windows.Automation.TreeScope]::Children,$match)){
        foreach($marker in @('LocalDeviceId','RemoteSessions')){
            $item=$window.FindFirst([Windows.Automation.TreeScope]::Descendants,(New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::AutomationIdProperty,$marker)))
            if($item){[void][ConcurrentFixtureTitle]::SetWindowText([IntPtr]$window.Current.NativeWindowHandle,"3TViewer TEST - $label - $marker")}
        }
    }
}
function Events([string]$directory){foreach($file in @(Get-ChildItem (Join-Path $directory 'diagnostics') -Filter session-events.jsonl -Recurse -ErrorAction SilentlyContinue)){foreach($line in Get-Content -LiteralPath $file.FullName){try{$line|ConvertFrom-Json}catch{}}}}
$dotnet=Join-Path $repo '.tools/dotnet10/dotnet.exe'
$server=Join-Path $repo 'server/ThreeTView.Signaling/bin/Release/net10.0/ThreeTView.Signaling.dll'
$desktop=Join-Path $repo 'desktop/ThreeTView.Desktop/bin/Release/net10.0-windows/3TViewer.exe'
foreach($file in @($dotnet,$server,$desktop)){if(!(Test-Path -LiteralPath $file)){throw 'Build native/server/desktop before the manual fixture'}}
$apps=@{};$profiles=@{};$serverProcess=$null;$revoked=$false;$stopped=$false
try{
    $serverRoot=Join-Path $work 'server'
    & $dotnet $server --provision $serverRoot | Out-Null
    if($LASTEXITCODE){throw 'Local certificate provisioning failed'}
    $listener=New-Object Net.Sockets.TcpListener([Net.IPAddress]::Loopback,0);$listener.Start();$port=$listener.LocalEndpoint.Port;$listener.Stop()
    $config=Join-Path $serverRoot 'server.json';$settings=Get-Content -LiteralPath $config -Raw | ConvertFrom-Json
    foreach($entry in @{port=$port;enableDesktopEnrollment=$true;allowLegacyCredentials=$false;maxViewersPerHost=4;maxSessionsPerViewer=4;concurrentControl=$true;stateDirectory=(Join-Path $serverRoot 'state');sessionSeconds=600;pendingSeconds=120}.GetEnumerator()){$settings|Add-Member -NotePropertyName $entry.Key -NotePropertyValue $entry.Value -Force}
    $settings|ConvertTo-Json -Depth 12|Set-Content -LiteralPath $config -Encoding UTF8
    & $dotnet $server --validate-config $config | Out-Null;if($LASTEXITCODE){throw 'Concurrent fixture config rejected'}
    $old=[Environment]::GetEnvironmentVariable('NOVA_SIGNAL_CONFIG','Process')
    try{$env:NOVA_SIGNAL_CONFIG=$config;$serverProcess=Start-Process $dotnet -ArgumentList @('"'+$server+'"') -PassThru -WindowStyle Hidden -RedirectStandardOutput (Join-Path $serverRoot 'stdout.log') -RedirectStandardError (Join-Path $serverRoot 'stderr.log')}
    finally{[Environment]::SetEnvironmentVariable('NOVA_SIGNAL_CONFIG',$old,'Process')}
    Wait-For {if($serverProcess.HasExited){throw 'Fixture server exited'};$tcp=New-Object Net.Sockets.TcpClient;try{$tcp.Connect('127.0.0.1',$port);return $true}catch{return $false}finally{$tcp.Dispose()}} 'localhost listener' 30 | Out-Null
    $pin=(Get-Content (Join-Path $serverRoot 'host.json') -Raw|ConvertFrom-Json).certificateSha256
    $fixtureProfile=@{url="wss://localhost:$port/ws";certificateSha256=$pin;trustedRootFile=(Join-Path $serverRoot 'root.cer');development=$true}|ConvertTo-Json
    $hostId=$null;$secret=$null
    foreach($name in @('Host')+@(1..$ViewerCount|ForEach-Object{"Viewer$_"})){
        $profiles[$name]=Join-Path $work $name;New-Item -ItemType Directory -Path $profiles[$name]|Out-Null
        Set-Content -LiteralPath (Join-Path $profiles[$name] 'service-profile.json') -Value $fixtureProfile -Encoding UTF8
        $apps[$name]=Start-Process $desktop -ArgumentList @('--diagnostic-profile',('"'+$profiles[$name]+'"')) -PassThru
        Wait-For {$item=Find-Id $apps[$name].Id 'LocalDeviceId';if($item -and (($item.Current.Name -replace '\s','') -match '^[1-9][0-9]{7}$')){return $item}} 'device online' 80|Out-Null
        Label-Windows $apps[$name].Id $name
        if($name -eq 'Host'){
            $hostId=((Find-Id $apps[$name].Id 'LocalDeviceId').Current.Name -replace '\s','')
            $secret=Wait-For {$item=Find-Id $apps['Host'].Id 'LocalSessionPassword';if($item -and $item.Current.Name -match '^[1-9][0-9]{3}$'){return $item.Current.Name};$show=Find-Id $apps['Host'].Id 'ShowSessionPassword';if($show -and $show.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -ne [Windows.Automation.ToggleState]::On){$show.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle()};return $null} 'local temporary password' 30
            continue
        }
        foreach($field in @(@('RemoteDeviceId',$hostId),@('RemotePassword',$secret))){$item=Wait-For {Find-Id $apps[$name].Id $field[0]} 'connect field' 20;$item.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($field[1])}
        $connect=Wait-For {$item=Find-Id $apps[$name].Id 'Connect';if($item -and $item.Current.IsEnabled){return $item}} 'Connect enabled' 30
        Invoke-Button $connect
        Note "MANUAL_APPROVAL_REQUIRED $name : Host operator chooses Dieu khien + nhan tin. No automatic approval/input."
        Wait-For {$events=@(Events $profiles[$name]);if(@($events|Where-Object {$_.type -eq 'concurrent-input' -and $_.negotiated -and $_.role -eq 'viewer'}).Count -gt 0 -and @($events|Where-Object {$_.type -eq 'video-progress' -and $_.presented -gt 0}).Count -gt 0){return $true};return $false} 'approved concurrent real video' 150|Out-Null
        Label-Windows $apps[$name].Id $name
        Note "CONCURRENT_REAL_VIDEO $name; waiting for the next manually approved participant."
    }
    $secret=$null;$hostId=$null
    Note "MANUAL_INPUT_WINDOW ${ObserveSeconds}s: operator tests blank document from each Viewer. Shared pointer/keyboard; no automatic input."
    $clock=[Diagnostics.Stopwatch]::StartNew();$samples=New-Object 'System.Collections.Generic.List[object]'
    while($clock.Elapsed.TotalSeconds -lt $ObserveSeconds){
        foreach($viewer in $apps.Keys|Where-Object {$_ -ne 'Host'}){if(@(Events $profiles[$viewer]|Where-Object {$_.type -eq 'session-ended'}).Count){throw 'A diagnostic session ended before Host Stop; inspect protected evidence'}}
        $parents=@($apps.Values|ForEach-Object {$_.Id});$children=@(Get-CimInstance Win32_Process|Where-Object {$_.ParentProcessId -in $parents -and $_.Name -eq '3TViewer.Network.exe'}|ForEach-Object {$_.ProcessId})
        foreach($processId in @($parents)+$children){$process=Get-Process -Id $processId -ErrorAction SilentlyContinue;if($process){$samples.Add([pscustomobject]@{qpc=[Diagnostics.Stopwatch]::GetTimestamp();process_id=$process.Id;name=$process.ProcessName;cpu_total_seconds=$process.TotalProcessorTime.TotalSeconds;private_bytes=$process.PrivateMemorySize64;handles=$process.HandleCount;threads=$process.Threads.Count})}}
        Start-Sleep -Seconds 2
    }
    $samples|Export-Csv (Join-Path $evidence 'resources.csv') -NoTypeInformation -Encoding UTF8
    $stop=Find-Id $apps['Host'].Id 'Disconnect';if(!$stop -or !$stop.Current.IsEnabled){throw 'Host Stop unavailable; operator cleanup required'};Invoke-Button $stop
    $endReasons=@{}
    foreach($name in $apps.Keys|Where-Object {$_ -ne 'Host'}){Wait-For {@(Events $profiles[$name]|Where-Object {$_.type -eq 'session-ended'}).Count -gt 0} 'Host revocation' 35|Out-Null;$endReasons[$name]=@(Events $profiles[$name]|Where-Object {$_.type -eq 'session-ended'}|ForEach-Object {$_.reason})}
    $stopped=$true
    $revoked=@($endReasons.Keys|Where-Object {'peer-disconnected' -notin $endReasons[$_]}).Count -eq 0
    $inputWorkers=0
    foreach($name in $profiles.Keys){
        foreach($file in @(Get-ChildItem (Join-Path $profiles[$name] 'diagnostics') -Filter '*.csv' -Recurse -ErrorAction SilentlyContinue)){
            Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $evidence ($name+'-'+$file.Directory.Name+'-'+$file.Name))
            if($name -eq 'Host' -and $file.Name -eq 'media.csv' -and @((Import-Csv $file.FullName)|Where-Object {[uint64]$_.input_applied -gt 0}).Count -gt 0){++$inputWorkers}
        }
    }
    @{scope='local real desktop only';viewerCount=$ViewerCount;concurrentVideo=$true;hostRevocation=$revoked;endReasons=$endReasons;hostWorkersWithManualInput=$inputWorkers;physical='UNVERIFIED';latency='UNVERIFIED';automatedApproval=$false;automatedInput=$false}|ConvertTo-Json -Depth 6|Set-Content (Join-Path $evidence 'result.json') -Encoding UTF8
    if(!$revoked){throw 'Explicit revocation was not confirmed for every Viewer; timeout is not revocation acceptance'}
    Note "LOCAL_VIDEO_AND_REVOCATION_PASS manual_input_workers=$inputWorkers; physical/control semantics require operator confirmation."
}finally{
    $secret=$null
    if($stopped){
        foreach($app in $apps.Values){if(!$app.HasExited){[void]$app.CloseMainWindow()}}
        foreach($app in $apps.Values){if(!$app.HasExited){[void]$app.WaitForExit(10000)}}
        if(@($apps.Values|Where-Object {!$_.HasExited}).Count -eq 0 -and $serverProcess -and !$serverProcess.HasExited){Stop-Process -Id $serverProcess.Id}
    }else{Note 'INCOMPLETE: operator must Stop sharing and close ONLY these diagnostic windows. No force-kill of active control workers.'}
    Note "Evidence: $evidence. Protected credentials stay under .tools; never transfer that directory."
}
