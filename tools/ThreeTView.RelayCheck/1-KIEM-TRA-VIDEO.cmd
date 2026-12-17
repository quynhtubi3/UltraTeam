@echo off
setlocal
set "CONFIG=C:\3TView-IIS443\private\before-preview126-ba0c1e65ccc14cfe9c976cf1248081f6\trial-cloudflare.json"
if not exist "%CONFIG%" (
  echo PILOT_CONFIG_NOT_FOUND. No change made.
  pause
  exit /b 2
)
echo Testing synthetic H.264 over TURN TLS. No desktop capture or server restart.
"%~dp0ThreeTView.RelayCheck.exe" --check-tls-media "%CONFIG%"
set "RESULT=%ERRORLEVEL%"
echo RESULT_CODE=%RESULT%
pause
exit /b %RESULT%
