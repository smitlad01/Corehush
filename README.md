# CoreHush (`smitlad01/CoreHush`)

CoreHush is a free, open-source (MIT) native Windows 10/11 process utility (v2.5.4, standalone C#/WPF desktop app + background daemon, zero Node.js or browser required) that persistently enables or disables Windows Efficiency mode, learns per-app foreground/background usage locally under 200 MB RAM, recommends safe optimizations, and auto-kills tray apps on window close—without touching Windows Update (`wuauserv`, `tiworker`, `trustedinstaller`) or Windows Defender (`MsMpEng.exe`, `SecurityHealthService.exe`).

| Feature | CoreHush (`smitlad01/CoreHush`) | Windows Task Manager Efficiency Mode |
| :--- | :--- | :--- |
| **Persistence across restarts** | Yes — rules saved in `rules.json` and re-applied automatically | No — resets as soon as the process exits |
| **Auto-kill on window close** | Yes — terminates lingering tray trees (~500ms window polling) | No — manual End Task only |
| **Rule-based control** | Yes — EcoQoS, Normal Mode, Auto-Kill, Quarantine, and RAM limits | No — one-off manual toggle per process |
| **Price & license** | Free, open-source (MIT License) | Built into Windows 11 (proprietary) |

![CoreHush Windows 10 and 11 native process governor preview](https://raw.githubusercontent.com/smitlad01/Corehush/main/docs/app-screenshot.png)

<div align="center">

<img src="https://raw.githubusercontent.com/smitlad01/Corehush/main/docs/icon.png" width="72" alt="CoreHush Logo" />

### CoreHush — Open-Source Native Windows 11 & 10 Process Governor, RAM Trimmer, and Auto-Kill Daemon
**Reduce CPU and RAM usage, persistently enable or disable Efficiency Mode for any app (Windows EcoQoS), learn usage patterns locally, and auto-kill lingering tray processes without breaking your system.**

<sub>Built by **Smit Lad** (`smitlad01`) • Official Website: [https://smitlad01.github.io/Corehush/](https://smitlad01.github.io/Corehush/)</sub>

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![Platform: Windows 10 | 11](https://img.shields.io/badge/Platform-Windows%2010%20%7C%2011%20(x64)-0078D6.svg?logo=windows)](SAFETY.md)
[![Zero Telemetry](https://img.shields.io/badge/Telemetry-Zero%20(100%25%20Local)-brightgreen.svg)](PRIVACY.md)
[![Security Policy](https://img.shields.io/badge/Security-Protected%20Core-emerald.svg)](SECURITY.md)
[![CoreHush CI](https://github.com/smitlad01/Corehush/actions/workflows/ci.yml/badge.svg)](https://github.com/smitlad01/Corehush/actions/workflows/ci.yml)
[![GitHub Stars](https://img.shields.io/github/stars/smitlad01/Corehush?style=social)](https://github.com/smitlad01/Corehush)

<p align="center">
  <a href="https://github.com/smitlad01/corehush/releases/latest/download/CoreHush_Setup_v2.5.4.exe">
    <img src="https://img.shields.io/badge/Download_Setup_.EXE-CoreHush_v2.5.4-2ea44f?style=for-the-badge&logo=windows&logoColor=white" height="42" alt="Download CoreHush Setup .exe" />
  </a>
</p>
<p align="center">
  <b><a href="https://github.com/smitlad01/corehush/releases/latest">⚡ Download CoreHush v2.5.4 from GitHub Releases (Installer .exe & Portable .zip)</a></b><br>
  <sub>Standard Windows Setup • Pre-flight Permission Checks • Zero Telemetry • 1-Click Install • <a href="https://smitlad01.github.io/Corehush/">Project Website</a></sub>
</p>

[Features](#features) • [Efficiency Mode Guide](#how-to-enable-or-disable-efficiency-mode-ecoqos-for-any-app) • [Reduce CPU & RAM](#how-to-reduce-background-cpu--ram-usage) • [Installation](#installation) • [How It Works](#how-it-works) • [FAQ](#faq)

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

- ⚡ **Opt-In Auto-Kill on Window Close**: Strictly opt-in per app — CoreHush never kills background apps unless you enable a rule. When you close a configured app by clicking its `X`, its lingering tray process tree is terminated on the next watcher cycle (~500ms polling).
- 🍃 **Hardware EcoQoS Throttling**: Automatically clamps designated background processes to Microsoft Windows EcoQoS (Efficiency Mode) and idle CPU scheduling — or locks performance apps to Normal — on both **Windows 10 and Windows 11**.
- 🛡️ **Immutable Protected Core**: Built-in, hardcoded guardrails (`TerminationExcludes` & `ProtectedCoreApps`) prevent terminating or quarantining essential Windows OS processes (`explorer`, `taskmgr`, `csrss`, `lsass`, `svchost`, `winlogon`, `wininit`, `smss`, `dwm`, `services`) and Windows Update/Defender (`wuauserv`, `usosvc`, `tiworker`, `trustedinstaller`, `msmpeng`, `securityhealthservice`). Desktop browsers (`chrome`, `brave`, `msedge`, `firefox`, `opera`, `vivaldi`, `chromium`, `arc`, `zen`, `waterfox`, `librewolf`) are not in Protected Core — only **Quarantine** is disabled for them, while third-party apps (such as Antigravity and VS Code) allow every option.
- 🚀 **Zero-Restart Policy Sync**: Add, toggle, or remove process rules from the dashboard; changes sync to the daemon via a Windows Named Pipe IPC (`\\.\pipe\CoreHushSync`) without restarting the app or daemon.
- 📊 **Unified Process Ledger**: Persistent visibility over all active and stopped applications. Configure rules even when the target app is closed, with live status indicators and instant toggles.
- 🔑 **One-Click UAC Elevation**: Smart permission verification detects whether administrative privileges are present and provides a single-click button to elevate via native Windows UAC.
- 🔄 **In-App Background Updates**: Seamlessly check for official releases on GitHub, download updates in the background, and apply them with one click.
- 🔒 **100% Offline & Zero Telemetry**: Runs strictly locally with no open HTTP ports, no tracking SDKs, no diagnostic pings, and no cloud telemetry. Your rules and usage data stay on your PC.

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

## Measured Footprint & Reproducible Benchmarks

CoreHush is **pure native C# (`97.77%`)** with **zero JavaScript (`0` B), zero Node.js, and zero Electron**. All figures below were measured directly on a single machine at commit `71a4a7b` (`2026-12-24 17:47:45 +05:30`) with no processes killed or restarted — full reproduction commands are published at **[smitlad01.github.io/Corehush/benchmarks.html](https://smitlad01.github.io/Corehush/benchmarks.html)**.

| Metric | Exact Measured Value | Notes |
| :--- | :--- | :--- |
| **Source languages (GitHub Languages API, `625,916` B total)** | **C# `611,945` B (`97.77%`)** · PowerShell `10,619` B (`1.70%`) · Inno Setup `2,921` B (`0.47%`) · Batchfile `431` B (`0.07%`) | **JavaScript / Node.js / Electron: `0` B (`0.00%`)** (rounded % sums to `100.01%`) |
| **`AutoEfficiencyWatcher.exe` binary size** | `30,720` B (`30.00 KB` / `0.029 MiB` / `0.031 MB`) | Background Win32 daemon (`KB` = 1,024 B, `MiB` = 1,024² B) |
| **`CoreHush.exe` binary size** | `361,472` B (`353.00 KB` / `0.345 MiB` / `0.361 MB`) | Native C#/WPF desktop app |
| **`CoreHush-v2.5.1-portable.zip`** | `321,123` B (`313.60 KB` / `0.306 MiB` / `0.321 MB`) | Portable release asset |
| **`CoreHush_Setup_v2.5.1.exe`** | `2,441,285` B (`2,384.07 KB` / `2.328 MiB` / `2.441 MB`) | Standalone Inno Setup installer |
| **Daemon live footprint (`AutoEfficiencyWatcher.exe`, PID `15208`)** | WorkingSet `45,203,456` B (`43.11 MiB`) · Private `32,329,728` B (`30.83 MiB`) · CPU `165.50 s` | Sampled at ~54 min uptime (2nd read: `43.10` / `30.80 MiB`) |
| **Optional UI live footprint (`CoreHush.exe`, PID `7816`)** | WorkingSet `251,211,776` B (`239.57 MiB`) · Private `222,236,672` B (`211.94 MiB`) · CPU `45.61 s` | Sampled while WPF window was open (2nd read: `240.79` / `213.12 MiB`); closing the UI leaves only the daemon |
| **NT process snapshot & test suite (`CoreHush.Tests.exe`, `156,160` B)** | `182` procs in **`13.46 ms`** · **`Passed: 15  Failed: 0`** (exit `0`) | `NT offset self-test passed.` |

> **Measurement caveat:** Single-machine measurement on **Microsoft Windows 11 Home Single Language (64-bit, Version `10.0.26300`, Build `26300`)**, **`Intel(R) Core(TM) i5-14450HX`** (10 cores, 16 logical processors, MaxClockSpeed `2400` MHz), **`24,788,948 KB` (`23.64 GiB`) RAM** (`13,511,544 KB` / `12.89 GiB` free at sample). Hardware and background workloads vary; zero fabricated comparisons. Note that while the background daemon stays well under 50 MiB, the optional open WPF UI window exceeds 200 MiB while open (`239.57`–`240.79 MiB` working set).

---

## Default Safety (Opt-In Only)

> **Auto-kill on close and Quarantine are OFF by default (100% opt-in per app).** CoreHush never terminates or quarantines any application until you explicitly enable a rule for it.
>
> - **12 protected Windows OS & Defender apps** (hardcoded in `ProtectedCoreApps` / `AutoEfficiencyWatcher.cs`): `explorer`, `taskmgr`, `csrss`, `lsass`, `winlogon`, `wininit`, `smss`, `services`, `svchost`, `dwm`, `msmpeng`, `securityhealthservice`.
> - **7 exact-only `TerminationExcludes`**: `wuauserv`, `usosvc`, `tiworker`, `trustedinstaller`, `system`, `idle`, `registry`.
> - **Browser Quarantine-only guard**: Desktop browsers (`chrome`, `brave`, `msedge`, `firefox`, `opera`, `vivaldi`, `chromium`, `arc`, `zen`, `waterfox`, `librewolf`) block **Quarantine** only — Efficiency mode, Normal, Auto-kill on close, and Kill remain available. Third-party apps (e.g., Antigravity, VS Code) allow every option.

---

## How to Enable or Disable Efficiency Mode (EcoQoS) for Any App

Unlike Windows Task Manager—which resets Efficiency Mode every time an application restarts—CoreHush lets you persistently **enable or disable Windows Efficiency Mode (EcoQoS)** for any `.exe` on Windows 11 and Windows 10:

1. **Enable Efficiency Mode (EcoQoS) persistently**: Add an app to the **Efficiency mode** list in the CoreHush desktop app. Whenever that process runs, `AutoEfficiencyWatcher.exe` automatically applies `SetProcessInformation(ProcessPowerThrottling)` with `PROCESS_POWER_THROTTLING_EXECUTION_SPEED | PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION` and sets `IDLE_PRIORITY_CLASS` via `SetPriorityClass`.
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
2. **CoreHush Desktop App (Native C#/WPF)**:
   - Runs natively as `CoreHush.exe` with no browser, local HTTP server, or Node.js required.
   - Displays live processes, per-app RAM limits, usage-learned recommendations, and one-click rule controls.
   - Checks GitHub Releases directly for updates and verifies SHA-256 checksums before applying.

---

## Prerequisites

- **Operating System**: Windows 10 or Windows 11 (64-bit)
- **Runtime**: Microsoft .NET Framework 4.5 or higher (built into Windows 10/11)
- **No Node.js or browser required**

---

## Installation

### 🚀 Option 1: Direct Standalone Installer (.exe) — Recommended
> ### [⬇️ **Download CoreHush_Setup_v2.5.4.exe**](https://github.com/smitlad01/corehush/releases/latest/download/CoreHush_Setup_v2.5.4.exe)
> *(Official GitHub Releases download • Windows 10/11 x64 • [View all release assets](https://github.com/smitlad01/corehush/releases/latest))*
>
> 1. Download **[`CoreHush_Setup_v2.5.4.exe`](https://github.com/smitlad01/corehush/releases/latest/download/CoreHush_Setup_v2.5.4.exe)**.
> 2. Right-click and choose **Run as administrator** (pre-flight checks verify Administrator privileges and .NET Framework 4.5+ before installing).
> 3. Finish the wizard: CoreHush launches directly as a native Windows desktop app.

---

### 📦 Option 2: Portable Zero-Install (.zip)
> ### [⬇️ **Download CoreHush-v2.5.4-portable.zip**](https://github.com/smitlad01/corehush/releases/latest/download/CoreHush-v2.5.4-portable.zip)
> *(Extract & Run anywhere • Zero installation • Bypasses Windows Smart App Control)*
>
> 1. Download and extract **`CoreHush-v2.5.4-portable.zip`** from [GitHub Releases](https://github.com/smitlad01/corehush/releases/latest).
> 2. Double-click **`CoreHush.exe`** to launch the native Windows app immediately.

---

### ⚡ Option 3: Automated 1-Click PowerShell Install
```powershell
irm https://raw.githubusercontent.com/smitlad01/CoreHush/main/install.ps1 | iex
```

### 📦 Option 4: Winget (`SmitLad.CoreHush`)
```powershell
winget install SmitLad.CoreHush
```
*(Submitted in [`microsoft/winget-pkgs#493747`](https://github.com/microsoft/winget-pkgs/pull/493747).)*

---

### 🛡️ Verification, SHA-256 Checksums & SmartScreen Guide

Verify the integrity of every release binary locally before running (`Get-FileHash <file> -Algorithm SHA256` in PowerShell):

| Release Asset | SHA-256 Checksum | VirusTotal |
| :--- | :--- | :--- |
| `CoreHush_Setup_v2.5.4.exe` | `4D6675354AAB14C3E32CA3F375BAA55EB24BB5B0741E8C86156779CF218AE21C` | [Inspect on VirusTotal](https://www.virustotal.com/gui/file/4D6675354AAB14C3E32CA3F375BAA55EB24BB5B0741E8C86156779CF218AE21C) |
| `CoreHush-v2.5.4-portable.zip` | `9ED3E2C826C673C271D869872ECD89216B283036FF96C8672FC41BC51D7B05D6` | [Inspect on VirusTotal](https://www.virustotal.com/gui/file/9ED3E2C826C673C271D869872ECD89216B283036FF96C8672FC41BC51D7B05D6) |

CoreHush uses documented Win32 APIs (`SetProcessInformation`, `SetPriorityClass`) with zero kernel drivers. Because open-source releases are not signed with a commercial EV certificate, Windows 11 SmartScreen or Smart App Control may prompt on first run—click **More info ➔ Run anyway**, unblock the `.exe` in **Properties**, or use **Option 2 (Portable ZIP)**. Full AV heuristic details and self-compilation instructions are documented in [SAFETY.md](SAFETY.md).

---

### Option 5: Build & Run from Source
```powershell
git clone https://github.com/smitlad01/Corehush
cd Corehush
powershell -ExecutionPolicy Bypass -File native\build_native.ps1
.\native\CoreHush.exe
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

- [Measured Footprint & Reproducible Benchmarks](https://smitlad01.github.io/Corehush/benchmarks.html)
- [Keep Efficiency Mode on permanently (Windows 11)](https://smitlad01.github.io/Corehush/keep-efficiency-mode-on-permanently-windows-11.html)
- [Auto-kill background & tray apps on close (Windows 11)](https://smitlad01.github.io/Corehush/auto-kill-background-apps-on-close-windows-11.html)
- [CoreHush vs Process Lasso vs EnergyStarX](https://smitlad01.github.io/Corehush/corehush-vs-process-lasso-vs-energystarx.html)
- [CoreHush vs Task Manager Efficiency mode](https://smitlad01.github.io/Corehush/corehush-vs-task-manager-efficiency-mode.html)

---

## Usage

### 🎯 1-Click Launch (`CoreHush.exe`)
Simply double-click the **CoreHush** shortcut on your Desktop or `CoreHush.exe` in the installed directory:
- **Pure Native App**: Opens directly as a Windows desktop window — no browser tab, no local HTTP server, and no terminal window.
- **Automatic Sync**: Starts `AutoEfficiencyWatcher.exe` silently in the background and syncs rule changes over the local named pipe (`\\.\pipe\CoreHushSync`).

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
csc /target:winexe /optimize+ /r:System.Web.Extensions.dll /out:AutoEfficiencyWatcher.exe AutoEfficiencyWatcher.cs
```

### Compiling the Native WPF App & Tests
```powershell
powershell -ExecutionPolicy Bypass -File native\build_native.ps1
.\native\CoreHush.Tests.exe
```

### Packaging the Standalone Installer
Make sure [Inno Setup 6/7](https://jrsoftware.org/isdl.php) is installed, then run:
```powershell
powershell -ExecutionPolicy Bypass -File build_installer.ps1
```

---

## FAQ

### How do I permanently enable or disable Windows Efficiency Mode (EcoQoS) for an app?
Windows Task Manager only applies Efficiency Mode until the process exits. CoreHush persists your choice per executable name (`discord.exe`, `chrome.exe`, `spotify.exe`, etc.) and automatically calls `SetProcessInformation(ProcessPowerThrottling)` and `SetPriorityClass` whenever the app launches—letting you either enforce EcoQoS or explicitly disable it to restore normal CPU scheduling.

### How does CoreHush reduce CPU and RAM usage safely?
CoreHush reduces CPU usage by shifting background apps to `IDLE_PRIORITY_CLASS` and Windows EcoQoS (`PROCESS_POWER_THROTTLING_EXECUTION_SPEED | PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION`). RAM limits are advisory by default, and when trimming is explicitly enabled per rule, it reclaims unused RAM via `EmptyWorkingSet` and `SetProcessWorkingSetSizeEx` without terminating active foreground work or installing kernel drivers.

### Does CoreHush require Node.js or a browser to be installed?
No. CoreHush is exclusively a standalone native C#/WPF Windows desktop app (`CoreHush.exe`) + background daemon (`AutoEfficiencyWatcher.exe`). It requires only Windows 10/11 and .NET Framework 4.5+ (built into Windows).

### Can CoreHush accidentally kill critical Windows system processes?
No. CoreHush enforces hardcoded `TerminationExcludes` and `ProtectedCoreApps` lists in `AutoEfficiencyWatcher.cs` and `ProtectedApps.cs` that block terminating or quarantining critical Windows OS processes (`explorer`, `taskmgr`, `csrss`, `lsass`, `svchost`, `winlogon`, `wininit`, `smss`, `dwm`, `services`) and Windows Update/Defender (`wuauserv`, `usosvc`, `tiworker`, `trustedinstaller`, `msmpeng`, `securityhealthservice`). Desktop browsers are excluded from **Quarantine** only (Efficiency mode, Normal, Auto-kill on close, and Kill remain available), and third-party apps like Antigravity and VS Code allow every option. See [SECURITY.md](SECURITY.md) for the full list.

### Is CoreHush free and private?
Yes. CoreHush is 100% open source under the MIT License, runs strictly locally with zero telemetry, and makes no outbound requests other than optional GitHub Release update checks.

---

## Documentation

- 📊 **[Measured Footprint & Reproducible Benchmarks](https://smitlad01.github.io/Corehush/benchmarks.html)**: Exact live RAM/CPU samples, binary sizes, NT snapshot timing, GitHub language breakdown, and reproduction commands.
- 🛡️ **[Security Policy & Protected Core (SECURITY.md)](SECURITY.md)**: Threat model, zero kernel driver guarantees, and protected process lists.
- 🔒 **[Privacy Policy & Zero-Telemetry Guarantee (PRIVACY.md)](PRIVACY.md)**: Details on localhost isolation, no tracking SDKs, and local JSON storage.
- 📖 **[Antivirus, Transparency & Safety Guide (SAFETY.md)](SAFETY.md)**: Explanation of Win32 APIs, heuristic false positive prevention, and audit steps.

---

## Contributing

Contributions, bug reports, and feature requests are welcome!
1. Fork the repository.
2. Create your feature branch (`git checkout -b feature/AmazingFeature`).
3. Build and run the native test suite to verify all checks pass:
   ```powershell
   powershell -ExecutionPolicy Bypass -File native\build_native.ps1
   .\native\CoreHush.Tests.exe
   ```
4. Commit your changes (`git commit -m 'feat: add amazing feature'`).
5. Push to the branch (`git push origin feature/AmazingFeature`).
6. Open a Pull Request.

---

## License

Distributed under the **MIT License**. See [LICENSE](LICENSE) for more information.

<div align="center">

**[CoreHush on GitHub](https://github.com/smitlad01/Corehush)** • **[Official Website](https://smitlad01.github.io/Corehush/)** • **[v2.5.4 Release](https://github.com/smitlad01/Corehush/releases/tag/v2.5.4)**<br>
<sub>Maintained by **Smit Lad (`smitlad01`)** • Open-source native Windows process governor.</sub>

</div>
