using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace CoreHush.Core
{
    public static class WatcherClient
    {
        public const string PipeName = "CoreHushSync";
        public const string WatcherProcessName = "AutoEfficiencyWatcher";
        private const string RunRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "CoreHushWatcher";

        public static bool IsStartupEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, false))
                {
                    if (key == null) return false;
                    string val = key.GetValue(RunValueName) as string;
                    return !string.IsNullOrEmpty(val);
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool SetStartupEnabled(bool enabled, string baseDir, out string error)
        {
            error = null;
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, true))
                {
                    if (key == null)
                    {
                        error = "Could not open Windows Startup registry key.";
                        return false;
                    }
                    if (enabled)
                    {
                        string watcherExe = FindFile(baseDir, "AutoEfficiencyWatcher.exe");
                        if (string.IsNullOrEmpty(watcherExe) || !File.Exists(watcherExe))
                        {
                            error = "AutoEfficiencyWatcher.exe was not found.";
                            return false;
                        }
                        key.SetValue(RunValueName, "\"" + watcherExe + "\" --no-dashboard", RegistryValueKind.String);
                    }
                    else
                    {
                        key.DeleteValue(RunValueName, false);
                    }
                    return true;
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static int StopDaemon(out string error)
        {
            error = null;
            int stopped = 0;
            Process[] procs = null;
            try
            {
                procs = Process.GetProcessesByName(WatcherProcessName);
                if (procs == null || procs.Length == 0) return 0;
                for (int i = 0; i < procs.Length; i++)
                {
                    try
                    {
                        if (!procs[i].HasExited)
                        {
                            procs[i].Kill();
                            procs[i].WaitForExit(1500);
                            stopped++;
                        }
                    }
                    catch (Exception ex)
                    {
                        error = ex.Message;
                    }
                    finally
                    {
                        try { procs[i].Dispose(); } catch { }
                    }
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
            return stopped;
        }

        public static bool IsElevated()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    WindowsPrincipal principal = new WindowsPrincipal(id);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool IsDaemonRunning()
        {
            Process[] procs = null;
            try
            {
                procs = Process.GetProcessesByName(WatcherProcessName);
                return procs != null && procs.Length > 0;
            }
            catch
            {
                return false;
            }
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
        }

        // Lookup order matching CoreHushLauncher.cs
        public static string FindFile(string startDir, string fileName)
        {
            if (string.IsNullOrEmpty(startDir)) startDir = AppDomain.CurrentDomain.BaseDirectory;
            string direct = Path.Combine(startDir, fileName);
            if (File.Exists(direct)) return Path.GetFullPath(direct);

            try
            {
                DirectoryInfo parent = Directory.GetParent(startDir.TrimEnd('\\', '/'));
                if (parent != null)
                {
                    string parentPath = Path.Combine(parent.FullName, fileName);
                    if (File.Exists(parentPath)) return Path.GetFullPath(parentPath);
                }
            }
            catch { }

            string corePath = Path.Combine(startDir, "core", fileName);
            if (File.Exists(corePath)) return Path.GetFullPath(corePath);

            string binPath = Path.Combine(startDir, "bin", fileName);
            if (File.Exists(binPath)) return Path.GetFullPath(binPath);

            string pubPath = Path.Combine(startDir, "public", fileName);
            if (File.Exists(pubPath)) return Path.GetFullPath(pubPath);

            try
            {
                DirectoryInfo parent2 = Directory.GetParent(startDir.TrimEnd('\\', '/'));
                if (parent2 != null)
                {
                    string parentPub = Path.Combine(parent2.FullName, "public", fileName);
                    if (File.Exists(parentPub)) return Path.GetFullPath(parentPub);
                }
            }
            catch { }

            return null;
        }

        // Called ONLY when CoreHush is elevated (unelevated launch never auto-starts the watcher).
        public static bool EnsureDaemonRunningElevated(string baseDir)
        {
            if (!IsElevated()) return false;
            string watcherExe = FindFile(baseDir, "AutoEfficiencyWatcher.exe");
            if (string.IsNullOrEmpty(watcherExe) || !File.Exists(watcherExe)) return false;

            try
            {
                // Restart any existing watcher instance so it inherits elevated privileges (matches server.js L1594-1600)
                Process[] existing = Process.GetProcessesByName(WatcherProcessName);
                if (existing != null)
                {
                    for (int i = 0; i < existing.Length; i++)
                    {
                        try
                        {
                            existing[i].Kill();
                            existing[i].WaitForExit(1500);
                        }
                        catch { }
                        finally
                        {
                            try { existing[i].Dispose(); } catch { }
                        }
                    }
                }

                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = watcherExe;
                psi.Arguments = "--no-dashboard";
                psi.WorkingDirectory = Path.GetDirectoryName(watcherExe);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                using (Process p = Process.Start(psi))
                {
                    return p != null;
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool TryRelaunchElevated(string exePath, out bool cancelledByUser, out string error)
        {
            cancelledByUser = false;
            error = null;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = exePath;
                psi.Arguments = "--elevated-relaunch";
                psi.WorkingDirectory = Path.GetDirectoryName(exePath);
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                Process p = Process.Start(psi);
                if (p != null)
                {
                    try { p.Dispose(); } catch { }
                    return true;
                }
                error = "Could not start elevated instance.";
                return false;
            }
            catch (Win32Exception ex)
            {
                if (ex.NativeErrorCode == 1223)
                {
                    cancelledByUser = true;
                    error = "Elevation cancelled.";
                }
                else
                {
                    error = ex.Message;
                }
                return false;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static void SignalReloadAsync()
        {
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                SignalReload("RELOAD", 1000);
            });
        }

        public static bool SignalReload(string command, int timeoutMs)
        {
            try
            {
                using (NamedPipeClientStream pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.Out))
                {
                    pipe.Connect(timeoutMs);
                    byte[] payload = Encoding.UTF8.GetBytes((command ?? "RELOAD") + "\n");
                    pipe.Write(payload, 0, payload.Length);
                    pipe.Flush();
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }
    }
}
