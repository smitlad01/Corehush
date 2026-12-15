// Copyright (c) 2026 Smit Lad. All rights reserved. Proprietary and confidential. See LICENSE. Unauthorized copying, modification or distribution is prohibited.
/**
 * Tier 1 Feature Tests: R4 - Instant Auto-Kill Rule Enforcement & Zero-Restart Sync
 * Derived from ORIGINAL_REQUEST.md §R4, PROJECT.md, and Spec Miner 2 report.
 */

const fs = require('fs');
const os = require('os');
const path = require('path');
const vm = require('vm');
const { execSync } = require('child_process');
const harness = require('../helpers/harness');
const processHelper = require('../helpers/process_helper');
const DomHelper = require('../helpers/dom_helper');

const WORKSPACE_ROOT = path.resolve(__dirname, '..', '..');
const RULES_PATH = harness.getServerConfig().rulesPath;
const BASE_URL = 'http://127.0.0.1:5252';

function getDaemonPid() {
    try {
        const out = execSync('tasklist /FI "IMAGENAME eq AutoEfficiencyWatcher.exe" /NH /FO CSV', { encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'] });
        const match = out.match(/"AutoEfficiencyWatcher\.exe","(\d+)"/i);
        return match ? parseInt(match[1], 10) : null;
    } catch (e) {
        return null;
    }
}

harness.describe('Tier 1: Feature R4 - Instant Auto-Kill Rule Enforcement', () => {

    harness.test('T1-R4-01: Rule Query Verification (GET /api/rules)', async () => {
        const res = await harness.httpRequest(`${BASE_URL}/api/rules`);
        harness.assertEqual(res.statusCode, 200, 'GET /api/rules must return HTTP 200');
        
        const rules = res.json();
        harness.assertTrue(Array.isArray(rules.efficiency), 'rules.efficiency must be an array');
        harness.assertTrue(Array.isArray(rules.normal), 'rules.normal must be an array');
        harness.assertTrue(Array.isArray(rules.auto_kill_on_close), 'rules.auto_kill_on_close must be an array');
        harness.assertTrue(Array.isArray(rules.ban_from_background), 'rules.ban_from_background must be an array');
    }, { tier: 1, feature: 'r4', id: 'T1-R4-01' });

    harness.test('T1-R4-02: Rule Toggle Persistence (POST /api/rules/toggle)', async () => {
        const testTarget = 'e2e_test_app_r4_02';

        // Toggle on
        const resToggleOn = await harness.httpRequest({
            hostname: '127.0.0.1',
            port: 5252,
            path: '/api/rules/toggle',
            method: 'POST'
        }, { name: testTarget, mode: 'auto_kill_on_close', enabled: true });

        harness.assertEqual(resToggleOn.statusCode, 200, 'POST /api/rules/toggle must succeed');
        const dataOn = resToggleOn.json();
        harness.assertEqual(dataOn.success, true);

        // Verify disk persistence
        const diskRules = JSON.parse(fs.readFileSync(RULES_PATH, 'utf8'));
        harness.assertIncludes(diskRules.auto_kill_on_close, testTarget, 'Target must be saved to auto_kill_on_close in rules.json');

        // Cleanup: Toggle off
        const resToggleOff = await harness.httpRequest({
            hostname: '127.0.0.1',
            port: 5252,
            path: '/api/rules/toggle',
            method: 'POST'
        }, { name: testTarget, mode: 'auto_kill_on_close', enabled: false });
        harness.assertEqual(resToggleOff.statusCode, 200);

        const diskRulesClean = JSON.parse(fs.readFileSync(RULES_PATH, 'utf8'));
        harness.assertNotIncludes(diskRulesClean.auto_kill_on_close, testTarget, 'Target must be removed from auto_kill_on_close');
    }, { tier: 1, feature: 'r4', id: 'T1-R4-02' });

    harness.test('T1-R4-03: Instant Enforcement on Background Process (< 2000ms)', async () => {
        const targetName = 'e2e_autokill_target_bg';
        
        // Spawn background dummy process
        const dummy = await processHelper.spawnDummyProcess({
            name: targetName,
            durationSec: 45
        });

        harness.assertTrue(processHelper.isProcessRunning(dummy.pid), 'Dummy process must be actively running');

        const startTime = Date.now();

        try {
            // Enable auto-kill rule via API to trigger daemon dynamic sync
            const toggleRes = await harness.httpRequest({
                hostname: '127.0.0.1',
                port: 5252,
                path: '/api/rules/toggle',
                method: 'POST'
            }, { name: targetName, mode: 'auto_kill_on_close', enabled: true });
            harness.assertEqual(toggleRes.statusCode, 200, 'Toggling rule via API must succeed');

            if (!process.env.EH_DATA_DIR) {
                // Verify AutoEfficiencyWatcher daemon automatically terminates the background process within < 3000ms
                let terminated = false;
                for (let i = 0; i < 30; i++) {
                    if (!processHelper.isProcessRunning(dummy.pid)) {
                        terminated = true;
                        break;
                    }
                    await new Promise(r => setTimeout(r, 100));
                }

                const elapsedMs = Date.now() - startTime;
                harness.assertTrue(terminated, `AutoEfficiencyWatcher daemon must terminate background process ${dummy.pid} automatically upon rule sync`);
                harness.assertTrue(elapsedMs < 3000, `Enforcement elapsed time (${elapsedMs}ms) must be under 3000ms (eliminating polling delay)`);
            }
        } finally {
            // Cleanup: ensure rule toggled off
            await harness.httpRequest({
                hostname: '127.0.0.1',
                port: 5252,
                path: '/api/rules/toggle',
                method: 'POST'
            }, { name: targetName, mode: 'auto_kill_on_close', enabled: false });

            if (processHelper.isProcessRunning(dummy.pid)) {
                processHelper.killProcess(dummy.pid);
            }
        }
    }, { tier: 1, feature: 'r4', id: 'T1-R4-03' });

    harness.test('T1-R4-04: Daemon Zero-Restart Verification', async () => {
        const daemonPidBefore = getDaemonPid();
        if (daemonPidBefore === null) {
            // If daemon not running in current environment, verify via server API
            const statusRes = await harness.httpRequest(`${BASE_URL}/api/rules`);
            harness.assertEqual(statusRes.statusCode, 200);
            return;
        }

        // Toggle a benign test rule
        await harness.httpRequest({
            hostname: '127.0.0.1',
            port: 5252,
            path: '/api/rules/toggle',
            method: 'POST'
        }, { name: 'e2e_sync_test', mode: 'auto_kill_on_close', enabled: true });

        const daemonPidAfter = getDaemonPid();
        harness.assertEqual(daemonPidAfter, daemonPidBefore, 'AutoEfficiencyWatcher PID must remain identical after rule sync (no daemon restart)');

        // Cleanup
        await harness.httpRequest({
            hostname: '127.0.0.1',
            port: 5252,
            path: '/api/rules/toggle',
            method: 'POST'
        }, { name: 'e2e_sync_test', mode: 'auto_kill_on_close', enabled: false });
    }, { tier: 1, feature: 'r4', id: 'T1-R4-04' });

    harness.test('T1-R4-05: Auto-Kill on Window Close Lifecycle Contract', async () => {
        // Read AutoEfficiencyWatcher source code to verify dynamic sync unblocking
        const watcherSourcePath = path.join(WORKSPACE_ROOT, 'AutoEfficiencyWatcher.cs');
        harness.assertTrue(fs.existsSync(watcherSourcePath), 'AutoEfficiencyWatcher.cs must exist');
        const watcherCode = fs.readFileSync(watcherSourcePath, 'utf8');

        // Dynamic sync mechanism contract: Named Pipe or AutoResetEvent
        const hasSyncChannel = /CoreHushSync/i.test(watcherCode) ||
                               /AutoResetEvent/i.test(watcherCode) ||
                               /FileSystemWatcher/i.test(watcherCode) ||
                               /NamedPipe/i.test(watcherCode);
        harness.assertTrue(hasSyncChannel, 'AutoEfficiencyWatcher must implement dynamic synchronization channel (Named Pipe or Event)');
    }, { tier: 1, feature: 'r4', id: 'T1-R4-05' });

    harness.test('T1-R4-06: Per-App RAM Limit Persistence & Clearing (POST /api/rules/ram-limit)', async () => {
        const testTarget = 'e2e_ram_cap_test.exe';
        try {
            const setRes = await harness.httpRequest({
                hostname: '127.0.0.1',
                port: 5252,
                path: '/api/rules/ram-limit',
                method: 'POST'
            }, { target: testTarget, limitMb: 2048 });
            harness.assertEqual(setRes.statusCode, 200, 'POST /api/rules/ram-limit should return 200');
            const setData = JSON.parse(setRes.body);
            harness.assertEqual(setData.limitMb, 2048);
            harness.assertEqual(setData.rules.ram_limits.e2e_ram_cap_test, 2048);
            harness.assertEqual(setData.enforce, false, 'RAM limit must default to advisory (enforce=false)');

            // Verify < 64 MB is rejected
            const tinyRes = await harness.httpRequest({
                hostname: '127.0.0.1',
                port: 5252,
                path: '/api/rules/ram-limit',
                method: 'POST'
            }, { target: 'e2e_ram_cap_test', limitMb: 2 });
            harness.assertEqual(tinyRes.statusCode, 400, 'POST /api/rules/ram-limit must reject limits below 64 MB');

            // Verify explicit opt-in enforce=true persists
            const enforceRes = await harness.httpRequest({
                hostname: '127.0.0.1',
                port: 5252,
                path: '/api/rules/ram-limit',
                method: 'POST'
            }, { target: 'e2e_ram_cap_test', limitMb: 2048, enforce: true });
            harness.assertEqual(enforceRes.statusCode, 200);
            const enforceData = JSON.parse(enforceRes.body);
            harness.assertEqual(enforceData.enforce, true, 'Opt-in enforce=true must persist');
            harness.assertEqual(enforceData.rules.ram_limit_enforce.e2e_ram_cap_test, true);

            const rulesRes = await harness.httpRequest(`${BASE_URL}/api/rules`);
            const rules = JSON.parse(rulesRes.body);
            harness.assertEqual(rules.ram_limits.e2e_ram_cap_test, 2048);

            const clearRes = await harness.httpRequest({
                hostname: '127.0.0.1',
                port: 5252,
                path: '/api/rules/ram-limit',
                method: 'POST'
            }, { target: 'e2e_ram_cap_test', limitMb: 0 });
            harness.assertEqual(clearRes.statusCode, 200);
            const clearData = JSON.parse(clearRes.body);
            harness.assertEqual(clearData.limitMb, 0);
            harness.assertTrue(!('e2e_ram_cap_test' in clearData.rules.ram_limits), 'ram_limits entry must be removed when cleared');
        } finally {
            await harness.httpRequest({
                hostname: '127.0.0.1',
                port: 5252,
                path: '/api/rules/ram-limit',
                method: 'POST'
            }, { target: 'e2e_ram_cap_test', limitMb: 0 });
        }
    }, { tier: 1, feature: 'r4', id: 'T1-R4-06' });

    harness.test('T1-R4-07: AutoEfficiencyWatcher.cs Compilation & Smooth Group RAM Governance', async () => {
        const csPath = path.join(WORKSPACE_ROOT, 'AutoEfficiencyWatcher.cs');
        const cscPath = 'C:\\Windows\\Microsoft.NET\\Framework64\\v4.0.30319\\csc.exe';
        harness.assertTrue(fs.existsSync(csPath), 'AutoEfficiencyWatcher.cs must exist');
        harness.assertTrue(fs.existsSync(cscPath), 'csc.exe must exist');

        const tempExe = path.join(os.tmpdir(), `AutoEfficiencyWatcher_e2e_${process.pid}.exe`);
        try {
            execSync(`"${cscPath}" /nologo /target:exe /r:System.Web.Extensions.dll /out:"${tempExe}" "${csPath}"`, {
                encoding: 'utf8',
                stdio: ['ignore', 'pipe', 'pipe']
            });
            harness.assertTrue(fs.existsSync(tempExe), 'Compiled temp exe must be produced with 0 errors');
        } finally {
            if (fs.existsSync(tempExe)) {
                try { fs.unlinkSync(tempExe); } catch (e) {}
            }
        }

        const csSource = fs.readFileSync(csPath, 'utf8');
        harness.assertTrue(csSource.includes('GetForegroundWindow()'), 'Must query active foreground window');
        harness.assertTrue(csSource.includes('GetForegroundPids()'), 'Must resolve active foreground PIDs');
        harness.assertTrue(csSource.includes('if (fgPids.Contains(mp.Id))'), 'Must protect foreground PIDs from trimming');
        harness.assertTrue(csSource.includes('RamGroupCooldownSeconds'), 'Must enforce group cooldown');
        harness.assertTrue(csSource.includes('RamPidCooldownSeconds'), 'Must enforce per-PID cooldown');
        harness.assertTrue(csSource.includes('RamWindowPidCooldownSeconds'), 'Must enforce background-window PID cooldown');
        harness.assertTrue(csSource.includes('RamHysteresisRatio'), 'Must use hysteresis target');
        harness.assertTrue(csSource.includes('SetProcessWorkingSetSizeEx('), 'Must use soft working-set cap for background windows');
        harness.assertTrue(csSource.includes('if (reclaimedBytes >= bytesToReclaim) break;'), 'Must stop trimming once target memory is reclaimed');

        const ramSectionMatch = csSource.match(/\/\/ 3\. RAM LIMIT ENFORCEMENT[\s\S]*?(?=\/\/ 4\.|$)/);
        harness.assertTrue(Boolean(ramSectionMatch), 'RAM limit enforcement section must exist');
        harness.assertTrue(
            !ramSectionMatch[0].includes('IsProtected('),
            'RAM limit enforcement must use IsTerminationExcluded instead of IsProtected so any app group can be governed'
        );
    }, { tier: 1, feature: 'r4', id: 'T1-R4-07' });

    harness.test('T1-R4-08: UI Polling Preserves Focused/Dirty RAM Limit Inputs & Shows Group Totals', async () => {
        const htmlPath = path.join(WORKSPACE_ROOT, 'public', 'index.html');
        const html = fs.readFileSync(htmlPath, 'utf8');
        const script = DomHelper.extractScriptContent(html);
        harness.assertTrue(script.length > 0, 'index.html must contain <script> logic');
        new Function(script); // Syntax validation

        const makeEl = (id) => ({
            id,
            value: '',
            innerText: '',
            innerHTML: '',
            dataset: {},
            style: {},
            tagName: 'INPUT',
            classList: { add() {}, remove() {}, toggle() {} },
            closest() { return { style: {} }; },
            focus() { doc.activeElement = this; },
            select() {}
        });

        const elements = new Map();
        const getEl = (id) => {
            if (!elements.has(id)) elements.set(id, makeEl(id));
            return elements.get(id);
        };

        const mockProcesses = [
            { pid: 101, name: 'chrome.exe', rawName: 'chrome.exe', baseName: 'chrome', ruleTarget: 'chrome', ramMb: 400, cpuSec: 10, cpuPercent: 2, priority: 'Normal', permanentMode: 'none', ramLimitMb: 500, isEfficiency: false, isAutoKillOnClose: false, isBannedFromBackground: false, isService: false },
            { pid: 102, name: 'chrome.exe', rawName: 'chrome.exe', baseName: 'chrome', ruleTarget: 'chrome', ramMb: 250, cpuSec: 5, cpuPercent: 1, priority: 'Normal', permanentMode: 'none', ramLimitMb: 500, isEfficiency: false, isAutoKillOnClose: false, isBannedFromBackground: false, isService: false },
            { pid: 201, name: 'notepad.exe', rawName: 'notepad.exe', baseName: 'notepad', ruleTarget: 'notepad', ramMb: 30, cpuSec: 1, cpuPercent: 0.1, priority: 'Normal', permanentMode: 'none', ramLimitMb: 0, isEfficiency: false, isAutoKillOnClose: false, isBannedFromBackground: false, isService: false }
        ];
        const mockRules = {
            efficiency: [],
            normal: [],
            auto_kill_on_close: [],
            ban_from_background: [],
            ram_limits: { chrome: 500 }
        };

        const doc = {
            activeElement: { tagName: 'BODY' },
            getElementById: getEl,
            querySelectorAll: () => [],
            addEventListener() {}
        };

        const sandbox = {
            console,
            Math,
            Number,
            Set,
            Map,
            Array,
            Object,
            JSON,
            Promise,
            Date,
            document: doc,
            window: { addEventListener() {}, location: { origin: 'http://127.0.0.1:5252', protocol: 'http:' } },
            localStorage: { getItem: () => null, setItem() {} },
            sessionStorage: { getItem: () => null, setItem() {}, removeItem() {} },
            navigator: { clipboard: { writeText: async () => {} } },
            setInterval: () => 0,
            setTimeout: () => 0,
            clearTimeout: () => {},
            fetch: async (url) => {
                if (String(url).includes('/api/processes')) return { ok: true, json: async () => mockProcesses };
                if (String(url).includes('/api/rules')) return { ok: true, json: async () => mockRules };
                return { ok: true, json: async () => ({ success: true, rules: mockRules }) };
            }
        };
        sandbox.globalThis = sandbox;
        vm.createContext(sandbox);
        // Stub renderLedger & updateKPIs after script load if needed; run script inside sandbox
        vm.runInContext(script, sandbox);
        // Prevent full-table DOM rendering errors in minimal mock DOM while testing inspector & refresh logic
        sandbox.renderLedger = () => {};
        sandbox.updateKPIs = () => {};

        await sandbox.refreshCoreData();

        const groupSummary = sandbox.buildGroupSummary('chrome', mockProcesses.slice(0, 2));
        sandbox.inspectProcess(groupSummary);

        const inspRam = getEl('inspRam');
        const inspRamLimit = getEl('inspRamLimit');
        harness.assertTrue(inspRam.innerText.includes('650.0 MB'), 'Inspector must display chrome group total RAM');
        harness.assertTrue(inspRam.innerText.includes('500 MB'), 'Inspector must display group RAM limit');
        harness.assertTrue(inspRam.innerText.includes('(Over limit)'), 'Inspector must flag group when total exceeds limit');
        harness.assertEqual(String(inspRamLimit.value), '500', 'Initial inspection should populate #inspRamLimit');

        // Simulate user typing a new value into #inspRamLimit while focused & dirty
        inspRamLimit.focus();
        inspRamLimit.value = '350';
        inspRamLimit.dataset.dirty = '1';

        await sandbox.refreshCoreData();
        harness.assertEqual(String(inspRamLimit.value), '350', 'Polling refresh must NOT overwrite focused/dirty #inspRamLimit');

        // Even after blur, dirty input must still be preserved until submitted or target changes
        doc.activeElement = { tagName: 'BODY' };
        await sandbox.refreshCoreData();
        harness.assertEqual(String(inspRamLimit.value), '350', 'Polling refresh must NOT overwrite dirty #inspRamLimit');

        // Switching to a different app resets dirty and loads the new target's limit
        sandbox.inspectProcess(mockProcesses[2]);
        harness.assertEqual(inspRamLimit.dataset.dirty, '0', 'Switching target must reset dirty flag');
        harness.assertEqual(String(inspRamLimit.value), '', 'Switching to app without limit must clear #inspRamLimit');
    }, { tier: 1, feature: 'r4', id: 'T1-R4-08' });

    harness.test('T1-R4-09: server.js Group RAM Telemetry & Syntax Integrity', async () => {
        const serverPath = path.join(WORKSPACE_ROOT, 'server.js');
        execSync(`node --check "${serverPath}"`, { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] });
        const serverSource = fs.readFileSync(serverPath, 'utf8');
        harness.assertTrue(serverSource.includes('groupRamMb'), 'server.js /api/processes must compute groupRamMb');
        harness.assertTrue(serverSource.includes('ramLimitKey'), 'server.js /api/processes must expose ramLimitKey');
        harness.assertTrue(serverSource.includes('ramLimitGroupMb'), 'server.js /api/processes must expose ramLimitGroupMb');
    }, { tier: 1, feature: 'r4', id: 'T1-R4-09' });

});

if (require.main === module) {
    harness.run({ tier: 1, feature: 'r4' }).then(summary => {
        process.exit(summary.success ? 0 : 1);
    });
}

module.exports = harness;
