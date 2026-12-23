using System;
using System.Collections.Generic;

namespace CoreHush.Core
{
    public sealed class EcoApplyStatus
    {
        public bool Blocked;
        public bool AccessDenied;
        public string Reason;
        public DateTime TimestampUtc;
    }

    internal sealed class EcoProbeEntry
    {
        public int ProbeValue; // 1 = EcoQoS active, 0 = off, -1 = access denied
        public DateTime ProbedUtc;
    }

    public sealed class EcoQosProbeCache
    {
        private readonly object _sync = new object();
        private readonly Dictionary<IdentityKey, EcoProbeEntry> _cache = new Dictionary<IdentityKey, EcoProbeEntry>();
        private readonly Dictionary<string, EcoApplyStatus> _applyStatus = new Dictionary<string, EcoApplyStatus>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<IdentityKey> _priorityKeys = new HashSet<IdentityKey>();

        private const double FullRefreshSeconds = 6.0;
        private const double PriorityRefreshSeconds = 1.5;

        public const int ProbeUnknown = -2;

        public int GetCachedProbe(IdentityKey key)
        {
            lock (_sync)
            {
                EcoProbeEntry e;
                return _cache.TryGetValue(key, out e) ? e.ProbeValue : ProbeUnknown;
            }
        }

        public EcoApplyStatus GetApplyStatus(string target)
        {
            if (string.IsNullOrEmpty(target)) return null;
            lock (_sync)
            {
                EcoApplyStatus s;
                return _applyStatus.TryGetValue(target, out s) ? s : null;
            }
        }

        public void SetApplyStatus(string target, EcoApplyStatus status)
        {
            if (string.IsNullOrEmpty(target)) return;
            lock (_sync)
            {
                if (status == null) _applyStatus.Remove(target);
                else _applyStatus[target] = status;
            }
        }

        public void MarkPriority(IdentityKey key)
        {
            lock (_sync)
            {
                _priorityKeys.Add(key);
            }
        }

        public void InvalidateTarget(string target, List<ProcessEntry> current)
        {
            if (current == null || string.IsNullOrEmpty(target)) return;
            string[] single = new string[] { target };
            lock (_sync)
            {
                for (int i = 0; i < current.Count; i++)
                {
                    ProcessEntry p = current[i];
                    if (RuleMatcher.RuleMatches(p.BaseName, single) || RuleMatcher.RuleMatches(p.RuleTarget, single))
                    {
                        _cache.Remove(p.Key);
                        _priorityKeys.Add(p.Key);
                    }
                }
            }
        }

        // Probes uncached processes immediately (exact chip counts) and refreshes stale entries on a 6s cycle.
        public int ProbeDue(List<ProcessEntry> processes, int maxBudgetPerTick)
        {
            if (processes == null || processes.Count == 0) return 0;
            DateTime now = DateTime.UtcNow;
            HashSet<IdentityKey> live = new HashSet<IdentityKey>();
            List<IdentityKey> priorityDue = new List<IdentityKey>();
            List<IdentityKey> normalDue = new List<IdentityKey>();

            lock (_sync)
            {
                for (int i = 0; i < processes.Count; i++)
                {
                    IdentityKey k = processes[i].Key;
                    live.Add(k);
                    EcoProbeEntry e;
                    bool isPrio = _priorityKeys.Contains(k);
                    if (!_cache.TryGetValue(k, out e))
                    {
                        if (isPrio) priorityDue.Add(k);
                        else normalDue.Add(k);
                    }
                    else if (isPrio && (now - e.ProbedUtc).TotalSeconds >= PriorityRefreshSeconds)
                    {
                        priorityDue.Add(k);
                    }
                    else if ((now - e.ProbedUtc).TotalSeconds >= FullRefreshSeconds)
                    {
                        normalDue.Add(k);
                    }
                }

                // Prune exited processes
                List<IdentityKey> dead = new List<IdentityKey>();
                foreach (IdentityKey k in _cache.Keys)
                {
                    if (!live.Contains(k)) dead.Add(k);
                }
                for (int i = 0; i < dead.Count; i++)
                {
                    _cache.Remove(dead[i]);
                    _priorityKeys.Remove(dead[i]);
                }
            }

            List<IdentityKey> due = new List<IdentityKey>(priorityDue.Count + normalDue.Count);
            due.AddRange(priorityDue);
            due.AddRange(normalDue);

            int count = maxBudgetPerTick > 0 ? Math.Min(due.Count, maxBudgetPerTick) : due.Count;
            int probed = 0;
            for (int i = 0; i < count; i++)
            {
                IdentityKey k = due[i];
                int val = Win32Native.ProbeEcoQoS(k.Pid);
                DateTime probedAt = DateTime.UtcNow;
                lock (_sync)
                {
                    bool wasUncached = !_cache.ContainsKey(k);
                    EcoProbeEntry entry = new EcoProbeEntry();
                    entry.ProbeValue = val;
                    entry.ProbedUtc = probedAt;
                    _cache[k] = entry;
                    // Keep invalidated keys prioritized for one follow-up re-probe after daemon applies.
                    if (!wasUncached) _priorityKeys.Remove(k);
                }
                probed++;
            }
            return probed;
        }
    }
}
