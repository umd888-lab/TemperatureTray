#Requires -Version 5.1
<#
  build-app.ps1 - build the tray program TemperatureTray.exe.

  The program is plain C# and is compiled by the csc.exe that ships with
  .NET Framework. No Visual Studio or NuGet packages are needed.

  Usage:
    powershell -ExecutionPolicy Bypass -File .\build-app.ps1 [-ProjectDir <root>] [-OutDir <dir>]
#>

param(
    [string]$ProjectDir = '',
    [string]$OutDir = ''
)

$ErrorActionPreference = 'Stop'
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
if ([string]::IsNullOrEmpty($ProjectDir)) { $ProjectDir = Split-Path -Parent $scriptDir }
if ([string]::IsNullOrEmpty($OutDir)) { $OutDir = $ProjectDir }

$csc = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "csc.exe was not found: $csc" }
if (-not (Test-Path (Join-Path $ProjectDir 'src'))) { throw "The source folder was not found: $ProjectDir" }
if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Path $OutDir | Out-Null }

$files = @(
    'AssemblyInfo.cs',
    'Adl.cs',
    'Autostart.cs',
    'Dpi.cs',
    'Fluent.cs',
    'FpsMonitor.cs',
    'Icons.cs',
    'Overlay.cs',
    'Paths.cs',
    'Program.cs',
    'Prompt.cs',
    'Sensors.cs',
    'Settings.cs',
    'UpdateDialogs.cs',
    'UpdateService.cs'
)

$outFile = Join-Path $OutDir 'TemperatureTray.exe'
$icon = Join-Path $ProjectDir 'build\app.ico'
$appIcon = Join-Path $ProjectDir 'build\app-icon.png'

$cscArgs = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+')
if (Test-Path $icon) { $cscArgs += ('/win32icon:"' + $icon + '"') }
if (Test-Path $appIcon) { $cscArgs += ('/resource:"' + $appIcon + '",AppIcon.png') }
$cscArgs += ('/out:"' + $outFile + '"')
$cscArgs += '/reference:System.dll'
$cscArgs += '/reference:System.Core.dll'
$cscArgs += '/reference:System.Drawing.dll'
$cscArgs += '/reference:System.Windows.Forms.dll'
$cscArgs += '/reference:System.Management.dll'
$cscArgs += '/reference:System.Runtime.Serialization.dll'
foreach ($name in $files) {
    $path = Join-Path (Join-Path $ProjectDir 'src') $name
    if (-not (Test-Path $path)) { throw "Source file not found: $path" }
    $cscArgs += ('"' + $path + '"')
}

& $csc $cscArgs
if ($LASTEXITCODE -ne 0) { throw "The compiler returned $LASTEXITCODE" }

$info = Get-Item -LiteralPath $outFile
Write-Host ("Program: {0} ({1} bytes)" -f $info.FullName, $info.Length)
