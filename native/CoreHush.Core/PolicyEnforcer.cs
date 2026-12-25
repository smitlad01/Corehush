using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace CoreHush.Core
{
    public sealed class PolicyEnforcer
    {
        private readonly RulesStore _rulesStore;
        private readonly EcoQosProbeCache _ecoCache;
        private readonly int _currentPid;
        private readonly object _toggleSync = new object();

        public PolicyEnforcer(RulesStore rulesStore, EcoQosProbeCache ecoCache, int currentPid)
        {
            _rulesStore = rulesStore;
            _ecoCache = ecoCache;
            _currentPid = currentPid;
        }

        public ActionResult ToggleRule(
            string rawTarget,
            string mode,
            bool? explicitEnabled,
            List<ProcessEntry> currentProcesses,
            Dictionary<int, List<ServiceEntry>> servicesByPid,
            out RuleSet previousRulesSnapshot)
        {
            previousRulesSnapshot = _rulesStore.Load().Clone();
            string target = RuleMatcher.NormalizeRuleTarget(rawTarget);
            ActionResult res = new ActionResult();

            if (string.IsNullOrEmpty(target) || string.IsNullOrEmpty(mode))
            {
                res.Message = "Target process name and rule mode are required.";
                return res;
            }

            if (mode != "efficiency" && mode != "normal" && mode != "auto_kill_on_close" && mode != "ban_from_background")
            {
                res.Message = "Invalid rule mode: " + mode;
                return res;
            }

            if ((mode == "auto_kill_on_close" || mode == "ban_from_background") &&
                (ProtectedApps.IsProtectedFromTermination(target) || ProtectedApps.IsSelfProcess(-1, target, _currentPid)))
            {
                res.BlockedByProtection = true;
                res.Message = "Protected app: Auto-kill and Quarantine are disabled for " + target + ".";
                return res;
            }

            bool enabledResult = true;
            string saveErr = null;
            bool saved;
            RuleSet snap = null;

            // Serialize snapshot + persist + OS apply so rapid toggles never invert EcoQoS vs rules.json.
            lock (_toggleSync)
            {
                snap = _rulesStore.Load().Clone();
                if (mode == "ban_from_background" && ProtectedApps.IsQuarantineBlockedBrowser(target))
                {
                    bool currentlyInBan = RuleMatcher.RuleMatchesExact(target, snap.BanFromBackground);
                    bool willEnableBan = explicitEnabled.HasValue ? explicitEnabled.Value : !currentlyInBan;
                    if (willEnableBan)
                    {
                        res.BlockedByProtection = true;
                        res.Message = "Quarantine is disabled for browsers (" + target + "). Efficiency mode, Normal, and Auto-kill on close remain available.";
                        return res;
                    }
                }
                saved = _rulesStore.TryMutate(delegate(RuleSet rules)
                {
                    if (mode == "efficiency")
                    {
                        bool currentlyIn = RuleMatcher.RuleMatches(target, rules.Efficiency);
                        bool shouldEnable = explicitEnabled.HasValue ? explicitEnabled.Value : !currentlyIn;
                        enabledResult = shouldEnable;
                        if (shouldEnable)
                        {
                            rules.Normal = RuleMatcher.StripMatching(rules.Normal, target);
                            if (!rules.Efficiency.Contains(target)) rules.Efficiency.Add(target);
                        }
                        else
                        {
                            rules.Efficiency = RuleMatcher.StripMatching(rules.Efficiency, target);
                            if (!rules.Normal.Contains(target)) rules.Normal.Add(target);
                        }
                    }
                    else if (mode == "normal")
                    {
                        enabledResult = true;
                        rules.Efficiency = RuleMatcher.StripMatching(rules.Efficiency, target);
                        if (!rules.Normal.Contains(target)) rules.Normal.Add(target);
                    }
                    else if (mode == "auto_kill_on_close")
                    {
                        bool currentlyIn = RuleMatcher.RuleMatchesExact(target, rules.AutoKillOnClose);
                        bool shouldEnable = explicitEnabled.HasValue ? explicitEnabled.Value : !currentlyIn;
                        enabledResult = shouldEnable;
                        if (shouldEnable)
                        {
                            if (!rules.AutoKillOnClose.Contains(target)) rules.AutoKillOnClose.Add(target);
                        }
                        else
                        {
                            rules.AutoKillOnClose = RuleMatcher.StripExact(rules.AutoKillOnClose, target);
                        }
                    }
                    else if (mode == "ban_from_background")
                    {
                        bool currentlyIn = RuleMatcher.RuleMatchesExact(target, rules.BanFromBackground);
                        bool shouldEnable = explicitEnabled.HasValue ? explicitEnabled.Value : !currentlyIn;
                        enabledResult = shouldEnable;
                        if (shouldEnable)
                        {
                            if (!rules.BanFromBackground.Contains(target)) rules.BanFromBackground.Add(target);
                        }
                        else
                        {
                            rules.BanFromBackground = RuleMatcher.StripExact(rules.BanFromBackground, target);
                        }
                    }
                }, out saveErr);

                if (saved && (mode == "efficiency" || mode == "normal"))
                {
                    bool enableEco = mode == "efficiency" && enabledResult;
                    res.EcoResult = ApplyEcoQoSToTarget(target, enableEco, currentProcesses, servicesByPid);
                    if (res.EcoResult.AccessDenied > 0 && res.EcoResult.Applied == 0)
                    {
                        res.AccessDenied = true;
                    }
                    if (_ecoCache != null) _ecoCache.InvalidateTarget(target, currentProcesses);
                }
            }
            previousRulesSnapshot = snap;

            if (!saved)
            {
                res.Message = "Could not save rules.json: " + saveErr;
                return res;
            }

            WatcherClient.SignalReloadAsync();

            res.Success = true;
            string label = mode == "efficiency" ? "Efficiency mode"
                : (mode == "normal" ? "Normal mode"
                : (mode == "auto_kill_on_close" ? "Auto-kill on close" : "Quarantine"));

            if (res.EcoResult != null && res.EcoResult.Matched > 0 && res.EcoResult.Applied == 0)
            {
                res.Message = target + ": " + label + " saved, but " + (res.EcoResult.Reason ?? "Windows blocked this action.");
            }
            else if (res.EcoResult != null && res.EcoResult.Applied > 0 && res.EcoResult.Failed > 0)
            {
                res.Message = target + ": " + label + " applied to " + res.EcoResult.Applied + " of " + res.EcoResult.Matched + " processes (" + res.EcoResult.Failed + " denied/failed).";
                if (res.EcoResult.AccessDenied > 0) res.AccessDenied = true;
            }
            else if (mode == "normal")
            {
                res.Message = target + ": set to Normal mode";
            }
            else
            {
                res.Message = target + ": " + label + (enabledResult ? " enabled" : " disabled");
            }
            return res;
        }

        public ActionResult SetRamLimit(string rawTarget, int limitMb, bool enforce, out RuleSet previousRulesSnapshot)
        {
            previousRulesSnapshot = _rulesStore.Load().Clone();
            string target = RuleMatcher.NormalizeRuleTarget(rawTarget);
            ActionResult res = new ActionResult();

            if (string.IsNullOrEmpty(target))
            {
                res.Message = "Target process name is required.";
                return res;
            }

            if (limitMb > 0 && limitMb < 64)
            {
                res.Message = "RAM limit must be at least 64 MB (or 0 to clear).";
                return res;
            }

            string err;
            bool ok = _rulesStore.TryMutate(delegate(RuleSet rules)
            {
                if (limitMb <= 0)
                {
                    rules.RamLimits.Remove(target);
                    rules.RamLimitEnforce.Remove(target);
                }
                else
                {
                    rules.RamLimits[target] = limitMb;
                    if (enforce) rules.RamLimitEnforce[target] = true;
                    else rules.RamLimitEnforce.Remove(target);
                }
            }, out err);

            if (!ok)
            {
                res.Message = "Could not save RAM limit: " + err;
                return res;
            }

            WatcherClient.SignalReloadAsync();
            res.Success = true;
            res.Message = limitMb > 0
                ? (target + ": RAM limit set to " + Formatting.FormatLimitValue(limitMb) + (enforce ? " (trim enabled)" : " (advisory)"))
                : (target + ": RAM limit cleared");
            return res;
        }

        public ActionResult RestoreRules(RuleSet snapshot, List<ProcessEntry> currentProcesses)
        {
            ActionResult res = new ActionResult();
            if (snapshot == null)
            {
                res.Message = "Nothing to undo.";
                return res;
            }
            string err;
            bool ok = _rulesStore.Save(snapshot, out err);
            if (!ok)
            {
                res.Message = "Undo failed: " + err;
                return res;
            }
            if (_ecoCache != null && currentProcesses != null)
            {
                for (int i = 0; i < currentProcesses.Count; i++)
                {
                    _ecoCache.MarkPriority(currentProcesses[i].Key);
                }
            }
            WatcherClient.SignalReloadAsync();
            res.Success = true;
            res.Message = "Rule change undone.";
            return res;
        }

        public EcoApplyResult ApplyEcoQoSToTarget(
            string target,
            bool enableEco,
            List<ProcessEntry> currentProcesses,
            Dictionary<int, List<ServiceEntry>> servicesByPid)
        {
            EcoApplyResult result = new EcoApplyResult();
            string clean = RuleMatcher.NormalizeRuleTarget(target);
            if (string.IsNullOrEmpty(clean)) return result;

            HashSet<int> pids = new HashSet<int>();
            string[] single = new string[] { clean };

            if (currentProcesses != null)
            {
                for (int i = 0; i < currentProcesses.Count; i++)
                {
                    ProcessEntry p = currentProcesses[i];
                    if (!p.IsRunning || p.Pid <= 0) continue;
                    if (ProtectedApps.IsSelfProcess(p.Pid, p.BaseName, _currentPid)) continue;
                    if (!string.Equals(p.BaseName, "svchost", StringComparison.Ordinal) &&
                        (string.Equals(p.BaseName, clean, StringComparison.Ordinal) ||
                         RuleMatcher.RuleMatches(p.BaseName, single)))
                    {
                        pids.Add(p.Pid);
                    }
                }
            }

            if (servicesByPid != null)
            {
                foreach (KeyValuePair<int, List<ServiceEntry>> kvp in servicesByPid)
                {
                    List<ServiceEntry> svcs = kvp.Value;
                    if (svcs == null || svcs.Count == 0) continue;
                    if (svcs.Count > 1) continue; // Avoid throttling shared multi-service svchost
                    if (RuleMatcher.RuleMatches(svcs[0].Name, single) || RuleMatcher.RuleMatches(svcs[0].DisplayName, single))
                    {
                        pids.Add(kvp.Key);
                    }
                }
            }

            foreach (int pid in pids)
            {
                result.Matched++;
                int rc = Win32Native.ApplyEcoQoS(pid, enableEco);
                if (rc == 0)
                {
                    result.Applied++;
                }
                else
                {
                    result.Failed++;
                    result.LastError = rc;
                    if (rc == Win32Native.ERROR_ACCESS_DENIED) result.AccessDenied++;
                }
            }

            if (_ecoCache != null)
            {
                if (result.Matched > 0 && result.Applied == 0 && result.Failed > 0)
                {
                    bool denied = result.AccessDenied > 0 || result.LastError == Win32Native.ERROR_ACCESS_DENIED;
                    result.Reason = denied
                        ? "Blocked by Windows (access denied — protected or elevated process)"
                        : ("Windows refused Efficiency mode (Win32 error " + result.LastError.ToString() + ")");
                    EcoApplyStatus status = new EcoApplyStatus();
                    status.Blocked = true;
                    status.AccessDenied = denied;
                    status.Reason = result.Reason;
                    status.TimestampUtc = DateTime.UtcNow;
                    _ecoCache.SetApplyStatus(clean, status);
                }
                else if (result.Applied > 0)
                {
                    _ecoCache.SetApplyStatus(clean, null);
                }
            }

            return result;
        }

        public ActionResult KillProcess(int pid, string rawName, bool killGroup, List<ProcessEntry> currentProcesses)
        {
            ActionResult res = new ActionResult();
            string args;
            string descriptor;

            if (killGroup)
            {
                string exeName = ProtectedApps.ExtractExeNameForKill(rawName);
                if (string.IsNullOrEmpty(exeName))
                {
                    res.Message = "Invalid process name.";
                    return res;
                }
                if (ProtectedApps.IsProtectedFromTermination(exeName))
                {
                    res.BlockedByProtection = true;
                    res.Message = "Protected app: cannot end " + exeName + ".";
                    return res;
                }
                if (ProtectedApps.IsSelfProcess(-1, exeName, _currentPid))
                {
                    res.BlockedByProtection = true;
                    res.Message = "CoreHush cannot terminate itself or its watcher.";
                    return res;
                }
                // Group kill matches server.js (/F /IM <exeName>)
                args = "/F /IM \"" + exeName + "\"";
                descriptor = exeName + " process tree";
            }
            else
            {
                if (pid <= 0)
                {
                    res.Message = "Valid PID required.";
                    return res;
                }
                if (ProtectedApps.IsSelfProcess(pid, rawName, _currentPid))
                {
                    res.BlockedByProtection = true;
                    res.Message = "CoreHush cannot terminate itself or its watcher.";
                    return res;
                }
                if (currentProcesses != null)
                {
                    for (int i = 0; i < currentProcesses.Count; i++)
                    {
                        if (currentProcesses[i].Pid == pid &&
                            (ProtectedApps.IsProtectedFromTermination(currentProcesses[i].BaseName) ||
                             ProtectedApps.IsSelfProcess(pid, currentProcesses[i].BaseName, _currentPid)))
                        {
                            res.BlockedByProtection = true;
                            res.Message = "Protected app: cannot end " + currentProcesses[i].RawName + ".";
                            return res;
                        }
                    }
                }
                // Single-PID End task intentionally omits /T (matches server.js line 1522)
                args = "/F /PID " + pid.ToString();
                descriptor = string.IsNullOrEmpty(rawName) ? ("PID " + pid.ToString()) : (rawName + " (PID " + pid.ToString() + ")");
            }

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("taskkill.exe", args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;

                using (Process p = Process.Start(psi))
                {
                    if (p == null)
                    {
                        res.Message = "Could not start taskkill.exe.";
                        return res;
                    }
                    string stdout = p.StandardOutput.ReadToEnd();
                    string stderr = p.StandardError.ReadToEnd();
                    p.WaitForExit(5000);
                    string output = ((stdout ?? "") + " " + (stderr ?? "")).Trim();

                    if (p.ExitCode == 0 || output.IndexOf("SUCCESS", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        res.Success = true;
                        res.Message = "Ended " + descriptor;
                        return res;
                    }
                    if (output.IndexOf("not found", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        res.Success = true;
                        res.Message = descriptor + " already closed";
                        return res;
                    }
                    if (output.IndexOf("Access is denied", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        res.AccessDenied = true;
                        res.Message = "Windows blocked ending " + descriptor + " (access denied).";
                        return res;
                    }
                    res.Message = string.IsNullOrEmpty(output) ? ("Could not end " + descriptor + ".") : output;
                    return res;
                }
            }
            catch (Exception ex)
            {
                res.Message = "Could not end " + descriptor + ": " + ex.Message;
                return res;
            }
        }
    }
}
