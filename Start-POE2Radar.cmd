@echo off
setlocal

set "RADAR_LOG=%TEMP%\POE2Radar-startup-%RANDOM%-%RANDOM%.log"
chcp 65001 >nul
set "RADAR_EXE=%~dp0POE2Radar.Overlay.exe"
if not exist "%RADAR_EXE%" set "RADAR_EXE=%~dp0publish\POE2Radar.Overlay.exe"
if not exist "%RADAR_EXE%" (
    echo POE2Radar.Overlay.exe not found. Extract the whole ZIP before running this script.
    pause
    exit /b 9009
)
"%RADAR_EXE%" %* >"%RADAR_LOG%" 2>&1
set "RADAR_EXIT=%ERRORLEVEL%"
if not "%RADAR_EXIT%"=="0" (
    type "%RADAR_LOG%"
    echo.
    echo Exit code: %RADAR_EXIT%
    echo Log: "%RADAR_LOG%"
    pause
) else (
    del "%RADAR_LOG%"
)
exit /b %RADAR_EXIT%
