# CoreHush (`smitlad01/CoreHush`)

CoreHush is a free, open-source (MIT) Windows 10/11 process utility (v2.5.1, featuring a standalone native C#/WPF desktop app + optional Node.js web console) that persistently enables or disables Windows Efficiency mode, learns per-app foreground/background usage locally under 200 MB RAM, recommends safe optimizations, and auto-kills tray apps on window close—without touching Windows Update (`wuauserv`, `tiworker`, `trustedinstaller`) or Windows Defender (`MsMpEng.exe`, `SecurityHealthService.exe`).

| Feature | CoreHush (`smitlad01/CoreHush`) | Windows Task Manager Efficiency Mode |
| :--- | :--- | :--- |
| **Persistence across restarts** | Yes — rules saved in `rules.json` and re-applied automatically | No — resets as soon as the process exits |
| **Auto-kill on window close** | Yes — terminates lingering tray trees (~500ms window polling) | No — manual End Task only |
| **Rule-based control** | Yes — EcoQoS, Normal Mode, Auto-Kill, Quarantine, and RAM limits | No — one-off manual toggle per process |
| **Price & license** | Free, open-source (MIT License) | Built into Windows 11 (proprietary) |

![CoreHush Windows 10 and 11 process governor and EcoQoS dashboard preview](https://raw.githubusercontent.com/smitlad01/CoreHush/main/docs/og-preview.png)

<div align="center">

![CoreHush Logo](https://raw.githubusercontent.com/smitlad01/CoreHush/main/docs/icon.png)

### CoreHush (CoreHush) — Open-Source Windows 11 & 10 Process Governor, RAM Trimmer, and Auto-Kill Daemon
**Reduce CPU usage and RAM usage, persistently enable or disable Efficiency Mode for any app (Windows EcoQoS), and auto-kill lingering tray processes without breaking your system.**

<sub>Built by **Smit Lad** (`smitlad01`) • `smitlad01 CoreHush` • Official Website: [https://smitlad01.github.io/corehush/](https://smitlad01.github.io/corehush/)</sub>

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![Platform: Windows 10 | 11](https://img.shields.io/badge/Platform-Windows%2010%20%7C%2011%20(x64)-0078D6.svg?logo=windows)](SAFETY.md)
[![Zero Telemetry](https://img.shields.io/badge/Telemetry-Zero%20(100%25%20Local)-brightgreen.svg)](PRIVACY.md)
[![Security Policy](https://img.shields.io/badge/Security-Protected%20Core-emerald.svg)](SECURITY.md)
[![CoreHush CI](https://github.com/smitlad01/corehush/actions/workflows/ci.yml/badge.svg)](https://github.com/smitlad01/corehush/actions/workflows/ci.yml)
[![GitHub Stars](https://img.shields.io/github/stars/smitlad01/CoreHush?style=social)](https://github.com/smitlad01/corehush)

<p align="center">
  <a href="https://github.com/smitlad01/corehush/releases/latest/download/CoreHush_Setup_v2.5.1.exe">
    <img src="https://img.shields.io/badge/Download_Setup_.EXE-CoreHush_v2.5.1-2ea44f?style=for-the-badge&logo=windows&logoColor=white" height="42" alt="Download CoreHush Setup .exe" />
  </a>
</p>
<p align="center">
  <b><a href="https://github.com/smitlad01/corehush/releases/latest">⚡ Download CoreHush v2.5.1 from GitHub Releases (Installer .exe & Portable .zip)</a></b><br>
  <sub>Standard Windows Setup • Pre-flight Permission Checks • Zero Telemetry • 1-Click Install • <a href="https://smitlad01.github.io/corehush/">Project Website</a></sub>
</p>

[Features](#features) • [Efficiency Mode Guide](#how-to-enable-or-disable-efficiency-mode-ecoqos-for-any-app) • [Reduce CPU & RAM](#how-to-reduce-background-cpu--ram-usage) • [Installation](#installation) • [How It Works](#how-it-works) • [FAQ](#faq) • [API](#api)

</div>

---

## The Problem CoreHush Solves

Have you ever clicked the `X` button on Discord, Spotify, Steam, or heavy productivity tools, only to discover later in Task Manager that **6 to 12 background helper processes are still running**, eating 800+ MB of RAM and draining your laptop battery?

- ❌ Most modern desktop apps (Electron, Chromium, Game Launchers) refuse to quit when closed, hiding silently in the system tray.
- ❌ Windows Task Manager forces you to manually find and "End Task" or toggle Efficiency Mode every single time an app restarts.
- ❌ Background updaters and telemetry workers frequently wake up CPU cores, causing micro-stutter in games and draining battery.

**CoreHush fixes this permanently.** It runs quietly as a background daemon and gives you persistent control over Windows Efficiency Mode (EcoQoS), opt-in RAM working-set trimming, and application lifecycles.

---

## Features

- ⚡ **Auto-Kill on Window Close**: When you close a configured application by clicking its `X`, its lingering process tree is terminated on the next watcher cycle (~500ms polling). No more ghost tray apps running in the background.
- 🍃 **Hardware EcoQoS Throttling**: Automatically clamps designated background processes to Microsoft Windows EcoQoS (Efficiency Mode) and idle CPU scheduling, down-clocking execution to low-power efficiency cores.
- 🛡️ **Immutable Protected Core**: Built-in, hardcoded guardrails (`TerminationExcludes` & `ProtectedCoreApps`) prevent terminating or quarantining essential Windows OS processes (`explorer`, `taskmgr`, `csrss`, `lsass`, `svchost`, `winlogon`, `wininit`, `smss`, `dwm`, `services`) and Windows Update/Defender (`wuauserv`, `usosvc`, `tiworker`, `trustedinstaller`, `msmpeng`, `securityhealthservice`). Desktop browsers (`chrome`, `brave`, `msedge`, `firefox`, `opera`, `vivaldi`, `chromium`, `arc`, `zen`, `waterfox`, `librewolf`) are not in Protected Core — only **Quarantine** is disabled for them, while third-party apps (such as Antigravity and VS Code) allow every option.
- 🚀 **Zero-Restart Policy Sync**: Add, toggle, or remove process rules from the dashboard; changes sync to the daemon via a Windows Named Pipe IPC (`\\.\pipe\CoreHushSync`) without restarting the app or daemon.
- 📊 **Unified Process Ledger**: Persistent visibility over all active and stopped applications. Configure rules even when the target app is closed, with live status indicators and instant toggles.
- 🔑 **One-Click UAC Elevation**: Smart permission verification detects whether administrative privileges are present and provides a single-click button to elevate via native Windows UAC.
- 🔄 **In-App Background Updates**: Seamlessly check for official releases on GitHub, download updates in the background, and apply them with one click.
- 🔒 **100% Offline & Zero Telemetry**: Operates strictly on `127.0.0.1`. No tracking SDKs, no diagnostic pings, no cloud telemetry. Your data stays entirely in local RAM.

---

## Comparison: Windows Task Manager vs CoreHush

| Capability | Windows Task Manager | Third-Party "Boosters" | CoreHush |
| :--- | :---: | :---: | :---: |
| **EcoQoS Efficiency Mode** | Manual per process | ❌ No | **✅ Automatic & Persistent** |
| **Auto-Kill on Window Close** | ❌ No | ❌ No | **✅ Automated (~500ms poll)** |
| **Background Quarantine** | ❌ No | Aggressive / Unsafe | **✅ Rule-based & Targeted** |
| **System Process Safety** | Basic warnings | Risky registry edits | **✅ Immutable Protected Core** |
| **Privacy & Telemetry** | Microsoft telemetry | Often bundled with adware | **✅ Zero Telemetry / 100% Local** |
| **Kernel Drivers Required** | Built-in | Often unsafe `.sys` drivers | **✅ 100% Userland (No BSODs)** |
| **License** | Proprietary | Commercial / Closed | **✅ 100% Open Source (MIT)** |

---

## How to Enable or Disable Efficiency Mode (EcoQoS) for Any App

Unlike Windows Task Manager—which resets Efficiency Mode every time an application restarts—CoreHush lets you persistently **enable or disable Windows Efficiency Mode (EcoQoS)** for any `.exe` on Windows 11 and Windows 10:

1. **Enable Efficiency Mode (EcoQoS) persistently**: Add an app to the **EcoQoS / Efficiency** list in the CoreHush dashboard (`http://127.0.0.1:5252`). Whenever that process runs, `AutoEfficiencyWatcher.exe` automatically applies `SetProcessInformation(ProcessPowerThrottling)` with `PROCESS_POWER_THROTTLING_EXECUTION_SPEED | PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION` and sets `IDLE_PRIORITY_CLASS` via `SetPriorityClass`.
2. **Disable Efficiency Mode (EcoQoS) for any app**: Toggle the app back to **Normal Mode** (or remove the EcoQoS rule) in the dashboard. CoreHush immediately clears the `ProcessPowerThrottling` flags via `SetProcessInformation` and restores `NORMAL_PRIORITY_CLASS` via `SetPriorityClass`—useful when Windows or another tool throttles a browser tab, IDE, or game helper you want at full speed.

---

## How to Reduce Background CPU & RAM Usage

CoreHush combines three non-destructive Win32 mechanisms to lower CPU utilization, stop battery drain, and keep background helpers in check:

- **Hardware CPU Throttling (`SetProcessInformation` + `SetPriorityClass`)**: Routes background Electron, launcher, and updater processes onto Windows Efficiency cores (E-cores) and lowers timer resolution wake-ups.
- **Auto-Kill on Window Close**: Monitors `WinSta0\Default` window visibility and terminates lingering tray/helper trees as soon as you close the main window.
- **Quarantine Spawn**: Immediately stops unwanted background updaters and telemetry helpers the moment they spawn.

---

## How It Works

CoreHush is built on an elegant, decoupled dual-process architecture:

1. **AutoEfficiencyWatcher (C# / Win32 Daemon)**:
   - Connects to Windows `WinSta0\Default` desktop station to monitor true window visibility.
   - Enables or disables Windows Efficiency Mode (EcoQoS) via `SetProcessInformation` (`kernel32.dll`, `ProcessPowerThrottling` / `PROCESS_POWER_THROTTLING_STATE` with `PROCESS_POWER_THROTTLING_EXECUTION_SPEED` and `PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION`).
   - Enforces CPU scheduling priority via `SetPriorityClass` (`IDLE_PRIORITY_CLASS` / `NORMAL_PRIORITY_CLASS`).
   - Listens on `\\.\pipe\CoreHushSync` for named-pipe policy synchronization.
2. **CoreHush Server & Web Console (Node.js)**:
   - Hosts the localhost management console on `http://127.0.0.1:5252`.
   - Exposes clean REST endpoints for process inspection and rule management.
   - Handles background update verification directly with the GitHub Releases API.

---

## Prerequisites

- **Operating System**: Windows 10 or Windows 11 (64-bit)
- **Runtime**: Microsoft .NET Framework 4.5 or higher (included by default on Windows 10/11)
- **Node.js**: **v18.0.0 or higher** (optional for the native WPF desktop app `CoreHush.exe`; required for the legacy web console `server.js` — `CoreHush_Setup_v2.5.1.exe` verifies `node -v` during pre-flight checks)

---

## Installation

### 🚀 Option 1: Direct Standalone Installer (.exe) — Recommended
> ### [⬇️ **Download CoreHush_Setup_v2.5.1.exe**](https://github.com/smitlad01/corehush/releases/latest/download/CoreHush_Setup_v2.5.1.exe)
> *(Official GitHub Releases download • Windows 10/11 x64 • [View all release assets](https://github.com/smitlad01/corehush/releases/latest))*
>
> 1. Ensure **Node.js v18+** is installed from [nodejs.org](https://nodejs.org).
> 2. Download **[`CoreHush_Setup_v2.5.1.exe`](https://github.com/smitlad01/corehush/releases/latest/download/CoreHush_Setup_v2.5.1.exe)**.
> 3. Right-click and choose **Run as administrator** (pre-flight checks verify Administrator privileges, .NET Framework 4.5+, and Node.js v18+ before installing).
> 4. Finish the wizard: CoreHush will automatically configure the background daemon and launch the dashboard.

---

### 📦 Option 2: Portable Zero-Install (.zip)
> ### [⬇️ **Download CoreHush-v2.5.1-portable.zip**](https://github.com/smitlad01/corehush/releases/latest/download/CoreHush-v2.5.1-portable.zip)
> *(Extract & Run anywhere • Zero installation • Bypasses Windows Smart App Control)*
>
> 1. Download and extract **`CoreHush-v2.5.1-portable.zip`** from [GitHub Releases](https://github.com/smitlad01/corehush/releases/latest).
> 2. Double-click **`CoreHush.exe`** to launch the native WPF app immediately (Node.js is only needed if you run `server.js`).

---

### ⚡ Option 3: Automated 1-Click PowerShell Install
```powershell
irm https://raw.githubusercontent.com/smitlad01/CoreHush/main/install.ps1 | iex
```

### 📦 Option 4: Winget (`SmitLad.CoreHush`)
```powershell
winget install SmitLad.CoreHush
```
*(Submitted in [`microsoft/winget-pkgs#493747`](https://github.com/microsoft/winget-pkgs/pull/493747) — requires Node.js v18+ dependency `OpenJS.NodeJS.LTS`.)*

---

### 🛡️ Verification, SHA-256 Checksums & SmartScreen Guide

Verify the integrity of every release binary locally before running (`Get-FileHash <file> -Algorithm SHA256` in PowerShell):

| Release Asset | SHA-256 Checksum | VirusTotal |
| :--- | :--- | :--- |
| `CoreHush_Setup_v2.5.1.exe` | `A800ED188BDAE98C78CDD10CB8CAC8A86355026926D5D8DC36C64D31111E627B` | [Inspect on VirusTotal](https://www.virustotal.com/gui/file/A800ED188BDAE98C78CDD10CB8CAC8A86355026926D5D8DC36C64D31111E627B) |
| `CoreHush-v2.5.1-portable.zip` | `AA7FB30CB204DD5BF9CC4BE7A39EE954B0FD41842CF49B233B8A0CC426837D9D` | [Inspect on VirusTotal](https://www.virustotal.com/gui/file/AA7FB30CB204DD5BF9CC4BE7A39EE954B0FD41842CF49B233B8A0CC426837D9D) |

CoreHush uses documented Win32 APIs (`SetProcessInformation`, `SetPriorityClass`) with zero kernel drivers. Because open-source releases are not signed with a commercial EV certificate, Windows 11 SmartScreen or Smart App Control may prompt on first run—click **More info ➔ Run anyway**, unblock the `.exe` in **Properties**, or use **Option 2 (Portable ZIP)**. Full AV heuristic details and self-compilation instructions are documented in [SAFETY.md](SAFETY.md).

---

### Option 5: Run Directly from Source
```cmd
git clone https://github.com/smitlad01/corehush
cd CoreHush
npm install
node server.js
```

---

## How It Differs from RAM Cleaners

Traditional RAM cleaners call `EmptyWorkingSet` globally on all processes, forcing Windows to page active foreground apps to disk and causing stutter. CoreHush's default behavior is **non-destructive**:
- **CPU-first via EcoQoS**: Routes configured background apps to efficiency cores using `SetProcessInformation(ProcessPowerThrottling)` and `IDLE_PRIORITY_CLASS`.
- **Advisory RAM limits by default**: Tracks each app group's private working set against your cap (minimum 64 MB) without trimming unless you explicitly opt in per rule.
- **Opt-in, foreground-safe trimming**: Only when enabled per rule does `AutoEfficiencyWatcher.exe` trim inactive background processes, skipping active foreground windows and applying cooldowns.

---

## Safety, Backups, and Uninstall

- **Protected core**: `PROTECTED_CORE_APPS` and `TerminationExcludes` block killing or quarantining Windows Update, Windows Defender, and core Windows OS processes (see [SECURITY.md](SECURITY.md)).
- **Corrupt-config protection**: If `rules.json` becomes unreadable or corrupt, CoreHush backs it up rather than overwriting your rules.
- **Clean uninstall**: Run the standard Windows uninstaller (`unins000.exe`) or delete the portable folder. CoreHush installs no kernel drivers (`.sys`) and no persistent Windows services.

---

## Guides & Comparisons

- [Keep Efficiency Mode on permanently (Windows 11)](https://smitlad01.github.io/corehush/keep-efficiency-mode-on-permanently-windows-11.html)
- [CoreHush vs Task Manager Efficiency mode](https://smitlad01.github.io/corehush/corehush-vs-task-manager-efficiency-mode.html)

---

## Usage

### 🎯 1-Click Unified Gateway (`CoreHush.exe`)
Simply double-click the **CoreHush** shortcut on your Desktop or `CoreHush.exe` in the installed directory:
- **Zero Configuration**: Automatically verifies and launches `AutoEfficiencyWatcher.exe` and `server.js` silently in the background (no persistent terminal windows).
- **100% Working Mode**: Ensures all backend hooks, named pipe IPC, and real-time process synchronizations are live before opening `http://127.0.0.1:5252`.
- **Filesystem Resilient**: Double-clicking `index.html` directly from Explorer automatically connects to the local gateway or informs you of daemon status, so opening any file will never disrupt your workflow.

### Alternative: CLI / Source Launch
```cmd
node server.js
```
Then navigate to `http://127.0.0.1:5252`.

### Managing Policies & Processes:
1. **Registering a Rule**:
   - Type an application name (e.g. `discord`, `spotify`, `steam`, `notion`) into the **Register Policy** dock.
   - Click **+ Auto-Kill on Close** to terminate the app whenever its window is closed.
   - Click **+ Enforce EcoQoS** to lock its priority to idle efficiency mode.
   - Click **+ Quarantine Spawn** to terminate unwanted background updaters on sight.
2. **Elevation**:
   - If started unprivileged, a banner will appear at the top. Click **Relaunch as Administrator** to grant full process management privileges in one click.

---

## Building

### Compiling the C# Watcher Daemon
```cmd
csc /target:winexe /optimize+ /out:AutoEfficiencyWatcher.exe AutoEfficiencyWatcher.cs
```

### Packaging the Standalone Installer
Make sure [Inno Setup 6](https://jrsoftware.org/isdl.php) is installed, then run:
```powershell
powershell -ExecutionPolicy Bypass -File build_installer.ps1
```

---

## API

CoreHush provides a localhost-only REST API bound to `127.0.0.1:5252`:

| Endpoint | Method | Description |
| :--- | :---: | :--- |
| `/api/status` | `GET` | Returns OS privilege level (`elevated: true/false`), daemon state, and version. |
| `/api/elevate` | `POST` | Dispatches sanitized one-click UAC elevation and gracefully hands off port 5252. |
| `/api/rules` | `GET` | Returns active efficiency, normal, auto-kill, and quarantine rule arrays. |
| `/api/rules/toggle` | `POST` | Toggles or registers a policy rule with zero-latency daemon IPC sync. |
| `/api/processes` | `GET` | Returns live running processes, RAM working set (MB), CPU time, and priority class. |
| `/api/process/kill` | `POST` | Terminates a specific PID or entire process tree (`closeAll: true`). |
| `/api/system` | `GET` | Returns system-wide memory telemetry (Total, Free, Used GB). |
| `/api/updates/check` | `GET` | Queries GitHub Releases API for newer version tags. |
| `/api/updates/download`| `POST`| Downloads official update executable in the background. |
| `/api/updates/apply` | `POST` | Stages and verifies downloaded release assets for installation. |

---

## FAQ

### How do I permanently enable or disable Windows Efficiency Mode (EcoQoS) for an app?
Windows Task Manager only applies Efficiency Mode until the process exits. CoreHush persists your choice per executable name (`discord.exe`, `chrome.exe`, `spotify.exe`, etc.) and automatically calls `SetProcessInformation(ProcessPowerThrottling)` and `SetPriorityClass` whenever the app launches—letting you either enforce EcoQoS or explicitly disable it to restore normal CPU scheduling.

### How does CoreHush reduce CPU and RAM usage safely?
CoreHush reduces CPU usage by shifting background apps to `IDLE_PRIORITY_CLASS` and Windows EcoQoS (`PROCESS_POWER_THROTTLING_EXECUTION_SPEED | PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION`). RAM limits are advisory by default, and when trimming is explicitly enabled per rule, it reclaims unused RAM via `EmptyWorkingSet` and `SetProcessWorkingSetSizeEx` without terminating active foreground work or installing kernel drivers.

### Does CoreHush require Node.js to be installed?
The standalone native WPF app (`CoreHush.exe`) does **not** require Node.js — only .NET Framework 4.5+ (built into Windows 10/11). `CoreHush_Setup_v2.5.1.exe` still checks for **Node.js v18+** because it also bundles the optional `server.js` web console.

### Can CoreHush accidentally kill critical Windows system processes?
No. CoreHush enforces hardcoded `TerminationExcludes` and `ProtectedCoreApps` lists in `AutoEfficiencyWatcher.cs`, `server.js`, and `ProtectedApps.cs` that block terminating or quarantining critical Windows OS processes (`explorer`, `taskmgr`, `csrss`, `lsass`, `svchost`, `winlogon`, `wininit`, `smss`, `dwm`, `services`) and Windows Update/Defender (`wuauserv`, `usosvc`, `tiworker`, `trustedinstaller`, `msmpeng`, `securityhealthservice`). Desktop browsers are excluded from **Quarantine** only (Efficiency mode, Normal, Auto-kill on close, and Kill remain available), and third-party apps like Antigravity and VS Code allow every option. See [SECURITY.md](SECURITY.md) for the full list.

### Is CoreHush free and private?
Yes. CoreHush is 100% open source under the MIT License, runs strictly on `127.0.0.1:5252`, and sends zero telemetry.

---

## Documentation

- 🛡️ **[Security Policy & Protected Core (SECURITY.md)](SECURITY.md)**: Threat model, zero kernel driver guarantees, and protected process lists.
- 🔒 **[Privacy Policy & Zero-Telemetry Guarantee (PRIVACY.md)](PRIVACY.md)**: Details on localhost isolation, no tracking SDKs, and local JSON storage.
- 📖 **[Antivirus, Transparency & Safety Guide (SAFETY.md)](SAFETY.md)**: Explanation of Win32 APIs, heuristic false positive prevention, and audit steps.

---

## Contributing

Contributions, bug reports, and feature requests are welcome!
1. Fork the repository.
2. Create your feature branch (`git checkout -b feature/AmazingFeature`).
3. Run the automated test suite to verify all checks pass:
   ```cmd
   npm test
   ```
4. Commit your changes (`git commit -m 'feat: add amazing feature'`).
5. Push to the branch (`git push origin feature/AmazingFeature`).
6. Open a Pull Request.

---

## License

Distributed under the **MIT License**. See [LICENSE](LICENSE) for more information.

<div align="center">

**[CoreHush (CoreHush) on GitHub](https://github.com/smitlad01/corehush)** • **[Official Website](https://smitlad01.github.io/corehush/)** • **[v2.4.1 Release](https://github.com/smitlad01/corehush/releases/tag/v2.4.1)**<br>
<sub>Maintained by **Smit Lad (`smitlad01`)** — `smitlad01 CoreHush` • Open-source Windows process governor.</sub>

</div>
