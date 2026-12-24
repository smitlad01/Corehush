'use strict';

const API_BASE = (window.location.protocol === 'file:') ? 'http://127.0.0.1:5252' : '';
const CH_TOKEN = (function () {
    const meta = typeof document.querySelector === 'function' ? document.querySelector('meta[name="ch-token"]') : null;
    const val = meta && meta.content ? meta.content : '';
    return val === '__CH_TOKEN__' ? '' : val;
})();

function apiFetch(pathOrUrl, options = {}) {
    const opts = { ...options };
    const headers = Object.assign({}, opts.headers || {});
    if ((opts.method || 'GET').toUpperCase() === 'POST' && CH_TOKEN) {
        headers['X-CH-Token'] = CH_TOKEN;
    }
    opts.headers = headers;
    const target = /^https?:\/\//i.test(pathOrUrl) ? pathOrUrl : (API_BASE + pathOrUrl);
    return fetch(target, opts);
}

let liveProcesses = [];
let systemRules = { efficiency: [], normal: [], auto_kill_on_close: [], ban_from_background: [], ram_limits: {} };
let activeScope = 'all';
let activeSortKey = 'ram_desc';
let inspectedProc = null;
let inspectedTargetKey = null;
const expandedGroups = new Set();
const rowElementMap = new Map();
let pendingConfirmAction = null;
let openMenuRowKey = null;

const CHEVRON_SVG = '<svg width="12" height="12" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><polyline points="9 18 15 12 9 6"></polyline></svg>';

let toastTimer = null;
function notify(msg) {
    const el = document.getElementById('toastAlert');
    if (!el) return;
    el.innerText = msg;
    el.style.display = 'block';
    if (toastTimer) clearTimeout(toastTimer);
    toastTimer = setTimeout(() => { el.style.display = 'none'; }, 2800);
}

function escapeHtml(str) {
    return String(str == null ? '' : str)
        .replace(/&/g, '&amp;')
        .replace(/</g, '&lt;')
        .replace(/>/g, '&gt;')
        .replace(/"/g, '&quot;')
        .replace(/'/g, '&#39;');
}

function normalizeRuleTarget(name) {
    return String(name || '').toLowerCase().replace(/\.exe$/i, '').trim();
}

function getGroupKeyForProcess(p) {
    if (!p) return '';
    const rawKey = normalizeRuleTarget(p.baseName || p.rawName || p.name || String(p.pid));
    return rawKey === 'svchost' ? `svchost_${p.pid}` : rawKey;
}

function formatMemoryValue(mb, approx = false) {
    const prefix = approx ? '~' : '';
    const val = Number(mb) || 0;
    if (val >= 1024) {
        return `${prefix}${(val / 1024).toFixed(2)} GB`;
    }
    return `${prefix}${val.toFixed(1)} MB`;
}

function formatLimitValue(limitMb) {
    const val = Number(limitMb) || 0;
    if (val <= 0) return '';
    if (val >= 1024 && val % 1024 === 0) return `${val / 1024} GB`;
    if (val >= 1024) return `${(val / 1024).toFixed(1)} GB`;
    return `${val} MB`;
}

function formatUptime(startTimeMs, nowMs = Date.now()) {
    if (typeof startTimeMs !== 'number' || !Number.isFinite(startTimeMs) || startTimeMs <= 0) return '-';
    const sec = Math.max(0, Math.floor((nowMs - startTimeMs) / 1000));
    if (sec < 60) return `${sec}s`;
    const min = Math.floor(sec / 60);
    if (min < 60) return `${min}m`;
    const hr = Math.floor(min / 60);
    const remMin = min % 60;
    if (hr < 24) return remMin > 0 ? `${hr}h ${remMin}m` : `${hr}h`;
    const days = Math.floor(hr / 24);
    const remHr = hr % 24;
    return remHr > 0 ? `${days}d ${remHr}h` : `${days}d`;
}

function getCpuValueClass(pct) {
    if (pct >= 45) return 'val-hot';
    if (pct >= 18) return 'val-warn';
    return '';
}

function getRamValueClass(mb, isOver) {
    if (isOver || mb >= 1500) return 'val-hot';
    if (mb >= 600) return 'val-warn';
    return '';
}

function getConfiguredRamLimit(targetKey, fallbackLimit = 0) {
    const norm = normalizeRuleTarget(targetKey);
    const limits = (systemRules && systemRules.ram_limits) || {};
    if (norm && typeof limits[norm] === 'number' && limits[norm] > 0) {
        return limits[norm];
    }
    return fallbackLimit > 0 ? fallbackLimit : 0;
}

function getConfiguredRamEnforce(targetKey, fallbackEnforce = false) {
    const norm = normalizeRuleTarget(targetKey);
    const enforceMap = (systemRules && systemRules.ram_limit_enforce) || {};
    if (norm && typeof enforceMap[norm] === 'boolean') {
        return enforceMap[norm];
    }
    return Boolean(fallbackEnforce);
}

function getGroupStats(targetKey) {
    const norm = normalizeRuleTarget(targetKey);
    if (!norm) return { count: 0, totalRamMb: 0, limitMb: 0 };
    const matches = (liveProcesses || []).filter(p => p && getGroupKeyForProcess(p) === norm);
    const totalRamMb = matches.reduce((s, c) => s + (c.ramMb || 0), 0);
    const procLimit = matches.reduce((m, c) => Math.max(m, c.ramLimitMb || 0), 0);
    const limitMb = getConfiguredRamLimit(norm, procLimit);
    return { count: matches.length, totalRamMb, limitMb };
}

function buildGroupSummary(key, children) {
    const totalRam = children.reduce((s, c) => s + (c.ramMb || 0), 0);
    const totalWorkingSet = children.reduce((s, c) => s + (c.workingSetMb !== undefined ? c.workingSetMb : (c.ramMb || 0)), 0);
    const anyApprox = children.some(c => Boolean(c.ramApprox));
    const totalCpuSec = children.reduce((s, c) => s + (c.cpuSec || 0), 0);
    const totalCpuPct = Math.min(100, children.reduce((s, c) => s + (c.cpuPercent || 0), 0));
    const validStartTimes = children.map(c => c.startTime).filter(t => typeof t === 'number' && Number.isFinite(t) && t > 0);
    const oldestStartTime = validStartTimes.length > 0 ? Math.min(...validStartTimes) : null;
    const anyEff = children.some(c => c.isEfficiency);
    const blockedChild = children.find(c => c.ecoStatus === 'blocked');
    const retryingChild = children.find(c => c.ecoStatus === 'retrying');
    const unavailChild = children.find(c => c.ecoStatus === 'unavailable');
    const anyAutoKill = children.some(c => c.isAutoKillOnClose);
    const anyBanned = children.some(c => c.isBannedFromBackground);
    const anySvc = children.some(c => c.isService);
    const lead = children[0];
    const titledChild = children.find(c => c.windowTitle);
    const groupLabel = key === 'svchost' ? 'Service Host (svchost.exe)' : (lead.rawName || lead.name);
    const ruleTarget = lead.ruleTarget !== undefined ? lead.ruleTarget : lead.baseName;
    const childLimit = children.reduce((m, c) => Math.max(m, c.ramLimitMb || 0), 0);
    const ramLimitMb = getConfiguredRamLimit(ruleTarget || key, childLimit);

    return {
        pid: lead.pid,
        name: groupLabel,
        rawName: lead.rawName,
        baseName: lead.baseName,
        ruleTarget,
        isGroup: true,
        groupKey: key,
        groupCount: children.length,
        serviceDescription: anySvc ? `${children.length} background services` : '',
        windowTitle: titledChild ? titledChild.windowTitle : '',
        isService: anySvc,
        ramMb: totalRam,
        workingSetMb: totalWorkingSet,
        ramApprox: anyApprox,
        startTime: oldestStartTime,
        ramLimitMb,
        ramLimitGroupMb: totalRam,
        ramLimitEnforce: getConfiguredRamEnforce(ruleTarget || key, children.some(c => c.ramLimitEnforce)),
        cpuSec: totalCpuSec,
        cpuPercent: totalCpuPct,
        priority: lead.priority,
        isEfficiency: anyEff,
        ecoStatus: anyEff ? 'active' : (blockedChild ? 'blocked' : (retryingChild ? 'retrying' : (unavailChild ? 'unavailable' : 'none'))),
        ecoReason: (blockedChild && blockedChild.ecoReason) || (retryingChild && retryingChild.ecoReason) || (unavailChild && unavailChild.ecoReason) || null,
        permanentMode: lead.permanentMode,
        isAutoKillOnClose: anyAutoKill,
        isBannedFromBackground: anyBanned,
        isRunning: true
    };
}

let lastSuggestedGroupsKey = '';
function updateAppGroupSuggestions() {
    const dl = document.getElementById('appGroupSuggestions');
    if (!dl) return;
    const groupRam = new Map();
    for (const p of (liveProcesses || [])) {
        if (!p) continue;
        const key = normalizeRuleTarget(p.ruleTarget !== undefined ? p.ruleTarget : p.baseName);
        if (!key || key === 'svchost') continue;
        groupRam.set(key, (groupRam.get(key) || 0) + (p.ramMb || 0));
    }
    const sorted = Array.from(groupRam.entries())
        .sort((a, b) => b[1] - a[1])
        .map(([name]) => name);
    const nextKey = sorted.join('|');
    if (nextKey === lastSuggestedGroupsKey) return;
    lastSuggestedGroupsKey = nextKey;
    dl.innerHTML = sorted.map(name => `<option value="${escapeHtml(name)}"></option>`).join('');
}

function setPollStatus(ok, detail = '') {
    const el = document.getElementById('updatedAt');
    const vault = typeof document.querySelector === 'function' ? document.querySelector('.table-vault') : null;
    if (vault && vault.classList) vault.classList.toggle('is-stale', !ok);
    if (!el) return;
    if (ok) {
        const now = new Date();
        const hh = String(now.getHours()).padStart(2, '0');
        const mm = String(now.getMinutes()).padStart(2, '0');
        const ss = String(now.getSeconds()).padStart(2, '0');
        el.innerText = `Updated ${hh}:${mm}:${ss}`;
        if (el.classList) el.classList.remove('is-error');
    } else {
        el.innerText = detail ? `Update failed (${detail})` : 'Update failed — retrying';
        if (el.classList) el.classList.add('is-error');
    }
}

async function fetchSystemMemory() {
    try {
        const res = await apiFetch('/api/system');
        if (res.ok) {
            const data = await res.json();
            const bar = document.getElementById('memBar');
            const txt = document.getElementById('memText');
            if (bar) bar.style.width = `${data.percentUsed}%`;
            if (txt) txt.innerText = `${data.usedGb} / ${data.totalGb} GB (${data.percentUsed}%)`;
            if (typeof data.cpuPercent === 'number') {
                const cpuEl = document.getElementById('sysCpuText');
                if (cpuEl) cpuEl.innerText = `${data.cpuPercent.toFixed(1)}%`;
            }
        }
    } catch (e) {
        console.warn('System telemetry poll failed:', e);
    }
}

async function refreshCoreData() {
    try {
        const [pRes, rRes] = await Promise.all([
            apiFetch('/api/processes'),
            apiFetch('/api/rules')
        ]);
        if (!pRes.ok || !rRes.ok) {
            throw new Error(`HTTP ${!pRes.ok ? pRes.status : rRes.status}`);
        }

        liveProcesses = await pRes.json();
        systemRules = await rRes.json();

        setPollStatus(true);
        updateAppGroupSuggestions();
        updateKPIs();
        renderLedger();
        if (inspectedProc) {
            if (inspectedProc.isGroup && inspectedProc.groupKey) {
                const groupChildren = (liveProcesses || []).filter(p => p && getGroupKeyForProcess(p) === inspectedProc.groupKey);
                if (groupChildren.length > 1) {
                    inspectProcess(buildGroupSummary(inspectedProc.groupKey, groupChildren), { fromRefresh: true });
                } else if (groupChildren.length === 1) {
                    inspectProcess(groupChildren[0], { fromRefresh: true });
                }
            } else {
                const refreshed = liveProcesses.find(p => p.pid === inspectedProc.pid);
                if (refreshed) inspectProcess(refreshed, { fromRefresh: true });
            }
        }
    } catch (err) {
        console.error('Core sync error:', err);
        setPollStatus(false, err && err.message ? err.message : '');
    }
}

function updateKPIs() {
    const effProcs = (liveProcesses || []).filter(p => p && p.isEfficiency).length;
    const servicesProcs = (liveProcesses || []).filter(p => p && p.isService).length;
    const uniqueAutoKill = new Set(((systemRules && systemRules.auto_kill_on_close) || []).map(r => normalizeRuleTarget(r)).filter(Boolean)).size;
    const uniqueBanned = new Set(((systemRules && systemRules.ban_from_background) || []).map(r => normalizeRuleTarget(r)).filter(Boolean)).size;

    const setBadge = (id, val) => {
        const el = document.getElementById(id);
        if (el) el.innerText = val;
    };

    const totalProcs = (liveProcesses || []).filter(Boolean).length;
    setBadge('cntAll', totalProcs);
    setBadge('cntEff', effProcs);
    setBadge('cntServices', servicesProcs);
    setBadge('cntAutoKill', `${uniqueAutoKill} rules`);
    setBadge('cntBanned', `${uniqueBanned} rules`);
}

function updateSortHeaders() {
    if (typeof document.querySelectorAll !== 'function') return;
    const map = {
        name_asc: ['name', 'ascending'],
        name_desc: ['name', 'descending'],
        cpu_pct_asc: ['cpu_pct', 'ascending'],
        cpu_pct_desc: ['cpu_pct', 'descending'],
        ram_asc: ['ram', 'ascending'],
        ram_desc: ['ram', 'descending'],
        uptime_asc: ['uptime', 'ascending'],
        uptime_desc: ['uptime', 'descending'],
        status_asc: ['status', 'ascending'],
        status_desc: ['status', 'descending']
    };
    const active = map[activeSortKey] || ['', 'none'];
    document.querySelectorAll('thead th[data-sort]').forEach(th => {
        const col = th.getAttribute('data-sort');
        th.setAttribute('aria-sort', col === active[0] ? active[1] : 'none');
    });
}

function selectFilter(scope) {
    activeScope = scope;
    if (typeof document.querySelectorAll === 'function') {
        document.querySelectorAll('.matrix-tab').forEach(t => {
            t.classList.toggle('active', t.getAttribute('data-filter') === scope);
        });
    }
    renderLedger();
}

function handleFilterChange() {
    renderLedger();
}

function handleSortChange() {
    const sel = document.getElementById('sortSelect');
    if (sel) activeSortKey = sel.value;
    updateSortHeaders();
    renderLedger();
}

function columnSort(key) {
    if (key === 'ram') activeSortKey = activeSortKey === 'ram_desc' ? 'ram_asc' : 'ram_desc';
    if (key === 'cpu_pct') activeSortKey = activeSortKey === 'cpu_pct_desc' ? 'cpu_pct_asc' : 'cpu_pct_desc';
    if (key === 'uptime') activeSortKey = activeSortKey === 'uptime_desc' ? 'uptime_asc' : 'uptime_desc';
    if (key === 'name') activeSortKey = activeSortKey === 'name_asc' ? 'name_desc' : 'name_asc';
    if (key === 'status') activeSortKey = activeSortKey === 'status_asc' ? 'status_desc' : 'status_asc';
    const sel = document.getElementById('sortSelect');
    if (sel) sel.value = activeSortKey;
    updateSortHeaders();
    renderLedger();
}

function sortDataSet(items) {
    return items.sort((a, b) => {
        if (activeSortKey === 'ram_desc') return (b.ramMb || 0) - (a.ramMb || 0);
        if (activeSortKey === 'ram_asc') return (a.ramMb || 0) - (b.ramMb || 0);
        if (activeSortKey === 'cpu_pct_desc') return (b.cpuPercent || 0) - (a.cpuPercent || 0);
        if (activeSortKey === 'cpu_pct_asc') return (a.cpuPercent || 0) - (b.cpuPercent || 0);
        if (activeSortKey === 'uptime_desc') {
            const sa = typeof a.startTime === 'number' ? a.startTime : Number.MAX_SAFE_INTEGER;
            const sb = typeof b.startTime === 'number' ? b.startTime : Number.MAX_SAFE_INTEGER;
            return sa - sb;
        }
        if (activeSortKey === 'uptime_asc') {
            const sa = typeof a.startTime === 'number' ? a.startTime : 0;
            const sb = typeof b.startTime === 'number' ? b.startTime : 0;
            return sb - sa;
        }
        if (activeSortKey === 'status_asc' || activeSortKey === 'status_desc') {
            const sa = a.isRunning === false ? 'Stopped' : (a.isEfficiency ? 'Efficiency mode' : 'Running');
            const sb = b.isRunning === false ? 'Stopped' : (b.isEfficiency ? 'Efficiency mode' : 'Running');
            return activeSortKey === 'status_asc' ? sa.localeCompare(sb) : sb.localeCompare(sa);
        }
        if (activeSortKey === 'cpu_desc') return (b.cpuSec || 0) - (a.cpuSec || 0);
        if (activeSortKey === 'cpu_asc') return (a.cpuSec || 0) - (b.cpuSec || 0);
        if (activeSortKey === 'consuming_desc') return ((b.ramMb || 0) + (b.cpuSec || 0) * 1.5) - ((a.ramMb || 0) + (a.cpuSec || 0) * 1.5);
        if (activeSortKey === 'name_asc') return (a.name || '').localeCompare(b.name || '');
        if (activeSortKey === 'name_desc') return (b.name || '').localeCompare(a.name || '');
        return 0;
    });
}

function buildPolicySummary(p, isRunning) {
    if (!isRunning) {
        const items = ['Stopped'];
        if (p.isAutoKillOnClose) items.push('Auto-kill on close');
        if (p.isBannedFromBackground) items.push('Quarantine');
        return { text: items.slice(0, 2).join(', ') + (items.length > 2 ? ` +${items.length - 2}` : ''), title: items.join(', '), isOver: false };
    }
    const items = [];
    let isOver = false;
    const limitUsageMb = p.isGroup ? (p.ramMb || 0) : (p.ramLimitGroupMb || p.ramMb || 0);
    if (p.ramLimitMb > 0 && limitUsageMb > p.ramLimitMb) {
        isOver = true;
        items.push(`Over limit: ${formatMemoryValue(limitUsageMb, p.ramApprox)} of ${formatLimitValue(p.ramLimitMb)}`);
    } else if (p.ramLimitMb > 0) {
        items.push(`RAM limit ${formatLimitValue(p.ramLimitMb)}${p.ramLimitEnforce ? ' (trim)' : ''}`);
    }
    if (p.permanentMode === 'efficiency') {
        if (!p.isEfficiency) {
            items.push(p.ecoStatus === 'retrying' ? 'Efficiency (applying)' : 'Blocked by Windows');
        } else {
            items.push('Efficiency mode');
        }
    }
    if (p.isAutoKillOnClose) items.push('Auto-kill');
    if (p.isBannedFromBackground) items.push('Quarantine');

    if (items.length === 0) return { text: '—', title: 'No active policy', isOver: false };
    const shown = items.slice(0, 2).join(', ') + (items.length > 2 ? ` +${items.length - 2}` : '');
    return { text: shown, title: items.join(', '), isOver };
}

function renderRowCellsHtml(p, options = {}) {
    const { isChild = false, groupKey = null, groupCount = 1, isExpanded = false, rowKey = '' } = options;
    const isRunning = p.isRunning !== false;
    const effectiveTarget = p.ruleTarget !== undefined ? p.ruleTarget : p.baseName;
    const isSharedSvchost = (p.baseName || '').toLowerCase() === 'svchost' && !effectiveTarget;

    const chevronHtml = (!isChild && groupCount > 1 && groupKey)
        ? `<button class="btn-chevron ${isExpanded ? 'is-expanded' : ''}" type="button" data-action="toggle-group" data-group="${escapeHtml(groupKey)}" aria-expanded="${isExpanded}" aria-label="${isExpanded ? 'Collapse' : 'Expand'} ${escapeHtml(p.name)} (${groupCount} instances)" title="${isExpanded ? 'Collapse' : 'Expand'} ${groupCount} instances">${CHEVRON_SVG}</button>`
        : '<span class="chevron-spacer"></span>';

    const countPill = (!isChild && groupCount > 1)
        ? `<span class="group-count-pill">${groupCount}</span>`
        : '';

    const svcNote = p.isService ? '<span class="svc-note">Service</span>' : '';
    const detailText = p.serviceDescription || p.windowTitle || (isChild ? `PID ${p.pid}` : '');
    const nameTitle = detailText ? `${p.name} — ${detailText}` : p.name;

    const cpuPct = p.cpuPercent || 0;
    const ramMb = p.ramMb || 0;
    const limitUsageMb = p.isGroup ? ramMb : (p.ramLimitGroupMb || ramMb);
    const isOverRamLimit = isRunning && p.ramLimitMb > 0 && limitUsageMb > p.ramLimitMb;
    const cpuClass = isRunning ? getCpuValueClass(cpuPct) : 'is-muted';
    const ramClass = isRunning ? getRamValueClass(ramMb, isOverRamLimit) : 'is-muted';

    const statusDisplay = isRunning ? (p.isEfficiency ? 'Efficiency mode' : 'Running') : 'Stopped';
    const statusClass = isRunning && p.isEfficiency ? 'status-text is-eco' : 'status-text';
    const cpuPctDisplay = isRunning ? `${cpuPct.toFixed(1)}%` : '-';
    const ramDisplay = isRunning ? formatMemoryValue(ramMb, p.ramApprox) : (p.ramLimitMb > 0 ? `≤ ${formatLimitValue(p.ramLimitMb)}` : '-');
    const ramTitle = isRunning
        ? `Private memory: ${formatMemoryValue(ramMb, p.ramApprox)}${p.workingSetMb !== undefined ? ` | Working set: ${formatMemoryValue(p.workingSetMb)}` : ''}${p.ramLimitMb > 0 ? ` | Limit: ${formatLimitValue(p.ramLimitMb)}` : ''}`
        : '';
    const uptimeDisplay = isRunning ? formatUptime(p.startTime) : '-';
    const policyInfo = buildPolicySummary(p, isRunning);

    let primaryAction = '';
    if (isSharedSvchost) {
        primaryAction = '<button class="btn-act" type="button" disabled title="Shared svchost.exe hosts multiple services">Shared host</button>';
    } else if (isRunning) {
        const effOn = p.permanentMode === 'efficiency';
        const btnLabel = effOn ? (p.isEfficiency ? 'Efficiency on' : (p.ecoStatus === 'retrying' ? 'Applying…' : 'Blocked')) : 'Efficiency mode';
        const btnClass = effOn ? (p.isEfficiency ? 'btn-act is-active' : 'btn-act is-blocked') : 'btn-act';
        const btnTitle = effOn && !p.isEfficiency ? (p.ecoReason || 'Blocked by Windows') : 'Toggle Efficiency mode';
        primaryAction = `<button class="${btnClass}" type="button" data-action="toggle-eco" data-target="${escapeHtml(effectiveTarget)}" data-enabled="${!effOn}" title="${escapeHtml(btnTitle)}">${btnLabel}</button>`;
    } else {
        const actionType = p.isBannedFromBackground ? 'ban_from_background' : 'auto_kill_on_close';
        const actionLabel = p.isBannedFromBackground ? 'Remove quarantine' : 'Remove auto-kill';
        primaryAction = `<button class="btn-act" type="button" data-action="toggle-policy" data-target="${escapeHtml(effectiveTarget)}" data-mode="${actionType}" data-enabled="false">${actionLabel}</button>`;
    }

    const overflowBtn = (!isSharedSvchost && isRunning)
        ? `<button class="btn-act btn-more" type="button" data-action="open-row-menu" data-row-key="${escapeHtml(rowKey)}" aria-haspopup="menu" aria-label="More actions for ${escapeHtml(p.name)}" title="More actions">…</button>`
        : '';

    return `
        <td>
            <div class="cell-entity ${isChild ? 'is-child' : ''}" title="${escapeHtml(nameTitle)}">
                ${chevronHtml}
                <span class="entity-name">${escapeHtml(p.name)}</span>
                ${countPill}
                ${svcNote}
            </div>
        </td>
        <td><span class="${statusClass}">${escapeHtml(statusDisplay)}</span></td>
        <td class="metric-cell ${cpuClass}">${cpuPctDisplay}</td>
        <td class="metric-cell ${ramClass}" title="${escapeHtml(ramTitle)}">${ramDisplay}</td>
        <td class="metric-cell ${isRunning ? '' : 'is-muted'}">${uptimeDisplay}</td>
        <td><span class="policy-text ${policyInfo.isOver ? 'is-over' : ''}" title="${escapeHtml(policyInfo.title)}">${escapeHtml(policyInfo.text)}</span></td>
        <td class="actions-col">
            <div class="action-cluster">
                ${primaryAction}
                ${overflowBtn}
            </div>
        </td>
    `;
}

// Keep a string-returning helper for tests or fallback
function renderProcessRow(p, options = {}) {
    const isRunning = p.isRunning !== false;
    const isSelected = inspectedProc && inspectedProc.pid === p.pid && isRunning;
    const rowClass = [options.isChild ? 'child-row' : '', isSelected ? 'selected-row' : ''].filter(Boolean).join(' ');
    return `<tr class="${rowClass}" data-pid="${p.pid}" tabindex="0">${renderRowCellsHtml(p, options)}</tr>`;
}

const rowDataByKey = new Map();

function renderLedger() {
    const filterEl = document.getElementById('filterInput');
    const query = (filterEl ? filterEl.value : '').trim().toLowerCase();
    const tbody = document.getElementById('ledgerBody');
    if (!tbody) return;

    let itemsToDisplay = [...(liveProcesses || [])];

    if (activeScope === 'autokill' || activeScope === 'banned') {
        const autoKillRules = ((systemRules && systemRules.auto_kill_on_close) || []).map(r => normalizeRuleTarget(r)).filter(Boolean);
        const banRules = ((systemRules && systemRules.ban_from_background) || []).map(r => normalizeRuleTarget(r)).filter(Boolean);
        const autoKillSet = new Set(autoKillRules);
        const banSet = new Set(banRules);
        const rules = activeScope === 'autokill' ? autoKillRules : banRules;
        const seen = new Set();
        for (const ruleNorm of rules) {
            if (!ruleNorm || seen.has(ruleNorm)) continue;
            seen.add(ruleNorm);
            const isRunning = (liveProcesses || []).some(p => {
                if (!p) return false;
                const b = normalizeRuleTarget(p.baseName);
                const r = normalizeRuleTarget(p.rawName);
                if (b === ruleNorm || r === ruleNorm) return true;
                if (b && b.length >= 4 && ruleNorm.length >= 4 && (b.includes(ruleNorm) || ruleNorm.includes(b))) return true;
                return false;
            });
            if (!isRunning) {
                itemsToDisplay.push({
                    pid: '-',
                    name: `${ruleNorm}.exe`,
                    rawName: `${ruleNorm}.exe`,
                    baseName: ruleNorm,
                    ruleTarget: ruleNorm,
                    serviceDescription: '',
                    isService: false,
                    hasWindow: false,
                    ramMb: 0,
                    workingSetMb: 0,
                    startTime: null,
                    cpuSec: 0,
                    cpuPercent: 0,
                    priority: '-',
                    isEfficiency: false,
                    permanentMode: 'none',
                    isAutoKillOnClose: autoKillSet.has(ruleNorm),
                    isBannedFromBackground: banSet.has(ruleNorm),
                    isRunning: false,
                    isSynthesized: true
                });
            }
        }
    }

    const filtered = itemsToDisplay.filter(p => {
        if (!p) return false;
        const match = (p.name && p.name.toLowerCase().includes(query)) ||
            (p.rawName && p.rawName.toLowerCase().includes(query)) ||
            (p.serviceDescription && p.serviceDescription.toLowerCase().includes(query)) ||
            (p.baseName && p.baseName.toLowerCase().includes(query)) ||
            (p.pid !== '-' && String(p.pid).includes(query));
        if (!match) return false;

        if (activeScope === 'efficiency') return p.isEfficiency;
        if (activeScope === 'services') return p.isService;
        if (activeScope === 'autokill') return p.isAutoKillOnClose;
        if (activeScope === 'banned') return p.isBannedFromBackground;
        return true;
    });

    if (filtered.length === 0) {
        rowElementMap.clear();
        rowDataByKey.clear();
        tbody.innerHTML = '<tr><td colspan="7" class="empty-placeholder">No matching system entities found.</td></tr>';
        return;
    }

    const groupMap = new Map();
    const stoppedRows = [];

    for (const p of filtered) {
        if (p.isRunning === false) {
            stoppedRows.push(p);
            continue;
        }
        const rawKey = normalizeRuleTarget(p.baseName || p.rawName || p.name || String(p.pid));
        const key = rawKey === 'svchost' ? `svchost_${p.pid}` : rawKey;
        if (!groupMap.has(key)) groupMap.set(key, []);
        groupMap.get(key).push(p);
    }

    const entries = [];
    for (const [key, children] of groupMap.entries()) {
        sortDataSet(children);
        if (children.length === 1) {
            entries.push({
                isGroup: false,
                groupKey: key,
                summary: children[0],
                children,
                ramMb: children[0].ramMb || 0,
                cpuPercent: children[0].cpuPercent || 0,
                startTime: children[0].startTime,
                isEfficiency: children[0].isEfficiency,
                name: children[0].name || '',
                pid: children[0].pid
            });
        } else {
            const summary = buildGroupSummary(key, children);
            entries.push({
                isGroup: true,
                groupKey: key,
                summary,
                children,
                ramMb: summary.ramMb,
                cpuPercent: summary.cpuPercent,
                startTime: summary.startTime,
                isEfficiency: summary.isEfficiency,
                name: summary.name,
                pid: summary.pid
            });
        }
    }

    for (const s of stoppedRows) {
        entries.push({
            isGroup: false,
            groupKey: null,
            summary: s,
            children: [s],
            ramMb: 0,
            cpuPercent: 0,
            startTime: null,
            isEfficiency: false,
            name: s.name || '',
            pid: '-'
        });
    }

    sortDataSet(entries);

    const flatRows = [];
    for (const entry of entries) {
        if (!entry.isGroup) {
            const p = entry.summary;
            const rowKey = p.isRunning === false ? `stopped:${p.baseName}` : `pid:${p.pid}`;
            flatRows.push({ rowKey, proc: p, options: { isChild: false, groupKey: entry.groupKey, groupCount: 1, rowKey } });
        } else {
            const isExpanded = expandedGroups.has(entry.groupKey);
            const gKey = `group:${entry.groupKey}`;
            flatRows.push({
                rowKey: gKey,
                proc: entry.summary,
                options: { isChild: false, groupKey: entry.groupKey, groupCount: entry.children.length, isExpanded, rowKey: gKey }
            });
            if (isExpanded) {
                for (const child of entry.children) {
                    const cKey = `pid:${child.pid}`;
                    flatRows.push({ rowKey: cKey, proc: child, options: { isChild: true, groupKey: entry.groupKey, groupCount: 1, rowKey: cKey } });
                }
            }
        }
    }

    // Keyed DOM reconciliation when full DOM APIs exist; fallback for minimal mock environments
    if (typeof document.createElement !== 'function' || typeof tbody.appendChild !== 'function') {
        tbody.innerHTML = flatRows.map(r => renderProcessRow(r.proc, r.options)).join('');
        return;
    }

    // Clear any non-row placeholder (e.g. initial "Loading processes...")
    if (tbody.firstElementChild && !tbody.firstElementChild.dataset.rowKey) {
        tbody.innerHTML = '';
    }

    const activeKeys = new Set();
    rowDataByKey.clear();

    for (let i = 0; i < flatRows.length; i++) {
        const { rowKey, proc, options } = flatRows[i];
        activeKeys.add(rowKey);
        rowDataByKey.set(rowKey, { proc, options });

        let tr = rowElementMap.get(rowKey);
        const isRunning = proc.isRunning !== false;
        const isSelected = Boolean(inspectedProc && isRunning && (
            (proc.isGroup && inspectedProc.isGroup && proc.groupKey === inspectedProc.groupKey) ||
            (!proc.isGroup && !inspectedProc.isGroup && proc.pid === inspectedProc.pid)
        ));
        const nextClass = [options.isChild ? 'child-row' : '', isSelected ? 'selected-row' : ''].filter(Boolean).join(' ');
        const nextHtml = renderRowCellsHtml(proc, options);

        if (!tr) {
            tr = document.createElement('tr');
            tr.dataset.rowKey = rowKey;
            tr.dataset.pid = String(proc.pid);
            tr.tabIndex = isRunning ? 0 : -1;
            tr.className = nextClass;
            tr.innerHTML = nextHtml;
            tr._lastHtml = nextHtml;
            rowElementMap.set(rowKey, tr);
        } else {
            if (tr.className !== nextClass) tr.className = nextClass;
            if (tr._lastHtml !== nextHtml) {
                tr.innerHTML = nextHtml;
                tr._lastHtml = nextHtml;
            }
        }

        const currentAtIdx = tbody.children[i];
        if (currentAtIdx !== tr) {
            tbody.insertBefore(tr, currentAtIdx || null);
        }
    }

    for (const [key, tr] of rowElementMap.entries()) {
        if (!activeKeys.has(key)) {
            if (tr.parentNode === tbody) tbody.removeChild(tr);
            rowElementMap.delete(key);
        }
    }
}

function inspectProcessByPid(pid) {
    const proc = liveProcesses.find(p => p.pid === pid);
    if (proc) inspectProcess(proc);
}

const PROTECTED_CORE = [
    'explorer', 'taskmgr', 'msmpeng', 'securityhealthservice',
    'csrss', 'lsass', 'winlogon', 'wininit',
    'smss', 'services', 'svchost', 'dwm'
];

const QUARANTINE_BLOCKED_BROWSERS = [
    'chrome', 'brave', 'msedge', 'firefox', 'opera', 'vivaldi',
    'chromium', 'arc', 'zen', 'waterfox', 'librewolf'
];

function isQuarantineBlockedBrowser(name) {
    const clean = normalizeRuleTarget(name);
    if (!clean) return false;
    return QUARANTINE_BLOCKED_BROWSERS.includes(clean);
}

function isProtectedApp(name) {
    if (!name) return false;
    const lower = normalizeRuleTarget(name);
    if (!lower) return false;
    return PROTECTED_CORE.some(p => lower === p || (p.length >= 4 && lower.includes(p)));
}

function syncRamInputConstraints(inputEl, unitEl) {
    if (!inputEl || !unitEl) return;
    if (unitEl.value === 'GB') {
        inputEl.min = '0.0625';
        inputEl.step = '0.25';
        inputEl.placeholder = '2';
    } else {
        inputEl.min = '64';
        inputEl.step = '64';
        inputEl.placeholder = '2048';
    }
}

function openRamLimitForTarget(groupKey, pid, isGroup) {
    if (isGroup && groupKey) {
        const groupChildren = (liveProcesses || []).filter(p => p && getGroupKeyForProcess(p) === groupKey);
        if (groupChildren.length > 0) {
            const targetProc = groupChildren.length > 1 ? buildGroupSummary(groupKey, groupChildren) : groupChildren[0];
            inspectProcess(targetProc);
        }
    } else {
        inspectProcessByPid(pid);
    }
    const ramLimitEl = document.getElementById('inspRamLimit');
    if (ramLimitEl) {
        ramLimitEl.focus();
        ramLimitEl.select();
    }
}

function inspectProcess(p, options = {}) {
    const { fromRefresh = false } = options;
    const nextKey = p.isGroup ? `group:${p.groupKey}` : `pid:${p.pid}`;
    const isSameTarget = fromRefresh && inspectedTargetKey === nextKey;
    inspectedTargetKey = nextKey;
    inspectedProc = p;

    const split = document.getElementById('ledgerSplit');
    if (split && split.classList) split.classList.add('has-inspector');
    const pane = document.getElementById('inspectorPane');
    if (pane) pane.style.display = 'flex';

    const isProtected = isProtectedApp(p.baseName);
    const targetName = normalizeRuleTarget(p.ruleTarget !== undefined ? p.ruleTarget : p.baseName);
    const groupStats = getGroupStats(p.groupKey || targetName);
    const effectiveLimit = getConfiguredRamLimit(targetName, p.ramLimitMb || groupStats.limitMb);

    const inspNameEl = document.getElementById('inspName');
    if (inspNameEl) {
        inspNameEl.innerHTML = `${escapeHtml(p.name)}${p.isGroup && p.groupCount > 1 ? ` <span class="group-count-pill">${p.groupCount} procs</span>` : ''}${isProtected ? ' <span class="group-count-pill">Protected</span>' : ''}`;
    }
    const inspPidEl = document.getElementById('inspPid');
    if (inspPidEl) inspPidEl.innerText = (p.isGroup && p.groupCount > 1) ? `${p.pid} (+${p.groupCount - 1})` : String(p.pid);

    const ramMb = p.ramMb || 0;
    const wsMb = p.workingSetMb !== undefined ? p.workingSetMb : ramMb;
    const approxTag = p.ramApprox ? ' (approx)' : '';
    const inspRamEl = document.getElementById('inspRam');
    if (inspRamEl) {
        if (p.isGroup && groupStats.count > 1) {
            const overPart = (effectiveLimit > 0 && groupStats.totalRamMb > effectiveLimit) ? ' (Over limit)' : '';
            const limitPart = effectiveLimit > 0 ? ` / ${formatLimitValue(effectiveLimit)}${overPart}` : '';
            inspRamEl.innerText = `${formatMemoryValue(groupStats.totalRamMb, p.ramApprox)} (${groupStats.count} procs)${limitPart}${approxTag}`;
        } else if (groupStats.count > 1) {
            inspRamEl.innerText = `${formatMemoryValue(ramMb, p.ramApprox)} (PID) · Group ${formatMemoryValue(groupStats.totalRamMb, p.ramApprox)}${approxTag}`;
        } else {
            inspRamEl.innerText = `${formatMemoryValue(ramMb, p.ramApprox)}${approxTag}`;
        }
    }

    const wsEl = document.getElementById('inspWorkingSet');
    if (wsEl) wsEl.innerText = formatMemoryValue(wsMb);

    const cpuEl = document.getElementById('inspCpu');
    if (cpuEl) cpuEl.innerText = `${(p.cpuPercent || 0).toFixed(1)}% · CPU time ${(p.cpuSec || 0).toFixed(1)}s`;

    const upEl = document.getElementById('inspUptime');
    if (upEl) upEl.innerText = formatUptime(p.startTime);

    const prioEl = document.getElementById('inspPrio');
    if (prioEl) prioEl.innerText = `${p.priority || 'Normal'}${p.permanentMode === 'normal' && p.priority === 'Idle' ? ' (self-throttled)' : ''}`;

    const ecoRow = document.getElementById('inspEcoRow');
    const ecoReasonEl = document.getElementById('inspEcoReason');
    if (ecoRow && ecoReasonEl) {
        if (p.permanentMode === 'efficiency' && !p.isEfficiency && p.ecoReason) {
            ecoRow.style.display = 'flex';
            ecoReasonEl.innerText = p.ecoReason;
        } else {
            ecoRow.style.display = 'none';
        }
    }

    const svcRow = document.getElementById('inspServiceRow');
    const svcEl = document.getElementById('inspService');
    if (svcRow && svcEl) {
        if (p.isService && p.serviceDescription) {
            svcRow.style.display = 'flex';
            svcEl.innerText = p.serviceDescription;
        } else {
            svcRow.style.display = 'none';
        }
    }

    syncSwitchState('swEff', p.permanentMode === 'efficiency');
    syncSwitchState('swAutoKill', p.isAutoKillOnClose);
    syncSwitchState('swBanned', p.isBannedFromBackground);
    const swBanEl = document.getElementById('swBanned');
    if (swBanEl) {
        const blockBan = isProtected || (isQuarantineBlockedBrowser(targetName) && !p.isBannedFromBackground);
        swBanEl.disabled = blockBan;
    }

    const ramLimitEl = document.getElementById('inspRamLimit');
    const ramUnitEl = document.getElementById('inspRamUnit');
    const ramEnforceEl = document.getElementById('inspRamEnforce');
    const effectiveEnforce = getConfiguredRamEnforce(targetName, p.ramLimitEnforce);
    if (ramLimitEl) {
        const isInputFocused = document.activeElement === ramLimitEl;
        const isInputDirty = ramLimitEl.dataset.dirty === '1';
        if (!isSameTarget) {
            ramLimitEl.dataset.dirty = '0';
            if (ramEnforceEl) ramEnforceEl.checked = effectiveEnforce;
            if (effectiveLimit > 0 && ramUnitEl && effectiveLimit >= 1024 && effectiveLimit % 1024 === 0) {
                ramUnitEl.value = 'GB';
                ramLimitEl.value = String(effectiveLimit / 1024);
            } else {
                if (ramUnitEl) ramUnitEl.value = 'MB';
                ramLimitEl.value = effectiveLimit > 0 ? String(effectiveLimit) : '';
            }
            syncRamInputConstraints(ramLimitEl, ramUnitEl);
        } else if (!isInputFocused && !isInputDirty) {
            if (ramEnforceEl) ramEnforceEl.checked = effectiveEnforce;
            if (effectiveLimit > 0 && ramUnitEl && ramUnitEl.value === 'GB') {
                ramLimitEl.value = String(Math.round((effectiveLimit / 1024) * 100) / 100);
            } else {
                ramLimitEl.value = effectiveLimit > 0 ? String(effectiveLimit) : '';
            }
        }
    }

    const hintEl = document.getElementById('inspRamLimitHint');
    if (hintEl) {
        if (targetName) {
            const limitText = effectiveLimit > 0 ? ` · Limit: ${formatLimitValue(effectiveLimit)}` : '';
            hintEl.innerText = `Group private memory for ${targetName}: ${formatMemoryValue(groupStats.totalRamMb, p.ramApprox)}${limitText}`;
        } else {
            hintEl.innerText = 'Advisory alert when group private memory exceeds limit';
        }
    }

    const swAuto = document.getElementById('swAutoKill');
    const swBan = document.getElementById('swBanned');
    const autoKillCard = swAuto && typeof swAuto.closest === 'function' ? swAuto.closest('.toggle-switch-card') : null;
    const banCard = swBan && typeof swBan.closest === 'function' ? swBan.closest('.toggle-switch-card') : null;
    if (autoKillCard) autoKillCard.style.opacity = isProtected ? '0.5' : '1';
    if (banCard) banCard.style.opacity = isProtected ? '0.5' : '1';

    if (!fromRefresh) renderLedger();
}

function closeInspector() {
    inspectedProc = null;
    inspectedTargetKey = null;
    const ramLimitEl = document.getElementById('inspRamLimit');
    if (ramLimitEl) ramLimitEl.dataset.dirty = '0';
    const split = document.getElementById('ledgerSplit');
    if (split && split.classList) split.classList.remove('has-inspector');
    const pane = document.getElementById('inspectorPane');
    if (pane) pane.style.display = 'none';
    renderLedger();
}

function syncSwitchState(switchId, isOn) {
    const el = document.getElementById(switchId);
    if (!el) return;
    if (el.classList) el.classList.toggle('is-on', !!isOn);
    const card = typeof el.closest === 'function' ? el.closest('[role="switch"]') : null;
    if (card && typeof card.setAttribute === 'function') card.setAttribute('aria-checked', isOn ? 'true' : 'false');
}

async function toggleInspectorPolicy(mode) {
    if (!inspectedProc) return;
    const targetName = inspectedProc.ruleTarget !== undefined ? inspectedProc.ruleTarget : inspectedProc.baseName;
    if (!targetName) {
        notify('Shared svchost.exe hosts multiple services; individual rules are unavailable.');
        return;
    }
    const willEnable = mode === 'efficiency'
        ? inspectedProc.permanentMode !== 'efficiency'
        : (mode === 'auto_kill_on_close' ? !inspectedProc.isAutoKillOnClose : !inspectedProc.isBannedFromBackground);

    await executePolicyToggle(targetName, mode, willEnable);
}

const ACTION_LABELS = {
    efficiency: 'Efficiency mode',
    auto_kill_on_close: 'Auto-kill on close',
    ban_from_background: 'Quarantine'
};

async function executePolicyToggle(name, mode, explicitEnabled) {
    if (isProtectedApp(name) && (mode === 'auto_kill_on_close' || mode === 'ban_from_background')) {
        notify(`${name} is a protected system app. Termination rules are disabled.`);
        return;
    }
    if (mode === 'ban_from_background' && explicitEnabled !== false && isQuarantineBlockedBrowser(name)) {
        notify(`Quarantine is disabled for browsers (${name}). Efficiency mode, Normal, and Auto-kill on close remain available.`);
        return;
    }

    const payload = { name, target: name, mode, type: mode };
    if (typeof explicitEnabled === 'boolean') payload.enabled = explicitEnabled;
    const willEnable = payload.enabled !== undefined ? payload.enabled : true;

    try {
        const res = await apiFetch('/api/rules/toggle', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify(payload)
        });
        const data = await res.json();
        if (!res.ok) {
            notify(data.error || `Could not update ${ACTION_LABELS[mode] || mode} for ${name}.`);
            await refreshCoreData();
            return;
        }
        const label = ACTION_LABELS[mode] || mode;
        if (data.osApplied && data.osApplied.matched > 0 && data.osApplied.applied === 0) {
            notify(`${name}: ${label} saved, but ${data.osApplied.reason || 'Windows denied access (check Administrator privileges)'}`);
        } else {
            notify(`${name}: ${label} ${willEnable ? 'enabled' : 'disabled'}`);
        }
        await refreshCoreData();
    } catch (err) {
        notify(`Could not update ${name}: ${err.message}`);
        await refreshCoreData();
    }
}

async function saveRamLimit(target, limitMb, enforce = false) {
    const cleanTarget = normalizeRuleTarget(target);
    if (!cleanTarget) return false;
    try {
        const res = await apiFetch('/api/rules/ram-limit', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ target: cleanTarget, limitMb, enforce: Boolean(enforce) })
        });
        const data = await res.json();
        if (!res.ok) throw new Error(data.error || 'Failed to update RAM limit');
        systemRules = data.rules || systemRules;
        notify(data.limitMb > 0
            ? `${cleanTarget}: RAM limit set to ${formatLimitValue(data.limitMb)}${data.enforce ? ' (trim enabled)' : ' (advisory)'}`
            : `${cleanTarget}: RAM limit cleared`);
        await refreshCoreData();
        return true;
    } catch (err) {
        notify(`Could not save RAM limit: ${err.message}`);
        return false;
    }
}

async function setInspectorRamLimit(overrideLimit) {
    if (!inspectedProc) return;
    const targetName = inspectedProc.ruleTarget !== undefined ? inspectedProc.ruleTarget : inspectedProc.baseName;
    if (!targetName) {
        notify('Shared svchost.exe hosts multiple services; individual RAM limits are unavailable.');
        return;
    }
    const limitInput = document.getElementById('inspRamLimit');
    const unitSelect = document.getElementById('inspRamUnit');
    const enforceEl = document.getElementById('inspRamEnforce');
    const unit = unitSelect ? unitSelect.value : 'MB';
    const enforce = enforceEl ? Boolean(enforceEl.checked) : false;

    let limitMb;
    if (overrideLimit !== undefined) {
        limitMb = overrideLimit;
    } else {
        const rawVal = Number(limitInput ? limitInput.value : 0);
        limitMb = unit === 'GB' ? Math.round(rawVal * 1024) : Math.round(rawVal);
        if (!Number.isFinite(limitMb) || limitMb < 64) {
            notify('RAM limit must be at least 64 MB.');
            return;
        }
    }

    if (limitInput) {
        limitInput.dataset.dirty = '0';
        if (limitMb <= 0) {
            limitInput.value = '';
            if (enforceEl) enforceEl.checked = false;
        }
    }
    await saveRamLimit(targetName, limitMb, enforce);
}

function requestKillConfirmation(pid, name, closeAll) {
    const modal = document.getElementById('confirmModal');
    const titleEl = document.getElementById('confirmTitle');
    const msgEl = document.getElementById('confirmMessage');
    const proceedBtn = document.getElementById('confirmProceedBtn');

    const actionName = closeAll ? 'End process tree' : 'End task';
    pendingConfirmAction = { pid, name, closeAll };

    if (!modal || !modal.classList) {
        executeKill(pid, name, closeAll);
        return;
    }
    if (titleEl) titleEl.innerText = actionName;
    if (msgEl) {
        msgEl.innerText = closeAll
            ? `End all running ${name} processes? Unsaved work in those processes will be lost.`
            : `End ${name} (PID ${pid})? Unsaved work in this process will be lost.`;
    }
    if (proceedBtn) proceedBtn.innerText = actionName;
    modal.classList.add('is-open');
    if (proceedBtn) proceedBtn.focus();
}

function closeConfirmModal() {
    pendingConfirmAction = null;
    const modal = document.getElementById('confirmModal');
    if (modal && modal.classList) modal.classList.remove('is-open');
}

async function executeKill(pid, name, closeAll) {
    const descriptor = closeAll ? `${name} process tree` : `${name} (PID ${pid})`;
    try {
        const res = await apiFetch('/api/process/kill', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ pid, name, closeAll })
        });
        const data = await res.json();
        if (!res.ok || !data.success) {
            notify(data.error || data.output || `Could not end ${descriptor}.`);
        } else {
            notify(`Ended ${descriptor}`);
        }
        if (inspectedProc && inspectedProc.pid === pid) closeInspector();
        setTimeout(refreshCoreData, 700);
    } catch (err) {
        notify(`Could not end ${descriptor}: ${err.message}`);
    }
}

/* Add Rule Modal */
function openAddRuleModal(prefillTarget = '', prefillType = 'efficiency') {
    const modal = document.getElementById('addRuleModal');
    const typeSel = document.getElementById('ruleTypeSelect');
    const targetInput = document.getElementById('newRuleTarget');
    const enforceEl = document.getElementById('newRuleRamEnforce');
    const errEl = document.getElementById('addRuleError');
    if (!modal) return;
    if (typeSel) typeSel.value = prefillType;
    if (targetInput) targetInput.value = prefillTarget;
    if (enforceEl) enforceEl.checked = false;
    if (errEl) errEl.innerText = '';
    syncAddRuleModalFields();
    modal.classList.add('is-open');
    if (targetInput && !prefillTarget) targetInput.focus();
    else if (typeSel) typeSel.focus();
}

function closeAddRuleModal() {
    const modal = document.getElementById('addRuleModal');
    if (modal && modal.classList) modal.classList.remove('is-open');
}

function syncAddRuleModalFields() {
    const typeSel = document.getElementById('ruleTypeSelect');
    const valGroup = document.getElementById('ruleValueGroup');
    const targetInput = document.getElementById('newRuleTarget');
    const usageEl = document.getElementById('ruleCurrentUsage');
    const isRam = typeSel && typeSel.value === 'ram_limit';
    if (valGroup) valGroup.style.display = isRam ? 'flex' : 'none';
    syncRamInputConstraints(document.getElementById('newRuleRamLimit'), document.getElementById('newRuleRamUnit'));
    if (usageEl && targetInput) {
        const key = normalizeRuleTarget(targetInput.value);
        if (key) {
            const stats = getGroupStats(key);
            usageEl.innerText = stats.count > 0
                ? `Current private memory: ${formatMemoryValue(stats.totalRamMb)} across ${stats.count} process${stats.count === 1 ? '' : 'es'}`
                : 'No matching processes currently running';
        } else {
            usageEl.innerText = '';
        }
    }
}

async function submitAddRuleModal() {
    const typeSel = document.getElementById('ruleTypeSelect');
    const targetInput = document.getElementById('newRuleTarget');
    const limitInput = document.getElementById('newRuleRamLimit');
    const unitSel = document.getElementById('newRuleRamUnit');
    const errEl = document.getElementById('addRuleError');

    const mode = typeSel ? typeSel.value : 'efficiency';
    const target = normalizeRuleTarget(targetInput ? targetInput.value : '');
    if (!target) {
        if (errEl) errEl.innerText = 'Enter a process or app group name (e.g. chrome).';
        return;
    }

    if (mode === 'ram_limit') {
        const raw = Number(limitInput ? limitInput.value : 0);
        const unit = unitSel ? unitSel.value : 'MB';
        const enforceEl = document.getElementById('newRuleRamEnforce');
        const enforce = enforceEl ? Boolean(enforceEl.checked) : false;
        const mb = unit === 'GB' ? Math.round(raw * 1024) : Math.round(raw);
        if (!Number.isFinite(mb) || mb < 64) {
            if (errEl) errEl.innerText = 'Enter a valid RAM limit of at least 64 MB.';
            return;
        }
        const ok = await saveRamLimit(target, mb, enforce);
        if (ok) closeAddRuleModal();
        return;
    }

    if (isProtectedApp(target) && (mode === 'auto_kill_on_close' || mode === 'ban_from_background')) {
        if (errEl) errEl.innerText = `${target} is protected and cannot use Auto-kill or Quarantine.`;
        return;
    }
    if (mode === 'ban_from_background' && isQuarantineBlockedBrowser(target)) {
        if (errEl) errEl.innerText = `Quarantine is disabled for browsers (${target}).`;
        return;
    }

    await executePolicyToggle(target, mode, true);
    closeAddRuleModal();
}

/* Row Overflow Menu */
function closeRowMenu() {
    const menu = document.getElementById('rowMenu');
    if (menu && menu.classList) menu.classList.remove('is-open');
    openMenuRowKey = null;
}

function openRowMenu(rowKey, anchorBtn) {
    const entry = rowDataByKey.get(rowKey);
    const menu = document.getElementById('rowMenu');
    if (!entry || !menu) return;

    if (openMenuRowKey === rowKey && menu.classList.contains('is-open')) {
        closeRowMenu();
        return;
    }
    openMenuRowKey = rowKey;
    const { proc, options } = entry;
    const effectiveTarget = proc.ruleTarget !== undefined ? proc.ruleTarget : proc.baseName;
    const isProtected = isProtectedApp(effectiveTarget);
    const canQuarantine = !isProtected && (!isQuarantineBlockedBrowser(effectiveTarget) || proc.isBannedFromBackground);
    const isGroupParent = !options.isChild && options.groupCount > 1;

    menu.innerHTML = `
        <button class="row-menu-item" type="button" role="menuitem" data-action="menu-inspect" data-row-key="${escapeHtml(rowKey)}">Inspect details</button>
        <button class="row-menu-item" type="button" role="menuitem" data-action="menu-ram-limit" data-row-key="${escapeHtml(rowKey)}">${proc.ramLimitMb > 0 ? `RAM limit (${formatLimitValue(proc.ramLimitMb)})` : 'Set RAM limit'}</button>
        ${!proc.isService ? `
            <button class="row-menu-item" type="button" role="menuitem" ${isProtected ? 'disabled' : ''} data-action="menu-policy" data-target="${escapeHtml(effectiveTarget)}" data-mode="auto_kill_on_close" data-enabled="${!proc.isAutoKillOnClose}">
                <span>Auto-kill on close</span>
                <span>${proc.isAutoKillOnClose ? 'On' : 'Off'}</span>
            </button>
            <button class="row-menu-item" type="button" role="menuitem" ${!canQuarantine ? 'disabled' : ''} data-action="menu-policy" data-target="${escapeHtml(effectiveTarget)}" data-mode="ban_from_background" data-enabled="${!proc.isBannedFromBackground}">
                <span>Quarantine</span>
                <span>${proc.isBannedFromBackground ? 'On' : 'Off'}</span>
            </button>
        ` : ''}
        <div class="row-menu-sep"></div>
        <button class="row-menu-item is-danger" type="button" role="menuitem" data-action="menu-kill" data-pid="${proc.pid}" data-name="${escapeHtml(proc.name)}" data-tree="false">End task</button>
        ${isGroupParent ? `<button class="row-menu-item is-danger" type="button" role="menuitem" data-action="menu-kill" data-pid="${proc.pid}" data-name="${escapeHtml(proc.name)}" data-tree="true">End process tree (${options.groupCount})</button>` : ''}
    `;

    const rect = anchorBtn.getBoundingClientRect();
    menu.classList.add('is-open');
    const menuWidth = menu.offsetWidth || 200;
    const menuHeight = menu.offsetHeight || 180;
    const left = Math.max(8, Math.min(window.innerWidth - menuWidth - 8, rect.right - menuWidth));
    const top = (rect.bottom + menuHeight + 8 > window.innerHeight)
        ? Math.max(8, rect.top - menuHeight - 4)
        : rect.bottom + 4;
    menu.style.left = `${left}px`;
    menu.style.top = `${top}px`;
}

/* Gateway, Elevation, Updates */
async function checkGatewayConnection() {
    if (window.location.protocol === 'file:') {
        try {
            const res = await apiFetch('http://127.0.0.1:5252/api/status');
            if (res.ok) {
                window.location.replace('http://127.0.0.1:5252');
            }
        } catch (e) {
            const banner = document.getElementById('offlineGatewayNotice');
            if (banner) banner.style.display = 'flex';
        }
    }
}

let elevationPollInterval = null;
let isElevatedState = false;
let elevationDismissed = sessionStorage.getItem('corehush_elev_dismissed') === '1';

function dismissElevationBanner() {
    elevationDismissed = true;
    sessionStorage.setItem('corehush_elev_dismissed', '1');
    const banner = document.getElementById('elevationPrompt');
    if (banner) banner.style.display = 'none';
}

async function checkSystemStatus() {
    try {
        const res = await apiFetch('/api/status');
        if (!res.ok) return;
        const data = await res.json();
        const banner = document.getElementById('elevationPrompt');
        const btn = document.getElementById('btnElevate');
        const badge = typeof document.querySelector === 'function' ? document.querySelector('.daemon-badge') : null;
        const daemonOnline = Boolean(data.daemonRunning);
        if (data.elevated) {
            isElevatedState = true;
            if (banner) banner.style.display = 'none';
            if (btn) {
                btn.style.display = 'none';
                btn.disabled = false;
                btn.textContent = 'Relaunch as Administrator';
            }
            if (badge) {
                badge.innerHTML = daemonOnline
                    ? '<span class="status-dot"></span><span>Watcher elevated</span>'
                    : '<span class="status-dot is-warn"></span><span>Watcher offline (elevated)</span>';
            }
            if (elevationPollInterval) {
                clearInterval(elevationPollInterval);
                elevationPollInterval = null;
                notify('Running with Administrator privileges.');
                refreshCoreData();
            }
        } else {
            isElevatedState = false;
            if (banner) banner.style.display = elevationDismissed ? 'none' : 'flex';
            if (btn) {
                btn.style.display = 'inline-flex';
                if (!elevationPollInterval) {
                    btn.disabled = false;
                    btn.textContent = 'Relaunch as Administrator';
                }
            }
            if (badge) {
                badge.innerHTML = daemonOnline
                    ? '<span class="status-dot is-warn"></span><span>Standard user</span>'
                    : '<span class="status-dot is-danger"></span><span>Watcher offline</span>';
            }
        }
    } catch (e) {
        console.warn('System status check failed:', e);
    }
}

async function triggerElevation() {
    const btn = document.getElementById('btnElevate');
    const banner = document.getElementById('elevationPrompt');
    try {
        if (btn) {
            btn.disabled = true;
            btn.textContent = 'Launching UAC...';
        }
        const res = await apiFetch('/api/elevate', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ dryRun: false })
        });
        const data = await res.json();
        if (data.success) {
            if (data.alreadyElevated) {
                notify('Already running as Administrator.');
                if (banner) banner.style.display = 'none';
                if (btn) btn.style.display = 'none';
                return;
            }
            notify('UAC prompt launched. Approve to relaunch as Administrator.');
            if (btn) btn.textContent = 'Awaiting UAC approval...';
            setTimeout(checkSystemStatus, 800);
            setTimeout(checkSystemStatus, 1800);
            if (!elevationPollInterval) {
                elevationPollInterval = setInterval(checkSystemStatus, 1000);
            }
            setTimeout(() => {
                if (elevationPollInterval && !isElevatedState) {
                    clearInterval(elevationPollInterval);
                    elevationPollInterval = null;
                }
                if (btn && btn.style.display !== 'none' && !isElevatedState) {
                    btn.disabled = false;
                    btn.textContent = 'Relaunch as Administrator';
                }
            }, 12000);
        } else {
            notify('Could not launch elevation: ' + (data.error || 'Unknown error'));
            if (btn) {
                btn.disabled = false;
                btn.textContent = 'Relaunch as Administrator';
            }
        }
    } catch (err) {
        notify('Elevation error: ' + err.message);
        if (btn) {
            btn.disabled = false;
            btn.textContent = 'Relaunch as Administrator';
        }
    }
}

async function checkForUpdates() {
    try {
        const res = await apiFetch('/api/updates/check');
        if (!res.ok) return;
        const data = await res.json();
        const banner = document.getElementById('updateNotification');
        if (data.updateAvailable && banner) {
            const txt = document.getElementById('updateText');
            if (txt) txt.textContent = `CoreHush v${data.latestVersion} is available.`;
            banner.style.display = 'flex';
        }
    } catch (e) {
        console.warn('Update check failed:', e);
    }
}

async function applyUpdate() {
    try {
        notify('Downloading and staging update...');
        await apiFetch('/api/updates/download', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({}) });
        const res = await apiFetch('/api/updates/apply?dryRun=true', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ dryRun: true }) });
        const data = await res.json();
        notify(data.success ? 'Update staged. Ready to restart.' : (data.error || 'Update failed.'));
    } catch (e) {
        notify('Update error: ' + e.message);
    }
}

/* Delegated Event Listeners */
document.addEventListener('click', (e) => {
    const menuEl = document.getElementById('rowMenu');
    const actionEl = e.target && typeof e.target.closest === 'function' ? e.target.closest('[data-action]') : null;

    if (menuEl && menuEl.classList.contains('is-open')) {
        if (!e.target.closest('#rowMenu') && (!actionEl || actionEl.getAttribute('data-action') !== 'open-row-menu')) {
            closeRowMenu();
        }
    }

    if (actionEl) {
        const action = actionEl.getAttribute('data-action');
        if (action === 'check-gateway') { checkGatewayConnection(); return; }
        if (action === 'trigger-elevation') { triggerElevation(); return; }
        if (action === 'dismiss-elevation') { dismissElevationBanner(); return; }
        if (action === 'apply-update') { applyUpdate(); return; }
        if (action === 'select-filter') { selectFilter(actionEl.getAttribute('data-filter')); return; }
        if (action === 'refresh') { refreshCoreData(); return; }
        if (action === 'sort-col') { columnSort(actionEl.getAttribute('data-sort')); return; }
        if (action === 'close-inspector') { closeInspector(); return; }
        if (action === 'inspector-toggle') { toggleInspectorPolicy(actionEl.getAttribute('data-mode')); return; }
        if (action === 'set-inspector-ram') { setInspectorRamLimit(); return; }
        if (action === 'clear-inspector-ram') { setInspectorRamLimit(0); return; }
        if (action === 'inspector-kill') {
            if (inspectedProc) requestKillConfirmation(inspectedProc.pid, inspectedProc.name, actionEl.getAttribute('data-tree') === 'true');
            return;
        }
        if (action === 'open-add-rule') { openAddRuleModal(); return; }
        if (action === 'close-add-rule') { closeAddRuleModal(); return; }
        if (action === 'submit-add-rule') { submitAddRuleModal(); return; }
        if (action === 'cancel-confirm') { closeConfirmModal(); return; }
        if (action === 'proceed-confirm') {
            if (pendingConfirmAction) {
                const { pid, name, closeAll } = pendingConfirmAction;
                closeConfirmModal();
                executeKill(pid, name, closeAll);
            }
            return;
        }
        if (action === 'toggle-group') {
            e.stopPropagation();
            const gk = actionEl.getAttribute('data-group');
            if (expandedGroups.has(gk)) expandedGroups.delete(gk);
            else expandedGroups.add(gk);
            renderLedger();
            return;
        }
        if (action === 'toggle-eco') {
            e.stopPropagation();
            executePolicyToggle(actionEl.getAttribute('data-target'), 'efficiency', actionEl.getAttribute('data-enabled') === 'true');
            return;
        }
        if (action === 'toggle-policy') {
            e.stopPropagation();
            executePolicyToggle(actionEl.getAttribute('data-target'), actionEl.getAttribute('data-mode'), actionEl.getAttribute('data-enabled') === 'true');
            return;
        }
        if (action === 'open-row-menu') {
            e.stopPropagation();
            openRowMenu(actionEl.getAttribute('data-row-key'), actionEl);
            return;
        }
        if (action === 'menu-inspect') {
            const entry = rowDataByKey.get(actionEl.getAttribute('data-row-key'));
            closeRowMenu();
            if (entry) inspectProcess(entry.proc);
            return;
        }
        if (action === 'menu-ram-limit') {
            const entry = rowDataByKey.get(actionEl.getAttribute('data-row-key'));
            closeRowMenu();
            if (entry) openRamLimitForTarget(entry.options.groupKey, entry.proc.pid, !entry.options.isChild && entry.options.groupCount > 1);
            return;
        }
        if (action === 'menu-policy') {
            closeRowMenu();
            executePolicyToggle(actionEl.getAttribute('data-target'), actionEl.getAttribute('data-mode'), actionEl.getAttribute('data-enabled') === 'true');
            return;
        }
        if (action === 'menu-kill') {
            closeRowMenu();
            requestKillConfirmation(Number(actionEl.getAttribute('data-pid')), actionEl.getAttribute('data-name'), actionEl.getAttribute('data-tree') === 'true');
            return;
        }
    }

    const tr = e.target && typeof e.target.closest === 'function' ? e.target.closest('#ledgerBody tr[data-row-key]') : null;
    if (tr) {
        const entry = rowDataByKey.get(tr.dataset.rowKey);
        if (entry && entry.proc.isRunning !== false) {
            inspectProcess(entry.proc);
        }
    }
});

document.addEventListener('input', (e) => {
    const t = e.target;
    if (!t) return;
    if (t.id === 'filterInput') handleFilterChange();
    else if (t.id === 'inspRamLimit') t.dataset.dirty = '1';
    else if (t.id === 'newRuleTarget') syncAddRuleModalFields();
});

document.addEventListener('change', (e) => {
    const t = e.target;
    if (!t) return;
    if (t.id === 'sortSelect') handleSortChange();
    else if (t.id === 'ruleTypeSelect') syncAddRuleModalFields();
    else if (t.id === 'inspRamUnit') syncRamInputConstraints(document.getElementById('inspRamLimit'), t);
    else if (t.id === 'newRuleRamUnit') syncRamInputConstraints(document.getElementById('newRuleRamLimit'), t);
});

document.addEventListener('keydown', (e) => {
    const t = e.target;
    if (e.key === '/' && t && t.tagName !== 'INPUT' && t.tagName !== 'SELECT' && t.tagName !== 'TEXTAREA') {
        e.preventDefault();
        const f = document.getElementById('filterInput');
        if (f) f.focus();
        return;
    }

    if (e.key === 'Escape') {
        if (openMenuRowKey) { closeRowMenu(); return; }
        const addModal = document.getElementById('addRuleModal');
        if (addModal && addModal.classList.contains('is-open')) { closeAddRuleModal(); return; }
        const confModal = document.getElementById('confirmModal');
        if (confModal && confModal.classList.contains('is-open')) { closeConfirmModal(); return; }
        if (inspectedProc) { closeInspector(); return; }
        const f = document.getElementById('filterInput');
        if (f && f.value) { f.value = ''; renderLedger(); }
        return;
    }

    if (t && t.getAttribute && t.getAttribute('role') === 'switch' && (e.key === 'Enter' || e.key === ' ')) {
        e.preventDefault();
        toggleInspectorPolicy(t.getAttribute('data-mode'));
        return;
    }

    if (t && t.id === 'inspRamLimit' && e.key === 'Enter') {
        e.preventDefault();
        setInspectorRamLimit();
        return;
    }

    if (t && t.tagName === 'TR' && t.dataset && t.dataset.rowKey) {
        if (e.key === 'ArrowDown') {
            e.preventDefault();
            if (t.nextElementSibling) t.nextElementSibling.focus();
        } else if (e.key === 'ArrowUp') {
            e.preventDefault();
            if (t.previousElementSibling) t.previousElementSibling.focus();
        } else if (e.key === 'Enter') {
            e.preventDefault();
            const entry = rowDataByKey.get(t.dataset.rowKey);
            if (entry && entry.proc.isRunning !== false) {
                inspectProcess(entry.proc);
            }
        }
    }
});

/* Polling (2s, paused when document.hidden) */
let corePollTimer = null;
let sysPollTimer = null;
let statusPollTimer = null;

function startPolling() {
    if (corePollTimer) return;
    corePollTimer = setInterval(() => { if (!document.hidden) refreshCoreData(); }, 2000);
    sysPollTimer = setInterval(() => { if (!document.hidden) fetchSystemMemory(); }, 4000);
    statusPollTimer = setInterval(() => { if (!document.hidden) checkSystemStatus(); }, 4000);
}

function stopPolling() {
    if (corePollTimer) { clearInterval(corePollTimer); corePollTimer = null; }
    if (sysPollTimer) { clearInterval(sysPollTimer); sysPollTimer = null; }
    if (statusPollTimer) { clearInterval(statusPollTimer); statusPollTimer = null; }
}

document.addEventListener('visibilitychange', () => {
    if (document.hidden) {
        stopPolling();
    } else {
        refreshCoreData();
        fetchSystemMemory();
        checkSystemStatus();
        startPolling();
    }
});

checkGatewayConnection();
refreshCoreData();
fetchSystemMemory();
checkSystemStatus();
checkForUpdates();
startPolling();
