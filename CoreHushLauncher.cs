// Copyright (c) 2026 Smit Lad. All rights reserved. Proprietary and confidential. See LICENSE. Unauthorized copying, modification or distribution is prohibited.
using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyCopyright("Copyright © 2026 Smit Lad. All rights reserved.")]

namespace CoreHush
{
    class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            try
            {
                bool serverOnly = false;
                if (args != null)
                {
                    foreach (string a in args)
                    {
                        if (string.Equals(a, "--server-only", StringComparison.OrdinalIgnoreCase))
                        {
                            serverOnly = true;
                        }
                    }
                }

                string baseDir = AppDomain.CurrentDomain.BaseDirectory;

                // 1. Guard against running from inside an unextracted ZIP (e.g. 7-Zip, WinRAR temp extraction)
                string serverScript = FindFile(baseDir, "server.js");
                if (string.IsNullOrEmpty(serverScript))
                {
                    MessageBox.Show(
                        "Please EXTRACT the ZIP folder before launching CoreHush!\n\n" +
                        "You opened CoreHush directly from inside 7-Zip, WinRAR, or Windows ZIP preview.\n" +
                        "In preview mode, required server and background components are not extracted.\n\n" +
                        "How to fix this in 10 seconds:\n" +
                        "1. Click the 'Extract' button at the top of 7-Zip / WinRAR (or right-click the .zip file and select 'Extract All').\n" +
                        "2. Open the extracted folder.\n" +
                        "3. Double-click 'CoreHush.exe' or '1-CLICK-START-HERE.bat'.",
                        "CoreHush — Extraction Required",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information
                    );
                    return;
                }

                string effectiveDir = Path.GetDirectoryName(serverScript);

                // 2. Ensure Node.js server.js is running and responding on port 5252 first
                bool serverStarted = EnsureServerRunning(effectiveDir, serverScript);
                if (!serverStarted)
                {
                    MessageBox.Show(
                        "Could not connect to the local CoreHush server.\n\n" +
                        "Please verify that Node.js (v18+) is installed and available in PATH (https://nodejs.org).\n" +
                        "If you prefer an automated setup with all dependencies verified, run 'CoreHush_Setup_v2.4.1.exe'.",
                        "CoreHush — Startup Notice",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning
                    );
                    return;
                }

                // 3. Ensure AutoEfficiencyWatcher daemon is running (with --no-dashboard to prevent re-launching UI)
                EnsureDaemonRunning(effectiveDir);

                // 4. Open Web UI in default browser unless launched in --server-only mode
                if (!serverOnly)
                {
                    using (Process browser = Process.Start(new ProcessStartInfo("http://127.0.0.1:5252") { UseShellExecute = true })) { }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "CoreHush Gateway encountered an unexpected issue:\n" + ex.Message,
                    "CoreHush",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning
                );
            }
        }

        static string FindFile(string startDir, string fileName)
        {
            // Check current directory
            string direct = Path.Combine(startDir, fileName);
            if (File.Exists(direct)) return direct;

            // Check parent directory
            string parent = Path.Combine(startDir, "..", fileName);
            if (File.Exists(parent)) return Path.GetFullPath(parent);

            // Check core or bin subfolders
            string core = Path.Combine(startDir, "core", fileName);
            if (File.Exists(core)) return core;

            string bin = Path.Combine(startDir, "bin", fileName);
            if (File.Exists(bin)) return bin;

            return null;
        }

        static void EnsureDaemonRunning(string baseDir)
        {
            try
            {
                Process[] existing = Process.GetProcessesByName("AutoEfficiencyWatcher");
                if (existing != null && existing.Length > 0)
                {
                    foreach (Process p in existing)
                    {
                        try { p.Dispose(); } catch { }
                    }
                    return; // Already active
                }

                string daemonPath = FindFile(baseDir, "AutoEfficiencyWatcher.exe");
                if (!string.IsNullOrEmpty(daemonPath))
                {
                    ProcessStartInfo psi = new ProcessStartInfo();
                    psi.FileName = daemonPath;
                    psi.Arguments = "--no-dashboard";
                    psi.WorkingDirectory = Path.GetDirectoryName(daemonPath);
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                    psi.WindowStyle = ProcessWindowStyle.Hidden;
                    using (Process p = Process.Start(psi)) { }
                }
            }
            catch { }
        }

        static bool EnsureServerRunning(string baseDir, string serverScript)
        {
            if (IsServerResponding())
            {
                return true; // Already responsive
            }

            Process nodeProc = null;
            string programFilesNode = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "nodejs",
                "node.exe"
            );
            string[] nodeCandidates = new string[] { "node.exe", "node", programFilesNode };
            foreach (string candidate in nodeCandidates)
            {
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo();
                    psi.FileName = candidate;
                    psi.Arguments = "\"" + serverScript + "\"";
                    psi.WorkingDirectory = baseDir;
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                    psi.WindowStyle = ProcessWindowStyle.Hidden;
                    nodeProc = Process.Start(psi);
                    if (nodeProc != null)
                    {
                        break;
                    }
                }
                catch { }
            }

            if (nodeProc == null)
            {
                return IsServerResponding();
            }

            try
            {
                // Poll for server readiness (up to 7.0 seconds)
                for (int i = 0; i < 28; i++)
                {
                    Thread.Sleep(250);
                    if (IsServerResponding())
                    {
                        return true;
                    }
                    try
                    {
                        if (nodeProc.HasExited)
                        {
                            break;
                        }
                    }
                    catch { }
                }

                return IsServerResponding();
            }
            finally
            {
                try { nodeProc.Dispose(); } catch { }
            }
        }

        static bool IsServerResponding()
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:5252/api/status");
                req.Timeout = 500;
                req.Method = "GET";
                using (HttpWebResponse res = (HttpWebResponse)req.GetResponse())
                {
                    return res.StatusCode == HttpStatusCode.OK;
                }
            }
            catch
            {
                return false;
            }
        }
    }
}
