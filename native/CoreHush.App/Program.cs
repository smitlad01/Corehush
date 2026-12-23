using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using CoreHush.Core;

namespace CoreHush.App
{
    public static class Program
    {
        private const string MutexName = "Local\\CoreHushNative_SingleInstance_v2";
        public static readonly uint RestoreMessageId = Win32Native.RegisterWindowMessage("COREHUSH_NATIVE_RESTORE_WINDOW");
        private static Mutex _instanceMutex;
        private static bool _ownsMutex;

        public static void ReleaseSingleInstanceMutex()
        {
            if (_instanceMutex != null)
            {
                try
                {
                    if (_ownsMutex)
                    {
                        _instanceMutex.ReleaseMutex();
                        _ownsMutex = false;
                    }
                }
                catch { }
                try { _instanceMutex.Dispose(); } catch { }
                _instanceMutex = null;
            }
        }

        [STAThread]
        public static int Main(string[] args)
        {
            bool dumpSnapshot = false;
            bool elevatedRelaunch = false;
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (string.Equals(args[i], "--dump-snapshot", StringComparison.OrdinalIgnoreCase))
                    {
                        dumpSnapshot = true;
                    }
                    else if (string.Equals(args[i], "--elevated-relaunch", StringComparison.OrdinalIgnoreCase))
                    {
                        elevatedRelaunch = true;
                    }
                }
            }

            if (dumpSnapshot)
            {
                return RunDumpSnapshot();
            }

            bool createdNew = false;
            bool acquired = false;
            try
            {
                _instanceMutex = new Mutex(true, MutexName, out createdNew);
                _ownsMutex = createdNew;
                acquired = createdNew;

                if (!acquired && elevatedRelaunch)
                {
                    // Wait for the unelevated instance to finish releasing the mutex & exiting.
                    try
                    {
                        acquired = _instanceMutex.WaitOne(8000, false);
                    }
                    catch (AbandonedMutexException)
                    {
                        acquired = true;
                    }
                    _ownsMutex = acquired;
                }
            }
            catch (UnauthorizedAccessException)
            {
                // Different admin account launched elevated; allow startup without crashing.
                acquired = true;
            }

            try
            {
                if (!acquired)
                {
                    // Notify existing instance to restore and focus
                    Win32Native.PostMessage(Win32Native.HWND_BROADCAST, RestoreMessageId, IntPtr.Zero, IntPtr.Zero);
                    return 0;
                }

                // Elevated launch ensures AutoEfficiencyWatcher.exe runs elevated (unelevated launch never auto-starts it).
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                if (WatcherClient.IsElevated())
                {
                    WatcherClient.EnsureDaemonRunningElevated(baseDir);
                }

                Application app = new Application();
                app.DispatcherUnhandledException += delegate(object s, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
                {
                    e.Handled = true;
                    LogError("DispatcherUnhandledException: " + e.Exception.ToString());
                    MainWindow mw = app.MainWindow as MainWindow;
                    if (mw != null) mw.ShowGlobalError(e.Exception.Message, e.Exception.ToString());
                };
                AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
                {
                    LogError("UnhandledException: " + (e.ExceptionObject != null ? e.ExceptionObject.ToString() : "unknown"));
                };

                MainWindow window = new MainWindow(baseDir);
                app.Run(window);
                return 0;
            }
            finally
            {
                ReleaseSingleInstanceMutex();
            }
        }

        private static int RunDumpSnapshot()
        {
            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                RulesStore rulesStore = new RulesStore(baseDir);
                RuleSet rules = rulesStore.Load();
                EcoQosProbeCache ecoCache = new EcoQosProbeCache();
                ProcessSampler sampler = new ProcessSampler();
                sampler.RefreshServicesSync();
                bool daemonRunning = WatcherClient.IsDaemonRunning();

                // Take two quick samples so CPU delta and EcoQoS cache are populated
                Snapshot first = sampler.TakeSnapshot(rules, ecoCache, daemonRunning);
                ecoCache.ProbeDue(first.Processes, 0);
                Thread.Sleep(250);
                Snapshot snap = sampler.TakeSnapshot(rules, ecoCache, daemonRunning);

                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = int.MaxValue;
                Console.Out.WriteLine(ser.Serialize(snap));
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.ToString());
                return 1;
            }
        }

        public static void LogError(string msg)
        {
            try
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "CoreHushNative");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                string logPath = Path.Combine(dir, "corehush-ui.log");
                if (File.Exists(logPath))
                {
                    FileInfo fi = new FileInfo(logPath);
                    if (fi.Length > 1024 * 1024)
                    {
                        string bak = logPath + ".1";
                        if (File.Exists(bak)) File.Delete(bak);
                        File.Move(logPath, bak);
                    }
                }
                File.AppendAllText(logPath, "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + msg + "\r\n");
            }
            catch { }
        }
    }
}
