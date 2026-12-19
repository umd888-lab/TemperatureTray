@echo off
REM Update an existing installation with the new version in this folder.
REM The installed copy is found automatically.
REM The script runs through wscript.exe + run-hidden.vbs, so no console
REM window stays on the screen. The result is shown in a dialog box.
REM The "--" separates the options of powershell from the arguments of the
REM script: everything behind it belongs to update.ps1.
cd /d "%~dp0"
start "" "%SystemRoot%\System32\wscript.exe" "%~dp0run-hidden.vbs" "%~dp0update.ps1" --ps -NoProfile -ExecutionPolicy Bypass -- -Hidden
