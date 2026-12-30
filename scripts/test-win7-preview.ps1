# Build a separate, non-installing extraction fixture from the real file list
# and routing code. Never substitute OS checks in the deliverable itself.
param(
    [string]$ModernRelease,
    [switch]$Win7Only,
    [Parameter(Mandatory)][string]$Preview,
    [string]$Compiler="$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$manifest=Get-Content -LiteralPath "$Preview\preview-manifest.json" -Raw -Encoding UTF8 | ConvertFrom-Json
if ($Win7Only) {
    if ($manifest.payloadX86 -or $manifest.payload) {throw 'Expected Windows 7 only'}
} elseif (!$ModernRelease -or !$manifest.payloadX86 -or !$manifest.payload) {throw 'Expected a combined preview and ModernRelease'}
if(!$manifest.payloadWin7 -or
    (Get-FileHash -LiteralPath "$Preview\3TViewer-Setup.exe").Hash -ne $manifest.sha256){throw 'Invalid preview'}
$setup=Get-Content -LiteralPath "$root\installer\3TView.iss" -Raw -Encoding UTF8
$files=[regex]::Match($setup,'(?ms)^\[Files\].*?(?=^\[Icons\])').Value
$route=Get-Content -LiteralPath "$root\installer\WindowsRoute.iss" -Raw -Encoding UTF8
$original='Result := ViewerRoute(V.Major, V.Minor, V.Build, V.ServicePackMajor, IsWin64);'
if(!$route.Contains($original) -or !$files.Contains('Check: Windows7;')){throw 'Review installer route before running tests.'}
$route=$route.Replace($original,@'
  Result := 0;
  case ExpandConstant('{param:CASE|unknown}') of
    'seven32': Result := ViewerRoute(6, 1, 7601, 1, False);
    'seven64': Result := ViewerRoute(6, 1, 7601, 1, True);
    'ten32':   Result := ViewerRoute(10, 0, 17763, 0, False);
    'ten64':   Result := ViewerRoute(10, 0, 19045, 0, True);
    'eleven':  Result := ViewerRoute(10, 0, 22631, 0, True);
  end;
'@)
$work="$root\build\win7\route-$([guid]::NewGuid().ToString('N'))"
$null=New-Item -ItemType Directory -Path $work
@"
[Setup]
AppName=3TViewer route fixture
AppVersion=1
DefaultDirName=$work\unused
OutputDir=$work
OutputBaseFilename=route
PrivilegesRequired=lowest
UsePreviousAppDir=no
Uninstallable=no
CloseApplications=no
RestartApplications=no
Compression=none
$files
[Code]
$route
function InitializeSetup(): Boolean;
begin
  Result := (ViewerRoute(6,1,7600,0,False) = 0) and
            (ViewerRoute(6,3,9600,0,True) = 0) and
            (ViewerRoute(10,0,17762,0,True) = 0) and
#ifdef Win7Only
            Windows7;
#else
            (CurrentRoute <> 0);
#endif
end;
"@ | Set-Content -LiteralPath "$work\route.iss" -Encoding UTF8
[string[]]$defines=if ($Win7Only) { '/DWin7Only' } else { "/DStageDir=$ModernRelease\portable", "/DStageDirX86=$ModernRelease\win-x86" }
& $Compiler /Q @defines "/DStageDirWin7=$Preview\payload" "$work\route.iss"
if($LASTEXITCODE){throw 'Cannot compile route fixture'}
foreach($case in 'seven32','seven64','ten32','ten64','eleven'){
    $dest="$work\$case"
    $proc=Start-Process -FilePath "$work\route.exe" -ArgumentList @('/VERYSILENT','/NORESTART','/SUPPRESSMSGBOXES',"/CASE=$case",('/DIR="'+$dest+'"')) -Wait -PassThru -WindowStyle Hidden
    $legacy=$case.StartsWith('seven')
    if ($Win7Only -and !$legacy) {
        if ($proc.ExitCode -ne 1 -or (Test-Path -LiteralPath $dest)) {throw "Expected early rejection for $case"}
        Write-Host "$case rejected"
        continue
    }
    if($proc.ExitCode){throw "Extraction failed for $case"}
    $payload=if($legacy){$manifest.payloadWin7}elseif($case -eq 'ten32'){$manifest.payloadX86}else{$manifest.payload}
    $rid=if($legacy){'win7-x86'}elseif($case -eq 'ten32'){'win-x86'}else{'win-x64'}
    if(@(Get-ChildItem -LiteralPath $dest -Recurse -File).Count -ne $payload.Count){throw "Unexpected file count in $case"}
    foreach($file in $payload){
        if((Get-FileHash -LiteralPath (Join-Path $dest $file.path)).Hash -ne $file.sha256){throw "Mismatch for $case file $($file.path)"}
    }
    if((Get-Content -LiteralPath "$dest\version.json" -Raw -Encoding UTF8|ConvertFrom-Json).runtimeIdentifier -ne $rid){throw "Incorrect branch for $case"}
    if($legacy){
        $proc=Start-Process -FilePath "$dest\3TViewer.exe" -ArgumentList '--self-test' -WorkingDirectory $dest -Wait -PassThru -WindowStyle Hidden
        if($proc.ExitCode -ne 0){throw "Legacy startup failed for $case"}
    }else{
        $nonce=[guid]::NewGuid().ToString('N')
        $event=[Threading.EventWaitHandle]::new($false,[Threading.EventResetMode]::ManualReset,('Local\ThreeTView-ZipUpdate-'+$nonce))
        try{
            $proc=Start-Process -FilePath "$dest\3TViewer.exe" -ArgumentList @('--verify-update',$nonce) -WorkingDirectory $dest -Wait -PassThru -WindowStyle Hidden
            if(!$event.WaitOne(3000) -or $proc.ExitCode -ne 0){throw "Modern startup failed for $case"}
        }finally{$event.Dispose()}
    }
    Write-Host "$case -> $rid ($($payload.Count) verified files, startup OK)"
}
Write-Host 'WINDOWS_ROUTING_OK'
