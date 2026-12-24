using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using CoreHush.Core;

namespace CoreHush.Tests
{
    static class TestRunner
    {
        private static int _passed;
        private static int _failed;

        static int Main(string[] args)
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "CoreHushNativeTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            Environment.SetEnvironmentVariable("EH_DATA_DIR", tempDir);

            try
            {
                Run("ProtectedApps: 12 OS/Defender core apps + 7 exact-only excludes", TestProtectedApps);
                Run("ProtectedApps: server.js parity", TestServerJsProtectedParity);
                Run("ProtectedApps: ExtractExeNameForKill sanitization", TestExtractExeName);
                Run("RuleMatcher: normalize, match, strip, svchost key", TestRuleMatcher);
                Run("RulesStore: atomic save, unknown fields, .bak, corrupt read-only", TestRulesStore);
                Run("Formatting: memory, hysteresis, cpu, uptime, truncate", TestFormatting);
                Run("Design Tokens: WCAG contrast ratios (dark & light)", TestContrastRatios);
                Run("ProcessViewPipeline: filter, counts, group, stopped synth, sort", TestViewPipeline);
                Run("RowOrderState: 3-tick hysteresis & hover freeze", TestSortHysteresis);
                Run("UpdateService: allowlist, semver, sha256", TestUpdateService);
                Run("PolicyEnforcer: blocks protected & self & <64MB limit", TestPolicyEnforcerSafety);
                Run("Recommendations: safe catalog, advantages/disadvantages, batch apply & undo", TestRecommendations);
                Run("Telemetry: live NT snapshot self-test & perf budget", TestLiveTelemetrySmoke);
                Run("Micro-interactions: strip guard, probe sentinel, tooltip, NaN, contrast, freeze", TestMicroInteractionRegressions);
                Run("Recommendations priority: dynamic background, exact attribution, safety & ranking", TestPriorityRecommendations);
                Run("UsageLearner: Welford RAM, heavy-use suppression, ghost close, private apps, cap & persist", TestUsageLearner);
            }
            finally
            {
                try { Directory.Delete(tempDir, true); } catch { }
            }

            Console.WriteLine("--------------------------------------------------");
            Console.WriteLine("Passed: " + _passed + "  Failed: " + _failed);
            return _failed == 0 ? 0 : 1;
        }

        private static void Run(string name, Action test)
        {
            try
            {
                test();
                _passed++;
                Console.WriteLine("[PASS] " + name);
            }
            catch (Exception ex)
            {
                _failed++;
                Console.WriteLine("[FAIL] " + name + " -> " + ex.Message);
            }
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception("Assertion failed: " + msg);
        }

        private static void AssertEqual(string actual, string expected, string msg)
        {
            if (!string.Equals(actual, expected, StringComparison.Ordinal))
                throw new Exception(msg + " (expected '" + expected + "', got '" + actual + "')");
        }

        private static void TestProtectedApps()
        {
            Assert(ProtectedApps.ProtectedCoreApps.Length == 12, "Must have 12 PROTECTED_CORE_APPS");
            Assert(ProtectedApps.TerminationExcludes.Length == 7, "Must have 7 TerminationExcludes");
            Assert(ProtectedApps.IsProtectedApp("explorer.exe"), "explorer must be protected");
            Assert(ProtectedApps.IsProtectedApp("MsMpEng"), "msmpeng must be protected");
            Assert(ProtectedApps.IsProtectedApp("securityhealthservice"), "securityhealthservice must be protected");
            Assert(ProtectedApps.IsProtectedApp("my_winlogon_helper"), "substring >= 4 must protect winlogon helper");
            Assert(!ProtectedApps.IsProtectedApp("chrome.exe"), "3rd-party chrome must NOT be hardcoded protected");
            Assert(!ProtectedApps.IsProtectedApp("firefox.exe"), "3rd-party firefox must NOT be hardcoded protected");
            Assert(!ProtectedApps.IsProtectedApp("code.exe"), "3rd-party code must NOT be hardcoded protected");
            Assert(!ProtectedApps.IsProtectedApp("hp.omen.omencommandcenter"), "3rd-party OEM app must NOT be hardcoded protected");

            // Exact-only TerminationExcludes: must NOT block SystemSettings.exe!
            Assert(ProtectedApps.IsTerminationExcluded("system"), "system must be exact-excluded");
            Assert(ProtectedApps.IsTerminationExcluded("Idle"), "Idle must be exact-excluded");
            Assert(ProtectedApps.IsTerminationExcluded("wuauserv"), "wuauserv must be exact-excluded");
            Assert(!ProtectedApps.IsProtectedFromTermination("SystemSettings.exe"), "SystemSettings.exe must NOT be blocked!");
            Assert(!ProtectedApps.IsProtectedFromTermination("idlehelper.exe"), "idlehelper.exe must NOT be blocked!");
            Assert(!ProtectedApps.IsProtectedFromTermination("registryviewer.exe"), "registryviewer.exe must NOT be blocked!");

            Assert(ProtectedApps.IsSelfProcess(123, "notepad", 123), "own PID must be self-protected");
            Assert(ProtectedApps.IsSelfProcess(999, "CoreHush.exe", 123), "corehush must be self-protected");
            Assert(ProtectedApps.IsSelfProcess(999, "CoreHushNative", 123), "corehushnative must be self-protected");
            Assert(ProtectedApps.IsSelfProcess(999, "AutoEfficiencyWatcher.exe", 123), "watcher must be self-protected");

            // Browsers are NOT in Protected Core; only Quarantine is blocked (exact match)
            Assert(ProtectedApps.IsQuarantineBlockedBrowser("chrome.exe"), "chrome must block quarantine");
            Assert(ProtectedApps.IsQuarantineBlockedBrowser("Brave"), "brave must block quarantine");
            Assert(ProtectedApps.IsQuarantineBlockedBrowser("msedge.exe"), "msedge must block quarantine");
            Assert(ProtectedApps.IsQuarantineBlockedBrowser("firefox"), "firefox must block quarantine");
            Assert(ProtectedApps.IsQuarantineBlockedBrowser("opera"), "opera must block quarantine");
            Assert(ProtectedApps.IsQuarantineBlockedBrowser("vivaldi"), "vivaldi must block quarantine");
            Assert(!ProtectedApps.IsQuarantineBlockedBrowser("msedgewebview2.exe"), "msedgewebview2 must NOT match msedge");
            Assert(!ProtectedApps.IsQuarantineBlockedBrowser("braveupdate.exe"), "braveupdate must NOT match brave");
            Assert(!ProtectedApps.IsQuarantineBlockedBrowser("edgeupdate.exe"), "edgeupdate must NOT match msedge");
            Assert(!ProtectedApps.IsQuarantineBlockedBrowser("antigravity.exe"), "antigravity must NOT block quarantine");
            Assert(!ProtectedApps.IsQuarantineBlockedBrowser("code.exe"), "code must NOT block quarantine");
        }

        private static void TestServerJsProtectedParity()
        {
            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            string serverPath = WatcherClient.FindFile(exeDir, "server.js");
            if (string.IsNullOrEmpty(serverPath))
            {
                Console.WriteLine("  (skipped: server.js not adjacent)");
                return;
            }
            string src = File.ReadAllText(serverPath);
            Match m = Regex.Match(src, @"const\s+PROTECTED_CORE_APPS\s*=\s*\[([\s\S]*?)\];");
            Assert(m.Success, "Could not parse PROTECTED_CORE_APPS from server.js");
            MatchCollection items = Regex.Matches(m.Groups[1].Value, @"'([^']+)'");
            Assert(items.Count == ProtectedApps.ProtectedCoreApps.Length,
                "Count mismatch: server.js has " + items.Count + ", C# has " + ProtectedApps.ProtectedCoreApps.Length);
            for (int i = 0; i < items.Count; i++)
            {
                AssertEqual(ProtectedApps.ProtectedCoreApps[i], items[i].Groups[1].Value, "PROTECTED_CORE_APPS[" + i + "]");
            }
            Match bm = Regex.Match(src, @"const\s+QUARANTINE_BLOCKED_BROWSERS\s*=\s*\[([\s\S]*?)\];");
            Assert(bm.Success, "Could not parse QUARANTINE_BLOCKED_BROWSERS from server.js");
            MatchCollection bItems = Regex.Matches(bm.Groups[1].Value, @"'([^']+)'");
            Assert(bItems.Count == ProtectedApps.QuarantineBlockedBrowsers.Length,
                "Browser count mismatch: server.js has " + bItems.Count + ", C# has " + ProtectedApps.QuarantineBlockedBrowsers.Length);
            for (int i = 0; i < bItems.Count; i++)
            {
                AssertEqual(ProtectedApps.QuarantineBlockedBrowsers[i], bItems[i].Groups[1].Value, "QUARANTINE_BLOCKED_BROWSERS[" + i + "]");
            }
        }

        private static void TestExtractExeName()
        {
            AssertEqual(ProtectedApps.ExtractExeNameForKill("foo.exe \u2014 Some Service"), "foo.exe", "dash service format");
            AssertEqual(ProtectedApps.ExtractExeNameForKill("Some Service (bar.exe)"), "bar.exe", "paren format");
            AssertEqual(ProtectedApps.ExtractExeNameForKill(@"C:\Bad\baz;calc.exe"), "bazcalc.exe", "strip path & shell chars");
            AssertEqual(ProtectedApps.ExtractExeNameForKill("notepad"), "notepad.exe", "append .exe");
            AssertEqual(ProtectedApps.ExtractExeNameForKill("   "), "", "blank input");
        }

        private static void TestRuleMatcher()
        {
            AssertEqual(RuleMatcher.NormalizeRuleTarget(" Discord.EXE "), "discord", "normalize");
            Assert(RuleMatcher.RuleMatches("discordupdate", new string[] { "discord" }), "substring >= 4 match");
            Assert(RuleMatcher.RuleMatches("Riot Client", new string[] { "riot client" }), "exact match with space");
            Assert(RuleMatcher.RuleMatches("riot", new string[] { "riot client" }), "prefix + space match");
            Assert(!RuleMatcher.RuleMatches("notepad", new string[] { "cat" }), "short token must not substring match");

            List<string> stripped = RuleMatcher.StripMatching(new List<string> { "discord", "spotify" }, "discord");
            Assert(stripped.Count == 1 && stripped[0] == "spotify", "StripMatching removes target");

            AssertEqual(RuleMatcher.GetGroupKey("svchost", 444), "svchost_444", "svchost split by PID");
            AssertEqual(RuleMatcher.GetGroupKey("chrome", 444), "chrome", "chrome grouped");
        }

        private static void TestRulesStore()
        {
            string dir = Environment.GetEnvironmentVariable("EH_DATA_DIR");
            RulesStore store = new RulesStore(dir);
            string err;

            // Save with unknown field preservation
            string initialJson = "{\"efficiency\":[\"discord\"],\"normal\":[\"chrome\"],\"auto_kill_on_close\":[],\"ban_from_background\":[],\"ram_limits\":{\"chrome\":2048,\"tiny\":32},\"ram_limit_enforce\":{\"chrome\":true},\"custom_note\":\"keep-me\"}";
            File.WriteAllText(store.WorkspaceRulesPath, initialJson);

            RuleSet loaded = store.Load();
            Assert(!store.IsReadOnly, "Valid rules must not be read-only");
            Assert(loaded.Efficiency.Contains("discord"), "efficiency loaded");
            Assert(loaded.RamLimits.ContainsKey("chrome") && loaded.RamLimits["chrome"] == 2048, "chrome limit loaded");
            Assert(!loaded.RamLimits.ContainsKey("tiny"), "<64MB limit must be dropped");
            Assert(loaded.ExtraFields.ContainsKey("custom_note"), "unknown field preserved on load");

            bool saved = store.TryMutate(delegate(RuleSet r) { r.AutoKillOnClose.Add("spotify"); }, out err);
            Assert(saved, "TryMutate should succeed: " + err);
            Assert(File.Exists(store.WorkspaceRulesPath + ".bak"), ".bak must be created on replace");

            string afterText = File.ReadAllText(store.WorkspaceRulesPath);
            Assert(afterText.Contains("keep-me"), "unknown field must survive write");
            Assert(afterText.Contains("spotify"), "new rule must be written");

            // Corrupt JSON must enter read-only mode & refuse overwrite
            string badJson = "{broken json";
            File.WriteAllText(store.WorkspaceRulesPath, badJson);
            File.WriteAllText(store.AppDataRulesPath, badJson);
            store.Load();
            Assert(store.IsReadOnly, "Corrupt rules must set IsReadOnly");
            bool overwrite = store.TryMutate(delegate(RuleSet r) { r.Normal.Add("notepad"); }, out err);
            Assert(!overwrite, "Must refuse to overwrite corrupt rules.json");
            AssertEqual(File.ReadAllText(store.WorkspaceRulesPath), badJson, "Corrupt file must not be overwritten");
        }

        private static void TestFormatting()
        {
            AssertEqual(Formatting.FormatMemoryValue(512.3, false), "512.3 MB", "MB format");
            AssertEqual(Formatting.FormatMemoryValue(2048.0, true), "~2.00 GB", "approx GB format");

            bool isGb = false;
            AssertEqual(Formatting.FormatMemoryValueWithHysteresis(1024.0, false, ref isGb), "1.00 GB", "switches to GB at 1024");
            Assert(isGb, "flag set GB");
            AssertEqual(Formatting.FormatMemoryValueWithHysteresis(1010.0, false, ref isGb), "0.99 GB", "stays GB above 1000");
            AssertEqual(Formatting.FormatMemoryValueWithHysteresis(990.0, false, ref isGb), "990.0 MB", "drops to MB below 1000");

            AssertEqual(Formatting.FormatCpuPercent(5.0, false, true), Formatting.EmptyMarker, "first sample shows en dash");
            AssertEqual(Formatting.FormatCpuPercent(12.34, true, true), "12.3%", "valid cpu");
            AssertEqual(Formatting.FormatLimitValue(2048), "2 GB", "2048 -> 2 GB");
            AssertEqual(Formatting.FormatLimitValue(512), "512 MB", "512 -> 512 MB");
            AssertEqual(Formatting.FormatUptime(1000, 1000 + 3660000), "1h 1m", "uptime 1h 1m");
            Assert(Formatting.TruncateMiddleEnd("SomeVeryLongProcessNameThatExceedsWidth.exe", 24).Contains("\u2026"), "middle-end ellipsis");
        }

        private static void TestContrastRatios()
        {
            // Dark theme (DESIGN.md 3.1)
            Assert(Formatting.ComputeContrastRatio("#E8F0EC", "#0B1210") >= 4.5, "dark primary text");
            Assert(Formatting.ComputeContrastRatio("#8FA79D", "#0B1210") >= 4.5, "dark secondary text");
            Assert(Formatting.ComputeContrastRatio("#7A9187", "#0B1210") >= 4.5, "dark tertiary text");
            Assert(Formatting.ComputeContrastRatio("#34D399", "#0B1210") >= 4.5, "dark accent text");
            Assert(Formatting.ComputeContrastRatio("#04130D", "#34D399") >= 4.5, "dark on.accent button");
            Assert(Formatting.ComputeContrastRatio("#F2D9A0", "#1B1810") >= 4.5, "dark warning banner");
            Assert(Formatting.ComputeContrastRatio("#FF6B6B", "#0B1210") >= 4.5, "dark danger text");
            Assert(Formatting.ComputeContrastRatio("#4A665A", "#0B1210") >= 3.0, "dark control border");

            // Light theme (DESIGN.md 3.2)
            Assert(Formatting.ComputeContrastRatio("#10201A", "#F2F6F4") >= 4.5, "light primary text");
            Assert(Formatting.ComputeContrastRatio("#4A645A", "#F2F6F4") >= 4.5, "light secondary text");
            Assert(Formatting.ComputeContrastRatio("#566C62", "#F2F6F4") >= 4.5, "light tertiary text");
            Assert(Formatting.ComputeContrastRatio("#047857", "#F2F6F4") >= 4.5, "light accent text");
            Assert(Formatting.ComputeContrastRatio("#FFFFFF", "#047857") >= 4.5, "light on.accent button");
            Assert(Formatting.ComputeContrastRatio("#6D897D", "#F2F6F4") >= 3.0, "light control border");
            Assert(Formatting.ComputeContrastRatio("#6D897D", "#FFFFFF") >= 3.0, "light control border on surface");
        }

        private static void TestViewPipeline()
        {
            List<ProcessEntry> procs = new List<ProcessEntry>();
            procs.Add(MakeProc(10, "chrome", 400, 2.0, false, false, "normal"));
            procs.Add(MakeProc(11, "chrome", 600, 3.0, false, false, "normal"));
            procs.Add(MakeProc(20, "discord", 250, 0.5, true, false, "efficiency"));
            procs.Add(MakeProc(30, "svchost", 50, 0.1, false, true, "none"));
            procs.Add(MakeProc(31, "svchost", 60, 0.1, false, true, "none"));

            RuleSet rules = new RuleSet();
            rules.AutoKillOnClose.Add("spotify");
            rules.Normal.Add("chrome");
            rules.Efficiency.Add("discord");

            ViewResult allRes = ProcessViewPipeline.Build(procs, rules, 16.0 * 1024 * 1024 * 1024, FilterScope.All, SortKey.RamDesc, "", new HashSet<string>(), new HashSet<string>(), 999);
            Assert(allRes.Counts.All == 5, "all count = 5");
            Assert(allRes.Counts.Efficiency == 1, "efficiency count = 1");
            Assert(allRes.Counts.Normal == 2, "normal count = 2");
            Assert(allRes.Counts.Services == 2, "services count = 2");
            Assert(allRes.Counts.AutoKillRules == 1, "autokill rules = 1");
            Assert(allRes.Rows.Count == 4, "grouped chrome(1) + discord(1) + svchost(2)");
            Assert(allRes.Rows[0].Name == "chrome.exe" && allRes.Rows[0].GroupCount == 2 && allRes.Rows[0].RamMb == 1000.0, "chrome group sorted first");

            ViewResult autoRes = ProcessViewPipeline.Build(procs, rules, 16.0 * 1024 * 1024 * 1024, FilterScope.AutoKill, SortKey.RamDesc, "", new HashSet<string>(), new HashSet<string>(), 999);
            Assert(autoRes.Rows.Count == 1 && !autoRes.Rows[0].IsRunning && autoRes.Rows[0].BaseName == "spotify", "stopped rule synthesized");

            // Chip counts respect search query
            ViewResult searchRes = ProcessViewPipeline.Build(procs, rules, 16.0 * 1024 * 1024 * 1024, FilterScope.All, SortKey.RamDesc, "discord", new HashSet<string>(), new HashSet<string>(), 999);
            Assert(searchRes.Counts.All == 1 && searchRes.Counts.Efficiency == 1 && searchRes.Counts.Normal == 0, "chip counts respect search");
        }

        private static ProcessEntry MakeProc(int pid, string name, double ramMb, double cpuPct, bool eff, bool svc, string permMode)
        {
            ProcessEntry p = new ProcessEntry();
            p.Key = new IdentityKey(pid, 1000);
            p.Pid = pid;
            p.BaseName = name;
            p.RawName = name + ".exe";
            p.DisplayName = name + ".exe";
            p.RuleTarget = name == "svchost" ? null : name;
            p.RamMb = ramMb;
            p.WorkingSetMb = ramMb;
            p.CpuPercent = cpuPct;
            p.HasCpuDelta = true;
            p.IsEfficiency = eff;
            p.IsService = svc;
            p.PermanentMode = permMode;
            p.IsRunning = true;
            return p;
        }

        private static void TestSortHysteresis()
        {
            RowOrderState st = new RowOrderState();
            List<ProcessRowItem> first = new List<ProcessRowItem> { Row("a"), Row("b") };
            List<ProcessRowItem> swapped = new List<ProcessRowItem> { Row("b"), Row("a") };

            var r0 = st.ApplyStableOrder(first, true, false);
            AssertEqual(r0[0].RowKey, "a", "initial order");
            var r1 = st.ApplyStableOrder(swapped, false, false);
            AssertEqual(r1[0].RowKey, "a", "tick 1 holds order");
            var r2 = st.ApplyStableOrder(swapped, false, false);
            AssertEqual(r2[0].RowKey, "a", "tick 2 holds order");
            var r3 = st.ApplyStableOrder(swapped, false, false);
            AssertEqual(r3[0].RowKey, "a", "tick 3 holds order");
            var r4 = st.ApplyStableOrder(swapped, false, true);
            AssertEqual(r4[0].RowKey, "a", "frozen while hovering");
            var r5 = st.ApplyStableOrder(swapped, false, false);
            AssertEqual(r5[0].RowKey, "b", "re-sorts once unfrozen after hysteresis");
        }

        private static ProcessRowItem Row(string key)
        {
            ProcessRowItem r = new ProcessRowItem();
            r.RowKey = key;
            return r;
        }

        private static void TestUpdateService()
        {
            Assert(UpdateService.CompareSemVer("2.5.1", "2.5.0") > 0, "2.5.1 > 2.5.0");
            Assert(UpdateService.CompareSemVer("2.5.0", "2.4.2") > 0, "2.5.0 > 2.4.2");
            Assert(UpdateService.CompareSemVer("2.4.2", "2.4.2") == 0, "equal semver");
            Assert(UpdateService.IsAllowedUpdateUrl("https://api.github.com/repos/smitlad01/CoreHush/releases/latest"), "github api allowed");
            Assert(UpdateService.IsAllowedUpdateUrl("https://objects.githubusercontent.com/file.exe"), "githubusercontent allowed");
            Assert(!UpdateService.IsAllowedUpdateUrl("http://github.com/file.exe"), "http rejected");
            Assert(!UpdateService.IsAllowedUpdateUrl("https://evil.example.com/file.exe"), "evil domain rejected");
            string hex = new string('a', 64);
            AssertEqual(UpdateService.ParseSha256Hex("sha256:" + hex.ToUpperInvariant()), hex, "sha256 parsed lowercase");
            Assert(UpdateService.ParseSha256Hex("short") == null, "invalid sha rejected");
        }

        private static void TestPolicyEnforcerSafety()
        {
            string dir = Environment.GetEnvironmentVariable("EH_DATA_DIR");
            RulesStore store = new RulesStore(dir);
            File.WriteAllText(store.WorkspaceRulesPath, "{\"efficiency\":[],\"normal\":[],\"auto_kill_on_close\":[],\"ban_from_background\":[],\"ram_limits\":{},\"ram_limit_enforce\":{}}");
            store.Load();
            int myPid = Process.GetCurrentProcess().Id;
            PolicyEnforcer enforcer = new PolicyEnforcer(store, new EcoQosProbeCache(), myPid);

            RuleSet prev;
            ActionResult r1 = enforcer.ToggleRule("msmpeng", "auto_kill_on_close", true, null, null, out prev);
            Assert(!r1.Success && r1.BlockedByProtection, "msmpeng auto-kill blocked");
            ActionResult r2 = enforcer.ToggleRule("system", "ban_from_background", true, null, null, out prev);
            Assert(!r2.Success && r2.BlockedByProtection, "system quarantine blocked");
            ActionResult r3 = enforcer.KillProcess(myPid, "CoreHush.Tests", false, null);
            Assert(!r3.Success && r3.BlockedByProtection, "self kill blocked");
            ActionResult r4 = enforcer.KillProcess(-1, "corehush.exe", true, null);
            Assert(!r4.Success && r4.BlockedByProtection, "corehush kill blocked");
            ActionResult r5 = enforcer.SetRamLimit("discord", 32, false, out prev);
            Assert(!r5.Success, "<64MB RAM limit rejected");

            // Browsers: block enabling Quarantine only; allow Auto-kill, Efficiency, and disabling Quarantine
            ActionResult bq = enforcer.ToggleRule("chrome", "ban_from_background", true, null, null, out prev);
            Assert(!bq.Success && bq.BlockedByProtection, "chrome quarantine enable must be blocked");
            ActionResult bak = enforcer.ToggleRule("chrome", "auto_kill_on_close", true, null, null, out prev);
            Assert(bak.Success, "chrome auto-kill must be allowed");
            ActionResult beff = enforcer.ToggleRule("chrome", "efficiency", true, null, null, out prev);
            Assert(beff.Success, "chrome efficiency must be allowed");
            ActionResult bqOff = enforcer.ToggleRule("chrome", "ban_from_background", false, null, null, out prev);
            Assert(bqOff.Success, "chrome quarantine disable must be allowed");

            // Apps like antigravity: every option allowed
            Assert(enforcer.ToggleRule("antigravity", "efficiency", true, null, null, out prev).Success, "antigravity efficiency allowed");
            Assert(enforcer.ToggleRule("antigravity", "normal", true, null, null, out prev).Success, "antigravity normal allowed");
            Assert(enforcer.ToggleRule("antigravity", "auto_kill_on_close", true, null, null, out prev).Success, "antigravity auto-kill allowed");
            Assert(enforcer.ToggleRule("antigravity", "ban_from_background", true, null, null, out prev).Success, "antigravity quarantine allowed");
        }

        private static void TestRecommendations()
        {
            string dir = Environment.GetEnvironmentVariable("EH_DATA_DIR");
            RulesStore store = new RulesStore(dir);
            File.WriteAllText(store.WorkspaceRulesPath, "{\"efficiency\":[\"existingapp\"],\"normal\":[\"chrome\"],\"auto_kill_on_close\":[],\"ban_from_background\":[],\"ram_limits\":{},\"ram_limit_enforce\":{}}");
            RuleSet initial = store.Load();

            // Create real temp files representing installed apps on this PC (discord, onedrive, steam).
            string fakeDiscordPath = Path.Combine(dir, "Discord.exe");
            string fakeOneDrivePath = Path.Combine(dir, "OneDrive.exe");
            string fakeSteamPath = Path.Combine(dir, "steam.exe");
            File.WriteAllText(fakeDiscordPath, "stub");
            File.WriteAllText(fakeOneDrivePath, "stub");
            File.WriteAllText(fakeSteamPath, "stub");

            // Mark steam as ALREADY configured in rules so it must NOT appear in recommendations.
            initial.AutoKillOnClose.Add("steam");

            Dictionary<string, string> overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            overrides["discord"] = fakeDiscordPath;
            overrides["onedrive"] = fakeOneDrivePath;
            overrides["steam"] = fakeSteamPath;
            overrides["spotify"] = Path.Combine(dir, "MissingSpotify.exe"); // does NOT exist on disk

            List<ProcessEntry> fakeLive = new List<ProcessEntry>
            {
                MakeProc(500, "discord", 220, 0.5, false, false, "none"),
                MakeProc(501, "onedrive", 490, 0.2, false, false, "none")
            };
            List<AppRecommendation> catalog = Recommendations.BuildCatalog(fakeLive, initial, overrides);
            Assert(catalog.Count == 2, "Only unapplied apps present on disk must be returned (got " + catalog.Count + ")");
            Assert(catalog.Find(delegate(AppRecommendation x) { return x.Target == "spotify"; }) == null, "Missing app must be excluded");
            Assert(catalog.Find(delegate(AppRecommendation x) { return x.Target == "steam"; }) == null, "Already-set app must be excluded");
            AssertEqual(catalog[0].Target, "onedrive", "Higher-RAM running app should rank first");

            for (int i = 0; i < catalog.Count; i++)
            {
                AppRecommendation r = catalog[i];
                Assert(r.IsInstalledOnSystem, "Every returned item must exist on disk");
                if (r.RecommendedAction == RecommendationAction.AutoKill || r.RecommendedAction == RecommendationAction.Quarantine)
                {
                    Assert(!ProtectedApps.IsProtectedFromTermination(r.Target), "Protected target must never be recommended for kill/quarantine: " + r.Target);
                }
            }

            List<SystemRecommendation> sys = Recommendations.GetSystemRecommendations();
            Assert(sys.Count >= 6, "Should include system Windows recommendations");
            for (int i = 0; i < sys.Count; i++)
            {
                Assert(!string.IsNullOrEmpty(sys[i].Advantage) && !string.IsNullOrEmpty(sys[i].Disadvantage),
                    "System recommendation missing Advantage/Disadvantage: " + sys[i].Title);
            }

            AppRecommendation discord = catalog.Find(delegate(AppRecommendation x) { return x.Target == "discord"; });
            AppRecommendation onedrive = catalog.Find(delegate(AppRecommendation x) { return x.Target == "onedrive"; });
            Assert(discord != null && discord.IsRunning && discord.IsSelected && discord.RecommendedAction == RecommendationAction.AutoKill, "discord should be running auto-kill");
            Assert(onedrive != null && onedrive.IsRunning && onedrive.IsSelected && onedrive.RecommendedAction == RecommendationAction.Efficiency, "onedrive should be running efficiency");

            // Unverified item without DetectedPath must be rejected by ApplyBatch
            AppRecommendation phantom = new AppRecommendation();
            phantom.Target = "phantomapp";
            phantom.DisplayName = "Phantom";
            phantom.IsSelected = true;
            phantom.SelectedAction = RecommendationAction.AutoKill;
            phantom.DetectedPath = Path.Combine(dir, "DoesNotExist.exe");

            // User overrides onedrive to Skip, applies batch, then Undoes
            onedrive.SelectedAction = RecommendationAction.Skip;
            List<AppRecommendation> batch = new List<AppRecommendation> { discord, onedrive, phantom };
            PolicyEnforcer enforcer = new PolicyEnforcer(store, new EcoQosProbeCache(), 999999);
            RuleSet prev;
            int count;
            ActionResult ar = Recommendations.ApplyBatch(batch, store, enforcer, null, null, out prev, out count);
            Assert(ar.Success && count == 1, "Should apply exactly 1 verified non-skipped item");

            RuleSet after = store.Load();
            Assert(after.AutoKillOnClose.Contains("discord"), "discord saved to auto_kill_on_close");
            Assert(after.Efficiency.Contains("existingapp"), "existing rule preserved");
            Assert(!after.Efficiency.Contains("onedrive"), "skipped item not applied");
            Assert(!after.AutoKillOnClose.Contains("phantomapp"), "phantom item without verified path must NOT be saved");

            ActionResult undo = enforcer.RestoreRules(prev, null);
            Assert(undo.Success, "undo should succeed");
            RuleSet restored = store.Load();
            Assert(!restored.AutoKillOnClose.Contains("discord"), "discord removed on undo");
        }

        private static void TestLiveTelemetrySmoke()
        {
            ProcessSampler sampler = new ProcessSampler();
            sampler.AutoRefreshServices = false;
            Snapshot snap = sampler.TakeSnapshot(new RuleSet(), new EcoQosProbeCache(), false);
            Assert(snap.Processes != null && snap.Processes.Count > 20, "Should enumerate >20 live processes");
            Assert(!snap.UsedFallback, "NT offset self-test should pass on this Windows build (" + sampler.SelfTestNote + ")");
            Assert(snap.SampleDurationMs < 250.0, "Sample should finish fast, took " + snap.SampleDurationMs + " ms");

            int myPid = Process.GetCurrentProcess().Id;
            bool foundSelf = false;
            for (int i = 0; i < snap.Processes.Count; i++)
            {
                if (snap.Processes[i].Pid == myPid) { foundSelf = true; break; }
            }
            Assert(foundSelf, "Own PID must appear in snapshot");
            Console.WriteLine("  (NT snapshot: " + snap.Processes.Count + " procs in " + snap.SampleDurationMs + " ms, " + sampler.SelfTestNote + ")");
        }

        private static void TestMicroInteractionRegressions()
        {
            // H1: StripMatching must not wipe unrelated rules on short targets
            List<string> rules = new List<string> { "app", "whatsapp", "applemusic", "notepad" };
            List<string> strippedShort = RuleMatcher.StripMatching(rules, "app");
            Assert(!strippedShort.Contains("app"), "exact short target 'app' should be removed");
            Assert(strippedShort.Contains("whatsapp"), "'whatsapp' must NOT be removed when stripping 'app'");
            Assert(strippedShort.Contains("applemusic"), "'applemusic' must NOT be removed when stripping 'app'");
            Assert(strippedShort.Contains("notepad"), "'notepad' must NOT be removed when stripping 'app'");

            List<string> strippedOneChar = RuleMatcher.StripMatching(rules, "a");
            Assert(strippedOneChar.Count == 4, "1-char target 'a' must not strip unrelated rules");

            // H10: Uncached EcoQoS probe returns ProbeUnknown (-2), not 0
            EcoQosProbeCache cache = new EcoQosProbeCache();
            Assert(cache.GetCachedProbe(new IdentityKey(1234, 5678)) == EcoQosProbeCache.ProbeUnknown,
                "Uncached key must return ProbeUnknown");

            // H12 + M3: Policy tooltip must never truncate with +N; offline watcher != Blocked by Windows
            ProcessRowItem item = new ProcessRowItem();
            item.IsRunning = true;
            item.PermanentMode = "efficiency";
            item.IsEfficiency = false;
            item.EcoStatus = EcoStatus.Unavailable;
            item.RamLimitMb = 512;
            item.RamMb = 600;
            item.IsAutoKillOnClose = true;
            item.IsBannedFromBackground = true;
            bool isOver;
            string summary = Formatting.BuildPolicySummary(item, out isOver);
            string tip = Formatting.BuildPolicyTooltip(item);
            Assert(isOver, "Expected over-limit flag");
            Assert(summary.Contains("+2"), "Summary should compact extra policies");
            Assert(!tip.Contains("+2"), "Tooltip must not truncate");
            Assert(tip.Contains("Watcher offline"), "Offline watcher must not say Blocked by Windows: " + tip);
            Assert(tip.Contains("Auto-kill") && tip.Contains("Quarantined"), "Tooltip must include all policies: " + tip);

            // M11: NaN / negative guards
            Assert(Formatting.FormatCpuPercent(double.NaN, true, true) == Formatting.EmptyMarker, "NaN CPU must show empty marker");
            bool gbFlag = true;
            Assert(Formatting.FormatMemoryValueWithHysteresis(double.NaN, false, ref gbFlag) == "0.0 MB", "NaN hysteresis MB must clamp to 0.0 MB");
            Assert(Formatting.FormatMemoryValue(-50.0, false) == "0.0 MB", "Negative MB must clamp to 0.0 MB");

            // H7: Contrast fixes
            Assert(Formatting.ComputeContrastRatio("#5A7B6D", "#101A16") >= 3.0, "Dark BorderControl on BgSurface must be >= 3:1");
            Assert(Formatting.ComputeContrastRatio("#5A7B6D", "#16231D") >= 3.0, "Dark BorderControl on BgRaised must be >= 3:1");
            Assert(Formatting.ComputeContrastRatio("#04130D", "#34D399") >= 3.0, "Dark switch knob ON must be >= 3:1");

            // M6: RowOrderState must not accumulate hysteresis ticks while frozen
            RowOrderState order = new RowOrderState();
            ProcessRowItem a = new ProcessRowItem { RowKey = "pid:1" };
            ProcessRowItem b = new ProcessRowItem { RowKey = "pid:2" };
            order.ApplyStableOrder(new List<ProcessRowItem> { a, b }, true, false);
            for (int i = 0; i < 4; i++) order.ApplyStableOrder(new List<ProcessRowItem> { b, a }, false, true);
            List<ProcessRowItem> afterUnfreeze = order.ApplyStableOrder(new List<ProcessRowItem> { b, a }, false, false);
            Assert(afterUnfreeze[0].RowKey == "pid:1", "Should not snap immediately on first tick after hover leave");
        }

        private static void TestPriorityRecommendations()
        {
            string dir = Path.Combine(Path.GetTempPath(), "CoreHushQosTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string steamExe = Path.Combine(dir, "steam.exe");
                string webExe = Path.Combine(dir, "steamwebhelper.exe");
                string helperExe = Path.Combine(dir, "mycustomhelper.exe");
                string updaterExe = Path.Combine(dir, "acmeupdater.exe");
                string fgExe = Path.Combine(dir, "activeapp.exe");
                string svcExe = Path.Combine(dir, "myservice.exe");
                File.WriteAllText(steamExe, "x");
                File.WriteAllText(webExe, "x");
                File.WriteAllText(helperExe, "x");
                File.WriteAllText(updaterExe, "x");
                File.WriteAllText(fgExe, "x");
                File.WriteAllText(svcExe, "x");

                List<ProcessEntry> live = new List<ProcessEntry>
                {
                    new ProcessEntry { Pid = 10, BaseName = "steam", DisplayName = "steam.exe", IsRunning = true, RamMb = 100, CpuPercent = 0.2 },
                    new ProcessEntry { Pid = 11, BaseName = "steamwebhelper", DisplayName = "steamwebhelper.exe", IsRunning = true, RamMb = 250, CpuPercent = 0.5 },
                    new ProcessEntry { Pid = 12, BaseName = "mycustomhelper", DisplayName = "MyCustomHelper.exe", IsRunning = true, RamMb = 140, CpuPercent = 1.2, HasWindow = false },
                    new ProcessEntry { Pid = 13, BaseName = "acmeupdater", DisplayName = "AcmeUpdater.exe", IsRunning = true, RamMb = 15, CpuPercent = 0.1, HasWindow = false },
                    new ProcessEntry { Pid = 14, BaseName = "activeapp", DisplayName = "ActiveApp.exe", IsRunning = true, RamMb = 500, CpuPercent = 5.0, HasWindow = true, WindowTitle = "Editing" },
                    new ProcessEntry { Pid = 15, BaseName = "myservice", DisplayName = "MyService.exe", IsRunning = true, RamMb = 200, CpuPercent = 2.0, IsService = true }
                };

                Dictionary<string, string> paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    { "steam", steamExe },
                    { "steamwebhelper", webExe },
                    { "mycustomhelper", helperExe },
                    { "acmeupdater", updaterExe },
                    { "activeapp", fgExe },
                    { "myservice", svcExe }
                };

                List<AppRecommendation> catalog = Recommendations.BuildCatalog(live, new RuleSet(), paths);

                // Exact group attribution: steam must NOT double-count steamwebhelper's 250 MB
                AppRecommendation steam = catalog.Find(delegate(AppRecommendation x) { return x.Target == "steam"; });
                AppRecommendation steamWeb = catalog.Find(delegate(AppRecommendation x) { return x.Target == "steamwebhelper"; });
                Assert(steam != null && Math.Abs(steam.RunningRamMb - 100.0) < 0.1, "steam must only count its own 100 MB");
                Assert(steamWeb != null && Math.Abs(steamWeb.RunningRamMb - 250.0) < 0.1, "steamwebhelper must count its own 250 MB");

                // Dynamic background helper & maintenance detections
                AppRecommendation helper = catalog.Find(delegate(AppRecommendation x) { return x.Target == "mycustomhelper"; });
                Assert(helper != null && helper.IsDynamicDetection, "windowless heavy helper must be dynamically detected");
                Assert(helper.Tier == QosTier.Background && helper.RecommendedAction == RecommendationAction.Efficiency, "helper should get Background/Efficiency");
                Assert(helper.DefaultSelected && helper.ImpactScore >= 30, "helper should be default-selected with real impact score");

                AppRecommendation updater = catalog.Find(delegate(AppRecommendation x) { return x.Target == "acmeupdater"; });
                Assert(updater != null && updater.IsDynamicDetection && updater.Tier == QosTier.Maintenance, "windowless updater must be Maintenance tier");

                // Safety exclusions: foreground apps & services must NOT be recommended
                Assert(catalog.Find(delegate(AppRecommendation x) { return x.Target == "activeapp"; }) == null, "foreground app with visible window must never be recommended");
                Assert(catalog.Find(delegate(AppRecommendation x) { return x.Target == "myservice"; }) == null, "service must never be dynamically recommended");

                // Impact-score ranking: highest impact running app appears first
                for (int i = 1; i < catalog.Count; i++)
                {
                    if (catalog[i - 1].IsRunning && catalog[i].IsRunning)
                    {
                        Assert(catalog[i - 1].ImpactScore >= catalog[i].ImpactScore, "running recs must be sorted by ImpactScore descending");
                    }
                }
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        private static void TestUsageLearner()
        {
            string prevDir = Environment.GetEnvironmentVariable("EH_DATA_DIR");
            string dir = Path.Combine(Path.GetTempPath(), "CoreHushLearnerTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            Environment.SetEnvironmentVariable("EH_DATA_DIR", dir);
            try
            {
                string heavyExe = Path.Combine(dir, "myworkapp.exe");
                string ghostExe = Path.Combine(dir, "myprivatechat.exe");
                string idleExe = Path.Combine(dir, "myidletool.exe");
                File.WriteAllText(heavyExe, "x");
                File.WriteAllText(ghostExe, "x");
                File.WriteAllText(idleExe, "x");

                UsageLearner learner = new UsageLearner(dir);
                long t0 = DateTime.UtcNow.Ticks;

                // Insufficient data gate: 5 ticks (25s) must produce ZERO behavioral recommendations
                for (int i = 0; i < 5; i++)
                {
                    learner.ObserveProcesses(new List<ProcessEntry>
                    {
                        new ProcessEntry { Pid = 200, BaseName = "myidletool", DisplayName = "MyIdleTool.exe", IsRunning = true, RamMb = 180, CpuPercent = 1.0, HasWindow = true }
                    }, 0, 5.0, t0 + i * TimeSpan.TicksPerSecond * 5, false);
                }
                Dictionary<string, string> paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    { "myworkapp", heavyExe },
                    { "myprivatechat", ghostExe },
                    { "myidletool", idleExe }
                };
                Assert(learner.BuildLearnedRecommendations(null, new RuleSet(), paths, null).Count == 0,
                    "Must NOT recommend before sufficient data is collected");

                // Simulate 40 ticks (200s–300s):
                // - myworkapp: focused 75% of the time (heavy user app -> must NEVER be recommended!)
                // - myprivatechat: opened window then closed while lingering 3 times (~150 MB)
                // - myidletool: open & unfocused 98% of the time (~180 MB)
                for (int i = 0; i < 40; i++)
                {
                    bool heavyFocused = (i % 4) != 0; // 75% focused
                    // Window stays open for 2 ticks, then closes for 8 ticks while still running (debounced ghost close!)
                    bool chatHasWindow = ((i % 10) == 0 || (i % 10) == 1) && i < 30;
                    double chatRam = 140.0 + (i % 5) * 10.0; // mean ~160, stddev ~14, P95 ~175
                    learner.ObserveProcesses(new List<ProcessEntry>
                    {
                        new ProcessEntry { Pid = 100, BaseName = "myworkapp", DisplayName = "MyWorkApp.exe", IsRunning = true, RamMb = 600, CpuPercent = 8.0, HasWindow = true },
                        new ProcessEntry { Pid = 200, BaseName = "myidletool", DisplayName = "MyIdleTool.exe", IsRunning = true, RamMb = 180, CpuPercent = 0.8, HasWindow = true },
                        new ProcessEntry { Pid = 300, BaseName = "myprivatechat", DisplayName = "MyPrivateChat.exe", IsRunning = true, RamMb = chatRam, CpuPercent = 0.4, HasWindow = chatHasWindow }
                    }, heavyFocused ? 100 : 0, 8.0, t0 + (i + 10) * TimeSpan.TicksPerSecond * 8, false);
                }

                AppUsageStats heavyStats = learner.GetStats("myworkapp");
                Assert(UsageLearner.IsHeavyUserApp(heavyStats), "myworkapp must be classified as heavy-use");

                AppUsageStats chatStats = learner.GetStats("myprivatechat");
                Assert(chatStats.GhostCloseCount == 3, "Expected 3 ghost closes, got " + chatStats.GhostCloseCount);
                Assert(chatStats.RamMeanMb > 150.0 && chatStats.RamMeanMb < 170.0, "Welford mean out of range: " + chatStats.RamMeanMb);
                Assert(chatStats.RamStdDevMb > 10.0 && chatStats.RamStdDevMb < 20.0, "Welford stddev out of range: " + chatStats.RamStdDevMb);
                int sufRam = UsageLearner.EstimateSufficientRamMb(chatStats);
                Assert(sufRam >= 256, "Sufficient RAM limit must include generous headroom above mean+2sd, got " + sufRam);

                List<AppRecommendation> recs = learner.BuildLearnedRecommendations(null, new RuleSet(), paths, null);
                Assert(recs.Find(delegate(AppRecommendation r) { return r.Target == "myworkapp"; }) == null,
                    "Heavy-use app must NEVER receive throttling/kill recommendation");
                AppRecommendation chatRec = recs.Find(delegate(AppRecommendation r) { return r.Target == "myprivatechat"; });
                Assert(chatRec != null && chatRec.RecommendedAction == RecommendationAction.AutoKill && chatRec.SuggestedRamLimitMb >= 256,
                    "Private ghost-closing app must get AutoKill + generous RAM suggestion");
                AppRecommendation idleRec = recs.Find(delegate(AppRecommendation r) { return r.Target == "myidletool"; });
                Assert(idleRec != null && idleRec.RecommendedAction == RecommendationAction.Efficiency,
                    "Rarely focused open app must get Efficiency recommendation");

                // Currently focused app must be suppressed even if previously low active ratio
                List<AppRecommendation> recsFocused = learner.BuildLearnedRecommendations(null, new RuleSet(), paths, "myidletool");
                Assert(recsFocused.Find(delegate(AppRecommendation r) { return r.Target == "myidletool"; }) == null,
                    "Currently focused app must be suppressed");

                // Persistence round-trip
                Assert(learner.SaveIfDue(true), "Dirty usage model must persist");
                UsageLearner reloaded = new UsageLearner(dir);
                Assert(reloaded.GetStats("myprivatechat").GhostCloseCount == 3, "Reloaded model must preserve ghost close count");

                // Corrupt JSON recovery
                File.WriteAllText(learner.ModelPath, "{ broken json !!!");
                reloaded.Load();
                Assert(reloaded.TrackedAppCount == 0, "Corrupt usage model must reset cleanly");

                // Memory cap (512 apps max)
                List<ProcessEntry> many = new List<ProcessEntry>();
                for (int i = 0; i < 600; i++)
                {
                    many.Add(new ProcessEntry { Pid = 1000 + i, BaseName = "app" + i, IsRunning = true, RamMb = 10 });
                }
                learner.ObserveProcesses(many, 0, 2.0, t0 + 99999, false);
                Assert(learner.TrackedAppCount == UsageLearner.MaxTrackedApps,
                    "Model must cap tracked apps at " + UsageLearner.MaxTrackedApps + ", got " + learner.TrackedAppCount);

                // Extra safety regressions: critical private apps, Infinity guard, service eviction, spiky peak RAM, single-tick debounce
                UsageLearner safe = new UsageLearner(dir);
                Assert(UsageLearner.IsCriticalPrivateName("wireguard-vpn"), "VPN must be protected from auto recommendations");
                Assert(UsageLearner.IsCriticalPrivateName("keepassxc"), "Password manager must be protected");
                Assert(UsageLearner.IsCriticalPrivateName("postgres"), "Database must be protected");

                // Single-tick window flicker must NOT increment GhostCloseCount
                safe.ObserveProcesses(new List<ProcessEntry> { new ProcessEntry { Pid = 1, BaseName = "flickerapp", IsRunning = true, RamMb = 50, HasWindow = true } }, 0, 2.0, t0, false);
                safe.ObserveProcesses(new List<ProcessEntry> { new ProcessEntry { Pid = 1, BaseName = "flickerapp", IsRunning = true, RamMb = 50, HasWindow = false } }, 0, 2.0, t0 + 2, false);
                safe.ObserveProcesses(new List<ProcessEntry> { new ProcessEntry { Pid = 1, BaseName = "flickerapp", IsRunning = true, RamMb = 50, HasWindow = true } }, 0, 2.0, t0 + 4, false);
                Assert(safe.GetStats("flickerapp").GhostCloseCount == 0, "Single-tick flicker must not count as ghost close");

                // Service discovered on tick 2 must evict stale tick-1 entry
                safe.ObserveProcesses(new List<ProcessEntry> { new ProcessEntry { Pid = 2, BaseName = "latewmisvc", IsRunning = true, RamMb = 20, IsService = false } }, 0, 2.0, t0, false);
                Assert(safe.GetStats("latewmisvc") != null, "Tick 1 pre-WMI entry exists");
                safe.ObserveProcesses(new List<ProcessEntry> { new ProcessEntry { Pid = 2, BaseName = "latewmisvc", IsRunning = true, RamMb = 20, IsService = true } }, 0, 2.0, t0 + 2, false);
                Assert(safe.GetStats("latewmisvc") == null, "Service entry must be evicted once WMI flags it");

                // +Infinity RAM must never poison Welford state to NaN
                safe.ObserveProcesses(new List<ProcessEntry> { new ProcessEntry { Pid = 3, BaseName = "infapp", IsRunning = true, RamMb = double.PositiveInfinity } }, 0, 2.0, t0, false);
                safe.ObserveProcesses(new List<ProcessEntry> { new ProcessEntry { Pid = 3, BaseName = "infapp", IsRunning = true, RamMb = 100.0 } }, 0, 2.0, t0 + 2, false);
                AppUsageStats infStats = safe.GetStats("infapp");
                Assert(!double.IsNaN(infStats.RamMeanMb) && !double.IsNaN(infStats.RamM2) && !double.IsNaN(infStats.RamP95Mb), "Infinity must never poison stats to NaN");

                // Spiky app RAM limit must account for RamPeakMb (never starve a 2 GB spike down to ~832 MB)
                AppUsageStats spiky = new AppUsageStats { RamSampleCount = 500, RamMeanMb = 300, RamM2 = 500 * 100 * 100, RamP95Mb = 450, RamPeakMb = 2000 };
                Assert(UsageLearner.EstimateSufficientRamMb(spiky) >= 2048, "Spiky 2 GB app must get >= 2048 MB sufficient RAM estimate");
            }
            finally
            {
                Environment.SetEnvironmentVariable("EH_DATA_DIR", prevDir);
                try { Directory.Delete(dir, true); } catch { }
            }
        }
    }
}
