@echo off
REM Launch BodilyDesires against the isolated testbed (windowed + synced login).
setlocal
cd /d "%~dp0.."
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0..\tools\Start-BodilyDesiresClient.ps1"
