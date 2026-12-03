@echo off
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\push_to_github.ps1" %*
echo.
if %ERRORLEVEL% NEQ 0 (
    echo Push did not complete. Check the message above.
)
pause
