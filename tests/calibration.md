# EfficiencyHub Telemetry Calibration Guide

Use this procedure on Windows to verify that EfficiencyHub's CPU, system CPU, and memory numbers match Windows Task Manager.

## 1. Prerequisites

- Start EfficiencyHub (`node server.js` or `EfficiencyHub.exe`) and open `http://127.0.0.1:5252`.
- Open **Windows Task Manager** (`Ctrl+Shift+Esc`):
  - **Details** tab: right-click column headers → **Select columns** → enable **CPU**, **Memory (private working set)**, and **Working set (memory)**.
  - **Performance** tab → **CPU** view.

## 2. 4-Thread CPU Spin (30 seconds)

Run a deterministic 4-thread CPU spin in PowerShell (using a single `node` process with 4 worker threads so it appears as one `node.exe` process in Task Manager):

```powershell
node -e "const { Worker, isMainThread } = require('worker_threads'); if (isMainThread) { for (let i = 0; i < 4; i++) new Worker('const end = Date.now() + 30000; while (Date.now() < end) {}', { eval: true }); }"
```

Wait 5 seconds for both Task Manager and EfficiencyHub's 2-second sampler to stabilize, then record readings over the next 20 seconds.

## 3. Comparison & Acceptance Targets

| Metric | EfficiencyHub Source | Task Manager Reference | Target |
| :--- | :--- | :--- | :--- |
| **Per-process CPU %** | `dCPU / (dt * logicalCores) * 100` (sample timestamp `ts` from PowerShell, keyed by `pid:StartTimeMs`) | **Details** tab → **CPU** column for the `node.exe` spin process | Within **±3 percentage points** |
| **System CPU %** | `/api/system` (`os.cpus()` idle-time delta) | **Performance** tab → **CPU Utilization** | Within **±5 percentage points** |
| **Memory (table & group)** | `ramMb` (`Win32_PerfFormattedData_PerfProc_Process.WorkingSetPrivate`, fallback `WorkingSet64` with `ramApprox: true`) | **Details** tab → **Memory (private working set)** for `chrome.exe` and `Code.exe` (both single PID and group sum) | Within **±5%** |
| **Inspector Working Set** | `workingSetMb` (`WorkingSet64`) | **Details** tab → **Working set (memory)** | Within **±5%** |

## 4. Note on Task Manager Performance Tab (`% Processor Utility`)

On Windows 10/11, Task Manager's **Performance** tab displays **Processor Utility** (`\Processor Information(_Total)\% Processor Utility`) rather than raw kernel idle-time utilization (`1 - dIdle/dTotal`). When CPU turbo boost or power throttling is active:
- `% Processor Utility` scales work by `actual_freq / base_freq` and can exceed `100%` (clamped to `100%` in Task Manager) or diverge from `os.cpus()` idle-time delta by more than 5 points.
- The **Details** tab **CPU** column and EfficiencyHub's `/api/system` both measure time-based CPU utilization (`0–100%` of logical processor time), so they remain directly comparable.
- If calibration shows the Performance tab diverges solely due to `% Processor Utility` scaling during turbo/throttling, document the observed delta here before deciding whether to switch `/api/system` to `\Processor Information(_Total)\% Processor Utility`.
