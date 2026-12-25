using System;
using System.Collections.Generic;

namespace CoreHush.Core
{
    public static class RuleMatcher
    {
        public static readonly string[] GuiAppsNormalPriority = new string[]
        {
            "taskmgr", "explorer"
        };

        public static string NormalizeRuleTarget(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = raw.Trim().ToLowerInvariant();
            if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                s = s.Substring(0, s.Length - 4);
            }
            return s.Trim();
        }

        public static bool RuleMatches(string value, IEnumerable<string> rules)
        {
            if (string.IsNullOrEmpty(value) || rules == null) return false;
            string lower = value.ToLowerInvariant().Trim();
            string noExt = lower.EndsWith(".exe", StringComparison.Ordinal)
                ? lower.Substring(0, lower.Length - 4)
                : lower;

            foreach (string rawItem in rules)
            {
                if (string.IsNullOrEmpty(rawItem)) continue;
                string itemLower = rawItem.ToLowerInvariant().Trim();
                string itemNoExt = itemLower.EndsWith(".exe", StringComparison.Ordinal)
                    ? itemLower.Substring(0, itemLower.Length - 4)
                    : itemLower;
                if (string.IsNullOrEmpty(itemNoExt)) continue;

                if (string.Equals(lower, itemLower, StringComparison.Ordinal) ||
                    string.Equals(noExt, itemNoExt, StringComparison.Ordinal))
                {
                    return true;
                }
                if (itemNoExt.Length >= 4 && noExt.IndexOf(itemNoExt, StringComparison.Ordinal) >= 0)
                {
                    return true;
                }
                if (noExt.Length >= 4 && itemNoExt.StartsWith(noExt + " ", StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        public static bool RuleMatchesExact(string value, IEnumerable<string> rules)
        {
            if (string.IsNullOrEmpty(value) || rules == null) return false;
            string norm = NormalizeRuleTarget(value);
            if (string.IsNullOrEmpty(norm)) return false;
            foreach (string rawItem in rules)
            {
                if (string.Equals(norm, NormalizeRuleTarget(rawItem), StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        public static List<string> StripExact(List<string> items, string target)
        {
            List<string> result = new List<string>();
            if (items == null) return result;
            string t = NormalizeRuleTarget(target);
            foreach (string item in items)
            {
                string norm = NormalizeRuleTarget(item);
                if (string.IsNullOrEmpty(norm)) continue;
                if (string.Equals(norm, t, StringComparison.Ordinal)) continue;
                result.Add(item);
            }
            return result;
        }

        public static List<string> StripMatching(List<string> items, string target)
        {
            List<string> result = new List<string>();
            if (items == null) return result;
            string t = NormalizeRuleTarget(target);
            foreach (string item in items)
            {
                string lower = NormalizeRuleTarget(item);
                if (string.IsNullOrEmpty(lower)) continue;
                if (string.Equals(lower, t, StringComparison.Ordinal)) continue;
                if (lower.Length >= 4 && t.IndexOf(lower, StringComparison.Ordinal) >= 0) continue;
                if (t.Length >= 4 && lower.IndexOf(t, StringComparison.Ordinal) >= 0) continue;
                result.Add(item);
            }
            return result;
        }

        public static bool IsGuiAppNormal(string name)
        {
            string lower = NormalizeRuleTarget(name);
            for (int i = 0; i < GuiAppsNormalPriority.Length; i++)
            {
                if (lower.IndexOf(GuiAppsNormalPriority[i], StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        public static string GetGroupKey(string baseName, int pid)
        {
            string norm = NormalizeRuleTarget(baseName);
            if (string.IsNullOrEmpty(norm)) return pid.ToString();
            if (string.Equals(norm, "svchost", StringComparison.Ordinal))
            {
                return "svchost_" + pid.ToString();
            }
            return norm;
        }

        public static string ResolvePriorityName(int basePriority)
        {
            if (basePriority <= 4) return "Idle";
            if (basePriority <= 6) return "Below Normal";
            if (basePriority <= 9) return "Normal";
            if (basePriority <= 11) return "Above Normal";
            if (basePriority <= 15) return "High";
            return "Real Time";
        }
    }
}
