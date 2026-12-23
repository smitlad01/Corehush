using System;
using System.Collections.Generic;

namespace CoreHush.Core
{
    public enum EcoStatus
    {
        None,
        Active,
        Blocked,
        Retrying,
        Unavailable
    }

    public enum FilterScope
    {
        All,
        Efficiency,
        Normal,
        Services,
        AutoKill,
        Banned
    }

    public enum SortKey
    {
        RamDesc,
        RamAsc,
        CpuPctDesc,
        CpuPctAsc,
        UptimeDesc,
        UptimeAsc,
        NameAsc,
        NameDesc,
        StatusAsc,
        StatusDesc
    }

    public struct IdentityKey : IEquatable<IdentityKey>
    {
        public readonly int Pid;
        public readonly long CreateTimeTicks;

        public IdentityKey(int pid, long createTimeTicks)
        {
            Pid = pid;
            CreateTimeTicks = createTimeTicks;
        }

        public bool Equals(IdentityKey other)
        {
            return Pid == other.Pid && CreateTimeTicks == other.CreateTimeTicks;
        }

        public override bool Equals(object obj)
        {
            return (obj is IdentityKey) && Equals((IdentityKey)obj);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                return (Pid * 397) ^ CreateTimeTicks.GetHashCode();
            }
        }

        public override string ToString()
        {
            return Pid.ToString() + ":" + CreateTimeTicks.ToString();
        }
    }

    public sealed class RuleSet
    {
        public List<string> Efficiency { get; set; }
        public List<string> Normal { get; set; }
        public List<string> AutoKillOnClose { get; set; }
        public List<string> BanFromBackground { get; set; }
        public Dictionary<string, int> RamLimits { get; set; }
        public Dictionary<string, bool> RamLimitEnforce { get; set; }
        public Dictionary<string, object> ExtraFields { get; set; }

        public RuleSet()
        {
            Efficiency = new List<string>();
            Normal = new List<string>();
            AutoKillOnClose = new List<string>();
            BanFromBackground = new List<string>();
            RamLimits = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            RamLimitEnforce = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            ExtraFields = new Dictionary<string, object>(StringComparer.Ordinal);
        }

        public RuleSet Clone()
        {
            RuleSet copy = new RuleSet();
            copy.Efficiency = new List<string>(Efficiency ?? new List<string>());
            copy.Normal = new List<string>(Normal ?? new List<string>());
            copy.AutoKillOnClose = new List<string>(AutoKillOnClose ?? new List<string>());
            copy.BanFromBackground = new List<string>(BanFromBackground ?? new List<string>());
            copy.RamLimits = new Dictionary<string, int>(RamLimits ?? new Dictionary<string, int>(), StringComparer.OrdinalIgnoreCase);
            copy.RamLimitEnforce = new Dictionary<string, bool>(RamLimitEnforce ?? new Dictionary<string, bool>(), StringComparer.OrdinalIgnoreCase);
            copy.ExtraFields = new Dictionary<string, object>(ExtraFields ?? new Dictionary<string, object>(), StringComparer.Ordinal);
            return copy;
        }
    }

    public sealed class ServiceEntry
    {
        public string Name;
        public string DisplayName;
    }

    public sealed class RawProcessSample
    {
        public int Pid;
        public string ProcessName;
        public long PrivateWorkingSetBytes;
        public long WorkingSetBytes;
        public long PrivateBytes;
        public bool HasPrivateWorkingSet;
        public long CpuTime100ns;
        public long CreateTimeUtcTicks;
        public int BasePriority;
    }

    public sealed class SystemStats
    {
        public double TotalGb;
        public double FreeGb;
        public double UsedGb;
        public int PercentUsed;
        public double TotalBytes;
        public double CpuPercent;
        public bool HasCpuDelta;
        public int CpuCores;
        public long TimestampMs;
    }

    public sealed class ProcessEntry
    {
        public IdentityKey Key;
        public int Pid;
        public string BaseName;
        public string RawName;
        public string DisplayName;
        public string RuleTarget;
        public string ServiceDescription;
        public bool IsService;
        public bool HasWindow;
        public string WindowTitle;
        public double RamMb;
        public double WorkingSetMb;
        public double PrivateBytesMb;
        public bool RamApprox;
        public long? StartTimeMs;
        public double CpuSec;
        public double CpuPercent;
        public bool HasCpuDelta;
        public string Priority;
        public int EcoProbeValue; // 1 = active, 0 = off, -1 = access denied
        public bool IsEfficiency;
        public EcoStatus EcoStatus;
        public string EcoReason;
        public string PermanentMode; // "efficiency", "normal", "none"
        public bool IsAutoKillOnClose;
        public bool IsBannedFromBackground;
        public bool IsProtected;
        public int RamLimitMb;
        public string RamLimitKey;
        public double RamLimitGroupMb;
        public bool RamLimitEnforce;
        public double GroupRamMb;
        public bool IsRunning;
        public bool IsSynthesized;
    }

    public sealed class Snapshot
    {
        public long TimestampMs;
        public double SampleDurationMs;
        public bool UsedFallback;
        public SystemStats System;
        public List<ProcessEntry> Processes;
    }

    public sealed class ProcessRowItem
    {
        public string RowKey;
        public string GroupKey;
        public bool IsGroup;
        public bool IsChild;
        public bool IsExpanded;
        public int GroupCount;
        public bool IsRunning;
        public int Pid;
        public string Name;
        public string RawName;
        public string BaseName;
        public string RuleTarget;
        public string ServiceDescription;
        public string WindowTitle;
        public bool IsService;
        public bool IsProtected;
        public bool IsSelf;
        public bool IsSharedSvchost;
        public double RamMb;
        public double WorkingSetMb;
        public double PrivateBytesMb;
        public bool RamApprox;
        public double RamSharePercent;
        public int RamLimitMb;
        public double RamLimitGroupMb;
        public bool RamLimitEnforce;
        public double CpuSec;
        public double CpuPercent;
        public bool HasCpuDelta;
        public long? StartTimeMs;
        public string Priority;
        public bool IsEfficiency;
        public EcoStatus EcoStatus;
        public string EcoReason;
        public string PermanentMode;
        public bool IsAutoKillOnClose;
        public bool IsBannedFromBackground;
        public bool IsPendingEco;
        public ProcessEntry SourceEntry;
    }

    public sealed class FilterCounts
    {
        public int All;
        public int Efficiency;
        public int Normal;
        public int Services;
        public int AutoKillRules;
        public int BannedRules;
        public int TotalRunning;
    }

    public sealed class ViewResult
    {
        public List<ProcessRowItem> Rows;
        public FilterCounts Counts;
    }

    public sealed class UpdateCheckResult
    {
        public bool UpdateAvailable;
        public string LatestVersion;
        public string DownloadUrl;
        public string ExpectedSha256;
        public string ChecksumUrl;
        public string ReleaseNotes;
        public string Error;
    }

    public sealed class UpdateDownloadResult
    {
        public bool Success;
        public bool Verified;
        public string FilePath;
        public string Error;
    }

    public sealed class EcoApplyResult
    {
        public int Matched;
        public int Applied;
        public int Failed;
        public int AccessDenied;
        public int LastError;
        public string Reason;
    }

    public sealed class ActionResult
    {
        public bool Success;
        public bool BlockedByProtection;
        public bool AccessDenied;
        public string Message;
        public EcoApplyResult EcoResult;
    }

    public sealed class UiPreferences
    {
        public double Left;
        public double Top;
        public double Width;
        public double Height;
        public bool HasBounds;
        public bool CompactMode;
        public double InspectorWidth;
        public bool ElevationBannerDismissed;
        public string SortKeyName;

        public UiPreferences()
        {
            Width = 1280;
            Height = 800;
            InspectorWidth = 340;
            SortKeyName = "RamDesc";
        }
    }
}
