using System;
using System.Collections.Generic;
using System.ComponentModel;
using CoreHush.Core;

namespace CoreHush.App
{
    public sealed class ProcessRowViewModel : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        private string _rowKey = "";
        private string _name = "";
        private string _nameTooltip = "";
        private string _statusText = "";
        private string _cpuText = Formatting.EmptyMarker;
        private string _memoryText = Formatting.EmptyMarker;
        private string _memoryTooltip = "";
        private string _uptimeText = Formatting.EmptyMarker;
        private string _policyText = Formatting.EmptyMarker;
        private string _policyTooltip = "";
        private string _groupCountText = "";
        private string _primaryActionLabel = "";
        private string _primaryActionTooltip = "";
        private bool _isGroup;
        private bool _isChild;
        private bool _isExpanded;
        private bool _isRunning;
        private bool _isService;
        private bool _isProtected;
        private bool _isSelf;
        private bool _isSharedSvchost;
        private bool _isEfficiency;
        private bool _isBlocked;
        private bool _isOverLimit;
        private bool _isPendingEco;
        private bool _showGroupCount;
        private bool _showChevron;
        private bool _showLock;
        private bool _showActionButtons;
        private bool _showOverflowButton;
        private bool _compactStatusDot;
        private double _memBarRatio;
        private bool _currentlyGb;
        private bool _isHotCpu;
        private bool _isWarnCpu;
        private bool _isHotMem;
        private bool _isWarnMem;
        private string _memBarLevel = "normal"; // normal, high, critical
        private double _rowHeight = 38.0;
        private ProcessRowItem _model;

        public string RowKey { get { return _rowKey; } }
        public ProcessRowItem Model { get { return _model; } }

        public string Name { get { return _name; } }
        public string NameTooltip { get { return _nameTooltip; } }
        public string StatusText { get { return _statusText; } }
        public string CpuText { get { return _cpuText; } }
        public string MemoryText { get { return _memoryText; } }
        public string MemoryTooltip { get { return _memoryTooltip; } }
        public string UptimeText { get { return _uptimeText; } }
        public string PolicyText { get { return _policyText; } }
        public string PolicyTooltip { get { return _policyTooltip; } }
        public string GroupCountText { get { return _groupCountText; } }
        public string PrimaryActionLabel { get { return _primaryActionLabel; } }
        public string PrimaryActionTooltip { get { return _primaryActionTooltip; } }
        public bool IsGroup { get { return _isGroup; } }
        public bool IsChild { get { return _isChild; } }
        public bool IsExpanded { get { return _isExpanded; } }
        public bool IsRunning { get { return _isRunning; } }
        public bool IsService { get { return _isService; } }
        public bool IsProtected { get { return _isProtected; } }
        public bool IsSelf { get { return _isSelf; } }
        public bool IsSharedSvchost { get { return _isSharedSvchost; } }
        public bool IsEfficiency { get { return _isEfficiency; } }
        public bool IsBlocked { get { return _isBlocked; } }
        public bool IsOverLimit { get { return _isOverLimit; } }
        public bool IsPendingEco { get { return _isPendingEco; } }
        public bool ShowGroupCount { get { return _showGroupCount; } }
        public bool ShowChevron { get { return _showChevron; } }
        public bool ShowLock { get { return _showLock; } }
        public bool ShowActionButtons { get { return _showActionButtons; } }
        public bool ShowOverflowButton { get { return _showOverflowButton; } }
        public bool CompactStatusDot { get { return _compactStatusDot; } }
        public double MemBarRatio { get { return _memBarRatio; } }
        public bool IsHotCpu { get { return _isHotCpu; } }
        public bool IsWarnCpu { get { return _isWarnCpu; } }
        public bool IsHotMem { get { return _isHotMem; } }
        public bool IsWarnMem { get { return _isWarnMem; } }
        public string MemBarLevel { get { return _memBarLevel; } }
        public double RowHeight { get { return _rowHeight; } }

        public void UpdateFrom(ProcessRowItem item, long nowMs, double rowHeight, bool compactStatus)
        {
            UpdateFrom(item, nowMs, rowHeight, compactStatus, FilterScope.All);
        }

        public void UpdateFrom(ProcessRowItem item, long nowMs, double rowHeight, bool compactStatus, FilterScope activeScope)
        {
            if (item == null) return;
            bool keyChanged = !string.Equals(_rowKey, item.RowKey, StringComparison.Ordinal);
            _model = item;
            if (keyChanged || !item.IsRunning) _currentlyGb = false;
            Set(ref _rowKey, item.RowKey, "RowKey");
            PropertyChangedEventHandler modelHandler = PropertyChanged;
            if (modelHandler != null) modelHandler(this, new PropertyChangedEventArgs("Model"));
            Set(ref _rowHeight, rowHeight, "RowHeight");
            Set(ref _compactStatusDot, compactStatus, "CompactStatusDot");

            // Let WPF TextTrimming trim dynamically to actual column width (avoids premature truncation on wide monitors).
            Set(ref _name, item.Name ?? "", "Name");

            string detail = !string.IsNullOrEmpty(item.ServiceDescription) ? item.ServiceDescription
                : (!string.IsNullOrEmpty(item.WindowTitle) ? item.WindowTitle
                : (item.IsChild ? ("PID " + item.Pid.ToString()) : ""));
            string tip = string.IsNullOrEmpty(detail) ? (item.Name ?? "") : ((item.Name ?? "") + " \u2014 " + detail);
            Set(ref _nameTooltip, tip, "NameTooltip");

            bool showCh = !item.IsChild && item.GroupCount > 1;
            Set(ref _showChevron, showCh, "ShowChevron");
            Set(ref _showGroupCount, showCh, "ShowGroupCount");
            Set(ref _groupCountText, showCh ? item.GroupCount.ToString() : "", "GroupCountText");

            Set(ref _isGroup, item.IsGroup, "IsGroup");
            Set(ref _isChild, item.IsChild, "IsChild");
            Set(ref _isExpanded, item.IsExpanded, "IsExpanded");
            Set(ref _isRunning, item.IsRunning, "IsRunning");
            Set(ref _isService, item.IsService, "IsService");
            Set(ref _isProtected, item.IsProtected, "IsProtected");
            Set(ref _isSelf, item.IsSelf, "IsSelf");
            Set(ref _isSharedSvchost, item.IsSharedSvchost, "IsSharedSvchost");
            Set(ref _isEfficiency, item.IsEfficiency, "IsEfficiency");
            Set(ref _isPendingEco, item.IsPendingEco, "IsPendingEco");

            bool blocked = item.IsRunning &&
                           string.Equals(item.PermanentMode, "efficiency", StringComparison.Ordinal) &&
                           !item.IsEfficiency &&
                           item.EcoStatus != EcoStatus.Retrying;
            Set(ref _isBlocked, blocked, "IsBlocked");

            Set(ref _statusText, Formatting.FormatStatusText(item), "StatusText");
            Set(ref _cpuText, Formatting.FormatCpuPercent(item.CpuPercent, item.HasCpuDelta, item.IsRunning), "CpuText");

            bool isOver;
            string policyTxt = Formatting.BuildPolicySummary(item, out isOver);
            Set(ref _isOverLimit, isOver, "IsOverLimit");
            Set(ref _policyText, policyTxt, "PolicyText");
            Set(ref _policyTooltip, Formatting.BuildPolicyTooltip(item), "PolicyTooltip");

            string memTxt;
            string memTip = null;
            double barRatio = 0.0;
            if (item.IsRunning)
            {
                memTxt = Formatting.FormatMemoryValueWithHysteresis(item.RamMb, item.RamApprox, ref _currentlyGb);
                memTip = "Private memory: " + Formatting.FormatMemoryValue(item.RamMb, item.RamApprox) +
                         " | Working set: " + Formatting.FormatMemoryValue(item.WorkingSetMb, false) +
                         (item.RamLimitMb > 0 ? (" | Limit: " + Formatting.FormatLimitValue(item.RamLimitMb)) : "");
                barRatio = Math.Max(0.0, Math.Min(1.0, item.RamSharePercent / 100.0));
                if (barRatio < 0.01 && item.RamMb > 1.0) barRatio = 0.01;
            }
            else if (item.RamLimitMb > 0)
            {
                memTxt = "\u2264 " + Formatting.FormatLimitValue(item.RamLimitMb);
            }
            else
            {
                memTxt = Formatting.EmptyMarker;
            }
            Set(ref _memoryText, memTxt, "MemoryText");
            Set(ref _memoryTooltip, memTip, "MemoryTooltip");
            Set(ref _memBarRatio, barRatio, "MemBarRatio");

            string memLevel = isOver || item.RamSharePercent >= 25.0 || item.RamMb >= 1500.0 ? "critical"
                : (item.RamSharePercent >= 12.0 || item.RamMb >= 600.0 ? "high" : "normal");
            Set(ref _memBarLevel, memLevel, "MemBarLevel");

            Set(ref _isHotCpu, item.IsRunning && item.HasCpuDelta && item.CpuPercent >= 45.0, "IsHotCpu");
            Set(ref _isWarnCpu, item.IsRunning && item.HasCpuDelta && item.CpuPercent >= 18.0 && item.CpuPercent < 45.0, "IsWarnCpu");
            Set(ref _isHotMem, item.IsRunning && (isOver || item.RamMb >= 1500.0), "IsHotMem");
            Set(ref _isWarnMem, item.IsRunning && !isOver && item.RamMb >= 600.0 && item.RamMb < 1500.0, "IsWarnMem");

            Set(ref _uptimeText, item.IsRunning ? Formatting.FormatUptime(item.StartTimeMs, nowMs) : Formatting.EmptyMarker, "UptimeText");

            // Only lock CoreHush itself, shared svchost hosts, and exact kernel/OS excludes.
            // User apps like chrome/antigravity keep Efficiency mode + Inspector + RAM limits unlocked;
            // termination/auto-kill/quarantine stay blocked in PolicyEnforcer and ContextMenu.
            bool hardLocked = item.IsRunning && (item.IsSelf || item.IsSharedSvchost || ProtectedApps.IsTerminationExcluded(item.BaseName));
            Set(ref _showLock, hardLocked, "ShowLock");

            string actLabel = "";
            string actTip = "";
            bool showActBtn = false;
            bool showOverflow = false;

            if (item.IsRunning && !hardLocked)
            {
                showActBtn = true;
                showOverflow = true;
                if (item.IsPendingEco)
                {
                    actLabel = "Applying\u2026";
                    actTip = "Waiting for Windows Efficiency mode check";
                }
                else if (string.Equals(item.PermanentMode, "efficiency", StringComparison.Ordinal))
                {
                    if (item.IsEfficiency)
                    {
                        actLabel = "Efficiency on";
                        actTip = "Switch back to Normal mode";
                    }
                    else if (item.EcoStatus == EcoStatus.Retrying)
                    {
                        actLabel = "Applying\u2026";
                        actTip = item.EcoReason ?? "Applying Efficiency mode";
                    }
                    else
                    {
                        actLabel = "Blocked";
                        actTip = item.EcoReason ?? "Blocked by Windows";
                    }
                }
                else
                {
                    actLabel = "Efficiency";
                    actTip = "Enable Efficiency mode";
                }
            }
            else if (!item.IsRunning)
            {
                showActBtn = true;
                showOverflow = false;
                bool removeBan = activeScope == FilterScope.Banned
                    ? true
                    : (activeScope == FilterScope.AutoKill ? false : item.IsBannedFromBackground);
                actLabel = removeBan ? "Remove quarantine" : "Remove auto-kill";
                actTip = removeBan ? "Remove saved quarantine rule" : "Remove saved auto-kill rule";
            }

            Set(ref _showActionButtons, showActBtn, "ShowActionButtons");
            Set(ref _showOverflowButton, showOverflow, "ShowOverflowButton");
            Set(ref _primaryActionLabel, actLabel, "PrimaryActionLabel");
            Set(ref _primaryActionTooltip, actTip, "PrimaryActionTooltip");
        }

        private void Set<T>(ref T field, T value, string propertyName)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return;
            field = value;
            PropertyChangedEventHandler h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
