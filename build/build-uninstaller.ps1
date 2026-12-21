#Requires -Version 5.1
<#
  build-uninstaller.ps1 - build Uninstall.exe.

  The uninstaller uses the same installer engine (Installer.cs) and the same
  UI helpers as the setup program, but has its own entry point and version
  metadata.

  Usage:
    powershell -ExecutionPolicy Bypass -File .\build-uninstaller.ps1 [-ProjectDir <root>] [-OutDir <dir>]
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
    'UninstallAssemblyInfo.cs',
    'Paths.cs',
    'Dpi.cs',
    'Fluent.cs',
    'Icons.cs',
    'Settings.cs',
    'Installer.cs',
    'Uninstall.cs'
)

$outFile = Join-Path $OutDir 'Uninstall.exe'
$icon = Join-Path $ProjectDir 'build\app.ico'
$appIcon = Join-Path $ProjectDir 'build\app-icon.png'

$cscArgs = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/main:TemperatureTray.UninstallProgram')
if (Test-Path $icon) { $cscArgs += ('/win32icon:"' + $icon + '"') }
if (Test-Path $appIcon) { $cscArgs += ('/resource:"' + $appIcon + '",AppIcon.png') }
$cscArgs += ('/out:"' + $outFile + '"')
$cscArgs += '/reference:System.dll'
$cscArgs += '/reference:System.Drawing.dll'
$cscArgs += '/reference:System.Windows.Forms.dll'
$cscArgs += '/reference:System.Management.dll'
foreach ($name in $files) {
    $path = Join-Path (Join-Path $ProjectDir 'src') $name
    if (-not (Test-Path $path)) { throw "Source file not found: $path" }
    $cscArgs += ('"' + $path + '"')
}

& $csc $cscArgs
if ($LASTEXITCODE -ne 0) { throw "The compiler returned $LASTEXITCODE" }

$info = Get-Item -LiteralPath $outFile
Write-Host ("Uninstaller: {0} ({1} bytes)" -f $info.FullName, $info.Length)
