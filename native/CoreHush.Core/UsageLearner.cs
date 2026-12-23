using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace CoreHush.Core
{
    // Per-app streaming statistics (O(1) memory per app: Welford variance + EMA CPU + online P95 + focus/ghost timers).
    public sealed class AppUsageStats
    {
        public string Target { get; set; }
        public string DisplayName { get; set; }
        public string LastPath { get; set; }
        public double ForegroundSeconds { get; set; }
        public double OpenUnfocusedSeconds { get; set; }
        public double BackgroundGhostSeconds { get; set; }
        public int GhostCloseCount { get; set; }
        public int FocusSessionCount { get; set; }
        public int SampleCount { get; set; }
        public int RamSampleCount { get; set; }
        public double RamMeanMb { get; set; }
        public double RamM2 { get; set; }
        public double RamP95Mb { get; set; }
        public double RamPeakMb { get; set; }
        public double CpuEma { get; set; }
        public long LastSeenUtcTicks { get; set; }
        public long LastGhostUtcTicks { get; set; }

        [ScriptIgnore]
        public double TotalObservedSeconds
        {
            get { return ForegroundSeconds + OpenUnfocusedSeconds + BackgroundGhostSeconds; }
        }

        [ScriptIgnore]
        public double ActiveRatio
        {
            get
            {
                double total = TotalObservedSeconds;
                if (total <= 0.001) return 0.0;
                return ForegroundSeconds / total;
            }
        }

        [ScriptIgnore]
        public double RamStdDevMb
        {
            get
            {
                if (RamSampleCount < 2) return 0.0;
                double v = RamM2 / (RamSampleCount - 1);
                return v > 0.0 ? Math.Sqrt(v) : 0.0;
            }
        }

        public AppUsageStats Clone()
        {
            AppUsageStats c = new AppUsageStats();
            c.Target = Target;
            c.DisplayName = DisplayName;
            c.LastPath = LastPath;
            c.ForegroundSeconds = ForegroundSeconds;
            c.OpenUnfocusedSeconds = OpenUnfocusedSeconds;
            c.BackgroundGhostSeconds = BackgroundGhostSeconds;
            c.GhostCloseCount = GhostCloseCount;
            c.FocusSessionCount = FocusSessionCount;
            c.SampleCount = SampleCount;
            c.RamSampleCount = RamSampleCount;
            c.RamMeanMb = RamMeanMb;
            c.RamM2 = RamM2;
            c.RamP95Mb = RamP95Mb;
            c.RamPeakMb = RamPeakMb;
            c.CpuEma = CpuEma;
            c.LastSeenUtcTicks = LastSeenUtcTicks;
            c.LastGhostUtcTicks = LastGhostUtcTicks;
            return c;
        }
    }

    public sealed class UsageModelFile
    {
        public int Version { get; set; }
        public List<AppUsageStats> Apps { get; set; }
    }

    // Lightweight, zero-dependency backend usage learner (capped at 512 apps, ~260 KB typical RAM).
    public sealed class UsageLearner
    {
        public const int MaxTrackedApps = 512;
        public const int MinSamplesForRec = 20;
        public const double MinSecondsForRec = 120.0;
        public const int MinRamSamplesForLimit = 30;
        public const double SaveIntervalSeconds = 60.0;
        private const int GhostDebounceWindowTicks = 2; // Window must stay open >=2 ticks before close counts
        private const int GhostDebounceClosedTicks = 2; // Must stay closed >=2 ticks while alive to count

        private static readonly string[] CriticalPrivateTokens = new string[]
        {
            "vpn", "wireguard", "tailscale", "openvpn", "keepass", "bitwarden", "1password",
            "syncthing", "backup", "postgres", "mysqld", "mongod", "redis", "voicemeeter", "equalizer"
        };

        private readonly object _sync = new object();
        private readonly object _saveSync = new object();
        private readonly string _modelPath;
        private readonly Dictionary<string, AppUsageStats> _stats = new Dictionary<string, AppUsageStats>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _openStreak = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _closedAfterOpenStreak = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _failedPathLookups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _prevFocused = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private bool _dirty;
        private DateTime _lastSaveUtc = DateTime.UtcNow;

        private sealed class GroupTick
        {
            public string Target;
            public string DisplayName;
            public double RamMb;
            public double CpuPct;
            public bool HasWindow;
            public bool IsFocused;
            public bool AnyService;
            public bool AnySharedSvchost;
            public int SamplePid;
        }

        public string ModelPath { get { return _modelPath; } }

        public int TrackedAppCount
        {
            get { lock (_sync) { return _stats.Count; } }
        }

        public UsageLearner(string baseDir)
        {
            string dataDir = Environment.GetEnvironmentVariable("EH_DATA_DIR");
            if (!string.IsNullOrEmpty(dataDir))
            {
                _modelPath = Path.Combine(Path.GetFullPath(dataDir), "usage-model.json");
            }
            else
            {
                string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                _modelPath = Path.Combine(localAppData, "AutoEfficiencyWatcher", "usage-model.json");
            }
            LoadInternal();
        }

        public void Load()
        {
            lock (_sync)
            {
                LoadInternal();
            }
        }

        private static double CleanNonNeg(double v)
        {
            return (double.IsNaN(v) || double.IsInfinity(v) || v < 0.0) ? 0.0 : v;
        }

        private void LoadInternal()
        {
            _stats.Clear();
            _openStreak.Clear();
            _closedAfterOpenStreak.Clear();
            _prevFocused.Clear();
            _failedPathLookups.Clear();
            _dirty = false;
            try
            {
                if (!File.Exists(_modelPath)) return;
                string json = File.ReadAllText(_modelPath, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(json)) return;
                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = 2 * 1024 * 1024;
                UsageModelFile file = ser.Deserialize<UsageModelFile>(json);
                if (file == null || file.Apps == null) return;
                for (int i = 0; i < file.Apps.Count && _stats.Count < MaxTrackedApps; i++)
                {
                    AppUsageStats s = file.Apps[i];
                    if (s == null || string.IsNullOrEmpty(s.Target)) continue;
                    string norm = RuleMatcher.NormalizeRuleTarget(s.Target);
                    if (string.IsNullOrEmpty(norm)) continue;
                    if (ProtectedApps.IsProtectedFromTermination(norm) || ProtectedApps.IsSelfProcess(-1, norm, -1)) continue;
                    s.Target = norm;
                    s.ForegroundSeconds = CleanNonNeg(s.ForegroundSeconds);
                    s.OpenUnfocusedSeconds = CleanNonNeg(s.OpenUnfocusedSeconds);
                    s.BackgroundGhostSeconds = CleanNonNeg(s.BackgroundGhostSeconds);
                    s.RamMeanMb = CleanNonNeg(s.RamMeanMb);
                    s.RamM2 = CleanNonNeg(s.RamM2);
                    s.RamP95Mb = CleanNonNeg(s.RamP95Mb);
                    s.RamPeakMb = CleanNonNeg(s.RamPeakMb);
                    s.CpuEma = Math.Min(100.0, CleanNonNeg(s.CpuEma));
                    if (s.SampleCount < 0) s.SampleCount = 0;
                    if (s.RamSampleCount < 0) s.RamSampleCount = 0;
                    if (s.GhostCloseCount < 0) s.GhostCloseCount = 0;
                    _stats[norm] = s;
                }
            }
            catch
            {
                _stats.Clear();
            }
        }

        public bool SaveIfDue(bool force)
        {
            // Serialize concurrent saves (sampler thread vs window close) so temp files never collide.
            lock (_saveSync)
            {
                List<AppUsageStats> snapshot = null;
                lock (_sync)
                {
                    if (!_dirty) return false;
                    if (!force && (DateTime.UtcNow - _lastSaveUtc).TotalSeconds < SaveIntervalSeconds) return false;
                    snapshot = new List<AppUsageStats>(_stats.Count);
                    foreach (AppUsageStats s in _stats.Values) snapshot.Add(s.Clone());
                    _dirty = false;
                    _lastSaveUtc = DateTime.UtcNow;
                }
                return WriteAtomicModel(snapshot);
            }
        }

        private bool WriteAtomicModel(List<AppUsageStats> apps)
        {
            string tmp = null;
            try
            {
                string dir = Path.GetDirectoryName(_modelPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                UsageModelFile file = new UsageModelFile { Version = 1, Apps = apps };
                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = 2 * 1024 * 1024;
                string json = ser.Serialize(file);
                tmp = _modelPath + ".tmp." + System.Diagnostics.Process.GetCurrentProcess().Id.ToString() + "." + Thread.CurrentThread.ManagedThreadId.ToString();
                File.WriteAllText(tmp, json, new UTF8Encoding(false));
                if (File.Exists(_modelPath))
                {
                    string bak = _modelPath + ".bak";
                    try { File.Replace(tmp, _modelPath, bak, true); }
                    catch
                    {
                        File.Copy(_modelPath, bak, true);
                        File.Delete(_modelPath);
                        try { File.Move(tmp, _modelPath); }
                        catch
                        {
                            if (File.Exists(bak) && !File.Exists(_modelPath))
                            {
                                try { File.Copy(bak, _modelPath, true); } catch { }
                            }
                            throw;
                        }
                    }
                }
                else
                {
                    File.Move(tmp, _modelPath);
                }
                return true;
            }
            catch
            {
                if (!string.IsNullOrEmpty(tmp))
                {
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                }
                lock (_sync) { _dirty = true; }
                return false;
            }
        }

        public static bool IsCriticalPrivateName(string target)
        {
            if (string.IsNullOrEmpty(target)) return false;
            for (int i = 0; i < CriticalPrivateTokens.Length; i++)
            {
                if (target.IndexOf(CriticalPrivateTokens[i], StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        // Observes one backend telemetry tick (never touches UI thread).
        public void Observe(Snapshot snap, int foregroundPid, double dtSeconds)
        {
            if (snap == null || snap.Processes == null || snap.Processes.Count == 0) return;
            ObserveProcesses(snap.Processes, foregroundPid, dtSeconds, DateTime.UtcNow.Ticks, true);
        }

        public void ObserveProcesses(
            List<ProcessEntry> processes,
            int foregroundPid,
            double dtSeconds,
            long utcNowTicks,
            bool resolvePaths)
        {
            if (processes == null || processes.Count == 0) return;
            double dt = Math.Max(0.5, Math.Min(10.0, double.IsNaN(dtSeconds) || double.IsInfinity(dtSeconds) ? 2.0 : dtSeconds));
            bool screenLockedOrNoFocus = (resolvePaths && foregroundPid <= 0);

            Dictionary<string, GroupTick> groups = new Dictionary<string, GroupTick>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < processes.Count; i++)
            {
                ProcessEntry p = processes[i];
                if (p == null || !p.IsRunning) continue;
                string bn = RuleMatcher.NormalizeRuleTarget(p.BaseName);
                if (string.IsNullOrEmpty(bn)) continue;
                if (ProtectedApps.IsSelfProcess(p.Pid, bn, -1)) continue;

                GroupTick gt;
                if (!groups.TryGetValue(bn, out gt))
                {
                    gt = new GroupTick();
                    gt.Target = bn;
                    gt.DisplayName = !string.IsNullOrEmpty(p.DisplayName) ? p.DisplayName : bn;
                    gt.SamplePid = p.Pid;
                    groups[bn] = gt;
                }
                gt.RamMb += CleanNonNeg(p.RamMb);
                gt.CpuPct += CleanNonNeg(p.CpuPercent);
                if (p.HasWindow || !string.IsNullOrEmpty(p.WindowTitle)) gt.HasWindow = true;
                if (foregroundPid > 0 && p.Pid == foregroundPid) gt.IsFocused = true;
                if (p.IsService) gt.AnyService = true;
                if (string.Equals(bn, "svchost", StringComparison.OrdinalIgnoreCase)) gt.AnySharedSvchost = true;
            }

            // Resolve missing exe paths OUTSIDE lock so sleeping disks never stall the UI thread.
            Dictionary<string, string> newlyResolvedPaths = null;
            if (resolvePaths)
            {
                List<KeyValuePair<string, int>> toResolve = new List<KeyValuePair<string, int>>();
                lock (_sync)
                {
                    foreach (KeyValuePair<string, GroupTick> kvp in groups)
                    {
                        GroupTick gt = kvp.Value;
                        if (gt.AnyService || gt.AnySharedSvchost || gt.SamplePid <= 0) continue;
                        if (ProtectedApps.IsProtectedFromTermination(gt.Target)) continue;
                        AppUsageStats existing;
                        if (_stats.TryGetValue(gt.Target, out existing) && !string.IsNullOrEmpty(existing.LastPath)) continue;
                        if (_failedPathLookups.Contains(gt.Target)) continue;
                        toResolve.Add(new KeyValuePair<string, int>(gt.Target, gt.SamplePid));
                    }
                }
                if (toResolve.Count > 0)
                {
                    newlyResolvedPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    List<string> failed = new List<string>();
                    for (int i = 0; i < toResolve.Count; i++)
                    {
                        string p = Win32Native.TryGetProcessImagePath(toResolve[i].Value);
                        if (!string.IsNullOrEmpty(p) && File.Exists(p)) newlyResolvedPaths[toResolve[i].Key] = p;
                        else failed.Add(toResolve[i].Key);
                    }
                    if (failed.Count > 0)
                    {
                        lock (_sync)
                        {
                            for (int i = 0; i < failed.Count; i++) _failedPathLookups.Add(failed[i]);
                        }
                    }
                }
            }

            lock (_sync)
            {
                HashSet<string> nowFocused = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (KeyValuePair<string, GroupTick> kvp in groups)
                {
                    GroupTick gt = kvp.Value;
                    // Evict any entry that turned out to be a Windows service (e.g. tick-1 before WMI finished) or OS core.
                    if (gt.AnyService || gt.AnySharedSvchost || ProtectedApps.IsProtectedFromTermination(gt.Target))
                    {
                        if (_stats.Remove(gt.Target)) _dirty = true;
                        _openStreak.Remove(gt.Target);
                        _closedAfterOpenStreak.Remove(gt.Target);
                        continue;
                    }

                    AppUsageStats st;
                    if (!_stats.TryGetValue(gt.Target, out st))
                    {
                        if (_stats.Count >= MaxTrackedApps) EvictLowestValueApp(utcNowTicks);
                        st = new AppUsageStats();
                        st.Target = gt.Target;
                        st.DisplayName = gt.DisplayName;
                        _stats[gt.Target] = st;
                    }
                    else if (!string.IsNullOrEmpty(gt.DisplayName) && string.IsNullOrEmpty(st.DisplayName))
                    {
                        st.DisplayName = gt.DisplayName;
                    }

                    if (newlyResolvedPaths != null && string.IsNullOrEmpty(st.LastPath))
                    {
                        string rp;
                        if (newlyResolvedPaths.TryGetValue(gt.Target, out rp)) st.LastPath = rp;
                    }

                    // Don't accrue unfocused/ghost idle time while screen is locked / UAC secure desktop.
                    if (!screenLockedOrNoFocus)
                    {
                        if (gt.IsFocused)
                        {
                            st.ForegroundSeconds += dt;
                            nowFocused.Add(gt.Target);
                            if (!_prevFocused.Contains(gt.Target)) st.FocusSessionCount++;
                        }
                        else if (gt.HasWindow)
                        {
                            st.OpenUnfocusedSeconds += dt;
                        }
                        else
                        {
                            st.BackgroundGhostSeconds += dt;
                        }
                    }

                    // Debounced window-close linger detection (avoids splash screen / title-flicker false positives).
                    if (gt.HasWindow)
                    {
                        int os;
                        _openStreak.TryGetValue(gt.Target, out os);
                        _openStreak[gt.Target] = Math.Min(1000, os + 1);
                        _closedAfterOpenStreak.Remove(gt.Target);
                    }
                    else
                    {
                        int os;
                        if (_openStreak.TryGetValue(gt.Target, out os) && os >= GhostDebounceWindowTicks)
                        {
                            int cs;
                            _closedAfterOpenStreak.TryGetValue(gt.Target, out cs);
                            cs++;
                            if (cs >= GhostDebounceClosedTicks)
                            {
                                st.GhostCloseCount++;
                                st.LastGhostUtcTicks = utcNowTicks;
                                _openStreak.Remove(gt.Target);
                                _closedAfterOpenStreak.Remove(gt.Target);
                            }
                            else
                            {
                                _closedAfterOpenStreak[gt.Target] = cs;
                            }
                        }
                    }

                    st.SampleCount++;
                    st.LastSeenUtcTicks = utcNowTicks;

                    // Online Welford RAM distribution (O(1) memory, numerically stable)
                    if (gt.RamMb > 0.0)
                    {
                        st.RamSampleCount++;
                        double delta = gt.RamMb - st.RamMeanMb;
                        st.RamMeanMb += delta / st.RamSampleCount;
                        double delta2 = gt.RamMb - st.RamMeanMb;
                        st.RamM2 += delta * delta2;
                        if (gt.RamMb > st.RamPeakMb) st.RamPeakMb = gt.RamMb;

                        // Online P95 quantile tracker (clamped <= peak in early cold-start samples)
                        if (st.RamSampleCount == 1)
                        {
                            st.RamP95Mb = gt.RamMb;
                        }
                        else
                        {
                            double step = Math.Max(0.5, st.RamP95Mb * 0.02);
                            st.RamP95Mb += gt.RamMb > st.RamP95Mb ? (step * 0.95) : (-step * 0.05);
                            if (st.RamP95Mb < 0.0) st.RamP95Mb = 0.0;
                            if (st.RamSampleCount <= 10 && st.RamP95Mb > st.RamPeakMb) st.RamP95Mb = st.RamPeakMb;
                        }
                    }

                    double cpuClamped = Math.Max(0.0, Math.Min(100.0, gt.CpuPct));
                    st.CpuEma = st.SampleCount == 1 ? cpuClamped : (st.CpuEma * 0.85 + cpuClamped * 0.15);
                    _dirty = true;
                }

                // Clear window-close streaks for exited apps so normal relaunches never count as ghost closes.
                if (_openStreak.Count > 0)
                {
                    List<string> exited = new List<string>();
                    foreach (string k in _openStreak.Keys)
                    {
                        if (!groups.ContainsKey(k)) exited.Add(k);
                    }
                    for (int i = 0; i < exited.Count; i++)
                    {
                        _openStreak.Remove(exited[i]);
                        _closedAfterOpenStreak.Remove(exited[i]);
                    }
                }

                _prevFocused.Clear();
                foreach (string f in nowFocused) _prevFocused.Add(f);
            }
        }

        private void EvictLowestValueApp(long utcNowTicks)
        {
            string victim = null;
            double bestScore = double.MaxValue;
            foreach (KeyValuePair<string, AppUsageStats> kvp in _stats)
            {
                AppUsageStats s = kvp.Value;
                double ageDays = Math.Max(0.0, (utcNowTicks - s.LastSeenUtcTicks) / (double)TimeSpan.TicksPerDay);
                // Protect recently active apps while aging out stale entries smoothly.
                double recencyBoost = ageDays < 1.0 ? 300.0 : 0.0;
                double total = double.IsNaN(s.TotalObservedSeconds) ? 0.0 : s.TotalObservedSeconds;
                double score = (total + recencyBoost) / (1.0 + ageDays * 2.0);
                if (score < bestScore)
                {
                    bestScore = score;
                    victim = kvp.Key;
                }
            }
            if (victim != null)
            {
                _stats.Remove(victim);
                _openStreak.Remove(victim);
                _closedAfterOpenStreak.Remove(victim);
                _failedPathLookups.Remove(victim);
            }
        }

        public AppUsageStats GetStats(string rawTarget)
        {
            string norm = RuleMatcher.NormalizeRuleTarget(rawTarget);
            if (string.IsNullOrEmpty(norm)) return null;
            lock (_sync)
            {
                AppUsageStats s;
                return _stats.TryGetValue(norm, out s) ? s.Clone() : null;
            }
        }

        public static bool IsHeavyUserApp(AppUsageStats s)
        {
            if (s == null) return false;
            if (s.ActiveRatio >= 0.35 && s.ForegroundSeconds >= 60.0) return true;
            if (s.ForegroundSeconds >= 600.0 && s.ActiveRatio >= 0.20) return true;
            return false;
        }

        // Estimates generous sufficient RAM limit from learned distribution + peak (returns 0 if insufficient data).
        public static int EstimateSufficientRamMb(AppUsageStats s)
        {
            if (s == null || s.RamSampleCount < MinRamSamplesForLimit) return 0;
            double spread = Math.Max(Math.Max(s.RamP95Mb, s.RamMeanMb + 2.0 * s.RamStdDevMb), s.RamPeakMb * 0.90);
            if (spread < 48.0) return 0;
            double withHeadroom = spread * 1.25;
            double step = withHeadroom >= 2048.0 ? 256.0 : (withHeadroom >= 1024.0 ? 128.0 : 64.0);
            int rounded = (int)(Math.Ceiling(withHeadroom / step) * step);
            return Math.Max(128, rounded);
        }

        public static string FormatShortDuration(double seconds)
        {
            if (seconds < 60.0) return ((int)Math.Round(Math.Max(0.0, seconds))).ToString(CultureInfo.InvariantCulture) + "s";
            if (seconds < 3600.0) return ((int)Math.Round(seconds / 60.0)).ToString(CultureInfo.InvariantCulture) + "m";
            return (seconds / 3600.0).ToString("0.0", CultureInfo.InvariantCulture) + "h";
        }

        public string FormatUsageSummary(string rawTarget)
        {
            AppUsageStats s = GetStats(rawTarget);
            if (s == null || s.TotalObservedSeconds < 10.0) return "";
            int activePct = (int)Math.Round(s.ActiveRatio * 100.0);
            string baseText = "Usage: " + activePct.ToString(CultureInfo.InvariantCulture) + "% active \u00B7 "
                + FormatShortDuration(s.ForegroundSeconds) + " focus \u00B7 "
                + FormatShortDuration(s.OpenUnfocusedSeconds + s.BackgroundGhostSeconds) + " idle";
            int ramSug = EstimateSufficientRamMb(s);
            if (ramSug > 0) baseText += " \u00B7 Sufficient RAM ~" + Formatting.FormatLimitValue(ramSug);
            return baseText;
        }

        public List<AppRecommendation> BuildLearnedRecommendations(
            HashSet<string> excludedTargets,
            RuleSet rules,
            Dictionary<string, string> pathOverrides,
            string currentFocusedTarget)
        {
            return BuildLearnedRecommendations(excludedTargets, rules, pathOverrides, currentFocusedTarget, null);
        }

        public List<AppRecommendation> BuildLearnedRecommendations(
            HashSet<string> excludedTargets,
            RuleSet rules,
            Dictionary<string, string> pathOverrides,
            string currentFocusedTarget,
            HashSet<string> currentlyRunningTargets)
        {
            List<AppRecommendation> results = new List<AppRecommendation>();
            List<AppUsageStats> snapshot;
            lock (_sync)
            {
                snapshot = new List<AppUsageStats>(_stats.Count);
                foreach (AppUsageStats s in _stats.Values) snapshot.Add(s.Clone());
            }

            string focusedNorm = RuleMatcher.NormalizeRuleTarget(currentFocusedTarget);
            for (int i = 0; i < snapshot.Count; i++)
            {
                AppUsageStats s = snapshot[i];
                if (s.SampleCount < MinSamplesForRec || s.TotalObservedSeconds < MinSecondsForRec) continue;
                if (excludedTargets != null && excludedTargets.Contains(s.Target)) continue;
                if (!string.IsNullOrEmpty(focusedNorm) && string.Equals(s.Target, focusedNorm, StringComparison.OrdinalIgnoreCase)) continue;
                if (IsHeavyUserApp(s)) continue;
                if (IsCriticalPrivateName(s.Target)) continue;

                if (ProtectedApps.IsProtectedFromTermination(s.Target) || ProtectedApps.IsSelfProcess(-1, s.Target, -1)) continue;
                if (RuleMatcher.IsGuiAppNormal(s.Target)) continue;

                if (rules != null && (
                    RuleMatcher.RuleMatches(s.Target, rules.Efficiency) ||
                    RuleMatcher.RuleMatches(s.Target, rules.AutoKillOnClose) ||
                    RuleMatcher.RuleMatches(s.Target, rules.BanFromBackground) ||
                    RuleMatcher.RuleMatches(s.Target, rules.Normal)))
                {
                    continue;
                }

                string path = s.LastPath;
                if (pathOverrides != null)
                {
                    string ov;
                    if (pathOverrides.TryGetValue(s.Target, out ov)) path = ov;
                }
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) continue;
                if (Recommendations.IsProtectedSystemPath(path)) continue;

                bool isRunningNow = currentlyRunningTargets == null || currentlyRunningTargets.Contains(s.Target);
                int activePct = (int)Math.Round(s.ActiveRatio * 100.0);
                int ramLimit = EstimateSufficientRamMb(s);

                // Case 1: App window closed while process kept lingering in the background (and rarely focused).
                if ((s.GhostCloseCount >= 2 || (s.GhostCloseCount >= 1 && s.BackgroundGhostSeconds >= 90.0)) &&
                    s.ActiveRatio < 0.15 && s.BackgroundGhostSeconds >= 60.0 && s.RamMeanMb >= 10.0)
                {
                    results.Add(new AppRecommendation
                    {
                        Target = s.Target,
                        DisplayName = CleanName(s.DisplayName, s.Target),
                        Category = "Learned \u00B7 Private",
                        Tier = QosTier.TrayApp,
                        IsDynamicDetection = true,
                        IsRunning = isRunningNow,
                        RunningRamMb = Math.Round(s.RamMeanMb, 1),
                        RunningCpuPercent = Math.Round(s.CpuEma, 1),
                        SuggestedRamLimitMb = ramLimit,
                        DetectedPath = Path.GetFullPath(path),
                        RecommendedAction = RecommendationAction.AutoKill,
                        SelectedAction = RecommendationAction.AutoKill,
                        DefaultSelected = false,
                        IsSelected = false,
                        ImpactScore = Math.Max(20, Math.Min(95, (int)Math.Round(30 + s.GhostCloseCount * 10 + Math.Min(35, s.RamMeanMb / 8.0)))),
                        Reason = "Learned from " + FormatShortDuration(s.TotalObservedSeconds) + " observation: closed window "
                            + s.GhostCloseCount.ToString() + "\u00D7 while lingering in background (~"
                            + Formatting.FormatMemoryValue(s.RamMeanMb, false) + " avg, active " + activePct.ToString() + "% of time).",
                        Caution = "Only recommended because you rarely focus it after closing. Review before enabling."
                    });
                    continue;
                }

                // Case 2: Open for a long time, barely focused (<8% active)
                if ((s.OpenUnfocusedSeconds + s.BackgroundGhostSeconds) >= 240.0 && s.ActiveRatio < 0.08 &&
                    (s.RamMeanMb >= 25.0 || s.CpuEma >= 0.3))
                {
                    results.Add(new AppRecommendation
                    {
                        Target = s.Target,
                        DisplayName = CleanName(s.DisplayName, s.Target),
                        Category = "Learned \u00B7 Usage",
                        Tier = QosTier.Background,
                        IsDynamicDetection = true,
                        IsRunning = isRunningNow,
                        RunningRamMb = Math.Round(s.RamMeanMb, 1),
                        RunningCpuPercent = Math.Round(s.CpuEma, 1),
                        SuggestedRamLimitMb = ramLimit,
                        DetectedPath = Path.GetFullPath(path),
                        RecommendedAction = RecommendationAction.Efficiency,
                        SelectedAction = RecommendationAction.Efficiency,
                        DefaultSelected = false,
                        IsSelected = false,
                        ImpactScore = Math.Max(15, Math.Min(90, (int)Math.Round(20 + Math.Min(40, s.RamMeanMb / 7.5) + Math.Min(25, s.CpuEma * 6.0)))),
                        Reason = "Learned from " + FormatShortDuration(s.TotalObservedSeconds) + " observation: active only "
                            + activePct.ToString() + "% (" + FormatShortDuration(s.ForegroundSeconds) + " focus vs "
                            + FormatShortDuration(s.OpenUnfocusedSeconds + s.BackgroundGhostSeconds) + " unfocused/background, ~"
                            + Formatting.FormatMemoryValue(s.RamMeanMb, false) + " avg).",
                        Caution = "Safe & reversible Efficiency mode. Leave unchecked if you want full speed while unfocused."
                    });
                }
            }
            return results;
        }

        private static string CleanName(string display, string target)
        {
            string s = !string.IsNullOrEmpty(display) ? display.Trim() : target;
            if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 4);
            return s;
        }
    }
}
