const http = require('http');
const https = require('https');
const crypto = require('crypto');
const fs = require('fs');
const path = require('path');
const os = require('os');
const net = require('net');
const { exec, execSync, execFile, spawn } = require('child_process');

const PORT = Number(process.env.PORT) || 5252;
const VERSION = '2.5.0';
const CH_TOKEN = process.env.CH_TOKEN || crypto.randomBytes(24).toString('hex');
const DEFAULT_UPDATE_API_URL = 'https://api.github.com/repos/smitlad01/CoreHush/releases/latest';
const UPDATE_API_URL = process.env.EH_UPDATE_API_URL || DEFAULT_UPDATE_API_URL;
const PUBLIC_DIR = path.resolve(__dirname, 'public');
const DATA_DIR = process.env.EH_DATA_DIR ? path.resolve(process.env.EH_DATA_DIR) : null;
const RULES_PATH = DATA_DIR ? path.join(DATA_DIR, 'rules.json') : path.join(__dirname, 'rules.json');
const APPDATA_RULES_PATH = DATA_DIR
    ? path.join(DATA_DIR, 'appdata-rules.json')
    : path.join(
        process.env.LOCALAPPDATA || path.join(process.env.USERPROFILE || os.homedir(), 'AppData', 'Local'),
        'AutoEfficiencyWatcher',
        'rules.json'
    );

const MAX_BODY_BYTES = 1024 * 1024; // 1 MB
const PROCESS_CACHE_TTL_MS = 1500;
const VALID_RULE_MODES = new Set(['efficiency', 'normal', 'auto_kill_on_close', 'ban_from_background']);
const PROTECTED_CORE_APPS = [
    'explorer', 'taskmgr', 'msmpeng', 'securityhealthservice',
    'csrss', 'lsass', 'winlogon', 'wininit',
    'smss', 'services', 'svchost', 'dwm'
];

const QUARANTINE_BLOCKED_BROWSERS = [
    'chrome', 'brave', 'msedge', 'firefox', 'opera', 'vivaldi',
    'chromium', 'arc', 'zen', 'waterfox', 'librewolf'
];

function isQuarantineBlockedBrowser(rawName) {
    const clean = String(rawName || '').toLowerCase().replace(/\.exe$/i, '').trim();
    if (!clean) return false;
    return QUARANTINE_BLOCKED_BROWSERS.includes(clean);
}

function isProtectedApp(rawName) {
    const clean = String(rawName || '').toLowerCase().replace(/\.exe$/i, '').trim();
    if (!clean) return false;
    return PROTECTED_CORE_APPS.some(p => clean === p || (p.length >= 4 && clean.includes(p)));
}

function isAllowedUpdateUrl(rawUrl) {
    let parsed;
    try {
        parsed = new URL(rawUrl);
    } catch (e) {
        return false;
    }
    if (process.env.EH_UPDATE_API_URL) {
        try {
            const envUrl = new URL(process.env.EH_UPDATE_API_URL);
            if (parsed.protocol === envUrl.protocol && parsed.host === envUrl.host) {
                return true;
            }
        } catch (e) { }
    }
    if (parsed.protocol !== 'https:') return false;
    const host = parsed.hostname.toLowerCase();
    return host === 'github.com' || host.endsWith('.github.com') ||
        host === 'githubusercontent.com' || host.endsWith('.githubusercontent.com');
}

function sendJson(res, statusCode, payload) {
    if (res.headersSent) return;
    res.writeHead(statusCode, { 'Content-Type': 'application/json' });
    res.end(JSON.stringify(payload));
}

function readJsonBody(req, maxBytes = MAX_BODY_BYTES) {
    return new Promise((resolve, reject) => {
        let body = '';
        let byteLen = 0;
        let settled = false;

        req.on('data', chunk => {
            if (settled) return;
            byteLen += chunk.length;
            if (byteLen > maxBytes) {
                settled = true;
                const err = new Error('Payload Too Large');
                err.statusCode = 413;
                reject(err);
                req.destroy();
                return;
            }
            body += chunk;
        });

        req.on('end', () => {
            if (settled) return;
            settled = true;
            if (!body || !body.trim()) {
                resolve({});
                return;
            }
            try {
                resolve(JSON.parse(body));
            } catch (e) {
                const err = new Error('Malformed JSON payload');
                err.statusCode = 400;
                reject(err);
            }
        });

        req.on('error', err => {
            if (settled) return;
            settled = true;
            err.statusCode = 400;
            reject(err);
        });
    });
}

// Cached OS Privilege State (non-blocking periodic refresh after initial startup check)
let isElevatedCache = false;
let elevatedCheckInFlight = false;

try {
    execSync('net session', { stdio: 'ignore', timeout: 2000 });
    isElevatedCache = true;
} catch (e) {
    isElevatedCache = false;
}

function checkIsElevatedAsync() {
    return new Promise(resolve => {
        execFile('net.exe', ['session'], { timeout: 2000 }, err => {
            isElevatedCache = !err;
            resolve(isElevatedCache);
        });
    });
}

setInterval(() => {
    if (elevatedCheckInFlight) return;
    elevatedCheckInFlight = true;
    checkIsElevatedAsync().finally(() => {
        elevatedCheckInFlight = false;
    });
}, 5000).unref();

// Cached Daemon State (non-blocking tasklist check)
let daemonRunningCache = false;
let daemonCheckInFlight = false;

function checkDaemonRunning() {
    if (daemonCheckInFlight) return;
    daemonCheckInFlight = true;
    execFile(
        'tasklist.exe',
        ['/FI', 'IMAGENAME eq AutoEfficiencyWatcher.exe', '/NH', '/FO', 'CSV'],
        { timeout: 2000 },
        (err, stdout) => {
            daemonCheckInFlight = false;
            if (err || !stdout) {
                daemonRunningCache = false;
                return;
            }
            daemonRunningCache = stdout.toLowerCase().includes('autoefficiencywatcher.exe');
        }
    );
}
checkDaemonRunning();
setInterval(checkDaemonRunning, 5000).unref();

// In-App Background Update State
const updateState = {
    status: 'idle',
    progress: 0,
    latestVersion: null,
    downloadUrl: null,
    expectedSha256: null,
    checksumUrl: null,
    verified: false,
    releaseNotes: '',
    file: null
};

function compareSemVer(v1, v2) {
    const p1 = (v1 || '0.0.0').replace(/^v/, '').split('.').map(x => parseInt(x, 10) || 0);
    const p2 = (v2 || '0.0.0').replace(/^v/, '').split('.').map(x => parseInt(x, 10) || 0);
    for (let i = 0; i < 3; i++) {
        const a = p1[i] || 0;
        const b = p2[i] || 0;
        if (a > b) return 1;
        if (a < b) return -1;
    }
    return 0;
}

function signalWatcher(cmd = 'RELOAD') {
    try {
        const client = net.connect('\\\\.\\pipe\\CoreHushSync', () => {
            client.write(cmd + '\n');
            client.end();
        });
        client.on('error', () => {
            // Watcher daemon may not be active; ignore gracefully
        });
    } catch (e) {
        // Ignore gracefully
    }
}

function normalizeRamLimits(raw) {
    const out = {};
    if (!raw || typeof raw !== 'object' || Array.isArray(raw)) return out;
    for (const [k, v] of Object.entries(raw)) {
        const cleanKey = String(k || '').toLowerCase().replace(/\.exe$/i, '').trim();
        const mb = Math.round(Number(v));
        if (cleanKey && Number.isFinite(mb) && mb >= 64) {
            out[cleanKey] = mb;
        }
    }
    return out;
}

function normalizeRamLimitEnforce(raw) {
    const out = {};
    if (!raw || typeof raw !== 'object' || Array.isArray(raw)) return out;
    for (const [k, v] of Object.entries(raw)) {
        const cleanKey = String(k || '').toLowerCase().replace(/\.exe$/i, '').trim();
        if (cleanKey && v === true) {
            out[cleanKey] = true;
        }
    }
    return out;
}

function normalizeRulesShape(parsed) {
    const obj = parsed && typeof parsed === 'object' ? parsed : {};
    return {
        efficiency: Array.isArray(obj.efficiency) ? obj.efficiency : [],
        normal: Array.isArray(obj.normal) ? obj.normal : [],
        auto_kill_on_close: Array.isArray(obj.auto_kill_on_close) ? obj.auto_kill_on_close : [],
        ban_from_background: Array.isArray(obj.ban_from_background) ? obj.ban_from_background : [],
        ram_limits: normalizeRamLimits(obj.ram_limits),
        ram_limit_enforce: normalizeRamLimitEnforce(obj.ram_limit_enforce)
    };
}

let lastGoodRules = null;
let lastRulesReadFailed = false;

function getRules() {
    let targetPath = null;
    try {
        const hasWorkspace = fs.existsSync(RULES_PATH);
        const hasAppData = fs.existsSync(APPDATA_RULES_PATH);

        if (hasWorkspace && hasAppData) {
            const mtimeWorkspace = fs.statSync(RULES_PATH).mtimeMs;
            const mtimeAppData = fs.statSync(APPDATA_RULES_PATH).mtimeMs;
            targetPath = mtimeAppData > mtimeWorkspace ? APPDATA_RULES_PATH : RULES_PATH;
        } else if (hasAppData) {
            targetPath = APPDATA_RULES_PATH;
        } else if (hasWorkspace) {
            targetPath = RULES_PATH;
        }

        if (targetPath) {
            const parsed = normalizeRulesShape(JSON.parse(fs.readFileSync(targetPath, 'utf8')));
            lastGoodRules = parsed;
            lastRulesReadFailed = false;
            return parsed;
        }
        lastRulesReadFailed = false;
    } catch (e) {
        lastRulesReadFailed = true;
        if (targetPath && fs.existsSync(targetPath)) {
            try { fs.copyFileSync(targetPath, `${targetPath}.bak`); } catch (_) { }
        }
        if (lastGoodRules) {
            return normalizeRulesShape(lastGoodRules);
        }
    }
    return {
        efficiency: [],
        normal: ['chrome', 'brave'],
        auto_kill_on_close: [],
        ban_from_background: [],
        ram_limits: {},
        ram_limit_enforce: {}
    };
}

function writeFileAtomicSync(filePath, data) {
    const tmpPath = `${filePath}.tmp.${process.pid}`;
    fs.writeFileSync(tmpPath, data, 'utf8');
    fs.renameSync(tmpPath, filePath);
}

function saveRules(rules) {
    if (lastRulesReadFailed) {
        console.error('[CoreHush] Refusing to overwrite rules.json because the last read/parse failed.');
        return false;
    }
    const normalized = normalizeRulesShape(rules);
    lastGoodRules = normalized;
    const data = JSON.stringify(normalized, null, 2);
    try {
        writeFileAtomicSync(RULES_PATH, data);
    } catch (e) {
        try { fs.writeFileSync(RULES_PATH, data, 'utf8'); } catch (_) { }
    }
    try {
        const dir = path.dirname(APPDATA_RULES_PATH);
        if (!fs.existsSync(dir)) fs.mkdirSync(dir, { recursive: true });
        writeFileAtomicSync(APPDATA_RULES_PATH, data);
    } catch (e) {
        try { fs.writeFileSync(APPDATA_RULES_PATH, data, 'utf8'); } catch (_) { }
    }
    return true;
}

const mimeTypes = {
    '.html': 'text/html; charset=utf-8',
    '.css': 'text/css; charset=utf-8',
    '.js': 'text/javascript; charset=utf-8',
    '.json': 'application/json; charset=utf-8',
    '.svg': 'image/svg+xml',
    '.png': 'image/png',
    '.ico': 'image/x-icon'
};

// Background cache of running Windows Services mapped by PID
let servicesByPid = {};
let servicesRefreshInFlight = false;
const svcPsCmd = `Get-CimInstance Win32_Service | Where-Object { $_.ProcessId -gt 0 -and $_.State -eq 'Running' } | Select-Object ProcessId, Name, DisplayName | ConvertTo-Json -Compress`;

function parseServicesJson(stdout) {
    if (!stdout || !stdout.trim()) return {};
    let data = JSON.parse(stdout);
    if (!Array.isArray(data)) data = [data];
    const map = {};
    for (const s of data) {
        const pid = s.ProcessId;
        if (!map[pid]) map[pid] = [];
        map[pid].push({ name: s.Name, displayName: s.DisplayName });
    }
    return map;
}

function refreshServicesCache() {
    if (servicesRefreshInFlight) return;
    servicesRefreshInFlight = true;
    execFile(
        'powershell.exe',
        ['-NoProfile', '-Command', svcPsCmd],
        { maxBuffer: 10 * 1024 * 1024, timeout: 8000 },
        (err, stdout) => {
            servicesRefreshInFlight = false;
            if (!err && stdout) {
                try {
                    servicesByPid = parseServicesJson(stdout);
                } catch (e) { }
            }
        }
    );
}
refreshServicesCache();
setInterval(refreshServicesCache, 10000).unref();

// Short-lived cache + in-flight deduplication for raw Get-Process snapshot
let rawProcessCache = { data: null, timestamp: 0 };
let rawProcessInFlight = null;
let prevCpuByKey = new Map();
let prevCpuTimestamp = 0;
let cpuPercentByPid = new Map();
const ecoApplyStatusByTarget = new Map();
const CPU_CORES = Math.max(1, (os.cpus() || []).length);
const procPsScript = `
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class EcoProbe {
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GetProcessInformation(IntPtr hProcess, int infoClass, ref PPT state, uint size);
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool CloseHandle(IntPtr hObject);
    [StructLayout(LayoutKind.Sequential)]
    public struct PPT { public uint Version; public uint ControlMask; public uint StateMask; }
    public static int Probe(int pid) {
        IntPtr h = OpenProcess(0x1000, false, pid);
        if (h == IntPtr.Zero) {
            return Marshal.GetLastWin32Error() == 5 ? -1 : 0;
        }
        try {
            PPT s = new PPT { Version = 1 };
            if (GetProcessInformation(h, 4, ref s, (uint)Marshal.SizeOf(typeof(PPT)))) {
                return ((s.ControlMask & 0x1) != 0 && (s.StateMask & 0x1) != 0) ? 1 : 0;
            }
            return 0;
        } finally { CloseHandle(h); }
    }
}
"@ -ErrorAction SilentlyContinue
$privMap = @{}
try {
    $perf = Get-CimInstance Win32_PerfFormattedData_PerfProc_Process -Property IDProcess,WorkingSetPrivate -ErrorAction SilentlyContinue
    if ($perf) {
        foreach ($item in $perf) {
            if ($item.IDProcess -gt 0) { $privMap[[int]$item.IDProcess] = [double]$item.WorkingSetPrivate }
        }
    }
} catch {}
$sampleTs = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
$procs = @(Get-Process | Select-Object Id, ProcessName, @{N='WS_MB';E={[math]::Round($_.WorkingSet64/1MB,1)}}, @{N='Priv_MB';E={if ($privMap.ContainsKey($_.Id)) { [math]::Round($privMap[$_.Id]/1MB,1) } else { $null }}}, @{N='CPU_Sec';E={[math]::Round($_.CPU,3)}}, @{N='StartTimeMs';E={try { ([DateTimeOffset]$_.StartTime.ToUniversalTime()).ToUnixTimeMilliseconds() } catch { $null }}}, PriorityClass, MainWindowHandle, MainWindowTitle, @{N='EcoProbe';E={[EcoProbe]::Probe($_.Id)}})
@{ ts = $sampleTs; procs = $procs } | ConvertTo-Json -Compress
`;
const procPsEncoded = Buffer.from(procPsScript, 'utf16le').toString('base64');

let prevSysCpuTotals = null;
let sysCpuPercentCache = 0;

function sampleSystemCpuPercent() {
    const cpus = os.cpus();
    if (!cpus || cpus.length === 0) return sysCpuPercentCache;
    let idle = 0;
    let total = 0;
    for (const cpu of cpus) {
        const t = cpu.times;
        idle += t.idle;
        total += t.user + t.nice + t.sys + t.idle + t.irq;
    }
    if (prevSysCpuTotals) {
        const dIdle = idle - prevSysCpuTotals.idle;
        const dTotal = total - prevSysCpuTotals.total;
        if (dTotal > 0) {
            sysCpuPercentCache = Math.max(0, Math.min(100, Math.round(((1 - dIdle / dTotal) * 100) * 10) / 10));
        }
    }
    prevSysCpuTotals = { idle, total };
    return sysCpuPercentCache;
}
sampleSystemCpuPercent();
setInterval(sampleSystemCpuPercent, 1500).unref();

function updateCpuPercentages(data, sampleTs) {
    const dtSec = prevCpuTimestamp > 0 ? (sampleTs - prevCpuTimestamp) / 1000 : 0;
    const nextCpuByKey = new Map();
    const nextPctByPid = new Map();

    for (const p of data) {
        const pid = p.Id;
        const startKey = (typeof p.StartTimeMs === 'number' && Number.isFinite(p.StartTimeMs)) ? p.StartTimeMs : 'na';
        const sampleKey = `${pid}:${startKey}`;
        const cpuSec = Number(p.CPU_Sec) || 0;
        nextCpuByKey.set(sampleKey, cpuSec);

        if (dtSec > 0.05 && prevCpuByKey.has(sampleKey)) {
            const dCpu = cpuSec - prevCpuByKey.get(sampleKey);
            if (dCpu >= 0) {
                const pct = Math.max(0, Math.min(100, Math.round(((dCpu / (dtSec * CPU_CORES)) * 100) * 10) / 10));
                nextPctByPid.set(pid, pct);
                continue;
            }
        }
        nextPctByPid.set(pid, 0);
    }

    prevCpuByKey = nextCpuByKey;
    prevCpuTimestamp = sampleTs;
    cpuPercentByPid = nextPctByPid;
}

function getRawProcesses() {
    const now = Date.now();
    if (rawProcessCache.data && (now - rawProcessCache.timestamp < PROCESS_CACHE_TTL_MS)) {
        return Promise.resolve(rawProcessCache.data);
    }
    if (rawProcessInFlight) {
        return rawProcessInFlight;
    }

    rawProcessInFlight = new Promise((resolve, reject) => {
        execFile(
            'powershell.exe',
            ['-NoProfile', '-EncodedCommand', procPsEncoded],
            { maxBuffer: 10 * 1024 * 1024, timeout: 8000 },
            (err, stdout) => {
                rawProcessInFlight = null;
                if (err) {
                    reject(err);
                    return;
                }
                try {
                    if (!stdout || !stdout.trim()) {
                        rawProcessCache = { data: [], timestamp: Date.now() };
                        resolve([]);
                        return;
                    }
                    const parsed = JSON.parse(stdout);
                    const sampleTs = (parsed && typeof parsed.ts === 'number' && Number.isFinite(parsed.ts))
                        ? parsed.ts
                        : Date.now();
                    let data;
                    if (parsed && Array.isArray(parsed.procs)) {
                        data = parsed.procs;
                    } else if (parsed && parsed.procs) {
                        data = [parsed.procs];
                    } else if (Array.isArray(parsed)) {
                        data = parsed;
                    } else {
                        data = [parsed];
                    }
                    updateCpuPercentages(data, sampleTs);
                    rawProcessCache = { data, timestamp: Date.now() };
                    resolve(data);
                } catch (parseErr) {
                    reject(parseErr);
                }
            }
        );
    });

    return rawProcessInFlight;
}

function mapPriority(p) {
    if (p === 64 || p === 'Idle') return { name: 'Idle', isEff: true };
    if (p === 16384 || p === 'BelowNormal') return { name: 'Below Normal', isEff: true };
    if (p === 32 || p === 'Normal') return { name: 'Normal', isEff: false };
    if (p === 32768 || p === 'AboveNormal') return { name: 'Above Normal', isEff: false };
    if (p === 128 || p === 'High') return { name: 'High', isEff: false };
    if (p === 256 || p === 'RealTime') return { name: 'Real Time', isEff: false };
    return { name: String(p || 'Normal'), isEff: false };
}

function ruleMatches(val, set) {
    if (!val || !set || set.size === 0) return false;
    const lower = val.toLowerCase().trim();
    const noExt = lower.replace(/\.exe$/i, '');
    for (const item of set) {
        const itemLower = item.toLowerCase().trim();
        const itemNoExt = itemLower.replace(/\.exe$/i, '');
        if (!itemNoExt) continue;
        if (lower === itemLower || noExt === itemNoExt) return true;
        if (itemNoExt.length >= 4 && noExt.includes(itemNoExt)) return true;
        if (noExt.length >= 4 && itemNoExt.startsWith(noExt + ' ')) return true;
    }
    return false;
}

function stripMatching(arr, t) {
    return (arr || []).filter(item => {
        const lower = item.toLowerCase().trim();
        return lower !== t && !t.includes(lower) && !lower.includes(t);
    });
}

const applyEcoScript = `
$target = ($env:COREHUSH_TARGET + '').ToLowerInvariant().Trim() -replace '\\.exe$', ''
$enableEco = ($env:COREHUSH_ECO -eq '1')
$extraPids = @{}
if ($env:COREHUSH_PIDS) {
    foreach ($part in ($env:COREHUSH_PIDS -split ',')) {
        $p = 0
        if ([int]::TryParse($part.Trim(), [ref]$p) -and $p -gt 0) { $extraPids[$p] = $true }
    }
}
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public class EcoEnforcer {
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool SetPriorityClass(IntPtr hProcess, uint prio);
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool SetProcessInformation(IntPtr hProcess, int infoClass, ref PPT state, uint size);
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool CloseHandle(IntPtr hObject);
    [StructLayout(LayoutKind.Sequential)]
    public struct PPT { public uint Version; public uint ControlMask; public uint StateMask; }
    public static int Apply(int pid, bool enable) {
        IntPtr h = OpenProcess(0x1200, false, pid);
        if (h == IntPtr.Zero) return Marshal.GetLastWin32Error();
        try {
            SetPriorityClass(h, enable ? 0x00000040u : 0x00000020u);
            uint flags = 0x1u | 0x4u;
            PPT s = new PPT { Version = 1, ControlMask = flags, StateMask = enable ? flags : 0u };
            if (SetProcessInformation(h, 4, ref s, (uint)Marshal.SizeOf(typeof(PPT)))) return 0;
            int err = Marshal.GetLastWin32Error();
            return err == 0 ? -1 : err;
        } finally { CloseHandle(h); }
    }
}
"@ -ErrorAction SilentlyContinue
$matched = 0; $applied = 0; $failed = 0; $accessDenied = 0; $lastError = 0
if ($target -or $extraPids.Count -gt 0) {
    Get-Process | ForEach-Object {
        $n = ($_.ProcessName + '').ToLowerInvariant().Trim()
        $isPidMatch = $extraPids.ContainsKey($_.Id)
        $isNameMatch = $target -and ($n -ne 'svchost') -and (($n -eq $target) -or ($target.Length -ge 4 -and $n.Contains($target)) -or ($n.Length -ge 4 -and $target.StartsWith($n + ' ')))
        if ($isPidMatch -or $isNameMatch) {
            $matched++
            $rc = [EcoEnforcer]::Apply($_.Id, $enableEco)
            if ($rc -eq 0) { $applied++ } else {
                $failed++
                $lastError = $rc
                if ($rc -eq 5) { $accessDenied++ }
            }
        }
    }
}
@{ matched = $matched; applied = $applied; failed = $failed; accessDenied = $accessDenied; lastError = $lastError } | ConvertTo-Json -Compress
`;
const applyEcoEncoded = Buffer.from(applyEcoScript, 'utf16le').toString('base64');

function findServicePidsForTarget(target) {
    const pids = [];
    const targetSet = new Set([target]);
    for (const [pidStr, svcs] of Object.entries(servicesByPid)) {
        if (!Array.isArray(svcs) || svcs.length === 0) continue;
        // For multi-service svchost, avoid throttling unrelated services; only match single-service or dedicated service processes
        if (svcs.length > 1 && svcs.some(s => (s.name || '').toLowerCase() !== target)) {
            const pid = Number(pidStr);
            if (Number.isInteger(pid) && pid > 0) {
                // Only include if all services match or it's not a shared svchost; check in applyEcoScript
                continue;
            }
        }
        const matched = svcs.some(s => ruleMatches(s.name, targetSet) || ruleMatches(s.displayName, targetSet));
        if (matched) pids.push(pidStr);
    }
    return pids;
}

function applyEcoQoSToProcess(target, enableEco) {
    const svcPids = findServicePidsForTarget(target);
    return new Promise(resolve => {
        execFile(
            'powershell.exe',
            ['-NoProfile', '-EncodedCommand', applyEcoEncoded],
            {
                env: { ...process.env, COREHUSH_TARGET: target, COREHUSH_ECO: enableEco ? '1' : '0', COREHUSH_PIDS: svcPids.join(',') },
                timeout: 5000
            },
            (err, stdout) => {
                if (err || !stdout || !stdout.trim()) {
                    const msg = err ? err.message : 'No output';
                    ecoApplyStatusByTarget.set(target, { blocked: false, reason: msg, timestamp: Date.now() });
                    resolve({ matched: 0, applied: 0, failed: 0, accessDenied: 0, lastError: 0, error: msg });
                    return;
                }
                try {
                    const parsed = JSON.parse(stdout.trim());
                    if (parsed.matched > 0 && parsed.applied === 0 && parsed.failed > 0) {
                        const isDenied = parsed.accessDenied > 0 || parsed.lastError === 5;
                        const reason = isDenied
                            ? 'Blocked by Windows (access denied — protected or elevated process)'
                            : `Windows refused EcoQoS (Win32 error ${parsed.lastError || 'unknown'})`;
                        ecoApplyStatusByTarget.set(target, { blocked: true, accessDenied: isDenied, reason, timestamp: Date.now() });
                        parsed.reason = reason;
                    } else if (parsed.applied > 0) {
                        ecoApplyStatusByTarget.delete(target);
                    }
                    resolve(parsed);
                } catch (e) {
                    resolve({ matched: 0, applied: 0, failed: 0, accessDenied: 0, lastError: 0 });
                }
            }
        );
    });
}

function extractExeNameForKill(rawName) {
    let cleaned = (rawName || '').trim();
    // Handle display formats like "foo.exe — Service Name" or "Service Name (svchost.exe)"
    const dashMatch = cleaned.match(/^(.+?\.exe)\s+—/i);
    if (dashMatch) {
        cleaned = dashMatch[1];
    } else {
        const parenMatch = cleaned.match(/\(([^()]+\.exe)\)$/i);
        if (parenMatch) {
            cleaned = parenMatch[1];
        }
    }
    cleaned = path.basename(cleaned).replace(/["'`|;&<>]/g, '').trim();
    if (!cleaned) return '';
    return cleaned.replace(/\.exe$/i, '') + '.exe';
}

function downloadWithRedirects(targetUrl, tempFile, maxRedirects = 5) {
    return new Promise((resolve, reject) => {
        if (!isAllowedUpdateUrl(targetUrl)) {
            reject(new Error('Disallowed update URL'));
            return;
        }
        const parsed = new URL(targetUrl);

        const client = parsed.protocol === 'https:' ? https : http;
        const reqDl = client.get(
            targetUrl,
            { headers: { 'User-Agent': `CoreHush-Updater/${VERSION}` }, timeout: 15000 },
            resp => {
                if (resp.statusCode >= 300 && resp.statusCode < 400 && resp.headers.location) {
                    resp.resume();
                    if (maxRedirects <= 0) {
                        reject(new Error('Too many redirects'));
                        return;
                    }
                    const nextUrl = new URL(resp.headers.location, targetUrl).toString();
                    downloadWithRedirects(nextUrl, tempFile, maxRedirects - 1).then(resolve, reject);
                    return;
                }

                if (resp.statusCode >= 400) {
                    resp.resume();
                    reject(new Error(`HTTP ${resp.statusCode}`));
                    return;
                }

                const total = parseInt(resp.headers['content-length'] || '0', 10);
                let received = 0;
                const outStream = fs.createWriteStream(tempFile);

                resp.on('data', chunk => {
                    received += chunk.length;
                    if (total > 0) {
                        updateState.progress = Math.min(99, Math.round((received / total) * 100));
                    } else {
                        updateState.progress = Math.min(95, updateState.progress + 10);
                    }
                });

                resp.on('error', err => {
                    outStream.destroy();
                    reject(err);
                });

                outStream.on('error', err => {
                    resp.destroy();
                    reject(err);
                });

                outStream.on('finish', () => {
                    resolve();
                });

                resp.pipe(outStream);
            }
        );

        reqDl.on('timeout', () => {
            reqDl.destroy(new Error('Download timeout'));
        });

        reqDl.on('error', reject);
    });
}

function fetchTextWithRedirects(targetUrl, maxRedirects = 5) {
    return new Promise((resolve, reject) => {
        if (!isAllowedUpdateUrl(targetUrl)) {
            reject(new Error('Disallowed checksum URL'));
            return;
        }
        const parsed = new URL(targetUrl);
        const client = parsed.protocol === 'https:' ? https : http;
        const reqGet = client.get(
            targetUrl,
            { headers: { 'User-Agent': `CoreHush-Updater/${VERSION}` }, timeout: 10000 },
            resp => {
                if (resp.statusCode >= 300 && resp.statusCode < 400 && resp.headers.location) {
                    resp.resume();
                    if (maxRedirects <= 0) {
                        reject(new Error('Too many redirects'));
                        return;
                    }
                    const nextUrl = new URL(resp.headers.location, targetUrl).toString();
                    fetchTextWithRedirects(nextUrl, maxRedirects - 1).then(resolve, reject);
                    return;
                }
                if (resp.statusCode >= 400) {
                    resp.resume();
                    reject(new Error(`HTTP ${resp.statusCode}`));
                    return;
                }
                let body = '';
                resp.on('data', chunk => {
                    body += chunk;
                    if (body.length > 65536) {
                        resp.destroy(new Error('Checksum payload too large'));
                    }
                });
                resp.on('end', () => resolve(body));
                resp.on('error', reject);
            }
        );
        reqGet.on('timeout', () => reqGet.destroy(new Error('Checksum timeout')));
        reqGet.on('error', reject);
    });
}

function parseSha256Hex(raw) {
    const m = String(raw || '').match(/\b([a-f0-9]{64})\b/i);
    return m ? m[1].toLowerCase() : null;
}

function computeFileSha256(filePath) {
    return new Promise((resolve, reject) => {
        const hash = crypto.createHash('sha256');
        const stream = fs.createReadStream(filePath);
        stream.on('data', chunk => hash.update(chunk));
        stream.on('end', () => resolve(hash.digest('hex').toLowerCase()));
        stream.on('error', reject);
    });
}

const server = http.createServer(async (req, res) => {
    const allowedHosts = new Set([`127.0.0.1:${PORT}`, `localhost:${PORT}`]);
    const hostHeader = String(req.headers.host || '').toLowerCase().trim();
    if (!allowedHosts.has(hostHeader)) {
        sendJson(res, 403, { error: 'Forbidden: Invalid Host' });
        return;
    }

    const originHeader = req.headers.origin;
    if (originHeader !== undefined) {
        const normOrigin = String(originHeader).toLowerCase().trim();
        if (normOrigin !== `http://127.0.0.1:${PORT}` && normOrigin !== `http://localhost:${PORT}`) {
            sendJson(res, 403, { error: 'Forbidden: Cross-origin request' });
            return;
        }
    }

    if (req.method === 'POST') {
        const token = String(req.headers['x-ch-token'] || '');
        if (!token || token !== CH_TOKEN) {
            sendJson(res, 403, { error: 'Forbidden: Invalid or missing X-CH-Token' });
            return;
        }
    }

    let url;
    try {
        url = new URL(req.url, `http://127.0.0.1:${PORT}`);
    } catch (e) {
        sendJson(res, 400, { error: 'Invalid request URL' });
        return;
    }

    // API: GET /api/status (R2 Pre-launch permission & privilege verification)
    if (url.pathname === '/api/status') {
        if (req.method !== 'GET' && req.method !== 'HEAD') {
            sendJson(res, 405, { error: 'Method Not Allowed' });
            return;
        }
        sendJson(res, 200, {
            elevated: isElevatedCache,
            daemonRunning: daemonRunningCache,
            version: VERSION
        });
        return;
    }

    // API: POST /api/elevate (R2 One-click UAC Elevation)
    if (url.pathname === '/api/elevate' && req.method === 'POST') {
        let payload;
        try {
            payload = await readJsonBody(req);
        } catch (err) {
            sendJson(res, err.statusCode || 400, { error: err.message });
            return;
        }

        const isDryRun = Boolean(payload.dryRun);
        const workingDir = __dirname.replace(/'/g, "''");
        const nodePath = process.execPath.replace(/'/g, "''");
        const serverPath = path.join(__dirname, 'server.js').replace(/'/g, "''");
        const elevationCmd = `Start-Process -FilePath '${nodePath}' -ArgumentList '"${serverPath}"' -WorkingDirectory '${workingDir}' -WindowStyle Hidden -Verb RunAs`;

        const alreadyElevated = await checkIsElevatedAsync();
        if (alreadyElevated && !isDryRun) {
            sendJson(res, 200, {
                success: true,
                alreadyElevated: true,
                elevated: true,
                command: elevationCmd,
                message: 'Process is already running with administrative privileges.'
            });
            return;
        }

        if (!isDryRun) {
            try {
                const ps = spawn('powershell.exe', ['-NoProfile', '-Command', elevationCmd], {
                    detached: false,
                    windowsHide: false,
                    stdio: 'ignore'
                });
                ps.on('exit', code => {
                    // Release port 5252 immediately if UAC elevation succeeded; keep server alive if user cancelled UAC
                    if (code === 0) {
                        server.close(() => {
                            process.exit(0);
                        });
                        setTimeout(() => process.exit(0), 400).unref();
                    }
                });
            } catch (e) { }

            sendJson(res, 200, {
                success: true,
                command: elevationCmd,
                message: 'UAC elevation initiated'
            });
            return;
        }

        sendJson(res, 200, {
            success: true,
            command: elevationCmd,
            message: 'UAC elevation command verified (dryRun)'
        });
        return;
    }

    // API: GET /api/updates/check (R3 GitHub background release check)
    if (url.pathname === '/api/updates/check' && req.method === 'GET') {
        const preserveActiveUpdate = updateState.status === 'downloading' || updateState.status === 'completed';
        if (!preserveActiveUpdate) {
            updateState.status = 'idle';
            updateState.progress = 0;
            updateState.file = null;
            updateState.verified = false;
            updateState.expectedSha256 = null;
            updateState.checksumUrl = null;
        }

        const rawTarget = UPDATE_API_URL;
        let parsedTarget;
        try {
            if (!isAllowedUpdateUrl(rawTarget)) {
                throw new Error('Disallowed update API URL');
            }
            parsedTarget = new URL(rawTarget);
        } catch (err) {
            sendJson(res, 200, { updateAvailable: false, latestVersion: VERSION, error: err.message });
            return;
        }

        let responded = false;
        const finishCheck = payload => {
            if (responded) return;
            responded = true;
            sendJson(res, 200, payload);
        };

        const clientMod = parsedTarget.protocol === 'https:' ? https : http;
        const options = {
            hostname: parsedTarget.hostname,
            port: parsedTarget.port || (parsedTarget.protocol === 'https:' ? 443 : 80),
            path: parsedTarget.pathname + (parsedTarget.search || ''),
            method: 'GET',
            headers: {
                'User-Agent': `CoreHush-Updater/${VERSION}`,
                'Accept': 'application/vnd.github.v3+json'
            },
            timeout: 3500
        };

        const uReq = clientMod.request(options, uRes => {
            let uBody = '';
            uRes.on('data', c => { uBody += c; });
            uRes.on('end', () => {
                if (uRes.statusCode >= 400) {
                    finishCheck({ updateAvailable: false, latestVersion: VERSION, message: `Upstream HTTP ${uRes.statusCode}` });
                    return;
                }
                try {
                    const release = JSON.parse(uBody);
                    const tag = release.tag_name || release.name || '';
                    const match = tag.match(/v?(\d+\.\d+\.\d+)/);
                    if (!match) {
                        finishCheck({ updateAvailable: false, latestVersion: 'unknown', error: 'Non-SemVer tag' });
                        return;
                    }
                    const latestVer = match[1];
                    const isNewer = compareSemVer(latestVer, VERSION) > 0;
                    const assets = Array.isArray(release.assets) ? release.assets : [];
                    const setupAsset = assets.find(a => /CoreHush_Setup.*\.exe$/i.test(String((a && a.name) || '')));
                    const assetUrl = setupAsset ? (setupAsset.browser_download_url || setupAsset.url || '') : '';
                    const validAssetUrl = assetUrl && isAllowedUpdateUrl(assetUrl) ? assetUrl : '';
                    const directSha = setupAsset ? parseSha256Hex(setupAsset.digest) : null;
                    const shaAsset = assets.find(a => /\.sha256$/i.test(String((a && a.name) || '')));
                    const shaAssetUrl = shaAsset ? (shaAsset.browser_download_url || shaAsset.url || '') : '';
                    const validShaUrl = shaAssetUrl && isAllowedUpdateUrl(shaAssetUrl) ? shaAssetUrl : null;

                    updateState.latestVersion = latestVer;
                    if (updateState.status !== 'downloading' && updateState.status !== 'completed') {
                        updateState.downloadUrl = validAssetUrl || null;
                        updateState.expectedSha256 = directSha;
                        updateState.checksumUrl = validShaUrl;
                        updateState.verified = false;
                    }
                    updateState.releaseNotes = release.body || '';

                    finishCheck({
                        updateAvailable: isNewer,
                        latestVersion: latestVer,
                        downloadUrl: validAssetUrl,
                        releaseNotes: release.body || ''
                    });
                } catch (parseErr) {
                    finishCheck({ updateAvailable: false, latestVersion: VERSION });
                }
            });
        });

        uReq.on('timeout', () => {
            uReq.destroy();
            finishCheck({ updateAvailable: false, latestVersion: VERSION, error: 'Connection timeout' });
        });

        uReq.on('error', () => {
            finishCheck({ updateAvailable: false, latestVersion: VERSION, error: 'Network error' });
        });

        uReq.end();
        return;
    }

    // API: GET /api/updates/download & POST /api/updates/download (R3 Background Download)
    if (url.pathname === '/api/updates/download') {
        if (req.method === 'GET') {
            sendJson(res, 200, {
                status: updateState.status,
                progress: updateState.progress,
                file: updateState.file
            });
            return;
        }

        if (req.method === 'POST') {
            try {
                await readJsonBody(req);
            } catch (e) { }

            const downloadUrl = updateState.downloadUrl;
            const tempFile = path.join(os.tmpdir(), 'CoreHush_Setup_Latest.exe');
            updateState.file = tempFile;
            updateState.verified = false;
            updateState.status = 'downloading';
            updateState.progress = 0;

            const failDownload = () => {
                try { if (fs.existsSync(tempFile)) fs.unlinkSync(tempFile); } catch (_) { }
                updateState.verified = false;
                updateState.status = 'error';
            };

            if (!downloadUrl || !isAllowedUpdateUrl(downloadUrl) || (!updateState.expectedSha256 && !updateState.checksumUrl)) {
                failDownload();
                sendJson(res, 200, { status: updateState.status, progress: updateState.progress });
                return;
            }

            (async () => {
                try {
                    let expected = updateState.expectedSha256;
                    if (!expected && updateState.checksumUrl) {
                        const shaBody = await fetchTextWithRedirects(updateState.checksumUrl);
                        expected = parseSha256Hex(shaBody);
                    }
                    if (!expected) {
                        failDownload();
                        return;
                    }
                    await downloadWithRedirects(downloadUrl, tempFile);
                    const actual = await computeFileSha256(tempFile);
                    if (actual !== expected) {
                        failDownload();
                        return;
                    }
                    updateState.verified = true;
                    updateState.progress = 100;
                    updateState.status = 'completed';
                } catch (e) {
                    failDownload();
                }
            })();

            sendJson(res, 200, { status: updateState.status, progress: updateState.progress });
            return;
        }
    }

    // API: POST /api/updates/apply (R3 Apply update and restart)
    if (url.pathname === '/api/updates/apply' && req.method === 'POST') {
        let payload = {};
        try {
            payload = await readJsonBody(req);
        } catch (e) { }

        const isDryRun = Boolean(payload.dryRun) || url.searchParams.get('dryRun') === 'true';

        if (updateState.status !== 'completed' || !updateState.verified || !updateState.file || !fs.existsSync(updateState.file)) {
            sendJson(res, 400, { error: 'No verified update package staged for application' });
            return;
        }

        if (isDryRun) {
            sendJson(res, 200, { success: true, message: 'Update package verified and staged' });
            return;
        }

        sendJson(res, 200, { success: true, message: 'Applying update and restarting' });
        if (updateState.file && fs.existsSync(updateState.file)) {
            try {
                const child = spawn('cmd.exe', ['/c', 'start', '', updateState.file, '/SILENT'], {
                    detached: true,
                    stdio: 'ignore'
                });
                child.unref();
            } catch (e) { }
        }
        return;
    }

    // API: GET /api/system (instantaneous Node os memory telemetry, zero PowerShell spawn)
    if (url.pathname === '/api/system' && req.method === 'GET') {
        const totalBytes = os.totalmem();
        const freeBytes = os.freemem();
        const usedBytes = Math.max(0, totalBytes - freeBytes);
        const gbDiv = 1024 * 1024 * 1024;
        const totalGb = Math.round((totalBytes / gbDiv) * 10) / 10;
        const freeGb = Math.round((freeBytes / gbDiv) * 10) / 10;
        const usedGb = Math.round((usedBytes / gbDiv) * 10) / 10;
        const percentUsed = totalBytes > 0 ? Math.round((usedBytes / totalBytes) * 100) : 0;

        sendJson(res, 200, {
            totalGb,
            freeGb,
            usedGb,
            percentUsed,
            cpuPercent: sysCpuPercentCache,
            cpuCores: CPU_CORES,
            timestamp: Date.now()
        });
        return;
    }

    // API: GET /api/rules
    if (url.pathname === '/api/rules' && req.method === 'GET') {
        sendJson(res, 200, getRules());
        return;
    }

    // API: GET /api/processes
    if (url.pathname === '/api/processes' && req.method === 'GET') {
        try {
            const data = await getRawProcesses();
            const rules = getRules();
            const effSet = new Set((rules.efficiency || []).map(x => String(x).toLowerCase()));
            const normSet = new Set((rules.normal || []).map(x => String(x).toLowerCase()));
            const autoKillSet = new Set((rules.auto_kill_on_close || []).map(x => String(x).toLowerCase()));
            const banSet = new Set((rules.ban_from_background || []).map(x => String(x).toLowerCase()));
            const ramLimits = rules.ram_limits || {};
            const ramLimitEnforceMap = rules.ram_limit_enforce || {};
            const ramLimitEntries = Object.entries(ramLimits);

            const getProcPrivateMb = (p) => {
                const ws = Number(p.WS_MB !== undefined ? p.WS_MB : p.RAM_MB) || 0;
                const hasPriv = p.Priv_MB !== null && p.Priv_MB !== undefined && Number.isFinite(Number(p.Priv_MB));
                return {
                    ramMb: hasPriv ? Number(p.Priv_MB) : ws,
                    workingSetMb: ws,
                    ramApprox: !hasPriv
                };
            };

            const groupRamByBaseName = new Map();
            for (const p of data) {
                const bn = (p.ProcessName || 'Unknown').toLowerCase();
                const mem = getProcPrivateMb(p);
                groupRamByBaseName.set(bn, (groupRamByBaseName.get(bn) || 0) + mem.ramMb);
            }

            const groupRamByLimitKey = new Map();
            for (const [ruleKey] of ramLimitEntries) {
                const s = new Set([ruleKey]);
                let sum = 0;
                for (const p of data) {
                    const bn = (p.ProcessName || 'Unknown').toLowerCase();
                    if (bn !== 'svchost' && (ruleMatches(bn, s) || ruleMatches(p.ProcessName, s))) {
                        sum += getProcPrivateMb(p).ramMb;
                    }
                }
                groupRamByLimitKey.set(ruleKey, Math.round(sum * 10) / 10);
            }

            const procs = data.map(p => {
                const baseName = (p.ProcessName || 'Unknown').toLowerCase();
                const prioInfo = mapPriority(p.PriorityClass);
                const mem = getProcPrivateMb(p);
                const ramMb = mem.ramMb;
                const workingSetMb = mem.workingSetMb;
                const ramApprox = mem.ramApprox;
                const cpuSec = Math.round((p.CPU_Sec || 0) * 10) / 10;
                const cpuPercent = cpuPercentByPid.get(p.Id) || 0;
                const startTime = (typeof p.StartTimeMs === 'number' && Number.isFinite(p.StartTimeMs)) ? p.StartTimeMs : null;
                const hasWindow = Boolean(p.MainWindowHandle && p.MainWindowHandle !== 0);
                const windowTitle = typeof p.MainWindowTitle === 'string' ? p.MainWindowTitle.trim() : '';

                // Linked Windows Services
                const svcs = servicesByPid[p.Id] || [];
                const isService = svcs.length > 0;
                const serviceNames = svcs.map(s => s.displayName || s.name).join(', ');
                const isSvchost = baseName === 'svchost';
                const isSingleService = svcs.length === 1;
                const svcExtra = svcs.length > 1 ? ` (+${svcs.length - 1} more)` : '';

                let displayName = p.ProcessName ? `${p.ProcessName}.exe` : 'Unknown';
                if (isSvchost && svcs.length > 0) {
                    displayName = `${svcs[0].displayName || svcs[0].name}${svcExtra} (svchost.exe)`;
                } else if (svcs.length > 0) {
                    displayName = `${p.ProcessName}.exe — ${svcs[0].displayName || svcs[0].name}${svcExtra}`;
                }

                // Rule target for UI/API actions: avoid targeting bare "svchost" across all 39+ service hosts
                const ruleTarget = isSvchost ? (isSingleService ? (svcs[0].name || '').toLowerCase() : null) : baseName;

                // Normal rules take strict precedence over generic efficiency substrings
                const matchServicesForEco = !isSvchost || isSingleService;
                const svcMatchNorm = matchServicesForEco && svcs.some(s => ruleMatches(s.name, normSet) || ruleMatches(s.displayName, normSet));
                const svcMatchEff = matchServicesForEco && svcs.some(s => ruleMatches(s.name, effSet) || ruleMatches(s.displayName, effSet));

                const isPermanentNorm = (!isSvchost && (ruleMatches(baseName, normSet) || ruleMatches(p.ProcessName, normSet))) || svcMatchNorm;
                const isPermanentEff = !isPermanentNorm && ((!isSvchost && (ruleMatches(baseName, effSet) || ruleMatches(p.ProcessName, effSet))) || svcMatchEff);
                const isAutoKill = !isSvchost && (ruleMatches(baseName, autoKillSet) || ruleMatches(p.ProcessName, autoKillSet));
                const isBanned = !isSvchost && (ruleMatches(baseName, banSet) || ruleMatches(p.ProcessName, banSet));
                let ramLimitMb = 0;
                let ramLimitKey = null;
                let ramLimitGroupMb = 0;
                if (!isSvchost && ramLimitEntries.length > 0) {
                    const matchedLimit = ramLimitEntries.find(([ruleKey]) => {
                        const s = new Set([ruleKey]);
                        return ruleMatches(baseName, s) || ruleMatches(p.ProcessName, s);
                    });
                    if (matchedLimit) {
                        ramLimitKey = matchedLimit[0];
                        ramLimitMb = matchedLimit[1];
                        ramLimitGroupMb = groupRamByLimitKey.get(ramLimitKey) || ramMb;
                    }
                }
                const groupRamMb = Math.round((groupRamByBaseName.get(baseName) || ramMb) * 10) / 10;

                let resolvedMode = 'none';
                if (isPermanentEff) resolvedMode = 'efficiency';
                else if (isPermanentNorm) resolvedMode = 'normal';

                // Report actual OS EcoQoS state rather than assuming rule == active
                const ecoProbeVal = typeof p.EcoProbe === 'number' ? p.EcoProbe : (p.EcoQoS ? 1 : 0);
                const ecoQosActive = typeof p.EcoProbe === 'number'
                    ? ecoProbeVal === 1
                    : (typeof p.EcoQoS === 'boolean' ? p.EcoQoS : prioInfo.isEff);
                const ecoAccessDenied = ecoProbeVal === -1;
                const isEff = Boolean(ecoQosActive);

                let ecoStatus = isEff ? 'active' : 'none';
                let ecoReason = null;
                if (resolvedMode === 'efficiency' && !isEff) {
                    const applyStatus = ecoApplyStatusByTarget.get(ruleTarget || baseName);
                    if (ecoAccessDenied || (applyStatus && applyStatus.blocked)) {
                        ecoStatus = 'blocked';
                        ecoReason = (applyStatus && applyStatus.reason) || 'Blocked by Windows (access denied to protected or elevated process)';
                    } else if (!daemonRunningCache) {
                        ecoStatus = 'unavailable';
                        ecoReason = 'Watcher daemon is offline';
                    } else if (applyStatus && (Date.now() - applyStatus.timestamp) < 15000) {
                        ecoStatus = 'retrying';
                        ecoReason = applyStatus.reason || 'Applying Efficiency mode via watcher...';
                    } else {
                        ecoStatus = 'blocked';
                        ecoReason = 'Windows refused Efficiency mode or watcher could not apply it (check Administrator privileges)';
                    }
                }

                return {
                    pid: p.Id,
                    name: displayName,
                    rawName: p.ProcessName ? `${p.ProcessName}.exe` : 'Unknown',
                    baseName,
                    ruleTarget,
                    serviceDescription: serviceNames,
                    isService,
                    hasWindow,
                    windowTitle,
                    ramMb,
                    workingSetMb,
                    ramApprox,
                    startTime,
                    cpuSec,
                    cpuPercent,
                    priority: prioInfo.name,
                    isEfficiency: isEff,
                    ecoQosActive: isEff,
                    ecoStatus,
                    ecoReason,
                    permanentMode: resolvedMode,
                    isAutoKillOnClose: isAutoKill,
                    isBannedFromBackground: isBanned,
                    ramLimitMb,
                    ramLimitKey,
                    ramLimitGroupMb,
                    ramLimitEnforce: Boolean(ramLimitKey && ramLimitEnforceMap[ramLimitKey]),
                    groupRamMb
                };
            });

            sendJson(res, 200, procs);
        } catch (err) {
            sendJson(res, 500, { error: err.message });
        }
        return;
    }

    // API: POST /api/rules/toggle
    if (url.pathname === '/api/rules/toggle' && req.method === 'POST') {
        let payload;
        try {
            payload = await readJsonBody(req);
        } catch (err) {
            sendJson(res, err.statusCode || 400, { error: err.message });
            return;
        }

        const target = String(payload.target || payload.name || '').replace(/\.exe$/i, '').trim().toLowerCase();
        const targetMode = payload.type || payload.mode;

        if (!target || !targetMode) {
            sendJson(res, 400, { error: 'Target name and mode/type are required' });
            return;
        }

        if (!VALID_RULE_MODES.has(targetMode)) {
            sendJson(res, 400, { error: `Invalid rule mode: ${targetMode}` });
            return;
        }

        const isTargetProtected = isProtectedApp(target);
        if (isTargetProtected && (targetMode === 'auto_kill_on_close' || targetMode === 'ban_from_background')) {
            sendJson(res, 400, {
                error: `[Protected Application] Auto-kill and background quarantine are restricted for "${target}" to prevent workspace disruptions.`
            });
            return;
        }

        const rules = getRules();
        const isExplicit = typeof payload.enabled === 'boolean';
        let osApplied = null;

        if (targetMode === 'efficiency') {
            const currentlyInEff = rules.efficiency.some(x => {
                const lower = x.toLowerCase().trim();
                return lower === target || target.includes(lower) || lower.includes(target);
            });
            const shouldEnable = isExplicit ? payload.enabled : !currentlyInEff;

            if (shouldEnable) {
                rules.normal = stripMatching(rules.normal, target);
                if (!rules.efficiency.some(x => x.toLowerCase().trim() === target)) {
                    rules.efficiency.push(target);
                }
                osApplied = await applyEcoQoSToProcess(target, true);
            } else {
                rules.efficiency = stripMatching(rules.efficiency, target);
                if (!rules.normal.some(x => x.toLowerCase().trim() === target)) {
                    rules.normal.push(target);
                }
                osApplied = await applyEcoQoSToProcess(target, false);
            }
        } else if (targetMode === 'normal') {
            rules.efficiency = stripMatching(rules.efficiency, target);
            if (!rules.normal.some(x => x.toLowerCase().trim() === target)) {
                rules.normal.push(target);
            }
            osApplied = await applyEcoQoSToProcess(target, false);
        } else if (targetMode === 'auto_kill_on_close') {
            const currentlyInAutoKill = rules.auto_kill_on_close.some(x => {
                const lower = x.toLowerCase().trim();
                return lower === target || target.includes(lower) || lower.includes(target);
            });
            const shouldEnable = isExplicit ? payload.enabled : !currentlyInAutoKill;

            if (shouldEnable) {
                if (!rules.auto_kill_on_close.some(x => x.toLowerCase().trim() === target)) {
                    rules.auto_kill_on_close.push(target);
                }
            } else {
                rules.auto_kill_on_close = stripMatching(rules.auto_kill_on_close, target);
            }
        } else if (targetMode === 'ban_from_background') {
            const currentlyInBan = rules.ban_from_background.some(x => {
                const lower = x.toLowerCase().trim();
                return lower === target || target.includes(lower) || lower.includes(target);
            });
            const shouldEnable = isExplicit ? payload.enabled : !currentlyInBan;

            if (shouldEnable && isQuarantineBlockedBrowser(target)) {
                sendJson(res, 400, {
                    error: `Quarantine is disabled for browsers ("${target}"). Efficiency mode, Normal, and Auto-kill on close remain available.`
                });
                return;
            }

            if (shouldEnable) {
                if (!rules.ban_from_background.some(x => x.toLowerCase().trim() === target)) {
                    rules.ban_from_background.push(target);
                }
            } else {
                rules.ban_from_background = stripMatching(rules.ban_from_background, target);
            }
        }

        saveRules(rules);
        rawProcessCache.timestamp = 0;
        signalWatcher('RELOAD');

        sendJson(res, 200, { success: true, target, mode: targetMode, rules, osApplied });
        return;
    }

    // API: POST /api/rules/ram-limit
    if (url.pathname === '/api/rules/ram-limit' && req.method === 'POST') {
        let payload;
        try {
            payload = await readJsonBody(req);
        } catch (err) {
            sendJson(res, err.statusCode || 400, { error: err.message });
            return;
        }

        const rawTarget = payload.target || payload.name || '';
        const target = String(rawTarget).toLowerCase().replace(/\.exe$/i, '').trim();
        if (!target) {
            sendJson(res, 400, { error: 'Target process name is required' });
            return;
        }

        const rawLimit = payload.limitMb;
        const enforce = Boolean(payload.enforce);
        const rules = getRules();
        if (!rules.ram_limits || typeof rules.ram_limits !== 'object') rules.ram_limits = {};
        if (!rules.ram_limit_enforce || typeof rules.ram_limit_enforce !== 'object') rules.ram_limit_enforce = {};

        if (rawLimit === null || rawLimit === undefined || rawLimit === '' || Number(rawLimit) <= 0) {
            delete rules.ram_limits[target];
            delete rules.ram_limit_enforce[target];
        } else {
            const limitMb = Math.round(Number(rawLimit));
            if (!Number.isFinite(limitMb) || limitMb < 64) {
                sendJson(res, 400, { error: 'limitMb must be at least 64 MB (or 0 to clear)' });
                return;
            }
            rules.ram_limits[target] = limitMb;
            if (enforce) {
                rules.ram_limit_enforce[target] = true;
            } else {
                delete rules.ram_limit_enforce[target];
            }
        }

        saveRules(rules);
        rawProcessCache.timestamp = 0;
        signalWatcher('RELOAD');

        sendJson(res, 200, {
            success: true,
            target,
            limitMb: rules.ram_limits[target] || 0,
            enforce: Boolean(rules.ram_limit_enforce[target]),
            rules
        });
        return;
    }

    // API: POST /api/process/kill
    if (url.pathname === '/api/process/kill' && req.method === 'POST') {
        let payload;
        try {
            payload = await readJsonBody(req);
        } catch (err) {
            sendJson(res, err.statusCode || 400, { error: err.message });
            return;
        }

        const pid = Number(payload.pid);
        const name = String(payload.name || '').trim();
        const useName = Boolean(payload.closeAll && name);
        const validPid = Number.isInteger(pid) && pid > 0;

        if (!useName && !validPid) {
            sendJson(res, 400, { error: 'Valid PID or Name required' });
            return;
        }

        let killArgs;
        if (useName) {
            const exeName = extractExeNameForKill(name);
            if (!exeName) {
                sendJson(res, 400, { error: 'Invalid process name' });
                return;
            }
            if (isProtectedApp(exeName)) {
                sendJson(res, 400, { error: `[Protected Application] Cannot terminate protected process "${exeName}".` });
                return;
            }
            killArgs = ['/f', '/im', exeName];
        } else {
            let procs = rawProcessCache.data;
            if (!procs) {
                try {
                    procs = await getRawProcesses();
                } catch (e) {
                    procs = [];
                }
            }
            const procEntry = (procs || []).find(p => p && Number(p.Id) === pid);
            if (procEntry && isProtectedApp(procEntry.ProcessName)) {
                sendJson(res, 400, { error: `[Protected Application] Cannot terminate protected process "${procEntry.ProcessName}".` });
                return;
            }
            killArgs = ['/f', '/pid', String(pid)];
        }

        execFile('taskkill.exe', killArgs, { timeout: 5000 }, (err, stdout, stderr) => {
            rawProcessCache.timestamp = 0; // Invalidate process cache immediately
            const msg = (stdout || stderr || 'Command executed').trim();
            sendJson(res, 200, {
                success: !err || (stdout && stdout.includes('SUCCESS')),
                output: msg,
                message: msg
            });
        });
        return;
    }

    // Serve Static UI Assets (with path traversal protection)
    let reqPath = '/';
    try {
        reqPath = decodeURIComponent(url.pathname);
    } catch (e) {
        res.writeHead(400, { 'Content-Type': 'text/plain' });
        res.end('400 Bad Request');
        return;
    }
    const relPath = reqPath === '/' ? 'index.html' : reqPath.replace(/^\/+/, '');
    const filePath = path.resolve(PUBLIC_DIR, relPath);

    if (filePath !== PUBLIC_DIR && !filePath.startsWith(PUBLIC_DIR + path.sep)) {
        res.writeHead(403, { 'Content-Type': 'text/plain' });
        res.end('403 Forbidden');
        return;
    }

    const extname = String(path.extname(filePath)).toLowerCase();
    const contentType = mimeTypes[extname] || 'application/octet-stream';

    fs.readFile(filePath, (error, content) => {
        if (error) {
            if (error.code === 'ENOENT' || error.code === 'EISDIR') {
                res.writeHead(404, { 'Content-Type': 'text/plain' });
                res.end('404 Not Found');
            } else {
                res.writeHead(500, { 'Content-Type': 'text/plain' });
                res.end(`Server Error: ${error.code}`);
            }
        } else {
            res.writeHead(200, { 'Content-Type': contentType });
            if (relPath === 'index.html') {
                res.end(content.toString('utf8').replace('__CH_TOKEN__', CH_TOKEN));
            } else {
                res.end(content);
            }
        }
    });
});

let listenRetries = 0;
server.on('error', err => {
    if (err && err.code === 'EADDRINUSE' && listenRetries < 20) {
        listenRetries++;
        setTimeout(() => {
            server.listen(PORT, '127.0.0.1');
        }, 250);
        return;
    }
    console.error(`[CoreHush] Server listen error:`, err);
    process.exit(1);
});

server.listen(PORT, '127.0.0.1', () => {
    console.log(`[CoreHush] Server running on http://127.0.0.1:${PORT}`);
    // If server started elevated, ensure AutoEfficiencyWatcher is also running elevated
    if (isElevatedCache) {
        const watcherExe = path.join(__dirname, 'AutoEfficiencyWatcher.exe');
        if (fs.existsSync(watcherExe)) {
            execFile('taskkill.exe', ['/F', '/IM', 'AutoEfficiencyWatcher.exe'], { timeout: 3000 }, () => {
                try {
                    const w = spawn(watcherExe, ['--no-dashboard'], {
                        cwd: __dirname,
                        detached: true,
                        windowsHide: true,
                        stdio: 'ignore'
                    });
                    w.unref();
                } catch (e) { }
            });
        }
    }
});
