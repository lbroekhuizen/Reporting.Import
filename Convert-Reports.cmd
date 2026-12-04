@echo off
setlocal
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0Convert-Reports.ps1" %*
set "conversionExitCode=%ERRORLEVEL%"
echo.
pause
exit /b %conversionExitCode%
