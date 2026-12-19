[![GitHub release](https://img.shields.io/github/release/weskongxing/Bulk-Crap-Uninstaller.svg)](https://github.com/weskongxing/Bulk-Crap-Uninstaller/releases)
[![CI](https://github.com/weskongxing/Bulk-Crap-Uninstaller/actions/workflows/ci.yaml/badge.svg)](https://github.com/weskongxing/Bulk-Crap-Uninstaller/actions/workflows/ci.yaml)
[![License: Apache-2.0](https://img.shields.io/badge/License-Apache_2.0-blue.svg)](Licence.txt)

# Fluent Uninstaller (FU) v0.6.0

**Fluent Uninstaller (FU)** is a free, open-source Windows bulk program uninstaller built with **WinUI 3** and the **Microsoft Windows 11 Fluent Design System**. It is designed for removing large numbers of applications cleanly with minimal manual effort — detecting orphaned/unregistered programs, automating uninstaller queues, cleaning up leftover files and registry entries, and managing Windows startup items in a native Fluent interface.

Fluent Uninstaller is an independent WinUI 3 project licensed under the **Apache License 2.0** (`Licence.txt` / `NOTICE`), free for both personal and commercial use.

- **Repository & Homepage**: [github.com/weskongxing/Bulk-Crap-Uninstaller](https://github.com/weskongxing/Bulk-Crap-Uninstaller)
- **Releases**: [GitHub Releases](https://github.com/weskongxing/Bulk-Crap-Uninstaller/releases)
- **Issues & Feedback**: [Open an Issue](https://github.com/weskongxing/Bulk-Crap-Uninstaller/issues/new)

---

## Key Features

- **Native Windows 11 Fluent Design (WinUI 3 / Windows App SDK 1.8)**
  - Custom integrated TitleBar, Segoe UI Variable typography, and Segoe Fluent Icons.
  - Real-time appearance customization without restart: **Theme** (`System` / `Light` / `Dark`), **Accent Color** (follow Windows system accent or custom Fluent palette + full ColorPicker), **4 Window Backdrop Materials** (`Mica`, `Mica Alt`, `Acrylic`, `Thin Acrylic`), and **Colorblind-friendly** semantic row colors.
  - Pure .NET 8 + WinUI 3 codebase with **zero WinForms** (`System.Windows.Forms`) or legacy UI dependencies.
- **Broad Application Detection**
  - Standard Win32 / MSI / NSIS / Inno Setup / InstallShield uninstallers, Microsoft Store (UWP/AppX) apps, Steam games, Oculus apps, Windows Features, Windows Updates, Scoop apps, Script Tweaks, and unregistered/orphaned install folders.
  - Background digital-signature verification with local certificate caching.
- **Powerful Bulk Uninstallation & Leftover Cleanup**
  - Guided 5-step Uninstall Wizard (related applications, queue review & intelligent ordering, running-process monitor, concurrency & automation options, final confirmation).
  - Quiet/automated uninstallation with failed-silent fallback retry, sleep prevention, pre/post commands, and System Restore point creation.
  - Confidence-scored leftover scanner with NTFS-compressed backup before deletion and SYSTEM/read-only folder removal support.
- **Built-in System Utilities & Automation**
  - **Startup Manager** (also launchable standalone via `FluentUninstaller.exe /sm`).
  - **Window & File Targeter** (drag crosshair onto any window or pick files/folders to locate and uninstall the owning app).
  - Interactive **TreeMap** disk-usage view, **Basic & Advanced `.bcul` filters**, multi-app **Properties Inspector**, and export to `.bat`, `.ps1`, XML, JSON, or CSV.
  - Headless CLI (`BCU-console.exe`) for scripted listing and uninstallation.
  - **22 languages** consolidated under `source/Languages/`.

---

## Download

Get the latest release from the [GitHub Releases page](https://github.com/weskongxing/Bulk-Crap-Uninstaller/releases), or grab recent build artifacts from [GitHub Actions](https://github.com/weskongxing/Bulk-Crap-Uninstaller/actions/workflows/ci.yaml).

### Release Variants (`x64` & `ARM64`)

- **Setup**: Installs Fluent Uninstaller as a standard Windows application (or extracts in Portable mode).
- **Portable (Self-Contained)**: Stand-alone archive bundling both the .NET 8 Runtime and Windows App Runtime 1.8 (`WindowsAppSDKSelfContained=true`) — no runtime prerequisites needed.
- **Framework-Dependent**: Compact stand-alone archive requiring the [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) and [Windows App Runtime 1.8](https://learn.microsoft.com/windows/apps/windows-app-sdk/downloads) installed on the system.

---

## System Requirements

- **Operating System**: Windows 10 version 2004 (build 19041) or later, or Windows 11.
- **Architecture**: `x64` or `ARM64`.
- **Privileges**: Administrator privileges (UAC) are required for full uninstallation, registry inspection, and leftover cleanup.
- **Runtime** *(Framework-Dependent variant only)*: .NET 8 Desktop Runtime + Windows App Runtime 1.8.

---

## Building from Source

### Prerequisites

- Visual Studio 2022 (17.x+) or Visual Studio Build Tools with:
  - **.NET 8 SDK**
  - **Windows 11 SDK (`10.0.26100.0`)**
  - **MSBuild** (Visual Studio MSBuild is required because `UninstallTools.csproj` includes `<COMReference Include="Scripting">`)
  - **C++ Desktop / MFC** workload *(optional, only needed to compile the Win32 `BCU-launcher` stub)*
- [Inno Setup 6.4+](https://jrsoftware.org/isinfo.php) *(optional, for building the installer from `installer/BcuSetup.iss`)*

### Build & Test Commands

```powershell
# Restore & build the full x64 Release solution using Visual Studio MSBuild
msbuild source\BulkCrapUninstaller.sln /restore /t:Build /m /p:Configuration=Release /p:Platform=x64 /verbosity:minimal

# Build and run the automated test suite
msbuild source\BulkCrapUninstallerTests\BulkCrapUninstallerTests.csproj /t:Build /m /p:Configuration=Release /p:Platform=x64 /verbosity:minimal
dotnet test source\BulkCrapUninstallerTests\BulkCrapUninstallerTests.csproj -c Release -p:Platform=x64 --no-build
```

To publish both **Portable (Self-Contained)** and **Framework-Dependent** `win-x64` & `win-arm64` bundles, run:

```cmd
publish.bat
```

---

## License & Acknowledgments

Fluent Uninstaller is licensed under the **Apache License 2.0** — see [Licence.txt](Licence.txt) and [NOTICE](NOTICE) for full terms and third-party attributions.

The pure .NET uninstallation, detection, and leftover-scanning backend engines are derived from the Apache 2.0 open-source **Bulk Crap Uninstaller** project; Fluent Uninstaller is maintained independently as a modernized WinUI 3 Fluent Design application.
