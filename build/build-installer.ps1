#Requires -Version 5.1
<#
  build-installer.ps1 - build the single-file installer of the program.

  The installer is one .exe file. The whole program (the tray program, the
  texts, the scripts and the documentation) is put inside it as compressed
  resources, so that nothing else is needed to install the program.

  Every file of the distribution is compressed with gzip and becomes one
  resource (payload.00, payload.01, ...). The list of the files is the
  resource payload.manifest: one line per file, the number of the resource,
  a tab and the name of the file.

  Usage:
    powershell -ExecutionPolicy Bypass -File .\build-installer.ps1 `
        -SourceDir "G:\MyDisk\distr\lhm-server" `
        -OutDir   "C:\out"

  NOTE: ASCII-only on purpose. PowerShell 5.1 reads .ps1 without BOM as ANSI
  and breaks on non-ASCII bytes.
#>

[CmdletBinding()]
param(
    [string]$SourceDir = '',
    [string]$OutDir = '',
    [string]$ProjectDir = '',
    [string]$WorkDir = ''
)

$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrEmpty($ProjectDir)) { $ProjectDir = Split-Path -Parent $PSScriptRoot }
if ([string]::IsNullOrEmpty($SourceDir)) { $SourceDir = $ProjectDir }
if ([string]::IsNullOrEmpty($OutDir)) { $OutDir = $ProjectDir }
if ([string]::IsNullOrEmpty($WorkDir)) { $WorkDir = Join-Path $env:TEMP 'TemperatureTray-payload' }

$csc = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "csc.exe was not found: $csc" }

if (-not (Test-Path $SourceDir)) { throw "The source folder was not found: $SourceDir" }

# --- the files that go into the installer -----------------------------------
# The installer itself and the old script of the tray do not go inside:
# the installer must not contain a copy of itself.
$skip = @('temperaturetray-setup.exe', 'temperaturemonitor-setup.exe', 'sensor-tray.ps1', 'sensor.ico',
    'readme.md', 'readme.ru.md', 'readme.zh.md')

$files = @()
foreach ($f in (Get-ChildItem -LiteralPath $SourceDir -File | Sort-Object Name)) {
    if ($f.Extension -eq '.log') { continue }
    if ($f.Extension -eq '.pid') { continue }
    if ($skip -contains $f.Name.ToLowerInvariant()) { continue }
    $files += $f
}

if ($files.Count -eq 0) { throw "There is nothing to put into the installer." }

Write-Host ("Files in the installer: " + $files.Count)
foreach ($f in $files) { Write-Host ("  {0,-26} {1,8}" -f $f.Name, $f.Length) }

# --- the work folder --------------------------------------------------------
if (Test-Path -LiteralPath $WorkDir) { Remove-Item -LiteralPath $WorkDir -Recurse -Force }
New-Item -ItemType Directory -Path $WorkDir | Out-Null

$utf8 = New-Object System.Text.UTF8Encoding($false)

# --- compress the files -----------------------------------------------------
$manifest = New-Object System.Text.StringBuilder
$resources = @()

for ($i = 0; $i -lt $files.Count; $i++) {
    $id = $i.ToString('00')
    $name = $files[$i].Name
    $gz = Join-Path $WorkDir ("payload." + $id + ".gz")

    $input = [System.IO.File]::OpenRead($files[$i].FullName)
    try {
        $output = [System.IO.File]::Create($gz)
        try {
            $gzip = New-Object System.IO.Compression.GZipStream($output, [System.IO.Compression.CompressionMode]::Compress)
            try {
                $buffer = New-Object byte[] 65536
                $read = 0
                while (($read = $input.Read($buffer, 0, $buffer.Length)) -gt 0) {
                    $gzip.Write($buffer, 0, $read)
                }
            }
            finally { $gzip.Dispose() }
        }
        finally { $output.Dispose() }
    }
    finally { $input.Dispose() }

    [void]$manifest.Append($id + "`t" + $name + "`n")
    $resources += ,@($gz, ('payload.' + $id))
}

$manifestFile = Join-Path $WorkDir 'payload.manifest'
[System.IO.File]::WriteAllText($manifestFile, $manifest.ToString(), $utf8)
$resources += ,@($manifestFile, 'payload.manifest')

# --- compile ----------------------------------------------------------------
$outFile = Join-Path $OutDir 'TemperatureTray-Setup.exe'
if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Path $OutDir | Out-Null }

$src = Join-Path $ProjectDir 'src'
$icon = Join-Path $ProjectDir 'build\app.ico'
if (-not (Test-Path $icon)) { $icon = Join-Path $WorkDir 'app.ico' }
$appIcon = Join-Path $ProjectDir 'build\app-icon.png'

$args = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+')
if (Test-Path $icon) { $args += ('/win32icon:"' + $icon + '"') }
if (Test-Path $appIcon) { $args += ('/resource:"' + $appIcon + '",AppIcon.png') }
$args += ('/out:"' + $outFile + '"')
$args += '/reference:System.dll'
$args += '/reference:System.Drawing.dll'
$args += '/reference:System.Windows.Forms.dll'
$args += '/reference:System.Management.dll'
foreach ($r in $resources) { $args += ('/resource:"' + $r[0] + '",' + $r[1]) }
$args += ('"' + (Join-Path $src 'SetupAssemblyInfo.cs') + '"')
$args += ('"' + (Join-Path $src 'Paths.cs') + '"')
$args += ('"' + (Join-Path $src 'Dpi.cs') + '"')
$args += ('"' + (Join-Path $src 'Fluent.cs') + '"')
$args += ('"' + (Join-Path $src 'Icons.cs') + '"')
$args += ('"' + (Join-Path $src 'Settings.cs') + '"')
$args += ('"' + (Join-Path $src 'Installer.cs') + '"')

Write-Host ''
Write-Host 'Compiling the installer...'
& $csc $args
if ($LASTEXITCODE -ne 0) { throw "The compiler returned $LASTEXITCODE" }

$info = Get-Item -LiteralPath $outFile
Write-Host ''
Write-Host ("Installer: {0} ({1} bytes)" -f $info.FullName, $info.Length)
