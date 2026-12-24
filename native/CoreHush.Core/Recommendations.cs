using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace CoreHush.Core
{
    public enum RecommendationAction
    {
        Efficiency,
        AutoKill,
        Quarantine,
        Skip
    }

    public enum QosTier
    {
        Background,  // Idle/windowless workers routed to efficiency cores
        Utility,     // Cloud sync / maintenance that should finish gently without stealing P-cores
        TrayApp,     // Apps that linger in the tray after closing their window
        Maintenance  // Pure updaters, crash reporters, telemetry workers
    }

    public sealed class AppRecommendation
    {
        public string Target;
        public string DisplayName;
        public string Category;
        public QosTier Tier;
        public int ImpactScore; // 0..100 estimated responsiveness/battery impact
        public bool IsDynamicDetection;
        public RecommendationAction RecommendedAction;
        public RecommendationAction SelectedAction;
        public bool DefaultSelected;
        public bool IsSelected;
        public string Reason;
        public string Caution;
        public bool IsRunning;
        public double RunningRamMb;
        public double RunningCpuPercent;
        public int SuggestedRamLimitMb; // Learned generous sufficient RAM estimate (0 = insufficient data)
        public bool AlreadyApplied;
        public string DetectedPath; // Verified full path on disk (required before display or apply)

        public bool IsInstalledOnSystem
        {
            get { return !string.IsNullOrEmpty(DetectedPath) && File.Exists(DetectedPath); }
        }

        public AppRecommendation Clone()
        {
            AppRecommendation c = new AppRecommendation();
            c.Target = Target;
            c.DisplayName = DisplayName;
            c.Category = Category;
            c.Tier = Tier;
            c.ImpactScore = ImpactScore;
            c.IsDynamicDetection = IsDynamicDetection;
            c.RecommendedAction = RecommendedAction;
            c.SelectedAction = SelectedAction;
            c.DefaultSelected = DefaultSelected;
            c.IsSelected = IsSelected;
            c.Reason = Reason;
            c.Caution = Caution;
            c.IsRunning = IsRunning;
            c.RunningRamMb = RunningRamMb;
            c.RunningCpuPercent = RunningCpuPercent;
            c.SuggestedRamLimitMb = SuggestedRamLimitMb;
            c.AlreadyApplied = AlreadyApplied;
            c.DetectedPath = DetectedPath;
            return c;
        }
    }

    public sealed class SystemRecommendation
    {
        public string Title;
        public string Category;
        public string SettingPath;
        public string SettingUri;
        public string Advantage;
        public string Disadvantage;
        public bool LeaveDefaultRecommended;
    }

    public static class Recommendations
    {
        public static string FormatQosTier(QosTier tier)
        {
            switch (tier)
            {
                case QosTier.Utility: return "Utility \u00B7 Throttled";
                case QosTier.TrayApp: return "Tray \u00B7 Auto-kill";
                case QosTier.Maintenance: return "Maintenance \u00B7 Idle";
                default: return "Background \u00B7 E-cores";
            }
        }

        // Only returns recommendations whose .exe exists on THIS PC and whose full path CoreHush verified.
        public static List<AppRecommendation> BuildCatalog(List<ProcessEntry> liveProcesses, RuleSet currentRules)
        {
            return BuildCatalogInternal(liveProcesses, currentRules, null, true, null);
        }

        public static List<AppRecommendation> BuildCatalog(List<ProcessEntry> liveProcesses, RuleSet currentRules, UsageLearner usageLearner)
        {
            return BuildCatalogInternal(liveProcesses, currentRules, null, true, usageLearner);
        }

        // Testable overload accepting custom path overrides (for deterministic unit tests).
        public static List<AppRecommendation> BuildCatalog(
            List<ProcessEntry> liveProcesses,
            RuleSet currentRules,
            Dictionary<string, string> knownPathOverrides)
        {
            return BuildCatalogInternal(liveProcesses, currentRules, knownPathOverrides, false, null);
        }

        public static List<AppRecommendation> BuildCatalog(
            List<ProcessEntry> liveProcesses,
            RuleSet currentRules,
            Dictionary<string, string> knownPathOverrides,
            UsageLearner usageLearner)
        {
            return BuildCatalogInternal(liveProcesses, currentRules, knownPathOverrides, false, usageLearner);
        }

        private sealed class LiveGroupStats
        {
            public string BaseName;
            public string DisplayName;
            public double RamMb;
            public double CpuPercent;
            public int ProcessCount;
            public bool HasVisibleWindow;
            public bool AnyService;
            public bool AnySharedSvchost;
            public string Path;
        }

        private static List<AppRecommendation> BuildCatalogInternal(
            List<ProcessEntry> liveProcesses,
            RuleSet currentRules,
            Dictionary<string, string> pathOverrides,
            bool probeLocalSystem,
            UsageLearner usageLearner)
        {
            List<AppRecommendation> templates = BuildGuideTemplates();

            Dictionary<string, LiveGroupStats> liveByBase = new Dictionary<string, LiveGroupStats>(StringComparer.OrdinalIgnoreCase);
            if (liveProcesses != null)
            {
                for (int i = 0; i < liveProcesses.Count; i++)
                {
                    ProcessEntry p = liveProcesses[i];
                    if (p == null || !p.IsRunning) continue;
                    string bn = RuleMatcher.NormalizeRuleTarget(p.BaseName);
                    if (string.IsNullOrEmpty(bn)) continue;

                    LiveGroupStats st;
                    if (!liveByBase.TryGetValue(bn, out st))
                    {
                        st = new LiveGroupStats();
                        st.BaseName = bn;
                        st.DisplayName = !string.IsNullOrEmpty(p.DisplayName) ? p.DisplayName : bn;
                        liveByBase[bn] = st;
                    }
                    st.RamMb += Math.Max(0.0, p.RamMb);
                    st.CpuPercent += Math.Max(0.0, p.CpuPercent);
                    st.ProcessCount++;
                    if (p.HasWindow || !string.IsNullOrEmpty(p.WindowTitle)) st.HasVisibleWindow = true;
                    if (p.IsService) st.AnyService = true;
                    if (string.Equals(bn, "svchost", StringComparison.OrdinalIgnoreCase)) st.AnySharedSvchost = true;

                    if (probeLocalSystem && string.IsNullOrEmpty(st.Path) && p.Pid > 0)
                    {
                        string path = TryGetProcessPath(p.Pid);
                        if (!string.IsNullOrEmpty(path) && File.Exists(path))
                        {
                            st.Path = path;
                        }
                    }
                }
            }

            Dictionary<string, string> registryLocations = probeLocalSystem
                ? CollectKnownInstallPaths()
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            RuleSet rules = currentRules ?? new RuleSet();
            List<AppRecommendation> present = new List<AppRecommendation>();
            HashSet<string> coveredTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < templates.Count; i++)
            {
                AppRecommendation rec = templates[i];
                coveredTargets.Add(rec.Target);

                // Exact normalized match prevents steam/steamwebhelper or teams/ms-teams double-counting.
                LiveGroupStats st;
                bool running = liveByBase.TryGetValue(rec.Target, out st);
                double foundRam = running ? st.RamMb : 0.0;
                double foundCpu = running ? st.CpuPercent : 0.0;
                string runningPath = running ? st.Path : null;

                // Resolve verified executable path on disk
                string resolvedPath = null;
                if (pathOverrides != null)
                {
                    string ov;
                    if (pathOverrides.TryGetValue(rec.Target, out ov) && !string.IsNullOrEmpty(ov) && File.Exists(ov))
                    {
                        resolvedPath = ov;
                    }
                }
                else
                {
                    if (!string.IsNullOrEmpty(runningPath) && File.Exists(runningPath))
                    {
                        resolvedPath = runningPath;
                    }
                    else
                    {
                        resolvedPath = ResolveExeOnDisk(rec.Target, registryLocations);
                    }
                }

                // Strict requirement: skip anything not present on this PC with a known path
                if (string.IsNullOrEmpty(resolvedPath) || !File.Exists(resolvedPath))
                {
                    continue;
                }

                rec.DetectedPath = Path.GetFullPath(resolvedPath);
                rec.IsRunning = running;
                rec.RunningRamMb = Math.Round(foundRam, 1);
                rec.RunningCpuPercent = Math.Round(foundCpu, 1);
                rec.Tier = InferTierForAction(rec.RecommendedAction, rec.Category);
                rec.ImpactScore = ComputeImpactScore(running, foundRam, foundCpu, rec.Tier, rec.DefaultSelected);

                bool alreadySet =
                    RuleMatcher.RuleMatches(rec.Target, rules.Efficiency) ||
                    RuleMatcher.RuleMatches(rec.Target, rules.AutoKillOnClose) ||
                    RuleMatcher.RuleMatches(rec.Target, rules.BanFromBackground) ||
                    RuleMatcher.RuleMatches(rec.Target, rules.Normal);

                if (alreadySet) continue;

                // Suppress recommendations for apps the user actively relies on (learned heavy-use guard).
                AppUsageStats learnedStats = usageLearner != null ? usageLearner.GetStats(rec.Target) : null;
                if (learnedStats != null && UsageLearner.IsHeavyUserApp(learnedStats)) continue;
                if (learnedStats != null) rec.SuggestedRamLimitMb = UsageLearner.EstimateSufficientRamMb(learnedStats);

                rec.AlreadyApplied = false;
                rec.IsSelected = rec.DefaultSelected;
                present.Add(rec);
            }

            // Dynamic detection for windowless background hogs & helpers on THIS PC
            List<AppRecommendation> dynamicRecs = DetectDynamicBackgroundCandidates(
                liveByBase, coveredTargets, rules, pathOverrides, usageLearner);
            for (int i = 0; i < dynamicRecs.Count; i++)
            {
                coveredTargets.Add(dynamicRecs[i].Target);
                present.Add(dynamicRecs[i]);
            }

            // Learned private/custom app recommendations from continuous backend usage observation
            if (usageLearner != null)
            {
                HashSet<string> runningNow = new HashSet<string>(liveByBase.Keys, StringComparer.OrdinalIgnoreCase);
                string focusedTarget = null;
                if (probeLocalSystem)
                {
                    int fgPid = Win32Native.GetForegroundPid();
                    if (fgPid > 0 && liveProcesses != null)
                    {
                        for (int i = 0; i < liveProcesses.Count; i++)
                        {
                            if (liveProcesses[i] != null && liveProcesses[i].Pid == fgPid)
                            {
                                focusedTarget = RuleMatcher.NormalizeRuleTarget(liveProcesses[i].BaseName);
                                break;
                            }
                        }
                    }
                }
                List<AppRecommendation> learnedRecs = usageLearner.BuildLearnedRecommendations(
                    coveredTargets, rules, pathOverrides, focusedTarget, runningNow);
                present.AddRange(learnedRecs);
            }

            // Rank highest-impact live wins first
            present.Sort(delegate(AppRecommendation a, AppRecommendation b)
            {
                int ra = a.IsRunning ? 0 : 1;
                int rb = b.IsRunning ? 0 : 1;
                if (ra != rb) return ra.CompareTo(rb);
                int impCmp = b.ImpactScore.CompareTo(a.ImpactScore);
                if (impCmp != 0) return impCmp;
                if (a.IsRunning && b.IsRunning)
                {
                    int memCmp = b.RunningRamMb.CompareTo(a.RunningRamMb);
                    if (memCmp != 0) return memCmp;
                }
                int da = a.DefaultSelected ? 0 : 1;
                int db = b.DefaultSelected ? 0 : 1;
                if (da != db) return da.CompareTo(db);
                return string.Compare(a.DisplayName ?? "", b.DisplayName ?? "", StringComparison.OrdinalIgnoreCase);
            });

            return present;
        }

        private static QosTier InferTierForAction(RecommendationAction action, string category)
        {
            if (action == RecommendationAction.AutoKill) return QosTier.TrayApp;
            if (action == RecommendationAction.Quarantine) return QosTier.Maintenance;
            if (string.Equals(category, "Cloud Sync", StringComparison.OrdinalIgnoreCase)) return QosTier.Utility;
            if (string.Equals(category, "Updater", StringComparison.OrdinalIgnoreCase)) return QosTier.Maintenance;
            return QosTier.Background;
        }

        private static int ComputeImpactScore(bool isRunning, double ramMb, double cpuPct, QosTier tier, bool defaultSelected)
        {
            if (!isRunning)
            {
                int idleBase = tier == QosTier.TrayApp ? 22 : (tier == QosTier.Maintenance ? 18 : 14);
                return idleBase + (defaultSelected ? 6 : 0);
            }
            double ramPts = Math.Min(50.0, (ramMb / 300.0) * 50.0);
            double cpuPts = Math.Min(35.0, cpuPct * 7.0);
            int rolePts = tier == QosTier.Maintenance ? 15 : (tier == QosTier.TrayApp ? 12 : (tier == QosTier.Background ? 10 : 8));
            int score = (int)Math.Round(ramPts + cpuPts + rolePts);
            return Math.Max(1, Math.Min(100, score));
        }

        internal static bool IsProtectedSystemPath(string path)
        {
            return IsWindowsSystemPath(path);
        }

        private static bool IsWindowsSystemPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string p = path.ToLowerInvariant().Replace('/', '\\');
            return p.Contains(@"\windows\system32\") ||
                   p.Contains(@"\windows\syswow64\") ||
                   p.Contains(@"\windows\winsxs\") ||
                   p.Contains(@"\windows\immersivecontrolpanel\") ||
                   p.Contains(@"\windows\systemapps\") ||
                   p.Contains(@"\microsoft\windows defender\") ||
                   p.Contains(@"\windows defender\") ||
                   p.Contains(@"\nvidia corporation\nvcontainer\") ||
                   p.EndsWith(@"\windows\explorer.exe", StringComparison.Ordinal);
        }

        private static bool ContainsAny(string text, string[] tokens)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < tokens.Length; i++)
            {
                if (text.IndexOf(tokens[i], StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        private static List<AppRecommendation> DetectDynamicBackgroundCandidates(
            Dictionary<string, LiveGroupStats> liveByBase,
            HashSet<string> coveredTargets,
            RuleSet rules,
            Dictionary<string, string> pathOverrides,
            UsageLearner usageLearner)
        {
            List<AppRecommendation> detected = new List<AppRecommendation>();
            string[] maintTokens = new string[] { "updater", "update", "crashhandler", "crashpad", "telemetry", "analytics", "ceip", "feedback", "reporter", "diagtrack" };
            string[] helperTokens = new string[] { "helper", "agent", "broker", "daemon", "background", "tray", "launcher", "sync", "webview", "cef", "optimizer" };

            foreach (KeyValuePair<string, LiveGroupStats> kvp in liveByBase)
            {
                LiveGroupStats st = kvp.Value;
                string target = st.BaseName;
                if (string.IsNullOrEmpty(target) || coveredTargets.Contains(target)) continue;

                // Strict safety guardrails: never touch foreground/interactive, OS core, services, or protected apps
                if (st.HasVisibleWindow || st.AnyService || st.AnySharedSvchost) continue;
                if (ProtectedApps.IsProtectedFromTermination(target) || ProtectedApps.IsSelfProcess(-1, target, -1)) continue;
                if (RuleMatcher.IsGuiAppNormal(target)) continue;
                if (UsageLearner.IsCriticalPrivateName(target)) continue;

                AppUsageStats learnedStats = usageLearner != null ? usageLearner.GetStats(target) : null;
                if (learnedStats != null && UsageLearner.IsHeavyUserApp(learnedStats)) continue;

                bool alreadySet =
                    RuleMatcher.RuleMatches(target, rules.Efficiency) ||
                    RuleMatcher.RuleMatches(target, rules.AutoKillOnClose) ||
                    RuleMatcher.RuleMatches(target, rules.BanFromBackground) ||
                    RuleMatcher.RuleMatches(target, rules.Normal);
                if (alreadySet) continue;

                string resolvedPath = st.Path;
                if (pathOverrides != null)
                {
                    string ov;
                    if (pathOverrides.TryGetValue(target, out ov)) resolvedPath = ov;
                }
                if (string.IsNullOrEmpty(resolvedPath) || !File.Exists(resolvedPath)) continue;
                if (IsWindowsSystemPath(resolvedPath)) continue;

                string lowerNameAndPath = target + " " + resolvedPath.ToLowerInvariant();
                bool isMaint = ContainsAny(lowerNameAndPath, maintTokens);
                bool isHelper = !isMaint && ContainsAny(target, helperTokens);
                bool isHeavy = st.RamMb >= 40.0 || st.CpuPercent >= 0.5;

                if (!isMaint && !(isHelper && (st.RamMb >= 3.0 || st.CpuPercent >= 0.1)) && !isHeavy)
                {
                    continue;
                }

                QosTier tier = isMaint ? QosTier.Maintenance : QosTier.Background;
                bool defaultOn = isMaint || isHelper;
                string roleLabel = isMaint ? "background updater/telemetry worker"
                    : (isHelper ? "windowless helper/agent" : "windowless background process");
                string telemetry = Formatting.FormatMemoryValue(st.RamMb, false) + " RAM" +
                    (st.CpuPercent >= 0.1 ? (", " + Formatting.FormatCpuPercent(st.CpuPercent, true, true) + " CPU") : "") +
                    (st.ProcessCount > 1 ? (", " + st.ProcessCount.ToString() + " procs") : "");

                AppRecommendation rec = new AppRecommendation();
                rec.Target = target;
                rec.DisplayName = CleanDisplayName(st.DisplayName, target);
                rec.Category = isMaint ? "Maintenance" : (isHelper ? "Background Helper" : "Background App");
                rec.Tier = tier;
                rec.IsDynamicDetection = true;
                rec.RecommendedAction = RecommendationAction.Efficiency;
                rec.SelectedAction = RecommendationAction.Efficiency;
                rec.DefaultSelected = defaultOn;
                rec.IsSelected = defaultOn;
                rec.IsRunning = true;
                rec.RunningRamMb = Math.Round(st.RamMb, 1);
                rec.RunningCpuPercent = Math.Round(st.CpuPercent, 1);
                rec.SuggestedRamLimitMb = learnedStats != null ? UsageLearner.EstimateSufficientRamMb(learnedStats) : 0;
                rec.DetectedPath = Path.GetFullPath(resolvedPath);
                rec.ImpactScore = ComputeImpactScore(true, st.RamMb, st.CpuPercent, tier, defaultOn);
                rec.Reason = "Live-detected " + roleLabel + " (" + telemetry + ", no open window). Route to efficiency cores so active apps stay responsive.";
                rec.Caution = isMaint
                    ? "Safe & reversible. Re-enable normal priority if an update seems slow."
                    : "Non-destructive Efficiency mode throttling. Switch to Normal if background work feels slow.";
                detected.Add(rec);
            }
            return detected;
        }

        private static string CleanDisplayName(string rawDisplay, string fallbackTarget)
        {
            string s = !string.IsNullOrEmpty(rawDisplay) ? rawDisplay.Trim() : fallbackTarget;
            if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 4);
            return s;
        }

        private static List<AppRecommendation> BuildGuideTemplates()
        {
            List<AppRecommendation> list = new List<AppRecommendation>();

            // --- Section 2: Auto-kill on close (tray lingerers) ---
            Add(list, "discord", "Discord", "Chat", RecommendationAction.AutoKill, true,
                "Stays resident in the system tray with update helpers after closing.",
                "Don't force-close during active calls, streaming, or games.");
            Add(list, "spotify", "Spotify", "Media", RecommendationAction.AutoKill, true,
                "Stays in the system tray when closed.",
                "Background playback stops when the window closes.");
            Add(list, "steam", "Steam", "Gaming", RecommendationAction.AutoKill, true,
                "Keeps Steam client alive after closing the window.",
                "Avoid closing during game downloads or updates.");
            Add(list, "steamwebhelper", "Steam Web Helper", "Gaming", RecommendationAction.AutoKill, true,
                "Chromium helper processes left behind by Steam.",
                "Only safe when Steam is not actively downloading or gaming.");
            Add(list, "epicgameslauncher", "Epic Games Launcher", "Gaming", RecommendationAction.AutoKill, true,
                "Stays idle in the tray consuming RAM/GPU.",
                "Avoid closing during installs or updates.");
            Add(list, "epicwebhelper", "Epic Web Helper", "Gaming", RecommendationAction.AutoKill, true,
                "Chromium web helper spawned by Epic Games Launcher.",
                "Safe to end once the launcher window is closed.");
            Add(list, "riotclientservices", "Riot Client Services", "Gaming", RecommendationAction.AutoKill, true,
                "Continues running in background after closing Riot Client.",
                "Don't close while launching or updating a Riot game.");
            Add(list, "riot client", "Riot Client", "Gaming", RecommendationAction.AutoKill, true,
                "Lingers in background after closing the launcher.",
                "Keep running while updating or launching a Riot game.");
            Add(list, "battle.net", "Battle.net", "Gaming", RecommendationAction.AutoKill, true,
                "Keeps launcher helpers active after closing.",
                "Avoid closing during installs or updates.");
            Add(list, "ms-teams", "Microsoft Teams", "Chat", RecommendationAction.AutoKill, true,
                "Stays active in tray for calls/notifications.",
                "Quit only when not in meetings or expecting instant calls.");
            Add(list, "teams", "Microsoft Teams (Classic)", "Chat", RecommendationAction.AutoKill, true,
                "Background helper stays resident after closing.",
                "Quit only when not in meetings or expecting instant calls.");
            Add(list, "whatsapp", "WhatsApp Desktop", "Chat", RecommendationAction.AutoKill, true,
                "Stays in background for notifications after closing.",
                "Don't close during calls or file transfers.");
            Add(list, "telegram", "Telegram Desktop", "Chat", RecommendationAction.AutoKill, true,
                "Stays in tray after closing the main window.",
                "Don't close during active downloads or uploads.");
            Add(list, "phoneexperiencehost", "Phone Link", "Windows", RecommendationAction.AutoKill, true,
                "Runs in background even if you don't use Phone Link.",
                "Turns off phone notifications and photo sync until reopened.");
            Add(list, "ccxprocess", "Adobe CCXProcess", "Adobe", RecommendationAction.AutoKill, true,
                "Adobe background helper that lingers without open Adobe apps.",
                "May support Creative Cloud features while Adobe apps are open.");
            Add(list, "adobecollabsync", "Adobe Collab Sync", "Adobe", RecommendationAction.AutoKill, true,
                "Acrobat background collaboration sync helper.",
                "Don't terminate during active PDF collaboration or sync.");

            // --- Section 1: Efficiency mode (idle sync/overlay/optional apps) ---
            Add(list, "onedrive", "OneDrive", "Cloud Sync", RecommendationAction.Efficiency, true,
                "Routes idle sync activity to low-power cores without stopping backup.",
                "Only throttle when not performing heavy urgent uploads.");
            Add(list, "googledrivefs", "Google Drive", "Cloud Sync", RecommendationAction.Efficiency, true,
                "Keeps sync available at lower CPU priority when idle.",
                "Slows bulk syncs slightly while throttled.");
            Add(list, "dropbox", "Dropbox", "Cloud Sync", RecommendationAction.Efficiency, true,
                "Reduces background CPU wake-ups while keeping sync active.",
                "Slows bulk syncs slightly while throttled.");
            Add(list, "creative cloud", "Adobe Creative Cloud", "Adobe", RecommendationAction.Efficiency, true,
                "Lowers priority when no Adobe update or sync is active.",
                "Leave normal during large Adobe app updates.");
            Add(list, "widgets", "Windows Widgets", "Windows", RecommendationAction.Efficiency, true,
                "Clamps Widgets WebView2 background wake-ups.",
                "Prefer disabling Widgets in Taskbar Settings if unused.");
            Add(list, "gamebar", "Xbox Game Bar", "Gaming", RecommendationAction.Efficiency, true,
                "Reduces idle CPU priority when not capturing clips.",
                "Don't throttle while recording or streaming.");
            Add(list, "gamebarftserver", "Game Bar FT Server", "Gaming", RecommendationAction.Efficiency, true,
                "Background capture helper for Xbox Game Bar.",
                "Don't throttle while recording or streaming.");
            Add(list, "nvidia overlay", "NVIDIA Overlay", "Overlay", RecommendationAction.Efficiency, false,
                "Optional overlay helper; drivers (nvcontainer/NVDisplay) stay untouched.",
                "Disable in NVIDIA App instead if you never use ShadowPlay/overlay.");

            // --- Quarantine: optional background-only third-party updaters ---
            Add(list, "googleupdate", "Google Updater", "Updater", RecommendationAction.Quarantine, false,
                "Stops background Google updater checks when no window is open.",
                "Chrome won't auto-update in background (update manually in Chrome).");
            Add(list, "googleupdater", "Google Updater Helper", "Updater", RecommendationAction.Quarantine, false,
                "Stops lingering Google updater worker spawns.",
                "Re-enable briefly when updating Chrome.");
            Add(list, "edgeupdate", "Microsoft Edge Update", "Updater", RecommendationAction.Quarantine, false,
                "Prevents background Edge update polling.",
                "Update Edge manually if quarantined.");
            Add(list, "braveupdate", "Brave Update", "Updater", RecommendationAction.Quarantine, false,
                "Prevents background Brave update polling.",
                "Update Brave manually if quarantined.");
            Add(list, "adobegcclient", "Adobe Genuine Client", "Updater", RecommendationAction.Quarantine, false,
                "Background Adobe integrity checker.",
                "Optional; some Adobe installations expect it during updates.");
            Add(list, "agsservice", "Adobe Genuine Service", "Updater", RecommendationAction.Quarantine, false,
                "Background Adobe integrity service.",
                "Optional; may re-spawn with Creative Cloud updates.");

            // --- Optional vendor/OEM background helpers & crash handlers (Efficiency only, shown only if found) ---
            Add(list, "omeninstallmonitor", "HP Omen Install Monitor", "OEM Helper", RecommendationAction.Efficiency, true,
                "Lowers idle priority of HP Omen background monitor without breaking hardware features.",
                "Only shown when installed on this PC.");
            Add(list, "omencommandcenterbackground", "HP Omen Background", "OEM Helper", RecommendationAction.Efficiency, true,
                "Clamps background Omen worker CPU wake-ups while keeping fan/thermal app responsive.",
                "Do not auto-kill or quarantine Omen services.");
            Add(list, "hpcommrecovery", "HP Comm Recovery", "OEM Helper", RecommendationAction.Efficiency, true,
                "Optional HP background recovery helper.",
                "Safe to keep at Efficiency mode.");
            Add(list, "hptouchpoint", "HP Touchpoint Analytics", "OEM Helper", RecommendationAction.Efficiency, true,
                "Lowers background telemetry/analytics helper priority.",
                "Never disables core HP thermal or hotkey drivers.");
            Add(list, "hpdiags", "HP Diagnostics Helper", "OEM Helper", RecommendationAction.Efficiency, true,
                "Reduces idle CPU usage of HP diagnostics helpers.",
                "Runs normally when you open diagnostics.");
            Add(list, "crashhandler", "Background Crash Handler", "Updater", RecommendationAction.Efficiency, false,
                "Clamps idle crash-reporting helper processes.",
                "Only applies if a crash handler is present on this PC.");

            // --- Additional desktop apps & peripheral suites (background / tray policy) ---
            Add(list, "slack", "Slack", "Chat", RecommendationAction.AutoKill, false,
                "Electron chat client that keeps multiple helpers resident in the tray.",
                "Stops desktop notifications until you reopen Slack.");
            Add(list, "zoom", "Zoom Workplace", "Chat", RecommendationAction.AutoKill, true,
                "Lingers in the tray after leaving meetings.",
                "Don't close while in a meeting or waiting for a call.");
            Add(list, "notion", "Notion", "Productivity", RecommendationAction.Efficiency, false,
                "Electron desktop app; Efficiency mode lowers idle wake-ups without losing sync.",
                "Leave Normal if actively editing heavy databases.");
            Add(list, "obsidian", "Obsidian", "Productivity", RecommendationAction.Efficiency, false,
                "Electron note app; keeps background sync responsive on E-cores.",
                "No data loss; runs full speed when active.");
            Add(list, "eadesktop", "EA App", "Gaming", RecommendationAction.AutoKill, true,
                "Keeps EA launcher helpers alive after closing the window.",
                "Avoid closing during game downloads or updates.");
            Add(list, "upc", "Ubisoft Connect", "Gaming", RecommendationAction.AutoKill, true,
                "Remains running in the tray after closing the launcher.",
                "Avoid closing during installs or updates.");
            Add(list, "galaxyclient", "GOG Galaxy", "Gaming", RecommendationAction.AutoKill, true,
                "Keeps storefront workers open after closing.",
                "Avoid closing during downloads or cloud saves.");
            Add(list, "lghub_agent", "Logitech G HUB Agent", "Peripheral", RecommendationAction.Efficiency, true,
                "Routes peripheral background agent onto E-cores while keeping mouse/keyboard profiles working.",
                "Do not auto-kill or profiles may revert.");
            Add(list, "razer central", "Razer Central", "Peripheral", RecommendationAction.Efficiency, true,
                "Throttles idle Razer overlay/hub helpers while preserving device drivers.",
                "Leave drivers untouched.");

            return list;
        }

        private static string TryGetProcessPath(int pid)
        {
            // QueryFullProcessImageName works with PROCESS_QUERY_LIMITED_INFORMATION even on elevated processes.
            string limited = Win32Native.TryGetProcessImagePath(pid);
            if (!string.IsNullOrEmpty(limited)) return limited;
            try
            {
                using (Process p = Process.GetProcessById(pid))
                {
                    if (p.MainModule != null) return p.MainModule.FileName;
                }
            }
            catch { }
            return null;
        }

        private static Dictionary<string, string> CollectKnownInstallPaths()
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            // 1. App Paths registry entries
            ScanAppPathsKey(Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths", map);
            ScanAppPathsKey(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths", map);

            // 2. Uninstall registry DisplayIcon / InstallLocation hints
            ScanUninstallKey(Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", map);
            ScanUninstallKey(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", map);
            ScanUninstallKey(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall", map);

            return map;
        }

        private static void ScanAppPathsKey(RegistryKey root, string subKey, Dictionary<string, string> map)
        {
            try
            {
                using (RegistryKey key = root.OpenSubKey(subKey))
                {
                    if (key == null) return;
                    string[] names = key.GetSubKeyNames();
                    for (int i = 0; i < names.Length; i++)
                    {
                        string baseName = RuleMatcher.NormalizeRuleTarget(names[i]);
                        if (string.IsNullOrEmpty(baseName) || map.ContainsKey(baseName)) continue;
                        try
                        {
                            using (RegistryKey item = key.OpenSubKey(names[i]))
                            {
                                if (item == null) continue;
                                object val = item.GetValue(null);
                                string p = CleanExePath(val != null ? val.ToString() : null);
                                if (!string.IsNullOrEmpty(p) && File.Exists(p)) map[baseName] = p;
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
        }

        private static void ScanUninstallKey(RegistryKey root, string subKey, Dictionary<string, string> map)
        {
            try
            {
                using (RegistryKey key = root.OpenSubKey(subKey))
                {
                    if (key == null) return;
                    string[] names = key.GetSubKeyNames();
                    for (int i = 0; i < names.Length; i++)
                    {
                        try
                        {
                            using (RegistryKey item = key.OpenSubKey(names[i]))
                            {
                                if (item == null) continue;
                                object iconVal = item.GetValue("DisplayIcon");
                                string iconExe = CleanExePath(iconVal != null ? iconVal.ToString() : null);
                                if (!string.IsNullOrEmpty(iconExe) && iconExe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(iconExe))
                                {
                                    string bn = RuleMatcher.NormalizeRuleTarget(Path.GetFileName(iconExe));
                                    if (!string.IsNullOrEmpty(bn) && !map.ContainsKey(bn)) map[bn] = iconExe;
                                }

                                // Also check custom InstallLocation (handles apps installed on D:\, E:\, etc.)
                                object locVal = item.GetValue("InstallLocation");
                                string locDir = locVal != null ? locVal.ToString().Trim().Trim('"') : null;
                                if (!string.IsNullOrEmpty(locDir) && Directory.Exists(locDir))
                                {
                                    string[] exes = Directory.GetFiles(locDir, "*.exe", SearchOption.TopDirectoryOnly);
                                    for (int j = 0; j < exes.Length && j < 12; j++)
                                    {
                                        string bn = RuleMatcher.NormalizeRuleTarget(Path.GetFileName(exes[j]));
                                        if (!string.IsNullOrEmpty(bn) && !map.ContainsKey(bn))
                                        {
                                            map[bn] = exes[j];
                                        }
                                    }
                                }
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
        }

        private static string CleanExePath(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            string s = raw.Trim();
            int comma = s.IndexOf(',');
            if (comma > 0) s = s.Substring(0, comma).Trim();
            s = s.Trim('"');
            return s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? s : null;
        }

        private static string ResolveExeOnDisk(string target, Dictionary<string, string> registryMap)
        {
            string regPath;
            if (registryMap != null && registryMap.TryGetValue(target, out regPath) && File.Exists(regPath))
            {
                return regPath;
            }

            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            string winApps = Path.Combine(localApp, "Microsoft", "WindowsApps");

            List<string> candidates = new List<string>();
            if (target == "discord")
            {
                string glob = FindLatestVersionExe(Path.Combine(localApp, "Discord"), "app-*", "Discord.exe");
                if (glob != null) return glob;
            }
            else if (target == "spotify")
            {
                candidates.Add(Path.Combine(appData, "Spotify", "Spotify.exe"));
                candidates.Add(Path.Combine(winApps, "Spotify.exe"));
            }
            else if (target == "steam")
            {
                candidates.Add(Path.Combine(pf86, "Steam", "steam.exe"));
                candidates.Add(Path.Combine(pf, "Steam", "steam.exe"));
            }
            else if (target == "steamwebhelper")
            {
                candidates.Add(Path.Combine(pf86, "Steam", "bin", "cef", "cef.win7x64", "steamwebhelper.exe"));
                candidates.Add(Path.Combine(pf86, "Steam", "bin", "cef", "cef.win64", "steamwebhelper.exe"));
            }
            else if (target == "epicgameslauncher")
            {
                candidates.Add(Path.Combine(pf86, "Epic Games", "Launcher", "Portal", "Binaries", "Win64", "EpicGamesLauncher.exe"));
                candidates.Add(Path.Combine(pf, "Epic Games", "Launcher", "Portal", "Binaries", "Win64", "EpicGamesLauncher.exe"));
            }
            else if (target == "epicwebhelper")
            {
                candidates.Add(Path.Combine(pf86, "Epic Games", "Launcher", "Engine", "Binaries", "Win64", "EpicWebHelper.exe"));
                candidates.Add(Path.Combine(pf, "Epic Games", "Launcher", "Engine", "Binaries", "Win64", "EpicWebHelper.exe"));
            }
            else if (target == "riotclientservices")
            {
                candidates.Add(@"C:\Riot Games\Riot Client\RiotClientServices.exe");
            }
            else if (target == "riot client")
            {
                candidates.Add(@"C:\Riot Games\Riot Client\Riot Client.exe");
            }
            else if (target == "battle.net")
            {
                candidates.Add(Path.Combine(pf86, "Battle.net", "Battle.net.exe"));
                candidates.Add(Path.Combine(pf, "Battle.net", "Battle.net.exe"));
            }
            else if (target == "ms-teams")
            {
                candidates.Add(Path.Combine(winApps, "ms-teams.exe"));
            }
            else if (target == "teams")
            {
                candidates.Add(Path.Combine(localApp, "Microsoft", "Teams", "current", "Teams.exe"));
            }
            else if (target == "whatsapp")
            {
                candidates.Add(Path.Combine(winApps, "WhatsApp.exe"));
            }
            else if (target == "telegram")
            {
                candidates.Add(Path.Combine(appData, "Telegram Desktop", "Telegram.exe"));
                candidates.Add(Path.Combine(localApp, "Telegram Desktop", "Telegram.exe"));
            }
            else if (target == "phoneexperiencehost")
            {
                candidates.Add(Path.Combine(winApps, "PhoneExperienceHost.exe"));
            }
            else if (target == "onedrive")
            {
                candidates.Add(Path.Combine(localApp, "Microsoft", "OneDrive", "OneDrive.exe"));
                candidates.Add(Path.Combine(pf, "Microsoft OneDrive", "OneDrive.exe"));
                candidates.Add(Path.Combine(pf86, "Microsoft OneDrive", "OneDrive.exe"));
            }
            else if (target == "googledrivefs")
            {
                string glob = FindLatestVersionExe(Path.Combine(pf, "Google", "Drive File Stream"), "*", "GoogleDriveFS.exe");
                if (glob != null) return glob;
            }
            else if (target == "dropbox")
            {
                candidates.Add(Path.Combine(pf86, "Dropbox", "Client", "Dropbox.exe"));
                candidates.Add(Path.Combine(pf, "Dropbox", "Client", "Dropbox.exe"));
            }
            else if (target == "creative cloud")
            {
                candidates.Add(Path.Combine(pf, "Adobe", "Adobe Creative Cloud", "ACC", "Creative Cloud.exe"));
                candidates.Add(Path.Combine(pf86, "Adobe", "Adobe Creative Cloud", "ACC", "Creative Cloud.exe"));
            }
            else if (target == "ccxprocess")
            {
                candidates.Add(Path.Combine(pf86, "Adobe", "Adobe Creative Cloud Experience", "CCXProcess.exe"));
                candidates.Add(Path.Combine(pf, "Adobe", "Adobe Creative Cloud Experience", "CCXProcess.exe"));
            }
            else if (target == "adobecollabsync")
            {
                candidates.Add(Path.Combine(pf, "Adobe", "Acrobat DC", "Acrobat", "AdobeCollabSync.exe"));
                candidates.Add(Path.Combine(pf86, "Adobe", "Acrobat Reader DC", "Reader", "AdobeCollabSync.exe"));
            }
            else if (target == "adobegcclient")
            {
                candidates.Add(Path.Combine(pf86, "Common Files", "Adobe", "AdobeGCClient", "AdobeGCClient.exe"));
            }
            else if (target == "agsservice")
            {
                candidates.Add(Path.Combine(pf86, "Common Files", "Adobe", "AdobeGCClient", "AGSService.exe"));
            }
            else if (target == "nvidia overlay")
            {
                candidates.Add(Path.Combine(pf, "NVIDIA Corporation", "NVIDIA App", "CEF", "NVIDIA Overlay.exe"));
                candidates.Add(Path.Combine(pf, "NVIDIA Corporation", "NVIDIA GeForce Experience", "NVIDIA Overlay.exe"));
            }
            else if (target == "googleupdate")
            {
                candidates.Add(Path.Combine(pf86, "Google", "Update", "GoogleUpdate.exe"));
                candidates.Add(Path.Combine(pf, "Google", "Update", "GoogleUpdate.exe"));
            }
            else if (target == "googleupdater")
            {
                string glob = FindLatestVersionExe(Path.Combine(pf86, "Google", "GoogleUpdater"), "*", "updater.exe");
                if (glob != null) return glob;
            }
            else if (target == "edgeupdate")
            {
                candidates.Add(Path.Combine(pf86, "Microsoft", "EdgeUpdate", "MicrosoftEdgeUpdate.exe"));
            }
            else if (target == "braveupdate")
            {
                candidates.Add(Path.Combine(pf86, "BraveSoftware", "Update", "BraveUpdate.exe"));
            }
            else if (target == "widgets")
            {
                candidates.Add(Path.Combine(winApps, "Widgets.exe"));
            }
            else if (target == "gamebar")
            {
                candidates.Add(Path.Combine(winApps, "GameBar.exe"));
            }

            for (int i = 0; i < candidates.Count; i++)
            {
                try
                {
                    if (!string.IsNullOrEmpty(candidates[i]) && File.Exists(candidates[i]))
                    {
                        return candidates[i];
                    }
                }
                catch { }
            }
            return null;
        }

        private static int CompareVersionDirNames(string a, string b)
        {
            string na = Path.GetFileName(a ?? "");
            string nb = Path.GetFileName(b ?? "");
            string vaStr = na.StartsWith("app-", StringComparison.OrdinalIgnoreCase) ? na.Substring(4) : na;
            string vbStr = nb.StartsWith("app-", StringComparison.OrdinalIgnoreCase) ? nb.Substring(4) : nb;
            Version va, vb;
            if (Version.TryParse(vaStr, out va) && Version.TryParse(vbStr, out vb))
            {
                return va.CompareTo(vb);
            }
            return string.Compare(na, nb, StringComparison.OrdinalIgnoreCase);
        }

        private static string FindLatestVersionExe(string parentDir, string dirPattern, string exeName)
        {
            try
            {
                if (!Directory.Exists(parentDir)) return null;
                string[] dirs = Directory.GetDirectories(parentDir, dirPattern);
                Array.Sort(dirs, CompareVersionDirNames);
                for (int i = dirs.Length - 1; i >= 0; i--)
                {
                    string candidate = Path.Combine(dirs[i], exeName);
                    if (File.Exists(candidate)) return candidate;
                }
            }
            catch { }
            return null;
        }

        private static void Add(
            List<AppRecommendation> list,
            string target,
            string displayName,
            string category,
            RecommendationAction action,
            bool defaultSelected,
            string reason,
            string caution)
        {
            if ((action == RecommendationAction.AutoKill || action == RecommendationAction.Quarantine) &&
                ProtectedApps.IsProtectedFromTermination(target))
            {
                return;
            }
            if (action == RecommendationAction.Quarantine &&
                ProtectedApps.IsQuarantineBlockedBrowser(target))
            {
                return;
            }

            AppRecommendation r = new AppRecommendation();
            r.Target = RuleMatcher.NormalizeRuleTarget(target);
            r.DisplayName = displayName;
            r.Category = category;
            r.RecommendedAction = action;
            r.SelectedAction = action;
            r.DefaultSelected = defaultSelected;
            r.IsSelected = defaultSelected;
            r.Reason = reason;
            r.Caution = caution;
            list.Add(r);
        }

        public static List<SystemRecommendation> GetSystemRecommendations()
        {
            List<SystemRecommendation> list = new List<SystemRecommendation>();

            list.Add(new SystemRecommendation
            {
                Title = "Startup apps",
                Category = "Highest impact",
                SettingPath = "Settings \u2192 Apps \u2192 Startup",
                SettingUri = "ms-settings:startupapps",
                Advantage = "Fastest boot time and lowest idle RAM by stopping unused apps from auto-launching at sign-in.",
                Disadvantage = "Disabled apps won\u2019t run in the background or send notifications until you open them manually.",
                LeaveDefaultRecommended = false
            });

            list.Add(new SystemRecommendation
            {
                Title = "Windows Widgets",
                Category = "Optional feature",
                SettingPath = "Settings \u2192 Personalization \u2192 Taskbar \u2192 Widgets Off",
                SettingUri = "ms-settings:taskbar",
                Advantage = "Frees idle WebView2 memory and reduces background CPU wake-ups.",
                Disadvantage = "Hides the Widgets board and live weather/news panel on the taskbar.",
                LeaveDefaultRecommended = false
            });

            list.Add(new SystemRecommendation
            {
                Title = "Xbox Game Bar",
                Category = "Optional feature",
                SettingPath = "Settings \u2192 Gaming \u2192 Game Bar Off",
                SettingUri = "ms-settings:gaming-gamebar",
                Advantage = "Removes overlay hooks and background capture helpers when you don\u2019t record gameplay.",
                Disadvantage = "Disables Win+G overlay, instant replay clips, and built-in screen capture shortcuts.",
                LeaveDefaultRecommended = false
            });

            list.Add(new SystemRecommendation
            {
                Title = "Browser background mode",
                Category = "Browsers",
                SettingPath = "Chrome / Edge / Brave \u2192 Settings \u2192 System",
                SettingUri = "",
                Advantage = "Stops browsers from leaving helper processes resident after closing the last window.",
                Disadvantage = "Background extensions, web push alerts, and offline sync stop when the browser is closed.",
                LeaveDefaultRecommended = false
            });

            list.Add(new SystemRecommendation
            {
                Title = "Power mode (Best performance plugged in)",
                Category = "Responsiveness",
                SettingPath = "Settings \u2192 System \u2192 Power & battery",
                SettingUri = "ms-settings:powersleep",
                Advantage = "Prevents aggressive CPU throttling for noticeably snappier app switching and games.",
                Disadvantage = "More fan noise, higher temperatures, and faster battery drain if used unplugged.",
                LeaveDefaultRecommended = false
            });

            list.Add(new SystemRecommendation
            {
                Title = "SSD free space (keep 15\u201320% free)",
                Category = "Responsiveness",
                SettingPath = "Settings \u2192 System \u2192 Storage",
                SettingUri = "ms-settings:storagesense",
                Advantage = "Maintains healthy SSD write speeds, virtual memory paging, and faster Windows updates.",
                Disadvantage = "Requires uninstalling unused apps/games or moving large files off the OS drive.",
                LeaveDefaultRecommended = false
            });

            list.Add(new SystemRecommendation
            {
                Title = "Core Windows & HP/NVIDIA services (Leave default)",
                Category = "Do not disable",
                SettingPath = "Windows Update, Defender, Audio, DHCP/DNS/WLAN, RPC, WMI, DWM, HP Thermal/Fan, NVIDIA Drivers",
                SettingUri = "",
                Advantage = "Keeping defaults guarantees security, updates, audio, Wi-Fi, proper cooling/fan curves, and GPU stability.",
                Disadvantage = "Disabling these yields almost no real speed gain and risks crashes, broken search, overheating, or lost network.",
                LeaveDefaultRecommended = true
            });

            list.Add(new SystemRecommendation
            {
                Title = "Background app permissions",
                Category = "Power & priority",
                SettingPath = "Settings \u2192 Apps \u2192 Installed apps \u2192 Advanced options \u2192 Power optimized",
                SettingUri = "ms-settings:appsfeatures",
                Advantage = "Lets Windows suspend Store/MSIX apps when minimized to save battery and memory.",
                Disadvantage = "Suspended apps pause live notifications and background sync until brought back into focus.",
                LeaveDefaultRecommended = false
            });

            list.Add(new SystemRecommendation
            {
                Title = "Power mode (Best power efficiency on battery)",
                Category = "Power & priority",
                SettingPath = "Settings \u2192 System \u2192 Power & battery",
                SettingUri = "ms-settings:powersleep",
                Advantage = "Biases background tasks to E-cores and lowers fan noise on battery — pair with Best performance while plugged in.",
                Disadvantage = "Slightly lower peak burst speed while unplugged.",
                LeaveDefaultRecommended = false
            });

            list.Add(new SystemRecommendation
            {
                Title = "Optional Windows services (SysMain, Search, Print Spooler, Bluetooth)",
                Category = "Leave default unless unused",
                SettingPath = "Settings / services.msc (avoid debloat scripts)",
                SettingUri = "",
                Advantage = "Turning off Print Spooler (never print) or Bluetooth (no BT devices) slightly trims background footprint.",
                Disadvantage = "Disabling Windows Search slows Start/File Explorer search; disabling SysMain has mixed results on modern SSDs.",
                LeaveDefaultRecommended = true
            });

            return list;
        }

        public static ActionResult ApplyBatch(
            List<AppRecommendation> selectedItems,
            RulesStore rulesStore,
            PolicyEnforcer enforcer,
            List<ProcessEntry> liveProcesses,
            Dictionary<int, List<ServiceEntry>> servicesByPid,
            out RuleSet previousRulesSnapshot,
            out int appliedCount)
        {
            previousRulesSnapshot = rulesStore.Load().Clone();
            appliedCount = 0;
            ActionResult res = new ActionResult();

            if (selectedItems == null || selectedItems.Count == 0)
            {
                res.Message = "No recommendations selected.";
                return res;
            }

            List<AppRecommendation> toApply = new List<AppRecommendation>();
            for (int i = 0; i < selectedItems.Count; i++)
            {
                AppRecommendation rec = selectedItems[i];
                if (rec == null || !rec.IsSelected || rec.SelectedAction == RecommendationAction.Skip) continue;

                // Hard gate: only apply if CoreHush knows a verified existing path on this PC.
                if (!rec.IsInstalledOnSystem) continue;

                string target = RuleMatcher.NormalizeRuleTarget(rec.Target);
                if (string.IsNullOrEmpty(target)) continue;
                if ((rec.SelectedAction == RecommendationAction.AutoKill || rec.SelectedAction == RecommendationAction.Quarantine) &&
                    ProtectedApps.IsProtectedFromTermination(target))
                {
                    continue;
                }
                if (rec.SelectedAction == RecommendationAction.Quarantine &&
                    ProtectedApps.IsQuarantineBlockedBrowser(target))
                {
                    continue;
                }
                toApply.Add(rec);
            }

            if (toApply.Count == 0)
            {
                res.Message = "No verified installed recommendations selected to apply.";
                return res;
            }

            string err;
            bool ok = rulesStore.TryMutate(delegate(RuleSet rules)
            {
                for (int i = 0; i < toApply.Count; i++)
                {
                    AppRecommendation rec = toApply[i];
                    string target = RuleMatcher.NormalizeRuleTarget(rec.Target);
                    if (rec.SelectedAction == RecommendationAction.Efficiency)
                    {
                        rules.Normal = RuleMatcher.StripMatching(rules.Normal, target);
                        if (!rules.Efficiency.Contains(target)) rules.Efficiency.Add(target);
                    }
                    else if (rec.SelectedAction == RecommendationAction.AutoKill)
                    {
                        if (!rules.AutoKillOnClose.Contains(target)) rules.AutoKillOnClose.Add(target);
                    }
                    else if (rec.SelectedAction == RecommendationAction.Quarantine)
                    {
                        if (!rules.BanFromBackground.Contains(target)) rules.BanFromBackground.Add(target);
                    }
                }
            }, out err);

            if (!ok)
            {
                res.Message = "Could not save recommendations: " + err;
                return res;
            }

            appliedCount = toApply.Count;

            if (enforcer != null && liveProcesses != null)
            {
                for (int i = 0; i < toApply.Count; i++)
                {
                    if (toApply[i].SelectedAction == RecommendationAction.Efficiency)
                    {
                        enforcer.ApplyEcoQoSToTarget(toApply[i].Target, true, liveProcesses, servicesByPid);
                    }
                }
            }

            WatcherClient.SignalReloadAsync();

            res.Success = true;
            res.Message = "Applied " + appliedCount.ToString() + (appliedCount == 1 ? " recommendation." : " recommendations.");
            return res;
        }
    }
}
