#Requires -Version 5.1
<#
  sensor-tray.ps1 - tray icon with the temperature of the CPU and the SSD.

  The icon shows the CPU temperature as digits. Hovering shows the CPU and the
  SSD temperature, clicking opens the menu.

  Everything happens in this one process: the sensors are read in a background
  runspace, so the icon never freezes, and there is no server and no port.

  The SMART data of the disk (the SSD temperature) is only readable with
  administrator rights. The scheduled task starts the tray with them, so no
  UAC prompt appears at logon. Started by hand, the tray raises itself once -
  if that is refused, it still works and shows the CPU temperature only.

  Usage:  powershell -STA -ExecutionPolicy Bypass -File .\sensor-tray.ps1

  NOTE: ASCII-only on purpose. PowerShell 5.1 reads .ps1 without BOM as ANSI
  and breaks on non-ASCII bytes. Russian labels live in labels.json (UTF-8).
#>

[CmdletBinding()]
param(
    # how often the icon is repainted (the readings come from the cache)
    [int]$IntervalMs = 1000,
    # how often the sensors are read
    [int]$PollSeconds = 3
)

$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$logFile = Join-Path $root 'sensor-tray.log'
# The version is shown in the window "About".
$script:AppVersion = '1.0'
$script:Root = $root

function Write-Log([string]$msg) {
    try {
        # keep the log small: it gets a line every few seconds
        if ([System.IO.File]::Exists($logFile) -and (New-Object System.IO.FileInfo($logFile)).Length -gt 262144) {
            [System.IO.File]::WriteAllText($logFile, '')
        }
        $line = "[{0}] {1}" -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $msg
        [System.IO.File]::AppendAllText($logFile, $line + [Environment]::NewLine, [Text.Encoding]::UTF8)
    } catch { }
}

Write-Log "Tray starting, PID=$PID"

# --- administrator rights ------------------------------------------------------
# The disk data is only readable as administrator. The scheduled task already
# runs with those rights, so nothing happens there. Started by hand, the tray
# raises itself once - and if the user refuses, it keeps working with the CPU
# temperature only.
$script:IsAdmin = $false
try {
    $id = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($id)
    $script:IsAdmin = $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
} catch { }

if (-not $script:IsAdmin) {
    Write-Log 'Not elevated - relaunching with RunAs'
    # The elevated copy is started through wscript.exe + run-hidden.vbs:
    # powershell.exe is a console application and would open a console window
    # that stays open until the script is done.
    $self = $MyInvocation.MyCommand.Path
    $runner = Join-Path $root 'run-hidden.vbs'
    $wsExe = Join-Path $env:SystemRoot 'System32\wscript.exe'
    $vbsArgs = '"' + $runner + '" "' + $self + '" --ps -STA'
    try {
        Start-Process -FilePath $wsExe -Verb RunAs -ArgumentList $vbsArgs | Out-Null
        exit 0
    } catch {
        Write-Log 'The elevation was refused - the SSD temperature stays empty'
    }
}
else {
    Write-Log 'Running with administrator rights'
}

# A running tray is stopped by the scheduled task, but the powershell
# process sometimes survives it. A second tray would show a second icon,
# so the leftovers of a previous start are closed here.
# Only a real "-File ...sensor-tray.ps1" run is a tray - a shell that merely
# mentions the script in its command line must not be touched. The direct
# ancestors of this process are skipped as well, they are the launcher.
try {
    $keep = New-Object System.Collections.ArrayList
    [void]$keep.Add($PID)
    $all = Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" -ErrorAction SilentlyContinue
    $byId = @{}
    foreach ($p in $all) { $byId[[int]$p.ProcessId] = $p }
    $cur = $PID
    for ($i = 0; $i -lt 10; $i++) {
        $parent = $byId[[int]$cur].ParentProcessId
        if (-not $parent -or $parent -le 0 -or $keep.Contains([int]$parent)) { break }
        [void]$keep.Add([int]$parent)
        $cur = [int]$parent
    }
    foreach ($p in $all) {
        $id = [int]$p.ProcessId
        if ($keep.Contains($id)) { continue }
        if (-not $p.CommandLine) { continue }
        # the tray is started with -File, so the script name has to follow it
        if ($p.CommandLine -notmatch '(?i)-File\s+"?[^"]*sensor-tray\.ps1') { continue }
        Write-Log ("Closing old tray process: {0}" -f $id)
        Stop-Process -Id $id -Force -ErrorAction SilentlyContinue
    }
} catch { }

# publish the pid so that stop-all.ps1 can find the tray even when the
# command line of the process is not readable from the current session
$pidFile = Join-Path $root 'sensor-tray.pid'
try {
    [System.IO.File]::WriteAllText($pidFile, [string]$PID, [System.Text.Encoding]::ASCII)
} catch { }
try {
    Register-EngineEvent -SourceIdentifier 'SensorTrayExit' -EventName PowerShell.Exiting -Action {
        try { Remove-Item $pidFile -Force -ErrorAction SilentlyContinue } catch { }
    } | Out-Null
} catch { }

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

if (-not ('Win32.Native' -as [type])) {
    Add-Type -Namespace 'Win32' -Name 'Native' -MemberDefinition @'
[DllImport("user32.dll", SetLastError = true)]
public static extern bool DestroyIcon(IntPtr hIcon);
[DllImport("shell32.dll", CharSet = CharSet.Unicode)]
public static extern int SetCurrentProcessExplicitAppUserModelID(string appID);
[DllImport("user32.dll", CharSet = CharSet.Unicode)]
public static extern IntPtr FindWindow(string className, string windowName);
[DllImport("user32.dll")]
public static extern uint GetDpiForWindow(IntPtr hwnd);
[DllImport("user32.dll")]
public static extern int GetSystemMetricsForDpi(int index, uint dpi);
'@
}

# --- labels (UTF-8 json) ------------------------------------------------------
# The English texts are only a fallback: labels.json holds the Russian ones.
$labels = @{
    details       = 'D&etails...'
    detailsTitle  = 'Details'
    noData        = 'No data'
    ssdNoAccess   = 'SSD not accessible'
    settings      = '&Settings'
    exit          = 'E&xit'
    sep           = ' | '
    tipCpu        = 'CPU {0} C'
    tipSsd        = 'SSD {0} C'
    tipGpu        = 'GPU {0} C'
    tipGpuNamed   = 'GPU {0} C ({1})'
    cpu           = 'CPU'
    ssd           = 'SSD'
    gpu           = 'GPU'
    cpuLimit      = 'CPU overheat threshold: {0} C...'
    cpuLimitOff   = 'CPU overheat threshold: off...'
    ssdLimit      = 'SSD overheat threshold: {0} C...'
    ssdLimitOff   = 'SSD overheat threshold: off...'
    gpuLimit      = 'GPU overheat threshold: {0} C...'
    gpuLimitOff   = 'GPU overheat threshold: off...'
    cpuLimitPrompt = 'CPU threshold in degrees C (0 - do not warn):'
    ssdLimitPrompt = 'SSD threshold in degrees C (0 - do not warn):'
    gpuLimitPrompt = 'GPU threshold in degrees C (0 - do not warn):'
    limitDialog   = 'Overheat threshold'
    limitSaved    = 'Threshold saved'
    holdTime      = 'Time until notification: {0}'
    holdInstant   = 'Immediately'
    holdInstantShort = 'instantly'
    hold30        = '30 seconds'
    hold30Short   = '30 sec'
    hold60        = '1 minute'
    hold60Short   = '1 min'
    hold120       = '2 minutes'
    hold120Short  = '2 min'
    hold300       = '5 minutes'
    hold300Short  = '5 min'
    unitSec       = 'sec'
    iconStyle     = 'Icon style'
    styleLarge    = 'Large digits (recommended)'
    styleClassic  = 'Classic (colored digits)'
    styleSquare   = 'Color tile'
    styleTile     = 'Dark tile'
    styleSaved    = 'Icon style saved'
    help          = '&Help...'
    about         = '&About...'
    aboutTitle    = 'About'
    appName       = 'Temperature'
    autostart        = 'Start with Windows'
    autostartOffLabel = 'Start with Windows (off)'
    autostartNotInstalled = 'Autostart is not installed'
    autostartOn      = 'Autostart is on'
    autostartOff     = 'Autostart is off'
    autostartFailed  = 'Could not change the autostart'
    aboutAutostart   = 'Autostart:'
}
$labelsPath = Join-Path $root 'labels.json'
if (Test-Path $labelsPath) {
    try {
        $json = [System.IO.File]::ReadAllText($labelsPath, [Text.Encoding]::UTF8)
        $loaded = $json | ConvertFrom-Json
        foreach ($k in @($loaded.PSObject.Properties.Name)) { $labels[$k] = $loaded.$k }
    } catch { }
}

# --- settings (UTF-8 json) -----------------------------------------------------
# Overheat thresholds. 0 disables the check for that device.
#   holdSeconds     - how long the temperature must stay over the threshold
#                     before the "overheat" warning appears
#   dipTolerance    - a dip below the threshold within this many degrees does
#                     not reset the timer
#   criticalOffset  - how many degrees above the threshold count as critical
#   criticalSeconds - how long it must stay there for the critical warning
$settings = @{
    cpuThreshold    = 80
    ssdThreshold    = 85
    gpuThreshold    = 85
    cooldownMinutes = 15
    holdSeconds     = 60
    dipTolerance    = 3
    criticalOffset  = 10
    criticalSeconds = 120
    # appearance of the icon in the notification area, see Get-TempIconBytes
    iconStyle       = 'large'
}
$settingsPath = Join-Path $root 'settings.json'
if (Test-Path $settingsPath) {
    try {
        $sjson = [System.IO.File]::ReadAllText($settingsPath, [Text.Encoding]::UTF8)
        $sloaded = $sjson | ConvertFrom-Json
        foreach ($k in @('cpuThreshold', 'ssdThreshold', 'gpuThreshold', 'cooldownMinutes', 'holdSeconds', 'dipTolerance', 'criticalOffset', 'criticalSeconds')) {
            if ($null -ne $sloaded.$k) { $settings[$k] = [int]$sloaded.$k }
        }
        $st = [string]$sloaded.iconStyle
        if ($st -in @('classic', 'large', 'square', 'tile')) { $settings.iconStyle = $st }
        elseif ($st) {
            # a broken value (for example a number) is replaced by the default
            Write-Log ("Unknown icon style '$st' - using 'large'")
            $settings.iconStyle = 'large'
        }
    } catch { }
}

function Save-Settings {
    try {
        # the icon style is a name, not a number: if something went wrong, the
        # default is written instead of a broken value
        if ($settings.iconStyle -notin @('classic', 'large', 'square', 'tile')) {
            $settings.iconStyle = 'large'
        }
        $obj = [ordered]@{
            cpuThreshold    = [int]$settings.cpuThreshold
            ssdThreshold    = [int]$settings.ssdThreshold
            gpuThreshold    = [int]$settings.gpuThreshold
            cooldownMinutes = [int]$settings.cooldownMinutes
            holdSeconds     = [int]$settings.holdSeconds
            dipTolerance    = [int]$settings.dipTolerance
            criticalOffset  = [int]$settings.criticalOffset
            criticalSeconds = [int]$settings.criticalSeconds
            iconStyle       = [string]$settings.iconStyle
        }
        $text = ($obj | ConvertTo-Json)
        [System.IO.File]::WriteAllText($settingsPath, $text, (New-Object System.Text.UTF8Encoding($false)))
    } catch { }
}

# the style is used by the renderer below and by the menu at the bottom
$script:iconStyle = [string]$settings.iconStyle
if ($script:iconStyle -notin @('classic', 'large', 'square', 'tile')) { $script:iconStyle = 'large' }

# --- icon renderer -------------------------------------------------------------
# The notification area draws the icon at a size that depends on the display
# scaling (16 px at 100 %, 20 px at 125 %, 24 px at 150 %, 32 px at 200 %).
# The shell scales the icon it gets from the application, so a 16x16 bitmap
# would be stretched to 20 px and look blurry.
#
# Therefore the size is taken from the scaling of the shell itself and the
# icon is drawn exactly in that size - the shell then draws it 1:1 and the
# digits stay sharp. The multi-resolution .ico file (used for the
# notifications) contains all the usual sizes as well.
$script:Dpi = 96
$script:IconSize = 16
try {
    # the notification area belongs to the taskbar window - its scaling is
    # the one that decides how big the tray icons are drawn
    $trayHwnd = [Win32.Native]::FindWindow('Shell_TrayWnd', $null)
    if ($trayHwnd -ne [IntPtr]::Zero) {
        $d = [Win32.Native]::GetDpiForWindow($trayHwnd)
        if ($d -gt 0) { $script:Dpi = [int]$d }
    }
} catch { }
try {
    # SM_CXSMICON = 49: the size of the small icons at the given scaling
    $sz = [Win32.Native]::GetSystemMetricsForDpi(49, [uint32]$script:Dpi)
    if ($sz -ge 16 -and $sz -le 48) { $script:IconSize = [int]$sz }
} catch {
    $script:IconSize = [int][math]::Round(16 * $script:Dpi / 96)
}
if ($script:IconSize -lt 16) { $script:IconSize = 16 }
if ($script:IconSize -gt 48) { $script:IconSize = 48 }
Write-Log ("Display scaling: {0} %, notification area icon: {1} x {1} px" -f $script:Dpi, $script:IconSize)
$script:IconSizes = @((16, 20, 24, 32) + $script:IconSize | Sort-Object -Unique)
# the icon is rebuilt only when the text or the color changes
$script:iconKey = $null
$script:ownIcon = $false

function Get-DibBytes {
    # LockBits gives top-down rows, but a DIB inside an .ico is stored
    # bottom-up, so the rows are flipped here.
    param([System.Drawing.Bitmap]$Bmp)
    $w = $Bmp.Width
    $h = $Bmp.Height
    $rect = New-Object System.Drawing.Rectangle 0, 0, $w, $h
    $data = $Bmp.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $stride = $data.Stride
    $src = New-Object byte[] ($stride * $h)
    [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $src, 0, $src.Length)
    $Bmp.UnlockBits($data)
    $dst = New-Object byte[] $src.Length
    for ($y = 0; $y -lt $h; $y++) {
        [Array]::Copy($src, $y * $stride, $dst, ($h - 1 - $y) * $stride, $stride)
    }
    return ,$dst
}

# the digits are drawn 30% larger than before
$script:DigitGrowth = 1.30

# Finds the rectangle that contains the really painted pixels of a bitmap.
# The advance width of the text (MeasureString) includes the side bearings
# of the font and is therefore much wider than the digits themselves - only
# the real pixels decide whether the number fits into the icon.
function Get-InkBounds {
    param([System.Drawing.Bitmap]$Bmp)
    $w = $Bmp.Width
    $h = $Bmp.Height
    $rect = New-Object System.Drawing.Rectangle 0, 0, $w, $h
    $data = $Bmp.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $stride = $data.Stride
    $bytes = New-Object byte[] ($stride * $h)
    [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $bytes, 0, $bytes.Length)
    $Bmp.UnlockBits($data)
    $minX = $w; $maxX = -1; $minY = $h; $maxY = -1
    for ($y = 0; $y -lt $h; $y++) {
        $row = $y * $stride
        for ($x = 0; $x -lt $w; $x++) {
            # BGRA - the alpha channel is the last byte of a pixel
            if ($bytes[$row + ($x * 4) + 3] -gt 16) {
                if ($x -lt $minX) { $minX = $x }
                if ($x -gt $maxX) { $maxX = $x }
                if ($y -lt $minY) { $minY = $y }
                if ($y -gt $maxY) { $maxY = $y }
            }
        }
    }
    if ($maxX -lt 0) { return $null }
    return [pscustomobject]@{ MinX = $minX; MinY = $minY; W = ($maxX - $minX + 1); H = ($maxY - $minY + 1) }
}

# Draws the digits on a transparent canvas and returns that canvas.
# The canvas is bigger than the icon, so the pixels of the digits can never
# be cut off while they are measured.
function Draw-Digits {
    param(
        [string]$Digits,
        [double]$FontSize,
        [int]$CanvasSize,
        [System.Drawing.SolidBrush]$Brush
    )
    $bmp = New-Object System.Drawing.Bitmap -ArgumentList $CanvasSize, $CanvasSize, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality

    # The format is created explicitly: the default one wraps the text
    # into two lines as soon as it does not fit, and the digits then end
    # up in the corner of the icon instead of in the middle.
    $sf = New-Object System.Drawing.StringFormat
    $sf.Alignment = [System.Drawing.StringAlignment]::Center
    $sf.LineAlignment = [System.Drawing.StringAlignment]::Center
    $sf.FormatFlags = [System.Drawing.StringFormatFlags]::NoWrap
    $sf.Trimming = [System.Drawing.StringTrimming]::None

    $font = New-Object System.Drawing.Font('Segoe UI', $FontSize, [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
    $rect = New-Object System.Drawing.RectangleF 0, 0, $CanvasSize, $CanvasSize
    $g.DrawString($Digits, $font, $Brush, $rect, $sf)
    $g.Dispose(); $font.Dispose()
    return $bmp
}

function New-RoundPath {
    param([int]$X, [int]$Y, [int]$W, [int]$H, [int]$R)
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = [double]$R * 2
    $p.AddArc($X, $Y, $d, $d, 180, 90)
    $p.AddArc($X + $W - $d, $Y, $d, $d, 270, 90)
    $p.AddArc($X + $W - $d, $Y + $H - $d, $d, $d, 0, 90)
    $p.AddArc($X, $Y + $H - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

# Fills a rounded square into the bitmap.
#
# The square is bigger than the icon: it reaches over the edge on every side
# and the part outside is cut off by the edge of the icon. So the visible
# square is bigger than the icon itself.
#
# Every pixel is covered with 16 sample points, so all four corners come out
# exactly the same. Drawn with GDI+, the arcs land on the pixel grid and the
# rounding of a corner depended on where it landed - the alpha of the corner
# pixels was 0/0/0/88.
function Fill-RoundBadge {
    param(
        [System.Drawing.Bitmap]$Bmp,
        [System.Drawing.Color]$Color,
        [int]$Bleed,
        [int]$Radius
    )
    $w = $Bmp.Width
    $h = $Bmp.Height
    $r = [double]$Radius
    $l = -[double]$Bleed
    $t = -[double]$Bleed
    $rr = $w + [double]$Bleed
    $bb = $h + [double]$Bleed
    $r2 = $r * $r
    for ($y = 0; $y -lt $h; $y++) {
        for ($x = 0; $x -lt $w; $x++) {
            $hits = 0
            for ($sy = 0; $sy -lt 4; $sy++) {
                for ($sx = 0; $sx -lt 4; $sx++) {
                    $px = $x + (($sx + 0.5) / 4.0)
                    $py = $y + (($sy + 0.5) / 4.0)
                    # the centre of the arc of the corner the point is in
                    $cx = $px
                    $cy = $py
                    if ($px -lt ($l + $r)) { $cx = $l + $r }
                    elseif ($px -gt ($rr - $r)) { $cx = $rr - $r }
                    if ($py -lt ($t + $r)) { $cy = $t + $r }
                    elseif ($py -gt ($bb - $r)) { $cy = $bb - $r }
                    $dx = $px - $cx
                    $dy = $py - $cy
                    if ((($dx * $dx) + ($dy * $dy)) -le $r2) { $hits++ }
                }
            }
            if ($hits -gt 0) {
                $alpha = [int][math]::Round(255.0 * $hits / 16.0)
                $Bmp.SetPixel($x, $y, [System.Drawing.Color]::FromArgb($alpha, $Color.R, $Color.G, $Color.B))
            }
        }
    }
}

function Get-TempIconBytes {
    param(
        [string]$Text,
        [string]$Level = 'none',
        [int[]]$Sizes = $script:IconSizes,
        [string]$Style = $script:iconStyle
    )
    $digits = ($Text -replace '[^0-9\-]', '')
    if ($digits.Length -eq 0) { $digits = '--' }
    $n = $digits.Length

    # the smaller the size, the more room the digits need
    if ($n -le 1) { $ratio = 1.00 }
    elseif ($n -eq 2) { $ratio = 0.95 }
    elseif ($n -eq 3) { $ratio = 0.72 }
    else { $ratio = 0.60 }

    if (-not $script:PalettePale.ContainsKey($Level)) { $Level = 'none' }

    # --- the look is chosen in the tray menu --------------------------------
    #   classic - bright digits, no background (the previous look, digits are
    #             30% bigger than in the very first version)
    #   large   - the same idea but the digits use the whole icon and the deep
    #             palette, which also reads well on a light taskbar
    #   square  - rounded square in the temperature colour, white digits
    #   tile    - dark rounded square, bright digits
    $bgColor = $null
    $digitColor = $script:PalettePale[$Level]
    $growth = $script:DigitGrowth
    $tile = $false
    switch ($Style) {
        'large' {
            $digitColor = $script:PaletteDeep[$Level]
            $growth = 0
        }
        'square' {
            $bgColor = $script:PaletteDeep[$Level]
            $digitColor = [System.Drawing.Color]::White
            $growth = 0
            $tile = $true
        }
        'tile' {
            $bgColor = $script:TileColor
            $digitColor = $script:PalettePale[$Level]
            $growth = 0
            $tile = $true
        }
    }

    $brush = New-Object System.Drawing.SolidBrush($digitColor)
    $frames = New-Object System.Collections.ArrayList
    foreach ($size in $Sizes) {
        # the canvas is three times the icon size: the digits are drawn there,
        # measured and afterwards copied into the icon, so that they are
        # centered by their real pixels and never clipped
        $canvas = $size * 3

        # The square the digits have to stay in.
        # The digits must be exactly as big as in the style "large", so the
        # limit is nearly the same there. A tile keeps one pixel of air on
        # every side, otherwise the digits would touch the background.
        # The tile itself fills the whole icon (no inset), so the digits stay
        # inside it even at the largest size.
        $limit = $size - 1
        if ($tile) {
            $margin = 1
            $limit = $size - (2 * $margin)
        }
        if ($limit -lt 6) { $limit = 6 }

        # 1) the font size of the original drawing - the base for the growth
        $startSize = [double]$size * 1.5
        if ($growth -gt 0) {
            $meas = [System.Drawing.Graphics]::FromImage((New-Object System.Drawing.Bitmap 8, 8))
            $sfm = New-Object System.Drawing.StringFormat
            $sfm.FormatFlags = [System.Drawing.StringFormatFlags]::NoWrap
            $baseSize = [double]$size * $ratio
            for ($i = 0; $i -lt 30; $i++) {
                $font = New-Object System.Drawing.Font('Segoe UI', $baseSize, [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
                $m = $meas.MeasureString($digits, $font, [System.Drawing.PointF]::Empty, $sfm)
                $font.Dispose()
                if ($m.Width -le ($size - 1) -and $m.Height -le ($size - 1)) { break }
                $baseSize = $baseSize - 0.5
                if ($baseSize -lt 5) { break }
            }
            $meas.Dispose()
            $startSize = $baseSize * $growth
        }

        # 2) shrink the font until the really painted pixels fit.
        #    One probe is drawn at the nominal size and scaled to the limit -
        #    without that estimate the search starts far too big on large
        #    icon sizes and runs out of steps before it reaches a fitting size.
        $fontSize = $startSize
        $probe = Draw-Digits -Digits $digits -FontSize ([double]$size) -CanvasSize $canvas -Brush $brush
        $probeInk = Get-InkBounds $probe
        if ($probeInk) {
            $sw = [double]$limit / [double]$probeInk.W
            $sh = [double]$limit / [double]$probeInk.H
            $est = [double]$size * [math]::Min($sw, $sh) * 0.99
            if ($est -lt $fontSize) { $fontSize = $est }
        }
        $probe.Dispose()
        if ($fontSize -lt 5) { $fontSize = 5 }
        $bestCanvas = $null
        $bestInk = $null
        # The first fitting size is kept as a reserve: if there is no size
        # with an even leftover, this one is used.
        $firstCanvas = $null
        $firstInk = $null
        for ($i = 0; $i -lt 40; $i++) {
            $test = Draw-Digits -Digits $digits -FontSize $fontSize -CanvasSize $canvas -Brush $brush
            $ink = Get-InkBounds $test
            if ($null -eq $ink) { $test.Dispose(); break }
            if ($ink.W -le $limit -and $ink.H -le $limit) {
                # The digits sit in the middle of the badge, so the gap above
                # them and the gap below them have to be the same. That is only
                # possible when the free space around the digits is even - with
                # an odd number one of the two gaps is always a pixel bigger.
                # The font size is therefore made a little smaller until the
                # free space is even. The digits stay sharp, because they are
                # copied pixel by pixel.
                if ($Style -ne 'square' -or ((($size - $ink.H) % 2) -eq 0)) {
                    $bestCanvas = $test
                    $bestInk = $ink
                    break
                }
                if ($null -eq $firstCanvas) {
                    $firstCanvas = $test
                    $firstInk = $ink
                }
                else { $test.Dispose() }
            }
            else { $test.Dispose() }
            $fontSize = $fontSize - 0.25
            if ($fontSize -lt 5) { break }
        }
        if ($null -eq $bestCanvas) {
            if ($null -ne $firstCanvas) {
                $bestCanvas = $firstCanvas
                $bestInk = $firstInk
            }
            else {
                # nothing fitted: draw smaller, but never bigger than the limit
                $fontSize = [double]$size * 0.6
                if ($fontSize -gt $limit) { $fontSize = [double]$limit }
                $bestCanvas = Draw-Digits -Digits $digits -FontSize $fontSize -CanvasSize $canvas -Brush $brush
                $bestInk = Get-InkBounds $bestCanvas
            }
        }

        # 3) draw the background and copy the digits, centered by their pixels
        $bmp = New-Object System.Drawing.Bitmap -ArgumentList $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.Clear([System.Drawing.Color]::Transparent)
        if ($null -ne $bgColor) {
            # The badge of the style "square" is 20 % bigger than the icon: it
            # reaches a tenth over the edge on every side and the edge of the
            # icon cuts the overflow off. The visible square is therefore
            # bigger and fills the whole slot, and all four corners are
            # exactly the same.
            #
            # The shape is drawn in four times the size and scaled down
            # afterwards. Drawn directly in the small size, the four corners
            # came out different: GDI+ puts the arcs on the pixel grid, so
            # the rounding of a corner depends on where it lands (the alpha
            # of the corner pixels was 0/0/0/88).
            $bleed = 0
            $radius = 0
            if ($Style -eq 'square') {
                # The badge of the style "square" is 20 % bigger than the icon:
                # it reaches a tenth over the edge on every side. The shell
                # cuts the overflow off at the edge of the icon, so the visible
                # square is bigger than before and fills the whole slot.
                $bleed = [int][math]::Round($size * 0.1)
                # The visible rounding of a corner is what is left of the
                # radius of the badge after the edge of the icon has cut it
                # off, so the badge needs the bleed on top of it. The radius
                # is chosen so that the corners stay clearly rounded (about
                # a tenth of the icon is cut off) and the square still fills
                # the whole slot.
                $radius = [int][math]::Round($size * 0.45)
            }
            elseif ($Style -eq 'tile') {
                $radius = [int][math]::Round($size * 0.2)
            }
            if ($radius -lt 2) { $radius = 2 }
            Fill-RoundBadge -Bmp $bmp -Color $bgColor -Bleed $bleed -Radius $radius
            # the digits are drawn in the middle of the badge, so the margin
            # around them stays the same on every side
            if ($bestInk) {
                # The gap above the digits and the gap below them have to be
                # the same. That is only possible when the free space around
                # the digits is even - with an odd number one of the two gaps
                # is always a pixel bigger. The font size was therefore
                # chosen so that the leftover is even.
                $dx = [int][math]::Floor(($size - $bestInk.W) / 2)
                $dy = [int][math]::Floor(($size - $bestInk.H) / 2)
                $dst = New-Object System.Drawing.Rectangle $dx, $dy, $bestInk.W, $bestInk.H
                $src = New-Object System.Drawing.Rectangle $bestInk.MinX, $bestInk.MinY, $bestInk.W, $bestInk.H
                $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
                $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::Half
                $g.DrawImage($bestCanvas, $dst, $src, [System.Drawing.GraphicsUnit]::Pixel)
            }
            $g.Dispose()
            $bestCanvas.Dispose()
            [void]$frames.Add([pscustomobject]@{ Size = $size; Bytes = (Get-DibBytes $bmp) })
            $bmp.Dispose()
            continue
        }
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::Half
        if ($bestInk) {
            $dx = [int][math]::Floor(($size - $bestInk.W) / 2)
            $dy = [int][math]::Floor(($size - $bestInk.H) / 2)
            $dst = New-Object System.Drawing.Rectangle $dx, $dy, $bestInk.W, $bestInk.H
            $src = New-Object System.Drawing.Rectangle $bestInk.MinX, $bestInk.MinY, $bestInk.W, $bestInk.H
            $g.DrawImage($bestCanvas, $dst, $src, [System.Drawing.GraphicsUnit]::Pixel)
        }
        $g.Dispose()
        $bestCanvas.Dispose()

        [void]$frames.Add([pscustomobject]@{ Size = $size; Bytes = (Get-DibBytes $bmp) })
        $bmp.Dispose()
    }
    $brush.Dispose()

    $ms = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter($ms)
    $bw.Write([UInt16]0)                 # reserved
    $bw.Write([UInt16]1)                 # type: icon
    $bw.Write([UInt16]$Sizes.Count)

    $entries = New-Object System.Collections.ArrayList
    $offset = 6 + (16 * $Sizes.Count)
    foreach ($fr in $frames) {
        $maskStride = (([int]$fr.Size + 31) -band -32) / 8
        $total = 40 + $fr.Bytes.Length + ($maskStride * $fr.Size)
        [void]$entries.Add([pscustomobject]@{
            Size = $fr.Size; Offset = $offset; Total = $total; MaskStride = $maskStride
        })
        $offset += $total
    }

    # ICONDIRENTRY: width, height, colors, reserved, planes, bitcount, size, offset
    foreach ($e in $entries) {
        $dim = 0
        if ($e.Size -lt 256) { $dim = $e.Size }
        $bw.Write([Byte]$dim)
        $bw.Write([Byte]$dim)
        $bw.Write([Byte]0)
        $bw.Write([Byte]0)
        $bw.Write([UInt16]1)
        $bw.Write([UInt16]32)
        $bw.Write([UInt32]$e.Total)
        $bw.Write([UInt32]$e.Offset)
    }

    # the images themselves: BITMAPINFOHEADER (height doubled for the mask),
    # the BGRA pixels and an empty AND mask
    foreach ($e in $entries) {
        $bytes = $null
        foreach ($fr in $frames) { if ($fr.Size -eq $e.Size) { $bytes = $fr.Bytes } }
        $bw.Write([UInt32]40)             # biSize
        $bw.Write([Int32]$e.Size)         # biWidth
        $bw.Write([Int32]($e.Size * 2))   # biHeight (XOR + AND)
        $bw.Write([UInt16]1)              # biPlanes
        $bw.Write([UInt16]32)             # biBitCount
        $bw.Write([UInt32]0)              # biCompression: BI_RGB
        $bw.Write([UInt32]$bytes.Length)  # biSizeImage
        $bw.Write([Int32]0)
        $bw.Write([Int32]0)
        $bw.Write([UInt32]0)
        $bw.Write([UInt32]0)
        $bw.Write($bytes)
        $bw.Write((New-Object byte[] ($e.MaskStride * $e.Size)))
    }

    $bw.Flush()
    $result = $ms.ToArray()
    $bw.Dispose(); $ms.Dispose()
    return ,$result
}

function New-TempIcon {
    param(
        [string]$Text,
        [string]$Level = 'none',
        [int[]]$Sizes = @($script:IconSize)
    )
    $bytes = Get-TempIconBytes -Text $Text -Level $Level -Sizes $Sizes
    $ms = New-Object System.IO.MemoryStream(,$bytes)
    $icon = New-Object System.Drawing.Icon($ms)
    $ms.Dispose()
    return $icon
}

# Assign a new icon and get rid of the previous one. The shell keeps its own
# copy of the icon, but the GDI handle has to be released, otherwise every
# temperature change would leak one handle.
function Set-TempIcon {
    param(
        [string]$Text,
        [string]$Level = 'none'
    )
    $key = "$Text|$Level|$script:iconStyle"
    if ($script:iconKey -eq $key) { return }
    try {
        $new = New-TempIcon $Text $Level
        $old = $icon.Icon
        $icon.Icon = $new
        # only icons created by this script are disposed - the initial
        # SystemIcons.Application is a shared instance
        if ($script:ownIcon -and $old) { try { $old.Dispose() } catch { } }
        $script:ownIcon = $true
        $script:iconKey = $key
    } catch {
        Write-Log ("Icon error: " + $_.Exception.Message)
    }
}

# --- colours ------------------------------------------------------------------
# Two palettes. The pale one is bright and was used for the classic look, it
# works on the dark taskbar but almost disappears on the light one. The deep
# one is darker and keeps a readable contrast on both taskbars.
$script:PalettePale = @{
    ok   = [System.Drawing.Color]::FromArgb(90, 200, 120)
    warn = [System.Drawing.Color]::FromArgb(235, 190, 60)
    hot  = [System.Drawing.Color]::FromArgb(240, 80, 70)
    none = [System.Drawing.Color]::FromArgb(120, 120, 120)
}
$script:PaletteDeep = @{
    ok   = [System.Drawing.Color]::FromArgb(0, 150, 60)
    warn = [System.Drawing.Color]::FromArgb(170, 100, 0)
    hot  = [System.Drawing.Color]::FromArgb(200, 40, 40)
    none = [System.Drawing.Color]::FromArgb(100, 100, 100)
}
# background of the "tile" style
$script:TileColor = [System.Drawing.Color]::FromArgb(42, 42, 42)

# The level decides the colour only - the exact shade depends on the style.
function Get-TempLevel {
    param($Value)
    if ($null -eq $Value -or $Value -lt 0) { return 'none' }
    if ($Value -ge 85) { return 'hot' }
    if ($Value -ge 70) { return 'warn' }
    return 'ok'
}

# --- keep the icon in the visible part of the notification area ---------------
# Windows 11 hides new notification icons behind the overflow chevron and
# stores the "always show" flag per icon under
# HKCU\Control Panel\NotifyIconSettings\<hash>. The hash depends on the
# executable path, so it is different on every machine - look it up here
# instead of hardcoding it. This makes the tray portable to other PCs.
function Set-IconPromoted {
    try {
        $base = 'HKCU:\Control Panel\NotifyIconSettings'
        if (-not (Test-Path $base)) { return }
        foreach ($k in (Get-ChildItem $base -ErrorAction SilentlyContinue)) {
            $p = Get-ItemProperty $k.PSPath -ErrorAction SilentlyContinue
            if ($p.ExecutablePath -and $p.ExecutablePath -like '*powershell.exe') {
                if ($p.IsPromoted -ne 1) {
                    Set-ItemProperty -Path $k.PSPath -Name 'IsPromoted' -Value 1 -Type DWord -ErrorAction SilentlyContinue
                    Write-Log "Promoted icon visible: $($k.PSChildName)"
                }
            }
        }
    } catch { }
}

# --- application identity -----------------------------------------------------
# Without this, Windows shows every notification as "Windows PowerShell".
# Giving the process its own AppUserModelID makes the balloon show the
# application name and our own icon instead.
$appId = 'Temperature.Monitor'
$icoPath = Join-Path $root 'sensor.ico'

# The notification icon uses the same look as the tray icon, so it is
# regenerated whenever the style changes.
function Update-NotificationIcon {
    try {
        # a multi-resolution .ico: the shell picks the layer that matches the
        # display scaling, so the notification icon is sharp as well
        $icoBytes = Get-TempIconBytes -Text '45' -Level 'ok' -Sizes $script:IconSizes
        [System.IO.File]::WriteAllBytes($icoPath, $icoBytes)
    } catch {
        Write-Log ("Icon file error: " + $_.Exception.Message)
    }
}

try {
    Update-NotificationIcon
    $idKey = "HKCU:\Software\Classes\AppUserModelId\$appId"
    if (-not (Test-Path $idKey)) { New-Item -Path $idKey -Force | Out-Null }
    Set-ItemProperty -Path $idKey -Name 'DisplayName' -Value $labels.appName
    Set-ItemProperty -Path $idKey -Name 'IconUri' -Value $icoPath
    [Win32.Native]::SetCurrentProcessExplicitAppUserModelID($appId) | Out-Null
    Write-Log "AppUserModelID set: $appId"
} catch {
    Write-Log ("AppUserModelID failed: " + $_.Exception.Message)
}

# --- the sensors ---------------------------------------------------------------
# The functions live in a text block because the collector runs in its own
# runspace, which has its own scope and does not see the functions of the
# main script.
$collectorText = @'
# The temperature of the system. There are two Windows ways to read it:
#   1. Win32_PerfFormattedData_Counters_ThermalZoneInformation
#   2. MSAcpi_ThermalZoneTemperature (root\wmi)
# The counter is the primary source: it is fast, it needs no administrator
# rights and the kernel keeps it up to date. The WMI class needs
# administrator rights and on some laptops it freezes on an old value (it
# was seen stuck at 1 C while the counter showed 48 C), so it is only used
# when the counter is missing.
function Get-ThermalZone {
    $result = @()
    try {
        $z = @(Get-CimInstance -ClassName Win32_PerfFormattedData_Counters_ThermalZoneInformation -ErrorAction SilentlyContinue)
        foreach ($x in @($z)) {
            if ($null -eq $x.HighPrecisionTemperature) { continue }
            $celsius = [math]::Round((([double]$x.HighPrecisionTemperature / 10.0) - 273.15), 1)
            # a real temperature of a running laptop is between 5 and 120 C
            if ($celsius -lt 5 -or $celsius -gt 120) { continue }
            $result += [pscustomobject]@{
                name  = [string]$x.Name
                value = $celsius
            }
        }
    } catch { }

    if ($result.Count -gt 0) { return $result }

    # the WMI class as a fallback
    try {
        $w = @(Get-CimInstance -Namespace root/wmi -ClassName MSAcpi_ThermalZoneTemperature -ErrorAction SilentlyContinue)
        foreach ($x in @($w)) {
            if ($null -eq $x.CurrentTemperature) { continue }
            $celsius = [math]::Round((([double]$x.CurrentTemperature / 10) - 273.15), 1)
            if ($celsius -lt 5 -or $celsius -gt 120) { continue }
            $result += [pscustomobject]@{
                name  = [string]$x.InstanceName
                value = $celsius
            }
        }
    } catch { }

    return $result
}

# The temperature of the disk. The Storage module is a part of Windows.
# Get-StorageReliabilityCounter reads the SMART data of the disk - the
# temperature, the wear and the number of the errors. Windows does not
# publish the temperature of the disk anywhere else, and the module only
# answers with administrator rights.
function Get-DiskTemperature {
    $result = @()
    try {
        $disks = @(Get-PhysicalDisk -ErrorAction SilentlyContinue)
    } catch { $disks = @() }

    foreach ($d in $disks) {
        $counters = $null
        try { $counters = $d | Get-StorageReliabilityCounter -ErrorAction SilentlyContinue } catch { }
        if ($null -ne $counters -and $null -ne $counters.Temperature) {
            $result += [pscustomobject]@{
                name  = [string]$d.FriendlyName
                value = [double]$counters.Temperature
            }
        }
    }
    return $result
}

# --- the temperature of the video card -----------------------------------------
# Windows does not publish the temperature of the GPU in any of its own
# counters: the GPU counter sets carry only the load and the memory usage,
# and the thermal counter sets know nothing about the video card. The only
# source is the driver of the card itself:
#   NVIDIA - the NVML library (nvml.dll), a part of the driver
#   AMD    - amd-smi.exe, also a part of the driver
# Nothing is added to this folder: those files are used only if the driver has
# installed them already.
#
# Every source is tried once. A source that does not work is switched off, so
# a machine without such a card never pays for the attempts again.

# the state of the sources: 0 = not tried yet, 1 = works, 2 = useless
# a hashtable is used because the functions live in the collector runspace,
# which has its own scope
$script:gpuState = @{
    nvml    = 0
    smi     = 0
    amd     = 0
    amdOk   = $false
    hasAmd  = $false
    cards   = $null
    tools   = @{}
    lib     = [IntPtr]::Zero
    init    = $null
    shutdown = $null
    getCount = $null
    getHandle = $null
    getTemp = $null
    getName = $null
}

# amd-smi.exe starts a child process that asks for administrator rights.
# Without them the tool hangs or asks the user, so it is only used when the
# tray already runs with those rights.
try {
    $gid = [Security.Principal.WindowsIdentity]::GetCurrent()
    $gpr = New-Object Security.Principal.WindowsPrincipal($gid)
    $script:gpuState.amdOk = $gpr.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
} catch { $script:gpuState.amdOk = $false }

# Is there an AMD card at all? The names of the cards are read once: they do
# not change while the computer is running.
function Test-GpuHasAmdCard {
    if ($null -ne $script:gpuState.cards) { return $script:gpuState.hasAmd }
    $names = @()
    try {
        $names = @(Get-CimInstance Win32_VideoController -ErrorAction SilentlyContinue |
                   ForEach-Object { [string]$_.Name })
    } catch { }
    $script:gpuState.cards = $names
    $script:gpuState.hasAmd = $false
    foreach ($n in $names) {
        if ($n -match '(?i)amd|radeon') { $script:gpuState.hasAmd = $true; break }
    }
    return $script:gpuState.hasAmd
}

# The file of a driver tool. The driver store is searched as well: with the
# modern drivers the file lies there and not in the system folder.
function Find-GpuToolFile {
    param([string]$Name)
    if ($script:gpuState.tools.ContainsKey($Name)) { return $script:gpuState.tools[$Name] }

    $found = $null
    $win = $env:SystemRoot
    $paths = @()
    if ($win) { $paths += (Join-Path $win "System32\$Name") }
    if ($env:ProgramFiles) { $paths += (Join-Path $env:ProgramFiles "NVIDIA Corporation\NVSMI\$Name") }
    if (${env:ProgramFiles(x86)}) { $paths += (Join-Path ${env:ProgramFiles(x86)} "NVIDIA Corporation\NVSMI\$Name") }
    foreach ($p in $paths) {
        try { if (Test-Path -LiteralPath $p) { $found = $p; break } } catch { }
    }
    if (-not $found) {
        try {
            $cmd = Get-Command $Name -ErrorAction SilentlyContinue
            if ($cmd -and $cmd.Source) {
                try { if (Test-Path -LiteralPath $cmd.Source) { $found = $cmd.Source } } catch { }
            }
        } catch { }
    }
    if (-not $found -and $win) {
        try {
            $store = Join-Path $win 'System32\DriverStore\FileRepository'
            if (Test-Path -LiteralPath $store) {
                foreach ($d in @(Get-ChildItem -LiteralPath $store -Directory -ErrorAction SilentlyContinue)) {
                    if ($d.Name -notlike 'nv*' -and $d.Name -notlike 'amd*') { continue }
                    $p = Join-Path $d.FullName $Name
                    try { if (Test-Path -LiteralPath $p) { $found = $p; break } } catch { }
                }
            }
        } catch { }
    }

    $script:gpuState.tools[$Name] = $found
    return $found
}

# A tool of the driver is started without a window and with a time limit, so
# a hanging tool cannot block the tray.
function Invoke-GpuTool {
    param([string]$Path, [string[]]$Arguments, [int]$TimeoutMs = 5000)
    $out = ''
    try {
        # Windows quotes the arguments with double quotes only - a single
        # quote would be passed to the program as a normal character
        $parts = @()
        foreach ($a in $Arguments) {
            if ($a -match '[\s"]') { $parts += ('"' + ($a -replace '"', '\"') + '"') }
            else { $parts += $a }
        }
        $psi = New-Object System.Diagnostics.ProcessStartInfo
        $psi.FileName = $Path
        $psi.Arguments = ($parts -join ' ')
        $psi.UseShellExecute = $false
        $psi.CreateNoWindow = $true
        $psi.WindowStyle = [System.Diagnostics.ProcessWindowStyle]::Hidden
        $psi.RedirectStandardOutput = $true
        $psi.RedirectStandardError = $true
        $psi.RedirectStandardInput = $true
        $proc = New-Object System.Diagnostics.Process
        $proc.StartInfo = $psi
        [void]$proc.Start()
        # the input is closed at once, so a tool that waits for an answer
        # does not hang until the time limit
        try { $proc.StandardInput.Close() } catch { }
        # the output is read in the background: a tool that writes a lot would
        # fill the buffer and block itself
        $task = $proc.StandardOutput.ReadToEndAsync()
        $errTask = $proc.StandardError.ReadToEndAsync()
        if (-not $proc.WaitForExit($TimeoutMs)) {
            try { $proc.Kill() } catch { }
            try { $proc.WaitForExit(2000) } catch { }
            try { $proc.Dispose() } catch { }
            return ''
        }
        # a child process of the tool can keep the pipe open, so the result
        # is only taken when the reading is really finished
        try { if ($task.Wait(3000)) { $out = $task.Result } } catch { $out = '' }
        try { $null = $errTask.Wait(500) } catch { }
        try { $proc.Dispose() } catch { }
    } catch { }
    return $out
}

# The NVML library of the NVIDIA driver. It is loaded by its full path, so
# the old driver versions (NVSMI folder) and the modern ones (system folder
# or driver store) are found as well.
function Initialize-GpuNvml {
    if ($script:gpuState.nvml -ne 0) { return ($script:gpuState.nvml -eq 1) }
    $script:gpuState.nvml = 2

    try {
        if (-not ('NvmlBridge' -as [type])) {
            # a double quoted here string is used on purpose: a single quoted
            # one would end the block of the collector that holds this code
            Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;

public delegate int NvmlInitFunc();
public delegate int NvmlShutdownFunc();
public delegate int NvmlGetCountFunc(out uint count);
public delegate int NvmlGetHandleFunc(uint index, out IntPtr device);
public delegate int NvmlGetTempFunc(IntPtr device, int sensor, out uint temp);
public delegate int NvmlGetNameFunc(IntPtr device, [Out] byte[] name, uint length);

public class NvmlBridge
{
    [DllImport("kernel32.dll", EntryPoint = "LoadLibraryExW", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr LoadLibraryEx(string file, IntPtr reserved, uint flags);

    [DllImport("kernel32.dll", EntryPoint = "GetProcAddress", CharSet = CharSet.Ansi, SetLastError = true)]
    public static extern IntPtr GetProcAddress(IntPtr module, string name);
}
"@
        }
    } catch { return $false }

    $dll = Find-GpuToolFile 'nvml.dll'
    if (-not $dll) { return $false }

    try {
        # 8 = LOAD_WITH_ALTERED_SEARCH_PATH: the own dependencies of the
        # library are looked up in its folder
        $h = [NvmlBridge]::LoadLibraryEx($dll, [IntPtr]::Zero, 8)
        if ($h -eq [IntPtr]::Zero) { return $false }
        $script:gpuState.lib = $h

        $pInit = [NvmlBridge]::GetProcAddress($h, 'nvmlInit_v2')
        if ($pInit -eq [IntPtr]::Zero) { $pInit = [NvmlBridge]::GetProcAddress($h, 'nvmlInit') }
        $pCount = [NvmlBridge]::GetProcAddress($h, 'nvmlDeviceGetCount_v2')
        if ($pCount -eq [IntPtr]::Zero) { $pCount = [NvmlBridge]::GetProcAddress($h, 'nvmlDeviceGetCount') }
        $pHandle = [NvmlBridge]::GetProcAddress($h, 'nvmlDeviceGetHandleByIndex_v2')
        if ($pHandle -eq [IntPtr]::Zero) { $pHandle = [NvmlBridge]::GetProcAddress($h, 'nvmlDeviceGetHandleByIndex') }
        $pTemp = [NvmlBridge]::GetProcAddress($h, 'nvmlDeviceGetTemperature')
        $pName = [NvmlBridge]::GetProcAddress($h, 'nvmlDeviceGetName')
        if ($pInit -eq [IntPtr]::Zero -or $pCount -eq [IntPtr]::Zero -or
            $pHandle -eq [IntPtr]::Zero -or $pTemp -eq [IntPtr]::Zero) {
            return $false
        }

        $script:gpuState.init = [System.Runtime.InteropServices.Marshal]::GetDelegateForFunctionPointer($pInit, [type]'NvmlInitFunc')
        $script:gpuState.getCount = [System.Runtime.InteropServices.Marshal]::GetDelegateForFunctionPointer($pCount, [type]'NvmlGetCountFunc')
        $script:gpuState.getHandle = [System.Runtime.InteropServices.Marshal]::GetDelegateForFunctionPointer($pHandle, [type]'NvmlGetHandleFunc')
        $script:gpuState.getTemp = [System.Runtime.InteropServices.Marshal]::GetDelegateForFunctionPointer($pTemp, [type]'NvmlGetTempFunc')
        if ($pName -ne [IntPtr]::Zero) {
            $script:gpuState.getName = [System.Runtime.InteropServices.Marshal]::GetDelegateForFunctionPointer($pName, [type]'NvmlGetNameFunc')
        }
        $pShutdown = [NvmlBridge]::GetProcAddress($h, 'nvmlShutdown')
        if ($pShutdown -ne [IntPtr]::Zero) {
            $script:gpuState.shutdown = [System.Runtime.InteropServices.Marshal]::GetDelegateForFunctionPointer($pShutdown, [type]'NvmlShutdownFunc')
        }

        if ($script:gpuState.init.Invoke() -ne 0) { return $false }
        $script:gpuState.nvml = 1
        return $true
    } catch {
        return $false
    }
}

function Get-GpuNvml {
    if (-not (Initialize-GpuNvml)) { return @() }
    $result = @()
    try {
        $count = [uint32]0
        if ($script:gpuState.getCount.Invoke([ref]$count) -ne 0) { return @() }
        for ($i = 0; $i -lt [int]$count; $i++) {
            $dev = [IntPtr]::Zero
            if ($script:gpuState.getHandle.Invoke([uint32]$i, [ref]$dev) -ne 0) { continue }
            $temp = [uint32]0
            # 0 = the temperature of the chip itself
            if ($script:gpuState.getTemp.Invoke($dev, 0, [ref]$temp) -ne 0) { continue }
            $c = [int]$temp
            if ($c -lt 5 -or $c -gt 120) { continue }
            $name = ''
            if ($null -ne $script:gpuState.getName) {
                try {
                    # the buffer must be big enough for the longest name
                    $buf = New-Object byte[] 96
                    if ($script:gpuState.getName.Invoke($dev, $buf, [uint32]$buf.Length) -eq 0) {
                        $text = [System.Text.Encoding]::ASCII.GetString($buf)
                        # the name is a string that ends with a null byte
                        $z = $text.IndexOf([char]0)
                        if ($z -ge 0) { $text = $text.Substring(0, $z) }
                        $name = $text.Trim()
                    }
                } catch { }
            }
            $result += [pscustomobject]@{
                name  = $name
                value = [double]$c
            }
        }
    } catch { }
    return $result
}

# The fallback for the NVIDIA cards: nvidia-smi.exe is a part of the driver
# too and it prints the temperatures as a simple list.
function Get-GpuNvidiaSmi {
    if ($script:gpuState.smi -eq 2) { return @() }
    $exe = Find-GpuToolFile 'nvidia-smi.exe'
    if (-not $exe) { $script:gpuState.smi = 2; return @() }

    $out = Invoke-GpuTool $exe @('--query-gpu=name,temperature.gpu', '--format=csv,noheader,nounits') 5000
    if (-not $out) { $script:gpuState.smi = 2; return @() }

    $result = @()
    foreach ($line in ($out -split "`r?`n")) {
        $line = $line.Trim()
        if (-not $line) { continue }
        $parts = $line.Split(',')
        if ($parts.Count -lt 2) { continue }
        $name = $parts[0].Trim()
        $t = 0
        if (-not [int]::TryParse($parts[$parts.Count - 1].Trim(), [ref]$t)) { continue }
        if ($t -lt 5 -or $t -gt 120) { continue }
        $result += [pscustomobject]@{
            name  = $name
            value = [double]$t
        }
    }
    if ($result.Count -eq 0) { $script:gpuState.smi = 2; return @() }
    $script:gpuState.smi = 1
    return $result
}

# The number of a property of a parsed json.
function Get-JsonNumber {
    param($Obj, [string[]]$Paths)
    foreach ($path in $Paths) {
        $cur = $Obj
        $ok = $true
        foreach ($seg in ($path -split '\.')) {
            if ($null -eq $cur) { $ok = $false; break }
            $prop = $cur.PSObject.Properties[$seg]
            if ($null -eq $prop) { $ok = $false; break }
            $cur = $prop.Value
        }
        if ($ok -and $cur -is [ValueType]) { return [double]$cur }
    }
    return $null
}

# The fallback for the AMD cards: amd-smi.exe is a part of the driver. On
# Windows it does not always answer, so it is tried only once and only with
# administrator rights (it starts a child process that asks for them).
function Get-GpuAmdSmi {
    if ($script:gpuState.amd -eq 2) { return @() }
    if (-not $script:gpuState.amdOk) { return @() }
    # no AMD card - the tool is not even looked for
    if (-not (Test-GpuHasAmdCard)) { return @() }
    $exe = Find-GpuToolFile 'amd-smi.exe'
    if (-not $exe) { $script:gpuState.amd = 2; return @() }

    $out = Invoke-GpuTool $exe @('metric', '-t') 8000
    if (-not $out) { $script:gpuState.amd = 2; return @() }

    $text = $out.Trim()
    $first = $text.IndexOf('{')
    $last = $text.LastIndexOf('}')
    if ($first -lt 0 -or $last -le $first) { $script:gpuState.amd = 2; return @() }
    $text = $text.Substring($first, ($last - $first + 1))

    $parsed = $null
    try { $parsed = $text | ConvertFrom-Json } catch { }
    if ($null -eq $parsed) { $script:gpuState.amd = 2; return @() }
    if ($parsed -is [System.Array]) {
        if ($parsed.Count -eq 0) { $script:gpuState.amd = 2; return @() }
        $parsed = $parsed[0]
    }

    $t = Get-JsonNumber $parsed @(
        'temperature.edge.temperature', 'temperature.hotspot.temperature',
        'temperature.mem.temperature', 'temperature.junction.temperature',
        'temperature.temperature', 'temperature', 'edge.temperature'
    )
    if ($null -eq $t) { $script:gpuState.amd = 2; return @() }
    if ($t -lt 5 -or $t -gt 120) { $script:gpuState.amd = 2; return @() }

    $script:gpuState.amd = 1
    return @([pscustomobject]@{
        name  = 'AMD'
        value = [double]$t
    })
}

# All the cards that report a temperature.
function Get-GpuTemperature {
    $result = @()
    try { $result = @(Get-GpuNvml) } catch { }
    if ($result.Count -gt 0) { return $result }
    try { $result = @(Get-GpuNvidiaSmi) } catch { }
    if ($result.Count -gt 0) { return $result }
    try { $result = @(Get-GpuAmdSmi) } catch { }
    return $result
}

# The card that is shown: the hottest one.
function Select-GpuReading {
    param($List)
    $best = $null
    foreach ($g in @($List)) {
        if ($null -eq $g) { continue }
        if ($null -eq $best -or $g.value -gt $best.value) { $best = $g }
    }
    return $best
}
'@

# the same functions for the main thread (used when the background collector
# could not be started)
try { Invoke-Expression $collectorText } catch { Write-Log ('Collector init ERROR: ' + $_.Exception.Message) }

# --- the background collector -------------------------------------------------
# The disk query takes about two seconds the first time. Doing that in the
# UI thread would freeze the icon, so a runspace collects the data and the
# UI only reads the result.
$cache = [hashtable]::Synchronized(@{})
$cache['cpu'] = $null
$cache['ssd'] = $null
$cache['gpu'] = $null
$cache['gpuName'] = $null
$cache['gpuCards'] = @()
$cache['error'] = $null
$script:cache = $cache

$collectorScript = @'
param($cache, $funcs, $pollSeconds)
$funcs | Invoke-Expression
# The names of the video cards are read once: they do not change while the
# computer is running. The query is slow, so it is done here, in the
# background, and not in the thread of the menu.
try {
    $cards = @(Get-CimInstance Win32_VideoController -ErrorAction SilentlyContinue |
               ForEach-Object { [string]$_.Name } | Where-Object { $_ })
    $cache['gpuCards'] = $cards
} catch { }
while ($true) {
    # Every sensor is stored right after it was read, so a slow source
    # (a driver tool that hangs) never delays the other values.
    try {
        $zones = @(Get-ThermalZone)
        if ($zones.Count -gt 0) { $cache['cpu'] = $zones[0].value }
    } catch {
        $cache['error'] = $_.Exception.Message
    }
    try {
        $disks = @(Get-DiskTemperature)
        if ($disks.Count -gt 0) { $cache['ssd'] = $disks[0].value }
    } catch {
        $cache['error'] = $_.Exception.Message
    }
    try {
        $best = Select-GpuReading @(Get-GpuTemperature)
        if ($null -ne $best) {
            $cache['gpu'] = $best.value
            $cache['gpuName'] = [string]$best.name
        }
        else {
            $cache['gpu'] = $null
            $cache['gpuName'] = $null
        }
    } catch {
        $cache['error'] = $_.Exception.Message
    }
    Start-Sleep -Seconds $pollSeconds
}
'@

$script:noCollector = $false
try {
    $runspace = [runspacefactory]::CreateRunspace()
    $runspace.ApartmentState = 'MTA'
    $runspace.ThreadOptions = 'ReuseThread'
    $runspace.Open()
    $collector = [powershell]::Create()
    $collector.Runspace = $runspace
    [void]$collector.AddScript($collectorScript)
    [void]$collector.AddArgument($cache)
    [void]$collector.AddArgument($collectorText)
    [void]$collector.AddArgument($PollSeconds)
    [void]$collector.BeginInvoke()
    Write-Log 'Background collector started'
} catch {
    Write-Log ('Collector ERROR: ' + $_.Exception.Message)
    $script:noCollector = $true
}

# --- notify icon --------------------------------------------------------------
$icon = New-Object System.Windows.Forms.NotifyIcon
$icon.Icon = [System.Drawing.SystemIcons]::Application
$icon.Visible = $true
$icon.Text = 'Temp'

# --- the Fluent Design look of the menu ------------------------------------------
# The menu is drawn by a custom renderer: a light surface, thin separators,
# rounded corners, simple line icons and a quiet blue highlight for the item
# under the cursor. Only the standard library of Windows is used, no extra
# files are needed.
if (-not ('FluentMenu' -as [type])) {
    # The references to the drawing and the forms are needed: by default
    # Add-Type only knows the core library. The full paths are used: the
    # short names would point to an old copy of the assemblies.
    $drawAsm = [System.Drawing.Rectangle].Assembly.Location
    $formAsm = [System.Windows.Forms.ToolStrip].Assembly.Location
    Add-Type -ReferencedAssemblies $drawAsm, $formAsm -TypeDefinition @"
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// The colors of the menu - a quiet, light Fluent surface.
public sealed class FluentColorTable : ProfessionalColorTable
{
    public override Color ToolStripDropDownBackground { get { return Color.FromArgb(249, 249, 249); } }
    public override Color MenuBorder { get { return Color.FromArgb(228, 228, 228); } }
    // The frame around the item under the cursor is not wanted: the soft blue
    // background is enough.
    public override Color MenuItemBorder { get { return Color.FromArgb(233, 240, 250); } }
    public override Color MenuItemSelected { get { return Color.FromArgb(233, 240, 250); } }
    public override Color MenuItemSelectedGradientBegin { get { return Color.FromArgb(233, 240, 250); } }
    public override Color MenuItemSelectedGradientEnd { get { return Color.FromArgb(233, 240, 250); } }
    public override Color MenuItemPressedGradientBegin { get { return Color.FromArgb(240, 245, 251); } }
    public override Color MenuItemPressedGradientEnd { get { return Color.FromArgb(240, 245, 251); } }
    public override Color ImageMarginGradientBegin { get { return Color.FromArgb(249, 249, 249); } }
    public override Color ImageMarginGradientMiddle { get { return Color.FromArgb(249, 249, 249); } }
    public override Color ImageMarginGradientEnd { get { return Color.FromArgb(249, 249, 249); } }
    public override Color SeparatorDark { get { return Color.FromArgb(235, 235, 235); } }
    public override Color SeparatorLight { get { return Color.FromArgb(249, 249, 249); } }
    public override Color ToolStripBorder { get { return Color.FromArgb(228, 228, 228); } }
}

// The renderer of the menu.
public sealed class FluentMenuRenderer : ToolStripProfessionalRenderer
{
    // The width of the empty column in front of the picture of an item. The
    // mark of a chosen item goes into it.
    public const int CheckGap = 12;

    public static readonly Color Surface = Color.FromArgb(249, 249, 249);
    public static readonly Color Border = Color.FromArgb(228, 228, 228);
    public static readonly Color Text = Color.FromArgb(43, 43, 43);
    public static readonly Color TextMuted = Color.FromArgb(150, 150, 150);
    public static readonly Color TextStrong = Color.FromArgb(31, 31, 31);
    public static readonly Color Accent = Color.FromArgb(0, 95, 184);
    public static readonly Color AccentSoft = Color.FromArgb(233, 240, 250);
    public static readonly Color Line = Color.FromArgb(235, 235, 235);
    public static readonly Color Arrow = Color.FromArgb(120, 120, 120);

    public FluentMenuRenderer() : base(new FluentColorTable()) { }

    // A rectangle with rounded corners.
    public static GraphicsPath RoundedPath(Rectangle r, int radius) {
        GraphicsPath p = new GraphicsPath();
        int d = radius * 2;
        if (r.Width < d) d = r.Width;
        if (r.Height < d) d = r.Height;
        if (d <= 0) { p.AddRectangle(r); return p; }
        p.AddArc(r.Left, r.Top, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static GraphicsPath RoundedPathF(RectangleF r, float radius) {
        GraphicsPath p = new GraphicsPath();
        float d = radius * 2f;
        if (r.Width < d) d = r.Width;
        if (r.Height < d) d = r.Height;
        if (d <= 0f) { p.AddRectangle(r); return p; }
        p.AddArc(r.Left, r.Top, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    // The surface of the menu: light, with rounded corners.
    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) {
        Rectangle r = e.ToolStrip.ClientRectangle;
        if (r.Width < 2 || r.Height < 2) return;
        using (GraphicsPath p = RoundedPath(new Rectangle(0, 0, r.Width, r.Height), 8))
        using (SolidBrush b = new SolidBrush(Surface)) {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.FillPath(b, p);
        }
    }

    // A thin line around the menu, following the rounded corners.
    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) {
        Rectangle r = e.ToolStrip.ClientRectangle;
        if (r.Width < 4 || r.Height < 4) return;
        using (GraphicsPath p = RoundedPath(new Rectangle(0, 0, r.Width - 1, r.Height - 1), 8))
        using (Pen pen = new Pen(Border, 1f)) {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.DrawPath(pen, p);
        }
    }

    // The item under the cursor gets a soft blue background.
    //
    // The place of the item is the origin of the drawing: the bounds of the
    // item are the ones of the menu, but here everything is counted from the
    // left upper corner of the item.
    //
    // The frame around the item is not wanted. Windows Forms draws it in the
    // same method, so the frame is covered by the soft blue background.
    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e) {
        if (!e.Item.Enabled || !e.Item.Selected) return;
        Rectangle h = new Rectangle(3, 1, e.Item.Width - 6, e.Item.Height - 2);
        if (h.Width < 4 || h.Height < 4) return;
        using (GraphicsPath p = RoundedPath(h, 4))
        using (SolidBrush b = new SolidBrush(AccentSoft)) {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.FillPath(b, p);
        }
    }

    // The blue frame around the item under the cursor is not wanted: the
    // soft blue background is enough. The frame is drawn by Windows Forms
    // itself, in the colour "MenuItemBorder" of the colour table.
    protected override void OnRenderItemBackground(ToolStripItemRenderEventArgs e) {
        // The background of the item is drawn by OnRenderMenuItemBackground.
        // The method of the base class would draw the frame of the item.
    }

    // The text: dark, blue when the item is under the cursor.
    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) {
        ToolStripItem item = e.Item;
        Color color = Text;
        // The status line is a disabled item, but it has to be read well: it
        // shows the state of the sensors.
        bool isStatus = (item.Name == "status");
        if (item is ToolStripLabel || isStatus) color = TextStrong;
        if (!item.Enabled && !isStatus) color = TextMuted;
        else if (item.Selected) color = Accent;
        string text = e.Text;
        // The ampersand of the shortcut is not shown as a letter.
        int amp = text.IndexOf('&');
        if (amp >= 0) text = text.Remove(amp, 1);
        TextRenderer.DrawText(e.Graphics, text, item.Font, e.TextRectangle, color,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
            TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine |
            TextFormatFlags.EndEllipsis);
    }

    // A thin separator with a small indent.
    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e) {
        Rectangle r = e.Item.Bounds;
        int y = r.Top + (r.Height / 2);
        int x1 = r.Left + 28;
        int x2 = r.Right - 10;
        if (x2 <= x1) return;
        using (Pen pen = new Pen(Line, 1f)) {
            e.Graphics.DrawLine(pen, x1, y, x2, y);
        }
    }

    // A small chevron instead of the arrow of the old menu.
    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) {
        // Only the items with a submenu get the chevron.
        if (!(e.Item is ToolStripDropDownItem)) { return; }
        Rectangle r = e.ArrowRectangle;
        int cx = r.Left + (r.Width / 2);
        int cy = r.Top + (r.Height / 2);
        using (Pen pen = new Pen(Arrow, 1.4f)) {
            pen.StartCap = LineCap.Round;
            pen.EndCap = LineCap.Round;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.DrawLines(pen, new Point[] {
                new Point(cx - 2, cy - 4), new Point(cx + 2, cy), new Point(cx - 2, cy + 4) });
        }
    }

    // The mark of a chosen item: a small blue tick.
    //
    // Windows Forms would draw a square with a tick in it and would hide
    // the picture of the item. The mark is therefore drawn by hand: the
    // picture is drawn first, the mark afterwards.
    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) {
        // nothing - the mark is drawn together with the picture
    }

    // The picture of an item. It is drawn by hand, so that nothing can be
    // put over it and the mark of a chosen item can be drawn next to it.
    protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e) {
        Image img = e.Item.Image;
        if (img == null) { return; }
        Rectangle r = e.ImageRectangle;
        e.Graphics.DrawImage(img, r);
        // The mark is drawn after the picture, so that it cannot be covered.
        ToolStripMenuItem mi = e.Item as ToolStripMenuItem;
        if (mi != null && mi.Checked) {
            int cx = r.Left + (CheckGap / 2);
            DrawTick(e.Graphics, r, cx);
        }
    }

    // A small blue tick.
    private static void DrawTick(Graphics g, Rectangle area, int cx) {
        int cy = area.Top + (area.Height / 2);
        using (Pen pen = new Pen(Accent, 1.7f)) {
            pen.StartCap = LineCap.Round;
            pen.EndCap = LineCap.Round;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.DrawLines(pen, new Point[] {
                new Point(cx - 4, cy), new Point(cx - 1, cy + 3), new Point(cx + 4, cy - 4) });
        }
    }
}

// The simple line icons of the menu (16 x 16 pixels).
public static class FluentIcons
{
    private static readonly Color Ink = Color.FromArgb(96, 96, 96);

    private static Bitmap Canvas() {
        Bitmap b = new Bitmap(16, 16, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(b)) {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        }
        return b;
    }

    private static Pen Stroke(Color c, float w) {
        Pen pen = new Pen(c, w);
        pen.StartCap = LineCap.Round;
        pen.EndCap = LineCap.Round;
        pen.LineJoin = LineJoin.Round;
        return pen;
    }

    // A filled circle - the state of the readings. It is drawn solid, so
    // that the line of the status is read at a glance.
    public static Bitmap Ring(Color c) {
        Bitmap b = Canvas();
        using (Graphics g = Graphics.FromImage(b))
        using (SolidBrush brush = new SolidBrush(c)) {
            g.FillEllipse(brush, 3.4f, 3.4f, 9.2f, 9.2f);
        }
        return b;
    }

    // Three lines - the list of the readings.
    public static Bitmap List() {
        Bitmap b = Canvas();
        using (Graphics g = Graphics.FromImage(b))
        using (Pen pen = Stroke(Ink, 1.4f)) {
            g.DrawLine(pen, 3.5f, 4.5f, 12.5f, 4.5f);
            g.DrawLine(pen, 3.5f, 8f, 12.5f, 8f);
            g.DrawLine(pen, 3.5f, 11.5f, 12.5f, 11.5f);
        }
        return b;
    }

    // A gear - the settings.
    public static Bitmap Gear() {
        Bitmap b = Canvas();
        using (Graphics g = Graphics.FromImage(b))
        using (Pen pen = Stroke(Ink, 1.3f)) {
            g.DrawEllipse(pen, 5.2f, 5.2f, 5.6f, 5.6f);
            for (int i = 0; i < 8; i++) {
                double a = i * Math.PI / 4.0;
                double c = Math.Cos(a);
                double s = Math.Sin(a);
                g.DrawLine(pen, (float)(8.0 + (c * 4.3)), (float)(8.0 + (s * 4.3)),
                                 (float)(8.0 + (c * 6.3)), (float)(8.0 + (s * 6.3)));
            }
        }
        return b;
    }

    // Two squares - the look of the icon.
    public static Bitmap Screen() {
        Bitmap b = Canvas();
        using (Graphics g = Graphics.FromImage(b))
        using (Pen pen = Stroke(Ink, 1.3f)) {
            using (GraphicsPath p = FluentMenuRenderer.RoundedPathF(new RectangleF(2.6f, 2.6f, 10.8f, 10.8f), 2.2f)) {
                g.DrawPath(pen, p);
            }
            g.DrawRectangle(pen, 6f, 6f, 4f, 4f);
        }
        return b;
    }

    // A thermometer - the thresholds.
    public static Bitmap Thermometer() {
        Bitmap b = Canvas();
        using (Graphics g = Graphics.FromImage(b))
        using (Pen pen = Stroke(Ink, 1.4f)) {
            g.DrawLine(pen, 8f, 3.5f, 8f, 10f);
            g.DrawEllipse(pen, 5.4f, 9.4f, 5.2f, 5.2f);
        }
        return b;
    }

    // A clock - the time until the warning.
    public static Bitmap Clock() {
        Bitmap b = Canvas();
        using (Graphics g = Graphics.FromImage(b))
        using (Pen pen = Stroke(Ink, 1.4f)) {
            g.DrawEllipse(pen, 3f, 3f, 10f, 10f);
            g.DrawLine(pen, 8f, 8f, 8f, 4.8f);
            g.DrawLine(pen, 8f, 8f, 10.6f, 9.4f);
        }
        return b;
    }

    // A sheet of paper - the instructions.
    public static Bitmap Document() {
        Bitmap b = Canvas();
        using (Graphics g = Graphics.FromImage(b))
        using (Pen pen = Stroke(Ink, 1.3f)) {
            using (GraphicsPath p = FluentMenuRenderer.RoundedPathF(new RectangleF(4f, 2.6f, 8f, 10.8f), 1.4f)) {
                g.DrawPath(pen, p);
            }
            g.DrawLine(pen, 6f, 6f, 10f, 6f);
            g.DrawLine(pen, 6f, 8.6f, 10f, 8.6f);
        }
        return b;
    }

    // A circle with a dot in the middle - the info about the program.
    public static Bitmap Info() {
        Bitmap b = Canvas();
        using (Graphics g = Graphics.FromImage(b))
        using (Pen pen = Stroke(Ink, 1.3f))
        using (SolidBrush dot = new SolidBrush(Ink)) {
            g.DrawEllipse(pen, 3f, 3f, 10f, 10f);
            g.DrawLine(pen, 8f, 7.2f, 8f, 10.8f);
            g.FillEllipse(dot, 7.3f, 4.6f, 1.4f, 1.4f);
        }
        return b;
    }

    // A circular arrow - the autostart.
    public static Bitmap Autostart() {
        Bitmap b = Canvas();
        using (Graphics g = Graphics.FromImage(b))
        using (Pen pen = Stroke(Ink, 1.4f)) {
            // an open circle with an arrow at the end
            g.DrawArc(pen, 3.2f, 3.2f, 9.6f, 9.6f, 40f, 285f);
            g.DrawLines(pen, new PointF[] {
                new PointF(9.4f, 2.9f), new PointF(11.9f, 5.4f), new PointF(8.5f, 6.1f) });
        }
        return b;
    }

    // An arrow out of the frame - the exit.
    public static Bitmap Exit() {
        Bitmap b = Canvas();
        using (Graphics g = Graphics.FromImage(b))
        using (Pen pen = Stroke(Ink, 1.4f)) {
            g.DrawLine(pen, 3.5f, 8f, 11f, 8f);
            g.DrawLines(pen, new PointF[] {
                new PointF(8f, 5f), new PointF(11f, 8f), new PointF(8f, 11f) });
        }
        return b;
    }
}

// The rounded corners of a window.
//
// The region of Windows Forms is a hard mask of one bit per pixel: the
// rounded corner becomes a staircase of big blocks. Windows 11 draws such
// a window itself and smooths the edge, so the corner is given to the
// Desktop Window Manager instead of the region.
//
// The attribute DWMWCP_ROUND (33) is new in Windows 11. On older systems
// the call fails and nothing is changed - the menu then keeps its square
// corners, which is what Windows 10 does anyway.
public static class FluentCorners
{
    // the value of the attribute DWMWCP_ROUND
    private const int DwmWindowCornerPreference = 33;
    // the value that means "a big round corner"
    private const int DwmWindowCornerRound = 2;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    // The corners of the window are rounded by Windows itself.
    // $true - Windows 11 has rounded the corners.
    public static bool Round(IntPtr hwnd) {
        if (hwnd == IntPtr.Zero) { return false; }
        try {
            int pref = DwmWindowCornerRound;
            int hr = DwmSetWindowAttribute(hwnd, DwmWindowCornerPreference, ref pref, sizeof(int));
            return (hr == 0);
        } catch {
            return false;
        }
    }
}

// Puts the Fluent look on a menu and keeps its rounded corners.
public static class FluentMenu
{
    // The window of every menu that has already been rounded, with the
    // handle it was rounded for. The window of a menu is created when the
    // menu is opened the first time, and it can be created again later.
    private static readonly Dictionary<ToolStrip, IntPtr> Rounded = new Dictionary<ToolStrip, IntPtr>();

    public static void Apply(ToolStrip strip) {
        if (strip == null) return;
        // Setting the renderer is enough: Windows Forms switches the mode to
        // "Custom" on its own. Setting the mode by hand is refused while the
        // menu still has the renderer of the system.
        strip.Renderer = new FluentMenuRenderer();
        strip.BackColor = FluentMenuRenderer.Surface;
        strip.ForeColor = FluentMenuRenderer.Text;
        strip.Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        strip.ImageScalingSize = new Size(16, 16);
        strip.Padding = new Padding(1, 4, 1, 4);
        strip.LayoutCompleted += OnLayoutCompleted;
        ToolStripDropDown dd = strip as ToolStripDropDown;
        if (dd != null) { dd.Opening += OnOpening; }
    }

    // The same look for every submenu.
    public static void ApplyAll(ToolStrip strip) {
        if (strip == null) return;
        Apply(strip);
        foreach (ToolStripItem item in strip.Items) {
            ToolStripDropDownItem ddi = item as ToolStripDropDownItem;
            if (ddi != null && ddi.HasDropDownItems) {
                ApplyAll(ddi.DropDown);
            }
        }
    }

    // The small picture in front of a menu item.
    public static void SetItemImage(ToolStripItem item, Image img) {
        if (item == null || img == null) return;
        item.Image = img;
        item.ImageScaling = ToolStripItemImageScaling.SizeToFit;
    }

    // The picture of an item with a column of its own on the left. The empty
    // column holds the check mark: in Windows Forms the mark and the picture
    // would share the same place and cover each other.
    //
    // The picture is kept in its own size ("None"): the usual scaling would
    // shrink it to 16 x 16 and the empty column would be gone.
    public static Image WithCheckColumn(Image img) {
        if (img == null) return null;
        int gap = FluentMenuRenderer.CheckGap;
        int w = img.Width + gap;
        int h = img.Height;
        Bitmap b = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(b)) {
            g.Clear(Color.Transparent);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(img, new Rectangle(gap, 0, img.Width, img.Height),
                        0, 0, img.Width, img.Height, GraphicsUnit.Pixel);
        }
        return b;
    }

    // The same, but the picture is scaled to the size of the menu.
    public static void SetItemImageWithColumn(ToolStripItem item, Image img) {
        if (item == null || img == null) return;
        item.Image = WithCheckColumn(img);
        item.ImageScaling = ToolStripItemImageScaling.None;
    }

    private static void OnLayoutCompleted(object sender, EventArgs e) {
        UpdateCorners(sender as ToolStrip);
    }

    private static void OnOpening(object sender, System.ComponentModel.CancelEventArgs e) {
        UpdateCorners(sender as ToolStrip);
    }

    // The rounded corners of the menu.
    //
    // The region of Windows Forms is a hard mask of one bit per pixel, so a
    // rounded corner drawn with it becomes a staircase of big blocks. That
    // looks rough, and the menu of Windows 11 has smooth corners.
    //
    // The Desktop Window Manager can round the window itself and smooths the
    // edge while doing it. The region is therefore not used any more: it
    // would cut the smooth corner away again.
    //
    // The window of the menu is created when the menu is opened the first
    // time, and it can be created again later. The rounding is therefore
    // done again for every new window of the menu.
    public static void UpdateCorners(ToolStrip strip) {
        if (strip == null) return;
        try {
            // The old region has to go, otherwise the hard mask stays.
            if (strip.Region != null) {
                strip.Region = null;
            }
            // The window of the menu is a drop-down, so the handle is the one
            // of the drop-down itself.
            IntPtr hwnd = strip.Handle;
            if (hwnd == IntPtr.Zero) { return; }
            IntPtr last;
            if (Rounded.TryGetValue(strip, out last) && last == hwnd) { return; }
            Rounded[strip] = hwnd;
            FluentCorners.Round(hwnd);
        } catch { }
    }
}

// The window "About": a light surface, rounded corners, a quiet blue button.
public sealed class FluentAbout : Form
{
    private readonly TextBox info;
    private readonly Button close;

    public FluentAbout() {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = false;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(460, 400);
        BackColor = FluentMenuRenderer.Surface;
        Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);

        Label title = new Label();
        title.Text = "About";
        title.Font = new Font("Segoe UI", 12F, FontStyle.Regular, GraphicsUnit.Point);
        title.ForeColor = FluentMenuRenderer.TextStrong;
        title.AutoSize = true;
        title.Location = new Point(24, 20);
        Controls.Add(title);

        info = new TextBox();
        info.Multiline = true;
        info.ReadOnly = true;
        info.BorderStyle = BorderStyle.None;
        info.BackColor = FluentMenuRenderer.Surface;
        info.ForeColor = FluentMenuRenderer.Text;
        info.Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        info.Location = new Point(24, 54);
        info.Size = new Size(412, 276);
        info.TabStop = false;
        Controls.Add(info);

        close = new Button();
        close.Text = "Close";
        close.DialogResult = DialogResult.OK;
        close.FlatStyle = FlatStyle.Flat;
        close.FlatAppearance.BorderSize = 0;
        close.ForeColor = Color.White;
        close.BackColor = FluentMenuRenderer.Accent;
        close.Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
        close.Size = new Size(104, 32);
        close.Location = new Point(332, 344);
        close.Cursor = Cursors.Hand;
        close.MouseEnter += OnCloseEnter;
        close.MouseLeave += OnCloseLeave;
        Controls.Add(close);

        AcceptButton = close;
        CancelButton = close;
    }

    // The button gets a little darker under the cursor.
    private void OnCloseEnter(object sender, EventArgs e) {
        close.BackColor = Color.FromArgb(0, 78, 152);
    }

    private void OnCloseLeave(object sender, EventArgs e) {
        close.BackColor = FluentMenuRenderer.Accent;
    }

    // The text of the window.
    public void SetInfo(string text) {
        info.Text = text;
    }

    public void SetTitle(string text) {
        foreach (Control c in Controls) {
            Label l = c as Label;
            if (l != null && l.Font.Size == 12F) { l.Text = text; }
        }
    }

    public void SetCloseText(string text) {
        close.Text = text;
    }

    protected override void OnPaint(PaintEventArgs e) {
        base.OnPaint(e);
        // The corners of the window are cut off, so it gets rounded corners.
        using (GraphicsPath p = FluentMenuRenderer.RoundedPath(
                   new Rectangle(0, 0, Width - 1, Height - 1), 8))
        using (Pen pen = new Pen(FluentMenuRenderer.Border, 1f)) {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.DrawPath(pen, p);
        }
    }

    protected override void OnShown(EventArgs e) {
        base.OnShown(e);
        // The window can be closed with the escape key.
        BeginInvoke(new Action(delegate { close.Focus(); }));
    }

    protected override void SetVisibleCore(bool value) {
        base.SetVisibleCore(value);
        if (value) {
            // The corners are rounded by Windows itself (a smooth edge),
            // not by a region of Windows Forms (a staircase of blocks).
            FluentCorners.Round(Handle);
        }
    }
}
"@
}

# The icons of the menu: simple line drawings.
# The color of the ring is given as a variable: PowerShell 5.1 does not
# understand the call of a static method with brackets in front of the name.
$ringOk = [System.Drawing.Color]::FromArgb(16, 124, 16)
$ringBad = [System.Drawing.Color]::FromArgb(196, 43, 28)
$script:iconStatusOk = [FluentIcons]::Ring($ringOk)
$script:iconStatusBad = [FluentIcons]::Ring($ringBad)
$script:iconReadings = [FluentIcons]::List()
$script:iconSettings = [FluentIcons]::Gear()
$script:iconLook = [FluentIcons]::Screen()
$script:iconLimit = [FluentIcons]::Thermometer()
$script:iconClock = [FluentIcons]::Clock()
$script:iconHelp = [FluentIcons]::Document()
$script:iconAbout = [FluentIcons]::Info()
$script:iconAutostart = [FluentIcons]::Autostart()
$script:iconExit = [FluentIcons]::Exit()

# --- autostart ---------------------------------------------------------------
# The tray is started by the scheduled task "Temperature Tray" at every
# logon. The user can switch that autostart on and off from the menu.
#
# The task is read and changed through the COM interface of the scheduler
# (Schedule.Service): the cmdlet Get-ScheduledTask needs about a second,
# which would freeze the menu. The COM interface answers in a few
# milliseconds.
$script:AutostartTask = 'Temperature Tray'
$script:autostartEnabled = $false
$script:autostartKnown = $false

function Get-AutostartState {
    # $true  - the task is registered and enabled
    # $false - the task is registered, but disabled
    # $null  - the task is not registered at all
    try {
        $svc = New-Object -ComObject 'Schedule.Service'
        $svc.Connect()
        $folder = $svc.GetFolder('\')
        # GetTask throws when the task does not exist. That is not a failure
        # of the program: the autostart was simply never installed.
        $task = $null
        try { $task = $folder.GetTask($script:AutostartTask) } catch { return $null }
        if ($null -eq $task) { return $null }
        return [bool]$task.Enabled
    } catch {
        Write-Log ("Autostart state: " + $_.Exception.Message)
        return $null
    }
}

function Set-AutostartState {
    param([bool]$Enabled)
    try {
        $task = Get-ScheduledTask -TaskName $script:AutostartTask -ErrorAction SilentlyContinue
        if ($null -eq $task) {
            Write-Log 'The autostart task is not registered'
            return $false
        }
        if ([bool]$task.Settings.Enabled -eq $Enabled) { return $true }
        if ($Enabled) {
            Enable-ScheduledTask -TaskName $script:AutostartTask -ErrorAction Stop | Out-Null
        }
        else {
            Disable-ScheduledTask -TaskName $script:AutostartTask -ErrorAction Stop | Out-Null
        }
        Write-Log ("Autostart turned " + $(if ($Enabled) { 'on' } else { 'off' }))
        return $true
    } catch {
        Write-Log ("Autostart change failed: " + $_.Exception.Message)
        return $false
    }
}

$menu = New-Object System.Windows.Forms.ContextMenuStrip
# The Fluent look: a light surface, rounded corners, thin separators, simple
# line icons and a quiet blue highlight.
[FluentMenu]::Apply($menu)
# --- status line --------------------------------------------------------------
# The current readings are the first thing the user wants to know. The item
# is not clickable - it only shows the state.
#
# A disabled ToolStripMenuItem is used instead of a ToolStripLabel: a label is
# centred by Windows Forms, and its picture would stand in the middle of the
# menu, not in the column of the icons of the other items. A menu item takes
# part in the usual layout, so the circle stands exactly in that column.
$itemStatus = New-Object System.Windows.Forms.ToolStripMenuItem
$itemStatus.Name = 'status'
$itemStatus.Image = $script:iconStatusOk
$itemStatus.ImageScaling = [System.Windows.Forms.ToolStripItemImageScaling]::SizeToFit
$itemStatus.Font = New-Object System.Drawing.Font('Segoe UI', 9, [System.Drawing.FontStyle]::Bold)
$itemStatus.ForeColor = [System.Drawing.Color]::FromArgb(31, 31, 31)
$itemStatus.Enabled = $false
$itemStatus.AutoToolTip = $false
$menu.Items.Add($itemStatus) | Out-Null
# ToolStripItemCollection has no Add(string): a separator must be a real
# ToolStripSeparator object, otherwise the line silently does not appear
$menu.Items.Add((New-Object System.Windows.Forms.ToolStripSeparator)) | Out-Null

# --- actions ------------------------------------------------------------------
# "Details..." - a notice with the readings. The line of the GPU gets the
# name of the card, so that the user knows which one is measured.
# The item shows up only when there is a video card with a temperature
# sensor: the name of the card is the only thing that is not visible
# anywhere else.
$itemRefresh = $menu.Items.Add($labels.details)
$itemRefresh.Image = $script:iconReadings
$itemRefresh.Available = $false

# --- settings submenu ---------------------------------------------------------
$itemSettings = New-Object System.Windows.Forms.ToolStripMenuItem
$itemSettings.Text = $labels.settings
$itemSettings.Image = $script:iconSettings

# appearance of the icon
$itemStyle = New-Object System.Windows.Forms.ToolStripMenuItem
$itemStyle.Text = $labels.iconStyle
$styleOrder = @('large', 'classic', 'square', 'tile')
$styleNames = @{
    large   = $labels.styleLarge
    classic = $labels.styleClassic
    square  = $labels.styleSquare
    tile    = $labels.styleTile
}

# A small picture of the real icon in front of every style: the user sees
# what the tray will look like before choosing.
function New-StylePreview {
    param([string]$Style)
    try {
        $bytes = Get-TempIconBytes -Text '42' -Level 'ok' -Sizes @(20) -Style $Style
        $ms = New-Object System.IO.MemoryStream(,$bytes)
        $ico = New-Object System.Drawing.Icon($ms)
        $bmp = $ico.ToBitmap()
        $ico.Dispose(); $ms.Dispose()
        return $bmp
    } catch {
        return $null
    }
}

foreach ($k in $styleOrder) {
    $itm = $itemStyle.DropDownItems.Add($styleNames[$k])
    $itm.Tag = $k
    $itm.Checked = ($script:iconStyle -eq $k)
    $prev = New-StylePreview $k
    if ($prev) {
        # The preview gets a column of its own on the left, so that the
        # check mark of the chosen style does not cover it.
        [FluentMenu]::SetItemImageWithColumn($itm, $prev)
    }
    else {
        $itm.Image = $script:iconLook
    }
    # The name of the style is read from the clicked item itself ($this.Tag).
    # A variable of the loop would be useless here: PowerShell keeps ONE
    # variable for the whole loop, so every handler would see the value of
    # the last run of the loop.
    $itm.Add_Click({
        $style = [string]$this.Tag
        if ($style -notin @('classic', 'large', 'square', 'tile')) {
            Write-Log ("Unknown icon style '" + $style + "' - ignored")
            return
        }
        foreach ($sib in $itemStyle.DropDownItems) {
            $sib.Checked = ([string]$sib.Tag -eq $style)
        }
        $script:iconStyle = $style
        $settings.iconStyle = $style
        Save-Settings
        Write-Log "Icon style set to $style"
        # the style is part of the cache key, but reset it anyway so that the
        # next update always redraws the icon
        $script:iconKey = $null
        Update-NotificationIcon
        Update-Icons -Force
        $icon.Text = $labels.styleSaved
    })
}
$itemSettings.DropDownItems.Add($itemStyle) | Out-Null

# the thresholds - the current value is part of the text of the item
$itemCpuLimit = $itemSettings.DropDownItems.Add($labels.cpuLimit)
$itemCpuLimit.Image = $script:iconLimit
$itemSsdLimit = $itemSettings.DropDownItems.Add($labels.ssdLimit)
$itemSsdLimit.Image = $script:iconLimit
# the GPU threshold is only useful when the card reports a temperature, so
# the item is hidden until a sensor is found.
# "Available" is used and not "Visible": an item of a drop-down menu only
# gets its visible flag when the menu is shown the first time, so the flag
# of a hidden item would stay false and the item would never appear.
$itemGpuLimit = $itemSettings.DropDownItems.Add($labels.gpuLimit)
$itemGpuLimit.Image = $script:iconLimit
$itemGpuLimit.Available = $false

# how long the temperature has to stay over the threshold
$itemHold = New-Object System.Windows.Forms.ToolStripMenuItem
$itemHold.Text = $labels.holdTime
$itemHold.Image = $script:iconClock
foreach ($opt in @(
    @{ Sec = 0;   Text = $labels.holdInstant },
    @{ Sec = 30;  Text = $labels.hold30 },
    @{ Sec = 60;  Text = $labels.hold60 },
    @{ Sec = 120; Text = $labels.hold120 },
    @{ Sec = 300; Text = $labels.hold300 }
)) {
    $itm = $itemHold.DropDownItems.Add($opt.Text)
    $itm.Tag = $opt.Sec
    $itm.Checked = ([int]$settings.holdSeconds -eq [int]$opt.Sec)
    # The column on the left stays empty, so that the check mark of the
    # chosen time does not cover anything.
    [FluentMenu]::SetItemImageWithColumn($itm, $script:iconClock)
    # The seconds are read from the clicked item itself ($this.Tag). A
    # variable of the loop would not work: PowerShell reuses one variable
    # for the whole loop, so every handler would see the last value.
    $itm.Add_Click({
        $sec = [int]$this.Tag
        if ($sec -lt 0) { $sec = 0 }
        $settings.holdSeconds = $sec
        Save-Settings
        Write-Log "Overheat hold time set to $sec s"
        $script:overheat.Clear()
        $script:notified.Clear()
        Update-MenuState
        $icon.Text = $labels.limitSaved
    })
}
$itemSettings.DropDownItems.Add($itemHold) | Out-Null

# autostart: the tray starts with Windows
$itemAutostart = New-Object System.Windows.Forms.ToolStripMenuItem
$itemAutostart.Text = $labels.autostart
$itemAutostart.Image = $script:iconAutostart
# The column on the left stays empty, so that the check mark does not cover
# the picture.
[FluentMenu]::SetItemImageWithColumn($itemAutostart, $script:iconAutostart)
$itemAutostart.Add_Click({
    $newState = -not $script:autostartEnabled
    $ok = Set-AutostartState $newState
    if ($ok) {
        $script:autostartEnabled = $newState
        $script:autostartKnown = $true
        Write-Log ("Autostart is now " + $(if ($newState) { 'on' } else { 'off' }))
    }
    else {
        Write-Log 'The autostart could not be changed'
    }
    Update-MenuState
    if ($ok) {
        $icon.Text = $(if ($newState) { $labels.autostartOn } else { $labels.autostartOff })
    }
    else {
        $icon.Text = $labels.autostartFailed
    }
})
$itemSettings.DropDownItems.Add($itemAutostart) | Out-Null
$menu.Items.Add($itemSettings) | Out-Null

$itemHelp = $menu.Items.Add($labels.help)
$itemHelp.Image = $script:iconHelp

$itemAbout = $menu.Items.Add($labels.about)
$itemAbout.Image = $script:iconAbout

$menu.Items.Add((New-Object System.Windows.Forms.ToolStripSeparator)) | Out-Null
$itemExit = $menu.Items.Add($labels.exit)
$itemExit.Image = $script:iconExit
$icon.ContextMenuStrip = $menu

# The Fluent look for the menu and for all its submenus.
[FluentMenu]::ApplyAll($menu)

# Every item gets a name for the screen readers (and for the tests): the
# ampersand of the shortcut would make the name unreadable.
foreach ($it in $menu.Items) {
    if ($it -is [System.Windows.Forms.ToolStripSeparator]) { continue }
    $nm = [string]$it.Text
    $amp = $nm.IndexOf('&')
    if ($amp -ge 0) { $nm = $nm.Remove($amp, 1) }
    try { $it.AccessibleName = $nm } catch { }
    if ($it -is [System.Windows.Forms.ToolStripDropDownItem]) {
        foreach ($sub in $it.DropDownItems) {
            if ($sub -is [System.Windows.Forms.ToolStripSeparator]) { continue }
            $sn = [string]$sub.Text
            $sa = $sn.IndexOf('&')
            if ($sa -ge 0) { $sn = $sn.Remove($sa, 1) }
            try { $sub.AccessibleName = $sn } catch { }
        }
    }
}

# --- the menu shows the current state and the current values ------------------
function Update-MenuState {
    # the current readings
    $parts = @()
    if ($null -ne $script:cpuValue) {
        $parts += [string]::Format($labels.tipCpu, [math]::Round($script:cpuValue))
    }
    if ($null -ne $script:ssdValue) {
        $parts += [string]::Format($labels.tipSsd, [math]::Round($script:ssdValue))
    }
    if ($null -ne $script:gpuValue) {
        $parts += [string]::Format($labels.tipGpu, [math]::Round($script:gpuValue))
    }
    if ($parts.Count -gt 0) {
        $itemStatus.Text = [string]::Join($labels.sep, $parts)
        $itemStatus.Image = $script:iconStatusOk
    }
    else {
        $itemStatus.Text = $labels.noData
        $itemStatus.Image = $script:iconStatusBad
    }

    # the thresholds
    $cpuLimit = [int]$settings.cpuThreshold
    if ($cpuLimit -gt 0) {
        $itemCpuLimit.Text = [string]::Format($labels.cpuLimit, $cpuLimit)
    }
    else {
        $itemCpuLimit.Text = $labels.cpuLimitOff
    }
    $ssdLimit = [int]$settings.ssdThreshold
    if ($ssdLimit -gt 0) {
        $itemSsdLimit.Text = [string]::Format($labels.ssdLimit, $ssdLimit)
    }
    else {
        $itemSsdLimit.Text = $labels.ssdLimitOff
    }

    # The GPU threshold shows up only when the card has a temperature sensor.
    $hasGpu = ($null -ne $script:gpuValue)
    $itemGpuLimit.Available = $hasGpu
    if ($hasGpu) {
        $gpuLimit = [int]$settings.gpuThreshold
        if ($gpuLimit -gt 0) {
            $itemGpuLimit.Text = [string]::Format($labels.gpuLimit, $gpuLimit)
        }
        else {
            $itemGpuLimit.Text = $labels.gpuLimitOff
        }
    }

    # The item "Details..." shows the readings and the name of the video card.
    # The name is the only thing that is not visible anywhere else, so the
    # item is shown only when there is a card AND the card reports a
    # temperature. Without a sensor there is nothing extra to show.
    $hasCard = (@($script:gpuCards).Count -gt 0)
    $itemRefresh.Available = ($hasCard -and $hasGpu)

    # The autostart: the check mark shows whether the tray starts with
    # Windows. The state is read only once - it cannot change by itself
    # while the tray is running, and the reading takes a moment.
    if (-not $script:autostartKnown) {
        $state = Get-AutostartState
        if ($null -ne $state) {
            $script:autostartEnabled = $state
            $script:autostartKnown = $true
        }
    }
    $itemAutostart.Checked = $script:autostartEnabled
    if ($script:autostartKnown) {
        $itemAutostart.Text = $(if ($script:autostartEnabled) { $labels.autostart } else { $labels.autostartOffLabel })
    }
    else {
        # the task is not registered at all: there is nothing to switch on
        $itemAutostart.Text = $labels.autostartNotInstalled
        $itemAutostart.Available = $false
    }

    # the time until the warning appears
    $sec = [int]$settings.holdSeconds
    $short = ''
    if ($sec -eq 0) { $short = $labels.holdInstantShort }
    elseif ($sec -eq 30) { $short = $labels.hold30Short }
    elseif ($sec -eq 60) { $short = $labels.hold60Short }
    elseif ($sec -eq 120) { $short = $labels.hold120Short }
    elseif ($sec -eq 300) { $short = $labels.hold300Short }
    else { $short = "$sec " + $labels.unitSec }
    $itemHold.Text = [string]::Format($labels.holdTime, $short)
    # the selected time is marked with a check mark
    foreach ($it in $itemHold.DropDownItems) {
        $it.Checked = ([int]$it.Tag -eq $sec)
    }
}

function Ask-Threshold {
    param([string]$Title, [int]$Current)
    try {
        Add-Type -AssemblyName Microsoft.VisualBasic -ErrorAction Stop
        $res = [Microsoft.VisualBasic.Interaction]::InputBox($Title, $labels.limitDialog, [string]$Current)
        if ($res -eq '') { return $null }
        $val = 0
        if ([int]::TryParse($res, [ref]$val) -and $val -ge 0 -and $val -le 120) { return $val }
        return $null
    } catch {
        return $null
    }
}

function Get-DetailText {
    # The readings for the balloon. The line of the GPU carries the name of
    # the card, so that it is clear which one is measured.
    $parts = @()
    if ($null -ne $script:cpuValue) {
        $parts += [string]::Format($labels.tipCpu, [math]::Round($script:cpuValue))
    }
    if ($null -ne $script:ssdValue) {
        $parts += [string]::Format($labels.tipSsd, [math]::Round($script:ssdValue))
    }
    if ($null -ne $script:gpuValue) {
        if ($script:gpuName) {
            $parts += [string]::Format($labels.tipGpuNamed, [math]::Round($script:gpuValue), $script:gpuName)
        }
        else {
            $parts += [string]::Format($labels.tipGpu, [math]::Round($script:gpuValue))
        }
    }
    if ($parts.Count -eq 0) { return $labels.noData }
    return [string]::Join($labels.sep, $parts)
}

$itemRefresh.Add_Click({
    Update-Icons -Force
    # a short notice tells the user the current readings
    $text = Get-DetailText
    try {
        # The first number is the time the notice stays on the screen, in
        # milliseconds: 10 seconds, not 10 milliseconds.
        $icon.ShowBalloonTip(10000, $labels.detailsTitle, $text, [System.Windows.Forms.ToolTipIcon]::Info)
    } catch { }
})
$itemCpuLimit.Add_Click({
    $v = Ask-Threshold $labels.cpuLimitPrompt $settings.cpuThreshold
    if ($null -ne $v) {
        $settings.cpuThreshold = $v
        Save-Settings
        Write-Log "CPU overheat threshold set to $v C"
        if ($script:overheat.ContainsKey('cpu')) { $script:overheat.Remove('cpu') }
        if ($script:notified.ContainsKey('cpu')) { $script:notified.Remove('cpu') }
        Update-MenuState
        $icon.Text = $labels.limitSaved
    }
})
$itemSsdLimit.Add_Click({
    $v = Ask-Threshold $labels.ssdLimitPrompt $settings.ssdThreshold
    if ($null -ne $v) {
        $settings.ssdThreshold = $v
        Save-Settings
        Write-Log "SSD overheat threshold set to $v C"
        if ($script:overheat.ContainsKey('ssd')) { $script:overheat.Remove('ssd') }
        if ($script:notified.ContainsKey('ssd')) { $script:notified.Remove('ssd') }
        Update-MenuState
        $icon.Text = $labels.limitSaved
    }
})
$itemGpuLimit.Add_Click({
    $v = Ask-Threshold $labels.gpuLimitPrompt $settings.gpuThreshold
    if ($null -ne $v) {
        $settings.gpuThreshold = $v
        Save-Settings
        Write-Log "GPU overheat threshold set to $v C"
        if ($script:overheat.ContainsKey('gpu')) { $script:overheat.Remove('gpu') }
        if ($script:notified.ContainsKey('gpu')) { $script:notified.Remove('gpu') }
        Update-MenuState
        $icon.Text = $labels.limitSaved
    }
})
$itemExit.Add_Click({ [System.Windows.Forms.Application]::Exit() })
$itemHelp.Add_Click({
    # the guide: how to set the program up on another computer
    $guide = Join-Path $root 'INSTRUCTIONS.txt'
    if (-not (Test-Path $guide)) { $guide = Join-Path $root 'README.md' }
    try { Start-Process -FilePath 'notepad.exe' -ArgumentList "`"$guide`"" | Out-Null } catch { }
})
$itemAbout.Add_Click({
    # The window "About": the version, the folder of the program, the sensors
    # that are read and the thresholds.
    try {
        $dlg = New-Object FluentAbout
        $dlg.SetTitle($labels.aboutTitle)
        $dlg.SetCloseText($labels.aboutClose)

        $lines = @()
        $lines += [string]::Format($labels.aboutVersion, $script:AppVersion)
        $lines += $labels.aboutFolder
        $lines += $script:Root
        $lines += ''

        $cpuText = $labels.noData
        if ($null -ne $script:cpuValue) { $cpuText = [string]::Format($labels.tipCpu, [math]::Round($script:cpuValue)) }
        $ssdText = $labels.ssdNoAccess
        if ($null -ne $script:ssdValue) { $ssdText = [string]::Format($labels.tipSsd, [math]::Round($script:ssdValue)) }
        $gpuText = $labels.aboutGpuNone
        if ($null -ne $script:gpuValue) {
            if ($script:gpuName) {
                $gpuText = [string]::Format($labels.tipGpuNamed, [math]::Round($script:gpuValue), $script:gpuName)
            }
            else {
                $gpuText = [string]::Format($labels.tipGpu, [math]::Round($script:gpuValue))
            }
        }

        $lines += $labels.aboutSensors
        $lines += ('  ' + $cpuText)
        $lines += ('  ' + $ssdText)
        $lines += ('  ' + $gpuText)
        $lines += ''

        $adminText = $labels.aboutAdminNo
        if ($script:IsAdmin) { $adminText = $labels.aboutAdminYes }
        $lines += $labels.aboutAdmin
        $lines += ('  ' + $adminText)
        $lines += ''

        # the autostart: whether the program starts with Windows
        $autoText = $labels.autostartNotInstalled
        if ($script:autostartKnown) {
            if ($script:autostartEnabled) { $autoText = $labels.autostartOn }
            else { $autoText = $labels.autostartOff }
        }
        $lines += $labels.aboutAutostart
        $lines += ('  ' + $autoText)
        $lines += ''

        $lines += $labels.aboutThresholds
        $thr = @()
        if ([int]$settings.cpuThreshold -gt 0) { $thr += ('CPU ' + [int]$settings.cpuThreshold) }
        if ([int]$settings.ssdThreshold -gt 0) { $thr += ('SSD ' + [int]$settings.ssdThreshold) }
        if ([int]$settings.gpuThreshold -gt 0) { $thr += ('GPU ' + [int]$settings.gpuThreshold) }
        if ($thr.Count -eq 0) { $thr += ('-') }
        $lines += ('  ' + [string]::Join($labels.sep, $thr))

        $dlg.SetInfo([string]::Join([Environment]::NewLine, $lines))
        $dlg.ShowDialog() | Out-Null
        $dlg.Dispose()
    } catch { }
})
$icon.Add_MouseClick({
    # A left click does not open the menu on its own (Windows shows it only
    # on a right click), so it is opened here.
    if ($_.Button -eq [System.Windows.Forms.MouseButtons]::Left) {
        $menu.Show([System.Windows.Forms.Cursor]::Position)
    }
})

# --- state --------------------------------------------------------------------
$script:cpuValue = $null
$script:ssdValue = $null
$script:gpuValue = $null
$script:gpuName = $null
$script:gpuCards = @()
$script:hadData = $false
$script:lastCpu = $null
$script:lastSsd = $null
$script:lastGpu = $null
$script:lastLogTime = $null

# --- overheat notification -----------------------------------------------------
# A temperature spike alone is not a problem: a game or a heavy build can
# push the CPU over the threshold for a few seconds. The warning is shown
# only when the temperature STAYS over the threshold for a while.
#
# Level 1 - overheat:      above the threshold for $settings.holdSeconds
# Level 2 - critical:      above threshold + $settings.criticalOffset for
#                           $settings.criticalSeconds
#
# The timer is "sticky": a small dip below the threshold (within
# $settings.dipTolerance C) does not reset it, so a temperature hovering
# around the threshold is still treated as continuous. A real cooldown
# (threshold - $settings.dipTolerance) resets everything.
#
# Timers per device ($script:overheat):
#   Since         - when the temperature first went over the threshold
#   Peak          - highest value seen during this period
#   CriticalSince - when the temperature went over threshold + criticalOffset
#   CriticalPeak  - highest value seen in the critical zone
#
# Notifications per device ($script:notified):
#   WarnTime - when the plain "overheat" warning was shown (null = not yet)
#   CritTime - when the critical warning was last shown
#   CritValue - the peak value of the last critical warning
# The plain warning is shown ONCE per overheat episode. If the temperature
# goes even higher, the critical level takes over - the user does not need a
# second "overheat" balloon on top of it. The critical warning repeats every
# cooldownMinutes while the device stays critical, so a long critical episode
# is not forgotten.
$script:overheat = @{}
$script:notified = @{}

function Reset-OverheatState {
    param([string]$Key)
    if ($script:overheat.ContainsKey($Key)) { $script:overheat.Remove($Key) }
    if ($script:notified.ContainsKey($Key)) { $script:notified.Remove($Key) }
}

function Test-Overheat {
    param(
        [string]$Key,
        [double]$Value,
        [int]$Threshold,
        [string]$DeviceLabel
    )
    if ($null -eq $Value -or $Threshold -le 0) {
        Reset-OverheatState $Key
        return $false
    }

    $now = Get-Date
    $dip = [double]$settings.dipTolerance
    $holdSeconds = [double]$settings.holdSeconds
    $criticalOffset = [double]$settings.criticalOffset
    $criticalSeconds = [double]$settings.criticalSeconds

    # --- real cooldown: everything is reset ------------------------------------
    if ($Value -le ($Threshold - $dip)) {
        Reset-OverheatState $Key
        return $false
    }

    $st = $script:overheat[$Key]
    if ($null -eq $st) {
        $st = @{
            Since         = $null
            Peak          = $Value
            CriticalSince = $null
            CriticalPeak  = $Value
        }
        $script:overheat[$Key] = $st
    }
    $note = $script:notified[$Key]
    if ($null -eq $note) {
        $note = @{ WarnTime = $null; CritValue = $null; CritTime = $null }
        $script:notified[$Key] = $note
    }

    # --- level 1 timer ---------------------------------------------------------
    if ($Value -ge $Threshold) {
        if ($null -eq $st.Since) { $st.Since = $now }
        if ($Value -gt $st.Peak) { $st.Peak = $Value }
    }
    elseif ($null -eq $st.Since) {
        # below the threshold and no timer running - nothing to do
        return $false
    }
    # else: inside the dip tolerance band - the timer keeps running (sticky)

    # --- level 2 timer ---------------------------------------------------------
    $criticalAt = $Threshold + $criticalOffset
    if ($Value -ge $criticalAt) {
        if ($null -eq $st.CriticalSince) { $st.CriticalSince = $now }
        if ($Value -gt $st.CriticalPeak) { $st.CriticalPeak = $Value }
    }
    elseif ($null -ne $st.CriticalSince -and $Value -le ($criticalAt - $dip)) {
        # cooled out of the critical zone
        $st.CriticalSince = $null
        $st.CriticalPeak = $Value
    }

    $fired = $false

    # --- level 2: critical -----------------------------------------------------
    if ($null -ne $st.CriticalSince) {
        $critElapsed = ($now - $st.CriticalSince).TotalSeconds
        if ($critElapsed -ge $criticalSeconds) {
            # repeats only after the cooldown, so a long critical episode is
            # reported again but not every poll
            $repeatOk = ($null -eq $note.CritTime) -or
                        (((($now - $note.CritTime).TotalMinutes) -ge $settings.cooldownMinutes))
            if ($repeatOk) {
                $note.CritValue = $st.CriticalPeak
                $note.CritTime = $now
                $rounded = [math]::Round($st.CriticalPeak)
                $title = "$DeviceLabel`: $($labels.criticalOverheat)"
                $text = $labels.criticalOverheatText
                try { $text = [string]::Format($text, $DeviceLabel, $rounded, $Threshold, $criticalOffset) } catch { }
                try {
                    # the time the notice stays on the screen, in milliseconds
                    $icon.ShowBalloonTip(30000, $title, $text, [System.Windows.Forms.ToolTipIcon]::Error)
                } catch { }
                Write-Log ("CRITICAL OVERHEAT: {0} {1} C (limit {2} C, +{3} C, held {4} min)" -f `
                    $DeviceLabel, $rounded, $Threshold, $criticalOffset, [math]::Round($critElapsed / 60, 1))
                $fired = $true
            }
        }
    }

    # --- level 1: overheat -----------------------------------------------------
    # Once per episode. If the temperature goes even higher, the critical level
    # takes over - a second plain balloon on top of it would only be noise.
    $inCriticalZone = ($null -ne $st.CriticalSince)
    if ($null -ne $st.Since -and -not $inCriticalZone -and $null -eq $note.WarnTime) {
        $elapsed = ($now - $st.Since).TotalSeconds
        if ($elapsed -ge $holdSeconds) {
            $note.WarnTime = $now
            $rounded = [math]::Round($st.Peak)
            $mins = [math]::Round($elapsed / 60, 1)
            $title = "$DeviceLabel`: $($labels.overheat)"
            $text = $labels.overheatText
            try { $text = [string]::Format($text, $DeviceLabel, $rounded, $Threshold, $mins) } catch { }
            try {
                # the time the notice stays on the screen, in milliseconds
                $icon.ShowBalloonTip(30000, $title, $text, [System.Windows.Forms.ToolTipIcon]::Warning)
            } catch { }
            Write-Log ("OVERHEAT: {0} {1} C (limit {2} C, held {3} min)" -f $DeviceLabel, $rounded, $Threshold, $mins)
            $fired = $true
        }
    }

    return $fired
}

# --- the readings -------------------------------------------------------------
# The collector fills the cache in the background. If it could not be started,
# the sensors are read right here - the icon then freezes for a moment every
# few seconds, but it still works.
function Get-Readings {
    $cpu = $null
    $ssd = $null
    $gpu = $null
    $gpuName = $null
    $gpuCards = @()
    if ($script:noCollector) {
        try {
            $zones = @(Get-ThermalZone)
            if ($zones.Count -gt 0) { $cpu = $zones[0].value }
            $disks = @(Get-DiskTemperature)
            if ($disks.Count -gt 0) { $ssd = $disks[0].value }
            $gpus = @(Get-GpuTemperature)
            $best = Select-GpuReading $gpus
            if ($null -ne $best) {
                $gpu = $best.value
                $gpuName = [string]$best.name
            }
        } catch { }
        try {
            $gpuCards = @(Get-CimInstance Win32_VideoController -ErrorAction SilentlyContinue |
                          ForEach-Object { [string]$_.Name } | Where-Object { $_ })
        } catch { }
    }
    else {
        try {
            $cpu = $script:cache['cpu']
            $ssd = $script:cache['ssd']
            $gpu = $script:cache['gpu']
            $gpuName = $script:cache['gpuName']
            $gpuCards = @($script:cache['gpuCards'])
        } catch { }
    }
    return @{ Cpu = $cpu; Ssd = $ssd; Gpu = $gpu; GpuName = $gpuName; GpuCards = $gpuCards }
}

# The tooltip shows the CPU, the SSD and - if the card has a temperature
# sensor - the GPU. The line of the GPU is added only when there is a real
# value: a card without a sensor never gets a line.
function Get-TipText {
    $parts = @()
    if ($null -ne $script:cpuValue) {
        $parts += [string]::Format($labels.tipCpu, [math]::Round($script:cpuValue))
    }
    if ($null -ne $script:ssdValue) {
        $parts += [string]::Format($labels.tipSsd, [math]::Round($script:ssdValue))
    }
    if ($null -ne $script:gpuValue) {
        $parts += [string]::Format($labels.tipGpu, [math]::Round($script:gpuValue))
    }
    return [string]::Join($labels.sep, $parts)
}

function Update-Icons {
    param([switch]$Force)
    # a forced update (after a style change) must repaint the icon even if
    # the temperature has not moved
    if ($Force) { $script:iconKey = $null }

    $vals = Get-Readings
    $cpu = $vals.Cpu
    $ssd = $vals.Ssd
    $gpu = $vals.Gpu

    $script:cpuValue = $cpu
    $script:ssdValue = $ssd
    $script:gpuValue = $gpu
    $script:gpuName = $vals.GpuName
    $script:gpuCards = @($vals.GpuCards)

    # the menu shows the current readings and the current thresholds
    try { Update-MenuState } catch { }

    if ($null -eq $cpu -and $null -eq $ssd -and $null -eq $gpu) {
        $icon.Text = $labels.noData
        Set-TempIcon '--' 'none'
        if ($script:hadData) {
            Write-Log 'The sensors do not answer'
            $script:hadData = $false
        }
        return
    }

    if ($null -ne $cpu) {
        Set-TempIcon ([string][math]::Round($cpu)) (Get-TempLevel $cpu)
    }
    elseif ($null -ne $gpu) {
        # the CPU sensor does not answer, but the card does - the icon shows
        # the temperature of the card instead of an old value
        Set-TempIcon ([string][math]::Round($gpu)) (Get-TempLevel $gpu)
    }

    # The tooltip shows the current temperatures.
    $tip = Get-TipText
    if ($tip.Length -gt 63) { $tip = $tip.Substring(0, 63) }
    $icon.Text = $tip

    # log only meaningful events, not every poll - otherwise the log grows to
    # ~40k lines (45 MB) per month.
    # A line is written when a value moves by 2 C or more, plus a heartbeat
    # every 5 minutes so the log always shows the tool is alive.
    $cpuInt = if ($null -ne $script:cpuValue) { [int][math]::Round($script:cpuValue) } else { $null }
    $ssdInt = if ($null -ne $script:ssdValue) { [int][math]::Round($script:ssdValue) } else { $null }
    $gpuInt = if ($null -ne $script:gpuValue) { [int][math]::Round($script:gpuValue) } else { $null }
    $now = Get-Date
    $moved = $false
    if ($null -ne $cpuInt -and $null -ne $script:lastCpu -and [math]::Abs($cpuInt - $script:lastCpu) -ge 2) { $moved = $true }
    if ($null -ne $ssdInt -and $null -ne $script:lastSsd -and [math]::Abs($ssdInt - $script:lastSsd) -ge 2) { $moved = $true }
    if ($null -ne $gpuInt -and $null -ne $script:lastGpu -and [math]::Abs($gpuInt - $script:lastGpu) -ge 2) { $moved = $true }
    $beat = ($script:lastLogTime -eq $null) -or (($now - $script:lastLogTime).TotalMinutes -ge 5)

    if (-not $script:hadData) {
        Write-Log "Readings: $tip"
        $script:hadData = $true
    }
    elseif ($moved -or $beat) {
        Write-Log "Update: $tip"
    }
    $script:lastCpu = $cpuInt
    $script:lastSsd = $ssdInt
    $script:lastGpu = $gpuInt
    $script:lastLogTime = $now

    # overheat warnings
    if ($null -ne $cpu) {
        Test-Overheat 'cpu' $cpu $settings.cpuThreshold $labels.cpu | Out-Null
    }
    if ($null -ne $ssd) {
        Test-Overheat 'ssd' $ssd $settings.ssdThreshold $labels.ssd | Out-Null
    }
    if ($null -ne $gpu) {
        Test-Overheat 'gpu' $gpu $settings.gpuThreshold $labels.gpu | Out-Null
    }
}

# --- timer --------------------------------------------------------------------
$script:tickCount = 0
$timer = New-Object System.Windows.Forms.Timer
$timer.Interval = $IntervalMs
$timer.Add_Tick({
    Update-Icons
    $script:tickCount++
    # Explorer registers the icon in the registry a moment after it becomes
    # visible, so try to promote it a few seconds after start and then
    # periodically in case the key is re-created.
    if ($script:tickCount -eq 3 -or ($script:tickCount % 30) -eq 0) {
        Set-IconPromoted
    }
})
$timer.Start()

Update-Icons -Force
Set-IconPromoted

[System.Windows.Forms.Application]::Run()
