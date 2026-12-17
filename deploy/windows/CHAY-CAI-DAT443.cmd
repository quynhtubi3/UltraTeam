@echo off
setlocal
powershell.exe -NoProfile -File "%~dp0Setup-IIS443.ps1" -Apply
set "SETUP_RESULT=%ERRORLEVEL%"
echo SETUP_EXIT_CODE=%SETUP_RESULT%
echo Do not send private files or installer logs containing machine details.
pause
exit /b %SETUP_RESULT%
