@echo off
setlocal
chcp 65001 >nul
if "%~1"=="" goto interact
powershell.exe -NoLogo -NoProfile -File "%~dp0Start-POE2Radar-LogMode.ps1" %*
exit /b %ERRORLEVEL%

:interact
powershell.exe -NoLogo -NoProfile -File "%~dp0Start-POE2Radar-LogMode.ps1"
set "LOG_MODE_EXIT=%ERRORLEVEL%"
if not "%LOG_MODE_EXIT%"=="0" pause
exit /b %LOG_MODE_EXIT%
