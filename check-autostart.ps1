#Requires -Version 5.1
<#
  check-autostart.ps1 - verify that the tray icon is running.

  Handy right after a reboot: it tells whether the scheduled task started
  everything as expected.

  Usage:  powershell -ExecutionPolicy Bypass -File .\check-autostart.ps1

  NOTE: ASCII-only on purpose. PowerShell 5.1 reads .ps1 without BOM as ANSI
  and breaks on non-ASCII bytes.
#>

[CmdletBinding()]
param()

$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

# The data of the user (the log, the pid file, the settings) lives in the
# own folder of the user, not in the folder of the program.
$data = Join-Path $env:LOCALAPPDATA 'TemperatureMonitor'
$pidFile = Join-Path $data 'sensor-tray.pid'

function Line($label, $value, $ok) {
    $mark = if ($ok -eq $true) { '[ OK ]' } elseif ($ok -eq $false) { '[FAIL]' } else { '[INFO]' }
    "{0} {1,-22} {2}" -f $mark, $label, $value
}

Write-Host ''
Write-Host '=== Autostart check ==='
Write-Host ''

# --- boot time ----------------------------------------------------------------
$boot = (Get-CimInstance Win32_OperatingSystem).LastBootUpTime
Line 'boot time' $boot.ToString('yyyy-MM-dd HH:mm:ss')

# --- tray ---------------------------------------------------------------------
# The tray is the program TemperatureTray.exe. It runs elevated, so its
# command line is not readable from a normal session - it publishes its pid
# in sensor-tray.pid for exactly this reason.
$trayProc = $null
try {
    $trayProc = Get-CimInstance Win32_Process -Filter "Name='TemperatureTray.exe'" -ErrorAction SilentlyContinue |
        Select-Object -First 1
} catch { }
if (-not $trayProc) {
    $pidPath = $pidFile
    if (Test-Path $pidPath) {
        try {
            $procId = [int]([System.IO.File]::ReadAllText($pidPath, [Text.Encoding]::ASCII).Trim())
            if ($procId -gt 0 -and (Get-Process -Id $procId -ErrorAction SilentlyContinue)) {
                $trayProc = "PID $procId"
            }
        } catch { }
    }
}
Line 'tray process' $(if ($trayProc) { "running ($trayProc)" } else { 'not running' }) $(if ($trayProc) { $true } else { $null })

# --- tray icon in the visible area --------------------------------------------
# Only the taskbar button of the system tray counts. A plain text search would
# also hit unrelated list items that happen to contain "SSD" in their text.
$iconState = 'not checked'
$tipText = ''
try {
    Add-Type -AssemblyName UIAutomationClient
    Add-Type -AssemblyName UIAutomationTypes
    $rootEl = [System.Windows.Automation.AutomationElement]::RootElement
    $all = $rootEl.FindAll([System.Windows.Automation.TreeScope]::Descendants,
                            [System.Windows.Automation.Condition]::TrueCondition)
    $found = $false
    $foundX = 0
    $screenW = 1920
    try {
        Add-Type -Namespace 'Win32' -Name 'Metrics' -MemberDefinition @'
[DllImport("user32.dll")] public static extern int GetSystemMetrics(int n);
'@
        $screenW = [Win32.Metrics]::GetSystemMetrics(0)
    } catch { }
    foreach ($e in $all) {
        try {
            $n = $e.Current.Name
            $cls = $e.Current.ClassName
        } catch { continue }
        if (-not $n) { continue }
        # the tooltip of our icon looks like "CPU 45 C | SSD 40 C"
        if ($n -notmatch 'CPU\s*\d+') { continue }
        if ($cls -notlike 'SystemTray*') { continue }
        $rc = $e.Current.BoundingRectangle
        # icons of the visible tray area sit on the right half of the screen
        if ($rc.X -lt ($screenW / 2)) { continue }
        $found = $true
        $foundX = [int]$rc.X
        $tipText = $n.Trim()
    }
    if ($found) {
        $iconState = "visible in tray at x=$foundX"
    } else {
        $iconState = 'not in the visible area (maybe in overflow)'
    }
    Line 'tray icon' $iconState $found
} catch {
    Line 'tray icon' $iconState $null
}

# The line of the GPU is only there when the card has a temperature sensor.
$gpuState = 'no sensor'
if ($tipText -match 'GPU\s*(\d+)') {
    $gpuState = "$($Matches[1]) C"
} elseif ($tipText -match 'CPU\s*\d+') {
    $gpuState = 'no sensor (the card has none)'
}
Line 'gpu' $gpuState $null

# --- scheduled tasks ----------------------------------------------------------
foreach ($n in @('Temperature Tray')) {
    $t = Get-ScheduledTask -TaskName $n -ErrorAction SilentlyContinue
    if ($t) {
        $i = Get-ScheduledTaskInfo -TaskName $n
        Line "task: $n" "state=$($t.State) lastRun=$($i.LastRunTime) result=$($i.LastTaskResult)" $true
    } else {
        Line "task: $n" 'NOT REGISTERED' $false
    }
}

# --- logs since boot ----------------------------------------------------------
Write-Host ''
Write-Host '--- log lines since boot ---'
foreach ($f in @('sensor-tray.log')) {
    $p = Join-Path $data $f
    if (-not (Test-Path $p)) { continue }
    $hits = Get-Content $p -ErrorAction SilentlyContinue |
        Where-Object {
            if ($_ -match '^\[(\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2})\]') {
                ([datetime]::Parse($Matches[1])) -ge $boot
            } else { $false }
        }
    Write-Host ("{0}: {1} line(s) since boot" -f $f, $hits.Count)
    $hits | Select-Object -First 3 | ForEach-Object { "    $_" }
}
Write-Host ''
