<div align="center">
  <img src="docs/images/icon.png" width="128" alt="Temperature Tray 应用图标">
  <h1>Temperature Tray</h1>
  <p><b>在 Windows 系统托盘中实时显示 CPU、SSD 和 GPU 温度。</b><br>
  一款小巧的原生 Windows 应用，支持过热提醒、游戏内叠加显示、°C/°F 切换和三语界面。</p>
  <p>
    <a href="https://github.com/umd888-lab/TemperatureTray/releases/latest"><img alt="下载 Windows 版" src="https://img.shields.io/badge/下载-Windows%2010%20%7C%2011-2ea44f?style=for-the-badge&logo=windows11&logoColor=white"></a>
    <img alt="版本 1.9.1" src="https://img.shields.io/badge/版本-1.9.1-0078D4?style=for-the-badge">
    <img alt="无需额外依赖" src="https://img.shields.io/badge/运行时-.NET%20Framework%204.x-512BD4?style=for-the-badge">
  </p>
  <p>
    <a href="README.md">English</a> · <a href="README.ru.md">Русский</a>
  </p>
</div>

---

## 下载

**只需下载一个文件 — 安装程序：**

### [⬇ 下载 TemperatureTray-Setup.exe](https://github.com/umd888-lab/TemperatureTray/releases/latest/download/TemperatureTray-Setup.exe)

- **版本：** 1.9.1 · **系统：** Windows 10 / 11 x64 · **大小：** 约 0.6 MB
- **SHA-256：** `50F3297E3493B59683FC1CCA06E5F2A652BF1687FC540423C3018A8FFF9647B1`
- 所有版本和文件：**[Releases](https://github.com/umd888-lab/TemperatureTray/releases)**

安装程序是一个自包含的单文件：其中已经包含托盘程序、全部翻译、卸载程序和文档。**不需要**单独下载 `TemperatureTray.exe`。仓库根目录中的可执行文件是同一版本的构建产物，供高级用户使用：`TemperatureTray-Setup.exe`（安装程序）、`TemperatureTray.exe`（主程序）和 `Uninstall.exe`（卸载程序）。

> [!NOTE]
> 此构建没有代码签名证书，因此 Windows SmartScreen 可能提示发布者未知。只有在文件来自本官方仓库且 SHA-256 与上方一致时，才选择 **“更多信息” → “仍要运行”**。

## 在哪里找到它

**Temperature Tray** 没有主窗口。安装后，请在 Windows 任务栏右下角、时钟旁边的**通知区域（系统托盘）**中查找它。应用图标是显示 CPU 温度的彩色方块：绿色表示温度正常，温度升高时颜色会改变。将鼠标悬停在上面可查看读数，点击可打开菜单。

<p align="center">
  <img src="docs/images/where-zh.png" width="900" alt="在哪里找到 Temperature Tray：Windows 系统托盘中显示温度的绿色方块">
</p>

**没看到？** 点击托盘图标左侧的 **^** 箭头可展开隐藏的图标。也可以把绿色方块拖到任务栏的可见区域。

## 主要功能

- **托盘实时温度。** CPU 温度直接以数字显示在托盘图标上，背景颜色随温度变化。鼠标悬停时还会显示 SSD 和 GPU 读数（如果传感器可用）。
- **无需额外下载的 AMD 支持。** 在 AMD Ryzen 上，CPU 和集成显卡温度来自已安装的 AMD 显示驱动程序自带的 AMD Display Library (ADL)。无需额外工具或驱动程序；如果驱动程序未提供传感器，则相应读数不会显示。
- **过热保护。** 可为 CPU、SSD 和 GPU 分别设置阈值。温度超过阈值并持续设定时间后会显示通知；如果继续升高，还会出现严重警告。阈值可以关闭。
- **°C / °F。** 整个界面都可以在摄氏度和华氏度之间切换：托盘数字、提示、菜单、游戏叠加层、通知、关于窗口甚至阈值对话框都会自动换算。
- **带 FPS 的游戏内叠加层。** 可选在全屏游戏画面左上角显示当前温度和游戏 FPS。FPS 通过 ETW 读取显卡驱动的 Present 事件，不会注入游戏进程。
- **更新检查。** 启动时和每天自动检查，也可从“关于”窗口手动检查 GitHub Releases；发现新版本后可在原位置下载并安装。会检查文件大小、SHA-256（如果 GitHub 提供）和安装程序内的版本号。可以在“设置”中关闭自动检查；不会发送遥测数据。
- **三种语言。** English（默认）、Русский 和简体中文 — 应用、安装程序和卸载程序均支持。安装时可以选语言，之后也可以在菜单中随时更改。
- **为 Windows 打造。** 支持高 DPI，原生系统托盘集成，通过任务计划程序实现自启动，采用 Fluent 风格窗口。没有服务器、遥测或多余的后台服务。唯一的网络访问是检查 GitHub Releases 更新。

## 截图

<table>
<tr>
<td align="center"><img src="docs/images/menu-zh.png" width="238" alt="Temperature Tray 托盘菜单"><br><sub>带实时读数的托盘菜单</sub></td>
<td align="center"><img src="docs/images/settings-zh.png" width="261" alt="Temperature Tray 设置"><br><sub>所有设置集中在一处</sub></td>
<td align="center"><img src="docs/images/units-zh.png" width="163" alt="摄氏度与华氏度选择"><br><sub>摄氏度或华氏度</sub></td>
</tr>
</table>

<table>
<tr>
<td align="center"><img src="docs/images/threshold-zh.png" width="420" alt="过热阈值对话框"><br><sub>编辑 CPU 过热阈值</sub></td>
<td align="center"><img src="docs/images/installer-zh.png" width="420" alt="Temperature Tray 安装程序"><br><sub>安装程序 — 安装前选择语言</sub></td>
</tr>
</table>

<p align="center">
  <img src="docs/images/overlay-example.png" width="620" alt="温度叠加层示例"><br>
  <sub>游戏内叠加层（示意示例，背景为模拟游戏画面）</sub>
</p>

<p align="center">
  <img src="docs/images/overlay-fps-example.png" width="820" alt="带温度和 FPS 的叠加层"><br>
  <sub>带 FPS 的叠加层（全屏 Direct3D 测试窗口的实际输出）</sub>
</p>

### 同一界面，三种语言

<p align="center">
  <img src="docs/images/languages-zh.png" width="149" alt="语言选择菜单"><br>
  <sub>设置 → 语言</sub>
</p>

<table>
<tr>
<td align="center"><img src="docs/images/about-en.png" width="260" alt="英文版关于窗口"><br><sub>English</sub></td>
<td align="center"><img src="docs/images/about-ru.png" width="260" alt="俄文版关于窗口"><br><sub>Русский</sub></td>
<td align="center"><img src="docs/images/about-zh.png" width="260" alt="中文版关于窗口"><br><sub>简体中文</sub></td>
</tr>
</table>

## 安装

1. 打开 **[Releases](https://github.com/umd888-lab/TemperatureTray/releases/latest)**，下载 **`TemperatureTray-Setup.exe`**。
2. 运行安装程序。在 **安装语言** 列表中选择 **English**、**Русский** 或 **简体中文** — 安装界面和安装后的应用都会使用所选语言。
3. 如有需要，修改安装目录（默认 `C:\Program Files\TemperatureTray`）、自启动和立即启动选项，然后点击 **安装** 并确认管理员权限提示。
4. 托盘区域会出现温度图标。左键或右键点击图标即可打开菜单。

**系统要求：** Windows 10 或 11 x64。程序使用 Windows 自带的 .NET Framework 4.x。读取 SSD 的 SMART 数据需要管理员权限；安装程序会以所需权限创建自启动任务。

## 使用方法

- **将鼠标悬停**在托盘图标上可查看 CPU、SSD 和 GPU 读数。
- **点击**图标打开菜单。
- **设置 → 图标样式** — 选择托盘数字的外观。
- **设置 → 温度单位** — 摄氏度或华氏度。
- **设置 → 提醒前的等待时间** — 温度超过阈值并持续多久后才提醒（立即、30 秒、1 分钟、2 分钟或 5 分钟）。
- **设置 → CPU / SSD / GPU 过热阈值…** — 点击阈值，输入整数后按确定。输入 `0` 可关闭对应传感器的提醒。在华氏度模式下，对话框使用 °F 并自动换算。
- **设置 → 随 Windows 启动** — 开启或关闭自启动。
- **设置 → 在游戏中显示** — 开启游戏内叠加层。
- **设置 → 语言** — 直接在应用内切换 **English**、**Русский** 和 **简体中文**。

**提醒规则：** 默认情况下，温度持续高于阈值 60 秒（容差 3 °C）后会显示通知；如果继续高于阈值 10 °C 达 120 秒，则显示严重警告。默认阈值：CPU 80 °C、SSD 85 °C、GPU 85 °C — 都可以在设置中修改。

## 仓库结构

| 路径 | 说明 |
|---|---|
| [`src/`](src) | 应用源代码（C# / WinForms，.NET Framework 4.x）。 |
| [`build/`](build) | 图标资源和构建脚本：`app.ico`、`app-icon.png`、`make_app_icon.py`、`build-app.ps1`、`build-uninstaller.ps1`、`build-installer.ps1`。 |
| [`docs/images/`](docs/images) | 本 README 使用的截图。 |
| [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md) | 详细的内部技术说明（俄语）。 |
| [`docs/TEST-AMD.md`](docs/TEST-AMD.md) | 在 Ryzen 7 H 255 + Radeon 780M 上的 AMD 传感器验证（俄语）。 |
| [`docs/TEST-FPS.md`](docs/TEST-FPS.md) | 在 Windows 11 上验证游戏内 FPS（俄语）。 |
| [`docs/TEST-UPDATE.md`](docs/TEST-UPDATE.md) | 更新机制验证（俄语）。 |
| `labels.en.json`, `labels.json`, `labels.zh.json` | 界面本地化文本：英语（默认）、俄语、简体中文。 |
| `INSTRUCTIONS.txt`, `ОБНОВЛЕНИЕ.txt` | 用户指南和更新说明（俄语）。 |
| `TemperatureTray-Setup.exe`, `TemperatureTray.exe`, `Uninstall.exe` | 1.9.1 版本的发布文件。 |

## 从源码构建

图形界面使用纯 C# 编写，可直接用 .NET Framework 自带的 `csc.exe` 编译，不需要 Visual Studio 或 NuGet 包。`build/build-app.ps1` 从 `src/` 构建托盘程序 `TemperatureTray.exe`，`build/build-uninstaller.ps1` 构建 `Uninstall.exe`，`build/build-installer.ps1` 将发行文件压缩进单文件安装程序，并从 `src/Installer.cs` 等文件编译安装程序。Python 3（Pillow 和 NumPy）仅用于通过 `build/make_app_icon.py` 从 `build/app-icon-source.png` 重新生成应用图标。

## 发布更新

应用内的更新检查读取本仓库最新的 GitHub Release，并查找名为 `TemperatureTray-Setup.exe` 的资源。要让某个版本作为更新提供：

1. 更新 `src/AssemblyInfo.cs`、`src/SetupAssemblyInfo.cs`、`src/UninstallAssemblyInfo.cs` 以及 `Program.cs` 中的备用版本号，然后重新构建应用、卸载程序和安装程序。
2. 提交并打上发布标签（例如 `v1.9.1`）。
3. 用该标签创建 GitHub Release，并上传 `TemperatureTray-Setup.exe`。

仅有分支中的标签或文件不会触发应用内更新，因为检查使用的是 releases API。应用会检查资源大小、GitHub 提供的 SHA-256（如果有）以及下载的安装程序内部的版本号。

## 作者

**由 [umd888_lab](https://github.com/umd888-lab) 创建。来自俄罗斯，满怀爱意 😎**
