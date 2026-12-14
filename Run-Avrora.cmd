@echo off
cd /d "%~dp0"
if not exist Avrora.PC.exe (
  echo Avrora.PC.exe not found. Extract the entire ZIP archive.
  pause
  exit /b 1
)
start "" /wait "%~dp0Avrora.PC.exe"
set "rc=%errorlevel%"
if not "%rc%"=="0" (
  echo Avrora exit code: %rc%
  echo Log: %LOCALAPPDATA%\Avrora-PC\startup.log
  pause
)
exit /b %rc%
