@echo off
setlocal
set "THREETVIEW_PACKAGE=%~dp0"
powershell.exe -NoProfile -Command "$ErrorActionPreference='Stop';$base=$env:THREETVIEW_PACKAGE;$config=Join-Path $base 'private\server.json';$exe=Join-Path $base 'app\ThreeTView.Signaling.exe';if(!(Test-Path -LiteralPath $config -PathType Leaf) -or !(Test-Path -LiteralPath $exe -PathType Leaf)){Write-Host 'Missing prepared config/payload. Stop.';exit 1};$answer=Read-Host 'Start public TLS signaling on 123.30.158.166:8443 (no firewall/IIS change)? Type START-8443';if($answer -cne 'START-8443'){exit 1};$env:NOVA_SIGNAL_CONFIG=$config;Set-Location -LiteralPath $base;try{& $exe;exit $LASTEXITCODE}finally{Remove-Item Env:\NOVA_SIGNAL_CONFIG -ErrorAction SilentlyContinue}"
set "SIGNAL_RESULT=%ERRORLEVEL%"
echo SIGNALING_EXIT_CODE=%SIGNAL_RESULT%
pause
exit /b %SIGNAL_RESULT%
