using System;
using System.Collections.Generic;

namespace CoreHush.Core
{
    public static class ProcessViewPipeline
    {
        public static ViewResult Build(
            List<ProcessEntry> liveProcesses,
            RuleSet rules,
            double totalSystemRamBytes,
            FilterScope scope,
            SortKey sortKey,
            string searchQuery,
            HashSet<string> expandedGroups,
            HashSet<string> pendingEcoTargets,
            int currentPid)
        {
            List<ProcessEntry> live = liveProcesses ?? new List<ProcessEntry>();
            RuleSet activeRules = rules ?? new RuleSet();
            string query = (searchQuery ?? "").Trim().ToLowerInvariant();
            double totalRamMb = totalSystemRamBytes > 0 ? (totalSystemRamBytes / (1024.0 * 1024.0)) : 0.0;

            // Compute unique rule counts for filter chips
            HashSet<string> autoKillRuleSet = NormalizeToSet(activeRules.AutoKillOnClose);
            HashSet<string> banRuleSet = NormalizeToSet(activeRules.BanFromBackground);

            // Search-filtered running processes (chip counts respect search per PRD FR-T2)
            List<ProcessEntry> searchMatchedLive = new List<ProcessEntry>(live.Count);
            FilterCounts counts = new FilterCounts();
            counts.TotalRunning = live.Count;
            counts.AutoKillRules = autoKillRuleSet.Count;
            counts.BannedRules = banRuleSet.Count;

            for (int i = 0; i < live.Count; i++)
            {
                ProcessEntry p = live[i];
                if (p == null) continue;
                if (!MatchesSearch(p, query)) continue;

                searchMatchedLive.Add(p);
                counts.All++;
                if (p.IsEfficiency) counts.Efficiency++;
                if (string.Equals(p.PermanentMode, "normal", StringComparison.Ordinal)) counts.Normal++;
                if (p.IsService) counts.Services++;
            }

            List<ProcessEntry> items = new List<ProcessEntry>(searchMatchedLive);

            // Synthesize stopped rule entries for Auto-kill and Quarantined tabs
            if (scope == FilterScope.AutoKill || scope == FilterScope.Banned)
            {
                HashSet<string> targetRules = scope == FilterScope.AutoKill ? autoKillRuleSet : banRuleSet;
                foreach (string ruleNorm in targetRules)
                {
                    if (string.IsNullOrEmpty(ruleNorm)) continue;
                    bool running = false;
                    for (int i = 0; i < live.Count; i++)
                    {
                        ProcessEntry p = live[i];
                        if (p == null) continue;
                        string b = RuleMatcher.NormalizeRuleTarget(p.BaseName);
                        string r = RuleMatcher.NormalizeRuleTarget(p.RawName);
                        if (string.Equals(b, ruleNorm, StringComparison.Ordinal) ||
                            string.Equals(r, ruleNorm, StringComparison.Ordinal) ||
                            (b.Length >= 4 && ruleNorm.Length >= 4 && (b.IndexOf(ruleNorm, StringComparison.Ordinal) >= 0 || ruleNorm.IndexOf(b, StringComparison.Ordinal) >= 0)))
                        {
                            running = true;
                            break;
                        }
                    }

                    if (!running)
                    {
                        ProcessEntry synth = new ProcessEntry();
                        synth.Pid = -1;
                        synth.BaseName = ruleNorm;
                        synth.RawName = ruleNorm + ".exe";
                        synth.DisplayName = ruleNorm + ".exe";
                        synth.RuleTarget = ruleNorm;
                        synth.ServiceDescription = "";
                        synth.WindowTitle = "";
                        synth.Priority = Formatting.EmptyMarker;
                        synth.PermanentMode = "none";
                        synth.IsAutoKillOnClose = autoKillRuleSet.Contains(ruleNorm);
                        synth.IsBannedFromBackground = banRuleSet.Contains(ruleNorm);
                        synth.IsProtected = ProtectedApps.IsProtectedFromTermination(ruleNorm);
                        int lim;
                        if (activeRules.RamLimits != null && activeRules.RamLimits.TryGetValue(ruleNorm, out lim))
                        {
                            synth.RamLimitMb = lim;
                        }
                        synth.IsRunning = false;
                        synth.IsSynthesized = true;
                        if (MatchesSearch(synth, query))
                        {
                            items.Add(synth);
                        }
                    }
                }
            }

            // Apply active filter scope
            List<ProcessEntry> filtered = new List<ProcessEntry>(items.Count);
            for (int i = 0; i < items.Count; i++)
            {
                ProcessEntry p = items[i];
                if (scope == FilterScope.Efficiency && !p.IsEfficiency) continue;
                if (scope == FilterScope.Normal && !string.Equals(p.PermanentMode, "normal", StringComparison.Ordinal)) continue;
                if (scope == FilterScope.Services && !p.IsService) continue;
                if (scope == FilterScope.AutoKill && !p.IsAutoKillOnClose) continue;
                if (scope == FilterScope.Banned && !p.IsBannedFromBackground) continue;
                filtered.Add(p);
            }

            // Group running processes by executable base name (keeping svchost separated per PID)
            Dictionary<string, List<ProcessEntry>> groups = new Dictionary<string, List<ProcessEntry>>(StringComparer.OrdinalIgnoreCase);
            List<ProcessEntry> stopped = new List<ProcessEntry>();

            for (int i = 0; i < filtered.Count; i++)
            {
                ProcessEntry p = filtered[i];
                if (!p.IsRunning)
                {
                    stopped.Add(p);
                    continue;
                }
                string gKey = RuleMatcher.GetGroupKey(p.BaseName, p.Pid);
                List<ProcessEntry> bucket;
                if (!groups.TryGetValue(gKey, out bucket))
                {
                    bucket = new List<ProcessEntry>();
                    groups[gKey] = bucket;
                }
                bucket.Add(p);
            }

            List<GroupEntry> entries = new List<GroupEntry>(groups.Count + stopped.Count);
            foreach (KeyValuePair<string, List<ProcessEntry>> kvp in groups)
            {
                List<ProcessEntry> children = kvp.Value;
                children.Sort(delegate(ProcessEntry a, ProcessEntry b) { return CompareEntries(a, b, sortKey); });

                if (children.Count == 1)
                {
                    ProcessRowItem row = ToRowItem(children[0], kvp.Key, false, false, 1, totalRamMb, pendingEcoTargets, currentPid);
                    GroupEntry ge = new GroupEntry();
                    ge.Summary = row;
                    ge.Children = children;
                    ge.GroupKey = kvp.Key;
                    ge.IsGroup = false;
                    entries.Add(ge);
                }
                else
                {
                    ProcessRowItem summary = BuildGroupSummary(kvp.Key, children, activeRules, totalRamMb, expandedGroups != null && expandedGroups.Contains(kvp.Key), pendingEcoTargets, currentPid);
                    GroupEntry ge = new GroupEntry();
                    ge.Summary = summary;
                    ge.Children = children;
                    ge.GroupKey = kvp.Key;
                    ge.IsGroup = true;
                    entries.Add(ge);
                }
            }

            for (int i = 0; i < stopped.Count; i++)
            {
                ProcessRowItem row = ToRowItem(stopped[i], null, false, false, 1, totalRamMb, pendingEcoTargets, currentPid);
                GroupEntry ge = new GroupEntry();
                ge.Summary = row;
                ge.Children = new List<ProcessEntry> { stopped[i] };
                ge.GroupKey = null;
                ge.IsGroup = false;
                entries.Add(ge);
            }

            entries.Sort(delegate(GroupEntry a, GroupEntry b) { return CompareRows(a.Summary, b.Summary, sortKey); });

            List<ProcessRowItem> flat = new List<ProcessRowItem>(entries.Count);
            for (int i = 0; i < entries.Count; i++)
            {
                GroupEntry ge = entries[i];
                flat.Add(ge.Summary);
                if (ge.IsGroup && ge.Summary.IsExpanded)
                {
                    for (int c = 0; c < ge.Children.Count; c++)
                    {
                        flat.Add(ToRowItem(ge.Children[c], ge.GroupKey, false, true, 1, totalRamMb, pendingEcoTargets, currentPid));
                    }
                }
            }

            ViewResult result = new ViewResult();
            result.Rows = flat;
            result.Counts = counts;
            return result;
        }

        public static List<KeyValuePair<string, double>> BuildGroupSuggestions(List<ProcessEntry> liveProcesses)
        {
            Dictionary<string, double> totals = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            if (liveProcesses != null)
            {
                for (int i = 0; i < liveProcesses.Count; i++)
                {
                    ProcessEntry p = liveProcesses[i];
                    if (p == null) continue;
                    string key = RuleMatcher.NormalizeRuleTarget(p.RuleTarget != null ? p.RuleTarget : p.BaseName);
                    if (string.IsNullOrEmpty(key) || string.Equals(key, "svchost", StringComparison.Ordinal)) continue;
                    double cur;
                    totals.TryGetValue(key, out cur);
                    totals[key] = cur + p.RamMb;
                }
            }
            List<KeyValuePair<string, double>> sorted = new List<KeyValuePair<string, double>>(totals);
            sorted.Sort(delegate(KeyValuePair<string, double> a, KeyValuePair<string, double> b)
            {
                return b.Value.CompareTo(a.Value);
            });
            return sorted;
        }

        private static ProcessRowItem BuildGroupSummary(
            string groupKey,
            List<ProcessEntry> children,
            RuleSet rules,
            double totalRamMb,
            bool isExpanded,
            HashSet<string> pendingEcoTargets,
            int currentPid)
        {
            double ram = 0.0, ws = 0.0, privBytes = 0.0, cpuSec = 0.0, cpuPct = 0.0;
            bool anyApprox = false, anyEff = false, anyAutoKill = false, anyBanned = false, anySvc = false, anyDelta = false;
            bool anyEnforce = false, anySelf = false, anyProtected = false;
            long? oldestStart = null;
            int maxLimit = 0;
            ProcessEntry blockedChild = null, retryingChild = null, unavailChild = null;
            string winTitle = "";
            ProcessEntry lead = children[0];

            for (int i = 0; i < children.Count; i++)
            {
                ProcessEntry c = children[i];
                ram += c.RamMb;
                ws += c.WorkingSetMb;
                privBytes += c.PrivateBytesMb;
                cpuSec += c.CpuSec;
                cpuPct += c.CpuPercent;
                if (c.HasCpuDelta) anyDelta = true;
                if (c.RamApprox) anyApprox = true;
                if (c.IsEfficiency) anyEff = true;
                if (c.IsAutoKillOnClose) anyAutoKill = true;
                if (c.IsBannedFromBackground) anyBanned = true;
                if (c.IsService) anySvc = true;
                if (c.RamLimitEnforce) anyEnforce = true;
                if (c.IsProtected) anyProtected = true;
                if (ProtectedApps.IsSelfProcess(c.Pid, c.BaseName, currentPid)) anySelf = true;
                if (c.RamLimitMb > maxLimit) maxLimit = c.RamLimitMb;
                if (c.StartTimeMs.HasValue && c.StartTimeMs.Value > 0 && (!oldestStart.HasValue || c.StartTimeMs.Value < oldestStart.Value))
                    oldestStart = c.StartTimeMs;
                if (string.IsNullOrEmpty(winTitle) && !string.IsNullOrEmpty(c.WindowTitle))
                    winTitle = c.WindowTitle;
                if (blockedChild == null && c.EcoStatus == EcoStatus.Blocked) blockedChild = c;
                if (retryingChild == null && c.EcoStatus == EcoStatus.Retrying) retryingChild = c;
                if (unavailChild == null && c.EcoStatus == EcoStatus.Unavailable) unavailChild = c;
            }

            string target = lead.RuleTarget != null ? lead.RuleTarget : lead.BaseName;
            int cfgLimit;
            if (rules != null && rules.RamLimits != null && !string.IsNullOrEmpty(target) && rules.RamLimits.TryGetValue(target, out cfgLimit) && cfgLimit > 0)
                maxLimit = cfgLimit;
            bool cfgEnf;
            if (rules != null && rules.RamLimitEnforce != null && !string.IsNullOrEmpty(target) && rules.RamLimitEnforce.TryGetValue(target, out cfgEnf))
                anyEnforce = cfgEnf;

            EcoStatus status = anyEff
                ? EcoStatus.Active
                : (blockedChild != null ? EcoStatus.Blocked : (retryingChild != null ? EcoStatus.Retrying : (unavailChild != null ? EcoStatus.Unavailable : EcoStatus.None)));
            string reason = blockedChild != null ? blockedChild.EcoReason
                : (retryingChild != null ? retryingChild.EcoReason : (unavailChild != null ? unavailChild.EcoReason : null));

            ProcessRowItem item = new ProcessRowItem();
            item.RowKey = "group:" + groupKey;
            item.GroupKey = groupKey;
            item.IsGroup = true;
            item.IsChild = false;
            item.IsExpanded = isExpanded;
            item.GroupCount = children.Count;
            item.IsRunning = true;
            item.Pid = lead.Pid;
            item.Name = string.Equals(groupKey, "svchost", StringComparison.Ordinal) ? "Service Host (svchost.exe)" : lead.RawName;
            item.RawName = lead.RawName;
            item.BaseName = lead.BaseName;
            item.RuleTarget = target;
            item.ServiceDescription = anySvc ? (children.Count.ToString() + " background services") : "";
            item.WindowTitle = winTitle;
            item.IsService = anySvc;
            item.IsProtected = anyProtected;
            item.IsSelf = anySelf;
            item.IsSharedSvchost = string.Equals(lead.BaseName, "svchost", StringComparison.Ordinal) && string.IsNullOrEmpty(target);
            item.RamMb = Math.Round(ram, 1);
            item.WorkingSetMb = Math.Round(ws, 1);
            item.PrivateBytesMb = Math.Round(privBytes, 1);
            item.RamApprox = anyApprox;
            item.RamSharePercent = totalRamMb > 0 ? Math.Min(100.0, (ram / totalRamMb) * 100.0) : 0.0;
            item.RamLimitMb = maxLimit;
            item.RamLimitGroupMb = item.RamMb;
            item.RamLimitEnforce = anyEnforce;
            item.CpuSec = Math.Round(cpuSec, 1);
            item.CpuPercent = Math.Min(100.0, Math.Round(cpuPct, 1));
            item.HasCpuDelta = anyDelta;
            item.StartTimeMs = oldestStart;
            item.Priority = lead.Priority;
            item.IsEfficiency = anyEff;
            item.EcoStatus = status;
            item.EcoReason = reason;
            item.PermanentMode = lead.PermanentMode;
            item.IsAutoKillOnClose = anyAutoKill;
            item.IsBannedFromBackground = anyBanned;
            item.IsPendingEco = pendingEcoTargets != null && !string.IsNullOrEmpty(target) && pendingEcoTargets.Contains(target);
            item.SourceEntry = lead;
            return item;
        }

        private static ProcessRowItem ToRowItem(
            ProcessEntry p,
            string groupKey,
            bool isGroup,
            bool isChild,
            int groupCount,
            double totalRamMb,
            HashSet<string> pendingEcoTargets,
            int currentPid)
        {
            string target = p.RuleTarget != null ? p.RuleTarget : p.BaseName;
            ProcessRowItem item = new ProcessRowItem();
            item.RowKey = !p.IsRunning ? ("stopped:" + p.BaseName) : ("pid:" + p.Pid.ToString());
            item.GroupKey = groupKey;
            item.IsGroup = isGroup;
            item.IsChild = isChild;
            item.GroupCount = groupCount;
            item.IsRunning = p.IsRunning;
            item.Pid = p.Pid;
            item.Name = p.DisplayName;
            item.RawName = p.RawName;
            item.BaseName = p.BaseName;
            item.RuleTarget = target;
            item.ServiceDescription = p.ServiceDescription;
            item.WindowTitle = p.WindowTitle;
            item.IsService = p.IsService;
            item.IsProtected = p.IsProtected;
            item.IsSelf = p.IsRunning && ProtectedApps.IsSelfProcess(p.Pid, p.BaseName, currentPid);
            item.IsSharedSvchost = string.Equals(p.BaseName, "svchost", StringComparison.Ordinal) && string.IsNullOrEmpty(target);
            item.RamMb = p.RamMb;
            item.WorkingSetMb = p.WorkingSetMb;
            item.PrivateBytesMb = p.PrivateBytesMb;
            item.RamApprox = p.RamApprox;
            item.RamSharePercent = (p.IsRunning && totalRamMb > 0) ? Math.Min(100.0, (p.RamMb / totalRamMb) * 100.0) : 0.0;
            item.RamLimitMb = p.RamLimitMb;
            item.RamLimitGroupMb = p.RamLimitGroupMb;
            item.RamLimitEnforce = p.RamLimitEnforce;
            item.CpuSec = p.CpuSec;
            item.CpuPercent = p.CpuPercent;
            item.HasCpuDelta = p.HasCpuDelta;
            item.StartTimeMs = p.StartTimeMs;
            item.Priority = p.Priority;
            item.IsEfficiency = p.IsEfficiency;
            item.EcoStatus = p.EcoStatus;
            item.EcoReason = p.EcoReason;
            item.PermanentMode = p.PermanentMode;
            item.IsAutoKillOnClose = p.IsAutoKillOnClose;
            item.IsBannedFromBackground = p.IsBannedFromBackground;
            item.IsPendingEco = pendingEcoTargets != null && !string.IsNullOrEmpty(target) && pendingEcoTargets.Contains(target);
            item.SourceEntry = p;
            return item;
        }

        private static bool MatchesSearch(ProcessEntry p, string query)
        {
            if (string.IsNullOrEmpty(query)) return true;
            if (!string.IsNullOrEmpty(p.DisplayName) && p.DisplayName.ToLowerInvariant().Contains(query)) return true;
            if (!string.IsNullOrEmpty(p.RawName) && p.RawName.ToLowerInvariant().Contains(query)) return true;
            if (!string.IsNullOrEmpty(p.ServiceDescription) && p.ServiceDescription.ToLowerInvariant().Contains(query)) return true;
            if (!string.IsNullOrEmpty(p.BaseName) && p.BaseName.ToLowerInvariant().Contains(query)) return true;
            if (p.IsRunning && p.Pid.ToString().Contains(query)) return true;
            return false;
        }

        private static HashSet<string> NormalizeToSet(List<string> list)
        {
            HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (list != null)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    string n = RuleMatcher.NormalizeRuleTarget(list[i]);
                    if (!string.IsNullOrEmpty(n)) set.Add(n);
                }
            }
            return set;
        }

        private static int CompareEntries(ProcessEntry a, ProcessEntry b, SortKey sortKey)
        {
            int cmp = 0;
            switch (sortKey)
            {
                case SortKey.RamDesc: cmp = b.RamMb.CompareTo(a.RamMb); break;
                case SortKey.RamAsc: cmp = a.RamMb.CompareTo(b.RamMb); break;
                case SortKey.CpuPctDesc: cmp = b.CpuPercent.CompareTo(a.CpuPercent); break;
                case SortKey.CpuPctAsc: cmp = a.CpuPercent.CompareTo(b.CpuPercent); break;
                case SortKey.UptimeDesc:
                    long sa = a.StartTimeMs.HasValue ? a.StartTimeMs.Value : long.MaxValue;
                    long sb = b.StartTimeMs.HasValue ? b.StartTimeMs.Value : long.MaxValue;
                    cmp = sa.CompareTo(sb);
                    break;
                case SortKey.UptimeAsc:
                    long sa2 = a.StartTimeMs.HasValue ? a.StartTimeMs.Value : 0;
                    long sb2 = b.StartTimeMs.HasValue ? b.StartTimeMs.Value : 0;
                    cmp = sb2.CompareTo(sa2);
                    break;
                case SortKey.StatusAsc:
                    cmp = string.Compare(StatusSortLabel(a), StatusSortLabel(b), StringComparison.OrdinalIgnoreCase);
                    break;
                case SortKey.StatusDesc:
                    cmp = string.Compare(StatusSortLabel(b), StatusSortLabel(a), StringComparison.OrdinalIgnoreCase);
                    break;
                case SortKey.NameAsc:
                    cmp = string.Compare(a.DisplayName ?? "", b.DisplayName ?? "", StringComparison.OrdinalIgnoreCase);
                    break;
                case SortKey.NameDesc:
                    cmp = string.Compare(b.DisplayName ?? "", a.DisplayName ?? "", StringComparison.OrdinalIgnoreCase);
                    break;
            }
            if (cmp != 0) return cmp;
            return a.Pid.CompareTo(b.Pid);
        }

        private static int CompareRows(ProcessRowItem a, ProcessRowItem b, SortKey sortKey)
        {
            int cmp = 0;
            switch (sortKey)
            {
                case SortKey.RamDesc: cmp = b.RamMb.CompareTo(a.RamMb); break;
                case SortKey.RamAsc: cmp = a.RamMb.CompareTo(b.RamMb); break;
                case SortKey.CpuPctDesc: cmp = b.CpuPercent.CompareTo(a.CpuPercent); break;
                case SortKey.CpuPctAsc: cmp = a.CpuPercent.CompareTo(b.CpuPercent); break;
                case SortKey.UptimeDesc:
                    long sa = a.StartTimeMs.HasValue ? a.StartTimeMs.Value : long.MaxValue;
                    long sb = b.StartTimeMs.HasValue ? b.StartTimeMs.Value : long.MaxValue;
                    cmp = sa.CompareTo(sb);
                    break;
                case SortKey.UptimeAsc:
                    long sa2 = a.StartTimeMs.HasValue ? a.StartTimeMs.Value : 0;
                    long sb2 = b.StartTimeMs.HasValue ? b.StartTimeMs.Value : 0;
                    cmp = sb2.CompareTo(sa2);
                    break;
                case SortKey.StatusAsc:
                    cmp = string.Compare(Formatting.FormatStatusText(a), Formatting.FormatStatusText(b), StringComparison.OrdinalIgnoreCase);
                    break;
                case SortKey.StatusDesc:
                    cmp = string.Compare(Formatting.FormatStatusText(b), Formatting.FormatStatusText(a), StringComparison.OrdinalIgnoreCase);
                    break;
                case SortKey.NameAsc:
                    cmp = string.Compare(a.Name ?? "", b.Name ?? "", StringComparison.OrdinalIgnoreCase);
                    break;
                case SortKey.NameDesc:
                    cmp = string.Compare(b.Name ?? "", a.Name ?? "", StringComparison.OrdinalIgnoreCase);
                    break;
            }
            if (cmp != 0) return cmp;
            return string.Compare(a.RowKey ?? "", b.RowKey ?? "", StringComparison.Ordinal);
        }

        private static string StatusSortLabel(ProcessEntry p)
        {
            if (!p.IsRunning) return "Stopped";
            return p.IsEfficiency ? "Efficiency mode" : "Running";
        }

        private sealed class GroupEntry
        {
            public bool IsGroup;
            public string GroupKey;
            public ProcessRowItem Summary;
            public List<ProcessEntry> Children;
        }
    }
}
