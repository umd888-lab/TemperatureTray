<div align="center">
  <img src="docs/images/icon.png" width="128" alt="Temperature Tray application icon">
  <h1>Temperature Tray</h1>
  <p><b>Live CPU, SSD and GPU temperatures — right in your Windows system tray.</b><br>
  A small native Windows app with overheat alerts, a game overlay, °C/°F switching and a trilingual interface.</p>
  <p>
    <a href="https://github.com/umd888-lab/TemperatureTray/releases/latest"><img alt="Download for Windows" src="https://img.shields.io/badge/Download-Windows%2010%20%7C%2011-2ea44f?style=for-the-badge&logo=windows11&logoColor=white"></a>
    <img alt="Version 1.9.0" src="https://img.shields.io/badge/version-1.9.0-0078D4?style=for-the-badge">
    <img alt="No dependencies" src="https://img.shields.io/badge/runtime-.NET%20Framework%204.x-512BD4?style=for-the-badge">
  </p>
  <p>
    <a href="README.ru.md">Русский</a> · <a href="README.zh.md">简体中文</a>
  </p>
</div>

---

## Download

**You only need one file — the installer:**

### [⬇ Download TemperatureTray-Setup.exe](https://github.com/umd888-lab/TemperatureTray/releases/latest/download/TemperatureTray-Setup.exe)

- **Version:** 1.9.0 · **OS:** Windows 10 / 11 x64 · **Size:** ~0.6 MB
- **SHA-256:** `E4456B99AF16C624A13F3035A3E3E51F3AA578D3EF4CEB2CA5A1BBF31134CDB4`
- All versions and assets: **[Releases](https://github.com/umd888-lab/TemperatureTray/releases)**

The installer is a single self-contained file: it already includes the tray app, all translations, the uninstaller and the documentation. Downloading `TemperatureTray.exe` separately is **not** required. The compiled files in the repository root are the same build artifacts for advanced users: `TemperatureTray-Setup.exe` (installer), `TemperatureTray.exe` (main app) and `Uninstall.exe`.

> [!NOTE]
> The build is not code-signed, so Windows SmartScreen may warn about an unknown publisher. Use **More info → Run anyway** only if you downloaded the file from this official repository and the SHA-256 matches.

## Where to find it

Temperature Tray has no main window. After installation look at the **notification area (system tray)** at the bottom-right of the Windows taskbar, next to the clock. The app is the coloured square with the CPU temperature in degrees — green means normal, and the colour changes as it gets hotter. Hover over it for readings, or click it to open the menu.

<p align="center">
  <img src="docs/images/where-en.png" width="900" alt="Where to find Temperature Tray: the green tile with temperature digits in the Windows system tray">
</p>

**Don’t see the tile?** Click the **^** chevron to the left of the tray icons to show hidden icons. You can also drag the green tile onto the visible part of the taskbar.

## What it does

- **Live temperature in the system tray.** The CPU temperature is drawn as digits directly on the tray icon; the background colour reflects how hot it is. SSD and GPU readings are shown in the tooltip when available.
- **AMD support without extra downloads.** On AMD Ryzen, CPU and integrated-graphics temperatures come from the AMD Display Library (ADL) built into the installed AMD display driver. No additional utilities or drivers are required; if the driver does not expose a sensor, the reading is simply omitted.
- **Overheat protection.** Set individual thresholds for CPU, SSD and GPU. If a sensor stays above its threshold for the selected time, you get a notification; a second, critical warning follows if it keeps rising. Everything is configurable, including turning a threshold off.
- **°C / °F.** Switch the whole interface between Celsius and Fahrenheit: tray digits, tooltips, menu, overlay, notifications, About window and even the threshold dialogs are converted.
- **In-game overlay with FPS.** Optionally show live temperatures and the game's FPS in the top-left corner above fullscreen games. FPS is counted from the graphics driver's Present events through ETW, without injecting into the game.
- **Update check.** Check GitHub Releases automatically (at startup and once a day) or on demand from the tray menu or About window; a newer release can be downloaded and installed in place. The check verifies the asset size, SHA-256 when GitHub provides it, and the version inside the installer. Automatic checks can be turned off; no telemetry is sent.
- **Three languages.** English (default), Русский and 简体中文 — for the app, installer and uninstaller. The language can be chosen during installation or changed later in the menu.
- **Made for Windows.** High-DPI aware, native notification-area integration, autostart via Task Scheduler, modern Fluent-style windows, no server, no telemetry, no background services other than the tray app itself. The only network access is the update check to GitHub Releases.

## Screenshots

<table>
<tr>
<td align="center"><img src="docs/images/menu-en.png" width="238" alt="Temperature Tray tray menu"><br><sub>Tray menu with live readings</sub></td>
<td align="center"><img src="docs/images/settings-en.png" width="302" alt="Temperature Tray settings"><br><sub>Every setting in one place</sub></td>
<td align="center"><img src="docs/images/units-en.png" width="242" alt="Celsius and Fahrenheit choice"><br><sub>Celsius or Fahrenheit</sub></td>
</tr>
</table>

<table>
<tr>
<td align="center"><img src="docs/images/threshold-en.png" width="420" alt="Overheat threshold dialog"><br><sub>Editing the CPU overheat threshold</sub></td>
<td align="center"><img src="docs/images/installer-en.png" width="420" alt="Temperature Tray installer"><br><sub>Installer — choose the language before installing</sub></td>
</tr>
</table>

<p align="center">
  <img src="docs/images/overlay-example.png" width="620" alt="Temperature overlay example"><br>
  <sub>In-game overlay (illustrative example on a mock game background)</sub>
</p>

<p align="center">
  <img src="docs/images/overlay-fps-example.png" width="820" alt="Overlay with temperatures and FPS"><br>
  <sub>Overlay with FPS (real output on a fullscreen Direct3D test window)</sub>
</p>

### One interface, three languages

<p align="center">
  <img src="docs/images/languages-en.png" width="149" alt="Language menu"><br>
  <sub>Settings → Language</sub>
</p>

<table>
<tr>
<td align="center"><img src="docs/images/about-en.png" width="260" alt="About window in English"><br><sub>English</sub></td>
<td align="center"><img src="docs/images/about-ru.png" width="260" alt="About window in Russian"><br><sub>Русский</sub></td>
<td align="center"><img src="docs/images/about-zh.png" width="260" alt="About window in Chinese"><br><sub>简体中文</sub></td>
</tr>
</table>

## Installation

1. Open **[Releases](https://github.com/umd888-lab/TemperatureTray/releases/latest)** and download **`TemperatureTray-Setup.exe`**.
2. Run the installer. In the **Installer language** list choose **English**, **Русский** or **简体中文** — the installer interface and the installed app will use that language.
3. Check the installation folder (default: `C:\Program Files\TemperatureTray`), the autostart and launch options, then click **Install** and confirm the administrator prompt.
4. The tray icon appears in the notification area. Left- or right-click it to open the menu.

**Requirements:** Windows 10 or 11 x64. The app uses .NET Framework 4.x, which is already part of Windows. Reading SMART data from the SSD requires administrator rights; the installer sets up the autostart task with the required privileges.

## Using it

- **Hover** over the tray icon to see CPU, SSD and GPU readings.
- **Click** the icon to open the menu.
- **Settings → Icon style** — choose how the tray digits look.
- **Settings → Temperature units** — Celsius or Fahrenheit.
- **Settings → Time until notification** — how long a temperature must stay above the threshold before warning (immediately, 30 s, 1 min, 2 min or 5 min).
- **Settings → CPU / SSD / GPU overheat threshold…** — click a threshold, enter a whole number and press OK. `0` disables the warning for that sensor. In Fahrenheit mode the dialog works in °F and converts automatically.
- **Settings → Start with Windows** — toggle autostart.
- **Settings → Show in games** — enable the in-game overlay.
- **Settings → Language** — switch between **English**, **Русский** and **简体中文** directly from the app.

**How alerts work:** by default, a notification appears when a temperature stays above its threshold for 60 seconds (with a 3 °C tolerance). If it stays 10 °C above the threshold for another 120 seconds, a critical warning is shown. The defaults are CPU 80 °C, SSD 85 °C and GPU 85 °C; everything can be changed in Settings.

## Repository layout

| Path | Description |
|---|---|
| [`src/`](src) | Application source code (C# / WinForms, .NET Framework 4.x). |
| [`build/`](build) | Application icon assets and build scripts: `app.ico`, `app-icon.png`, `make_app_icon.py`, `build-app.ps1`, `build-uninstaller.ps1`, `build-installer.ps1`. |
| [`docs/images/`](docs/images) | Screenshots used in this README. |
| [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md) | Detailed engineering notes (in Russian). |
| [`docs/TEST-AMD.md`](docs/TEST-AMD.md) | AMD sensor verification on Ryzen 7 H 255 + Radeon 780M (in Russian). |
| [`docs/TEST-FPS.md`](docs/TEST-FPS.md) | In-game FPS verification on Windows 11 (in Russian). |
| [`docs/TEST-UPDATE.md`](docs/TEST-UPDATE.md) | Update-check verification (in Russian). |
| `labels.en.json`, `labels.json`, `labels.zh.json` | UI translations: English (default), Russian and Simplified Chinese. |
| `INSTRUCTIONS.txt`, `ОБНОВЛЕНИЕ.txt` | User guide and update notes (in Russian). |
| `TemperatureTray-Setup.exe`, `TemperatureTray.exe`, `Uninstall.exe` | Version 1.9.0 release binaries. |

## Building from source

The GUI application is plain C# compiled with the .NET Framework `csc.exe` (the C# compiler shipped with Windows). No Visual Studio or NuGet packages are required. `build/build-app.ps1` builds the tray app from `src/` into `TemperatureTray.exe`, `build/build-uninstaller.ps1` builds `Uninstall.exe`, and `build/build-installer.ps1` compresses the distribution files into the single-file installer and compiles the installer from `src/Installer.cs` and related files. Python 3 with Pillow and NumPy is used only to regenerate the app icon via `build/make_app_icon.py` from `build/app-icon-source.png`.

## Publishing a release

The in-app update check reads the latest GitHub Release of this repository and expects an asset named `TemperatureTray-Setup.exe`. To make a version available as an update:

1. Bump the version in `src/AssemblyInfo.cs`, `src/SetupAssemblyInfo.cs`, `src/UninstallAssemblyInfo.cs` and the fallback in `Program.cs`; rebuild the app, uninstaller and installer.
2. Commit and tag the release (for example `v1.9.0`).
3. Create a GitHub Release from that tag and attach `TemperatureTray-Setup.exe`.

Tags or files in the branch alone do not trigger the in-app update, because the check uses the releases API. The app verifies the asset size, the SHA-256 digest when GitHub provides it, and the version inside the downloaded installer.

## Credits

**Created by [umd888_lab](https://github.com/umd888-lab). From Russia with love 😎**
