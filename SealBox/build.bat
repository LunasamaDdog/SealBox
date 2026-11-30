@echo off
setlocal
cd /d "%~dp0"
echo Building SealBox.exe ...
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1"
set "CODE=%ERRORLEVEL%"
if not "%CODE%"=="0" (
  echo.
  echo Build failed with exit code %CODE%.
)
echo.
pause
exit /b %CODE%
