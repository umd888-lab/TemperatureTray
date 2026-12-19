#Requires -Version 5.1
<#
  install-autostart.ps1 - register the scheduled task that starts the tray
  icon automatically at logon.

  The task starts TemperatureTray.exe directly. The program is a window
  application, so no console window appears at logon.

  The tray needs administrator rights (the SMART data of the disk is only
  readable with them), so it runs in a scheduled task with RunLevel=Highest.
  That avoids the UAC prompt on every logon that a plain Startup-folder
  shortcut would cause.

  Usage:  powershell -ExecutionPolicy Bypass -File .\install-autostart.ps1

  NOTE: ASCII-only on purpose. PowerShell 5.1 reads .ps1 without BOM as ANSI
  and breaks on non-ASCII bytes.
#>

[CmdletBinding()]
param(
    [switch]$Uninstall,
    [switch]$Hidden
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$psExe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$wsExe = Join-Path $env:SystemRoot 'System32\wscript.exe'
# The task is started through wscript.exe + run-hidden.vbs instead of
# powershell.exe directly. powershell.exe is a console application, so
# Windows gives it a console window when the Task Scheduler starts it.
# wscript.exe is a GUI application and it starts PowerShell with the window
# style "hidden", so the application runs without any console window.
$runner = Join-Path $root 'run-hidden.vbs'

# The data of the user (the log, the pid file, the settings) lives in the
# own folder of the user, not in the folder of the program: the program can
# be installed into C:\Program Files, which Windows protects from writing.
$data = Join-Path $env:LOCALAPPDATA 'TemperatureMonitor'
$logFile = Join-Path $data 'install-autostart.log'

try {
    if (-not (Test-Path $data)) { New-Item -ItemType Directory -Path $data -Force | Out-Null }
} catch { }

function Write-Log([string]$msg) {
    try {
        # keep the log small: it is written on every install attempt
        if ([System.IO.File]::Exists($logFile) -and (New-Object System.IO.FileInfo($logFile)).Length -gt 65536) {
            [System.IO.File]::WriteAllText($logFile, '')
        }
        $line = "[{0}] {1}" -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $msg
        [System.IO.File]::AppendAllText($logFile, $line + [Environment]::NewLine, [Text.Encoding]::UTF8)
    } catch { }
}

$trayTask = 'Temperature Tray'

# --- the interactive (logged on) user -----------------------------------------
# The task must belong to the user who is sitting at the machine, not to the
# admin account that was typed into the UAC prompt. The owner of
# explorer.exe is always that interactive user, even when this script runs
# elevated as somebody else.
function Get-InteractiveUser {
    try {
        $explorer = Get-CimInstance Win32_Process -Filter "Name='explorer.exe'" -ErrorAction Stop |
            Select-Object -First 1
        if ($explorer) {
            $owner = Invoke-CimMethod -InputObject $explorer -MethodName GetOwner -ErrorAction Stop
            if ($owner.ReturnValue -eq 0 -and $owner.User) {
                if ($owner.Domain) { return ($owner.Domain + '\' + $owner.User) }
                return $owner.User
            }
        }
    } catch { }
    try {
        $cs = Get-CimInstance Win32_ComputerSystem -ErrorAction Stop
        if ($cs.UserName) { return $cs.UserName }
    } catch { }
    return [Security.Principal.WindowsIdentity]::GetCurrent().Name
}

Write-Log 'Script started'

# The elevated copy is started hidden (run-hidden.vbs), so it gets this
# switch: there is no console to read, the result goes into a dialog.
$script:HiddenRun = $Hidden

# --- self elevate -------------------------------------------------------------
$id = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object Security.Principal.WindowsPrincipal($id)
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Log 'Not elevated - relaunching with RunAs'
    # The elevated copy is started through wscript.exe + run-hidden.vbs:
    # powershell.exe is a console application and would open a console window
    # that stays open until the script is done.
    $self = $MyInvocation.MyCommand.Path
    $runner = Join-Path $root 'run-hidden.vbs'
    $wsExe = Join-Path $env:SystemRoot 'System32\wscript.exe'
    $vbsArgs = '"' + $runner + '" "' + $self + '" --ps -NoProfile -ExecutionPolicy Bypass -- -Hidden'
    if ($Uninstall) { $vbsArgs += ' -Uninstall' }
    try {
        Start-Process -FilePath $wsExe -Verb RunAs -ArgumentList $vbsArgs | Out-Null
    } catch {
        # if the hidden start fails, fall back to a visible window
        $args = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', ('"' + $self + '"'))
        if ($Uninstall) { $args += '-Uninstall' }
        Start-Process -FilePath $psExe -ArgumentList $args -Verb RunAs
    }
    exit 0
}
Write-Log 'Running elevated'

function Remove-Task($name) {
    $t = Get-ScheduledTask -TaskName $name -ErrorAction SilentlyContinue
    if ($t) {
        Unregister-ScheduledTask -TaskName $name -Confirm:$false
        Write-Host "Removed task: $name"
    }
}

# The tasks of the older versions. They pointed at scripts that do not exist
# any more, so they only produced the "Script not found" window - and the
# server task kept a second process of the old program alive.
$oldTasks = @(
    'Temperature Server', 'Temperature Log Cleanup',
    'LHM Server', 'LHM Tray', 'LHM Log Cleanup'
)

# Russian text lives in labels.json (UTF-8); this file stays ASCII-only
$labels = @{}
$labelsPath = Join-Path $root 'labels.json'
if (Test-Path $labelsPath) {
    try {
        $txt = [System.IO.File]::ReadAllText($labelsPath, [Text.Encoding]::UTF8)
        $labels = $txt | ConvertFrom-Json
    } catch { }
}

if ($Uninstall) {
    Remove-Task $trayTask
    # the tasks of the older version with a separate server
    foreach ($n in $oldTasks) { Remove-Task $n }
    if ($labels.installUndone) { Write-Host $labels.installUndone } else { Write-Host 'Autostart removed.' }
    exit 0
}

$user = Get-InteractiveUser
Write-Log "Interactive user for the task: $user"

# The tray needs administrator rights to read the SMART data of the disk,
# so the task runs with RunLevel=Highest. That only works for a user who is a
# member of the local Administrators group.
$isAdminUser = $false
try {
    # the Administrators group is found by SID, because its display name is
    # localized on a non-English Windows
    $adminGroup = Get-LocalGroup -ErrorAction Stop | Where-Object { $_.SID -eq 'S-1-5-32-544' } | Select-Object -First 1
    if ($adminGroup) {
        $members = @(Get-LocalGroupMember -Group $adminGroup -ErrorAction Stop)
        $short = ($user -split '\\')[-1]
        foreach ($m in $members) {
            if ($m.Name -eq $user -or $m.Name -eq $short -or $m.Name -match ('\\' + [regex]::Escape($short) + '$')) {
                $isAdminUser = $true
            }
        }
    }
} catch {
    Write-Log ("Local group check failed: " + $_.Exception.Message)
}
if (-not $isAdminUser) {
    $msg = $labels.notAdminText
    try { $msg = [string]::Format($msg, $user) } catch { }
    Write-Host ''
    Write-Host ($labels.notAdminTitle)
    if ($msg) { Write-Host $msg } else {
        Write-Host "User '$user' is not in the local Administrators group."
    }
    Write-Host ''
}
Write-Log "User is local admin: $isAdminUser"

try {
# --- the tray task (needs administrator) ---------------------------------------
Remove-Task $trayTask
# The task starts the program itself: TemperatureTray.exe is a window
# application, so it needs no hidden runner and no console window.
$trayExe = Join-Path $root 'TemperatureTray.exe'
if (-not (Test-Path $trayExe)) {
    throw "TemperatureTray.exe was not found in '$root'."
}
# The switch --replace stops a tray that is already running and takes its
# place. It matters at logon, when a copy from the previous session may
# still be alive.
$trayAction = New-ScheduledTaskAction -Execute $trayExe -Argument '--replace' -WorkingDirectory $root
$trayTrigger = New-ScheduledTaskTrigger -AtLogOn -User $user
$trayTrigger.Delay = 'PT10S'
$trayPrincipal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Highest
$traySettings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
    -StartWhenAvailable -ExecutionTimeLimit ([TimeSpan]::Zero) -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1)
Register-ScheduledTask -TaskName $trayTask -Action $trayAction -Trigger $trayTrigger `
    -Principal $trayPrincipal -Settings $traySettings -Description 'Tray icon with live temperature (admin)' | Out-Null
Write-Log "Registered task: $trayTask"

# the tasks of the older version with a separate server are not needed any more
foreach ($n in $oldTasks) { Remove-Task $n }

Write-Host ''
if ($labels.installDone) { Write-Host $labels.installDone } else { Write-Host 'Autostart installed. The task starts at logon.' }
Write-Host 'To remove: powershell -ExecutionPolicy Bypass -File .\install-autostart.ps1 -Uninstall'
Write-Log 'Autostart installed successfully'

# When the script is started hidden, there is no console to read, so the
# result is shown with a message box.
if ($script:HiddenRun) {
    $text = if ($labels.installDone) { [string]$labels.installDone } else { 'Autostart installed. The task starts at logon.' }
    if (-not $isAdminUser -and $labels.notAdminText) {
        $warn = [string]$labels.notAdminText
        try { $warn = [string]::Format($warn, $user) } catch { }
        $text = $text + "`n`n" + $warn
    }
    try {
        Add-Type -AssemblyName System.Windows.Forms
        [System.Windows.Forms.MessageBox]::Show($text, $(if ($labels.appName) { $labels.appName } else { 'Temperature' }), [System.Windows.Forms.MessageBoxButtons]::OK, [System.Windows.Forms.MessageBoxIcon]::Information) | Out-Null
    } catch { }
}
} catch {
    Write-Log ("ERROR: " + $_.Exception.Message)
    Write-Host ("ERROR: " + $_.Exception.Message)
    if ($script:HiddenRun) {
        try {
            Add-Type -AssemblyName System.Windows.Forms
            [System.Windows.Forms.MessageBox]::Show(("ERROR: " + $_.Exception.Message), 'Temperature', [System.Windows.Forms.MessageBoxButtons]::OK, [System.Windows.Forms.MessageBoxIcon]::Error) | Out-Null
        } catch { }
    }
    exit 1
}
