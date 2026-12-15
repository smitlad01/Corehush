// Copyright (c) 2026 Smit Lad. All rights reserved. Proprietary and confidential. See LICENSE. Unauthorized copying, modification or distribution is prohibited.
/**
 * Tier 1 Feature Tests: P1 & P2 Security & Update Hardening
 */

const harness = require('../helpers/harness');

harness.describe('Tier 1: P1/P2 Security & Update Verification', () => {
    harness.test('T1-P1-01: Cross-origin Origin header rejected without ACAO header', async () => {
        const cfg = harness.getServerConfig();
        const res = await harness.httpRequest({
            hostname: '127.0.0.1',
            port: cfg.port,
            path: '/api/status',
            method: 'GET',
            headers: {
                Origin: 'https://evil.example'
            }
        });
        harness.assertEqual(res.statusCode, 403, 'Cross-origin Origin must return 403');
        harness.assertFalse('access-control-allow-origin' in res.headers, 'Must not emit Access-Control-Allow-Origin header');
    }, { tier: 1, feature: 'r2', id: 'T1-P1-01' });

    harness.test('T1-P1-02: Untrusted Host header rejected with 403', async () => {
        const cfg = harness.getServerConfig();
        const res = await harness.httpRequest({
            hostname: '127.0.0.1',
            port: cfg.port,
            path: '/api/status',
            method: 'GET',
            headers: {
                Host: 'attacker.example'
            }
        });
        harness.assertEqual(res.statusCode, 403, 'Untrusted Host header must return 403');
    }, { tier: 1, feature: 'r2', id: 'T1-P1-02' });

    harness.test('T1-P1-03: POST without X-CH-Token rejected with 403', async () => {
        const cfg = harness.getServerConfig();
        const res = await harness.httpRequest({
            hostname: '127.0.0.1',
            port: cfg.port,
            path: '/api/rules/toggle',
            method: 'POST',
            skipToken: true
        }, { target: 'notepad', type: 'efficiency', enabled: true });
        harness.assertEqual(res.statusCode, 403, 'POST without X-CH-Token must return 403');
    }, { tier: 1, feature: 'r2', id: 'T1-P1-03' });

    harness.test('T1-P1-04: Protected apps (firefox, msmpeng, csrss) blocked from auto_kill_on_close and kill', async () => {
        const cfg = harness.getServerConfig();
        for (const target of ['firefox', 'msmpeng', 'csrss']) {
            const res = await harness.httpRequest({
                hostname: '127.0.0.1',
                port: cfg.port,
                path: '/api/rules/toggle',
                method: 'POST'
            }, { target, type: 'auto_kill_on_close', enabled: true });
            harness.assertEqual(res.statusCode, 400, `Toggling ${target} as auto_kill_on_close must return 400`);
        }

        const killRes = await harness.httpRequest({
            hostname: '127.0.0.1',
            port: cfg.port,
            path: '/api/process/kill',
            method: 'POST'
        }, { name: 'csrss.exe', closeAll: true });
        harness.assertEqual(killRes.statusCode, 400, 'Killing protected csrss.exe must return 400');
    }, { tier: 1, feature: 'r4', id: 'T1-P1-04' });

    harness.test('T1-P2-01: Failed/unverified update download sets status=error and /apply returns 400', async () => {
        const cfg = harness.getServerConfig();
        const mockServer = harness.mockUpdateServer;
        harness.assertTrue(Boolean(mockServer), 'Shared mockUpdateServer must be active');

        mockServer.reset();
        mockServer.get(/\/repos\/[^/]+\/[^/]+\/releases\/latest/, (req, res) => {
            mockServer.sendJson(res, 200, {
                tag_name: 'v9.9.9',
                assets: [
                    {
                        name: 'CoreHush_Setup_v9.9.9.exe',
                        browser_download_url: 'http://127.0.0.1:59999/unreachable/CoreHush_Setup_v9.9.9.exe',
                        digest: 'sha256:' + 'a'.repeat(64)
                    }
                ]
            });
        });

        await harness.httpRequest(`${cfg.baseUrl}/api/updates/check`);
        await harness.httpRequest({
            hostname: '127.0.0.1',
            port: cfg.port,
            path: '/api/updates/download',
            method: 'POST'
        }, {});

        const poll = await harness.httpRequest(`${cfg.baseUrl}/api/updates/download`);
        harness.assertEqual(poll.statusCode, 200);
        harness.assertEqual(poll.json().status, 'error', 'Unreachable/disallowed download must end in status=error');

        const applyRes = await harness.httpRequest({
            hostname: '127.0.0.1',
            port: cfg.port,
            path: '/api/updates/apply',
            method: 'POST'
        }, {});
        harness.assertEqual(applyRes.statusCode, 400, '/api/updates/apply must return 400 when download failed');
    }, { tier: 1, feature: 'r3', id: 'T1-P2-01' });
});

module.exports = harness;
