param(
    [Parameter(Mandatory=$true)][string]$ReleaseDir,
    [string]$Compiler=(Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe')
)
# Run on a Windows x64 build machine. Exercise the real [Files] rules with
# an isolated setup that has no registry, uninstall, shortcut or launch actions.
$ErrorActionPreference='Stop'
if(![Environment]::Is64BitOperatingSystem){throw 'The two startup checks require a 64-bit OS.'}
$root=Split-Path -Parent $PSScriptRoot
$dotnet=Join-Path $root '.tools/dotnet10/dotnet.exe'
if(!(Test-Path -LiteralPath $dotnet)){$dotnet=(Get-Command dotnet.exe).Source}
$release=(Resolve-Path -LiteralPath $ReleaseDir).Path
$manifest=Get-Content -LiteralPath (Join-Path $release 'release-manifest.json') -Raw | ConvertFrom-Json
if(!$manifest.payloadX86 -or !$manifest.payload){throw 'A dual-architecture release is required.'}
$setup=Join-Path $release '3TViewer-Setup.exe'
if((Get-FileHash -LiteralPath $setup).Hash -ne $manifest.artifacts.installer.sha256){throw 'Installer hash mismatch.'}
$script=Get-Content -LiteralPath (Join-Path $root 'installer/3TView.iss') -Encoding UTF8 -Raw
$files=[regex]::Match($script,'(?ms)^\[Files\].*?(?=^\[Icons\])').Value
if(!$files.Contains('Check: IsWin64;') -or !$files.Contains('Check: not IsWin64;') -or
   !$script.Contains('ArchitecturesAllowed=x86os or x64os') -or !$script.Contains('MinVersion=10.0.17763')){
    throw 'Review setup routing and the OS floor.'
}
$work=Join-Path $root ('build/universal/check-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$fixture=Join-Path $work 'extract.iss'
# A 32-bit OS is simulated only for the branch condition. Do not install the
# product, modify an existing app, select a device or start a support session.
@"
[Setup]
AppName=3TViewer package fixture
AppVersion=1
DefaultDirName=$work\unused
OutputDir=$work
OutputBaseFilename=extract
PrivilegesRequired=lowest
UsePreviousAppDir=no
Uninstallable=no
CloseApplications=no
RestartApplications=no
Compression=none
$($files.Replace('IsWin64','UseX64'))
[Code]
function UseX64: Boolean;
begin
  Result := IsWin64 and (ExpandConstant('{param:CPU|invalid}') = 'win-x64');
end;
"@ | Set-Content -LiteralPath $fixture -Encoding UTF8
& $Compiler /Q "/DStageDir=$release\portable" "/DStageDirX86=$release\win-x86" $fixture
if($LASTEXITCODE){throw 'Cannot compile extraction fixture.'}
foreach($cpu in @('win-x64','win-x86')){
    $dest=Join-Path $work $cpu
    $process=Start-Process -FilePath (Join-Path $work 'extract.exe') -ArgumentList @('/VERYSILENT','/NORESTART','/SUPPRESSMSGBOXES',"/CPU=$cpu",('/DIR="'+$dest+'"')) -Wait -PassThru -WindowStyle Hidden
    if($process.ExitCode -ne 0){throw "Fixture failed for $cpu ($($process.ExitCode))"}
    $payload=if($cpu -eq 'win-x64'){$manifest.payload}else{$manifest.payloadX86}
    if(@(Get-ChildItem -LiteralPath $dest -Recurse -File).Count -ne $payload.Count){throw "Unexpected files in $cpu"}
    foreach($file in $payload){
        $path=Join-Path $dest $file.path
        if((Get-FileHash -LiteralPath $path).Hash -ne $file.sha256){throw "$cpu hash mismatch for $($file.path)"}
    }
    if((Get-Content -LiteralPath (Join-Path $dest 'version.json') -Raw|ConvertFrom-Json).runtimeIdentifier -ne $cpu){throw 'Incorrect payload.'}
    $nonce=[guid]::NewGuid().ToString('N')
    $event=[Threading.EventWaitHandle]::new($false,[Threading.EventResetMode]::ManualReset,('Local\ThreeTView-ZipUpdate-'+$nonce))
    try{
        $app=Start-Process -FilePath (Join-Path $dest '3TViewer.exe') -ArgumentList @('--verify-update',$nonce) -WorkingDirectory $dest -PassThru -WindowStyle Hidden
        if(!$event.WaitOne(20000) -or !$app.WaitForExit(10000) -or $app.ExitCode -ne 0){throw "$cpu startup failed"}
    }finally{$event.Dispose()}
    Write-Host "$cpu verified $($payload.Count) files and startup."
    $probe=Join-Path $work "probe-$cpu"
    & $dotnet publish (Join-Path $root 'tests/PackageSmoke') -c Release -r $cpu --self-contained true --nologo -o $probe
    if($LASTEXITCODE){throw "Cannot compile $cpu probe."}
    & (Join-Path $probe 'PackageSmoke.exe') $dest $cpu
    if($LASTEXITCODE){throw "Cannot validate $cpu interop and update domains."}
}
