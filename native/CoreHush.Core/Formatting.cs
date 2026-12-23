using System;
using System.Collections.Generic;
using System.Globalization;

namespace CoreHush.Core
{
    public static class Formatting
    {
        public const string EmptyMarker = "\u2013"; // en dash

        public static string FormatMemoryValue(double mb, bool approx)
        {
            string prefix = approx ? "~" : "";
            double val = (double.IsNaN(mb) || double.IsInfinity(mb) || mb < 0.0) ? 0.0 : mb;
            if (val >= 1024.0)
            {
                return prefix + (val / 1024.0).ToString("0.00", CultureInfo.InvariantCulture) + " GB";
            }
            return prefix + val.ToString("0.0", CultureInfo.InvariantCulture) + " MB";
        }

        public static string FormatMemoryValueWithHysteresis(double mb, bool approx, ref bool currentlyGb)
        {
            double val = (double.IsNaN(mb) || double.IsInfinity(mb) || mb < 0.0) ? 0.0 : mb;
            if (!currentlyGb && val >= 1024.0) currentlyGb = true;
            else if (currentlyGb && val < 1000.0) currentlyGb = false;

            string prefix = approx ? "~" : "";
            if (currentlyGb)
            {
                return prefix + (val / 1024.0).ToString("0.00", CultureInfo.InvariantCulture) + " GB";
            }
            return prefix + val.ToString("0.0", CultureInfo.InvariantCulture) + " MB";
        }

        public static string FormatLimitValue(int limitMb)
        {
            if (limitMb <= 0) return "";
            if (limitMb >= 1024 && (limitMb % 1024) == 0)
            {
                return (limitMb / 1024).ToString(CultureInfo.InvariantCulture) + " GB";
            }
            if (limitMb >= 1024)
            {
                return (limitMb / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " GB";
            }
            return limitMb.ToString(CultureInfo.InvariantCulture) + " MB";
        }

        public static string FormatCpuPercent(double pct, bool hasDelta, bool isRunning)
        {
            if (!isRunning || !hasDelta || double.IsNaN(pct) || double.IsInfinity(pct)) return EmptyMarker;
            double clamped = Math.Max(0.0, Math.Min(100.0, pct));
            return clamped.ToString("0.0", CultureInfo.InvariantCulture) + "%";
        }

        public static string FormatUptime(long? startTimeMs, long nowMs)
        {
            if (!startTimeMs.HasValue || startTimeMs.Value <= 0) return EmptyMarker;
            long diffMs = nowMs - startTimeMs.Value;
            if (diffMs < 0) diffMs = 0;
            long sec = diffMs / 1000L;
            if (sec < 60) return sec.ToString(CultureInfo.InvariantCulture) + "s";
            long min = sec / 60L;
            if (min < 60) return min.ToString(CultureInfo.InvariantCulture) + "m";
            long hr = min / 60L;
            long remMin = min % 60L;
            if (hr < 24)
            {
                return remMin > 0
                    ? hr.ToString(CultureInfo.InvariantCulture) + "h " + remMin.ToString(CultureInfo.InvariantCulture) + "m"
                    : hr.ToString(CultureInfo.InvariantCulture) + "h";
            }
            long days = hr / 24L;
            long remHr = hr % 24L;
            return remHr > 0
                ? days.ToString(CultureInfo.InvariantCulture) + "d " + remHr.ToString(CultureInfo.InvariantCulture) + "h"
                : days.ToString(CultureInfo.InvariantCulture) + "d";
        }

        public static string FormatStatusText(ProcessRowItem item)
        {
            if (item == null || !item.IsRunning) return "Stopped";
            if (item.IsEfficiency) return "Efficiency mode";
            if (item.EcoStatus == EcoStatus.Blocked && string.Equals(item.PermanentMode, "efficiency", StringComparison.Ordinal))
            {
                return "Blocked by Windows";
            }
            if (item.EcoStatus == EcoStatus.Retrying) return "Applying\u2026";
            return "Running";
        }

        private static List<string> BuildPolicyParts(ProcessRowItem item, out bool isOverLimit)
        {
            isOverLimit = false;
            List<string> parts = new List<string>();
            if (item == null) return parts;

            if (!item.IsRunning)
            {
                parts.Add("Stopped");
                if (item.IsAutoKillOnClose) parts.Add("Auto-kill");
                if (item.IsBannedFromBackground) parts.Add("Quarantined");
            }
            else
            {
                double limitUsage = item.IsGroup ? item.RamMb : (item.RamLimitGroupMb > 0 ? item.RamLimitGroupMb : item.RamMb);
                if (item.RamLimitMb > 0 && limitUsage > item.RamLimitMb)
                {
                    isOverLimit = true;
                    parts.Add("Over " + FormatLimitValue(item.RamLimitMb));
                }
                else if (item.RamLimitMb > 0)
                {
                    parts.Add("Limit " + FormatLimitValue(item.RamLimitMb) + (item.RamLimitEnforce ? " (trim)" : ""));
                }

                if (string.Equals(item.PermanentMode, "efficiency", StringComparison.Ordinal))
                {
                    if (item.IsEfficiency) parts.Add("Efficiency mode");
                    else if (item.EcoStatus == EcoStatus.Retrying) parts.Add("Efficiency (applying)");
                    else if (item.EcoStatus == EcoStatus.Unavailable) parts.Add("Watcher offline");
                    else parts.Add("Blocked by Windows");
                }
                else if (string.Equals(item.PermanentMode, "normal", StringComparison.Ordinal))
                {
                    parts.Add("Normal");
                }

                if (item.IsAutoKillOnClose) parts.Add("Auto-kill");
                if (item.IsBannedFromBackground) parts.Add("Quarantined");
            }

            return parts;
        }

        public static string BuildPolicySummary(ProcessRowItem item, out bool isOverLimit)
        {
            List<string> parts = BuildPolicyParts(item, out isOverLimit);
            if (parts.Count == 0) return EmptyMarker;
            if (parts.Count <= 2) return string.Join(", ", parts.ToArray());
            return parts[0] + ", " + parts[1] + " +" + (parts.Count - 2).ToString(CultureInfo.InvariantCulture);
        }

        public static string BuildPolicyTooltip(ProcessRowItem item)
        {
            bool unused;
            List<string> parts = BuildPolicyParts(item, out unused);
            if (parts.Count == 0) return "No active policy";
            return string.Join(", ", parts.ToArray());
        }

        public static string TruncateMiddleEnd(string text, int maxChars)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= maxChars || maxChars < 10) return text ?? "";
            int tailLen = Math.Max(4, maxChars / 4);
            int headLen = maxChars - tailLen - 1;
            return text.Substring(0, headLen) + "\u2026" + text.Substring(text.Length - tailLen);
        }

        // WCAG 2.1 contrast math used by CoreHush.Tests.exe to assert DESIGN.md token pairs
        public static double ComputeContrastRatio(string hex1, string hex2)
        {
            double l1 = RelativeLuminance(hex1);
            double l2 = RelativeLuminance(hex2);
            double light = Math.Max(l1, l2);
            double dark = Math.Min(l1, l2);
            return (light + 0.05) / (dark + 0.05);
        }

        private static double RelativeLuminance(string hex)
        {
            string h = (hex ?? "").Trim().TrimStart('#');
            if (h.Length != 6) return 0.0;
            int r = Convert.ToInt32(h.Substring(0, 2), 16);
            int g = Convert.ToInt32(h.Substring(2, 2), 16);
            int b = Convert.ToInt32(h.Substring(4, 2), 16);
            return 0.2126 * Linearize(r / 255.0) + 0.7152 * Linearize(g / 255.0) + 0.0722 * Linearize(b / 255.0);
        }

        private static double Linearize(double c)
        {
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
    }
}
