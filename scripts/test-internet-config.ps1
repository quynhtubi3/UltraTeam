param([string]$OutputDirectory='artifacts/network/internet-config-tests')
$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
if(Test-Path -LiteralPath $OutputDirectory){throw 'Preserve prior results; choose a fresh output directory'}
New-Item -ItemType Directory -Path $OutputDirectory|Out-Null
$fixtures=Join-Path '.tools/internet-config-tests' ([Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $fixtures|Out-Null
$identity=[Security.Principal.WindowsIdentity]::GetCurrent().Name
& icacls.exe ([IO.Path]::GetFullPath($fixtures)) /inheritance:r /grant:r ('{0}:(OI)(CI)F' -f $identity)|Out-Null
if($LASTEXITCODE -ne 0){throw 'Cannot protect synthetic fixture directory'}
$cases=@(
    @{Name='turn-tcp';Url='turn:relay.example.invalid:3478?transport=tcp';Expected='UDP only'},
    @{Name='turn-tls';Url='turns:relay.example.invalid:5349';Expected='UDP only'},
    @{Name='tls-downgrade';Url='turns:relay.example.invalid:5349?transport=udp';Expected='must not override'},
    @{Name='anonymous-turn';Url='turn:relay.example.invalid:3478';Password='';Expected='Authenticated TURN'},
    @{Name='port-overflow';Url='turn:relay.example.invalid:65536';Expected='1..65535'},
    @{Name='relay-without-turn';Empty=$true;Expected='Relay-only qualification'}
)
$native=(Resolve-Path build/network/bin/Release/3TViewer.Network.exe).Path
$results=@()
foreach($case in $cases){
    $ice=@(@{url=$case.Url;username='fixture-user';password='fixture-password'})
    if($case.ContainsKey('Password')){$ice[0].password=$case.Password}
    if($case.Empty){$ice=@()}
    # Deliberately invalid/offline fixtures, never real credentials or media.
    $cfg=@{url='wss://signaling.example.invalid/ws';role='viewer';deviceId='viewer-a';hostId='host-a';token=('A'*64);certificateSha256=('0'*64);relayOnly=$true;iceServers=$ice}
    $path=Join-Path $fixtures ($case.Name+'.json')
    $cfg|ConvertTo-Json -Depth 6|Set-Content -LiteralPath $path -Encoding ASCII
    $log=Join-Path $OutputDirectory ($case.Name+'.log');$err=Join-Path $OutputDirectory ($case.Name+'.err.log')
    $csv=[IO.Path]::GetFullPath((Join-Path $OutputDirectory ($case.Name+'.csv')))
    $process=Start-Process -FilePath $native -ArgumentList @('--config',('"'+[IO.Path]::GetFullPath($path)+'"'),'--seconds','5','--csv',('"'+$csv+'"')) -WindowStyle Hidden -PassThru -RedirectStandardOutput $log -RedirectStandardError $err
    $null=$process.Handle
    try{
        if(!$process.WaitForExit(15000)){throw 'Native config rejection exceeded deadline'}
        $resultText=[IO.File]::ReadAllText([IO.Path]::GetFullPath($log))+[IO.File]::ReadAllText([IO.Path]::GetFullPath($err))
        if($process.ExitCode -ne 2 -or !$resultText.Contains($case.Expected) -or $resultText.Contains('fixture-password') -or $resultText -match '(?m)^(?:AUTHENTICATED device=|capture=|ACTIVE encoder=|trying_encoder=)'){
            throw ('Negative native preflight failed: '+$case.Name)
        }
        $results+=@{name=$case.Name;result='PASS';exitCode=$process.ExitCode;noMedia=$true}
        Write-Host ('PASS '+$case.Name+': rejected before signaling/capture; credentials omitted')
    }finally{
        if(!$process.HasExited){[void]$process.CloseMainWindow();if(!$process.WaitForExit(3000)){Stop-Process -Id $process.Id}}
        $process.Dispose()
    }
}
foreach($name in @('run-internet.ps1','test-internet-config.ps1')){
    $tokens=$null;$errors=$null
    [void][Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot $name),[ref]$tokens,[ref]$errors)
    if($errors.Count){throw ('PowerShell syntax failed: '+$name)}
}
foreach($name in @('host','viewer')){Get-Content "examples/internet/$name.template.json" -Raw|ConvertFrom-Json|Out-Null}
# These invoke only offline validation: no DNS, socket, TLS, TURN or capture.
$launcher=Join-Path $PSScriptRoot 'run-internet.ps1'
$valid=@{url='wss://signaling.example.invalid/ws';role='viewer';deviceId='viewer-a';hostId='host-a';token=('A'*64);certificateSha256=('0'*64);relayOnly=$true;
    iceServers=@(@{url='turn:relay.example.invalid:3478?transport=udp';username='fixture-user';password='fixture-password'})}
$validationOutput=Join-Path $OutputDirectory 'must-not-be-created'
$checks=@(
    @{Name='offline-valid';Change=@{};Reject=$false},
    @{Name='offline-wrong-pin';Change=@{certificateSha256=('F'*64)};Reject=$true},
    @{Name='offline-insecure-signaling';Change=@{url='ws://signaling.example.invalid/ws'};Reject=$true},
    @{Name='offline-url-credential';Change=@{url='wss://fixture-user:fixture-password@signaling.example.invalid/ws'};Reject=$true},
    @{Name='offline-wrong-role';Change=@{role='host'};Reject=$true},
    @{Name='offline-placeholder-token';Change=@{token='REPLACE_ME'};Reject=$true},
    @{Name='offline-expired-turn';Change=@{turnCredentialsExpiresUnix=0};Reject=$true},
    @{Name='offline-not-relay';Change=@{relayOnly=$false};Reject=$true},
    @{Name='offline-relay-string';Change=@{relayOnly='true'};Reject=$true},
    @{Name='offline-turn-tcp';Change=@{iceServers=@(@{url='turn:relay.example.invalid:3478?transport=tcp';username='fixture-user';password='fixture-password'})};Reject=$true},
    @{Name='offline-no-turn';Change=@{iceServers=@('stun:relay.example.invalid:3478')};Reject=$true}
)
foreach($check in $checks){
    $cfg=@{};foreach($key in $valid.Keys){$cfg[$key]=$valid[$key]};foreach($key in $check.Change.Keys){$cfg[$key]=$check.Change[$key]}
    $path=Join-Path $fixtures ($check.Name+'.json')
    $cfg|ConvertTo-Json -Depth 6|Set-Content -LiteralPath $path -Encoding ASCII
    $rejected=$false
    try{& $launcher -Role Viewer -Config $path -ExpectedServerPin ('0'*64) -RequireRelay -ValidateOnly -OutputDirectory $validationOutput}
    catch{$rejected=$true;if($_.Exception.Message.Contains('fixture-password')){throw 'Offline validation leaked fixture credential'}}
    if($rejected -ne $check.Reject -or (Test-Path -LiteralPath $validationOutput)){throw ('Offline launcher assertion failed: '+$check.Name)}
    $results+=@{name=$check.Name;result='PASS';offlineOnly=$true;expectedRejection=$check.Reject}
    Write-Host ('PASS '+$check.Name)
}
$results|ConvertTo-Json -Depth 4|Set-Content (Join-Path $OutputDirectory 'results.json') -Encoding UTF8
Write-Host 'PASS six native rejections, eleven offline launcher checks, two script parsers, two JSON templates. No TURN allocation, media launch or Internet acceptance is implied.'
