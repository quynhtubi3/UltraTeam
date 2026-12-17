# Local synthetic H.264 and loopback TURN fixtures only. No desktop capture or live credentials.
[CmdletBinding()]
param([string]$BuildDirectory=(Join-Path $PSScriptRoot '..\build\network'))
$ErrorActionPreference='Stop'
$exe=Join-Path $BuildDirectory 'bin\Release\ThreeTView.RelayMediaFixture.exe'
if(-not (Test-Path -LiteralPath $exe -PathType Leaf)){throw 'Build the TURN TLS fixture first.'}
$output=Join-Path $BuildDirectory ('matrix-'+[guid]::NewGuid().ToString('N'))
[void](New-Item -ItemType Directory -Path $output)
Write-Output "Logs $output"
$failures=@()
foreach($mode in 'chain','quad-rotate','quad-gap-2','quad-gap-5','quad-gap-15','quad-gap-25','quad-gap-60'){
    $log=Join-Path $output "$mode.log"
    & $exe "--$mode" > $log
    $rc=$LASTEXITCODE
    $lines=Get-Content -LiteralPath $log
    $expected=if($mode -eq 'chain'){1}else{3}
    $timings=@($lines -match '^MEDIA_TIMING ')
    $streams=@($lines -match '^SIBLING frames=(\d+)/\1 .*new_alarm=0 .*reverse=ok')
    $success=if($mode -eq 'quad-gap-2'){'^GAP_RECOVERED same_peer=1'}else{'^VIDEO_OK frames=150 relay=both reverse=ok'}
    $pass=$rc -eq 0 -and $timings.Count -eq $expected -and $streams.Count -eq $expected -and ($lines -match $success)
    if($mode -eq 'chain'){$pass=$pass -and ($lines -match '^DIRECT_OK frames=30') -and ($lines -match '^UDP_TO_FIXTURE ')}
    if($mode -eq 'quad-rotate'){$pass=$pass -and ($lines -match '^ALTERNATE_UDP_OK') -and ($lines -match '^UDP_TO_UDP ')}
    if(-not $pass){$failures+=$mode}
    Write-Output "$mode pass=$pass"
    $lines -match '^(VIDEO_FAILED|MEDIA_TIMING|UDP_TO_|GAP_RECOVERED|SIBLING frames)'
}
if($failures.Count){throw ("Failed cases "+($failures -join ', '))}
