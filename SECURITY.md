# Security Policy & System Safety Architecture

CoreHush is designed with a defense-in-depth security architecture. Because process management utilities interact with operating system execution states, CoreHush implements strict safeguards to protect your computer against system instability, unauthorized remote access, and privilege misuse.

---

## 1. Vulnerability Reporting

If you identify a security vulnerability or potential privilege escalation vector in CoreHush, please report it responsibly:

- **Security Advisory**: Submit a private advisory via GitHub Security Advisories at [https://github.com/smitlad01/corehush/security/advisories](https://github.com/smitlad01/corehush/security/advisories).
- **Maintainer Email**: Contact the security maintainer directly via GitHub profile [smitlad01](https://github.com/smitlad01).
- **Response Timeline**:
  - Initial acknowledgement: within 48 hours.
  - Triage and mitigation assessment: within 5 business days.
  - Public patch and release: coordinated disclosure upon fix validation.

Please do **not** open public issues for zero-day vulnerabilities.

---

## 2. Security Threat Model & Guarantees

CoreHush operates under a documented threat model providing four guarantees:

### A. 100% Userland Execution (Zero Kernel Drivers)
- **No Third-Party Kernel Drivers**: CoreHush does not install, package, or execute any Windows kernel drivers (`.sys` files), filter drivers, or hook drivers.
- **Ring-3 Safety**: All operations run strictly in standard Windows User Mode (Ring 3). The software cannot cause kernel-level blue screen errors (BSODs) or driver corruption.
- **Documented Win32 APIs**: Process priority adjustments and lifecycle management utilize only standard, documented Microsoft Win32 APIs (`SetPriorityClass`, `PROCESS_POWER_THROTTLING_EXECUTION_SPEED`, `Process.Kill()`).

### B. Localhost-Only Network Isolation & Request Authentication
- **127.0.0.1 Binding**: The CoreHush API and static dashboard bind strictly to IPv4 Loopback (`127.0.0.1`).
- **Strict Host & Origin Validation**: Every request must carry a `Host` header matching `127.0.0.1:PORT` or `localhost:PORT`; cross-origin `Origin` headers and `Access-Control-*` CORS headers are rejected/disabled.
- **Per-Launch Auth Token (`X-CH-Token`)**: On startup `server.js` generates a random 48-char hex token (overridable via `CH_TOKEN`), injects it into `index.html`, and requires `X-CH-Token` on every `POST` request.
- **Verified Updates**: Release checks use only the GitHub Releases API URL and verify the downloaded setup binary's SHA-256 checksum before staging or applying.
- **Local IPC Communication**: Control signals between the server and background daemon communicate through a local named pipe (`\\.\pipe\CoreHushSync`).

### C. Hardcoded Protected Application Lockdown
To prevent system lockups, boot failures, or user productivity loss, CoreHush enforces a shared hardcoded protected list in both `server.js` (`PROTECTED_CORE_APPS`) and `AutoEfficiencyWatcher.cs` (`ProtectedCoreApps` / `TerminationExcludes`):

- **Critical Operating System Subsystems**:
  - `explorer`, `taskmgr`, `csrss`, `lsass`, `winlogon`, `wininit`, `smss`, `services`, `svchost`, `dwm`
  - Additional daemon `TerminationExcludes`: `wuauserv`, `usosvc`, `tiworker`, `trustedinstaller`, `system`, `idle`, `registry`
- **Security & Antivirus Services**:
  - `msmpeng` (`MsMpEng.exe`), `securityhealthservice` (`SecurityHealthService.exe`)

Third-party apps, editors (such as Antigravity and VS Code), and OEM utilities are **not** hardcoded into Protected Core so users can apply any option. Desktop browsers (`chrome`, `brave`, `msedge`, `firefox`, `opera`, `vivaldi`, `chromium`, `arc`, `zen`, `waterfox`, `librewolf`) are also removed from Protected Core, with only **Quarantine** (`ban_from_background`) disabled.

Any attempt to toggle `auto_kill_on_close` / `ban_from_background` or invoke `/api/process/kill` (by name or PID) against a protected target is rejected with HTTP 400 Bad Request and ignored by the daemon.

### D. Input Sanitization & Injection Defense
- Process termination via `/api/process/kill` uses `execFile('taskkill.exe', ...)` (no shell) and strips `["'`|;&<>]` plus directory paths via `extractExeNameForKill`.
- EcoQoS enforcement and elevation commands use `execFile` / `spawn` with fixed binary paths (`powershell.exe`, `node.exe`) and environment variables rather than interpolating untrusted client parameters.

---

## 3. Supported Versions

| Version | Supported          | Security Updates |
| ------- | ------------------ | ---------------- |
| 2.4.x   | :white_check_mark: | Active           |
| < 2.4.0 | :x:                | Deprecated       |

---

## 4. Verification and Source Auditing

CoreHush is open-source under the MIT License. All C# source (`AutoEfficiencyWatcher.cs`, `CoreHushLauncher.cs`) and Node.js server code (`server.js`) are human-readable and can be rebuilt from source (`npm run build`). Pre-compiled binaries (`AutoEfficiencyWatcher.exe`, `CoreHush.exe`) and release installers are also provided for convenience.
