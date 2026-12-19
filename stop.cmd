@echo off
REM Stop the tray icon.
REM The helper script runs through wscript.exe + run-hidden.vbs, so no console
REM window stays on the screen.
cd /d "%~dp0"
start "" "%SystemRoot%\System32\wscript.exe" "%~dp0run-hidden.vbs" "%~dp0stop-all.ps1" --ps -NoProfile -ExecutionPolicy Bypass -- -Hidden
