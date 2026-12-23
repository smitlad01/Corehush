using System;
using System.IO;

namespace CoreHush.Core
{
    public static class ProtectedApps
    {
        // Exact 20 PROTECTED_CORE_APPS from server.js (lines 29-34)
        public static readonly string[] ProtectedCoreApps = new string[]
        {
            "chrome", "brave", "msedge", "firefox", "code", "antigravity", "agy",
            "explorer", "taskmgr", "hp.omen.omencommandcenter", "msmpeng",
            "securityhealthservice", "csrss", "lsass", "winlogon", "wininit",
            "smss", "services", "svchost", "dwm"
        };

        // Exact 7 extra TerminationExcludes from AutoEfficiencyWatcher.cs (lines 260-266)
        public static readonly string[] TerminationExcludes = new string[]
        {
            "wuauserv", "usosvc", "tiworker", "trustedinstaller", "system", "idle", "registry"
        };

        public static bool IsProtectedApp(string rawName)
        {
            string clean = RuleMatcher.NormalizeRuleTarget(rawName);
            if (string.IsNullOrEmpty(clean)) return false;
            for (int i = 0; i < ProtectedCoreApps.Length; i++)
            {
                string p = ProtectedCoreApps[i];
                if (string.Equals(clean, p, StringComparison.Ordinal)) return true;
                if (p.Length >= 4 && clean.IndexOf(p, StringComparison.Ordinal) >= 0) return true;
            }
            return false;
        }

        // Exact match only so system/idle/registry do not block SystemSettings.exe
        public static bool IsTerminationExcluded(string rawName)
        {
            string clean = RuleMatcher.NormalizeRuleTarget(rawName);
            if (string.IsNullOrEmpty(clean)) return false;
            for (int i = 0; i < TerminationExcludes.Length; i++)
            {
                if (string.Equals(clean, TerminationExcludes[i], StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        public static bool IsProtectedFromTermination(string rawName)
        {
            return IsProtectedApp(rawName) || IsTerminationExcluded(rawName);
        }

        public static bool IsSelfProcess(int pid, string rawName, int currentPid)
        {
            if (pid > 0 && pid == currentPid) return true;
            string clean = RuleMatcher.NormalizeRuleTarget(rawName);
            return string.Equals(clean, "corehushnative", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(clean, "corehush", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(clean, "autoefficiencywatcher", StringComparison.OrdinalIgnoreCase);
        }

        public static string ExtractExeNameForKill(string rawName)
        {
            string cleaned = (rawName ?? "").Trim();
            if (string.IsNullOrEmpty(cleaned)) return "";

            int dashIdx = cleaned.IndexOf(" \u2014", StringComparison.Ordinal);
            if (dashIdx > 0)
            {
                string left = cleaned.Substring(0, dashIdx).Trim();
                if (left.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    cleaned = left;
                }
            }
            else if (cleaned.EndsWith(".exe)", StringComparison.OrdinalIgnoreCase))
            {
                int openIdx = cleaned.LastIndexOf('(');
                if (openIdx >= 0 && openIdx < cleaned.Length - 1)
                {
                    string inside = cleaned.Substring(openIdx + 1, cleaned.Length - openIdx - 2).Trim();
                    if (inside.IndexOf('(') < 0 && inside.IndexOf(')') < 0)
                    {
                        cleaned = inside;
                    }
                }
            }

            try
            {
                cleaned = Path.GetFileName(cleaned);
            }
            catch
            {
                // Keep raw value before character stripping
            }

            char[] forbidden = new char[] { '"', '\'', '`', '|', ';', '&', '<', '>' };
            foreach (char c in forbidden)
            {
                cleaned = cleaned.Replace(c.ToString(), "");
            }
            cleaned = cleaned.Trim();
            if (string.IsNullOrEmpty(cleaned)) return "";

            if (cleaned.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                cleaned = cleaned.Substring(0, cleaned.Length - 4);
            }
            cleaned = cleaned.Trim();
            if (string.IsNullOrEmpty(cleaned)) return "";
            return cleaned + ".exe";
        }
    }
}
