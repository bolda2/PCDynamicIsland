@echo off
setlocal
cd /d "%~dp0"
echo ============================================
echo   PC Dynamic Island - one-click build
echo ============================================
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Build-And-Package.ps1"
if errorlevel 1 (
    echo.
    echo BUILD FAILED. Read the messages above and see docs\TROUBLESHOOTING.md
    pause
    exit /b 1
)
echo.
echo BUILD SUCCEEDED. Your files are in: %~dp0artifacts
pause
