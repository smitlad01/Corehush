using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Net;
using System.Web.Script.Serialization;

namespace AutoEfficiency {
    static class Program {
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetPriorityClass(IntPtr hProcess, uint dwPriorityClass);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetProcessInformation(
            IntPtr hProcess,
            int ProcessInformationClass,
            ref PROCESS_POWER_THROTTLING_STATE ProcessInformation,
            uint ProcessInformationSize
        );

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool CloseHandle(IntPtr hObject);

        [DllImport("ntdll.dll")]
        static extern int NtQuerySystemInformation(
            int SystemInformationClass,
            IntPtr SystemInformation,
            int SystemInformationLength,
            out int ReturnLength
        );

        [DllImport("psapi.dll", SetLastError = true)]
        static extern bool EmptyWorkingSet(IntPtr hProcess);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetProcessWorkingSetSizeEx(
            IntPtr hProcess,
            IntPtr dwMinimumWorkingSetSize,
            IntPtr dwMaximumWorkingSetSize,
            uint Flags
        );

        [DllImport("user32.dll")]
        static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
        [DllImport("user32.dll")]
        static extern bool EnumChildWindows(IntPtr hwndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);
        delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [StructLayout(LayoutKind.Sequential)]
        struct RECT {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        static extern bool Process32First(IntPtr hSnapshot, ref PROCESSENTRY32 lppe);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        static extern bool Process32Next(IntPtr hSnapshot, ref PROCESSENTRY32 lppe);

        const uint TH32CS_SNAPPROCESS = 0x00000002;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        struct PROCESSENTRY32 {
            public uint dwSize;
            public uint cntUsage;
            public uint th32ProcessID;
            public IntPtr th32DefaultHeapID;
            public uint th32ModuleID;
            public uint cntThreads;
            public uint th32ParentProcessID;
            public int pcPriClassBase;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szExeFile;
        }

        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        static extern int GetWindowTextLength(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        static extern IntPtr OpenDesktop(string lpszDesktop, uint dwFlags, bool fInherit, uint dwDesiredAccess);

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool SetThreadDesktop(IntPtr hDesktop);

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool CloseDesktop(IntPtr hDesktop);

        const uint DESKTOP_ALL = 0x01FF;

        static void EnsureDefaultDesktopAttached() {
            try {
                IntPtr hDesktop = OpenDesktop("Default", 0, false, DESKTOP_ALL);
                if (hDesktop != IntPtr.Zero) {
                    try {
                        SetThreadDesktop(hDesktop);
                    } finally {
                        CloseDesktop(hDesktop);
                    }
                }
            } catch {}
        }

        const uint PROCESS_SET_INFORMATION = 0x0200;
        const uint PROCESS_SET_QUOTA = 0x0100;
        const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        const uint IDLE_PRIORITY_CLASS = 0x00000040;
        const uint NORMAL_PRIORITY_CLASS = 0x00000020;
        const int ProcessPowerThrottling = 4;
        const uint PROCESS_POWER_THROTTLING_CURRENT_VERSION = 1;
        const uint PROCESS_POWER_THROTTLING_EXECUTION_SPEED = 0x1;
        const uint PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION = 0x4;
        const uint QUOTA_LIMITS_HARDWS_MIN_DISABLE = 0x00000002;
        const uint QUOTA_LIMITS_HARDWS_MAX_DISABLE = 0x00000008;

        const double RamGroupCooldownSeconds = 5.0;
        const double RamPidCooldownSeconds = 15.0;
        const double RamWindowPidCooldownSeconds = 30.0;
        const double RamHysteresisRatio = 0.92;

        [StructLayout(LayoutKind.Sequential)]
        struct PROCESS_POWER_THROTTLING_STATE {
            public uint Version;
            public uint ControlMask;
            public uint StateMask;
        }

        static readonly object LogLock = new object();
        const long MaxLogBytes = 512 * 1024;

        static void Log(string msg) {
            try {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string logFile = Path.Combine(baseDir, "watcher.log");
                lock (LogLock) {
                    if (File.Exists(logFile)) {
                        var fi = new FileInfo(logFile);
                        if (fi.Length >= MaxLogBytes) {
                            string backupFile = Path.Combine(baseDir, "watcher.log.1");
                            try {
                                if (File.Exists(backupFile)) File.Delete(backupFile);
                                File.Move(logFile, backupFile);
                            } catch {}
                        }
                    }
                    File.AppendAllText(logFile, string.Format("[{0:yyyy-MM-dd HH:mm:ss}] {1}\r\n", DateTime.Now, msg));
                }
            } catch {}
        }

        static bool ApplyEfficiencyMode(int pid) {
            IntPtr h = OpenProcess(PROCESS_SET_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return false;
            try {
                SetPriorityClass(h, IDLE_PRIORITY_CLASS);

                uint flags = PROCESS_POWER_THROTTLING_EXECUTION_SPEED | PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION;
                var state = new PROCESS_POWER_THROTTLING_STATE {
                    Version = PROCESS_POWER_THROTTLING_CURRENT_VERSION,
                    ControlMask = flags,
                    StateMask = flags
                };
                return SetProcessInformation(h, ProcessPowerThrottling, ref state, (uint)Marshal.SizeOf(typeof(PROCESS_POWER_THROTTLING_STATE)));
            } catch {
                return false;
            } finally {
                CloseHandle(h);
            }
        }

        static bool ApplyNormalMode(int pid) {
            IntPtr h = OpenProcess(PROCESS_SET_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return false;
            try {
                SetPriorityClass(h, NORMAL_PRIORITY_CLASS);

                uint flags = PROCESS_POWER_THROTTLING_EXECUTION_SPEED | PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION;
                var state = new PROCESS_POWER_THROTTLING_STATE {
                    Version = PROCESS_POWER_THROTTLING_CURRENT_VERSION,
                    ControlMask = flags,
                    StateMask = 0
                };
                return SetProcessInformation(h, ProcessPowerThrottling, ref state, (uint)Marshal.SizeOf(typeof(PROCESS_POWER_THROTTLING_STATE)));
            } catch {
                return false;
            } finally {
                CloseHandle(h);
            }
        }

        static void EnsureGatewayDashboardLaunched() {
            try {
                if (Process.GetProcessesByName("CoreHush").Length > 0) return;
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string launcher = Path.Combine(baseDir, "CoreHush.exe");
                if (File.Exists(launcher)) {
                    ProcessStartInfo psi = new ProcessStartInfo();
                    psi.FileName = launcher;
                    psi.WorkingDirectory = baseDir;
                    psi.UseShellExecute = true;
                    Process.Start(psi);
                }
            } catch {}
        }

        static readonly HashSet<string> MissingOmenServices = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        static void EnsureOmenServicesStarted() {
            string[] omenServices = new string[] { "HPOmenCap", "HPSysInfoCap", "HPAppHelperCap", "HPNetworkCap" };
            HashSet<string> installedServices = null;
            try {
                installedServices = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var s in ServiceController.GetServices()) {
                    installedServices.Add(s.ServiceName);
                    s.Dispose();
                }
            } catch {
                installedServices = null;
            }

            foreach (var svcName in omenServices) {
                if (MissingOmenServices.Contains(svcName)) continue;
                if (installedServices != null && !installedServices.Contains(svcName)) {
                    MissingOmenServices.Add(svcName);
                    continue;
                }
                try {
                    using (var sc = new ServiceController(svcName)) {
                        var status = sc.Status;
                        if (status == ServiceControllerStatus.Stopped || status == ServiceControllerStatus.Paused) {
                            try {
                                var psi = new ProcessStartInfo("sc.exe", "config " + svcName + " start= auto") {
                                    CreateNoWindow = true,
                                    UseShellExecute = false
                                };
                                using (var p = Process.Start(psi)) {
                                    if (p != null) p.WaitForExit(1000);
                                }
                            } catch {}
                            sc.Start();
                            Log("Self-healed Omen hardware service: " + svcName);
                        }
                    }
                } catch (InvalidOperationException ex) {
                    var w32 = ex.InnerException as Win32Exception;
                    if (w32 != null && w32.NativeErrorCode == 1060) {
                        MissingOmenServices.Add(svcName);
                    } else {
                        Log("Service " + svcName + " check error: " + ex.Message);
                    }
                } catch (Exception ex) {
                    Log("Service " + svcName + " check error: " + ex.Message);
                }
            }
        }

        static readonly string[] TerminationExcludes = new string[] {
            "wuauserv", "usosvc", "tiworker", "trustedinstaller", "svchost",
            "system", "idle", "registry", "explorer", "taskmgr",
            "msmpeng", "securityhealthservice",
            "csrss", "lsass", "winlogon", "wininit", "smss", "services", "dwm"
        };

        // Core Windows UI executables kept at Normal speed so shell stays responsive
        static readonly string[] GuiAppsNormalPriority = new string[] {
            "taskmgr", "explorer"
        };

        static readonly string[] ProtectedCoreApps = new string[] {
            "explorer", "taskmgr", "msmpeng", "securityhealthservice",
            "csrss", "lsass", "winlogon", "wininit",
            "smss", "services", "svchost", "dwm"
        };

        static readonly string[] QuarantineBlockedBrowsers = new string[] {
            "chrome", "brave", "msedge", "firefox", "opera", "vivaldi",
            "chromium", "arc", "zen", "waterfox", "librewolf"
        };

        static bool IsQuarantineBlockedBrowser(string name) {
            string lower = (name ?? "").ToLowerInvariant().Trim();
            if (lower.EndsWith(".exe")) lower = lower.Substring(0, lower.Length - 4).Trim();
            foreach (var b in QuarantineBlockedBrowsers) {
                if (string.Equals(lower, b, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        static bool IsProtected(string name) {
            string lower = name.ToLowerInvariant();
            foreach (var app in ProtectedCoreApps) {
                if (lower.IndexOf(app, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        static bool IsGuiAppNormal(string name) {
            string lower = name.ToLowerInvariant();
            foreach (var app in GuiAppsNormalPriority) {
                if (lower.IndexOf(app, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        static AutoResetEvent wakeSignal = new AutoResetEvent(false);
        static volatile bool ForceRulesReload = false;
        static List<string> EfficiencyRules = new List<string>();
        static List<string> NormalRules = new List<string>();
        static List<string> AutoKillOnCloseRules = new List<string>();
        static List<string> BanFromBackgroundRules = new List<string>();
        static Dictionary<string, long> RamLimitRulesBytes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        static HashSet<string> RamLimitEnforceTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static Dictionary<string, DateTime> LastRamTrimTime = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        static Dictionary<int, DateTime> LastPidRamTrimTime = new Dictionary<int, DateTime>();
        static DateTime LastRulesModTime = DateTime.MinValue;
        static string CurrentRulesPath = "";
        static long LastRulesLength = -1;
        static string LastRulesJson = "";
        static readonly List<FileSystemWatcher> ActiveWatchers = new List<FileSystemWatcher>();
        static Dictionary<int, List<string>> ServicesByPid = new Dictionary<int, List<string>>();
        static DateTime LastServicesRefresh = DateTime.MinValue;

        // Tracks app window state (auto-kill only fires after a visible window closes)
        static Dictionary<string, bool> WindowWasActive = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        static Dictionary<string, DateTime> WindowClosedTime = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        static Dictionary<string, HashSet<int>> KnownPidsByTarget = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
        const double AutoKillCloseGraceSeconds = 2.5;

        static void StartNamedPipeServer() {
            Thread pipeThread = new Thread(new ThreadStart(NamedPipeServerLoop));
            pipeThread.IsBackground = true;
            pipeThread.Start();
        }

        static void NamedPipeServerLoop() {
            Log("NamedPipeServerLoop started (listening on CoreHushSync)");
            while (true) {
                try {
                    PipeSecurity pipeSecurity = new PipeSecurity();
                    SecurityIdentifier worldSid = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
                    pipeSecurity.AddAccessRule(new PipeAccessRule(worldSid, PipeAccessRights.ReadWrite, AccessControlType.Allow));

                    using (NamedPipeServerStream pipeServer = new NamedPipeServerStream(
                        "CoreHushSync",
                        PipeDirection.InOut,
                        NamedPipeServerStream.MaxAllowedServerInstances,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous,
                        1024,
                        1024,
                        pipeSecurity)) {

                        pipeServer.WaitForConnection();
                        try {
                            byte[] buffer = new byte[512];
                            IAsyncResult ar = pipeServer.BeginRead(buffer, 0, buffer.Length, null, null);
                            if (!ar.AsyncWaitHandle.WaitOne(2000)) {
                                Log("Pipe read timed out (2000ms); closing idle client.");
                                pipeServer.Close();
                            } else {
                                int bytesRead = pipeServer.EndRead(ar);
                                string cmd = bytesRead > 0 ? Encoding.UTF8.GetString(buffer, 0, bytesRead).Trim() : "";
                                Log("Named pipe command received: " + cmd);
                                ForceRulesReload = true;
                                wakeSignal.Set();
                            }
                        } catch (Exception ex) {
                            Log("Pipe read error: " + ex.Message);
                        }
                    }
                } catch (Exception ex) {
                    Log("Named pipe server error: " + ex.Message);
                    Thread.Sleep(500);
                }
            }
        }

        static void SetupFileSystemWatchers() {
            try {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                SetupWatcherForDir(baseDir);

                string appDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AutoEfficiencyWatcher");
                if (!Directory.Exists(appDataDir)) {
                    try { Directory.CreateDirectory(appDataDir); } catch {}
                }
                if (Directory.Exists(appDataDir) && !string.Equals(baseDir.TrimEnd('\\', '/'), appDataDir.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)) {
                    SetupWatcherForDir(appDataDir);
                }
            } catch (Exception ex) {
                Log("SetupFileSystemWatchers error: " + ex.Message);
            }
        }

        static void SetupWatcherForDir(string dir) {
            try {
                FileSystemWatcher fsw = new FileSystemWatcher(dir, "rules.json");
                fsw.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size;
                FileSystemEventHandler changeHandler = new FileSystemEventHandler(OnRulesFileChanged);
                fsw.Changed += changeHandler;
                fsw.Created += changeHandler;
                fsw.Renamed += new RenamedEventHandler(OnRulesFileRenamed);
                fsw.EnableRaisingEvents = true;
                ActiveWatchers.Add(fsw);
            } catch (Exception ex) {
                Log("Watcher error for " + dir + ": " + ex.Message);
            }
        }

        static void OnRulesFileChanged(object sender, FileSystemEventArgs e) {
            Log("FileSystemWatcher detected rules change: " + e.FullPath);
            wakeSignal.Set();
        }

        static void OnRulesFileRenamed(object sender, RenamedEventArgs e) {
            Log("FileSystemWatcher detected rules rename: " + e.FullPath);
            wakeSignal.Set();
        }

        static string GetEffectiveRulesPath() {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string baseRules = Path.Combine(baseDir, "rules.json");
            string appDataRules = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AutoEfficiencyWatcher\\rules.json");

            bool baseExists = File.Exists(baseRules);
            bool appDataExists = File.Exists(appDataRules);

            if (baseExists && appDataExists) {
                DateTime baseTime = File.GetLastWriteTimeUtc(baseRules);
                DateTime appDataTime = File.GetLastWriteTimeUtc(appDataRules);
                return (appDataTime > baseTime) ? appDataRules : baseRules;
            } else if (appDataExists) {
                return appDataRules;
            } else if (baseExists) {
                return baseRules;
            }
            return baseRules;
        }

        static List<string> ParseJsonArray(Dictionary<string, object> root, string key) {
            var list = new List<string>();
            if (root == null) return list;
            object rawVal = null;
            foreach (var kvp in root) {
                if (string.Equals(kvp.Key, key, StringComparison.OrdinalIgnoreCase)) {
                    rawVal = kvp.Value;
                    break;
                }
            }
            var items = rawVal as IEnumerable;
            if (items == null || rawVal is string) return list;
            foreach (var item in items) {
                if (item == null) continue;
                string val = item.ToString().Trim().ToLowerInvariant();
                if (val.EndsWith(".exe")) val = val.Substring(0, val.Length - 4);
                if (!string.IsNullOrEmpty(val) && !list.Contains(val)) list.Add(val);
            }
            return list;
        }

        static Dictionary<string, long> ParseRamLimits(Dictionary<string, object> root) {
            var dict = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            if (root == null) return dict;
            object rawVal = null;
            foreach (var kvp in root) {
                if (string.Equals(kvp.Key, "ram_limits", StringComparison.OrdinalIgnoreCase)) {
                    rawVal = kvp.Value;
                    break;
                }
            }
            var map = rawVal as Dictionary<string, object>;
            if (map == null) return dict;
            foreach (var kvp in map) {
                string key = (kvp.Key ?? "").Trim().ToLowerInvariant();
                if (key.EndsWith(".exe")) key = key.Substring(0, key.Length - 4);
                long mb;
                if (!string.IsNullOrEmpty(key) && kvp.Value != null && long.TryParse(kvp.Value.ToString(), out mb) && mb > 0) {
                    dict[key] = mb * 1024L * 1024L;
                }
            }
            return dict;
        }

        static HashSet<string> ParseRamLimitEnforce(Dictionary<string, object> root) {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (root == null) return set;
            object rawVal = null;
            foreach (var kvp in root) {
                if (string.Equals(kvp.Key, "ram_limit_enforce", StringComparison.OrdinalIgnoreCase)) {
                    rawVal = kvp.Value;
                    break;
                }
            }
            var map = rawVal as Dictionary<string, object>;
            if (map == null) return set;
            foreach (var kvp in map) {
                string key = (kvp.Key ?? "").Trim().ToLowerInvariant();
                if (key.EndsWith(".exe")) key = key.Substring(0, key.Length - 4);
                bool enabled = false;
                if (!string.IsNullOrEmpty(key) && kvp.Value != null && bool.TryParse(kvp.Value.ToString(), out enabled) && enabled) {
                    set.Add(key);
                }
            }
            return set;
        }

        static bool LoadRules(string rulesPath) {
            try {
                if (!File.Exists(rulesPath)) return false;
                var fi = new FileInfo(rulesPath);
                if (!ForceRulesReload &&
                    fi.LastWriteTimeUtc == LastRulesModTime &&
                    fi.Length == LastRulesLength &&
                    string.Equals(rulesPath, CurrentRulesPath, StringComparison.OrdinalIgnoreCase)) {
                    return false;
                }

                ForceRulesReload = false;
                LastRulesModTime = fi.LastWriteTimeUtc;
                LastRulesLength = fi.Length;
                CurrentRulesPath = rulesPath;
                string json = File.ReadAllText(rulesPath);
                if (string.Equals(json, LastRulesJson, StringComparison.Ordinal)) {
                    return false;
                }
                LastRulesJson = json;

                var serializer = new JavaScriptSerializer();
                var root = serializer.Deserialize<Dictionary<string, object>>(json);

                EfficiencyRules = ParseJsonArray(root, "efficiency");
                NormalRules = ParseJsonArray(root, "normal");
                AutoKillOnCloseRules = ParseJsonArray(root, "auto_kill_on_close");
                BanFromBackgroundRules = ParseJsonArray(root, "ban_from_background");
                RamLimitRulesBytes = ParseRamLimits(root);
                RamLimitEnforceTargets = ParseRamLimitEnforce(root);
                Log(string.Format("Rules reloaded from {0}. Efficiency={1}, Normal={2}, AutoKill={3}, Ban={4}, RamLimits={5}",
                    rulesPath, EfficiencyRules.Count, NormalRules.Count, AutoKillOnCloseRules.Count, BanFromBackgroundRules.Count, RamLimitRulesBytes.Count));
                return true;
            } catch (Exception ex) {
                Log("LoadRules error: " + ex.Message);
                return false;
            }
        }

        static bool ExactMatchesRule(string procName, string rawItem) {
            if (string.IsNullOrEmpty(procName) || string.IsNullOrEmpty(rawItem)) return false;
            string lower = procName.ToLowerInvariant().Trim();
            if (lower.EndsWith(".exe")) lower = lower.Substring(0, lower.Length - 4);
            string item = rawItem.ToLowerInvariant().Trim();
            if (item.EndsWith(".exe")) item = item.Substring(0, item.Length - 4);
            if (string.IsNullOrEmpty(item)) return false;
            return lower.Equals(item, StringComparison.Ordinal);
        }

        static bool ExactMatchesList(string procName, List<string> list) {
            if (string.IsNullOrEmpty(procName) || list == null || list.Count == 0) return false;
            foreach (var rawItem in list) {
                if (ExactMatchesRule(procName, rawItem)) return true;
            }
            return false;
        }

        static bool MatchesRule(string procName, string rawItem) {
            if (string.IsNullOrEmpty(procName) || string.IsNullOrEmpty(rawItem)) return false;
            string lower = procName.ToLowerInvariant().Trim();
            if (lower.EndsWith(".exe")) lower = lower.Substring(0, lower.Length - 4);
            string item = rawItem.ToLowerInvariant().Trim();
            if (item.EndsWith(".exe")) item = item.Substring(0, item.Length - 4);
            if (string.IsNullOrEmpty(item)) return false;
            if (lower.Equals(item, StringComparison.Ordinal)) return true;
            if (item.Length >= 4 && lower.IndexOf(item, StringComparison.Ordinal) >= 0) return true;
            if (lower.Length >= 4 && item.StartsWith(lower + " ", StringComparison.Ordinal)) return true;
            return false;
        }

        static bool MatchesList(string procName, List<string> list) {
            if (string.IsNullOrEmpty(procName) || list == null || list.Count == 0) return false;
            foreach (var rawItem in list) {
                if (MatchesRule(procName, rawItem)) return true;
            }
            return false;
        }

        static bool MatchesAny(IEnumerable<string> names, List<string> list) {
            if (names == null || list == null || list.Count == 0) return false;
            foreach (var n in names) {
                if (MatchesList(n, list)) return true;
            }
            return false;
        }

        static bool IsTerminationExcluded(string name) {
            string lower = (name ?? "").ToLowerInvariant();
            foreach (var exc in TerminationExcludes) {
                if (lower.Equals(exc, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        static void RefreshServicesByPid() {
            try {
                var map = new Dictionary<int, List<string>>();
                using (var searcher = new ManagementObjectSearcher("SELECT ProcessId, Name, DisplayName FROM Win32_Service WHERE State='Running' AND ProcessId > 0"))
                using (var results = searcher.Get()) {
                    foreach (ManagementObject obj in results) {
                        try {
                            int pid = Convert.ToInt32(obj["ProcessId"]);
                            if (pid <= 0) continue;
                            List<string> list;
                            if (!map.TryGetValue(pid, out list)) {
                                list = new List<string>();
                                map[pid] = list;
                            }
                            string svcName = obj["Name"] != null ? obj["Name"].ToString().Trim() : "";
                            string dispName = obj["DisplayName"] != null ? obj["DisplayName"].ToString().Trim() : "";
                            if (!string.IsNullOrEmpty(svcName) && !list.Contains(svcName)) list.Add(svcName);
                            if (!string.IsNullOrEmpty(dispName) && !list.Contains(dispName)) list.Add(dispName);
                        } finally {
                            obj.Dispose();
                        }
                    }
                }
                ServicesByPid = map;
                LastServicesRefresh = DateTime.UtcNow;
            } catch {}
        }

        static HashSet<int> GetForegroundPids() {
            var fgPids = new HashSet<int>();
            try {
                IntPtr fgHwnd = GetForegroundWindow();
                if (fgHwnd != IntPtr.Zero) {
                    uint pid;
                    GetWindowThreadProcessId(fgHwnd, out pid);
                    if (pid > 0) fgPids.Add((int)pid);
                    EnumChildWindows(fgHwnd, delegate(IntPtr childHwnd, IntPtr lParam) {
                        uint childPid;
                        GetWindowThreadProcessId(childHwnd, out childPid);
                        if (childPid > 0) fgPids.Add((int)childPid);
                        return true;
                    }, IntPtr.Zero);
                }
            } catch {}
            return fgPids;
        }

        static Dictionary<int, int> GetParentPidMap() {
            var map = new Dictionary<int, int>();
            IntPtr snap = IntPtr.Zero;
            try {
                snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
                if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return map;
                var pe = new PROCESSENTRY32();
                pe.dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32));
                if (Process32First(snap, ref pe)) {
                    do {
                        if (pe.th32ProcessID > 0) {
                            map[(int)pe.th32ProcessID] = (int)pe.th32ParentProcessID;
                        }
                    } while (Process32Next(snap, ref pe));
                }
            } catch {}
            finally {
                if (snap != IntPtr.Zero && snap != new IntPtr(-1)) CloseHandle(snap);
            }
            return map;
        }

        static HashSet<int> GetPidsWithVisibleWindows() {
            var pids = new HashSet<int>();
            try {
                EnumWindows(delegate(IntPtr hWnd, IntPtr lParam) {
                    if (IsWindowVisible(hWnd) && GetWindowTextLength(hWnd) > 0) {
                        bool usableSize = IsIconic(hWnd);
                        if (!usableSize) {
                            RECT r;
                            if (GetWindowRect(hWnd, out r)) {
                                usableSize = (r.Right - r.Left) > 1 && (r.Bottom - r.Top) > 1;
                            } else {
                                usableSize = true;
                            }
                        }
                        if (!usableSize) return true;
                        uint pid;
                        GetWindowThreadProcessId(hWnd, out pid);
                        if (pid > 0) pids.Add((int)pid);
                        // Also inspect hosted UWP / child windows (e.g. ApplicationFrameHost -> CoreWindow)
                        EnumChildWindows(hWnd, delegate(IntPtr childHwnd, IntPtr childParam) {
                            uint childPid;
                            GetWindowThreadProcessId(childHwnd, out childPid);
                            if (childPid > 0) pids.Add((int)childPid);
                            return true;
                        }, IntPtr.Zero);
                    }
                    return true;
                }, IntPtr.Zero);
            } catch {}
            return pids;
        }

        [STAThread]
        static Dictionary<int, long> GetPrivateWorkingSetByPid() {
            var map = new Dictionary<int, long>();
            if (IntPtr.Size != 8) return map;
            int len = 1024 * 1024;
            IntPtr buf = IntPtr.Zero;
            try {
                buf = Marshal.AllocHGlobal(len);
                int retLen;
                int status = NtQuerySystemInformation(5, buf, len, out retLen);
                int attempts = 0;
                while (status == unchecked((int)0xC0000004) && attempts < 4) {
                    Marshal.FreeHGlobal(buf);
                    buf = IntPtr.Zero;
                    len = Math.Max(retLen + 65536, len * 2);
                    buf = Marshal.AllocHGlobal(len);
                    status = NtQuerySystemInformation(5, buf, len, out retLen);
                    attempts++;
                }
                if (status != 0) return map;
                IntPtr cur = buf;
                while (true) {
                    int nextOffset = Marshal.ReadInt32(cur, 0);
                    long privWs = Marshal.ReadInt64(cur, 8);
                    int pid = (int)Marshal.ReadInt64(cur, 80);
                    if (pid > 0 && privWs >= 0) map[pid] = privWs;
                    if (nextOffset == 0) break;
                    cur = IntPtr.Add(cur, nextOffset);
                }
            } catch {}
            finally {
                if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf);
            }
            return map;
        }

        static void Main(string[] args) {
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e) {
                Log("FATAL CRASH: " + (e.ExceptionObject != null ? e.ExceptionObject.ToString() : "unknown"));
            };

            bool noDashboard = false;
            if (args != null) {
                foreach (string a in args) {
                    if (string.Equals(a, "--no-dashboard", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(a, "--from-launcher", StringComparison.OrdinalIgnoreCase)) {
                        noDashboard = true;
                    }
                }
            }

            int currentPid;
            string currentProcName;
            using (Process current = Process.GetCurrentProcess()) {
                currentPid = current.Id;
                currentProcName = current.ProcessName;
            }

            foreach (Process oldProc in Process.GetProcessesByName(currentProcName)) {
                try {
                    if (oldProc.Id != currentPid) {
                        try { oldProc.Kill(); } catch {}
                    }
                } finally {
                    try { oldProc.Dispose(); } catch {}
                }
            }

            EnsureDefaultDesktopAttached();
            StartNamedPipeServer();
            SetupFileSystemWatchers();

            string rulesPath = GetEffectiveRulesPath();
            Log(string.Format("AutoEfficiencyWatcher started (PID {0}). Rules path: {1}", currentPid, rulesPath));
            LoadRules(rulesPath);

            // Initial self-heal of essential hardware services
            EnsureOmenServicesStarted();
            RefreshServicesByPid();
            if (!noDashboard) {
                EnsureGatewayDashboardLaunched();
            }

            var processedEffPids = new HashSet<int>();
            var processedNormPids = new HashSet<int>();
            var failedEcoPids = new Dictionary<int, DateTime>();
            var failedKillPids = new Dictionary<int, DateTime>();
            DateTime lastServiceCheck = DateTime.UtcNow;

            while (true) {
                Process[] procs = null;
                try {
                    string effectivePath = GetEffectiveRulesPath();
                    bool rulesReloaded = LoadRules(effectivePath);
                    if (rulesReloaded) {
                        // Rules changed on disk: immediately clear tracking state to re-apply updated policies
                        processedEffPids.Clear();
                        processedNormPids.Clear();
                        failedEcoPids.Clear();
                        failedKillPids.Clear();
                        WindowWasActive.Clear();
                        WindowClosedTime.Clear();
                        KnownPidsByTarget.Clear();
                        LastRamTrimTime.Clear();
                        LastPidRamTrimTime.Clear();
                    }

                    DateTime now = DateTime.UtcNow;
                    // Periodically verify hardware services every 60 seconds
                    if ((now - lastServiceCheck).TotalSeconds >= 60) {
                        lastServiceCheck = now;
                        EnsureOmenServicesStarted();
                    }
                    // Refresh running Windows Services map every 15s (or on rule reload)
                    if ((now - LastServicesRefresh).TotalSeconds >= 15 || (rulesReloaded && (now - LastServicesRefresh).TotalSeconds >= 2)) {
                        RefreshServicesByPid();
                    }

                    procs = Process.GetProcesses();
                    var livePids = new HashSet<int>();
                    var pidsWithWindows = GetPidsWithVisibleWindows();
                    var fgPids = GetForegroundPids();

                    var procsByName = new Dictionary<string, List<Process>>(StringComparer.OrdinalIgnoreCase);

                    foreach (var p in procs) {
                        int pid = p.Id;
                        livePids.Add(pid);
                        string name = p.ProcessName;
                        bool termExcluded = IsTerminationExcluded(name);

                        if (!termExcluded) {
                            if (!procsByName.ContainsKey(name)) {
                                procsByName[name] = new List<Process>();
                            }
                            procsByName[name].Add(p);
                        }

                        // Build rule-matching candidates (process name + linked service names)
                        var candidates = new List<string>();
                        if (!termExcluded) candidates.Add(name);
                        List<string> svcNames;
                        if (ServicesByPid.TryGetValue(pid, out svcNames) && svcNames.Count > 0) {
                            bool isSvchost = string.Equals(name, "svchost", StringComparison.OrdinalIgnoreCase);
                            // Only match svchost by service when it hosts a single service (Name + DisplayName <= 2)
                            if (!isSvchost || svcNames.Count <= 2) {
                                candidates.AddRange(svcNames);
                            }
                        }

                        if (candidates.Count == 0) continue;

                        DateTime lastEcoFail;
                        bool ecoInCooldown = failedEcoPids.TryGetValue(pid, out lastEcoFail) && (now - lastEcoFail).TotalSeconds < 30;

                        // 1. Efficiency Mode configuration (EcoQoS + Idle Priority)
                        // Explicit user rules (NormalRules, then EfficiencyRules) ALWAYS take precedence over default GUI heuristics
                        if (MatchesAny(candidates, NormalRules)) {
                            if (!processedNormPids.Contains(pid) && !ecoInCooldown) {
                                if (ApplyNormalMode(pid)) {
                                    processedNormPids.Add(pid);
                                    processedEffPids.Remove(pid);
                                    failedEcoPids.Remove(pid);
                                    Log(string.Format("Enforced Normal Mode (rule): {0} (PID {1})", name, pid));
                                } else {
                                    failedEcoPids[pid] = now;
                                }
                            }
                        } else if (MatchesAny(candidates, EfficiencyRules)) {
                            if (!processedEffPids.Contains(pid) && !ecoInCooldown) {
                                if (ApplyEfficiencyMode(pid)) {
                                    processedEffPids.Add(pid);
                                    processedNormPids.Remove(pid);
                                    failedEcoPids.Remove(pid);
                                    Log(string.Format("Applied Efficiency Mode (EcoQoS + Idle) to {0} (PID {1})", name, pid));
                                } else {
                                    failedEcoPids[pid] = now;
                                }
                            }
                        } else if (!termExcluded && IsGuiAppNormal(name)) {
                            if (!processedNormPids.Contains(pid) && !ecoInCooldown) {
                                if (ApplyNormalMode(pid)) {
                                    processedNormPids.Add(pid);
                                    processedEffPids.Remove(pid);
                                    failedEcoPids.Remove(pid);
                                    Log(string.Format("Enforced Normal Mode (default GUI): {0} (PID {1})", name, pid));
                                } else {
                                    failedEcoPids[pid] = now;
                                }
                            }
                        }
                    }

                    now = DateTime.UtcNow;

                    // 2. AUTO-KILL ON CLOSE & BACKGROUND QUARANTINE
                    var terminationTargets = new HashSet<string>(AutoKillOnCloseRules, StringComparer.OrdinalIgnoreCase);
                    foreach (var b in BanFromBackgroundRules) terminationTargets.Add(b);
                    Dictionary<int, int> parentPidMap = null;

                    foreach (var targetKey in terminationTargets) {
                        if (IsProtected(targetKey) || IsTerminationExcluded(targetKey)) continue;

                        List<Process> matchingProcs = new List<Process>();
                        var liveMatchPidSet = new HashSet<int>();
                        foreach (var kvp in procsByName) {
                            if (!IsProtected(kvp.Key) && !IsTerminationExcluded(kvp.Key) && ExactMatchesRule(kvp.Key, targetKey)) {
                                foreach (var mp in kvp.Value) {
                                    matchingProcs.Add(mp);
                                    liveMatchPidSet.Add(mp.Id);
                                }
                            }
                        }

                        if (matchingProcs.Count == 0) {
                            WindowWasActive.Remove(targetKey);
                            WindowClosedTime.Remove(targetKey);
                            KnownPidsByTarget.Remove(targetKey);
                            continue;
                        }

                        bool hasVisibleWindow = false;
                        foreach (var p in matchingProcs) {
                            if (pidsWithWindows.Contains(p.Id) || fgPids.Contains(p.Id)) {
                                hasVisibleWindow = true;
                                break;
                            }
                        }

                        HashSet<int> knownPids;
                        if (!KnownPidsByTarget.TryGetValue(targetKey, out knownPids)) {
                            knownPids = new HashSet<int>();
                            KnownPidsByTarget[targetKey] = knownPids;
                        }

                        // If window is visible (or focused), user is actively using the app
                        if (hasVisibleWindow) {
                            WindowWasActive[targetKey] = true;
                            WindowClosedTime.Remove(targetKey);
                            foreach (var pid in liveMatchPidSet) knownPids.Add(pid);
                            continue;
                        }

                        // App is running in background with NO visible window
                        bool wasActive = WindowWasActive.ContainsKey(targetKey) && WindowWasActive[targetKey];
                        bool isAutoKill = ExactMatchesList(targetKey, AutoKillOnCloseRules);
                        bool isBanned = !IsQuarantineBlockedBrowser(targetKey) && ExactMatchesList(targetKey, BanFromBackgroundRules);
                        if (!isAutoKill && !isBanned) continue;

                        bool shouldKill = false;
                        if (isBanned) {
                            // Quarantined background app (with no visible window): kill immediately
                            shouldKill = true;
                        } else if (wasActive) {
                            // User closed an active window: wait grace window so splash->main transitions survive.
                            // Never kill an app that has not shown a visible window in this session.
                            DateTime closedAt;
                            if (!WindowClosedTime.TryGetValue(targetKey, out closedAt)) {
                                WindowClosedTime[targetKey] = now;
                                foreach (var pid in liveMatchPidSet) knownPids.Add(pid);
                            } else {
                                // Only treat a new PID as a relaunch if spawned by an external parent (e.g. explorer.exe).
                                // Internal child/worker respawns during shutdown (Electron/Zoom) keep the close timer running.
                                bool externalRelaunch = false;
                                foreach (var p in matchingProcs) {
                                    if (knownPids.Contains(p.Id)) continue;
                                    bool startedAfterClose = false;
                                    try {
                                        startedAfterClose = p.StartTime.ToUniversalTime() > closedAt;
                                    } catch {}
                                    if (!startedAfterClose) {
                                        knownPids.Add(p.Id);
                                        continue;
                                    }
                                    if (parentPidMap == null) parentPidMap = GetParentPidMap();
                                    int parentPid = 0;
                                    parentPidMap.TryGetValue(p.Id, out parentPid);
                                    if (parentPid > 0 && !knownPids.Contains(parentPid) && !liveMatchPidSet.Contains(parentPid)) {
                                        Log(string.Format("External relaunch detected for {0} (PID {1}, parent {2}); resetting close timer.", targetKey, p.Id, parentPid));
                                        externalRelaunch = true;
                                        break;
                                    }
                                    knownPids.Add(p.Id);
                                    Log(string.Format("Ignoring internal child respawn during close grace for {0} (PID {1}, parent {2}).", targetKey, p.Id, parentPid));
                                }
                                if (externalRelaunch) {
                                    WindowWasActive.Remove(targetKey);
                                    WindowClosedTime.Remove(targetKey);
                                    KnownPidsByTarget.Remove(targetKey);
                                    continue;
                                }
                                if ((now - closedAt).TotalSeconds >= AutoKillCloseGraceSeconds) {
                                    shouldKill = true;
                                }
                            }
                        }

                        if (shouldKill) {
                            bool loggedHeader = false;
                            bool anySurvived = false;
                            foreach (var p in matchingProcs) {
                                DateTime lastKillFail;
                                if (failedKillPids.TryGetValue(p.Id, out lastKillFail) && (now - lastKillFail).TotalSeconds < 60) {
                                    anySurvived = true;
                                    continue;
                                }

                                bool alreadyDead = false;
                                try { alreadyDead = p.HasExited; } catch {}
                                if (alreadyDead) {
                                    failedKillPids.Remove(p.Id);
                                    continue;
                                }

                                if (!loggedHeader) {
                                    Log(string.Format("Terminating lingering background process tree for: {0}", targetKey));
                                    loggedHeader = true;
                                }

                                bool killed = false;
                                try {
                                    var psi = new ProcessStartInfo("taskkill.exe", string.Format("/F /T /PID {0}", p.Id)) {
                                        CreateNoWindow = true,
                                        UseShellExecute = false
                                    };
                                    using (var tp = Process.Start(psi)) {
                                        if (tp != null) {
                                            tp.WaitForExit(3000);
                                            if (tp.HasExited && tp.ExitCode == 0) killed = true;
                                        }
                                    }
                                } catch (Exception ex) {
                                    Log(string.Format("taskkill error on PID {0}: {1}", p.Id, ex.Message));
                                }

                                if (!killed) {
                                    try {
                                        if (!p.HasExited) {
                                            p.Kill();
                                            p.WaitForExit(500);
                                        }
                                        killed = p.HasExited;
                                    } catch {}
                                }

                                if (killed) {
                                    Log(string.Format("Terminated PID {0} for {1}", p.Id, targetKey));
                                    failedKillPids.Remove(p.Id);
                                } else {
                                    anySurvived = true;
                                    failedKillPids[p.Id] = now;
                                    Log(string.Format("Kill denied/failed on PID {0} for {1} (cooling down 60s)", p.Id, targetKey));
                                }
                            }

                            if (!anySurvived) {
                                WindowWasActive.Remove(targetKey);
                                WindowClosedTime.Remove(targetKey);
                                KnownPidsByTarget.Remove(targetKey);
                            }
                        }
                    }

                    // 3. RAM LIMIT ENFORCEMENT (Smooth, Foreground-Protected Working Set Governance)
                    Dictionary<int, long> privWsByPid = (RamLimitRulesBytes.Count > 0 && RamLimitEnforceTargets.Count > 0)
                        ? GetPrivateWorkingSetByPid()
                        : null;
                    foreach (var limitRule in RamLimitRulesBytes) {
                        string targetKey = limitRule.Key;
                        long limitBytes = limitRule.Value;
                        if (limitBytes <= 0 || !RamLimitEnforceTargets.Contains(targetKey) || IsTerminationExcluded(targetKey)) continue;

                        DateTime lastTrim;
                        if (LastRamTrimTime.TryGetValue(targetKey, out lastTrim) && (now - lastTrim).TotalSeconds < RamGroupCooldownSeconds) {
                            continue;
                        }

                        var matchingProcs = new List<Process>();
                        long totalBytes = 0;
                        foreach (var kvp in procsByName) {
                            if (!IsTerminationExcluded(kvp.Key) && MatchesRule(kvp.Key, targetKey)) {
                                foreach (var mp in kvp.Value) {
                                    try {
                                        long procMem = 0;
                                        if (privWsByPid == null || !privWsByPid.TryGetValue(mp.Id, out procMem)) {
                                            procMem = mp.WorkingSet64;
                                        }
                                        totalBytes += procMem;
                                        matchingProcs.Add(mp);
                                    } catch {}
                                }
                            }
                        }

                        if (matchingProcs.Count == 0 || totalBytes <= limitBytes) {
                            continue;
                        }

                        LastRamTrimTime[targetKey] = now;
                        long targetBytes = (long)(limitBytes * RamHysteresisRatio);
                        long bytesToReclaim = Math.Max(0, totalBytes - targetBytes);
                        long reclaimedBytes = 0;

                        // Protect active foreground PIDs so UI threads never hang or lag
                        var candidates = new List<Process>();
                        int protectedFgCount = 0;
                        foreach (var mp in matchingProcs) {
                            if (fgPids.Contains(mp.Id)) {
                                protectedFgCount++;
                                continue;
                            }
                            candidates.Add(mp);
                        }

                        // Trim windowless background sub-processes first, lowest priority first, largest working set first
                        candidates.Sort(delegate(Process a, Process b) {
                            bool aWin = pidsWithWindows.Contains(a.Id);
                            bool bWin = pidsWithWindows.Contains(b.Id);
                            if (aWin != bWin) return aWin ? 1 : -1;

                            int aPrio = 2, bPrio = 2;
                            try {
                                var pc = a.PriorityClass;
                                aPrio = (pc == ProcessPriorityClass.Idle) ? 0 : (pc == ProcessPriorityClass.BelowNormal ? 1 : 2);
                            } catch {}
                            try {
                                var pc = b.PriorityClass;
                                bPrio = (pc == ProcessPriorityClass.Idle) ? 0 : (pc == ProcessPriorityClass.BelowNormal ? 1 : 2);
                            } catch {}
                            if (aPrio != bPrio) return aPrio.CompareTo(bPrio);

                            long aWs = 0, bWs = 0;
                            try { aWs = a.WorkingSet64; } catch {}
                            try { bWs = b.WorkingSet64; } catch {}
                            return bWs.CompareTo(aWs);
                        });

                        int trimmedCount = 0;
                        foreach (var mp in candidates) {
                            if (reclaimedBytes >= bytesToReclaim) break;

                            bool hasVisibleWin = pidsWithWindows.Contains(mp.Id);
                            double pidCooldown = hasVisibleWin ? RamWindowPidCooldownSeconds : RamPidCooldownSeconds;
                            DateTime lastPidTrim;
                            if (LastPidRamTrimTime.TryGetValue(mp.Id, out lastPidTrim) && (now - lastPidTrim).TotalSeconds < pidCooldown) {
                                continue;
                            }

                            long beforeWs = 0;
                            try { beforeWs = mp.WorkingSet64; } catch { continue; }
                            if (beforeWs <= 4 * 1024 * 1024) continue;

                            IntPtr hProc = OpenProcess(PROCESS_SET_QUOTA | PROCESS_QUERY_LIMITED_INFORMATION, false, mp.Id);
                            if (hProc != IntPtr.Zero) {
                                bool didTrim = false;
                                try {
                                    if (!hasVisibleWin) {
                                        // Windowless background sub-process: trim working set directly
                                        didTrim = EmptyWorkingSet(hProc);
                                    } else {
                                        // Inactive background window: soft working-set cap so UI stays smooth on switch-back
                                        long softMax = Math.Max(32L * 1024L * 1024L, Math.Min(beforeWs - (bytesToReclaim - reclaimedBytes), (long)(beforeWs * 0.75)));
                                        long softMin = Math.Min(16L * 1024L * 1024L, softMax / 2);
                                        didTrim = SetProcessWorkingSetSizeEx(
                                            hProc,
                                            new IntPtr(softMin),
                                            new IntPtr(softMax),
                                            QUOTA_LIMITS_HARDWS_MIN_DISABLE | QUOTA_LIMITS_HARDWS_MAX_DISABLE
                                        );
                                    }
                                } finally {
                                    CloseHandle(hProc);
                                }

                                if (didTrim) {
                                    trimmedCount++;
                                    LastPidRamTrimTime[mp.Id] = now;
                                    try {
                                        mp.Refresh();
                                        long afterWs = mp.WorkingSet64;
                                        if (beforeWs > afterWs) {
                                            reclaimedBytes += (beforeWs - afterWs);
                                        }
                                    } catch {}
                                }
                            }
                        }

                        if (trimmedCount > 0 || protectedFgCount > 0) {
                            Log(string.Format("RAM governance for {0}: {1:F0} MB > {2:F0} MB limit (reclaimed ~{3:F0} MB across {4} bg procs, {5} fg protected)",
                                targetKey, totalBytes / (1024.0 * 1024.0), limitBytes / (1024.0 * 1024.0),
                                reclaimedBytes / (1024.0 * 1024.0), trimmedCount, protectedFgCount));
                        }
                    }

                    // Clean up dead PIDs
                    processedEffPids.RemoveWhere(delegate(int pid) { return !livePids.Contains(pid); });
                    processedNormPids.RemoveWhere(delegate(int pid) { return !livePids.Contains(pid); });
                    var deadEcoPids = new List<int>();
                    foreach (var pid in failedEcoPids.Keys) if (!livePids.Contains(pid)) deadEcoPids.Add(pid);
                    foreach (var pid in deadEcoPids) failedEcoPids.Remove(pid);
                    var deadKillPids = new List<int>();
                    foreach (var pid in failedKillPids.Keys) if (!livePids.Contains(pid)) deadKillPids.Add(pid);
                    foreach (var pid in deadKillPids) failedKillPids.Remove(pid);
                    var deadRamPids = new List<int>();
                    foreach (var pid in LastPidRamTrimTime.Keys) if (!livePids.Contains(pid)) deadRamPids.Add(pid);
                    foreach (var pid in deadRamPids) LastPidRamTrimTime.Remove(pid);
                } catch (Exception ex) {
                    Log("Loop error: " + ex.Message);
                } finally {
                    if (procs != null) {
                        foreach (var p in procs) {
                            try { p.Dispose(); } catch {}
                        }
                    }
                }

                // Wait for wake signal (IPC reload or FileSystemWatcher) or adaptive timeout
                int waitTimeout = WindowClosedTime.Count > 0 ? 250 : 500;
                wakeSignal.WaitOne(waitTimeout);
            }
        }
    }
}
