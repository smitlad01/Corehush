# Changelog

All notable changes to **CoreHush** are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

---

## [2.5.4] - 2026-12-26

### Fixed
- **Fixed Auto-Kill Missing Multi-Process / Electron Apps on Close ([#5](https://github.com/smitlad01/Corehush/issues/5), [#2](https://github.com/smitlad01/Corehush/issues/2))**:
  - Replaced the blind `StartTime > closedAt` relaunch check in `AutoEfficiencyWatcher.cs` with parent-PID awareness (`CreateToolhelp32Snapshot` + `KnownPidsByTarget`). Internal child/worker respawns during app shutdown (e.g. Anytype, Zoom, Electron apps) no longer reset `WindowWasActive` and leave apps running indefinitely; only genuine external relaunches (e.g. from `explorer.exe`) reset the close grace timer.
  - Increased `taskkill.exe /F /T` wait timeout from `1.0s` to `3.0s`, waited up to `500ms` after fallback `Process.Kill()` before checking `HasExited`, skipped already-exited child PIDs, and kept `WindowWasActive` set when any matching process survives so retries run automatically after the 60s cooldown.
  - Ignored zero-area (`<= 1x1 px`, non-minimized) dummy titled windows when detecting visible app windows (`IsIconic` + `GetWindowRect`), while preserving minimized and virtual-desktop apps.

---

## [2.5.3] - 2026-12-25

### Fixed
- **Fixed In-App Update `HTTP 403` Error ([#3](https://github.com/smitlad01/Corehush/issues/3))**: Replaced `Uri.ToString()` with `Uri.AbsoluteUri` when following GitHub Release redirects in `UpdateService.cs` so percent-encoded query parameters in signed CDN URLs (`release-assets.githubusercontent.com`) are preserved instead of decoded and rejected with `403 Forbidden`.
- **Fixed Installer Upgrade Dialogs & Locked `AutoEfficiencyWatcher.exe` ([#3](https://github.com/smitlad01/Corehush/issues/3))**:
  - Disabled Inno Setup's blank Restart Manager dialog (`CloseApplications=no`, `RestartApplications=no`).
  - Added `PrepareToInstall` to cleanly stop `CoreHush.exe` and `AutoEfficiencyWatcher.exe` before copying updated files.
  - Added automatic relaunch of `CoreHush.exe` on both interactive (`[Run]`) and silent (`ssPostInstall`) upgrades.
- **Fixed UI vs Watcher Substring Mismatch for Auto-Kill & Quarantine ([#2](https://github.com/smitlad01/Corehush/issues/2))**: Switched `auto_kill_on_close` and `ban_from_background` matching/removal in `RuleMatcher.cs`, `ProcessSampler.cs`, `ProcessViewPipeline.cs`, and `PolicyEnforcer.cs` to exact matching (`RuleMatchesExact` / `StripExact`), matching `AutoEfficiencyWatcher.cs`. Rules for `dashboard` or `samsungmagician` no longer falsely display on unrelated helpers/services (`DashboardNotificationManager.exe`, `SamsungMagicianSVC.exe`).

### Added
- **Quit All & Start Watcher with Windows ([#4](https://github.com/smitlad01/Corehush/issues/4))**:
  - Added a **`Quit all`** button in the footer to close both CoreHush UI and `AutoEfficiencyWatcher.exe` together.
  - Added a **`Start watcher with Windows`** checkbox in the footer that toggles `AutoEfficiencyWatcher.exe --no-dashboard` in `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` (no admin required).

---

## [2.5.2] - 2026-12-25

### Fixed
- **Auto-Kill on Close No Longer Blocks App Launches ([#2](https://github.com/smitlad01/Corehush/issues/2))**:
  - Removed the blind `1.0s` startup kill in `AutoEfficiencyWatcher.cs` so **Auto-kill on close** never terminates apps before they display a visible (or focused) window (fixes Firefox, Zoom, and Samsung Magician closing mid-launch on both Windows 10 and Windows 11).
  - Increased post-window-close grace period from `0.8s` to `2.5s` so splash → login → main-window transitions survive cleanly.
  - Added relaunch detection: if any matching PID starts after `closedAt` during the grace window, state resets immediately so rapid close-and-reopen never kills the new instance.
  - Included foreground PIDs (`GetForegroundWindow()`) alongside visible titled windows when checking if an app is active.
  - **Quarantine** behavior is unchanged (still stops non-browser windowless spawns immediately).

---

## [2.5.1] - 2026-12-24

### Changed
- **Lighter Standalone Native App**: Ships exclusively as the standalone native C#/WPF Windows app (`CoreHush.exe`) + `AutoEfficiencyWatcher.exe` with no Node.js setup required (only Windows 10/11 and .NET Framework 4.5+ built in).
- **Trimmed Protected Core to Windows OS & Defender Only**: Removed 8 third-party/optional apps (`chrome`, `brave`, `msedge`, `firefox`, `code`, `antigravity`, `agy`, `hp.omen.omencommandcenter`) from hardcoded `ProtectedCoreApps` and `GuiAppsNormalPriority`, leaving only 12 essential Windows OS/Defender processes and 7 exact-only `TerminationExcludes`.
- **Browser Quarantine-Only Guard**: Desktop browsers (`chrome`, `brave`, `msedge`, `firefox`, `opera`, `vivaldi`, `chromium`, `arc`, `zen`, `waterfox`, `librewolf`) are not in Protected Core and only block enabling **Quarantine** (`ban_from_background`). Efficiency mode, Normal, Auto-kill on close, Kill, and disabling an existing quarantine rule remain enabled. Exact matching keeps updaters and WebView2 (`msedgewebview2`, `braveupdate`, `edgeupdate`, `googleupdate`) unblocked.
- **Full Control for Third-Party Apps**: Apps like Antigravity, VS Code, and OEM utilities now have all policy options unlocked.
- **Improved Watcher Integration**: `AutoEfficiencyWatcher.cs` checks for the running `CoreHush` process directly for smoother startup and sync.
- **Native CI & Tests**: Streamlined `.github/workflows/ci.yml` and `native\CoreHush.Tests.exe` to build and verify the native app directly (15/15 tests passing).

---

## [2.5.0] - 2026-12-23

### Added
- **Native Windows Desktop App (`native\`, promoted to `CoreHush.exe`)**: Standalone C#/WPF desktop app (.NET Framework 4.5+, ~136–157 MB RAM, dark & light themes, live CPU sparkline, docked/overlay process inspector, keyboard navigation, and zero external dependencies).
- **On-Device Continuous Usage Learner (`UsageLearner.cs`)**: Zero-dependency streaming backend learner (Welford online RAM mean/variance, online P95 + peak RAM headroom estimation, active focus vs unfocused vs background ghost-close tracking, debounced window-close detection, 512-app capped atomic persistence in `usage-model.json`).
  - Automatically suppresses throttling/kill recommendations for heavily used or currently focused apps.
  - Protects critical private/custom apps (VPNs, password managers, backup/sync tools, databases, audio routers) as well as Windows Services and OS core.
  - Estimates generous, advisory-only sufficient RAM limits for apps (including > 250 MB / spiky workloads) once 30+ samples are observed.
  - Keeps lightweight observation running every 3s when minimized and pauses idle accrual during screen lock / UAC secure desktop.
- **Smart Priority Recommendation Engine (`Recommendations.cs`)**: Combines curated apps (verified on disk via `File.Exists` — never recommends uninstalled apps) with live-detected windowless background helpers, priority tiers (`Background · E-cores`, `Utility · Throttled`, `Tray · Auto-kill`, `Maintenance · Idle`), and `ImpactScore` ranking. Uses `QueryFullProcessImageName` for elevated path resolution while strictly excluding Windows OS paths, Defender, and `nvcontainer`.
- **Native Test Suite (`native\CoreHush.Tests.exe`)**: 16 deterministic automated tests covering protected apps parity, rule matching, atomic persistence, WCAG contrast, view pipeline, hysteresis, update verification, policy enforcement, priority recommendations, and usage learning.

### Fixed
- **Safety & Concurrency**: Added `>= 4` substring guard to `RuleMatcher.StripMatching` so short targets cannot strip unrelated rules; serialized `PolicyEnforcer.ToggleRule` snapshot/persist/apply under `_toggleSync`; added mirror write warning, temp-file cleanup, and `.bak` rollback in `RulesStore.WriteAtomic`; added `ProbeUnknown` sentinel in `EcoQosProbeCache` to stop false `"Blocked by Windows"` flashes; allowed cross-integrity restore messages via `ChangeWindowMessageFilterEx`.
- **Interactions & Accessibility**: Added `"Status (Z–A)"` sorting without double rebuild; scoped `OnPreviewKeyDown` shortcuts to list focus; added modal tab-cycling and focus restore; added row right-click and `Shift+F10` / `Apps` context menu with dark separators; closed stale inspector after process exit/group kill; fixed dark-mode contrast (`BorderControl`, switch knob ON, scrollbar thumb, sparkline) and control focus/pressed/disabled states; added full untruncated `PolicyTooltip`.
- **Visual Layout Polish**: Moved filter chips to a dedicated full-width toolbar row so narrow `960x600` windows stay single-row; widened row action buttons (`122px` / `174px` column) so `Remove auto-kill` / `Remove quarantine` never clip and match the active tab; aligned `Name` column headers, group rows, and single-process rows on one vertical gutter; centered `CheckBox` and `⋯` overflow dots; shifted toasts clear of the Inspector; hid empty memory bar tracks on stopped rows; fixed `Private bytes` span and System-tab footer text; standardized user-facing wording on **Efficiency mode**.

---

## [2.4.2] - 2026-12-14

### Added
- **Task Manager Calibration & Accuracy**: Private working set memory (`ramMb` + `workingSetMb`), real process `startTime` uptime, sample-time `Stopwatch` CPU delta keyed by `pid+StartTime`, real EcoQoS probe status (`Efficiency mode` / `Running` / `Blocked by Windows`), single `/api/system` CPU source, and `tests/calibration.md`.
- **Redesigned Dashboard**: Split into `public/index.html`, `public/app.css`, and `public/app.js` with 38px keyed rows, single primary row toggle + `...` menu + confirmation modals, `Add rule` dialog, keyboard navigation (`Up`/`Down`/`Enter`/`Esc`), and 2s visibility-aware polling.
- **RAM Limit Safety**: Group limits compare against private working set with MB/GB unit selector, 64 MB minimum validation, live usage display, and advisory-by-default badges with opt-in non-kill trimming.

### Fixed
- **Security & Reliability**: Enforced `Host`/`Origin` allowlist, per-launch `X-CH-Token`, SHA-256 verified updates, 20-app shared `PROTECTED_CORE_APPS`, `JavaScriptSerializer` rule parsing, 2s bounded named-pipe reads, and `ServiceController.GetServices()` Omen checks.

---

## [2.4.1] - 2026-12-07

### Fixed
- **Winget & Silent Installer Pre-Flight Checks**: Guarded `InitializeSetup()` failure dialogs with `if not WizardSilent() then` so `/SILENT` and `/VERYSILENT` installs never block on modal `MsgBox` prompts.
- **Fresh-Session Node.js Detection**: Expanded `CoreHushSetup.iss` Node.js discovery (`HasNodeJs()`) to probe `{autopf}\nodejs\node.exe`, `{pf64}\nodejs\node.exe`, `{localappdata}\Programs\nodejs\node.exe`, `HKLM\SOFTWARE\Node.js\InstallPath`, and HKLM/HKCU registry `Path` values when Node.js was installed in the same session.
- **Launcher Node.js Fallback**: Added `%ProgramFiles%\nodejs\node.exe` fallback in `CoreHushLauncher.cs` `EnsureServerRunning()` and updated setup executable reference to `CoreHush_Setup_v2.4.1.exe`.

### Changed
- Updated Inno Setup metadata (`AppPublisher=Smit Lad`, `ArchitecturesInstallIn64BitMode=x64compatible`, canonical GitHub URLs without `.git`).

---

## [2.4.0] - 2026-11-19

### Added
- **True Exit Auto-Kill**: Instant (<350ms) background termination for configured applications when their primary window is closed.
- **Named Pipe IPC (`\\.\pipe\CoreHushSync`)**: Zero-restart real-time synchronization between Node.js API and the C# background watcher daemon.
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
