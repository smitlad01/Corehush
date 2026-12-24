# Privacy Policy & Zero-Telemetry Guarantee

CoreHush is built on a non-negotiable principle: **Your personal computer, your processes, and your data belong to you alone.**

---

## 1. Zero Telemetry & Zero Analytics

- **No Tracking SDKs**: CoreHush contains zero third-party telemetry, metrics, tracking, or crash analytics libraries (no Google Analytics, no Sentry, no Mixpanel, no PostHog, no Segment).
- **No Diagnostic Pings**: CoreHush does not ping remote servers when started, stopped, or operated.
- **No Hardware Fingerprinting**: CoreHush does not read, hash, store, or transmit your MAC address, Motherboard UUID, CPU serial, or Windows Digital Product ID.

---

## 2. Zero Data Exfiltration Guarantee

CoreHush never collects, logs, or uploads:
- Your active or background process lists.
- Process window titles, open documents, file paths, or browser URLs.
- Keyboard or mouse inputs.
- Personal identity, usernames, email addresses, or IP addresses.
- System crash dumps or memory snapshots.

All process discovery, EcoQoS prioritization, and auto-kill policies execute strictly in local system volatile memory (RAM). Nothing is transmitted outside your machine.

---

## 3. 100% Offline & Local Operation

- **100% Local Operation**: CoreHush runs strictly as a native Windows desktop app and background daemon with no web server or external UI assets.
- **Local Rules Storage**: User-configured throttling and kill rules are stored locally on your hard drive in plain JSON format (`rules.json`) inside the application directory. You can inspect or modify this file at any time using any text editor.

---

## 4. Transparent Network Outbound Activity

CoreHush performs only **one** optional external outbound HTTP connection:
- **GitHub Release Checks (`GET /api/updates/check`)**:
  - Connects solely to the official public GitHub Releases API (`https://api.github.com/repos/smitlad01/CoreHush/releases/latest`).
  - Fetches the published version tag and release asset list.
  - Sends standard HTTP client headers (`User-Agent: CoreHush-Updater/...`, `Accept: application/vnd.github.v3+json`).
  - Transmits **zero** personal information, machine telemetry, or operational metrics.
  - If internet access is disconnected or blocked, CoreHush operates with full functionality offline.

---

## 5. Independent Auditability

Because CoreHush is 100% open source under the MIT License, you can independently verify these privacy guarantees:
1. Review the C# source under `native/` and `AutoEfficiencyWatcher.cs` to confirm zero telemetry or unexpected outbound calls.
2. Monitor process network traffic using tools like **Wireshark**, **Fiddler**, or **Sysinternals TCPView** to verify that zero external network packets are emitted during process management.
