#Requires -Version 5.1
<#
  update.ps1 - update an existing installation with a newer package.

  Usage:
    powershell -ExecutionPolicy Bypass -File .\update.ps1
    powershell -ExecutionPolicy Bypass -File .\update.ps1 -InstallPath "C:\Tools\lhm-server"
    powershell -ExecutionPolicy Bypass -File .\update.ps1 -ResetSettings
    powershell -ExecutionPolicy Bypass -File .\update.ps1 -NoStart

  The script is started from the folder that holds the NEW version (the
  package / distribution folder) and copies it over the installed copy.

  The installed copy is found automatically:
    1. the -InstallPath parameter, if it was given
    2. the scheduled task "Temperature Tray" - it stores the path
    3. common locations (Desktop, Downloads, C:\Tools, ...)
    4. the folder the script runs in, if it looks like an installation

  The settings of the old installation (thresholds, icon style) are kept:
  they belong to that machine, not to the program. Use -ResetSettings to
  overwrite them with the ones from the package.

  If the tray (which runs elevated) cannot be stopped or the files
  cannot be written, the script re-launches itself with administrator
  rights and continues there.

  NOTE: ASCII-only on purpose. PowerShell 5.1 reads .ps1 without BOM as ANSI
  and breaks on non-ASCII bytes.
#>

[CmdletBinding()]
param(
    [string]$InstallPath,
    [switch]$ResetSettings,
    [switch]$NoStart,
    [switch]$Elevated,
    [switch]$Hidden
)

$ErrorActionPreference = 'Continue'
$source = Split-Path -Parent $MyInvocation.MyCommand.Path

# The data of the user (the log, the pid file, the settings) lives in the
# own folder of the user, not in the folder of the program: the program can
# be installed into C:\Program Files, which Windows protects from writing.
$data = Join-Path $env:LOCALAPPDATA 'TemperatureMonitor'
$logFile = Join-Path $data 'update.log'

try {
    if (-not (Test-Path $data)) { New-Item -ItemType Directory -Path $data -Force | Out-Null }
} catch { }

function Write-Step([string]$msg) {
    Write-Host $msg
    try {
        $line = "[{0}] {1}" -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $msg
        [System.IO.File]::AppendAllText($logFile, $line + [Environment]::NewLine, [Text.Encoding]::UTF8)
    } catch { }
}

# Russian text lives in labels.json (UTF-8); this file stays ASCII-only
$labels = @{}
$labelsPath = Join-Path $source 'labels.json'
if (Test-Path $labelsPath) {
    try {
        $txt = [System.IO.File]::ReadAllText($labelsPath, [Text.Encoding]::UTF8)
        $labels = $txt | ConvertFrom-Json
    } catch { }
}

# When the update runs hidden (update.cmd), there is no console to read.
# The result is therefore shown with a message box.
function Show-Result([string]$title, [string]$text) {
    if (-not $Hidden) { return }
    try {
        Add-Type -AssemblyName System.Windows.Forms
        [System.Windows.Forms.MessageBox]::Show($text, $title, [System.Windows.Forms.MessageBoxButtons]::OK, [System.Windows.Forms.MessageBoxIcon]::Information) | Out-Null
    } catch { }
}

# the label of a message, with the English text as a fallback
function Get-Label([string]$key, [string]$fallback) {
    $v = $labels.$key
    if ($v) { return [string]$v }
    return $fallback
}

function Test-Admin {
    try {
        $id = [Security.Principal.WindowsIdentity]::GetCurrent()
        $pr = New-Object Security.Principal.WindowsPrincipal($id)
        return $pr.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    } catch { return $false }
}

function Get-NormalizedPath([string]$p) {
    if (-not $p) { return '' }
    # the path may arrive with quotes and spaces around it (command line)
    $p = $p.Trim().Trim('"').Trim()
    try { return [System.IO.Path]::GetFullPath($p).TrimEnd('\') } catch { return $p.TrimEnd('\') }
}

# --- where is the old installation? -------------------------------------------
function Get-TaskInstallPath {
    try {
        $t = Get-ScheduledTask -TaskName 'Temperature Tray' -ErrorAction Stop
        foreach ($a in $t.Actions) {
            # the current version: the task starts TemperatureTray.exe
            if ($a.Execute -and $a.Execute -match 'TemperatureTray\.exe') {
                $dir = Split-Path -Parent $a.Execute
                if (Test-Path (Join-Path $dir 'TemperatureTray.exe')) { return $dir }
            }
            # the older version: the task started the PowerShell script
            if ($a.Arguments -and $a.Arguments -match 'sensor-tray\.ps1') {
                $m = [regex]::Match($a.Arguments, '"?([^"]*sensor-tray\.ps1)"?')
                if ($m.Success) {
                    $dir = Split-Path -Parent $m.Groups[1].Value
                    if (Test-Path (Join-Path $dir 'sensor-tray.ps1')) { return $dir }
                }
            }
        }
    } catch { }
    return $null
}

function Find-InstallPath {
    if ($InstallPath) {
        $clean = (Get-NormalizedPath $InstallPath)
        if (-not (Test-Path $clean)) {
            Write-Step "ERROR: the folder '$clean' does not exist."
            exit 2
        }
        return $clean
    }

    $fromTask = Get-TaskInstallPath
    if ($fromTask) { return (Get-NormalizedPath $fromTask) }

    $candidates = @(
        (Join-Path $env:USERPROFILE 'Desktop\lhm-server'),
        (Join-Path $env:USERPROFILE 'Downloads\lhm-server'),
        (Join-Path $env:USERPROFILE 'Documents\lhm-server'),
        'C:\Tools\lhm-server',
        'C:\lhm-server',
        'C:\Program Files\lhm-server',
        'C:\Program Files\TemperatureMonitor'
    )
    foreach ($d in (Get-PSDrive -PSProvider FileSystem -ErrorAction SilentlyContinue)) {
        $candidates += (Join-Path $d.Root 'lhm-server')
    }
    foreach ($c in $candidates) {
        if (Test-Path (Join-Path $c 'TemperatureTray.exe')) { return (Get-NormalizedPath $c) }
        if (Test-Path (Join-Path $c 'sensor-tray.ps1')) { return (Get-NormalizedPath $c) }
    }

    # the folder the script runs in may be the installation itself
    if (Test-Path (Join-Path $source 'TemperatureTray.exe')) { return (Get-NormalizedPath $source) }
    if (Test-Path (Join-Path $source 'sensor-tray.ps1')) { return (Get-NormalizedPath $source) }

    return $null
}

# --- processes of one installation --------------------------------------------
# Only processes that belong to THIS installation are touched, so a second
# copy of the app (for example the one in the package folder) is not killed.
function Get-TrayProcesses([string]$path) {
    $found = @{}
    $needle = (Get-NormalizedPath $path).ToLower()
    # The key is always an Int32: WMI gives the number as UInt32, and two
    # keys of a different type are two different keys for a hashtable - the
    # same process would then be found twice.
    # The current version: the program TemperatureTray.exe
    try {
        Get-CimInstance Win32_Process -Filter "Name='TemperatureTray.exe'" -ErrorAction SilentlyContinue |
            Where-Object {
                $_.CommandLine -and $_.CommandLine.ToLower().Contains($needle)
            } |
            ForEach-Object { $found[[int]$_.ProcessId] = $_ }
    } catch { }
    # the older version: the PowerShell script of the previous releases
    try {
        Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" -ErrorAction SilentlyContinue |
            Where-Object {
                $_.CommandLine -and $_.CommandLine -match [regex]::Escape('sensor-tray.ps1') -and
                $_.CommandLine.ToLower().Contains($needle)
            } |
            ForEach-Object { $found[[int]$_.ProcessId] = $_ }
    } catch { }
    # the tray runs elevated, so its command line is invisible without
    # administrator rights - it writes its own pid to a file for that reason
    $p = Join-Path $data 'sensor-tray.pid'
    if (Test-Path $p) {
        try {
            $txt = [System.IO.File]::ReadAllText($p, [System.Text.Encoding]::ASCII).Trim()
            $procId = 0
            if ([int]::TryParse($txt, [ref]$procId) -and $procId -gt 0 -and -not $found.ContainsKey($procId)) {
                $proc = Get-CimInstance Win32_Process -Filter ("ProcessId=$procId") -ErrorAction SilentlyContinue
                if ($proc -and ($proc.Name -eq 'powershell.exe' -or $proc.Name -eq 'TemperatureTray.exe')) {
                    $found[$procId] = $proc
                }
            }
        } catch { }
    }
    return @($found.Values)
}

function Stop-Tray([string]$path) {
    $procs = @(Get-TrayProcesses $path)
    if ($procs.Count -eq 0) { Write-Step 'Nothing is running.'; return $true }
    $ok = $true
    foreach ($p in $procs) {
        try {
            Stop-Process -Id $p.ProcessId -Force -ErrorAction Stop
            Write-Step "Stopped PID $($p.ProcessId)"
        } catch {
            Write-Step "PID $($p.ProcessId): $($_.Exception.Message)"
            $ok = $false
        }
    }
    # the stopped process cannot clean up its own pid file
    $p = Join-Path $data 'sensor-tray.pid'
    if (Test-Path $p) {
        try {
            $txt = [System.IO.File]::ReadAllText($p, [System.Text.Encoding]::ASCII).Trim()
            $procId = 0
            if ([int]::TryParse($txt, [ref]$procId)) {
                if (-not (Get-Process -Id $procId -ErrorAction SilentlyContinue)) {
                    Remove-Item $p -Force -ErrorAction SilentlyContinue
                }
            }
        } catch { }
    }
    return $ok
}

# --- copy the new version over the old one ------------------------------------
function Copy-Package([string]$from, [string]$to) {
    $failed = @()
    $skip = @('*.log', '*.pid', 'settings.json', 'sensor.ico')

    $settingsFrom = Join-Path $from 'settings.json'
    $settingsTo = Join-Path $data 'settings.json'
    $keepSettings = $null
    if (-not $ResetSettings -and (Test-Path $settingsTo)) {
        try { $keepSettings = [System.IO.File]::ReadAllText($settingsTo, [Text.Encoding]::UTF8) } catch { }
    }
    # the very old versions kept the settings in the folder of the program
    if (-not $keepSettings -and -not $ResetSettings) {
        $oldSettings = Join-Path $to 'settings.json'
        if (Test-Path $oldSettings) {
            try { $keepSettings = [System.IO.File]::ReadAllText($oldSettings, [System.Text.Encoding]::UTF8) } catch { }
        }
    }

    $files = Get-ChildItem $from -File -Force | Where-Object {
        $n = $_.Name
        -not ($skip | Where-Object { $n -like $_ })
    }
    foreach ($f in $files) {
        try {
            Copy-Item $f.FullName (Join-Path $to $f.Name) -Force -ErrorAction Stop
        } catch {
            $failed += $f.Name
        }
    }
    foreach ($d in (Get-ChildItem $from -Directory -Force -ErrorAction SilentlyContinue)) {
        try {
            Copy-Item $d.FullName -Destination $to -Recurse -Force -ErrorAction Stop
        } catch {
            $failed += $d.Name
        }
    }

    # put the settings of the old installation back - they belong to the
    # user and live in his own folder
    if ($keepSettings) {
        try {
            if (-not (Test-Path $data)) { New-Item -ItemType Directory -Path $data -Force | Out-Null }
            [System.IO.File]::WriteAllText($settingsTo, $keepSettings, (New-Object System.Text.UTF8Encoding($false)))
        } catch { }
    }

    # The files of the old version are not needed any more: the tray reads
    # Windows itself now, so the library of LibreHardwareMonitor and the
    # separate sensor server are only clutter. The web panel is gone too -
    # the tray icon shows everything.
    # The PowerShell version of the tray is replaced by TemperatureTray.exe.
    $obsolete = @(
        'LibreHardwareMonitorLib.dll', 'BlackSharp.Core.dll', 'DiskInfoToolkit.dll',
        'HidSharp.dll', 'RAMSPDToolkit-NDD.dll', 'System.Buffers.dll',
        'System.Memory.dll', 'System.Numerics.Vectors.dll',
        'System.Runtime.CompilerServices.Unsafe.dll',
        'lhm-server.ps1', 'lhm-tray.ps1', 'native-server.ps1',
        'sensor-server.ps1', 'cleanup-logs.ps1', 'restart-autostart.ps1',
        'start-tray.cmd', 'stop-tray.cmd',
        'lhm.ico', 'index.html',
        'sensor-tray.ps1',
        # the data of the user lives in his own folder now
        'settings.json', 'sensor.ico', 'sensor-tray.log', 'sensor-tray.pid'
    )
    foreach ($o in $obsolete) {
        $p = Join-Path $to $o
        if (Test-Path $p) {
            try { Remove-Item $p -Force -ErrorAction Stop } catch { }
        }
    }

    # The tasks of the older versions point at scripts that do not exist any
    # more, so they only produce the "Script not found" window. They are
    # removed here, so an old installation does not keep them any longer.
    foreach ($n in @('Temperature Server', 'Temperature Log Cleanup',
                     'LHM Server', 'LHM Tray', 'LHM Log Cleanup')) {
        try {
            $t = Get-ScheduledTask -TaskName $n -ErrorAction SilentlyContinue
            if ($t) {
                Stop-ScheduledTask -TaskName $n -ErrorAction SilentlyContinue
                Unregister-ScheduledTask -TaskName $n -Confirm:$false -ErrorAction Stop
                Write-Step "Removed the old task: $n"
            }
        } catch { }
    }

    return $failed
}

# --- start it again ------------------------------------------------------------
function Start-Tray([string]$path) {
    $trayExe = Join-Path $path 'TemperatureTray.exe'

    # 1) the scheduled task is the best option: it starts the tray with
    #    administrator rights and without a UAC prompt
    $started = $false
    try {
        $t = Get-ScheduledTask -TaskName 'Temperature Tray' -ErrorAction Stop
        if ($t.State -ne 'Disabled') {
            Start-ScheduledTask -TaskName 'Temperature Tray'
            $started = $true
        }
    } catch { }

    if (-not $started) {
        # the tray needs administrator rights for the SMART data of the disk
        if (Test-Path $trayExe) {
            try {
                Start-Process -FilePath $trayExe -Verb RunAs -WorkingDirectory $path | Out-Null
                $started = $true
            } catch { }
        }
        if (-not $started) {
            # the older version: the PowerShell script through the hidden runner
            $wsExe = Join-Path $env:SystemRoot 'System32\wscript.exe'
            $runner = Join-Path $path 'run-hidden.vbs'
            $trayPs1 = Join-Path $path 'sensor-tray.ps1'
            try {
                Start-Process -FilePath $wsExe -Verb RunAs -ArgumentList @(
                    '"' + $runner + '"', '"' + $trayPs1 + '"', '--ps', '-STA'
                ) | Out-Null
                $started = $true
            } catch { }
        }
    }
    return $started
}

# --- main -----------------------------------------------------------------------
$script:updateScript = $MyInvocation.MyCommand.Path

# The tray runs elevated, so it cannot be stopped and the files in
# Program Files cannot be written without administrator rights. In that case
# the whole update is repeated in an elevated window.
function Invoke-Elevated([string]$target) {
    # The argument list must be a single string: Start-Process quotes the
    # elements of an array again, and the path would arrive with the quotes
    # and spaces as part of it.
    $argList = '-NoProfile -ExecutionPolicy Bypass -File "' + $script:updateScript + '" -InstallPath "' + $target + '" -Elevated'
    if ($ResetSettings) { $argList += ' -ResetSettings' }
    # powershell.exe is a console application: started directly it would
    # open a console window and keep it open until the update is done.
    # The update runs hidden instead, the result is in update.log.
    $runner = Join-Path $source 'run-hidden.vbs'
    $wsExe = Join-Path $env:SystemRoot 'System32\wscript.exe'
    $vbsArgs = '"' + $runner + '" "' + $script:updateScript + '" --ps -NoProfile -ExecutionPolicy Bypass -- -InstallPath "' + $target + '" -Elevated -Hidden'
    if ($ResetSettings) { $vbsArgs += ' -ResetSettings' }
    try {
        Start-Process -FilePath $wsExe -Verb RunAs -ArgumentList $vbsArgs | Out-Null
    } catch {
        # if the elevation itself fails, fall back to a visible window
        Start-Process -FilePath (Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe') -Verb RunAs -ArgumentList $argList | Out-Null
    }
}

$isAdmin = Test-Admin
Write-Step "New version : $source"
Write-Step "Admin rights: $isAdmin"

$target = Find-InstallPath
if (-not $target) {
    Write-Step 'ERROR: the installed copy was not found.'
    Write-Step 'Run it again with -InstallPath "C:\path\to\lhm-server".'
    Show-Result (Get-Label 'updTitle' 'Temperature - update') (Get-Label 'updNotFound' "The installed copy was not found.`n`nDetails: $logFile")
    exit 2
}
Write-Step "Old version : $target"

if ($target -eq (Get-NormalizedPath $source)) {
    Write-Step 'The package and the installation are the same folder - restarting.'
    $stopped = Stop-Tray $target
    if (-not $stopped -and -not $Elevated) {
        Write-Step 'Administrator rights are needed - repeating with elevation.'
        Invoke-Elevated $target
        Write-Step 'A new window will ask for administrator rights and finish the update.'
        exit 0
    }
    if (-not $NoStart) {
        $started = Start-Tray $target
        Write-Step "Tray started: $started"
    }
    Show-Result (Get-Label 'updTitle' 'Temperature - update') (Get-Label 'updRestarted' 'The application was restarted.')
    exit 0
}

Write-Step 'Stopping the running application...'
$stopped = Stop-Tray $target
if (-not $stopped -and -not $Elevated) {
    Write-Step 'Administrator rights are needed - repeating with elevation.'
    Invoke-Elevated $target
    Write-Step 'A new window will ask for administrator rights and finish the update.'
    Show-Result (Get-Label 'updTitle' 'Temperature - update') (Get-Label 'updNeedAdmin' 'Administrator rights are needed to finish the update.')
    exit 0
}

Write-Step 'Copying the new files...'
$failed = @(Copy-Package $source $target)
if ($failed.Count -gt 0 -and -not $Elevated) {
    Write-Step ("Cannot write: " + ($failed -join ', '))
    Write-Step 'Administrator rights are needed - repeating with elevation.'
    Invoke-Elevated $target
    Write-Step 'A new window will ask for administrator rights and finish the update.'
    Show-Result (Get-Label 'updTitle' 'Temperature - update') (Get-Label 'updNeedAdmin' 'Administrator rights are needed to finish the update.')
    exit 0
}
if ($failed.Count -gt 0) {
    Write-Step ("ERROR: these files could not be written: " + ($failed -join ', '))
    Show-Result (Get-Label 'updTitle' 'Temperature - update') ([string]::Format((Get-Label 'updFailed' ("These files could not be written:`n`n{0}`n`nDetails: $logFile")), ($failed -join ', ')))
    exit 1
}
Write-Step 'Files copied.'

if (-not $NoStart) {
    Write-Step 'Starting the application...'
    $started = Start-Tray $target
    Write-Step "Tray started: $started"
    Start-Sleep -Seconds 3
}

Write-Step 'Update finished.'
Show-Result (Get-Label 'updTitle' 'Temperature - update') (Get-Label 'updDone' 'The update is finished. The application was started again.')
exit 0
