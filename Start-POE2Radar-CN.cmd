@echo off
setlocal

rem CN / WeGame client launcher.
rem Self-elevates, loads MiniDrv via tools\cn_bootstrap.py, then runs the overlay with --cn.
rem Additional arguments are passed through to POE2Radar.Overlay.exe.

net session >nul 2>&1
if errorlevel 1 (
    powershell -NoProfile -ExecutionPolicy Bypass -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
    exit /b
)

chcp 65001 >nul
set "ROOT=%~dp0"
set "OVERLAY=%ROOT%POE2Radar.Overlay.exe"
if not exist "%OVERLAY%" set "OVERLAY=%ROOT%publish\POE2Radar.Overlay.exe"
if not exist "%OVERLAY%" (
    echo POE2Radar.Overlay.exe not found.
    pause
    exit /b 9009
)

set "PY=python"
where python >nul 2>&1
if errorlevel 1 (
    where py >nul 2>&1
    if not errorlevel 1 (
        set "PY=py -3"
    ) else (
        echo Python 3 is required for the CN memory-service bootstrap.
        pause
        exit /b 9009
    )
)

if "%PY%"=="py -3" (
    py -3 "%ROOT%tools\cn_bootstrap.py" --overlay "%OVERLAY%" -- --cn %*
) else (
    "%PY%" "%ROOT%tools\cn_bootstrap.py" --overlay "%OVERLAY%" -- --cn %*
)
if errorlevel 1 pause
exit /b %ERRORLEVEL%
