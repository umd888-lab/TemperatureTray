@echo off
REM Start the tray icon (no console window).
REM The program asks for administrator rights once (the autostart task does
REM that silently at logon), because the disk temperature needs them.
cd /d "%~dp0"
start "" "%~dp0TemperatureTray.exe"
