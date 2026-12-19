#Requires -Version 5.1
<#
  stop-all.ps1 - stop the tray icon.

  Usage:  powershell -ExecutionPolicy Bypass -File .\stop-all.ps1

  The tray runs elevated, so stopping it needs administrator rights.
  The script re-launches itself with RunAs when a process cannot be killed.

  NOTE: ASCII-only on purpose. PowerShell 5.1 reads .ps1 without BOM as ANSI
  and breaks on non-ASCII bytes.
#>

[CmdletBinding()]
param(
    [switch]$Elevated,
    [switch]$Hidden
)

$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

# The data of the user (the log, the pid file, the settings) lives in the
# own folder of the user, not in the folder of the program: the program can
# be installed into C:\Program Files, which Windows protects from writing.
$data = Join-Path $env:LOCALAPPDATA 'TemperatureMonitor'
$pidFile = Join-Path $data 'sensor-tray.pid'

try {
    if (-not (Test-Path $data)) { New-Item -ItemType Directory -Path $data -Force | Out-Null }
} catch { }
$logFile = Join-Path $data 'sensor-tray.log'

function Write-Log([string]$msg) {
    try {
        $line = "[{0}] {1}" -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $msg
        [System.IO.File]::AppendAllText($logFile, $line + [Environment]::NewLine, [Text.Encoding]::UTF8)
    } catch { }
}

function Get-TrayProcesses {
    $found = @{}
    # The tray is the program TemperatureTray.exe. Its command line is not
    # readable from a non-elevated session, so only the name is used here -
    # that is enough, because only one copy of the tray runs.
    #
    # The key is always an Int32: WMI gives the number as UInt32, and two
    # keys of a different type are two different keys for a hashtable - the
    # same process would then be found twice.
    Get-CimInstance Win32_Process -Filter "Name='TemperatureTray.exe'" -ErrorAction SilentlyContinue |
        ForEach-Object { $found[[int]$_.ProcessId] = $_ }

    # A non-elevated session cannot read the command line of an elevated
    # process, so the tray may be invisible here. The tray writes its own pid
    # to a file for exactly this reason.
    $path = $pidFile
    if (Test-Path $path) {
        try {
            $pidText = [System.IO.File]::ReadAllText($path, [System.Text.Encoding]::ASCII).Trim()
            $procId = 0
            if ([int]::TryParse($pidText, [ref]$procId) -and $procId -gt 0 -and -not $found.ContainsKey($procId)) {
                $p = Get-CimInstance Win32_Process -Filter ("ProcessId=$procId") -ErrorAction SilentlyContinue
                if ($p -and $p.Name -eq 'TemperatureTray.exe') { $found[$procId] = $p }
            }
        } catch { }
    }
    return @($found.Values)
}

$procs = @(Get-TrayProcesses)
if ($procs.Count -eq 0) {
    Write-Host "Nothing to stop."
    exit 0
}

$needAdmin = $false
foreach ($p in $procs) {
    try {
        Stop-Process -Id $p.ProcessId -Force -ErrorAction Stop
        Write-Host "Stopped PID $($p.ProcessId)"
    } catch {
        Write-Host "PID $($p.ProcessId): $($_.Exception.Message)"
        $needAdmin = $true
    }
}

# the stopped process cannot clean up its own pid file
function Remove-StalePidFile {
    $path = $pidFile
    if (-not (Test-Path $path)) { return }
    try {
        $pidText = [System.IO.File]::ReadAllText($path, [System.Text.Encoding]::ASCII).Trim()
        $procId = 0
        if ([int]::TryParse($pidText, [ref]$procId)) {
            $still = Get-Process -Id $procId -ErrorAction SilentlyContinue
            if (-not $still) { Remove-Item $path -Force -ErrorAction SilentlyContinue }
        }
    } catch { }
}

if ($needAdmin -and -not $Elevated) {
    Write-Host 'Retrying with administrator rights...'
    # The elevated copy is started through wscript.exe + run-hidden.vbs:
    # powershell.exe is a console application and would open a console
    # window that stays open until the script is done.
    # The "--" separates the options of powershell from the arguments of
    # the script.
    $runner = Join-Path $root 'run-hidden.vbs'
    $wsExe = Join-Path $env:SystemRoot 'System32\wscript.exe'
    $self = $MyInvocation.MyCommand.Path
    $vbsArgs = '"' + $runner + '" "' + $self + '" --ps -NoProfile -ExecutionPolicy Bypass -- -Elevated'
    if ($Hidden) { $vbsArgs += ' -Hidden' }
    $proc = Start-Process -FilePath $wsExe -Verb RunAs -ArgumentList $vbsArgs -PassThru
    $proc.WaitForExit(30000) | Out-Null
    # the elevated copy did the killing, so it also removes the pid file
    Remove-StalePidFile
    exit 0
}

Remove-StalePidFile
Write-Host 'Done.'
Write-Log 'Stopped'
