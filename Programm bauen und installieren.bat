@echo off
chcp 65001 >nul
cd /d "%~dp0"
echo 3D-Druck-Manager wird gebaut ...
call "%~dp0bauen.cmd"
if errorlevel 1 (
  type build-log.txt
  echo.
  echo FEHLER beim Bauen - sag Claude Bescheid, das Protokoll liegt in build-log.txt
  pause
  exit /b 1
)
echo Fertig gebaut. Installation startet ...
start "" "%~dp03D-Druck-Manager.exe" --still
