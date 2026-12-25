using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace CoreHush.Core
{
    public sealed class ProcessSampler
    {
        // Verified x64 SYSTEM_PROCESS_INFORMATION offsets (self-tested on startup)
        private const int OffNextEntry = 0;
        private const int OffWorkingSetPrivate = 8;
        private const int OffCreateTime = 32;
        private const int OffUserTime = 40;
        private const int OffKernelTime = 48;
        private const int OffImageNameLength = 56;
        private const int OffImageNameBuffer = 64;
        private const int OffBasePriority = 72;
        private const int OffUniquePid = 80;
        private const int OffWorkingSetSize = 144;
        private const int OffPrivatePageCount = 200;

        private readonly object _svcLock = new object();
        private Dictionary<int, List<ServiceEntry>> _servicesByPid = new Dictionary<int, List<ServiceEntry>>();
        private DateTime _lastServicesRefreshUtc = DateTime.MinValue;
        private int _servicesRefreshInFlight = 0;

        private readonly int _cpuCores = Math.Max(1, Environment.ProcessorCount);
        private bool _selfTestDone;
        private bool _useFallback;
        private string _selfTestNote = "";

        private Dictionary<IdentityKey, long> _prevCpuByKey = new Dictionary<IdentityKey, long>();
        private long _prevWallStopwatchTicks;
        private ulong _prevSysIdle;
        private ulong _prevSysKernel;
        private ulong _prevSysUser;
        private bool _hasPrevSysTimes;
        private bool _hasPrevProcTimes;

        private readonly double[] _cpuHistory = new double[60];
        private int _cpuHistoryCount;
        private int _cpuHistoryHead;

        public bool UsedFallback { get { return _useFallback; } }
        public string SelfTestNote { get { return _selfTestNote; } }

        public ProcessSampler()
        {
            // Prime system CPU times immediately so first UI tick has a real delta quickly
            SampleSystemCpu(false);
        }

        public double[] GetCpuHistorySnapshot()
        {
            lock (_cpuHistory)
            {
                double[] result = new double[_cpuHistoryCount];
                int start = (_cpuHistoryHead - _cpuHistoryCount + _cpuHistory.Length) % _cpuHistory.Length;
                for (int i = 0; i < _cpuHistoryCount; i++)
                {
                    result[i] = _cpuHistory[(start + i) % _cpuHistory.Length];
                }
                return result;
            }
        }

        public Dictionary<int, List<ServiceEntry>> GetServicesSnapshot()
        {
            lock (_svcLock)
            {
                return _servicesByPid;
            }
        }

        public void RefreshServicesSync()
        {
            Dictionary<int, List<ServiceEntry>> map = QueryRunningServices();
            lock (_svcLock)
            {
                _servicesByPid = map;
                _lastServicesRefreshUtc = DateTime.UtcNow;
            }
        }

        public bool AutoRefreshServices = true;

        public void TriggerServicesRefreshIfDue(bool force)
        {
            if (!AutoRefreshServices && !force) return;
            DateTime now = DateTime.UtcNow;
            if (!force && (now - _lastServicesRefreshUtc).TotalSeconds < 10.0) return;
            if (Interlocked.CompareExchange(ref _servicesRefreshInFlight, 1, 0) != 0) return;

            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                try
                {
                    Dictionary<int, List<ServiceEntry>> map = QueryRunningServices();
                    lock (_svcLock)
                    {
                        _servicesByPid = map;
                        _lastServicesRefreshUtc = DateTime.UtcNow;
                    }
                }
                catch { }
                finally
                {
                    Interlocked.Exchange(ref _servicesRefreshInFlight, 0);
                }
            });
        }

        public static Dictionary<int, List<ServiceEntry>> QueryRunningServices()
        {
            Dictionary<int, List<ServiceEntry>> map = new Dictionary<int, List<ServiceEntry>>();
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                    "SELECT ProcessId, Name, DisplayName FROM Win32_Service WHERE State='Running' AND ProcessId > 0"))
                using (ManagementObjectCollection results = searcher.Get())
                {
                    foreach (ManagementObject obj in results)
                    {
                        try
                        {
                            object pidObj = obj["ProcessId"];
                            if (pidObj == null) continue;
                            int pid = Convert.ToInt32(pidObj);
                            if (pid <= 0) continue;

                            string name = obj["Name"] != null ? obj["Name"].ToString().Trim() : "";
                            string disp = obj["DisplayName"] != null ? obj["DisplayName"].ToString().Trim() : "";
                            if (string.IsNullOrEmpty(name) && string.IsNullOrEmpty(disp)) continue;

                            List<ServiceEntry> list;
                            if (!map.TryGetValue(pid, out list))
                            {
                                list = new List<ServiceEntry>();
                                map[pid] = list;
                            }
                            ServiceEntry se = new ServiceEntry();
                            se.Name = name;
                            se.DisplayName = string.IsNullOrEmpty(disp) ? name : disp;
                            list.Add(se);
                        }
                        finally
                        {
                            obj.Dispose();
                        }
                    }
                }
            }
            catch { }
            return map;
        }

        public static Dictionary<int, string> GetVisibleWindowsByPid()
        {
            Dictionary<int, string> windows = new Dictionary<int, string>();
            try
            {
                Win32Native.EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
                {
                    if (Win32Native.IsWindowVisible(hWnd))
                    {
                        int len = Win32Native.GetWindowTextLength(hWnd);
                        if (len > 0)
                        {
                            StringBuilder sb = new StringBuilder(Math.Min(len + 2, 260));
                            Win32Native.GetWindowText(hWnd, sb, sb.Capacity);
                            string title = sb.ToString().Trim();
                            uint pid;
                            Win32Native.GetWindowThreadProcessId(hWnd, out pid);
                            if (pid > 0 && !windows.ContainsKey((int)pid))
                            {
                                windows[(int)pid] = title;
                            }

                            Win32Native.EnumChildWindows(hWnd, delegate(IntPtr childHwnd, IntPtr childParam)
                            {
                                uint childPid;
                                Win32Native.GetWindowThreadProcessId(childHwnd, out childPid);
                                if (childPid > 0 && !windows.ContainsKey((int)childPid))
                                {
                                    windows[(int)childPid] = title;
                                }
                                return true;
                            }, IntPtr.Zero);
                        }
                    }
                    return true;
                }, IntPtr.Zero);
            }
            catch { }
            return windows;
        }

        public SystemStats SampleSystemStats()
        {
            SystemStats stats = new SystemStats();
            stats.CpuCores = _cpuCores;
            stats.TimestampMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            Win32Native.MEMORYSTATUSEX mem = new Win32Native.MEMORYSTATUSEX();
            mem.dwLength = (uint)Marshal.SizeOf(typeof(Win32Native.MEMORYSTATUSEX));
            if (Win32Native.GlobalMemoryStatusEx(ref mem))
            {
                double totalBytes = (double)mem.ullTotalPhys;
                double availBytes = (double)mem.ullAvailPhys;
                double usedBytes = Math.Max(0.0, totalBytes - availBytes);
                double gbDiv = 1024.0 * 1024.0 * 1024.0;
                stats.TotalBytes = totalBytes;
                stats.TotalGb = Math.Round(totalBytes / gbDiv, 1);
                stats.FreeGb = Math.Round(availBytes / gbDiv, 1);
                stats.UsedGb = Math.Round(usedBytes / gbDiv, 1);
                stats.PercentUsed = totalBytes > 0 ? (int)Math.Round((usedBytes / totalBytes) * 100.0) : 0;
            }

            bool hasDelta;
            double cpuPct = SampleSystemCpu(true, out hasDelta);
            stats.CpuPercent = cpuPct;
            stats.HasCpuDelta = hasDelta;
            return stats;
        }

        private double SampleSystemCpu(bool recordHistory)
        {
            bool unused;
            return SampleSystemCpu(recordHistory, out unused);
        }

        private double SampleSystemCpu(bool recordHistory, out bool hasDelta)
        {
            hasDelta = false;
            Win32Native.FILETIME idleFt, kernelFt, userFt;
            if (!Win32Native.GetSystemTimes(out idleFt, out kernelFt, out userFt))
            {
                return 0.0;
            }

            ulong idle = idleFt.ToUInt64();
            ulong kernel = kernelFt.ToUInt64();
            ulong user = userFt.ToUInt64();

            double pct = 0.0;
            if (_hasPrevSysTimes)
            {
                ulong dIdle = idle >= _prevSysIdle ? (idle - _prevSysIdle) : 0;
                ulong dKernel = kernel >= _prevSysKernel ? (kernel - _prevSysKernel) : 0;
                ulong dUser = user >= _prevSysUser ? (user - _prevSysUser) : 0;
                ulong dTotal = dKernel + dUser;
                if (dTotal > 0)
                {
                    double ratio = 1.0 - ((double)dIdle / (double)dTotal);
                    pct = Math.Max(0.0, Math.Min(100.0, Math.Round(ratio * 100.0, 1)));
                    hasDelta = true;
                }
            }

            _prevSysIdle = idle;
            _prevSysKernel = kernel;
            _prevSysUser = user;
            _hasPrevSysTimes = true;

            if (recordHistory && hasDelta)
            {
                lock (_cpuHistory)
                {
                    _cpuHistory[_cpuHistoryHead] = pct;
                    _cpuHistoryHead = (_cpuHistoryHead + 1) % _cpuHistory.Length;
                    if (_cpuHistoryCount < _cpuHistory.Length) _cpuHistoryCount++;
                }
            }
            return pct;
        }

        public Snapshot TakeSnapshot(RuleSet rules, EcoQosProbeCache ecoCache, bool daemonRunning)
        {
            Stopwatch sw = Stopwatch.StartNew();
            TriggerServicesRefreshIfDue(false);

            List<RawProcessSample> rawSamples = SampleProcessesFast(out _useFallback);
            long wallNow = Stopwatch.GetTimestamp();
            double dtSec = _hasPrevProcTimes && wallNow > _prevWallStopwatchTicks
                ? (double)(wallNow - _prevWallStopwatchTicks) / (double)Stopwatch.Frequency
                : 0.0;

            SystemStats sysStats = SampleSystemStats();
            Dictionary<int, string> windowsByPid = GetVisibleWindowsByPid();
            Dictionary<int, List<ServiceEntry>> servicesByPid = GetServicesSnapshot();

            // Build rule lookup sets once per snapshot
            List<string> effRules = rules != null && rules.Efficiency != null ? rules.Efficiency : new List<string>();
            List<string> normRules = rules != null && rules.Normal != null ? rules.Normal : new List<string>();
            List<string> autoKillRules = rules != null && rules.AutoKillOnClose != null ? rules.AutoKillOnClose : new List<string>();
            List<string> banRules = rules != null && rules.BanFromBackground != null ? rules.BanFromBackground : new List<string>();
            Dictionary<string, int> ramLimits = rules != null && rules.RamLimits != null ? rules.RamLimits : new Dictionary<string, int>();
            Dictionary<string, bool> ramEnforce = rules != null && rules.RamLimitEnforce != null ? rules.RamLimitEnforce : new Dictionary<string, bool>();

            Dictionary<string, double> groupRamByBase = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, double> groupRamByLimitKey = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < rawSamples.Count; i++)
            {
                RawProcessSample s = rawSamples[i];
                if (s.Pid <= 0) continue;
                string bn = RuleMatcher.NormalizeRuleTarget(s.ProcessName);
                double mb = (s.HasPrivateWorkingSet ? s.PrivateWorkingSetBytes : s.WorkingSetBytes) / (1024.0 * 1024.0);
                double existing;
                groupRamByBase.TryGetValue(bn, out existing);
                groupRamByBase[bn] = existing + mb;

                if (ramLimits.Count > 0 && !string.Equals(bn, "svchost", StringComparison.Ordinal))
                {
                    foreach (KeyValuePair<string, int> lr in ramLimits)
                    {
                        string[] single = new string[] { lr.Key };
                        if (RuleMatcher.RuleMatches(bn, single) || RuleMatcher.RuleMatches(s.ProcessName, single))
                        {
                            double lsum;
                            groupRamByLimitKey.TryGetValue(lr.Key, out lsum);
                            groupRamByLimitKey[lr.Key] = lsum + mb;
                        }
                    }
                }
            }

            Dictionary<IdentityKey, long> nextCpuByKey = new Dictionary<IdentityKey, long>(rawSamples.Count);
            List<ProcessEntry> entries = new List<ProcessEntry>(rawSamples.Count);
            const double mbDiv = 1024.0 * 1024.0;

            for (int i = 0; i < rawSamples.Count; i++)
            {
                RawProcessSample s = rawSamples[i];
                if (s.Pid <= 0) continue;

                IdentityKey key = new IdentityKey(s.Pid, s.CreateTimeUtcTicks);
                nextCpuByKey[key] = s.CpuTime100ns;

                double cpuPct = 0.0;
                bool hasCpuDelta = false;
                long prevCpu;
                if (dtSec > 0.05 && _prevCpuByKey.TryGetValue(key, out prevCpu) && s.CpuTime100ns >= prevCpu)
                {
                    double dCpuSec = (double)(s.CpuTime100ns - prevCpu) / 10000000.0;
                    cpuPct = Math.Max(0.0, Math.Min(100.0, Math.Round((dCpuSec / (dtSec * _cpuCores)) * 100.0, 1)));
                    hasCpuDelta = true;
                }

                string procName = string.IsNullOrEmpty(s.ProcessName) ? "Unknown" : s.ProcessName;
                string baseName = RuleMatcher.NormalizeRuleTarget(procName);
                bool isSvchost = string.Equals(baseName, "svchost", StringComparison.Ordinal);

                List<ServiceEntry> svcs;
                bool isService = servicesByPid.TryGetValue(s.Pid, out svcs) && svcs != null && svcs.Count > 0;
                bool isSingleSvc = isService && svcs.Count == 1;
                string serviceDesc = "";
                string displayName = procName + ".exe";

                if (isService)
                {
                    StringBuilder sbDesc = new StringBuilder();
                    for (int k = 0; k < svcs.Count; k++)
                    {
                        if (k > 0) sbDesc.Append(", ");
                        sbDesc.Append(svcs[k].DisplayName);
                    }
                    serviceDesc = sbDesc.ToString();
                    string extra = svcs.Count > 1 ? (" (+" + (svcs.Count - 1).ToString() + " more)") : "";
                    if (isSvchost)
                    {
                        displayName = svcs[0].DisplayName + extra + " (svchost.exe)";
                    }
                    else
                    {
                        displayName = procName + ".exe \u2014 " + svcs[0].DisplayName + extra;
                    }
                }

                string ruleTarget = isSvchost
                    ? (isSingleSvc ? RuleMatcher.NormalizeRuleTarget(svcs[0].Name) : null)
                    : baseName;

                bool matchSvcForEco = !isSvchost || isSingleSvc;
                bool svcNorm = false;
                bool svcEff = false;
                if (matchSvcForEco && isService)
                {
                    for (int k = 0; k < svcs.Count; k++)
                    {
                        if (RuleMatcher.RuleMatches(svcs[k].Name, normRules) || RuleMatcher.RuleMatches(svcs[k].DisplayName, normRules))
                            svcNorm = true;
                        if (RuleMatcher.RuleMatches(svcs[k].Name, effRules) || RuleMatcher.RuleMatches(svcs[k].DisplayName, effRules))
                            svcEff = true;
                    }
                }

                bool isPermNorm = (!isSvchost && (RuleMatcher.RuleMatches(baseName, normRules) || RuleMatcher.RuleMatches(procName, normRules))) || svcNorm;
                bool isPermEff = !isPermNorm && ((!isSvchost && (RuleMatcher.RuleMatches(baseName, effRules) || RuleMatcher.RuleMatches(procName, effRules))) || svcEff);
                bool isAutoKill = !isSvchost && (RuleMatcher.RuleMatchesExact(baseName, autoKillRules) || RuleMatcher.RuleMatchesExact(procName, autoKillRules));
                bool isBanned = !isSvchost && (RuleMatcher.RuleMatchesExact(baseName, banRules) || RuleMatcher.RuleMatchesExact(procName, banRules));

                string permanentMode = isPermEff ? "efficiency" : (isPermNorm ? "normal" : "none");

                int ramLimitMb = 0;
                string ramLimitKey = null;
                double ramLimitGroupMb = 0.0;
                bool enforceLimit = false;
                if (!isSvchost && ramLimits.Count > 0)
                {
                    foreach (KeyValuePair<string, int> lr in ramLimits)
                    {
                        string[] single = new string[] { lr.Key };
                        if (RuleMatcher.RuleMatches(baseName, single) || RuleMatcher.RuleMatches(procName, single))
                        {
                            ramLimitKey = lr.Key;
                            ramLimitMb = lr.Value;
                            groupRamByLimitKey.TryGetValue(lr.Key, out ramLimitGroupMb);
                            ramLimitGroupMb = Math.Round(ramLimitGroupMb, 1);
                            bool enf;
                            enforceLimit = ramEnforce.TryGetValue(lr.Key, out enf) && enf;
                            break;
                        }
                    }
                }

                double wsMb = Math.Round(s.WorkingSetBytes / mbDiv, 1);
                double privMb = s.HasPrivateWorkingSet ? Math.Round(s.PrivateWorkingSetBytes / mbDiv, 1) : wsMb;
                double privBytesMb = Math.Round(s.PrivateBytes / mbDiv, 1);
                double grpRam;
                groupRamByBase.TryGetValue(baseName, out grpRam);

                int ecoProbe = ecoCache != null ? ecoCache.GetCachedProbe(key) : 0;
                bool isEff = ecoProbe == 1;
                EcoStatus ecoStatus = isEff ? EcoStatus.Active : EcoStatus.None;
                string ecoReason = null;

                if (string.Equals(permanentMode, "efficiency", StringComparison.Ordinal) && !isEff)
                {
                    EcoApplyStatus applyStatus = ecoCache != null ? ecoCache.GetApplyStatus(ruleTarget ?? baseName) : null;
                    if (ecoProbe == -1 || (applyStatus != null && applyStatus.Blocked))
                    {
                        ecoStatus = EcoStatus.Blocked;
                        ecoReason = (applyStatus != null && !string.IsNullOrEmpty(applyStatus.Reason))
                            ? applyStatus.Reason
                            : "Blocked by Windows (access denied to protected or elevated process)";
                    }
                    else if (!daemonRunning)
                    {
                        ecoStatus = EcoStatus.Unavailable;
                        ecoReason = "Watcher daemon is offline";
                    }
                    else if (ecoProbe == EcoQosProbeCache.ProbeUnknown && applyStatus == null)
                    {
                        ecoStatus = EcoStatus.Retrying;
                        ecoReason = "Checking Efficiency mode status\u2026";
                    }
                    else if (applyStatus != null && (DateTime.UtcNow - applyStatus.TimestampUtc).TotalSeconds < 15.0)
                    {
                        ecoStatus = EcoStatus.Retrying;
                        ecoReason = !string.IsNullOrEmpty(applyStatus.Reason) ? applyStatus.Reason : "Applying Efficiency mode via watcher\u2026";
                    }
                    else
                    {
                        ecoStatus = EcoStatus.Blocked;
                        ecoReason = "Windows refused Efficiency mode or watcher could not apply it (check Administrator privileges)";
                    }
                }

                string winTitle;
                bool hasWindow = windowsByPid.TryGetValue(s.Pid, out winTitle);
                long? startMs = null;
                if (s.CreateTimeUtcTicks > 0)
                {
                    try
                    {
                        DateTime dtUtc = new DateTime(s.CreateTimeUtcTicks, DateTimeKind.Utc);
                        startMs = new DateTimeOffset(dtUtc).ToUnixTimeMilliseconds();
                    }
                    catch { }
                }

                ProcessEntry entry = new ProcessEntry();
                entry.Key = key;
                entry.Pid = s.Pid;
                entry.BaseName = baseName;
                entry.RawName = procName + ".exe";
                entry.DisplayName = displayName;
                entry.RuleTarget = ruleTarget;
                entry.ServiceDescription = serviceDesc;
                entry.IsService = isService;
                entry.HasWindow = hasWindow;
                entry.WindowTitle = winTitle ?? "";
                entry.RamMb = privMb;
                entry.WorkingSetMb = wsMb;
                entry.PrivateBytesMb = privBytesMb;
                entry.RamApprox = !s.HasPrivateWorkingSet;
                entry.StartTimeMs = startMs;
                entry.CpuSec = Math.Round((double)s.CpuTime100ns / 10000000.0, 1);
                entry.CpuPercent = cpuPct;
                entry.HasCpuDelta = hasCpuDelta;
                entry.Priority = RuleMatcher.ResolvePriorityName(s.BasePriority);
                entry.EcoProbeValue = ecoProbe;
                entry.IsEfficiency = isEff;
                entry.EcoStatus = ecoStatus;
                entry.EcoReason = ecoReason;
                entry.PermanentMode = permanentMode;
                entry.IsAutoKillOnClose = isAutoKill;
                entry.IsBannedFromBackground = isBanned;
                entry.IsProtected = ProtectedApps.IsProtectedFromTermination(baseName);
                entry.RamLimitMb = ramLimitMb;
                entry.RamLimitKey = ramLimitKey;
                entry.RamLimitGroupMb = ramLimitGroupMb;
                entry.RamLimitEnforce = enforceLimit;
                entry.GroupRamMb = Math.Round(grpRam, 1);
                entry.IsRunning = true;
                entry.IsSynthesized = false;
                entries.Add(entry);
            }

            _prevCpuByKey = nextCpuByKey;
            _prevWallStopwatchTicks = wallNow;
            _hasPrevProcTimes = true;
            sw.Stop();

            Snapshot snap = new Snapshot();
            snap.TimestampMs = sysStats.TimestampMs;
            snap.SampleDurationMs = Math.Round(sw.Elapsed.TotalMilliseconds, 2);
            snap.UsedFallback = _useFallback;
            snap.System = sysStats;
            snap.Processes = entries;
            return snap;
        }

        private List<RawProcessSample> SampleProcessesFast(out bool usedFallback)
        {
            if (!_useFallback && IntPtr.Size == 8)
            {
                List<RawProcessSample> ntList = SampleViaNtQuery();
                if (ntList != null && ntList.Count > 0)
                {
                    if (!_selfTestDone)
                    {
                        _selfTestDone = true;
                        if (!VerifySelfProcessOffset(ntList))
                        {
                            _useFallback = true;
                            _selfTestNote = "NT offset self-test mismatch; fell back to Process API.";
                            usedFallback = true;
                            return SampleViaProcessApi();
                        }
                        _selfTestNote = "NT offset self-test passed.";
                    }
                    usedFallback = false;
                    return ntList;
                }
            }

            usedFallback = true;
            return SampleViaProcessApi();
        }

        private static bool VerifySelfProcessOffset(List<RawProcessSample> list)
        {
            try
            {
                int myPid;
                string myName;
                using (Process cur = Process.GetCurrentProcess())
                {
                    myPid = cur.Id;
                    myName = cur.ProcessName;
                }
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i].Pid == myPid)
                    {
                        return string.Equals(list[i].ProcessName, myName, StringComparison.OrdinalIgnoreCase) &&
                               list[i].WorkingSetBytes > 1024 * 1024;
                    }
                }
            }
            catch { }
            return false;
        }

        private static List<RawProcessSample> SampleViaNtQuery()
        {
            int len = 1024 * 1024;
            IntPtr buf = IntPtr.Zero;
            try
            {
                buf = Marshal.AllocHGlobal(len);
                int retLen;
                int status = Win32Native.NtQuerySystemInformation(Win32Native.SystemProcessInformation, buf, len, out retLen);
                int attempts = 0;
                while (status == Win32Native.STATUS_INFO_LENGTH_MISMATCH && attempts < 5)
                {
                    Marshal.FreeHGlobal(buf);
                    buf = IntPtr.Zero;
                    len = Math.Max(retLen + 65536, len * 2);
                    buf = Marshal.AllocHGlobal(len);
                    status = Win32Native.NtQuerySystemInformation(Win32Native.SystemProcessInformation, buf, len, out retLen);
                    attempts++;
                }
                if (status != 0) return null;

                List<RawProcessSample> list = new List<RawProcessSample>(256);
                IntPtr cur = buf;
                while (true)
                {
                    int nextOffset = Marshal.ReadInt32(cur, OffNextEntry);
                    int pid = (int)Marshal.ReadInt64(cur, OffUniquePid);
                    if (pid > 0)
                    {
                        long privWs = Marshal.ReadInt64(cur, OffWorkingSetPrivate);
                        long ws = Marshal.ReadInt64(cur, OffWorkingSetSize);
                        long privBytes = Marshal.ReadInt64(cur, OffPrivatePageCount);
                        long createFileTime = Marshal.ReadInt64(cur, OffCreateTime);
                        long userTime = Marshal.ReadInt64(cur, OffUserTime);
                        long kernelTime = Marshal.ReadInt64(cur, OffKernelTime);
                        int basePrio = Marshal.ReadInt32(cur, OffBasePriority);

                        ushort nameByteLen = (ushort)Marshal.ReadInt16(cur, OffImageNameLength);
                        IntPtr nameBuf = Marshal.ReadIntPtr(cur, OffImageNameBuffer);
                        string imageName = "";
                        if (nameByteLen > 0 && nameBuf != IntPtr.Zero)
                        {
                            imageName = Marshal.PtrToStringUni(nameBuf, nameByteLen / 2);
                            if (imageName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                            {
                                imageName = imageName.Substring(0, imageName.Length - 4);
                            }
                        }

                        long createUtcTicks = 0;
                        if (createFileTime > 0)
                        {
                            try
                            {
                                createUtcTicks = DateTime.FromFileTimeUtc(createFileTime).Ticks;
                            }
                            catch { }
                        }

                        RawProcessSample sample = new RawProcessSample();
                        sample.Pid = pid;
                        sample.ProcessName = imageName;
                        sample.PrivateWorkingSetBytes = privWs >= 0 ? privWs : 0;
                        sample.HasPrivateWorkingSet = privWs >= 0;
                        sample.WorkingSetBytes = ws >= 0 ? ws : 0;
                        sample.PrivateBytes = privBytes >= 0 ? privBytes : 0;
                        sample.CpuTime100ns = Math.Max(0, userTime) + Math.Max(0, kernelTime);
                        sample.CreateTimeUtcTicks = createUtcTicks;
                        sample.BasePriority = basePrio;
                        list.Add(sample);
                    }

                    if (nextOffset == 0) break;
                    cur = IntPtr.Add(cur, nextOffset);
                }
                return list;
            }
            catch
            {
                return null;
            }
            finally
            {
                if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf);
            }
        }

        private static List<RawProcessSample> SampleViaProcessApi()
        {
            List<RawProcessSample> list = new List<RawProcessSample>(256);
            Process[] procs = null;
            try
            {
                procs = Process.GetProcesses();
                for (int i = 0; i < procs.Length; i++)
                {
                    Process p = procs[i];
                    try
                    {
                        RawProcessSample s = new RawProcessSample();
                        s.Pid = p.Id;
                        s.ProcessName = p.ProcessName;
                        s.WorkingSetBytes = p.WorkingSet64;
                        s.PrivateWorkingSetBytes = p.WorkingSet64;
                        s.HasPrivateWorkingSet = false;
                        s.PrivateBytes = p.PrivateMemorySize64;
                        s.BasePriority = p.BasePriority;
                        try { s.CpuTime100ns = p.TotalProcessorTime.Ticks; } catch { }
                        try { s.CreateTimeUtcTicks = p.StartTime.ToUniversalTime().Ticks; } catch { }
                        list.Add(s);
                    }
                    catch { }
                }
            }
            catch { }
            finally
            {
                if (procs != null)
                {
                    for (int i = 0; i < procs.Length; i++)
                    {
                        try { procs[i].Dispose(); } catch { }
                    }
                }
            }
            return list;
        }
    }
}
