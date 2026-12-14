# EfficiencyHub — Reduce CPU & RAM Usage and Control Windows Efficiency Mode (EcoQoS)

<div align="center">

![EfficiencyHub Logo](https://raw.githubusercontent.com/smitlad01/Efficiencyhub/main/docs/icon.png)

### Efficiency Hub (EfficiencyHub) — Open-Source Windows 11 & 10 Process Governor, RAM Trimmer, and Auto-Kill Daemon
**Reduce CPU usage and RAM usage, persistently enable or disable Efficiency Mode for any app (Windows EcoQoS), and auto-kill lingering tray processes without breaking your system.**

<sub>Built by **Smit Lad** (`smitlad01`) • `smitlad01 EfficiencyHub` • Official Website: [https://smitlad01.github.io/Efficiencyhub/](https://smitlad01.github.io/Efficiencyhub/)</sub>

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![Platform: Windows 10 | 11](https://img.shields.io/badge/Platform-Windows%2010%20%7C%2011%20(x64)-0078D6.svg?logo=windows)](SAFETY.md)
[![Zero Telemetry](https://img.shields.io/badge/Telemetry-Zero%20(100%25%20Local)-brightgreen.svg)](PRIVACY.md)
[![Security Policy](https://img.shields.io/badge/Security-Protected%20Core-emerald.svg)](SECURITY.md)
[![Tests Passing](https://img.shields.io/badge/Tests-91%20Passing-success.svg)](tests/)
[![GitHub Stars](https://img.shields.io/github/stars/smitlad01/Efficiencyhub?style=social)](https://github.com/smitlad01/Efficiencyhub)

<p align="center">
  <a href="https://github.com/smitlad01/Efficiencyhub/releases/latest/download/EfficiencyHub_Setup_v2.4.0.exe">
    <img src="https://img.shields.io/badge/Download_Setup_.EXE-EfficiencyHub_v2.4.0-2ea44f?style=for-the-badge&logo=windows&logoColor=white" height="42" alt="Download EfficiencyHub Setup .exe" />
  </a>
</p>
<p align="center">
  <b><a href="https://github.com/smitlad01/Efficiencyhub/releases/latest">⚡ Download EfficiencyHub v2.4.0 from GitHub Releases (Installer .exe & Portable .zip)</a></b><br>
  <sub>Standard Windows Setup • Pre-flight Permission Checks • Zero Telemetry • 1-Click Install • <a href="https://smitlad01.github.io/Efficiencyhub/">Project Website</a></sub>
</p>

[Features](#features) • [Efficiency Mode Guide](#how-to-enable-or-disable-efficiency-mode-ecoqos-for-any-app) • [Reduce CPU & RAM](#how-to-reduce-background-cpu--ram-usage) • [Installation](#installation) • [How It Works](#how-it-works) • [FAQ](#faq) • [API](#api)

</div>

---

## The Problem EfficiencyHub Solves

Have you ever clicked the `X` button on Discord, Spotify, Steam, or heavy productivity tools, only to discover later in Task Manager that **6 to 12 background helper processes are still running**, eating 800+ MB of RAM and draining your laptop battery?

- ❌ Most modern desktop apps (Electron, Chromium, Game Launchers) refuse to quit when closed, hiding silently in the system tray.
- ❌ Windows Task Manager forces you to manually find and "End Task" or toggle Efficiency Mode every single time an app restarts.
- ❌ Background updaters and telemetry workers frequently wake up CPU cores, causing micro-stutter in games and draining battery.

**EfficiencyHub fixes this permanently.** It runs quietly as an ultra-lightweight background daemon (<0.1% CPU) and gives you persistent control over Windows Efficiency Mode (EcoQoS), RAM working-set trimming, and application lifecycles.

---

## Features

- ⚡ **Instant Auto-Kill on Window Close**: When you close a configured application by clicking its `X`, its entire lingering process tree is terminated in under **350ms**. No more ghost tray apps running in the background.
- 🍃 **Hardware EcoQoS Throttling**: Automatically clamps designated background processes to Microsoft Windows EcoQoS (Efficiency Mode) and idle CPU scheduling, down-clocking execution to low-power efficiency cores.
- 🛡️ **Immutable Protected Core**: Built-in, hardcoded guardrails (`TerminationExcludes` & `ProtectedCoreApps`) prevent terminating or quarantining essential Windows OS processes (`explorer.exe`, `taskmgr.exe`, `csrss.exe`, `lsass.exe`, `svchost.exe`, `winlogon.exe`, `dwm.exe`, `services.exe`) and protected apps (`brave.exe`, `code.exe`).
- 🚀 **Zero-Restart Real-Time Policy Sync**: Add, toggle, or remove process rules from the dashboard; changes take effect in milliseconds via a high-performance Windows Named Pipe IPC (`\\.\pipe\EfficiencyHubSync`) without restarting the app or daemon.
- 📊 **Unified Process Ledger**: Persistent visibility over all active and stopped applications. Configure rules even when the target app is closed, with live status indicators and instant toggles.
- 🔑 **One-Click UAC Elevation**: Smart permission verification detects whether administrative privileges are present and provides a single-click button to elevate via native Windows UAC.
- 🔄 **In-App Background Updates**: Seamlessly check for official releases on GitHub, download updates in the background, and apply them with one click.
- 🔒 **100% Offline & Zero Telemetry**: Operates strictly on `127.0.0.1`. No tracking SDKs, no diagnostic pings, no cloud telemetry. Your data stays entirely in local RAM.

---

## Comparison: Windows Task Manager vs EfficiencyHub

| Capability | Windows Task Manager | Third-Party "Boosters" | EfficiencyHub |
| :--- | :---: | :---: | :---: |
| **EcoQoS Efficiency Mode** | Manual per process | ❌ No | **✅ Automatic & Persistent** |
| **Auto-Kill on Window Close** | ❌ No | ❌ No | **✅ Instant (<350ms)** |
| **Background Quarantine** | ❌ No | Aggressive / Unsafe | **✅ Rule-based & Targeted** |
| **System Process Safety** | Basic warnings | Risky registry edits | **✅ Immutable Protected Core** |
| **Privacy & Telemetry** | Microsoft telemetry | Often bundled with adware | **✅ Zero Telemetry / 100% Local** |
| **Kernel Drivers Required** | Built-in | Often unsafe `.sys` drivers | **✅ 100% Userland (No BSODs)** |
| **License** | Proprietary | Commercial / Closed | **✅ 100% Open Source (MIT)** |

---

## How to Enable or Disable Efficiency Mode (EcoQoS) for Any App

Unlike Windows Task Manager—which resets Efficiency Mode every time an application restarts—EfficiencyHub lets you persistently **enable or disable Windows Efficiency Mode (EcoQoS)** for any `.exe` on Windows 11 and Windows 10:

1. **Enable Efficiency Mode (EcoQoS) persistently**: Add an app to the **EcoQoS / Efficiency** list in the EfficiencyHub dashboard (`http://127.0.0.1:5252`). Whenever that process runs, `AutoEfficiencyWatcher.exe` automatically applies `SetProcessInformation(ProcessPowerThrottling)` with `PROCESS_POWER_THROTTLING_EXECUTION_SPEED | PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION` and sets `IDLE_PRIORITY_CLASS` via `SetPriorityClass`.
2. **Disable Efficiency Mode (EcoQoS) for any app**: Toggle the app back to **Normal Mode** (or remove the EcoQoS rule) in the dashboard. EfficiencyHub immediately clears the `ProcessPowerThrottling` flags via `SetProcessInformation` and restores `NORMAL_PRIORITY_CLASS` via `SetPriorityClass`—useful when Windows or another tool throttles a browser tab, IDE, or game helper you want at full speed.

---

## How to Reduce Background CPU & RAM Usage

EfficiencyHub combines four non-destructive Win32 mechanisms to lower CPU utilization, stop battery drain, and reclaim idle RAM:

- **Hardware CPU Throttling (`SetProcessInformation` + `SetPriorityClass`)**: Routes background Electron, launcher, and updater processes onto Windows Efficiency cores (E-cores) and lowers timer resolution wake-ups.
- **Working-Set RAM Trimming (`EmptyWorkingSet` & `SetProcessWorkingSetSizeEx`)**: Safely trims unused memory pages from background processes back to the Windows standby list, freeing physical RAM for active apps without crashing or restarting them.
- **Auto-Kill on Window Close (<350ms)**: Monitors `WinSta0\Default` window visibility and terminates lingering tray/helper trees as soon as you close the main window.
- **Quarantine Spawn**: Immediately stops unwanted background updaters and telemetry helpers the moment they spawn.

---

## How It Works

EfficiencyHub is built on an elegant, decoupled dual-process architecture:

1. **AutoEfficiencyWatcher (C# / Win32 Daemon)**:
   - Connects to Windows `WinSta0\Default` desktop station to monitor true window visibility.
   - Enables or disables Windows Efficiency Mode (EcoQoS) via `SetProcessInformation` (`kernel32.dll`, `ProcessPowerThrottling` / `PROCESS_POWER_THROTTLING_STATE` with `PROCESS_POWER_THROTTLING_EXECUTION_SPEED` and `PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION`).
   - Enforces CPU scheduling priority via `SetPriorityClass` (`IDLE_PRIORITY_CLASS` / `NORMAL_PRIORITY_CLASS`).
   - Reclaims idle memory via `EmptyWorkingSet` (`psapi.dll`) and `SetProcessWorkingSetSizeEx` (`kernel32.dll`).
   - Listens on `\\.\pipe\EfficiencyHubSync` for microsecond policy synchronization.
2. **EfficiencyHub Server & Web Console (Node.js)**:
   - Hosts the localhost management console on `http://127.0.0.1:5252`.
   - Exposes clean REST endpoints for process inspection and rule management.
   - Handles background update verification directly with the GitHub Releases API.

---

## Prerequisites

- **Operating System**: Windows 10 or Windows 11 (64-bit)
- **Runtime**: Microsoft .NET Framework 4.5 or higher (included by default on Windows 10/11)
- **Node.js**: **v18.0.0 or higher** (required for the server and web console; **not bundled** in the installer—`EfficiencyHub_Setup_v2.4.0.exe` verifies `node -v` during pre-flight checks)

---

## Installation

### 🚀 Option 1: Direct Standalone Installer (.exe) — Recommended
> ### [⬇️ **Download EfficiencyHub_Setup_v2.4.0.exe**](https://github.com/smitlad01/Efficiencyhub/releases/latest/download/EfficiencyHub_Setup_v2.4.0.exe)
> *(Official GitHub Releases download • Windows 10/11 x64 • [View all release assets](https://github.com/smitlad01/Efficiencyhub/releases/latest))*
>
> 1. Ensure **Node.js v18+** is installed from [nodejs.org](https://nodejs.org).
> 2. Download **[`EfficiencyHub_Setup_v2.4.0.exe`](https://github.com/smitlad01/Efficiencyhub/releases/latest/download/EfficiencyHub_Setup_v2.4.0.exe)**.
> 3. Right-click and choose **Run as administrator** (pre-flight checks verify Administrator privileges, .NET Framework 4.5+, and Node.js v18+ before installing).
> 4. Finish the wizard: EfficiencyHub will automatically configure the background daemon and launch the dashboard.

---

### 📦 Option 2: Portable Zero-Install (.zip)
> ### [⬇️ **Download EfficiencyHub-v2.4.0-portable.zip**](https://github.com/smitlad01/Efficiencyhub/releases/latest/download/EfficiencyHub-v2.4.0-portable.zip)
> *(Extract & Run anywhere • Zero installation • Bypasses Windows Smart App Control)*
>
> 1. Ensure **Node.js v18+** is installed from [nodejs.org](https://nodejs.org) (not bundled in the portable `.zip`).
> 2. Download and extract **`EfficiencyHub-v2.4.0-portable.zip`** from [GitHub Releases](https://github.com/smitlad01/Efficiencyhub/releases/latest).
> 3. Double-click **`EfficiencyHub.exe`** to start all services and open the live dashboard.

---

### ⚡ Option 3: Automated 1-Click PowerShell Install
```powershell
irm https://raw.githubusercontent.com/smitlad01/Efficiencyhub/main/install.ps1 | iex
```

### 📦 Option 4: Winget (`SmitLad.EfficiencyHub`)
```powershell
winget install SmitLad.EfficiencyHub
```
*(Submitted in [`microsoft/winget-pkgs#493747`](https://github.com/microsoft/winget-pkgs/pull/493747) — requires Node.js v18+ dependency `OpenJS.NodeJS.LTS`.)*

---

### 🛡️ Verification, SHA-256 Checksums & SmartScreen Guide

Verify the integrity of every release binary locally before running (`Get-FileHash <file> -Algorithm SHA256` in PowerShell):

| Release Asset | SHA-256 Checksum | VirusTotal |
| :--- | :--- | :--- |
| `EfficiencyHub_Setup_v2.4.0.exe` | `9E6890E499C6887717C3B817FA95AE5C97CAB47B3FBD6348E2ADD71C1A87E0AE` | [Inspect on VirusTotal](https://www.virustotal.com/gui/file/9E6890E499C6887717C3B817FA95AE5C97CAB47B3FBD6348E2ADD71C1A87E0AE) |
| `EfficiencyHub-v2.4.0-portable.zip` | `98C342DFD904DFB2B6154DA9171E39F224C91314107CC15D7F5EAB01139286F1` | [Inspect on VirusTotal](https://www.virustotal.com/gui/file/98C342DFD904DFB2B6154DA9171E39F224C91314107CC15D7F5EAB01139286F1) |

EfficiencyHub uses 100% documented Win32 APIs (`SetProcessInformation`, `SetPriorityClass`, `EmptyWorkingSet`, `SetProcessWorkingSetSizeEx`) with zero kernel drivers. Because open-source releases are not signed with a commercial EV certificate, Windows 11 SmartScreen or Smart App Control may prompt on first run—click **More info ➔ Run anyway**, unblock the `.exe` in **Properties**, or use **Option 2 (Portable ZIP)**. Full AV heuristic details and self-compilation instructions are documented in [SAFETY.md](SAFETY.md).

---

### Option 5: Run Directly from Source
```cmd
git clone https://github.com/smitlad01/Efficiencyhub
cd Efficiencyhub
npm install
node server.js
```

---

## Usage

### 🎯 1-Click Unified Gateway (`EfficiencyHub.exe`)
Simply double-click the **EfficiencyHub** shortcut on your Desktop or `EfficiencyHub.exe` in the installed directory:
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

EfficiencyHub provides a fast, localhost-only REST API bound to `127.0.0.1:5252`:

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
Windows Task Manager only applies Efficiency Mode until the process exits. EfficiencyHub persists your choice per executable name (`discord.exe`, `chrome.exe`, `spotify.exe`, etc.) and automatically calls `SetProcessInformation(ProcessPowerThrottling)` and `SetPriorityClass` whenever the app launches—letting you either enforce EcoQoS or explicitly disable it to restore normal CPU scheduling.

### How does EfficiencyHub reduce CPU and RAM usage safely?
EfficiencyHub reduces CPU usage by shifting background apps to `IDLE_PRIORITY_CLASS` and Windows EcoQoS (`PROCESS_POWER_THROTTLING_EXECUTION_SPEED | PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION`), and reclaims unused RAM via `EmptyWorkingSet` and `SetProcessWorkingSetSizeEx` without terminating active foreground work or installing kernel drivers.

### Does EfficiencyHub require Node.js to be installed?
Yes. `EfficiencyHub_Setup_v2.4.0.exe` does not bundle Node.js; it checks for **Node.js v18+** and **.NET Framework 4.5+** during installation.

### Can EfficiencyHub accidentally kill critical Windows system processes?
No. EfficiencyHub enforces hardcoded `TerminationExcludes` and `ProtectedCoreApps` lists in `AutoEfficiencyWatcher.cs` and `server.js` that block terminating or quarantining `explorer.exe`, `taskmgr.exe`, `csrss.exe`, `lsass.exe`, `svchost.exe`, `winlogon.exe`, `dwm.exe`, `services.exe`, `brave.exe`, and `code.exe`.

### Is EfficiencyHub free and private?
Yes. EfficiencyHub is 100% open source under the MIT License, runs strictly on `127.0.0.1:5252`, and sends zero telemetry.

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

**[EfficiencyHub (Efficiency Hub) on GitHub](https://github.com/smitlad01/Efficiencyhub)** • **[Official Website](https://smitlad01.github.io/Efficiencyhub/)** • **[v2.4.0 Release](https://github.com/smitlad01/Efficiencyhub/releases/tag/v2.4.0)**<br>
<sub>Maintained by **Smit Lad (`smitlad01`)** — `smitlad01 EfficiencyHub` • Developed with care for peak PC performance.</sub>

</div>
