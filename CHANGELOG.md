# Changelog

All notable changes to **EfficiencyHub** are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

---

## [2.4.2] - 2026-12-14

### Added
- **Task Manager Calibration & Accuracy**: Private working set memory (`ramMb` + `workingSetMb`), real process `startTime` uptime, sample-time `Stopwatch` CPU delta keyed by `pid+StartTime`, real EcoQoS probe status (`Efficiency mode` / `Running` / `Blocked by Windows`), single `/api/system` CPU source, and `tests/calibration.md`.
- **Redesigned Dashboard**: Split into `public/index.html`, `public/app.css`, and `public/app.js` with 38px keyed rows, single primary row toggle + `...` menu + confirmation modals, `Add rule` dialog, keyboard navigation (`Up`/`Down`/`Enter`/`Esc`), and 2s visibility-aware polling.
- **RAM Limit Safety**: Group limits compare against private working set with MB/GB unit selector, 64 MB minimum validation, live usage display, and advisory-by-default badges with opt-in non-kill trimming.

### Fixed
- **Security & Reliability**: Enforced `Host`/`Origin` allowlist, per-launch `X-EH-Token`, SHA-256 verified updates, 20-app shared `PROTECTED_CORE_APPS`, `JavaScriptSerializer` rule parsing, 2s bounded named-pipe reads, and `ServiceController.GetServices()` Omen checks.

---

## [2.4.1] - 2026-12-07

### Fixed
- **Winget & Silent Installer Pre-Flight Checks**: Guarded `InitializeSetup()` failure dialogs with `if not WizardSilent() then` so `/SILENT` and `/VERYSILENT` installs never block on modal `MsgBox` prompts.
- **Fresh-Session Node.js Detection**: Expanded `EfficiencyHubSetup.iss` Node.js discovery (`HasNodeJs()`) to probe `{autopf}\nodejs\node.exe`, `{pf64}\nodejs\node.exe`, `{localappdata}\Programs\nodejs\node.exe`, `HKLM\SOFTWARE\Node.js\InstallPath`, and HKLM/HKCU registry `Path` values when Node.js was installed in the same session.
- **Launcher Node.js Fallback**: Added `%ProgramFiles%\nodejs\node.exe` fallback in `EfficiencyHubLauncher.cs` `EnsureServerRunning()` and updated setup executable reference to `EfficiencyHub_Setup_v2.4.1.exe`.

### Changed
- Updated Inno Setup metadata (`AppPublisher=Smit Lad`, `ArchitecturesInstallIn64BitMode=x64compatible`, canonical GitHub URLs without `.git`).

---

## [2.4.0] - 2026-11-19

### Added
- **True Exit Auto-Kill**: Instant (<350ms) background termination for configured applications when their primary window is closed.
- **Named Pipe IPC (`\\.\pipe\EfficiencyHubSync`)**: Zero-restart real-time synchronization between Node.js API and the C# background watcher daemon.
- **One-Click UAC Elevation**: Smart pre-launch permission checks with graceful port release and UAC relaunch.
- **Persistent Rule Matrix**: Full visibility over configured auto-kill and quarantine rules even when target processes are not running.
- **Background Auto-Updater**: In-app GitHub release verification, background downloading, and staging.
- **Pre-Flight Gated Installer**: Inno Setup installer script enforcing Administrator privileges, .NET 4.5+, and Node.js runtime.
- **Security & Trust Documentation**: Comprehensive `SECURITY.md`, `PRIVACY.md`, and `SAFETY.md` detailing 100% userland isolation, zero telemetry, and protected system components.
- **Comprehensive E2E Test Suite**: 82 automated test specifications across feature contracts, error boundaries, interactions, and operational lifecycles.

### Changed
- Streamlined dashboard UI by removing redundant top stat cards to reclaim vertical space for the process ledger.
- Hardcoded protected application lockdown for Windows Defender, Explorer, Task Manager, and active web browsers.

### Fixed
- Fixed port `EADDRINUSE` conflict on administrative elevation relaunch.
- Fixed 15-second background polling delay by migrating watcher to an event-driven loop.
