using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using CoreHush.Core;
using SortKey = CoreHush.Core.SortKey;

namespace CoreHush.App
{
    public sealed class MainWindow : Window
    {
        private readonly string _baseDir;
        private readonly int _currentPid;
        private readonly RulesStore _rulesStore;
        private readonly EcoQosProbeCache _ecoCache;
        private readonly ProcessSampler _sampler;
        private readonly PolicyEnforcer _enforcer;
        private readonly UsageLearner _usageLearner;
        private readonly RowOrderState _orderState;
        private readonly UiPreferences _prefs;

        private ThemePalette _palette;
        private RuleSet _currentRules;
        private Snapshot _latestSnapshot;
        private Snapshot _pendingSnapshot;
        private readonly object _snapLock = new object();
        private int _uiDispatchQueued;
        private int _consecutiveFailures;
        private volatile bool _isClosing;
        private volatile bool _isMinimized;
        private Thread _samplerThread;
        private readonly AutoResetEvent _wakeSampler = new AutoResetEvent(false);

        private FilterScope _activeScope = FilterScope.All;
        private SortKey _activeSortKey = SortKey.RamDesc;
        private string _searchQuery = "";
        private readonly HashSet<string> _expandedGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _pendingEcoTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, DateTime> _pendingEcoStartedUtc = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        private readonly ObservableCollection<ProcessRowViewModel> _rows = new ObservableCollection<ProcessRowViewModel>();
        private readonly Dictionary<string, ProcessRowViewModel> _rowsByKey = new Dictionary<string, ProcessRowViewModel>(StringComparer.Ordinal);
        private string _selectedRowKey;
        private ProcessRowItem _inspectedItem;
        private RuleSet _lastUndoSnapshot;
        private bool _pointerOverList;
        private bool _contextMenuOpen;
        private bool _isRebuildingView;
        private bool _suppressSortComboEvent;
        private IInputElement _lastModalFocus;

        private bool _isElevated;
        private bool _daemonRunning;
        private bool _elevBannerDismissed;
        private UpdateCheckResult _latestUpdate;
        private bool _updateDownloading;

        // Timers
        private readonly DispatcherTimer _searchDebounceTimer;
        private readonly DispatcherTimer _toastTimer;

        // UI Elements
        private Grid _rootGrid;
        private TextBlock _cpuCardVal;
        private Canvas _cpuSparkline;
        private TextBlock _memCardVal;
        private TextBlock _memCardPct;
        private Border _memCardBarFill;
        private Border _privPill;
        private Ellipse _privDot;
        private TextBlock _privText;
        private Button _headerUpdateBtn;

        private Border _elevBanner;
        private Border _corruptBanner;
        private TextBlock _corruptBannerText;
        private Border _telemetryBanner;
        private Border _globalErrorBanner;
        private TextBlock _globalErrorText;
        private string _lastGlobalErrorDetails = "";

        private TextBox _searchBox;
        private TextBlock _searchPlaceholder;
        private TextBlock _searchHint;
        private readonly Dictionary<FilterScope, Button> _filterButtons = new Dictionary<FilterScope, Button>();
        private readonly Dictionary<FilterScope, TextBlock> _filterCounters = new Dictionary<FilterScope, TextBlock>();
        private ComboBox _sortCombo;
        private Button _compactBtn;

        private Grid _bodyGrid;
        private ColumnDefinition _inspectorCol;
        private Grid _headerRowGrid;
        private readonly Dictionary<string, TextBlock> _colHeaderLabels = new Dictionary<string, TextBlock>();
        private readonly List<ColumnDefinition> _headerColDefs = new List<ColumnDefinition>();
        private ListView _listView;
        private TextBlock _emptyStateText;
        private bool _hideUptime;
        private bool _hideStatus;
        private bool _overlayInspector;

        private Border _inspectorScrim;
        private Border _inspectorPanel;
        private TextBlock _inspTitle;
        private TextBlock _inspBadge;
        private TextBlock _inspPid;
        private TextBlock _inspPrio;
        private TextBlock _inspRam;
        private TextBlock _inspWs;
        private TextBlock _inspPrivBytes;
        private TextBlock _inspCpu;
        private TextBlock _inspUptime;
        private TextBlock _inspUsageText;
        private Border _inspEcoBox;
        private TextBlock _inspEcoText;
        private Border _inspSvcBox;
        private TextBlock _inspSvcText;
        private Border _swEffCard;
        private Border _swEffTrack;
        private Ellipse _swEffKnob;
        private Border _swAutoKillCard;
        private Border _swAutoKillTrack;
        private Ellipse _swAutoKillKnob;
        private Border _swBanCard;
        private Border _swBanTrack;
        private Ellipse _swBanKnob;
        private TextBox _inspRamInput;
        private ComboBox _inspRamUnit;
        private CheckBox _inspRamEnforce;
        private TextBlock _inspRamHint;
        private bool _inspRamDirty;
        private Button _inspEndTaskBtn;
        private Button _inspEndTreeBtn;

        private TextBlock _footerUpdateText;
        private CheckBox _footerStartupChk;
        private bool _suppressStartupEvent;
        private TextBlock _footerDaemonNote;
        private TextBlock _footerUpdatedAt;
        private TextBlock _footerProcCount;

        private Border _modalOverlay;
        private Border _modalCardHost;
        private Border _toastBorder;
        private TextBlock _toastText;
        private Button _toastUndoBtn;
        private Button _toastActionBtn;
        private Action _toastCustomAction;

        public MainWindow(string baseDir)
        {
            _baseDir = baseDir;
            using (Process cur = Process.GetCurrentProcess()) { _currentPid = cur.Id; }

            _prefs = UiPrefsStore.Load();
            _elevBannerDismissed = _prefs.ElevationBannerDismissed;
            try
            {
                SortKey parsedSort;
                if (!string.IsNullOrEmpty(_prefs.SortKeyName) && Enum.TryParse<SortKey>(_prefs.SortKeyName, true, out parsedSort))
                {
                    _activeSortKey = parsedSort;
                }
            }
            catch { }

            _rulesStore = new RulesStore(baseDir);
            _rulesStore.ExternalRulesChanged += delegate(object s, EventArgs e)
            {
                _wakeSampler.Set();
            };
            _rulesStore.StartWatching();
            _currentRules = _rulesStore.Load();

            _ecoCache = new EcoQosProbeCache();
            _sampler = new ProcessSampler();
            _enforcer = new PolicyEnforcer(_rulesStore, _ecoCache, _currentPid);
            _usageLearner = new UsageLearner(baseDir);
            _orderState = new RowOrderState();

            _isElevated = WatcherClient.IsElevated();
            _daemonRunning = WatcherClient.IsDaemonRunning();

            _palette = Theme.SystemPrefersDark() ? Theme.CreateDark() : Theme.CreateLight();
            Theme.ApplyResourceColors(this.Resources, _palette);
            UiControls.ApplyGlobalControlStyles(this.Resources);

            _searchDebounceTimer = new DispatcherTimer();
            _searchDebounceTimer.Interval = TimeSpan.FromMilliseconds(120);
            _searchDebounceTimer.Tick += delegate(object s, EventArgs e)
            {
                _searchDebounceTimer.Stop();
                _searchQuery = _searchBox != null ? _searchBox.Text : "";
                _orderState.ResetHysteresis();
                RebuildView(true);
            };

            _toastTimer = new DispatcherTimer();
            _toastTimer.Interval = TimeSpan.FromMilliseconds(5000);
            _toastTimer.Tick += delegate(object s, EventArgs e)
            {
                _toastTimer.Stop();
                if (_toastBorder != null) _toastBorder.Visibility = Visibility.Collapsed;
            };

            ConfigureWindow();
            BuildUi();
            ApplyThemeVisuals();

            this.SourceInitialized += OnSourceInitialized;
            this.SizeChanged += delegate(object s, SizeChangedEventArgs e) { UpdateBreakpoints(); };
            this.StateChanged += OnWindowStateChanged;
            this.PreviewKeyDown += OnPreviewKeyDown;
            this.Closing += OnWindowClosing;
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

            StartSamplerThread();
            StartBackgroundUpdateCheck();
        }

        private void ConfigureWindow()
        {
            this.Title = "CoreHush v" + UpdateService.CurrentVersion;
            this.FontFamily = Theme.UiFont;
            this.FontSize = 13;
            this.MinWidth = 960;
            this.MinHeight = 600;
            this.Width = Math.Max(960, _prefs.Width > 0 ? _prefs.Width : 1280);
            this.Height = Math.Max(600, _prefs.Height > 0 ? _prefs.Height : 800);
            this.UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
            this.SetResourceReference(Control.BackgroundProperty, "BgWindow");
            this.SetResourceReference(Control.ForegroundProperty, "TextPrimary");

            ImageSource icon = UiControls.LoadBrandIcon(_baseDir);
            if (icon != null) this.Icon = icon;

            if (_prefs.HasBounds)
            {
                double vw = SystemParameters.VirtualScreenWidth;
                double vh = SystemParameters.VirtualScreenHeight;
                double vx = SystemParameters.VirtualScreenLeft;
                double vy = SystemParameters.VirtualScreenTop;
                double left = Math.Max(vx, Math.Min(vx + vw - this.Width, _prefs.Left));
                double top = Math.Max(vy, Math.Min(vy + vh - this.Height, _prefs.Top));
                this.WindowStartupLocation = WindowStartupLocation.Manual;
                this.Left = left;
                this.Top = top;
            }
            else
            {
                this.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            Win32Native.ApplyWin11Chrome(hwnd, _palette.IsDark);
            Win32Native.AllowRestoreMessage(hwnd, Program.RestoreMessageId);
            HwndSource src = HwndSource.FromHwnd(hwnd);
            if (src != null)
            {
                src.AddHook(WndProcHook);
            }
            UpdateBreakpoints();
        }

        private IntPtr WndProcHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == (int)Program.RestoreMessageId)
            {
                if (this.WindowState == WindowState.Minimized) this.WindowState = WindowState.Normal;
                this.Activate();
                this.Topmost = true;
                this.Topmost = false;
                this.Focus();
                handled = true;
            }
            return IntPtr.Zero;
        }

        private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category != UserPreferenceCategory.General && e.Category != UserPreferenceCategory.Color) return;
            Dispatcher.BeginInvoke(new Action(delegate()
            {
                bool prefersDark = Theme.SystemPrefersDark();
                if (prefersDark == _palette.IsDark) return;
                _palette = prefersDark ? Theme.CreateDark() : Theme.CreateLight();
                Theme.ApplyResourceColors(this.Resources, _palette);
                ApplyThemeVisuals();
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                Win32Native.ApplyWin11Chrome(hwnd, _palette.IsDark);
                if (_cpuSparkline != null) UiControls.RenderSparkline(_cpuSparkline, _sampler.GetCpuHistorySnapshot(), _palette);
                UpdateFilterChipStyles();
                RebuildView(true);
            }));
        }

        private void ApplyThemeVisuals()
        {
            this.Background = _palette.BgWindow;
            this.Foreground = _palette.TextPrimary;
            if (_memCardBarFill != null) UpdateSystemCardsVisuals();
        }

        private void BuildUi()
        {
            _rootGrid = new Grid();
            _rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header 88
            _rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Banners
            _rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Toolbar 48
            _rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Body + Inspector
            _rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Footer 28

            UIElement header = BuildHeader();
            Grid.SetRow(header, 0);
            _rootGrid.Children.Add(header);

            UIElement banners = BuildBanners();
            Grid.SetRow(banners, 1);
            _rootGrid.Children.Add(banners);

            UIElement toolbar = BuildToolbar();
            Grid.SetRow(toolbar, 2);
            _rootGrid.Children.Add(toolbar);

            UIElement body = BuildBody();
            Grid.SetRow(body, 3);
            _rootGrid.Children.Add(body);

            UIElement footer = BuildFooter();
            Grid.SetRow(footer, 4);
            _rootGrid.Children.Add(footer);

            // Overlay modal host (spans all rows)
            _modalOverlay = BuildModalOverlay();
            Grid.SetRowSpan(_modalOverlay, 5);
            _rootGrid.Children.Add(_modalOverlay);

            // Toast notification (bottom right, above footer)
            _toastBorder = BuildToast();
            Grid.SetRowSpan(_toastBorder, 5);
            _rootGrid.Children.Add(_toastBorder);

            this.Content = _rootGrid;
            UpdateBannerVisibility();
            UpdatePrivilegePill();
            UpdateFilterChipStyles();
            UpdateSortHeaderVisuals();
        }

        private UIElement BuildHeader()
        {
            Border bar = new Border();
            bar.SetResourceReference(Border.BackgroundProperty, "BgWindow");
            bar.SetResourceReference(Border.BorderBrushProperty, "Separator");
            bar.BorderThickness = new Thickness(0, 0, 0, 1);
            bar.Padding = new Thickness(24, 16, 24, 12);

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Brand lockup
            StackPanel brand = new StackPanel();
            brand.Orientation = Orientation.Horizontal;
            brand.VerticalAlignment = VerticalAlignment.Center;
            FrameworkElement logo = UiControls.BuildBrandMark(_baseDir, 36, _palette);
            logo.Margin = new Thickness(0, 0, 12, 0);
            brand.Children.Add(logo);

            StackPanel brandText = new StackPanel();
            brandText.VerticalAlignment = VerticalAlignment.Center;
            StackPanel titleRow = new StackPanel();
            titleRow.Orientation = Orientation.Horizontal;
            TextBlock appName = new TextBlock();
            appName.Text = "CoreHush";
            appName.FontSize = 24;
            appName.FontWeight = FontWeights.SemiBold;
            appName.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            titleRow.Children.Add(appName);

            Border verBadge = new Border();
            verBadge.CornerRadius = new CornerRadius(6);
            verBadge.Margin = new Thickness(8, 0, 0, 2);
            verBadge.Padding = new Thickness(6, 1, 6, 1);
            verBadge.VerticalAlignment = VerticalAlignment.Bottom;
            verBadge.SetResourceReference(Border.BackgroundProperty, "BgSurface");
            verBadge.SetResourceReference(Border.BorderBrushProperty, "Separator");
            verBadge.BorderThickness = new Thickness(1);
            TextBlock verText = new TextBlock();
            verText.Text = "v" + UpdateService.CurrentVersion;
            verText.FontSize = 11;
            verText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            Typography.SetNumeralAlignment(verText, FontNumeralAlignment.Tabular);
            verBadge.Child = verText;
            titleRow.Children.Add(verBadge);

            TextBlock sub = new TextBlock();
            sub.Text = "Windows process governor";
            sub.FontSize = 12;
            sub.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            brandText.Children.Add(titleRow);
            brandText.Children.Add(sub);
            brand.Children.Add(brandText);
            Grid.SetColumn(brand, 0);
            g.Children.Add(brand);

            // Right telemetry cards + privilege pill + Update button
            StackPanel right = new StackPanel();
            right.Orientation = Orientation.Horizontal;
            right.VerticalAlignment = VerticalAlignment.Center;

            // CPU Card
            Border cpuCard = new Border();
            cpuCard.CornerRadius = new CornerRadius(10);
            cpuCard.Padding = new Thickness(12, 8, 12, 8);
            cpuCard.Margin = new Thickness(0, 0, 8, 0);
            cpuCard.MinWidth = 176;
            cpuCard.SetResourceReference(Border.BackgroundProperty, "BgSurface");
            cpuCard.SetResourceReference(Border.BorderBrushProperty, "Separator");
            cpuCard.BorderThickness = new Thickness(1);
            Grid cpuGrid = new Grid();
            cpuGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            cpuGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(88) });
            StackPanel cpuLeft = new StackPanel();
            cpuLeft.Margin = new Thickness(0, 0, 12, 0);
            TextBlock cpuLbl = new TextBlock();
            cpuLbl.Text = "CPU";
            cpuLbl.FontSize = 12;
            cpuLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            _cpuCardVal = new TextBlock();
            _cpuCardVal.Text = Formatting.EmptyMarker;
            _cpuCardVal.FontSize = 20;
            _cpuCardVal.FontWeight = FontWeights.SemiBold;
            Typography.SetNumeralAlignment(_cpuCardVal, FontNumeralAlignment.Tabular);
            _cpuCardVal.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            cpuLeft.Children.Add(cpuLbl);
            cpuLeft.Children.Add(_cpuCardVal);
            Grid.SetColumn(cpuLeft, 0);
            cpuGrid.Children.Add(cpuLeft);

            _cpuSparkline = new Canvas();
            _cpuSparkline.Height = 28;
            _cpuSparkline.VerticalAlignment = VerticalAlignment.Bottom;
            _cpuSparkline.Margin = new Thickness(0, 0, 0, 2);
            Grid.SetColumn(_cpuSparkline, 1);
            cpuGrid.Children.Add(_cpuSparkline);
            cpuCard.Child = cpuGrid;
            right.Children.Add(cpuCard);

            // Memory Card
            Border memCard = new Border();
            memCard.CornerRadius = new CornerRadius(10);
            memCard.Padding = new Thickness(12, 8, 12, 8);
            memCard.Margin = new Thickness(0, 0, 8, 0);
            memCard.MinWidth = 200;
            memCard.SetResourceReference(Border.BackgroundProperty, "BgSurface");
            memCard.SetResourceReference(Border.BorderBrushProperty, "Separator");
            memCard.BorderThickness = new Thickness(1);
            StackPanel memStack = new StackPanel();
            Grid memTop = new Grid();
            memTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            memTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock memLbl = new TextBlock();
            memLbl.Text = "Memory";
            memLbl.FontSize = 12;
            memLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            _memCardPct = new TextBlock();
            _memCardPct.Text = Formatting.EmptyMarker;
            _memCardPct.FontSize = 12;
            Typography.SetNumeralAlignment(_memCardPct, FontNumeralAlignment.Tabular);
            _memCardPct.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            Grid.SetColumn(_memCardPct, 1);
            memTop.Children.Add(memLbl);
            memTop.Children.Add(_memCardPct);

            _memCardVal = new TextBlock();
            _memCardVal.Text = Formatting.EmptyMarker;
            _memCardVal.FontSize = 20;
            _memCardVal.FontWeight = FontWeights.SemiBold;
            Typography.SetNumeralAlignment(_memCardVal, FontNumeralAlignment.Tabular);
            _memCardVal.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");

            Border memTrack = new Border();
            memTrack.Height = 3;
            memTrack.CornerRadius = new CornerRadius(2);
            memTrack.Margin = new Thickness(0, 4, 0, 0);
            memTrack.SetResourceReference(Border.BackgroundProperty, "MemTrack");
            memTrack.ClipToBounds = true;
            _memCardBarFill = new Border();
            _memCardBarFill.Height = 3;
            _memCardBarFill.HorizontalAlignment = HorizontalAlignment.Left;
            _memCardBarFill.Width = 0;
            _memCardBarFill.SetResourceReference(Border.BackgroundProperty, "MemNormal");
            memTrack.Child = _memCardBarFill;

            memStack.Children.Add(memTop);
            memStack.Children.Add(_memCardVal);
            memStack.Children.Add(memTrack);
            memCard.Child = memStack;
            right.Children.Add(memCard);

            // Privilege Pill + Update button column
            StackPanel statusCol = new StackPanel();
            statusCol.VerticalAlignment = VerticalAlignment.Center;

            _privPill = new Border();
            _privPill.CornerRadius = new CornerRadius(999);
            _privPill.Padding = new Thickness(10, 4, 10, 4);
            _privPill.Margin = new Thickness(0, 0, 0, 6);
            _privPill.BorderThickness = new Thickness(1);
            _privPill.SetResourceReference(Border.BackgroundProperty, "BgSurface");
            _privPill.SetResourceReference(Border.BorderBrushProperty, "Separator");
            StackPanel pillRow = new StackPanel();
            pillRow.Orientation = Orientation.Horizontal;
            _privDot = new Ellipse();
            _privDot.Width = 7;
            _privDot.Height = 7;
            _privDot.Margin = new Thickness(0, 0, 6, 0);
            _privDot.VerticalAlignment = VerticalAlignment.Center;
            _privText = new TextBlock();
            _privText.FontSize = 12;
            _privText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            pillRow.Children.Add(_privDot);
            pillRow.Children.Add(_privText);
            _privPill.Child = pillRow;
            statusCol.Children.Add(_privPill);

            _headerUpdateBtn = UiControls.MakeButton("Check updates", "Check for updates", false, false, OnUpdateButtonClick);
            _headerUpdateBtn.FontSize = 12;
            _headerUpdateBtn.MinHeight = 26;
            _headerUpdateBtn.Padding = new Thickness(10, 2, 10, 2);
            statusCol.Children.Add(_headerUpdateBtn);

            right.Children.Add(statusCol);
            Grid.SetColumn(right, 1);
            g.Children.Add(right);

            bar.Child = g;
            return bar;
        }

        private UIElement BuildBanners()
        {
            StackPanel stack = new StackPanel();

            // Admin elevation warning banner
            _elevBanner = new Border();
            _elevBanner.SetResourceReference(Border.BackgroundProperty, "WarningFill");
            _elevBanner.SetResourceReference(Border.BorderBrushProperty, "Separator");
            _elevBanner.BorderThickness = new Thickness(0, 0, 0, 1);
            _elevBanner.Padding = new Thickness(24, 8, 24, 8);
            Grid eg = new Grid();
            eg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            eg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            eg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            eg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            FrameworkElement wIcon = UiControls.BuildIconPath("M12,3 L22,20 L2,20 Z M12,9 L12,14 M12,17 L12,17.2", 15, "Warning", 1.8);
            wIcon.Margin = new Thickness(0, 0, 8, 0);
            wIcon.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(wIcon, 0);
            eg.Children.Add(wIcon);

            TextBlock elevMsg = new TextBlock();
            elevMsg.Text = "Running as a standard user. Elevated privileges are required to control protected processes and start the watcher.";
            elevMsg.FontSize = 13;
            elevMsg.VerticalAlignment = VerticalAlignment.Center;
            elevMsg.TextTrimming = TextTrimming.CharacterEllipsis;
            elevMsg.SetResourceReference(TextBlock.ForegroundProperty, "WarningText");
            Grid.SetColumn(elevMsg, 1);
            eg.Children.Add(elevMsg);

            Button relaunchBtn = UiControls.MakeButton("Relaunch as Administrator", "Relaunch as Administrator", false, false, OnRelaunchAdminClick);
            relaunchBtn.Margin = new Thickness(12, 0, 8, 0);
            Grid.SetColumn(relaunchBtn, 2);
            eg.Children.Add(relaunchBtn);

            Button dismissBtn = UiControls.MakeGhostButton("\u00D7", "Dismiss elevation banner", delegate(object s, RoutedEventArgs e)
            {
                _elevBannerDismissed = true;
                _prefs.ElevationBannerDismissed = true;
                UiPrefsStore.Save(_prefs);
                UpdateBannerVisibility();
            });
            Grid.SetColumn(dismissBtn, 3);
            eg.Children.Add(dismissBtn);
            _elevBanner.Child = eg;
            stack.Children.Add(_elevBanner);

            // Corrupt rules.json banner
            _corruptBanner = new Border();
            _corruptBanner.Visibility = Visibility.Collapsed;
            _corruptBanner.SetResourceReference(Border.BackgroundProperty, "WarningFill");
            _corruptBanner.SetResourceReference(Border.BorderBrushProperty, "Separator");
            _corruptBanner.BorderThickness = new Thickness(0, 0, 0, 1);
            _corruptBanner.Padding = new Thickness(24, 8, 24, 8);
            Grid cg = new Grid();
            cg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            cg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _corruptBannerText = new TextBlock();
            _corruptBannerText.VerticalAlignment = VerticalAlignment.Center;
            _corruptBannerText.SetResourceReference(TextBlock.ForegroundProperty, "WarningText");
            Button openFolderBtn = UiControls.MakeButton("Open folder", "Open rules folder", false, false, delegate(object s, RoutedEventArgs e)
            {
                try
                {
                    string path = _rulesStore.CorruptFilePath ?? _rulesStore.GetActiveRulesPath();
                    string dir = System.IO.Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                    {
                        Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true });
                    }
                }
                catch { }
            });
            Grid.SetColumn(openFolderBtn, 1);
            cg.Children.Add(_corruptBannerText);
            cg.Children.Add(openFolderBtn);
            _corruptBanner.Child = cg;
            stack.Children.Add(_corruptBanner);

            // Telemetry retry banner
            _telemetryBanner = new Border();
            _telemetryBanner.Visibility = Visibility.Collapsed;
            _telemetryBanner.SetResourceReference(Border.BackgroundProperty, "WarningFill");
            _telemetryBanner.BorderThickness = new Thickness(0, 0, 0, 1);
            _telemetryBanner.SetResourceReference(Border.BorderBrushProperty, "Separator");
            _telemetryBanner.Padding = new Thickness(24, 6, 24, 6);
            TextBlock tb = new TextBlock();
            tb.Text = "Can\u2019t read process data. Retrying\u2026";
            tb.SetResourceReference(TextBlock.ForegroundProperty, "WarningText");
            _telemetryBanner.Child = tb;
            stack.Children.Add(_telemetryBanner);

            // Global unhandled error banner
            _globalErrorBanner = new Border();
            _globalErrorBanner.Visibility = Visibility.Collapsed;
            _globalErrorBanner.SetResourceReference(Border.BackgroundProperty, "BgRaised");
            _globalErrorBanner.SetResourceReference(Border.BorderBrushProperty, "Danger");
            _globalErrorBanner.BorderThickness = new Thickness(0, 0, 0, 1);
            _globalErrorBanner.Padding = new Thickness(24, 8, 24, 8);
            Grid gg = new Grid();
            gg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            gg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            gg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _globalErrorText = new TextBlock();
            _globalErrorText.VerticalAlignment = VerticalAlignment.Center;
            _globalErrorText.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
            Button copyErrBtn = UiControls.MakeButton("Copy details", "Copy error details", false, false, delegate(object s, RoutedEventArgs e)
            {
                try { Clipboard.SetText(_lastGlobalErrorDetails ?? ""); } catch { }
            });
            copyErrBtn.Margin = new Thickness(8, 0, 4, 0);
            Button closeErrBtn = UiControls.MakeGhostButton("\u00D7", "Close error banner", delegate(object s, RoutedEventArgs e)
            {
                _globalErrorBanner.Visibility = Visibility.Collapsed;
            });
            Grid.SetColumn(copyErrBtn, 1);
            Grid.SetColumn(closeErrBtn, 2);
            gg.Children.Add(_globalErrorText);
            gg.Children.Add(copyErrBtn);
            gg.Children.Add(closeErrBtn);
            _globalErrorBanner.Child = gg;
            stack.Children.Add(_globalErrorBanner);

            return stack;
        }

        private UIElement BuildToolbar()
        {
            Border tb = new Border();
            tb.SetResourceReference(Border.BackgroundProperty, "BgWindow");
            tb.SetResourceReference(Border.BorderBrushProperty, "Separator");
            tb.BorderThickness = new Thickness(0, 0, 0, 1);
            tb.Padding = new Thickness(24, 8, 24, 8);

            Grid g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Search box with / hint
            Border searchShell = new Border();
            searchShell.Width = 220;
            searchShell.Height = 32;
            searchShell.CornerRadius = new CornerRadius(6);
            searchShell.BorderThickness = new Thickness(1);
            searchShell.Margin = new Thickness(0, 0, 12, 0);
            searchShell.SetResourceReference(Border.BackgroundProperty, "BgSurface");
            searchShell.SetResourceReference(Border.BorderBrushProperty, "BorderControl");

            Grid sg = new Grid();
            sg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            sg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            FrameworkElement sIcon = UiControls.BuildIconPath("M11,4 A7,7 0 1,0 11,18 A7,7 0 1,0 11,4 Z M20,20 L16.2,16.2", 14, "TextTertiary", 1.7);
            sIcon.Margin = new Thickness(10, 0, 6, 0);
            sIcon.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(sIcon, 0);
            sg.Children.Add(sIcon);

            Grid inputLayer = new Grid();
            _searchPlaceholder = new TextBlock();
            _searchPlaceholder.Text = "Search processes or PID";
            _searchPlaceholder.FontSize = 13;
            _searchPlaceholder.VerticalAlignment = VerticalAlignment.Center;
            _searchPlaceholder.IsHitTestVisible = false;
            _searchPlaceholder.SetResourceReference(TextBlock.ForegroundProperty, "TextTertiary");

            _searchBox = new TextBox();
            _searchBox.FontFamily = Theme.UiFont;
            _searchBox.FontSize = 13;
            _searchBox.BorderThickness = new Thickness(0);
            _searchBox.Background = Brushes.Transparent;
            _searchBox.VerticalContentAlignment = VerticalAlignment.Center;
            _searchBox.SetResourceReference(Control.ForegroundProperty, "TextPrimary");
            _searchBox.SetResourceReference(TextBox.CaretBrushProperty, "Accent");
            AutomationProperties.SetName(_searchBox, "Search processes or PID");
            _searchBox.TextChanged += delegate(object s, TextChangedEventArgs e)
            {
                bool hasText = !string.IsNullOrEmpty(_searchBox.Text);
                _searchPlaceholder.Visibility = hasText ? Visibility.Collapsed : Visibility.Visible;
                _searchHint.Visibility = hasText ? Visibility.Collapsed : Visibility.Visible;
                _searchDebounceTimer.Stop();
                _searchDebounceTimer.Start();
            };
            inputLayer.Children.Add(_searchPlaceholder);
            inputLayer.Children.Add(_searchBox);
            Grid.SetColumn(inputLayer, 1);
            sg.Children.Add(inputLayer);

            Border hintPill = new Border();
            hintPill.CornerRadius = new CornerRadius(4);
            hintPill.BorderThickness = new Thickness(1);
            hintPill.Padding = new Thickness(5, 0, 5, 0);
            hintPill.Margin = new Thickness(4, 0, 8, 0);
            hintPill.VerticalAlignment = VerticalAlignment.Center;
            hintPill.SetResourceReference(Border.BorderBrushProperty, "BorderControl");
            _searchHint = new TextBlock();
            _searchHint.Text = "/";
            _searchHint.FontSize = 11;
            _searchHint.SetResourceReference(TextBlock.ForegroundProperty, "TextTertiary");
            hintPill.Child = _searchHint;
            _searchBox.TextChanged += delegate(object s2, TextChangedEventArgs e2)
            {
                hintPill.Visibility = string.IsNullOrEmpty(_searchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
            };
            Grid.SetColumn(hintPill, 2);
            sg.Children.Add(hintPill);

            searchShell.Child = sg;
            Grid.SetColumn(searchShell, 0);
            g.Children.Add(searchShell);

            // Filter chips on dedicated full-width row so they never collapse into a vertical tower at 960px.
            WrapPanel chips = new WrapPanel();
            chips.VerticalAlignment = VerticalAlignment.Center;
            chips.Margin = new Thickness(0, 8, 0, 0);
            chips.Children.Add(MakeFilterChip(FilterScope.All, "All"));
            chips.Children.Add(MakeFilterChip(FilterScope.Efficiency, "Efficiency mode"));
            chips.Children.Add(MakeFilterChip(FilterScope.Normal, "Normal"));
            chips.Children.Add(MakeFilterChip(FilterScope.Services, "Services"));
            chips.Children.Add(MakeFilterChip(FilterScope.AutoKill, "Auto-kill"));
            chips.Children.Add(MakeFilterChip(FilterScope.Banned, "Quarantined"));
            Grid.SetRow(chips, 1);
            Grid.SetColumn(chips, 0);
            Grid.SetColumnSpan(chips, 3);
            g.Children.Add(chips);

            // Right actions: Optimise, Sort, Compact, Refresh, + Add rule
            StackPanel actions = new StackPanel();
            actions.Orientation = Orientation.Horizontal;
            actions.VerticalAlignment = VerticalAlignment.Center;

            Button optimiseBtn = UiControls.MakeButton("Optimise", "Open optimisation recommendations", false, false, delegate(object s, RoutedEventArgs e)
            {
                OpenOptimiseModal();
            });
            optimiseBtn.Margin = new Thickness(0, 0, 10, 0);
            optimiseBtn.SetResourceReference(Control.BackgroundProperty, "BgSelected");
            optimiseBtn.SetResourceReference(Control.BorderBrushProperty, "AccentMuted");
            optimiseBtn.SetResourceReference(Control.ForegroundProperty, "Accent");
            optimiseBtn.FontWeight = FontWeights.SemiBold;
            actions.Children.Add(optimiseBtn);

            _sortCombo = MakeComboBox(new string[]
            {
                "Memory (high\u2013low)",
                "Memory (low\u2013high)",
                "CPU (high\u2013low)",
                "CPU (low\u2013high)",
                "Uptime (longest)",
                "Uptime (shortest)",
                "Name (A\u2013Z)",
                "Name (Z\u2013A)",
                "Status (A\u2013Z)",
                "Status (Z\u2013A)"
            }, "Sort processes");
            _sortCombo.Width = 156;
            _sortCombo.Margin = new Thickness(0, 0, 8, 0);
            _sortCombo.SelectedIndex = SortKeyToComboIndex(_activeSortKey);
            _sortCombo.SelectionChanged += delegate(object s, SelectionChangedEventArgs e)
            {
                if (_suppressSortComboEvent) return;
                _activeSortKey = ComboIndexToSortKey(_sortCombo.SelectedIndex);
                _prefs.SortKeyName = _activeSortKey.ToString();
                UiPrefsStore.Save(_prefs);
                _orderState.ResetHysteresis();
                UpdateSortHeaderVisuals();
                RebuildView(true);
            };
            actions.Children.Add(_sortCombo);

            _compactBtn = UiControls.MakeButton(_prefs.CompactMode ? "Comfortable" : "Compact", "Toggle row density", false, false, delegate(object s, RoutedEventArgs e)
            {
                _prefs.CompactMode = !_prefs.CompactMode;
                _compactBtn.Content = _prefs.CompactMode ? "Comfortable" : "Compact";
                UiPrefsStore.Save(_prefs);
                RebuildView(true);
            });
            _compactBtn.Margin = new Thickness(0, 0, 8, 0);
            actions.Children.Add(_compactBtn);

            Button refreshBtn = UiControls.MakeButton("Refresh", "Refresh process list", false, false, delegate(object s, RoutedEventArgs e)
            {
                _sampler.TriggerServicesRefreshIfDue(true);
                _wakeSampler.Set();
                ShowToast("Refreshing\u2026", null, null, null);
            });
            refreshBtn.Margin = new Thickness(0, 0, 8, 0);
            actions.Children.Add(refreshBtn);

            Button addRuleBtn = UiControls.MakeButton("+ Add rule", "Add rule", true, false, delegate(object s, RoutedEventArgs e)
            {
                OpenAddRuleModal("", "efficiency");
            });
            actions.Children.Add(addRuleBtn);

            Grid.SetColumn(actions, 2);
            g.Children.Add(actions);

            tb.Child = g;
            return tb;
        }

        private Button MakeFilterChip(FilterScope scope, string label)
        {
            Button btn = new Button();
            btn.Cursor = Cursors.Hand;
            btn.Margin = new Thickness(0, 0, 6, 4);
            btn.Padding = new Thickness(10, 4, 10, 4);
            btn.MinHeight = 28;
            btn.FontFamily = Theme.UiFont;
            btn.FontSize = 12;
            AutomationProperties.SetName(btn, label + " filter");

            StackPanel sp = new StackPanel();
            sp.Orientation = Orientation.Horizontal;
            TextBlock lbl = new TextBlock();
            lbl.Text = label;
            lbl.Margin = new Thickness(0, 0, 6, 0);
            lbl.VerticalAlignment = VerticalAlignment.Center;
            TextBlock cnt = new TextBlock();
            cnt.Text = "0";
            cnt.FontSize = 11;
            cnt.VerticalAlignment = VerticalAlignment.Center;
            Typography.SetNumeralAlignment(cnt, FontNumeralAlignment.Tabular);
            sp.Children.Add(lbl);
            sp.Children.Add(cnt);
            btn.Content = sp;

            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "bd";
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(999));
            bd.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;

            Trigger chipHover = new Trigger();
            chipHover.Property = UIElement.IsMouseOverProperty;
            chipHover.Value = true;
            chipHover.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("AccentMuted"), "bd"));
            tpl.Triggers.Add(chipHover);

            Trigger chipPress = new Trigger();
            chipPress.Property = Button.IsPressedProperty;
            chipPress.Value = true;
            chipPress.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("BgPressed"), "bd"));
            tpl.Triggers.Add(chipPress);

            Trigger chipFocus = new Trigger();
            chipFocus.Property = UIElement.IsKeyboardFocusedProperty;
            chipFocus.Value = true;
            chipFocus.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("Accent"), "bd"));
            tpl.Triggers.Add(chipFocus);

            btn.Template = tpl;

            btn.Click += delegate(object s, RoutedEventArgs e)
            {
                _activeScope = scope;
                _orderState.ResetHysteresis();
                UpdateFilterChipStyles();
                RebuildView(true);
            };

            _filterButtons[scope] = btn;
            _filterCounters[scope] = cnt;
            return btn;
        }

        private void UpdateFilterChipStyles()
        {
            foreach (KeyValuePair<FilterScope, Button> kvp in _filterButtons)
            {
                bool active = kvp.Key == _activeScope;
                Button b = kvp.Value;
                b.SetResourceReference(Control.BackgroundProperty, active ? "BgSelected" : "BgSurface");
                b.SetResourceReference(Control.BorderBrushProperty, active ? "AccentMuted" : "Separator");
                b.SetResourceReference(Control.ForegroundProperty, active ? "Accent" : "TextSecondary");
                StackPanel sp = b.Content as StackPanel;
                if (sp != null && sp.Children.Count == 2)
                {
                    ((TextBlock)sp.Children[0]).SetResourceReference(TextBlock.ForegroundProperty, active ? "Accent" : "TextSecondary");
                    ((TextBlock)sp.Children[1]).SetResourceReference(TextBlock.ForegroundProperty, active ? "Accent" : "TextTertiary");
                }
            }
        }

        private UIElement BuildBody()
        {
            _bodyGrid = new Grid();
            _bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _inspectorCol = new ColumnDefinition { Width = new GridLength(0) };
            _bodyGrid.ColumnDefinitions.Add(_inspectorCol);

            // Process list area
            Grid listArea = new Grid();
            listArea.RowDefinitions.Add(new RowDefinition { Height = new GridLength(32) }); // Fixed header row
            listArea.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            UIElement colHeaders = BuildColumnHeaders();
            Grid.SetRow(colHeaders, 0);
            listArea.Children.Add(colHeaders);

            _listView = new ListView();
            _listView.ItemsSource = _rows;
            _listView.BorderThickness = new Thickness(0);
            _listView.SetResourceReference(Control.BackgroundProperty, "BgWindow");
            _listView.SelectionMode = SelectionMode.Single;
            ScrollViewer.SetHorizontalScrollBarVisibility(_listView, ScrollBarVisibility.Disabled);
            ScrollViewer.SetVerticalScrollBarVisibility(_listView, ScrollBarVisibility.Auto);
            ScrollViewer.SetCanContentScroll(_listView, true);
            VirtualizingStackPanel.SetIsVirtualizing(_listView, true);
            VirtualizingStackPanel.SetVirtualizationMode(_listView, VirtualizationMode.Recycling);
            AutomationProperties.SetName(_listView, "Process list");

            _listView.MouseEnter += delegate(object s, MouseEventArgs e) { _pointerOverList = true; };
            _listView.MouseLeave += delegate(object s, MouseEventArgs e) { _pointerOverList = false; };
            _listView.SelectionChanged += OnListSelectionChanged;
            _listView.SizeChanged += delegate(object s, SizeChangedEventArgs e) { RefreshColumnTemplateWidths(); };

            // Clean flat ListViewItem style (no default blue selection rectangle)
            Style itemStyle = new Style(typeof(ListViewItem));
            itemStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
            itemStyle.Setters.Add(new Setter(Control.MarginProperty, new Thickness(0)));
            itemStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
            itemStyle.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Stretch));
            itemStyle.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            itemStyle.Setters.Add(new Setter(Control.FocusVisualStyleProperty, null));

            ControlTemplate itemTpl = new ControlTemplate(typeof(ListViewItem));
            FrameworkElementFactory itemBorder = new FrameworkElementFactory(typeof(Border));
            itemBorder.Name = "rowBd";
            itemBorder.SetValue(Border.BackgroundProperty, new DynamicResourceExtension("BgWindow"));
            itemBorder.SetValue(Border.BorderBrushProperty, new DynamicResourceExtension("Separator"));
            itemBorder.SetValue(Border.BorderThicknessProperty, new Thickness(0, 0, 0, 1));
            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            itemBorder.AppendChild(cp);
            itemTpl.VisualTree = itemBorder;

            Trigger hoverTrig = new Trigger();
            hoverTrig.Property = UIElement.IsMouseOverProperty;
            hoverTrig.Value = true;
            hoverTrig.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("BgHover"), "rowBd"));
            itemTpl.Triggers.Add(hoverTrig);

            Trigger selTrig = new Trigger();
            selTrig.Property = ListBoxItem.IsSelectedProperty;
            selTrig.Value = true;
            selTrig.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("BgSelected"), "rowBd"));
            itemTpl.Triggers.Add(selTrig);

            Trigger focusTrig = new Trigger();
            focusTrig.Property = UIElement.IsKeyboardFocusedProperty;
            focusTrig.Value = true;
            focusTrig.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("Accent"), "rowBd"));
            focusTrig.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(1), "rowBd"));
            itemTpl.Triggers.Add(focusTrig);

            itemStyle.Setters.Add(new Setter(Control.TemplateProperty, itemTpl));
            itemStyle.Setters.Add(new EventSetter(FrameworkElement.MouseRightButtonUpEvent, new MouseButtonEventHandler(OnRowRightClick)));
            _listView.ItemContainerStyle = itemStyle;
            _listView.ItemTemplate = BuildRowTemplate();

            Grid.SetRow(_listView, 1);
            listArea.Children.Add(_listView);

            _emptyStateText = new TextBlock();
            _emptyStateText.Text = "Loading processes\u2026";
            _emptyStateText.FontSize = 13;
            _emptyStateText.HorizontalAlignment = HorizontalAlignment.Center;
            _emptyStateText.VerticalAlignment = VerticalAlignment.Center;
            _emptyStateText.SetResourceReference(TextBlock.ForegroundProperty, "TextTertiary");
            Grid.SetRow(_emptyStateText, 1);
            listArea.Children.Add(_emptyStateText);

            Grid.SetColumn(listArea, 0);
            _bodyGrid.Children.Add(listArea);

            // Overlay scrim for narrow windows (<1080)
            _inspectorScrim = new Border();
            _inspectorScrim.Visibility = Visibility.Collapsed;
            _inspectorScrim.SetResourceReference(Border.BackgroundProperty, "Scrim");
            _inspectorScrim.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { CloseInspector(); };
            Grid.SetColumnSpan(_inspectorScrim, 2);
            _bodyGrid.Children.Add(_inspectorScrim);

            // Inspector panel (docked right >=1080, overlay <1080)
            _inspectorPanel = BuildInspector();
            _inspectorPanel.Visibility = Visibility.Collapsed;
            Grid.SetColumn(_inspectorPanel, 1);
            _bodyGrid.Children.Add(_inspectorPanel);

            return _bodyGrid;
        }

        private UIElement BuildColumnHeaders()
        {
            Border wrap = new Border();
            wrap.SetResourceReference(Border.BackgroundProperty, "BgSurface");
            wrap.SetResourceReference(Border.BorderBrushProperty, "Separator");
            wrap.BorderThickness = new Thickness(0, 0, 0, 1);
            wrap.Padding = new Thickness(24, 0, 32, 0);

            _headerRowGrid = new Grid();
            double[] props = new double[] { 36, 12, 7, 13, 8, 12, 12 };
            string[] keys = new string[] { "name", "status", "cpu", "ram", "uptime", "policy", "actions" };
            string[] labels = new string[] { "Name", "Status", "CPU", "Memory", "Uptime", "Policy", "Actions" };
            HorizontalAlignment[] aligns = new HorizontalAlignment[]
            {
                HorizontalAlignment.Left, HorizontalAlignment.Left, HorizontalAlignment.Right,
                HorizontalAlignment.Right, HorizontalAlignment.Right, HorizontalAlignment.Left, HorizontalAlignment.Right
            };

            _headerColDefs.Clear();
            for (int i = 0; i < 7; i++)
            {
                ColumnDefinition cd = new ColumnDefinition();
                cd.Width = i == 6 ? new GridLength(174, GridUnitType.Pixel) : new GridLength(props[i], GridUnitType.Star);
                _headerColDefs.Add(cd);
                _headerRowGrid.ColumnDefinitions.Add(cd);

                string colKey = keys[i];
                Border cell = new Border();
                cell.Padding = colKey == "name" ? new Thickness(32, 0, 12, 0) : new Thickness(12, 0, 12, 0);
                cell.Background = Brushes.Transparent;
                if (colKey != "policy" && colKey != "actions") cell.Cursor = Cursors.Hand;

                TextBlock tb = new TextBlock();
                tb.Text = labels[i];
                tb.FontSize = 12;
                tb.VerticalAlignment = VerticalAlignment.Center;
                tb.HorizontalAlignment = aligns[i];
                tb.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
                _colHeaderLabels[colKey] = tb;
                cell.Child = tb;

                if (colKey != "policy" && colKey != "actions")
                {
                    cell.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
                    {
                        OnColumnHeaderSort(colKey);
                    };
                }
                Grid.SetColumn(cell, i);
                _headerRowGrid.Children.Add(cell);
            }

            wrap.Child = _headerRowGrid;
            return wrap;
        }

        private DataTemplate BuildRowTemplate()
        {
            DataTemplate tpl = new DataTemplate(typeof(ProcessRowViewModel));
            FrameworkElementFactory outer = new FrameworkElementFactory(typeof(Border));
            outer.SetValue(Border.PaddingProperty, new Thickness(24, 0, 24, 0));
            outer.SetBinding(FrameworkElement.HeightProperty, new Binding("RowHeight"));

            FrameworkElementFactory grid = new FrameworkElementFactory(typeof(Grid));
            double[] props = new double[] { 36, 12, 7, 13, 8, 12, 12 };
            for (int i = 0; i < 7; i++)
            {
                FrameworkElementFactory cd = new FrameworkElementFactory(typeof(ColumnDefinition));
                if (i == 1 && _hideStatus) cd.SetValue(ColumnDefinition.WidthProperty, new GridLength(0));
                else if (i == 4 && _hideUptime) cd.SetValue(ColumnDefinition.WidthProperty, new GridLength(0));
                else if (i == 6) cd.SetValue(ColumnDefinition.WidthProperty, new GridLength(174, GridUnitType.Pixel));
                else cd.SetValue(ColumnDefinition.WidthProperty, new GridLength(props[i], GridUnitType.Star));
                grid.AppendChild(cd);
            }

            // Col 0: Name (DockPanel so Service & count badge never clip off on long names)
            FrameworkElementFactory namePanel = new FrameworkElementFactory(typeof(DockPanel));
            namePanel.SetValue(DockPanel.LastChildFillProperty, true);
            namePanel.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            namePanel.SetValue(FrameworkElement.MarginProperty, new Thickness(12, 0, 8, 0));
            namePanel.SetBinding(FrameworkElement.ToolTipProperty, new Binding("NameTooltip"));
            namePanel.SetValue(Grid.ColumnProperty, 0);

            // Indent child rows
            FrameworkElementFactory childIndent = new FrameworkElementFactory(typeof(Border));
            childIndent.SetValue(FrameworkElement.WidthProperty, 20.0);
            childIndent.SetValue(DockPanel.DockProperty, Dock.Left);
            childIndent.SetBinding(UIElement.VisibilityProperty, new Binding("IsChild") { Converter = new BoolToVisConverter() });
            namePanel.AppendChild(childIndent);

            // Expand/collapse chevron button for groups
            FrameworkElementFactory chevBtn = new FrameworkElementFactory(typeof(Button));
            chevBtn.SetValue(FrameworkElement.WidthProperty, 20.0);
            chevBtn.SetValue(FrameworkElement.HeightProperty, 20.0);
            chevBtn.SetValue(DockPanel.DockProperty, Dock.Left);
            chevBtn.SetValue(Control.BackgroundProperty, Brushes.Transparent);
            chevBtn.SetValue(Control.BorderThicknessProperty, new Thickness(0));
            chevBtn.SetValue(Control.PaddingProperty, new Thickness(0));
            chevBtn.SetValue(Control.ForegroundProperty, new DynamicResourceExtension("TextSecondary"));
            chevBtn.SetValue(FrameworkElement.CursorProperty, Cursors.Hand);
            chevBtn.SetBinding(ContentControl.ContentProperty, new Binding("IsExpanded") { Converter = new ExpandedChevronConverter() });
            chevBtn.SetBinding(UIElement.VisibilityProperty, new Binding("ShowChevron") { Converter = new BoolToHiddenConverter() });
            chevBtn.AddHandler(Button.ClickEvent, new RoutedEventHandler(OnRowChevronClick));
            namePanel.AppendChild(chevBtn);

            FrameworkElementFactory svcTag = new FrameworkElementFactory(typeof(TextBlock));
            svcTag.SetValue(TextBlock.TextProperty, "Service");
            svcTag.SetValue(TextBlock.FontSizeProperty, 11.0);
            svcTag.SetValue(DockPanel.DockProperty, Dock.Right);
            svcTag.SetValue(FrameworkElement.MarginProperty, new Thickness(6, 0, 0, 0));
            svcTag.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            svcTag.SetValue(TextBlock.ForegroundProperty, new DynamicResourceExtension("TextTertiary"));
            svcTag.SetBinding(UIElement.VisibilityProperty, new Binding("IsService") { Converter = new BoolToVisConverter() });
            namePanel.AppendChild(svcTag);

            FrameworkElementFactory countBorder = new FrameworkElementFactory(typeof(Border));
            countBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
            countBorder.SetValue(Border.BackgroundProperty, new DynamicResourceExtension("BgRaised"));
            countBorder.SetValue(Border.PaddingProperty, new Thickness(5, 0, 5, 0));
            countBorder.SetValue(DockPanel.DockProperty, Dock.Right);
            countBorder.SetValue(FrameworkElement.MarginProperty, new Thickness(6, 0, 0, 0));
            countBorder.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            countBorder.SetBinding(UIElement.VisibilityProperty, new Binding("ShowGroupCount") { Converter = new BoolToVisConverter() });
            FrameworkElementFactory countText = new FrameworkElementFactory(typeof(TextBlock));
            countText.SetBinding(TextBlock.TextProperty, new Binding("GroupCountText"));
            countText.SetValue(TextBlock.FontSizeProperty, 11.0);
            countText.SetValue(TextBlock.ForegroundProperty, new DynamicResourceExtension("TextSecondary"));
            countBorder.AppendChild(countText);
            namePanel.AppendChild(countBorder);

            FrameworkElementFactory nameText = new FrameworkElementFactory(typeof(TextBlock));
            nameText.SetBinding(TextBlock.TextProperty, new Binding("Name"));
            nameText.SetValue(TextBlock.FontSizeProperty, 13.0);
            nameText.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            nameText.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            nameText.SetValue(TextBlock.ForegroundProperty, new DynamicResourceExtension("TextPrimary"));
            namePanel.AppendChild(nameText);
            grid.AppendChild(namePanel);

            // Col 1: Status
            FrameworkElementFactory statusText = new FrameworkElementFactory(typeof(TextBlock));
            statusText.SetBinding(TextBlock.TextProperty, new Binding("StatusText"));
            statusText.SetValue(TextBlock.FontSizeProperty, 12.0);
            statusText.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            statusText.SetValue(FrameworkElement.MarginProperty, new Thickness(12, 0, 12, 0));
            statusText.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            statusText.SetBinding(TextBlock.ForegroundProperty, new Binding("Model") { Converter = new StatusBrushConverter(_palette) });
            statusText.SetValue(Grid.ColumnProperty, 1);
            if (_hideStatus) statusText.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
            grid.AppendChild(statusText);

            // Col 2: CPU
            FrameworkElementFactory cpuText = new FrameworkElementFactory(typeof(TextBlock));
            cpuText.SetBinding(TextBlock.TextProperty, new Binding("CpuText"));
            cpuText.SetValue(TextBlock.FontSizeProperty, 13.0);
            cpuText.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            cpuText.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
            cpuText.SetValue(FrameworkElement.MarginProperty, new Thickness(12, 0, 12, 0));
            cpuText.SetValue(Typography.NumeralAlignmentProperty, FontNumeralAlignment.Tabular);
            cpuText.SetBinding(TextBlock.ForegroundProperty, new Binding("Model") { Converter = new CpuBrushConverter(_palette) });
            cpuText.SetValue(Grid.ColumnProperty, 2);
            grid.AppendChild(cpuText);

            // Col 3: Memory (aligned text baseline + 3 DIP hairline bar beneath)
            FrameworkElementFactory memStack = new FrameworkElementFactory(typeof(StackPanel));
            memStack.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            memStack.SetValue(FrameworkElement.MarginProperty, new Thickness(12, 0, 12, 0));
            memStack.SetBinding(FrameworkElement.ToolTipProperty, new Binding("MemoryTooltip"));
            memStack.SetValue(Grid.ColumnProperty, 3);

            FrameworkElementFactory memText = new FrameworkElementFactory(typeof(TextBlock));
            memText.SetBinding(TextBlock.TextProperty, new Binding("MemoryText"));
            memText.SetValue(TextBlock.FontSizeProperty, 13.0);
            memText.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
            memText.SetValue(Typography.NumeralAlignmentProperty, FontNumeralAlignment.Tabular);
            memText.SetBinding(TextBlock.ForegroundProperty, new Binding("Model") { Converter = new MemBrushConverter(_palette) });
            memStack.AppendChild(memText);

            FrameworkElementFactory memTrack = new FrameworkElementFactory(typeof(Border));
            memTrack.SetValue(FrameworkElement.HeightProperty, 3.0);
            memTrack.SetValue(Border.CornerRadiusProperty, new CornerRadius(1.5));
            memTrack.SetValue(Border.BackgroundProperty, new DynamicResourceExtension("MemTrack"));
            memTrack.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 2, 0, 0));
            memTrack.SetBinding(UIElement.VisibilityProperty, new Binding("IsRunning") { Converter = new BoolToVisConverter() });
            FrameworkElementFactory memFill = new FrameworkElementFactory(typeof(Border));
            memFill.SetValue(FrameworkElement.HeightProperty, 3.0);
            memFill.SetValue(Border.CornerRadiusProperty, new CornerRadius(1.5));
            memFill.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            memFill.SetBinding(FrameworkElement.WidthProperty, new Binding("MemBarRatio") { Converter = new RatioToWidthConverter(88.0) });
            memFill.SetBinding(Border.BackgroundProperty, new Binding("MemBarLevel") { Converter = new MemLevelBrushConverter(_palette) });
            memTrack.AppendChild(memFill);
            memStack.AppendChild(memTrack);
            grid.AppendChild(memStack);

            // Col 4: Uptime
            FrameworkElementFactory upText = new FrameworkElementFactory(typeof(TextBlock));
            upText.SetBinding(TextBlock.TextProperty, new Binding("UptimeText"));
            upText.SetValue(TextBlock.FontSizeProperty, 12.0);
            upText.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            upText.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
            upText.SetValue(FrameworkElement.MarginProperty, new Thickness(12, 0, 12, 0));
            upText.SetValue(Typography.NumeralAlignmentProperty, FontNumeralAlignment.Tabular);
            upText.SetValue(TextBlock.ForegroundProperty, new DynamicResourceExtension("TextSecondary"));
            upText.SetValue(Grid.ColumnProperty, 4);
            if (_hideUptime) upText.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
            grid.AppendChild(upText);

            // Col 5: Policy
            FrameworkElementFactory polText = new FrameworkElementFactory(typeof(TextBlock));
            polText.SetBinding(TextBlock.TextProperty, new Binding("PolicyText"));
            polText.SetBinding(FrameworkElement.ToolTipProperty, new Binding("PolicyTooltip"));
            polText.SetValue(TextBlock.FontSizeProperty, 12.0);
            polText.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            polText.SetValue(FrameworkElement.MarginProperty, new Thickness(12, 0, 12, 0));
            polText.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            polText.SetBinding(TextBlock.ForegroundProperty, new Binding("IsOverLimit") { Converter = new OverLimitBrushConverter(_palette) });
            polText.SetValue(Grid.ColumnProperty, 5);
            grid.AppendChild(polText);

            // Col 6: Actions (lock icon OR primary toggle + ... menu)
            FrameworkElementFactory actPanel = new FrameworkElementFactory(typeof(StackPanel));
            actPanel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            actPanel.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
            actPanel.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            actPanel.SetValue(FrameworkElement.MarginProperty, new Thickness(4, 0, 12, 0));
            actPanel.SetValue(Grid.ColumnProperty, 6);

            FrameworkElementFactory lockIcon = new FrameworkElementFactory(typeof(TextBlock));
            lockIcon.SetValue(TextBlock.TextProperty, "\uD83D\uDD12");
            lockIcon.SetValue(TextBlock.FontSizeProperty, 12.0);
            lockIcon.SetValue(FrameworkElement.WidthProperty, 24.0);
            lockIcon.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Center);
            lockIcon.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            lockIcon.SetValue(TextBlock.ForegroundProperty, new DynamicResourceExtension("TextTertiary"));
            lockIcon.SetValue(FrameworkElement.ToolTipProperty, "Protected system or CoreHush process");
            lockIcon.SetBinding(UIElement.VisibilityProperty, new Binding("ShowLock") { Converter = new BoolToVisConverter() });
            actPanel.AppendChild(lockIcon);

            FrameworkElementFactory actBtn = new FrameworkElementFactory(typeof(Button));
            actBtn.SetBinding(ContentControl.ContentProperty, new Binding("PrimaryActionLabel"));
            actBtn.SetBinding(FrameworkElement.ToolTipProperty, new Binding("PrimaryActionTooltip"));
            actBtn.SetBinding(UIElement.VisibilityProperty, new Binding("ShowActionButtons") { Converter = new BoolToVisConverter() });
            actBtn.SetValue(Control.FontSizeProperty, 11.5);
            actBtn.SetValue(FrameworkElement.WidthProperty, 122.0);
            actBtn.SetValue(FrameworkElement.HeightProperty, 24.0);
            actBtn.SetValue(Control.PaddingProperty, new Thickness(6, 0, 6, 0));
            actBtn.SetValue(FrameworkElement.CursorProperty, Cursors.Hand);
            actBtn.SetValue(Control.TemplateProperty, BuildRowActionButtonTemplate());
            actBtn.SetValue(Control.BackgroundProperty, new Binding("Model") { Converter = new RowActionBgConverter(_palette) });
            actBtn.SetValue(Control.BorderBrushProperty, new Binding("Model") { Converter = new RowActionBorderConverter(_palette) });
            actBtn.SetValue(Control.ForegroundProperty, new Binding("Model") { Converter = new RowActionFgConverter(_palette) });
            actBtn.AddHandler(Button.ClickEvent, new RoutedEventHandler(OnRowPrimaryActionClick));
            actPanel.AppendChild(actBtn);

            FrameworkElementFactory moreBtn = new FrameworkElementFactory(typeof(Button));
            moreBtn.SetValue(ContentControl.ContentProperty, "\u22EF");
            moreBtn.SetValue(FrameworkElement.WidthProperty, 24.0);
            moreBtn.SetValue(FrameworkElement.HeightProperty, 24.0);
            moreBtn.SetValue(FrameworkElement.MarginProperty, new Thickness(4, 0, 0, 0));
            moreBtn.SetValue(Control.PaddingProperty, new Thickness(0));
            moreBtn.SetValue(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center);
            moreBtn.SetValue(FrameworkElement.CursorProperty, Cursors.Hand);
            moreBtn.SetValue(Control.TemplateProperty, BuildRowActionButtonTemplate());
            moreBtn.SetValue(Control.BackgroundProperty, new DynamicResourceExtension("BgSurface"));
            moreBtn.SetValue(Control.BorderBrushProperty, new DynamicResourceExtension("BorderControl"));
            moreBtn.SetValue(Control.ForegroundProperty, new DynamicResourceExtension("TextSecondary"));
            moreBtn.SetValue(FrameworkElement.ToolTipProperty, "More actions");
            moreBtn.SetBinding(UIElement.VisibilityProperty, new Binding("ShowOverflowButton") { Converter = new BoolToVisConverter() });
            moreBtn.AddHandler(Button.ClickEvent, new RoutedEventHandler(OnRowMenuClick));
            actPanel.AppendChild(moreBtn);

            grid.AppendChild(actPanel);
            outer.AppendChild(grid);
            tpl.VisualTree = outer;
            return tpl;
        }

        private Border BuildInspector()
        {
            Border panel = new Border();
            panel.SetResourceReference(Border.BackgroundProperty, "BgSurface");
            panel.SetResourceReference(Border.BorderBrushProperty, "Separator");
            panel.BorderThickness = new Thickness(1, 0, 0, 0);

            Grid layout = new Grid();
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Header
            Border hdr = new Border();
            hdr.Padding = new Thickness(16, 12, 12, 12);
            hdr.SetResourceReference(Border.BorderBrushProperty, "Separator");
            hdr.BorderThickness = new Thickness(0, 0, 0, 1);
            Grid hg = new Grid();
            hg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            StackPanel titleStack = new StackPanel();
            _inspTitle = new TextBlock();
            _inspTitle.Text = "Process inspector";
            _inspTitle.FontSize = 14;
            _inspTitle.FontWeight = FontWeights.SemiBold;
            _inspTitle.TextTrimming = TextTrimming.CharacterEllipsis;
            _inspTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            _inspBadge = new TextBlock();
            _inspBadge.FontSize = 11;
            _inspBadge.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            titleStack.Children.Add(_inspTitle);
            titleStack.Children.Add(_inspBadge);
            Button closeBtn = UiControls.MakeGhostButton("\u00D7", "Close inspector", delegate(object s, RoutedEventArgs e) { CloseInspector(); });
            Grid.SetColumn(closeBtn, 1);
            hg.Children.Add(titleStack);
            hg.Children.Add(closeBtn);
            hdr.Child = hg;
            layout.Children.Add(hdr);

            ScrollViewer sv = new ScrollViewer();
            sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            sv.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            StackPanel body = new StackPanel();
            body.Margin = new Thickness(16, 12, 16, 16);

            // Metric grid (2 columns)
            Grid metrics = new Grid();
            metrics.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            metrics.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int r = 0; r < 4; r++) metrics.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            AddSpecCell(metrics, 0, 0, "PID", out _inspPid);
            AddSpecCell(metrics, 0, 1, "Priority", out _inspPrio);
            AddSpecCell(metrics, 1, 0, "Private memory", out _inspRam);
            AddSpecCell(metrics, 1, 1, "Working set", out _inspWs);
            AddSpecCell(metrics, 2, 0, "CPU & time", out _inspCpu);
            AddSpecCell(metrics, 2, 1, "Uptime", out _inspUptime);
            AddSpecCell(metrics, 3, 0, "Private bytes", out _inspPrivBytes);
            if (metrics.Children.Count > 0) Grid.SetColumnSpan(metrics.Children[metrics.Children.Count - 1], 2);
            body.Children.Add(metrics);

            _inspUsageText = new TextBlock();
            _inspUsageText.FontSize = 11;
            _inspUsageText.TextWrapping = TextWrapping.Wrap;
            _inspUsageText.Margin = new Thickness(0, 6, 0, 0);
            _inspUsageText.Visibility = Visibility.Collapsed;
            _inspUsageText.SetResourceReference(TextBlock.ForegroundProperty, "TextTertiary");
            body.Children.Add(_inspUsageText);

            // Conditional EcoQoS status box
            _inspEcoBox = new Border();
            _inspEcoBox.Visibility = Visibility.Collapsed;
            _inspEcoBox.CornerRadius = new CornerRadius(6);
            _inspEcoBox.Padding = new Thickness(10, 8, 10, 8);
            _inspEcoBox.Margin = new Thickness(0, 8, 0, 0);
            _inspEcoBox.SetResourceReference(Border.BackgroundProperty, "WarningFill");
            _inspEcoText = new TextBlock();
            _inspEcoText.FontSize = 12;
            _inspEcoText.TextWrapping = TextWrapping.Wrap;
            _inspEcoText.SetResourceReference(TextBlock.ForegroundProperty, "WarningText");
            _inspEcoBox.Child = _inspEcoText;
            body.Children.Add(_inspEcoBox);

            // Conditional Windows Service box
            _inspSvcBox = new Border();
            _inspSvcBox.Visibility = Visibility.Collapsed;
            _inspSvcBox.CornerRadius = new CornerRadius(6);
            _inspSvcBox.Padding = new Thickness(10, 8, 10, 8);
            _inspSvcBox.Margin = new Thickness(0, 8, 0, 0);
            _inspSvcBox.SetResourceReference(Border.BackgroundProperty, "BgRaised");
            _inspSvcText = new TextBlock();
            _inspSvcText.FontSize = 12;
            _inspSvcText.TextWrapping = TextWrapping.Wrap;
            _inspSvcText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            _inspSvcBox.Child = _inspSvcText;
            body.Children.Add(_inspSvcBox);

            // Divider
            Border sep1 = new Border();
            sep1.Height = 1;
            sep1.Margin = new Thickness(0, 12, 0, 12);
            sep1.SetResourceReference(Border.BackgroundProperty, "Separator");
            body.Children.Add(sep1);

            // 3 Toggle switch cards
            _swEffCard = UiControls.BuildSwitchCard("Efficiency mode", "Lower priority and power throttling", "Toggle Efficiency mode", out _swEffTrack, out _swEffKnob, delegate()
            {
                ToggleInspectorPolicy("efficiency");
            });
            _swAutoKillCard = UiControls.BuildSwitchCard("Auto-kill on close", "End background workers when window closes", "Toggle Auto-kill on close", out _swAutoKillTrack, out _swAutoKillKnob, delegate()
            {
                ToggleInspectorPolicy("auto_kill_on_close");
            });
            _swBanCard = UiControls.BuildSwitchCard("Quarantine", "End process if started without a window", "Toggle Quarantine", out _swBanTrack, out _swBanKnob, delegate()
            {
                ToggleInspectorPolicy("ban_from_background");
            });
            body.Children.Add(_swEffCard);
            body.Children.Add(_swAutoKillCard);
            body.Children.Add(_swBanCard);

            // RAM Limit card
            Border ramCard = new Border();
            ramCard.CornerRadius = new CornerRadius(6);
            ramCard.BorderThickness = new Thickness(1);
            ramCard.Padding = new Thickness(12, 10, 12, 10);
            ramCard.SetResourceReference(Border.BackgroundProperty, "BgSurface");
            ramCard.SetResourceReference(Border.BorderBrushProperty, "Separator");
            StackPanel rStack = new StackPanel();
            TextBlock rTitle = new TextBlock();
            rTitle.Text = "RAM limit";
            rTitle.FontSize = 13;
            rTitle.FontWeight = FontWeights.SemiBold;
            rTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            _inspRamHint = new TextBlock();
            _inspRamHint.FontSize = 12;
            _inspRamHint.TextWrapping = TextWrapping.Wrap;
            _inspRamHint.Margin = new Thickness(0, 2, 0, 8);
            _inspRamHint.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");

            StackPanel ramRow = new StackPanel();
            ramRow.Orientation = Orientation.Horizontal;
            _inspRamInput = MakeTextBox("e.g. 2048", "RAM limit value");
            _inspRamInput.Width = 84;
            _inspRamInput.Margin = new Thickness(0, 0, 6, 0);
            _inspRamInput.TextChanged += delegate(object s, TextChangedEventArgs e)
            {
                if (_inspRamInput.IsKeyboardFocused) _inspRamDirty = true;
            };
            _inspRamInput.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { e.Handled = true; SaveInspectorRamLimit(false); }
            };
            _inspRamUnit = MakeComboBox(new string[] { "MB", "GB" }, "RAM limit unit");
            _inspRamUnit.Width = 60;
            _inspRamUnit.SelectedIndex = 0;
            _inspRamUnit.Margin = new Thickness(0, 0, 6, 0);
            _inspRamUnit.SelectionChanged += delegate(object s, SelectionChangedEventArgs e)
            {
                if (_inspRamUnit.IsKeyboardFocusWithin || _inspRamUnit.IsDropDownOpen) _inspRamDirty = true;
            };
            Button setRamBtn = UiControls.MakeButton("Set", "Set RAM limit", false, false, delegate(object s, RoutedEventArgs e) { SaveInspectorRamLimit(false); });
            setRamBtn.Margin = new Thickness(0, 0, 6, 0);
            Button clrRamBtn = UiControls.MakeButton("Clear", "Clear RAM limit", false, false, delegate(object s, RoutedEventArgs e) { SaveInspectorRamLimit(true); });
            ramRow.Children.Add(_inspRamInput);
            ramRow.Children.Add(_inspRamUnit);
            ramRow.Children.Add(setRamBtn);
            ramRow.Children.Add(clrRamBtn);

            _inspRamEnforce = new CheckBox();
            TextBlock enforceLbl = new TextBlock();
            enforceLbl.Text = "Trim background working set when over limit (never kills)";
            enforceLbl.TextWrapping = TextWrapping.Wrap;
            _inspRamEnforce.Content = enforceLbl;
            _inspRamEnforce.FontSize = 12;
            _inspRamEnforce.Margin = new Thickness(0, 8, 0, 0);
            _inspRamEnforce.SetResourceReference(Control.ForegroundProperty, "TextSecondary");
            _inspRamEnforce.Click += delegate(object s, RoutedEventArgs e) { _inspRamDirty = true; };

            rStack.Children.Add(rTitle);
            rStack.Children.Add(_inspRamHint);
            rStack.Children.Add(ramRow);
            rStack.Children.Add(_inspRamEnforce);
            ramCard.Child = rStack;
            body.Children.Add(ramCard);

            // Danger actions
            Border sep2 = new Border();
            sep2.Height = 1;
            sep2.Margin = new Thickness(0, 12, 0, 12);
            sep2.SetResourceReference(Border.BackgroundProperty, "Separator");
            body.Children.Add(sep2);

            _inspEndTaskBtn = UiControls.MakeButton("End task", "End task", false, true, delegate(object s, RoutedEventArgs e)
            {
                if (_inspectedItem != null) OpenConfirmKill(_inspectedItem.Pid, _inspectedItem.Name, false);
            });
            _inspEndTaskBtn.Margin = new Thickness(0, 0, 0, 8);
            _inspEndTreeBtn = UiControls.MakeButton("End process tree", "End process tree", false, true, delegate(object s, RoutedEventArgs e)
            {
                if (_inspectedItem != null) OpenConfirmKill(_inspectedItem.Pid, _inspectedItem.Name, true);
            });
            body.Children.Add(_inspEndTaskBtn);
            body.Children.Add(_inspEndTreeBtn);

            sv.Content = body;
            Grid.SetRow(sv, 1);
            layout.Children.Add(sv);
            panel.Child = layout;
            return panel;
        }

        private void AddSpecCell(Grid g, int row, int col, string label, out TextBlock valueBlock)
        {
            Border b = new Border();
            b.CornerRadius = new CornerRadius(6);
            b.Padding = new Thickness(10, 6, 10, 6);
            b.Margin = new Thickness(col == 0 ? 0 : 4, 0, col == 0 ? 4 : 0, 8);
            b.SetResourceReference(Border.BackgroundProperty, "BgRaised");
            StackPanel sp = new StackPanel();
            TextBlock l = new TextBlock();
            l.Text = label;
            l.FontSize = 11;
            l.SetResourceReference(TextBlock.ForegroundProperty, "TextTertiary");
            valueBlock = new TextBlock();
            valueBlock.Text = Formatting.EmptyMarker;
            valueBlock.FontSize = 13;
            Typography.SetNumeralAlignment(valueBlock, FontNumeralAlignment.Tabular);
            valueBlock.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            sp.Children.Add(l);
            sp.Children.Add(valueBlock);
            b.Child = sp;
            Grid.SetRow(b, row);
            Grid.SetColumn(b, col);
            g.Children.Add(b);
        }

        private UIElement BuildFooter()
        {
            Border ft = new Border();
            ft.Height = 28;
            ft.Padding = new Thickness(24, 0, 24, 0);
            ft.SetResourceReference(Border.BackgroundProperty, "BgSurface");
            ft.SetResourceReference(Border.BorderBrushProperty, "Separator");
            ft.BorderThickness = new Thickness(0, 1, 0, 0);

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel left = new StackPanel();
            left.Orientation = Orientation.Horizontal;
            left.VerticalAlignment = VerticalAlignment.Center;
            FrameworkElement footCheck = UiControls.BuildIconPath("M2,7 L6,11 L13,3", 12, "Accent", 1.7);
            footCheck.Margin = new Thickness(0, 0, 6, 0);
            footCheck.VerticalAlignment = VerticalAlignment.Center;
            left.Children.Add(footCheck);
            _footerUpdateText = new TextBlock();
            _footerUpdateText.Text = "Checking for updates\u2026";
            _footerUpdateText.FontSize = 12;
            _footerUpdateText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            _footerDaemonNote = new TextBlock();
            _footerDaemonNote.FontSize = 12;
            _footerDaemonNote.Margin = new Thickness(12, 0, 0, 0);
            _footerDaemonNote.SetResourceReference(TextBlock.ForegroundProperty, "Warning");
            left.Children.Add(_footerUpdateText);
            left.Children.Add(_footerDaemonNote);

            StackPanel right = new StackPanel();
            right.Orientation = Orientation.Horizontal;
            right.VerticalAlignment = VerticalAlignment.Center;

            _footerStartupChk = new CheckBox();
            _footerStartupChk.Content = "Start watcher with Windows";
            _footerStartupChk.FontSize = 11.5;
            _footerStartupChk.Margin = new Thickness(0, 0, 12, 0);
            _footerStartupChk.VerticalAlignment = VerticalAlignment.Center;
            _footerStartupChk.SetResourceReference(CheckBox.ForegroundProperty, "TextSecondary");
            ToolTipService.SetToolTip(_footerStartupChk, "Run AutoEfficiencyWatcher.exe --no-dashboard automatically when you sign in to Windows");
            _suppressStartupEvent = true;
            _footerStartupChk.IsChecked = WatcherClient.IsStartupEnabled();
            _suppressStartupEvent = false;
            _footerStartupChk.Checked += delegate(object s, RoutedEventArgs e) { OnToggleStartup(true); };
            _footerStartupChk.Unchecked += delegate(object s, RoutedEventArgs e) { OnToggleStartup(false); };
            right.Children.Add(_footerStartupChk);

            Button quitAllBtn = UiControls.MakeButton("Quit all", "Close CoreHush and stop AutoEfficiencyWatcher.exe", false, false, OnQuitAllClick);
            quitAllBtn.FontSize = 11.5;
            quitAllBtn.MinHeight = 22;
            quitAllBtn.Padding = new Thickness(9, 1, 9, 1);
            quitAllBtn.Margin = new Thickness(0, 0, 12, 0);
            quitAllBtn.VerticalAlignment = VerticalAlignment.Center;
            right.Children.Add(quitAllBtn);

            _footerUpdatedAt = new TextBlock();
            _footerUpdatedAt.Text = "Starting\u2026";
            _footerUpdatedAt.FontSize = 12;
            _footerUpdatedAt.Margin = new Thickness(0, 0, 12, 0);
            Typography.SetNumeralAlignment(_footerUpdatedAt, FontNumeralAlignment.Tabular);
            _footerUpdatedAt.SetResourceReference(TextBlock.ForegroundProperty, "TextTertiary");
            _footerProcCount = new TextBlock();
            _footerProcCount.Text = "0 procs";
            _footerProcCount.FontSize = 12;
            Typography.SetNumeralAlignment(_footerProcCount, FontNumeralAlignment.Tabular);
            _footerProcCount.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            right.Children.Add(_footerUpdatedAt);
            right.Children.Add(_footerProcCount);

            Grid.SetColumn(right, 1);
            g.Children.Add(left);
            g.Children.Add(right);
            ft.Child = g;
            return ft;
        }

        private Border BuildModalOverlay()
        {
            Border overlay = new Border();
            overlay.Visibility = Visibility.Collapsed;
            overlay.SetResourceReference(Border.BackgroundProperty, "Scrim");
            overlay.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.Source == overlay) CloseModal();
            };

            _modalCardHost = new Border();
            _modalCardHost.HorizontalAlignment = HorizontalAlignment.Center;
            _modalCardHost.VerticalAlignment = VerticalAlignment.Center;
            _modalCardHost.CornerRadius = new CornerRadius(12);
            _modalCardHost.BorderThickness = new Thickness(1);
            _modalCardHost.Width = 420;
            _modalCardHost.Padding = new Thickness(20);
            _modalCardHost.SetResourceReference(Border.BackgroundProperty, "BgRaised");
            _modalCardHost.SetResourceReference(Border.BorderBrushProperty, "BorderControl");
            KeyboardNavigation.SetTabNavigation(_modalCardHost, KeyboardNavigationMode.Cycle);
            KeyboardNavigation.SetControlTabNavigation(_modalCardHost, KeyboardNavigationMode.Cycle);
            KeyboardNavigation.SetDirectionalNavigation(_modalCardHost, KeyboardNavigationMode.Cycle);
            overlay.Child = _modalCardHost;
            return overlay;
        }

        private Border BuildToast()
        {
            Border b = new Border();
            b.Visibility = Visibility.Collapsed;
            b.HorizontalAlignment = HorizontalAlignment.Right;
            b.VerticalAlignment = VerticalAlignment.Bottom;
            b.Margin = new Thickness(0, 0, 24, 40);
            b.CornerRadius = new CornerRadius(10);
            b.BorderThickness = new Thickness(1);
            b.Padding = new Thickness(14, 10, 14, 10);
            b.SetResourceReference(Border.BackgroundProperty, "BgRaised");
            b.SetResourceReference(Border.BorderBrushProperty, "BorderControl");

            StackPanel sp = new StackPanel();
            sp.Orientation = Orientation.Horizontal;
            sp.VerticalAlignment = VerticalAlignment.Center;
            _toastText = new TextBlock();
            _toastText.FontSize = 12;
            _toastText.MaxWidth = 360;
            _toastText.TextWrapping = TextWrapping.Wrap;
            _toastText.VerticalAlignment = VerticalAlignment.Center;
            _toastText.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");

            _toastUndoBtn = UiControls.MakeButton("Undo", "Undo rule change", false, false, delegate(object s, RoutedEventArgs e)
            {
                if (_lastUndoSnapshot != null)
                {
                    RuleSet snap = _lastUndoSnapshot;
                    _lastUndoSnapshot = null;
                    _toastBorder.Visibility = Visibility.Collapsed;
                    ThreadPool.QueueUserWorkItem(delegate(object state)
                    {
                        List<ProcessEntry> live = _latestSnapshot != null ? _latestSnapshot.Processes : null;
                        ActionResult ar = _enforcer.RestoreRules(snap, live);
                        Dispatcher.BeginInvoke(new Action(delegate()
                        {
                            _currentRules = _rulesStore.Load();
                            ShowToast(ar.Message, null, null, null);
                            _wakeSampler.Set();
                            RebuildView(true);
                        }));
                    });
                }
            });
            _toastUndoBtn.Visibility = Visibility.Collapsed;
            _toastUndoBtn.Margin = new Thickness(12, 0, 0, 0);

            _toastActionBtn = UiControls.MakeButton("Action", "Toast action", true, false, delegate(object s, RoutedEventArgs e)
            {
                Action act = _toastCustomAction;
                _toastCustomAction = null;
                _toastBorder.Visibility = Visibility.Collapsed;
                if (act != null) act();
            });
            _toastActionBtn.Visibility = Visibility.Collapsed;
            _toastActionBtn.Margin = new Thickness(12, 0, 0, 0);

            sp.Children.Add(_toastText);
            sp.Children.Add(_toastUndoBtn);
            sp.Children.Add(_toastActionBtn);
            b.Child = sp;
            return b;
        }

        private void ShowToast(string message, RuleSet undoSnapshot, string actionLabel, Action customAction)
        {
            _toastText.Text = message ?? "";
            _lastUndoSnapshot = undoSnapshot;
            _toastUndoBtn.Visibility = undoSnapshot != null ? Visibility.Visible : Visibility.Collapsed;
            _toastCustomAction = customAction;
            if (!string.IsNullOrEmpty(actionLabel) && customAction != null)
            {
                _toastActionBtn.Content = actionLabel;
                _toastActionBtn.Visibility = Visibility.Visible;
            }
            else
            {
                _toastActionBtn.Visibility = Visibility.Collapsed;
            }
            _toastBorder.Visibility = Visibility.Visible;
            _toastTimer.Stop();
            _toastTimer.Start();
        }

        public void ShowGlobalError(string message, string details)
        {
            _lastGlobalErrorDetails = details ?? message ?? "";
            if (_globalErrorText != null) _globalErrorText.Text = "Unexpected error: " + (message ?? "Unknown");
            if (_globalErrorBanner != null) _globalErrorBanner.Visibility = Visibility.Visible;
        }

        private void StartSamplerThread()
        {
            _sampler.TriggerServicesRefreshIfDue(true);
            _samplerThread = new Thread(SamplerLoop);
            _samplerThread.IsBackground = true;
            _samplerThread.Name = "CoreHushSampler";
            _samplerThread.Start();
        }

        private void SamplerLoop()
        {
            bool firstPass = true;
            DateTime lastObserveUtc = DateTime.UtcNow;
            while (!_isClosing)
            {
                try
                {
                    if (_isMinimized)
                    {
                        // Keep lightweight backend usage learning alive while minimized (no UI dispatch/probes).
                        RuleSet minRules = _rulesStore.Load();
                        Snapshot minSnap = _sampler.TakeSnapshot(minRules, _ecoCache, WatcherClient.IsDaemonRunning());
                        DateTime minNow = DateTime.UtcNow;
                        double minDt = (minNow - lastObserveUtc).TotalSeconds;
                        lastObserveUtc = minNow;
                        _usageLearner.Observe(minSnap, Win32Native.GetForegroundPid(), minDt);
                        _usageLearner.SaveIfDue(false);
                        _wakeSampler.WaitOne(3000);
                        continue;
                    }

                    bool elevated = WatcherClient.IsElevated();
                    bool daemon = WatcherClient.IsDaemonRunning();
                    RuleSet rules = _rulesStore.Load();

                    Snapshot snap = _sampler.TakeSnapshot(rules, _ecoCache, daemon);
                    // First pass probes all processes so chip counts are accurate quickly; subsequent passes budget handles.
                    int probed = _ecoCache.ProbeDue(snap.Processes, firstPass ? 0 : 48);
                    if (firstPass && probed > 0)
                    {
                        snap = _sampler.TakeSnapshot(rules, _ecoCache, daemon);
                    }
                    firstPass = false;

                    // Backend usage learning (pure C# streaming math, <1 MB RAM, never touches UI thread)
                    DateTime nowUtc = DateTime.UtcNow;
                    double dtSec = (nowUtc - lastObserveUtc).TotalSeconds;
                    lastObserveUtc = nowUtc;
                    _usageLearner.Observe(snap, Win32Native.GetForegroundPid(), dtSec);
                    _usageLearner.SaveIfDue(false);

                    _consecutiveFailures = 0;

                    lock (_snapLock)
                    {
                        _pendingSnapshot = snap;
                    }

                    if (Interlocked.CompareExchange(ref _uiDispatchQueued, 1, 0) == 0)
                    {
                        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate()
                        {
                            Interlocked.Exchange(ref _uiDispatchQueued, 0);
                            if (_isClosing) return;

                            Snapshot nextSnap;
                            lock (_snapLock)
                            {
                                nextSnap = _pendingSnapshot;
                                _pendingSnapshot = null;
                            }
                            if (nextSnap == null) return;

                            _isElevated = elevated;
                            _daemonRunning = daemon;
                            _currentRules = rules;
                            _latestSnapshot = nextSnap;
                            ExpirePendingEcoTargets();
                            UpdateBannerVisibility();
                            UpdatePrivilegePill();
                            UpdateSystemCardsVisuals();
                            RebuildView(false);
                        }));
                    }

                    int waitMs = snap.SampleDurationMs > 250.0 ? 2500 : 2000;
                    _wakeSampler.WaitOne(waitMs);
                }
                catch (Exception ex)
                {
                    _consecutiveFailures++;
                    Program.LogError("Sampler error: " + ex.Message);
                    Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(UpdateBannerVisibility));
                    _wakeSampler.WaitOne(2000);
                }
            }
        }

        private void ExpirePendingEcoTargets()
        {
            if (_pendingEcoTargets.Count == 0) return;
            DateTime now = DateTime.UtcNow;
            List<string> done = new List<string>();
            foreach (KeyValuePair<string, DateTime> kvp in _pendingEcoStartedUtc)
            {
                if ((now - kvp.Value).TotalSeconds >= 3.0) done.Add(kvp.Key);
            }
            for (int i = 0; i < done.Count; i++)
            {
                _pendingEcoTargets.Remove(done[i]);
                _pendingEcoStartedUtc.Remove(done[i]);
            }
        }

        private void RebuildView(bool userInitiated)
        {
            if (_latestSnapshot == null) return;
            double totalBytes = _latestSnapshot.System != null ? _latestSnapshot.System.TotalBytes : 0.0;

            ViewResult vr = ProcessViewPipeline.Build(
                _latestSnapshot.Processes,
                _currentRules,
                totalBytes,
                _activeScope,
                _activeSortKey,
                _searchQuery,
                _expandedGroups,
                _pendingEcoTargets,
                _currentPid);

            // Update filter chip counters
            _filterCounters[FilterScope.All].Text = vr.Counts.All.ToString();
            _filterCounters[FilterScope.Efficiency].Text = vr.Counts.Efficiency.ToString();
            _filterCounters[FilterScope.Normal].Text = vr.Counts.Normal.ToString();
            _filterCounters[FilterScope.Services].Text = vr.Counts.Services.ToString();
            _filterCounters[FilterScope.AutoKill].Text = vr.Counts.AutoKillRules.ToString();
            _filterCounters[FilterScope.Banned].Text = vr.Counts.BannedRules.ToString();

            bool freeze = _pointerOverList || _contextMenuOpen;
            List<ProcessRowItem> ordered = _orderState.ApplyStableOrder(vr.Rows, userInitiated, freeze);
            double rowHeight = _prefs.CompactMode ? 30.0 : 38.0;
            long nowMs = _latestSnapshot.TimestampMs;

            // Keyed in-place reconciliation (never clears the collection!)
            _isRebuildingView = true;
            try
            {
                HashSet<string> activeKeys = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < ordered.Count; i++)
                {
                    ProcessRowItem item = ordered[i];
                    activeKeys.Add(item.RowKey);

                    ProcessRowViewModel vm;
                    if (!_rowsByKey.TryGetValue(item.RowKey, out vm))
                    {
                        vm = new ProcessRowViewModel();
                        vm.UpdateFrom(item, nowMs, rowHeight, _hideStatus, _activeScope);
                        _rowsByKey[item.RowKey] = vm;
                        if (i < _rows.Count) _rows.Insert(i, vm);
                        else _rows.Add(vm);
                    }
                    else
                    {
                        vm.UpdateFrom(item, nowMs, rowHeight, _hideStatus, _activeScope);
                        int curIdx = _rows.IndexOf(vm);
                        if (curIdx >= 0 && curIdx != i && i < _rows.Count)
                        {
                            _rows.Move(curIdx, i);
                        }
                    }
                }

                for (int i = _rows.Count - 1; i >= 0; i--)
                {
                    if (!activeKeys.Contains(_rows[i].RowKey))
                    {
                        _rowsByKey.Remove(_rows[i].RowKey);
                        _rows.RemoveAt(i);
                    }
                }

                _emptyStateText.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                _emptyStateText.Text = _rows.Count == 0 ? "No matching processes found." : "";

                // Restore selection highlight (close inspector if the inspected row vanished)
                if (!string.IsNullOrEmpty(_selectedRowKey))
                {
                    ProcessRowViewModel selVm;
                    if (_rowsByKey.TryGetValue(_selectedRowKey, out selVm))
                    {
                        if (_listView.SelectedItem != selVm) _listView.SelectedItem = selVm;
                        if (_inspectedItem != null && _inspectorPanel.Visibility == Visibility.Visible)
                        {
                            PopulateInspector(selVm.Model, true);
                        }
                    }
                    else if (_inspectorPanel.Visibility == Visibility.Visible)
                    {
                        CloseInspector();
                    }
                    else
                    {
                        _selectedRowKey = null;
                    }
                }
            }
            finally
            {
                _isRebuildingView = false;
            }

            DateTime dt = DateTime.Now;
            _footerUpdatedAt.Text = "Updated " + dt.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            _footerProcCount.Text = vr.Counts.TotalRunning.ToString() + " procs";
        }

        private void UpdateSystemCardsVisuals()
        {
            if (_latestSnapshot == null || _latestSnapshot.System == null) return;
            SystemStats st = _latestSnapshot.System;
            _cpuCardVal.Text = st.HasCpuDelta ? (st.CpuPercent.ToString("0.0", CultureInfo.InvariantCulture) + "%") : Formatting.EmptyMarker;
            UiControls.RenderSparkline(_cpuSparkline, _sampler.GetCpuHistorySnapshot(), _palette);

            _memCardVal.Text = st.UsedGb.ToString("0.0", CultureInfo.InvariantCulture) + " / " + st.TotalGb.ToString("0.0", CultureInfo.InvariantCulture) + " GB";
            _memCardPct.Text = st.PercentUsed.ToString() + "%";
            _memCardBarFill.Width = Math.Max(0, Math.Min(176.0, 176.0 * (st.PercentUsed / 100.0)));
            string memKey = st.PercentUsed >= 92 ? "MemCritical" : (st.PercentUsed >= 80 ? "MemHigh" : "MemNormal");
            _memCardBarFill.SetResourceReference(Border.BackgroundProperty, memKey);
        }

        private void UpdatePrivilegePill()
        {
            if (_isElevated)
            {
                _privDot.SetResourceReference(Shape.FillProperty, _daemonRunning ? "Accent" : "Warning");
                _privText.Text = _daemonRunning ? "Administrator" : "Admin (watcher off)";
                _footerDaemonNote.Text = _daemonRunning ? "" : "Background rules aren\u2019t running";
            }
            else
            {
                _privDot.SetResourceReference(Shape.FillProperty, _daemonRunning ? "Warning" : "Danger");
                _privText.Text = _daemonRunning ? "Standard user" : "Watcher offline";
                _footerDaemonNote.Text = _daemonRunning ? "" : "Background rules aren\u2019t running (relaunch as Administrator)";
            }
        }

        private void UpdateBannerVisibility()
        {
            _elevBanner.Visibility = (!_isElevated && !_elevBannerDismissed) ? Visibility.Visible : Visibility.Collapsed;
            if (_rulesStore.IsReadOnly)
            {
                _corruptBannerText.Text = "rules.json is unreadable (" + (_rulesStore.CorruptFilePath ?? "unknown path") + "). Rules are read-only and won\u2019t be overwritten.";
                _corruptBanner.Visibility = Visibility.Visible;
            }
            else
            {
                _corruptBanner.Visibility = Visibility.Collapsed;
            }
            _telemetryBanner.Visibility = _consecutiveFailures >= 3 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void UpdateBreakpoints()
        {
            double w = this.ActualWidth > 0 ? this.ActualWidth : this.Width;
            bool nextHideUptime = w < 1240;
            bool nextHideStatus = w < 1080;
            bool nextOverlay = w < 1080;

            bool colsChanged = (nextHideUptime != _hideUptime) || (nextHideStatus != _hideStatus);
            _hideUptime = nextHideUptime;
            _hideStatus = nextHideStatus;
            _overlayInspector = nextOverlay;

            if (_headerColDefs.Count == 7)
            {
                _headerColDefs[1].Width = _hideStatus ? new GridLength(0) : new GridLength(12, GridUnitType.Star);
                _headerColDefs[4].Width = _hideUptime ? new GridLength(0) : new GridLength(8, GridUnitType.Star);
            }
            if (colsChanged)
            {
                _listView.ItemTemplate = BuildRowTemplate();
                RebuildView(true);
            }
            ApplyInspectorLayout();
        }

        private void RefreshColumnTemplateWidths()
        {
            // Grid star columns resize automatically with ListView viewport.
        }

        private void ApplyInspectorLayout()
        {
            bool open = _inspectorPanel.Visibility == Visibility.Visible;
            if (!open)
            {
                _inspectorCol.Width = new GridLength(0);
                _inspectorScrim.Visibility = Visibility.Collapsed;
                if (_toastBorder != null) _toastBorder.Margin = new Thickness(0, 0, 24, 40);
                return;
            }

            if (_overlayInspector)
            {
                _inspectorCol.Width = new GridLength(0);
                Grid.SetColumn(_inspectorPanel, 0);
                Grid.SetColumnSpan(_inspectorPanel, 2);
                _inspectorPanel.HorizontalAlignment = HorizontalAlignment.Right;
                _inspectorPanel.Width = 340;
                _inspectorScrim.Visibility = Visibility.Visible;
                if (_toastBorder != null) _toastBorder.Margin = new Thickness(0, 0, 356, 40);
            }
            else
            {
                double targetW = this.ActualWidth >= 1240 ? 340 : 320;
                _inspectorScrim.Visibility = Visibility.Collapsed;
                Grid.SetColumn(_inspectorPanel, 1);
                Grid.SetColumnSpan(_inspectorPanel, 1);
                _inspectorPanel.HorizontalAlignment = HorizontalAlignment.Stretch;
                _inspectorPanel.Width = double.NaN;
                _inspectorCol.Width = new GridLength(targetW);
                if (_toastBorder != null) _toastBorder.Margin = new Thickness(0, 0, targetW + 24, 40);
            }
        }

        private void OnWindowStateChanged(object sender, EventArgs e)
        {
            _isMinimized = (this.WindowState == WindowState.Minimized);
            if (!_isMinimized)
            {
                _wakeSampler.Set();
            }
        }

        private void OnListSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isRebuildingView) return;
            ProcessRowViewModel vm = _listView.SelectedItem as ProcessRowViewModel;
            if (vm != null && vm.Model != null)
            {
                _selectedRowKey = vm.RowKey;
                if (vm.Model.IsRunning)
                {
                    OpenInspector(vm.Model);
                }
            }
        }

        private void OnRowChevronClick(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            FrameworkElement fe = sender as FrameworkElement;
            ProcessRowViewModel vm = fe != null ? fe.DataContext as ProcessRowViewModel : null;
            if (vm == null || string.IsNullOrEmpty(vm.Model.GroupKey)) return;
            if (_expandedGroups.Contains(vm.Model.GroupKey)) _expandedGroups.Remove(vm.Model.GroupKey);
            else _expandedGroups.Add(vm.Model.GroupKey);
            _orderState.ResetHysteresis();
            RebuildView(true);
        }

        private void OnRowPrimaryActionClick(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            FrameworkElement fe = sender as FrameworkElement;
            ProcessRowViewModel vm = fe != null ? fe.DataContext as ProcessRowViewModel : null;
            if (vm == null || vm.Model == null) return;
            ProcessRowItem item = vm.Model;
            if (!item.IsRunning)
            {
                bool removeBan = _activeScope == FilterScope.Banned
                    ? true
                    : (_activeScope == FilterScope.AutoKill ? false : item.IsBannedFromBackground);
                string mode = removeBan ? "ban_from_background" : "auto_kill_on_close";
                ExecuteRuleToggle(item.RuleTarget, mode, false);
                return;
            }
            bool enable = !string.Equals(item.PermanentMode, "efficiency", StringComparison.Ordinal);
            ExecuteRuleToggle(item.RuleTarget, "efficiency", enable);
        }

        private void OnRowRightClick(object sender, MouseButtonEventArgs e)
        {
            ListViewItem lvi = sender as ListViewItem;
            ProcessRowViewModel vm = lvi != null ? lvi.DataContext as ProcessRowViewModel : null;
            if (vm == null || vm.Model == null) return;
            e.Handled = true;
            _listView.SelectedItem = vm;
            ShowRowContextMenu(vm.Model, lvi, System.Windows.Controls.Primitives.PlacementMode.MousePoint);
        }

        private void OnRowMenuClick(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            FrameworkElement fe = sender as FrameworkElement;
            ProcessRowViewModel vm = fe != null ? fe.DataContext as ProcessRowViewModel : null;
            if (vm == null || vm.Model == null) return;
            ShowRowContextMenu(vm.Model, fe, System.Windows.Controls.Primitives.PlacementMode.Bottom);
        }

        private void ShowRowContextMenu(ProcessRowItem item, FrameworkElement target, System.Windows.Controls.Primitives.PlacementMode placement)
        {
            ContextMenu menu = new ContextMenu();
            menu.SetResourceReference(Control.BackgroundProperty, "BgRaised");
            menu.SetResourceReference(Control.BorderBrushProperty, "BorderControl");
            menu.SetResourceReference(Control.ForegroundProperty, "TextPrimary");
            menu.Opened += delegate(object s2, RoutedEventArgs e2) { _contextMenuOpen = true; };
            menu.Closed += delegate(object s2, RoutedEventArgs e2) { _contextMenuOpen = false; };

            menu.Items.Add(MakeMenuItem("Inspect details", true, delegate() { OpenInspector(item); }));
            menu.Items.Add(MakeMenuItem(item.RamLimitMb > 0 ? ("RAM limit (" + Formatting.FormatLimitValue(item.RamLimitMb) + ")") : "Set RAM limit", true, delegate()
            {
                OpenInspector(item);
                _inspRamInput.Focus();
                _inspRamInput.SelectAll();
            }));

            if (!item.IsService)
            {
                bool prot = item.IsProtected || item.IsSelf;
                bool canQuarantine = !prot && (!ProtectedApps.IsQuarantineBlockedBrowser(item.RuleTarget) || item.IsBannedFromBackground);
                menu.Items.Add(MakeToggleMenuItem("Auto-kill on close", item.IsAutoKillOnClose, !prot, delegate()
                {
                    ExecuteRuleToggle(item.RuleTarget, "auto_kill_on_close", !item.IsAutoKillOnClose);
                }));
                menu.Items.Add(MakeToggleMenuItem("Quarantine", item.IsBannedFromBackground, canQuarantine, delegate()
                {
                    ExecuteRuleToggle(item.RuleTarget, "ban_from_background", !item.IsBannedFromBackground);
                }));
            }

            Separator menuSep = new Separator();
            menuSep.Style = (Style)this.Resources[MenuItem.SeparatorStyleKey];
            menu.Items.Add(menuSep);
            bool canKill = !item.IsProtected && !item.IsSelf;
            menu.Items.Add(MakeDangerMenuItem("End task", canKill, delegate() { OpenConfirmKill(item.Pid, item.Name, false); }));
            if (item.IsGroup && item.GroupCount > 1)
            {
                menu.Items.Add(MakeDangerMenuItem("End process tree (" + item.GroupCount.ToString() + ")", canKill, delegate()
                {
                    OpenConfirmKill(item.Pid, item.Name, true);
                }));
            }

            menu.Placement = placement;
            menu.PlacementTarget = target;
            if (placement == System.Windows.Controls.Primitives.PlacementMode.Bottom)
            {
                menu.VerticalOffset = 2;
            }
            menu.IsOpen = true;
        }

        private MenuItem MakeToggleMenuItem(string label, bool isOn, bool enabled, Action onClick)
        {
            MenuItem mi = new MenuItem();
            mi.IsEnabled = enabled;
            mi.FontFamily = Theme.UiFont;
            mi.FontSize = 13;

            DockPanel dp = new DockPanel();
            dp.LastChildFill = true;
            TextBlock state = new TextBlock();
            state.Text = isOn ? "On" : "Off";
            state.FontSize = 12;
            state.Margin = new Thickness(16, 0, 0, 0);
            state.VerticalAlignment = VerticalAlignment.Center;
            state.SetResourceReference(TextBlock.ForegroundProperty, isOn ? "Accent" : "TextTertiary");
            DockPanel.SetDock(state, Dock.Right);
            dp.Children.Add(state);

            TextBlock title = new TextBlock();
            title.Text = label;
            title.VerticalAlignment = VerticalAlignment.Center;
            title.SetResourceReference(TextBlock.ForegroundProperty, enabled ? "TextPrimary" : "TextTertiary");
            dp.Children.Add(title);

            mi.Header = dp;
            mi.Click += delegate(object s, RoutedEventArgs e) { if (onClick != null) onClick(); };
            return mi;
        }

        private MenuItem MakeDangerMenuItem(string header, bool enabled, Action onClick)
        {
            MenuItem mi = new MenuItem();
            mi.Header = header;
            mi.IsEnabled = enabled;
            mi.FontFamily = Theme.UiFont;
            mi.FontSize = 13;
            mi.SetResourceReference(Control.ForegroundProperty, enabled ? "Danger" : "TextTertiary");
            mi.Click += delegate(object s, RoutedEventArgs e) { if (onClick != null) onClick(); };
            return mi;
        }

        private MenuItem MakeMenuItem(string header, bool enabled, Action onClick)
        {
            MenuItem mi = new MenuItem();
            mi.Header = header;
            mi.IsEnabled = enabled;
            mi.FontFamily = Theme.UiFont;
            mi.FontSize = 13;
            mi.SetResourceReference(Control.ForegroundProperty, enabled ? "TextPrimary" : "TextTertiary");
            mi.Click += delegate(object s, RoutedEventArgs e) { if (onClick != null) onClick(); };
            return mi;
        }

        private void OpenInspector(ProcessRowItem item)
        {
            bool same = _inspectedItem != null && string.Equals(_inspectedItem.RowKey, item.RowKey, StringComparison.Ordinal);
            _inspectedItem = item;
            _selectedRowKey = item.RowKey;
            if (!same) _inspRamDirty = false;
            _inspectorPanel.Visibility = Visibility.Visible;
            ApplyInspectorLayout();
            PopulateInspector(item, same);
        }

        private void CloseInspector()
        {
            _inspectedItem = null;
            _selectedRowKey = null;
            _inspRamDirty = false;
            if (_listView != null)
            {
                _isRebuildingView = true;
                try { _listView.SelectedItem = null; } finally { _isRebuildingView = false; }
            }
            _inspectorPanel.Visibility = Visibility.Collapsed;
            ApplyInspectorLayout();
        }

        private void PopulateInspector(ProcessRowItem p, bool isRefresh)
        {
            if (p == null) return;
            _inspTitle.Text = p.Name ?? "";
            string badge = "";
            if (p.IsGroup && p.GroupCount > 1) badge += p.GroupCount.ToString() + " processes";
            if (p.IsProtected || p.IsSelf) badge += (badge.Length > 0 ? " \u00B7 " : "") + "Protected";
            _inspBadge.Text = badge;

            _inspPid.Text = (p.IsGroup && p.GroupCount > 1) ? (p.Pid.ToString() + " (+" + (p.GroupCount - 1).ToString() + ")") : (p.IsRunning ? p.Pid.ToString() : Formatting.EmptyMarker);
            _inspPrio.Text = (p.Priority ?? "Normal") + (string.Equals(p.PermanentMode, "normal", StringComparison.Ordinal) && p.Priority == "Idle" ? " (self-throttled)" : "");
            _inspRam.Text = Formatting.FormatMemoryValue(p.RamMb, p.RamApprox) + (p.RamLimitMb > 0 ? (" / " + Formatting.FormatLimitValue(p.RamLimitMb)) : "");
            _inspWs.Text = Formatting.FormatMemoryValue(p.WorkingSetMb, false);
            _inspPrivBytes.Text = Formatting.FormatMemoryValue(p.PrivateBytesMb, false);
            _inspCpu.Text = Formatting.FormatCpuPercent(p.CpuPercent, p.HasCpuDelta, p.IsRunning) + " \u00B7 " + p.CpuSec.ToString("0.1", CultureInfo.InvariantCulture) + "s";
            _inspUptime.Text = _latestSnapshot != null ? Formatting.FormatUptime(p.StartTimeMs, _latestSnapshot.TimestampMs) : Formatting.EmptyMarker;
            if (_inspUsageText != null)
            {
                string usageSummary = _usageLearner.FormatUsageSummary(p.RuleTarget ?? p.BaseName);
                if (!string.IsNullOrEmpty(usageSummary))
                {
                    _inspUsageText.Text = usageSummary;
                    _inspUsageText.Visibility = Visibility.Visible;
                }
                else
                {
                    _inspUsageText.Visibility = Visibility.Collapsed;
                }
            }

            if (string.Equals(p.PermanentMode, "efficiency", StringComparison.Ordinal) && !p.IsEfficiency && !string.IsNullOrEmpty(p.EcoReason))
            {
                _inspEcoText.Text = p.EcoReason;
                _inspEcoBox.Visibility = Visibility.Visible;
            }
            else
            {
                _inspEcoBox.Visibility = Visibility.Collapsed;
            }

            if (p.IsService && !string.IsNullOrEmpty(p.ServiceDescription))
            {
                _inspSvcText.Text = "Windows service: " + p.ServiceDescription;
                _inspSvcBox.Visibility = Visibility.Visible;
            }
            else
            {
                _inspSvcBox.Visibility = Visibility.Collapsed;
            }

            bool prot = p.IsProtected || p.IsSelf || p.IsSharedSvchost;
            bool canQuarantine = !prot && (!ProtectedApps.IsQuarantineBlockedBrowser(p.RuleTarget) || p.IsBannedFromBackground);
            UiControls.SetSwitchState(_swEffTrack, _swEffKnob, string.Equals(p.PermanentMode, "efficiency", StringComparison.Ordinal));
            UiControls.SetSwitchState(_swAutoKillTrack, _swAutoKillKnob, p.IsAutoKillOnClose);
            UiControls.SetSwitchState(_swBanTrack, _swBanKnob, p.IsBannedFromBackground);
            _swEffCard.IsEnabled = !p.IsSharedSvchost;
            _swAutoKillCard.IsEnabled = !prot;
            _swBanCard.IsEnabled = canQuarantine;
            _swAutoKillCard.Opacity = prot ? 0.45 : 1.0;
            _swBanCard.Opacity = canQuarantine ? 1.0 : 0.45;
            _inspEndTaskBtn.IsEnabled = !prot && p.IsRunning;
            _inspEndTreeBtn.IsEnabled = !prot && p.IsRunning && p.IsGroup && p.GroupCount > 1;

            _inspRamHint.Text = !string.IsNullOrEmpty(p.RuleTarget)
                ? ("Group private memory for " + p.RuleTarget + ": " + Formatting.FormatMemoryValue(p.RamMb, p.RamApprox) + (p.RamLimitMb > 0 ? (" \u00B7 Limit: " + Formatting.FormatLimitValue(p.RamLimitMb)) : ""))
                : "Advisory alert when group private memory exceeds limit";

            // Never overwrite user's typed-but-unapplied input (PRD FR-A10)
            if (!isRefresh || (!_inspRamInput.IsKeyboardFocused && !_inspRamDirty))
            {
                if (p.RamLimitMb > 0 && (p.RamLimitMb % 1024) == 0)
                {
                    _inspRamUnit.SelectedIndex = 1;
                    _inspRamInput.Text = (p.RamLimitMb / 1024).ToString(CultureInfo.InvariantCulture);
                }
                else
                {
                    _inspRamUnit.SelectedIndex = 0;
                    _inspRamInput.Text = p.RamLimitMb > 0 ? p.RamLimitMb.ToString(CultureInfo.InvariantCulture) : "";
                }
                _inspRamEnforce.IsChecked = p.RamLimitEnforce;
            }
        }

        private void ToggleInspectorPolicy(string mode)
        {
            if (_inspectedItem == null || string.IsNullOrEmpty(_inspectedItem.RuleTarget)) return;
            bool enable = mode == "efficiency"
                ? !string.Equals(_inspectedItem.PermanentMode, "efficiency", StringComparison.Ordinal)
                : (mode == "auto_kill_on_close" ? !_inspectedItem.IsAutoKillOnClose : !_inspectedItem.IsBannedFromBackground);
            ExecuteRuleToggle(_inspectedItem.RuleTarget, mode, enable);
        }

        private void SaveInspectorRamLimit(bool clear)
        {
            if (_inspectedItem == null || string.IsNullOrEmpty(_inspectedItem.RuleTarget)) return;
            string target = _inspectedItem.RuleTarget;
            bool enforce = !clear && (_inspRamEnforce.IsChecked == true);
            int limitMb = 0;
            if (!clear)
            {
                double val;
                if (!double.TryParse(_inspRamInput.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out val))
                {
                    ShowToast("Enter a valid RAM limit (at least 64 MB).", null, null, null);
                    return;
                }
                limitMb = _inspRamUnit.SelectedIndex == 1 ? (int)Math.Round(val * 1024.0) : (int)Math.Round(val);
                if (limitMb < 64)
                {
                    ShowToast("RAM limit must be at least 64 MB.", null, null, null);
                    return;
                }
            }

            _inspRamDirty = false;
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                RuleSet prev;
                ActionResult ar = _enforcer.SetRamLimit(target, limitMb, enforce, out prev);
                Dispatcher.BeginInvoke(new Action(delegate()
                {
                    _currentRules = _rulesStore.Load();
                    ShowToast(ar.Message, ar.Success ? prev : null, null, null);
                    _wakeSampler.Set();
                    RebuildView(true);
                }));
            });
        }

        private void ExecuteRuleToggle(string target, string mode, bool enable)
        {
            if (string.IsNullOrEmpty(target)) return;
            string norm = RuleMatcher.NormalizeRuleTarget(target);
            if (mode == "efficiency")
            {
                if (_pendingEcoTargets.Contains(norm)) return;
                _pendingEcoTargets.Add(norm);
                _pendingEcoStartedUtc[norm] = DateTime.UtcNow;
                RebuildView(false);
            }

            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                RuleSet prev;
                List<ProcessEntry> live = _latestSnapshot != null ? _latestSnapshot.Processes : null;
                ActionResult ar = _enforcer.ToggleRule(norm, mode, enable, live, _sampler.GetServicesSnapshot(), out prev);
                Dispatcher.BeginInvoke(new Action(delegate()
                {
                    _currentRules = _rulesStore.Load();
                    bool ecoBlockedNow = ar.EcoResult != null && ar.EcoResult.Matched > 0 && ar.EcoResult.Applied == 0;
                    if (!ar.Success || ecoBlockedNow)
                    {
                        _pendingEcoTargets.Remove(norm);
                        _pendingEcoStartedUtc.Remove(norm);
                    }
                    string actLbl = ar.AccessDenied ? "Relaunch as Admin" : null;
                    Action act = ar.AccessDenied ? new Action(TriggerElevation) : null;
                    ShowToast(ar.Message, ar.Success ? prev : null, actLbl, act);
                    _wakeSampler.Set();
                    RebuildView(true);
                }));
            });
        }

        private void OpenAddRuleModal(string prefillTarget, string prefillMode)
        {
            StackPanel card = new StackPanel();
            Grid hdr = new Grid();
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock title = new TextBlock();
            title.Text = "Add rule";
            title.FontSize = 14;
            title.FontWeight = FontWeights.SemiBold;
            title.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            Button xBtn = UiControls.MakeGhostButton("\u00D7", "Close", delegate(object s, RoutedEventArgs e) { CloseModal(); });
            Grid.SetColumn(xBtn, 1);
            hdr.Children.Add(title);
            hdr.Children.Add(xBtn);
            card.Children.Add(hdr);

            TextBlock typeLbl = MakeFieldLabel("Rule type");
            ComboBox typeCombo = MakeComboBox(new string[] { "Efficiency mode", "Auto-kill on close", "Quarantine", "RAM limit" }, "Rule type");
            typeCombo.SelectedIndex = prefillMode == "auto_kill_on_close" ? 1 : (prefillMode == "ban_from_background" ? 2 : (prefillMode == "ram_limit" ? 3 : 0));

            TextBlock targetLbl = MakeFieldLabel("Process or app group");
            ComboBox targetBox = new ComboBox();
            targetBox.IsEditable = true;
            targetBox.FontFamily = Theme.UiFont;
            targetBox.FontSize = 13;
            targetBox.MinHeight = 30;
            targetBox.Text = prefillTarget ?? "";
            AutomationProperties.SetName(targetBox, "Process or app group");
            if (_latestSnapshot != null)
            {
                List<KeyValuePair<string, double>> suggestions = ProcessViewPipeline.BuildGroupSuggestions(_latestSnapshot.Processes);
                for (int i = 0; i < suggestions.Count && i < 40; i++)
                {
                    targetBox.Items.Add(suggestions[i].Key);
                }
            }
            TextBlock usageHint = new TextBlock();
            usageHint.FontSize = 12;
            usageHint.Margin = new Thickness(0, 4, 0, 0);
            usageHint.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");

            StackPanel ramGroup = new StackPanel();
            ramGroup.Visibility = Visibility.Collapsed;
            TextBlock ramLbl = MakeFieldLabel("Memory limit (minimum 64 MB)");
            StackPanel ramRow = new StackPanel();
            ramRow.Orientation = Orientation.Horizontal;
            TextBox ramInput = MakeTextBox("2048", "Memory limit");
            ramInput.Width = 140;
            ramInput.Margin = new Thickness(0, 0, 8, 0);
            ComboBox ramUnit = MakeComboBox(new string[] { "MB", "GB" }, "Unit");
            ramUnit.Width = 70;
            ramUnit.SelectedIndex = 0;
            ramRow.Children.Add(ramInput);
            ramRow.Children.Add(ramUnit);
            CheckBox enforceChk = new CheckBox();
            enforceChk.Content = "Trim background working set when over limit (never kills)";
            enforceChk.FontSize = 12;
            enforceChk.Margin = new Thickness(0, 8, 0, 0);
            enforceChk.SetResourceReference(Control.ForegroundProperty, "TextSecondary");
            ramGroup.Children.Add(ramLbl);
            ramGroup.Children.Add(ramRow);
            ramGroup.Children.Add(enforceChk);

            TextBlock errText = new TextBlock();
            errText.FontSize = 12;
            errText.Margin = new Thickness(0, 8, 0, 0);
            errText.TextWrapping = TextWrapping.Wrap;
            errText.SetResourceReference(TextBlock.ForegroundProperty, "Danger");

            StackPanel footer = new StackPanel();
            footer.Orientation = Orientation.Horizontal;
            footer.HorizontalAlignment = HorizontalAlignment.Right;
            footer.Margin = new Thickness(0, 16, 0, 0);
            Button cancelBtn = UiControls.MakeButton("Cancel", "Cancel", false, false, delegate(object s, RoutedEventArgs e) { CloseModal(); });
            cancelBtn.Margin = new Thickness(0, 0, 8, 0);
            Button saveBtn = UiControls.MakeButton("Save rule", "Save rule", true, false, null);
            footer.Children.Add(cancelBtn);
            footer.Children.Add(saveBtn);

            Action syncState = delegate()
            {
                bool isRam = typeCombo.SelectedIndex == 3;
                ramGroup.Visibility = isRam ? Visibility.Visible : Visibility.Collapsed;
                string tgt = RuleMatcher.NormalizeRuleTarget(targetBox.Text);
                double sum = 0.0; int cnt = 0;
                if (!string.IsNullOrEmpty(tgt) && _latestSnapshot != null)
                {
                    for (int i = 0; i < _latestSnapshot.Processes.Count; i++)
                    {
                        if (string.Equals(_latestSnapshot.Processes[i].BaseName, tgt, StringComparison.OrdinalIgnoreCase))
                        {
                            sum += _latestSnapshot.Processes[i].RamMb;
                            cnt++;
                        }
                    }
                    usageHint.Text = cnt > 0
                        ? ("Current private memory: " + Formatting.FormatMemoryValue(sum, false) + " across " + cnt.ToString() + (cnt == 1 ? " process" : " processes"))
                        : "No matching processes currently running";
                }
                else usageHint.Text = "";

                bool protBlock = (typeCombo.SelectedIndex == 1 || typeCombo.SelectedIndex == 2) &&
                                 (ProtectedApps.IsProtectedFromTermination(tgt) || ProtectedApps.IsSelfProcess(-1, tgt, _currentPid));
                bool browserBanBlock = typeCombo.SelectedIndex == 2 && ProtectedApps.IsQuarantineBlockedBrowser(tgt);
                if (protBlock) errText.Text = tgt + " is protected and cannot use Auto-kill or Quarantine.";
                else if (browserBanBlock) errText.Text = "Quarantine is disabled for browsers (" + tgt + ").";
                else errText.Text = "";
                saveBtn.IsEnabled = !string.IsNullOrEmpty(tgt) && !protBlock && !browserBanBlock;
            };

            typeCombo.SelectionChanged += delegate(object s, SelectionChangedEventArgs e) { syncState(); };
            targetBox.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler(delegate(object s, TextChangedEventArgs e) { syncState(); }));

            saveBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                string tgt = RuleMatcher.NormalizeRuleTarget(targetBox.Text);
                if (string.IsNullOrEmpty(tgt)) { errText.Text = "Enter a process or app group name."; return; }
                int idx = typeCombo.SelectedIndex;
                if (idx == 3)
                {
                    double val;
                    if (!double.TryParse(ramInput.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out val))
                    {
                        errText.Text = "Enter a valid number of at least 64 MB.";
                        return;
                    }
                    int mb = ramUnit.SelectedIndex == 1 ? (int)Math.Round(val * 1024.0) : (int)Math.Round(val);
                    if (mb < 64) { errText.Text = "RAM limit must be at least 64 MB."; return; }
                    bool enf = enforceChk.IsChecked == true;
                    CloseModal();
                    ThreadPool.QueueUserWorkItem(delegate(object state)
                    {
                        RuleSet prev;
                        ActionResult ar = _enforcer.SetRamLimit(tgt, mb, enf, out prev);
                        Dispatcher.BeginInvoke(new Action(delegate()
                        {
                            _currentRules = _rulesStore.Load();
                            ShowToast(ar.Message, ar.Success ? prev : null, null, null);
                            _wakeSampler.Set();
                            RebuildView(true);
                        }));
                    });
                    return;
                }
                string mode = idx == 0 ? "efficiency" : (idx == 1 ? "auto_kill_on_close" : "ban_from_background");
                CloseModal();
                ExecuteRuleToggle(tgt, mode, true);
            };

            card.Children.Add(typeLbl);
            card.Children.Add(typeCombo);
            card.Children.Add(targetLbl);
            card.Children.Add(targetBox);
            card.Children.Add(usageHint);
            card.Children.Add(ramGroup);
            card.Children.Add(errText);
            card.Children.Add(footer);

            _lastModalFocus = Keyboard.FocusedElement;
            _modalCardHost.Child = card;
            _modalOverlay.Visibility = Visibility.Visible;
            syncState();
            targetBox.Focus();
        }

        private void OpenConfirmKill(int pid, string name, bool killGroup)
        {
            StackPanel card = new StackPanel();
            TextBlock title = new TextBlock();
            title.Text = killGroup ? "End process tree" : "End task";
            title.FontSize = 14;
            title.FontWeight = FontWeights.SemiBold;
            title.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");

            TextBlock msg = new TextBlock();
            msg.Text = killGroup
                ? ("End all running " + name + " processes? Unsaved work in those processes will be lost.")
                : ("End " + name + " (PID " + pid.ToString() + ")? Unsaved work in this process will be lost.");
            msg.FontSize = 13;
            msg.TextWrapping = TextWrapping.Wrap;
            msg.MaxWidth = 340;
            msg.HorizontalAlignment = HorizontalAlignment.Left;
            msg.Margin = new Thickness(0, 10, 0, 16);
            msg.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");

            StackPanel footer = new StackPanel();
            footer.Orientation = Orientation.Horizontal;
            footer.HorizontalAlignment = HorizontalAlignment.Right;

            // Safe choice (Cancel) is default and initially focused (PRD FR-A5)
            Button cancelBtn = UiControls.MakeButton("Cancel", "Cancel", false, false, delegate(object s, RoutedEventArgs e) { CloseModal(); });
            cancelBtn.IsCancel = true;
            cancelBtn.IsDefault = true;
            cancelBtn.Margin = new Thickness(0, 0, 8, 0);

            Button killBtn = UiControls.MakeButton(killGroup ? "End process tree" : "End task", killGroup ? "Confirm end process tree" : "Confirm end task", false, true, delegate(object s, RoutedEventArgs e)
            {
                CloseModal();
                ThreadPool.QueueUserWorkItem(delegate(object state)
                {
                    List<ProcessEntry> live = _latestSnapshot != null ? _latestSnapshot.Processes : null;
                    ActionResult ar = _enforcer.KillProcess(pid, name, killGroup, live);
                    Dispatcher.BeginInvoke(new Action(delegate()
                    {
                        string actLbl = ar.AccessDenied ? "Relaunch as Admin" : null;
                        Action act = ar.AccessDenied ? new Action(TriggerElevation) : null;
                        ShowToast(ar.Message, null, actLbl, act);
                        if (ar.Success && _inspectedItem != null && (killGroup || _inspectedItem.Pid == pid)) CloseInspector();
                        _wakeSampler.Set();
                    }));
                });
            });

            footer.Children.Add(cancelBtn);
            footer.Children.Add(killBtn);
            card.Children.Add(title);
            card.Children.Add(msg);
            card.Children.Add(footer);

            _lastModalFocus = Keyboard.FocusedElement;
            _modalCardHost.Child = card;
            _modalOverlay.Visibility = Visibility.Visible;
            cancelBtn.Focus();
        }

        private void OpenOptimiseModal()
        {
            List<ProcessEntry> live = _latestSnapshot != null ? _latestSnapshot.Processes : new List<ProcessEntry>();
            List<AppRecommendation> recs = Recommendations.BuildCatalog(live, _currentRules, _usageLearner);
            List<SystemRecommendation> sysRecs = Recommendations.GetSystemRecommendations();

            _modalCardHost.Width = 780;
            _modalCardHost.MaxHeight = Math.Max(460, (this.ActualHeight > 0 ? this.ActualHeight : 760) - 96);

            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Tabs + controls
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Scrollable body
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Footer

            // Header
            Grid hdr = new Grid();
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            StackPanel hText = new StackPanel();
            TextBlock title = new TextBlock();
            title.Text = "Optimise \u2014 Recommendations";
            title.FontSize = 15;
            title.FontWeight = FontWeights.SemiBold;
            title.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
            TextBlock sub = new TextBlock();
            sub.Text = "Smart priority ranking combining curated apps and live-detected windowless background workers on this PC. Never disables Windows/HP/GPU core.";
            sub.FontSize = 12;
            sub.TextWrapping = TextWrapping.Wrap;
            sub.Margin = new Thickness(0, 2, 0, 0);
            sub.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            hText.Children.Add(title);
            hText.Children.Add(sub);
            Button xBtn = UiControls.MakeGhostButton("\u00D7", "Close recommendations", delegate(object s, RoutedEventArgs e) { CloseModal(); });
            Grid.SetColumn(xBtn, 1);
            hdr.Children.Add(hText);
            hdr.Children.Add(xBtn);
            Grid.SetRow(hdr, 0);
            root.Children.Add(hdr);

            // Tabs + quick controls
            StackPanel controlsBar = new StackPanel();
            controlsBar.Margin = new Thickness(0, 12, 0, 10);
            Grid tabRow = new Grid();
            tabRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            tabRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            tabRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel tabButtons = new StackPanel();
            tabButtons.Orientation = Orientation.Horizontal;

            Button appTabBtn = UiControls.MakeButton("Detected apps (" + recs.Count.ToString() + ")", "Detected apps tab", false, false, null);
            appTabBtn.Margin = new Thickness(0, 0, 6, 0);
            Button sysTabBtn = UiControls.MakeButton("System (Windows) (" + sysRecs.Count.ToString() + ")", "System recommendations tab", false, false, null);
            tabButtons.Children.Add(appTabBtn);
            tabButtons.Children.Add(sysTabBtn);
            tabRow.Children.Add(tabButtons);

            StackPanel filterRow = new StackPanel();
            filterRow.Orientation = Orientation.Horizontal;
            filterRow.VerticalAlignment = VerticalAlignment.Center;
            CheckBox onlyRunningChk = new CheckBox();
            onlyRunningChk.Content = "Only running on this PC";
            onlyRunningChk.FontSize = 12;
            onlyRunningChk.IsChecked = false;
            onlyRunningChk.Margin = new Thickness(0, 0, 12, 0);
            onlyRunningChk.SetResourceReference(Control.ForegroundProperty, "TextSecondary");
            Button selRecBtn = UiControls.MakeGhostButton("Select recommended", "Select recommended apps", null);
            Button selNoneBtn = UiControls.MakeGhostButton("Select none", "Clear selection", null);
            filterRow.Children.Add(onlyRunningChk);
            filterRow.Children.Add(selRecBtn);
            filterRow.Children.Add(selNoneBtn);
            Grid.SetColumn(filterRow, 2);
            tabRow.Children.Add(filterRow);
            controlsBar.Children.Add(tabRow);
            Grid.SetRow(controlsBar, 1);
            root.Children.Add(controlsBar);

            // Scrollable content area
            ScrollViewer sv = new ScrollViewer();
            sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            sv.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            sv.MaxHeight = 420;
            StackPanel appListPanel = new StackPanel();
            StackPanel sysListPanel = new StackPanel();
            sysListPanel.Visibility = Visibility.Collapsed;

            Grid listHost = new Grid();
            listHost.Children.Add(appListPanel);
            listHost.Children.Add(sysListPanel);
            sv.Content = listHost;
            Grid.SetRow(sv, 2);
            root.Children.Add(sv);

            // Footer
            Grid footer = new Grid();
            footer.Margin = new Thickness(0, 14, 0, 0);
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock selCountText = new TextBlock();
            selCountText.FontSize = 12;
            selCountText.VerticalAlignment = VerticalAlignment.Center;
            selCountText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            footer.Children.Add(selCountText);

            StackPanel footBtns = new StackPanel();
            footBtns.Orientation = Orientation.Horizontal;
            Button cancelBtn = UiControls.MakeButton("Close", "Close", false, false, delegate(object s, RoutedEventArgs e) { CloseModal(); });
            cancelBtn.Margin = new Thickness(0, 0, 8, 0);
            Button oneClickBtn = UiControls.MakeButton("Apply all safe defaults", "Apply all safe recommendations in one click", false, false, null);
            oneClickBtn.Margin = new Thickness(0, 0, 8, 0);
            Button applySelBtn = UiControls.MakeButton("Apply selected", "Apply selected recommendations", true, false, null);
            footBtns.Children.Add(cancelBtn);
            footBtns.Children.Add(oneClickBtn);
            footBtns.Children.Add(applySelBtn);
            Grid.SetColumn(footBtns, 1);
            footer.Children.Add(footBtns);
            Grid.SetRow(footer, 3);
            root.Children.Add(footer);

            List<CheckBox> rowCheckBoxes = new List<CheckBox>();
            Action updateSelectedCount = delegate()
            {
                int count = 0;
                for (int i = 0; i < recs.Count; i++)
                {
                    if (recs[i].IsSelected && recs[i].SelectedAction != RecommendationAction.Skip) count++;
                }
                selCountText.Text = count.ToString() + " selected \u00B7 edit any item\u2019s action before applying";
                applySelBtn.Content = "Apply selected (" + count.ToString() + ")";
                applySelBtn.IsEnabled = count > 0;
            };

            Action renderAppRows = delegate()
            {
                appListPanel.Children.Clear();
                rowCheckBoxes.Clear();
                bool onlyRun = onlyRunningChk.IsChecked == true;
                int shown = 0;

                for (int i = 0; i < recs.Count; i++)
                {
                    AppRecommendation rec = recs[i];
                    if (onlyRun && !rec.IsRunning) continue;
                    shown++;

                    Border card = new Border();
                    card.CornerRadius = new CornerRadius(8);
                    card.BorderThickness = new Thickness(1);
                    card.Padding = new Thickness(12, 9, 12, 9);
                    card.Margin = new Thickness(0, 0, 0, 6);
                    card.SetResourceReference(Border.BackgroundProperty, "BgSurface");
                    card.SetResourceReference(Border.BorderBrushProperty, "Separator");

                    Grid cg = new Grid();
                    cg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    cg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    cg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(154) });

                    CheckBox chk = new CheckBox();
                    chk.IsChecked = rec.IsSelected;
                    chk.VerticalAlignment = VerticalAlignment.Center;
                    chk.Margin = new Thickness(0, 0, 6, 0);
                    chk.Checked += delegate(object s, RoutedEventArgs e) { rec.IsSelected = true; updateSelectedCount(); };
                    chk.Unchecked += delegate(object s, RoutedEventArgs e) { rec.IsSelected = false; updateSelectedCount(); };
                    rowCheckBoxes.Add(chk);
                    Grid.SetColumn(chk, 0);
                    cg.Children.Add(chk);

                    StackPanel info = new StackPanel();
                    info.Margin = new Thickness(0, 0, 12, 0);
                    WrapPanel topLine = new WrapPanel();
                    TextBlock nm = new TextBlock();
                    nm.Text = rec.DisplayName;
                    nm.FontSize = 13;
                    nm.FontWeight = FontWeights.SemiBold;
                    nm.Margin = new Thickness(0, 0, 8, 0);
                    nm.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
                    TextBlock exe = new TextBlock();
                    exe.Text = rec.Target + ".exe \u00B7 " + rec.Category;
                    exe.FontSize = 11.5;
                    exe.VerticalAlignment = VerticalAlignment.Center;
                    exe.Margin = new Thickness(0, 0, 8, 0);
                    exe.SetResourceReference(TextBlock.ForegroundProperty, "TextTertiary");
                    TextBlock tierPill = new TextBlock();
                    tierPill.Text = Recommendations.FormatQosTier(rec.Tier);
                    tierPill.FontSize = 11;
                    tierPill.FontWeight = FontWeights.SemiBold;
                    tierPill.VerticalAlignment = VerticalAlignment.Center;
                    tierPill.Margin = new Thickness(0, 0, 8, 0);
                    tierPill.SetResourceReference(TextBlock.ForegroundProperty,
                        rec.Tier == QosTier.Maintenance ? "Warning" : (rec.Tier == QosTier.TrayApp ? "Info" : "Accent"));

                    TextBlock statusPill = new TextBlock();
                    statusPill.FontSize = 11;
                    statusPill.VerticalAlignment = VerticalAlignment.Center;
                    if (rec.AlreadyApplied)
                    {
                        statusPill.Text = "Already set";
                        statusPill.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
                    }
                    else if (rec.IsRunning)
                    {
                        string cpuPart = rec.RunningCpuPercent >= 0.1
                            ? (" \u00B7 " + Formatting.FormatCpuPercent(rec.RunningCpuPercent, true, true))
                            : "";
                        statusPill.Text = (rec.IsDynamicDetection ? "Live detected \u00B7 " : "Running \u00B7 ")
                            + Formatting.FormatMemoryValue(rec.RunningRamMb, false) + cpuPart
                            + " \u00B7 Impact " + rec.ImpactScore.ToString();
                        statusPill.SetResourceReference(TextBlock.ForegroundProperty, rec.IsDynamicDetection ? "Warning" : "Accent");
                    }
                    else
                    {
                        statusPill.Text = "Not running \u00B7 Impact " + rec.ImpactScore.ToString();
                        statusPill.SetResourceReference(TextBlock.ForegroundProperty, "TextTertiary");
                    }
                    topLine.Children.Add(nm);
                    topLine.Children.Add(tierPill);
                    topLine.Children.Add(exe);
                    topLine.Children.Add(statusPill);

                    TextBlock reason = new TextBlock();
                    reason.Text = rec.Reason;
                    reason.FontSize = 12;
                    reason.TextWrapping = TextWrapping.Wrap;
                    reason.Margin = new Thickness(0, 2, 0, 0);
                    reason.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");

                    TextBlock caution = new TextBlock();
                    string ramNote = rec.SuggestedRamLimitMb > 0
                        ? (" \u00B7 Sufficient RAM ~" + Formatting.FormatLimitValue(rec.SuggestedRamLimitMb))
                        : "";
                    caution.Text = "Note: " + rec.Caution + ramNote;
                    caution.FontSize = 11;
                    caution.TextWrapping = TextWrapping.Wrap;
                    caution.SetResourceReference(TextBlock.ForegroundProperty, "TextTertiary");

                    TextBlock pathText = new TextBlock();
                    pathText.Text = rec.DetectedPath ?? "";
                    pathText.FontSize = 11;
                    pathText.TextTrimming = TextTrimming.CharacterEllipsis;
                    pathText.ToolTip = rec.DetectedPath ?? "";
                    pathText.Margin = new Thickness(0, 1, 0, 0);
                    pathText.SetResourceReference(TextBlock.ForegroundProperty, "TextTertiary");

                    info.Children.Add(topLine);
                    info.Children.Add(reason);
                    info.Children.Add(caution);
                    info.Children.Add(pathText);
                    Grid.SetColumn(info, 1);
                    cg.Children.Add(info);

                    ComboBox actionCombo = MakeComboBox(new string[]
                    {
                        "Efficiency mode",
                        "Auto-kill on close",
                        "Quarantine",
                        "Skip"
                    }, "Action for " + rec.DisplayName);
                    actionCombo.VerticalAlignment = VerticalAlignment.Center;
                    actionCombo.SelectedIndex = rec.SelectedAction == RecommendationAction.Efficiency ? 0
                        : (rec.SelectedAction == RecommendationAction.AutoKill ? 1
                        : (rec.SelectedAction == RecommendationAction.Quarantine ? 2 : 3));
                    actionCombo.SelectionChanged += delegate(object s, SelectionChangedEventArgs e)
                    {
                        int idx = actionCombo.SelectedIndex;
                        rec.SelectedAction = idx == 0 ? RecommendationAction.Efficiency
                            : (idx == 1 ? RecommendationAction.AutoKill
                            : (idx == 2 ? RecommendationAction.Quarantine : RecommendationAction.Skip));
                        if (rec.SelectedAction == RecommendationAction.Skip)
                        {
                            rec.IsSelected = false;
                            chk.IsChecked = false;
                        }
                        updateSelectedCount();
                    };
                    Grid.SetColumn(actionCombo, 2);
                    cg.Children.Add(actionCombo);

                    card.Child = cg;
                    appListPanel.Children.Add(card);
                }

                if (shown == 0)
                {
                    TextBlock empty = new TextBlock();
                    empty.Text = onlyRun
                        ? "No unapplied recommendations are currently running. Uncheck \u201COnly running on this PC\u201D to view other installed matches."
                        : "Everything recommended for this PC is already applied (or no optional guide apps were detected).";
                    empty.FontSize = 12.5;
                    empty.TextWrapping = TextWrapping.Wrap;
                    empty.Margin = new Thickness(0, 24, 0, 24);
                    empty.HorizontalAlignment = HorizontalAlignment.Center;
                    empty.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
                    appListPanel.Children.Add(empty);
                }
                updateSelectedCount();
            };

            // Build System (Windows) cards with Advantages & Disadvantages
            for (int i = 0; i < sysRecs.Count; i++)
            {
                SystemRecommendation sr = sysRecs[i];
                Border card = new Border();
                card.CornerRadius = new CornerRadius(8);
                card.BorderThickness = new Thickness(1);
                card.Padding = new Thickness(14, 10, 14, 10);
                card.Margin = new Thickness(0, 0, 0, 8);
                card.SetResourceReference(Border.BackgroundProperty, sr.LeaveDefaultRecommended ? "WarningFill" : "BgSurface");
                card.SetResourceReference(Border.BorderBrushProperty, "Separator");

                Grid sg = new Grid();
                sg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                sg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                StackPanel st = new StackPanel();
                st.Margin = new Thickness(0, 0, 12, 0);
                WrapPanel top = new WrapPanel();
                TextBlock t = new TextBlock();
                t.Text = sr.Title;
                t.FontSize = 13;
                t.FontWeight = FontWeights.SemiBold;
                t.Margin = new Thickness(0, 0, 8, 0);
                t.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
                TextBlock cat = new TextBlock();
                cat.Text = sr.Category;
                cat.FontSize = 11;
                cat.VerticalAlignment = VerticalAlignment.Center;
                cat.SetResourceReference(TextBlock.ForegroundProperty, sr.LeaveDefaultRecommended ? "Warning" : "Accent");
                top.Children.Add(t);
                top.Children.Add(cat);

                TextBlock path = new TextBlock();
                path.Text = sr.SettingPath;
                path.FontSize = 11.5;
                path.Margin = new Thickness(0, 2, 0, 6);
                path.SetResourceReference(TextBlock.ForegroundProperty, "TextTertiary");

                TextBlock adv = new TextBlock();
                adv.Text = "Advantage: " + sr.Advantage;
                adv.FontSize = 12;
                adv.TextWrapping = TextWrapping.Wrap;
                adv.SetResourceReference(TextBlock.ForegroundProperty, "Accent");

                TextBlock dis = new TextBlock();
                dis.Text = "Disadvantage: " + sr.Disadvantage;
                dis.FontSize = 12;
                dis.TextWrapping = TextWrapping.Wrap;
                dis.Margin = new Thickness(0, 2, 0, 0);
                dis.SetResourceReference(TextBlock.ForegroundProperty, "WarningText");

                st.Children.Add(top);
                st.Children.Add(path);
                st.Children.Add(adv);
                st.Children.Add(dis);
                sg.Children.Add(st);

                if (!string.IsNullOrEmpty(sr.SettingUri))
                {
                    string uri = sr.SettingUri;
                    Button openBtn = UiControls.MakeButton("Open", "Open " + sr.Title + " settings", false, false, delegate(object s, RoutedEventArgs e)
                    {
                        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); } catch { }
                    });
                    openBtn.VerticalAlignment = VerticalAlignment.Center;
                    Grid.SetColumn(openBtn, 1);
                    sg.Children.Add(openBtn);
                }

                card.Child = sg;
                sysListPanel.Children.Add(card);
            }

            int safeDefaultCount = 0;
            for (int i = 0; i < recs.Count; i++)
            {
                if (recs[i].DefaultSelected && !recs[i].AlreadyApplied) safeDefaultCount++;
            }
            oneClickBtn.IsEnabled = safeDefaultCount > 0;

            Action<bool> switchTab = delegate(bool showApps)
            {
                appListPanel.Visibility = showApps ? Visibility.Visible : Visibility.Collapsed;
                sysListPanel.Visibility = showApps ? Visibility.Collapsed : Visibility.Visible;
                filterRow.Visibility = (showApps && recs.Count > 0) ? Visibility.Visible : Visibility.Collapsed;
                oneClickBtn.Visibility = showApps ? Visibility.Visible : Visibility.Collapsed;
                applySelBtn.Visibility = showApps ? Visibility.Visible : Visibility.Collapsed;
                if (showApps) updateSelectedCount();
                else selCountText.Text = "Read-only Windows Settings guides \u2014 opens the matching Settings page";
                appTabBtn.SetResourceReference(Control.BackgroundProperty, showApps ? "BgSelected" : "BgSurface");
                appTabBtn.SetResourceReference(Control.BorderBrushProperty, showApps ? "AccentMuted" : "BorderControl");
                appTabBtn.SetResourceReference(Control.ForegroundProperty, showApps ? "Accent" : "TextSecondary");
                sysTabBtn.SetResourceReference(Control.BackgroundProperty, !showApps ? "BgSelected" : "BgSurface");
                sysTabBtn.SetResourceReference(Control.BorderBrushProperty, !showApps ? "AccentMuted" : "BorderControl");
                sysTabBtn.SetResourceReference(Control.ForegroundProperty, !showApps ? "Accent" : "TextSecondary");
            };

            appTabBtn.Click += delegate(object s, RoutedEventArgs e) { switchTab(true); };
            sysTabBtn.Click += delegate(object s, RoutedEventArgs e) { switchTab(false); };
            onlyRunningChk.Checked += delegate(object s, RoutedEventArgs e) { renderAppRows(); };
            onlyRunningChk.Unchecked += delegate(object s, RoutedEventArgs e) { renderAppRows(); };

            selRecBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                for (int i = 0; i < recs.Count; i++)
                {
                    recs[i].IsSelected = recs[i].DefaultSelected && !recs[i].AlreadyApplied;
                }
                renderAppRows();
            };
            selNoneBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                for (int i = 0; i < recs.Count; i++) recs[i].IsSelected = false;
                renderAppRows();
            };

            Action<List<AppRecommendation>> applyList = delegate(List<AppRecommendation> batch)
            {
                CloseModal();
                ThreadPool.QueueUserWorkItem(delegate(object state)
                {
                    RuleSet prev;
                    int appliedCount;
                    ActionResult ar = Recommendations.ApplyBatch(
                        batch, _rulesStore, _enforcer,
                        _latestSnapshot != null ? _latestSnapshot.Processes : null,
                        _sampler.GetServicesSnapshot(),
                        out prev, out appliedCount);
                    Dispatcher.BeginInvoke(new Action(delegate()
                    {
                        _currentRules = _rulesStore.Load();
                        ShowToast(ar.Message, ar.Success ? prev : null, null, null);
                        _wakeSampler.Set();
                        RebuildView(true);
                    }));
                });
            };

            oneClickBtn.Click += delegate(object s, RoutedEventArgs e)
            {
                List<AppRecommendation> preset = new List<AppRecommendation>();
                for (int i = 0; i < recs.Count; i++)
                {
                    if (recs[i].DefaultSelected && !recs[i].AlreadyApplied)
                    {
                        AppRecommendation c = recs[i].Clone();
                        c.SelectedAction = c.RecommendedAction;
                        c.IsSelected = true;
                        preset.Add(c);
                    }
                }
                applyList(preset);
            };
            applySelBtn.Click += delegate(object s, RoutedEventArgs e) { applyList(recs); };

            renderAppRows();
            switchTab(true);

            _lastModalFocus = Keyboard.FocusedElement;
            _modalCardHost.Child = root;
            _modalOverlay.Visibility = Visibility.Visible;
            appTabBtn.Focus();
        }

        private void CloseModal()
        {
            _modalOverlay.Visibility = Visibility.Collapsed;
            _modalCardHost.Child = null;
            _modalCardHost.Width = 420;
            _modalCardHost.MaxHeight = double.PositiveInfinity;
            IInputElement prev = _lastModalFocus;
            _lastModalFocus = null;
            if (prev != null)
            {
                try { prev.Focus(); } catch { }
            }
        }

        private void OnRelaunchAdminClick(object sender, RoutedEventArgs e)
        {
            TriggerElevation();
        }

        private void TriggerElevation()
        {
            string exe = "";
            using (Process cur = Process.GetCurrentProcess())
            {
                exe = cur.MainModule.FileName;
            }
            bool cancelled;
            string err;
            if (WatcherClient.TryRelaunchElevated(exe, out cancelled, out err))
            {
                _isClosing = true;
                // Release single-instance mutex immediately so the elevated instance starts without bouncing.
                Program.ReleaseSingleInstanceMutex();
                Application.Current.Shutdown(0);
            }
            else if (cancelled)
            {
                ShowToast("Elevation cancelled. Staying in standard user mode.", null, null, null);
            }
            else
            {
                ShowToast("Could not relaunch elevated: " + (err ?? "unknown error"), null, null, null);
            }
        }

        private void StartBackgroundUpdateCheck()
        {
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                UpdateCheckResult res = UpdateService.CheckForUpdates();
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate()
                {
                    _latestUpdate = res;
                    if (!string.IsNullOrEmpty(res.Error))
                    {
                        _footerUpdateText.Text = "Couldn\u2019t check for updates. Try again.";
                        _headerUpdateBtn.Content = "Check updates";
                    }
                    else if (res.UpdateAvailable)
                    {
                        _footerUpdateText.Text = "Update available: v" + res.LatestVersion;
                        _headerUpdateBtn.Content = "Update to v" + res.LatestVersion;
                    }
                    else
                    {
                        _footerUpdateText.Text = "CoreHush is up to date (v" + UpdateService.CurrentVersion + ").";
                        _headerUpdateBtn.Content = "Check updates";
                    }
                }));
            });
        }

        private void OnUpdateButtonClick(object sender, RoutedEventArgs e)
        {
            if (_updateDownloading) return;
            if (_latestUpdate == null || !_latestUpdate.UpdateAvailable)
            {
                _footerUpdateText.Text = "Checking for updates\u2026";
                StartBackgroundUpdateCheck();
                return;
            }

            _updateDownloading = true;
            _headerUpdateBtn.IsEnabled = false;
            _headerUpdateBtn.Content = "Downloading\u2026";
            UpdateCheckResult check = _latestUpdate;
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                UpdateDownloadResult dl = UpdateService.DownloadAndVerify(check, delegate(int pct)
                {
                    Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate()
                    {
                        _headerUpdateBtn.Content = "Downloading " + pct.ToString() + "%";
                    }));
                });
                Dispatcher.BeginInvoke(new Action(delegate()
                {
                    _updateDownloading = false;
                    _headerUpdateBtn.IsEnabled = true;
                    _headerUpdateBtn.Content = "Update to v" + check.LatestVersion;
                    if (!dl.Success)
                    {
                        ShowToast(dl.Error ?? "Couldn\u2019t verify the download, so it wasn\u2019t installed.", null, null, null);
                        return;
                    }
                    // Interactive confirmation (never silently overwrites/exits while coexistence installer lacks CoreHushNative)
                    ShowToast("Verified update v" + check.LatestVersion + " ready.", null, "Open installer", delegate()
                    {
                        try
                        {
                            Process.Start(new ProcessStartInfo(dl.FilePath) { UseShellExecute = true });
                        }
                        catch (Exception ex)
                        {
                            ShowToast("Could not open installer: " + ex.Message, null, null, null);
                        }
                    });
                }));
            });
        }

        private void OnColumnHeaderSort(string colKey)
        {
            if (colKey == "ram") _activeSortKey = _activeSortKey == SortKey.RamDesc ? SortKey.RamAsc : SortKey.RamDesc;
            else if (colKey == "cpu") _activeSortKey = _activeSortKey == SortKey.CpuPctDesc ? SortKey.CpuPctAsc : SortKey.CpuPctDesc;
            else if (colKey == "uptime") _activeSortKey = _activeSortKey == SortKey.UptimeDesc ? SortKey.UptimeAsc : SortKey.UptimeDesc;
            else if (colKey == "name") _activeSortKey = _activeSortKey == SortKey.NameAsc ? SortKey.NameDesc : SortKey.NameAsc;
            else if (colKey == "status") _activeSortKey = _activeSortKey == SortKey.StatusAsc ? SortKey.StatusDesc : SortKey.StatusAsc;

            _suppressSortComboEvent = true;
            try { _sortCombo.SelectedIndex = SortKeyToComboIndex(_activeSortKey); }
            finally { _suppressSortComboEvent = false; }
            _prefs.SortKeyName = _activeSortKey.ToString();
            UiPrefsStore.Save(_prefs);
            _orderState.ResetHysteresis();
            UpdateSortHeaderVisuals();
            RebuildView(true);
        }

        private void UpdateSortHeaderVisuals()
        {
            string[] keys = new string[] { "name", "status", "cpu", "ram", "uptime", "policy", "actions" };
            string[] baseLabels = new string[] { "Name", "Status", "CPU", "Memory", "Uptime", "Policy", "Actions" };
            for (int i = 0; i < keys.Length; i++)
            {
                string k = keys[i];
                TextBlock tb;
                if (!_colHeaderLabels.TryGetValue(k, out tb)) continue;
                string arrow = "";
                if (k == "ram" && _activeSortKey == SortKey.RamDesc) arrow = " \u25BE";
                else if (k == "ram" && _activeSortKey == SortKey.RamAsc) arrow = " \u25B4";
                else if (k == "cpu" && _activeSortKey == SortKey.CpuPctDesc) arrow = " \u25BE";
                else if (k == "cpu" && _activeSortKey == SortKey.CpuPctAsc) arrow = " \u25B4";
                else if (k == "uptime" && _activeSortKey == SortKey.UptimeDesc) arrow = " \u25BE";
                else if (k == "uptime" && _activeSortKey == SortKey.UptimeAsc) arrow = " \u25B4";
                else if (k == "name" && _activeSortKey == SortKey.NameAsc) arrow = " \u25B4";
                else if (k == "name" && _activeSortKey == SortKey.NameDesc) arrow = " \u25BE";
                else if (k == "status" && _activeSortKey == SortKey.StatusAsc) arrow = " \u25B4";
                else if (k == "status" && _activeSortKey == SortKey.StatusDesc) arrow = " \u25BE";
                tb.Text = baseLabels[i] + arrow;
            }
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            bool inTextInput = Keyboard.FocusedElement is TextBox || Keyboard.FocusedElement is ComboBox;

            if (e.Key == Key.F && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                e.Handled = true;
                _searchBox.Focus();
                _searchBox.SelectAll();
                return;
            }

            if (e.Key == Key.OemQuestion && !inTextInput && Keyboard.Modifiers == ModifierKeys.None)
            {
                e.Handled = true;
                _searchBox.Focus();
                return;
            }

            if (e.Key == Key.Escape)
            {
                if (_modalOverlay.Visibility == Visibility.Visible) { e.Handled = true; CloseModal(); return; }
                if (_inspectorPanel.Visibility == Visibility.Visible) { e.Handled = true; CloseInspector(); return; }
                if (!string.IsNullOrEmpty(_searchBox.Text)) { e.Handled = true; _searchBox.Text = ""; return; }
                return;
            }

            if (!inTextInput && _modalOverlay.Visibility != Visibility.Visible)
            {
                DependencyObject focusedObj = Keyboard.FocusedElement as DependencyObject;
                bool focusInList = focusedObj is ListView || focusedObj is ListViewItem;
                ProcessRowViewModel sel = _listView.SelectedItem as ProcessRowViewModel;
                if (sel != null && focusInList)
                {
                    if (e.Key == Key.Apps || (e.Key == Key.F10 && (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift))
                    {
                        FrameworkElement target = focusedObj as FrameworkElement ?? _listView;
                        e.Handled = true;
                        ShowRowContextMenu(sel.Model, target, System.Windows.Controls.Primitives.PlacementMode.Bottom);
                        return;
                    }
                    if (e.Key == Key.Enter)
                    {
                        e.Handled = true;
                        OpenInspector(sel.Model);
                        return;
                    }
                    if (e.Key == Key.Right && sel.IsGroup && !sel.IsExpanded)
                    {
                        e.Handled = true;
                        _expandedGroups.Add(sel.Model.GroupKey);
                        _orderState.ResetHysteresis();
                        RebuildView(true);
                        return;
                    }
                    if (e.Key == Key.Left && sel.IsGroup && sel.IsExpanded)
                    {
                        e.Handled = true;
                        _expandedGroups.Remove(sel.Model.GroupKey);
                        _orderState.ResetHysteresis();
                        RebuildView(true);
                        return;
                    }
                }
            }
        }

        private void OnToggleStartup(bool enable)
        {
            if (_suppressStartupEvent) return;
            string err;
            if (!WatcherClient.SetStartupEnabled(enable, _baseDir, out err))
            {
                _suppressStartupEvent = true;
                _footerStartupChk.IsChecked = !enable;
                _suppressStartupEvent = false;
                ShowToast("Could not update startup setting: " + (err ?? "unknown error"), null, null, null);
                return;
            }
            ShowToast(enable
                ? "Watcher will start with Windows (--no-dashboard)."
                : "Removed watcher from Windows Startup.", null, null, null);
        }

        private void OnQuitAllClick(object sender, RoutedEventArgs e)
        {
            string err;
            WatcherClient.StopDaemon(out err);
            if (!string.IsNullOrEmpty(err))
            {
                ShowToast("Could not stop watcher (may need Administrator): " + err, null, null, null);
                return;
            }
            this.Close();
        }

        private void OnWindowClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            _isClosing = true;
            _wakeSampler.Set();
            _rulesStore.StopWatching();
            _usageLearner.SaveIfDue(true);
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;

            if (this.WindowState == WindowState.Normal)
            {
                _prefs.HasBounds = true;
                _prefs.Left = this.Left;
                _prefs.Top = this.Top;
                _prefs.Width = this.Width;
                _prefs.Height = this.Height;
                UiPrefsStore.Save(_prefs);
            }
        }

        private static TextBlock MakeFieldLabel(string text)
        {
            TextBlock l = new TextBlock();
            l.Text = text;
            l.FontSize = 12;
            l.Margin = new Thickness(0, 12, 0, 4);
            l.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
            return l;
        }

        private static TextBox MakeTextBox(string placeholder, string automationName)
        {
            TextBox tb = new TextBox();
            tb.FontFamily = Theme.UiFont;
            tb.FontSize = 13;
            tb.MinHeight = 30;
            tb.Padding = new Thickness(8, 4, 8, 4);
            tb.VerticalContentAlignment = VerticalAlignment.Center;
            tb.SetResourceReference(Control.BackgroundProperty, "BgSurface");
            tb.SetResourceReference(Control.BorderBrushProperty, "BorderControl");
            tb.SetResourceReference(Control.ForegroundProperty, "TextPrimary");
            tb.SetResourceReference(TextBox.CaretBrushProperty, "Accent");
            tb.ToolTip = placeholder;
            AutomationProperties.SetName(tb, automationName);
            return tb;
        }

        private static ComboBox MakeComboBox(string[] items, string automationName)
        {
            ComboBox cb = new ComboBox();
            cb.FontFamily = Theme.UiFont;
            cb.FontSize = 12;
            cb.MinHeight = 28;
            cb.SetResourceReference(Control.BackgroundProperty, "BgSurface");
            cb.SetResourceReference(Control.BorderBrushProperty, "BorderControl");
            cb.SetResourceReference(Control.ForegroundProperty, "TextPrimary");
            AutomationProperties.SetName(cb, automationName);
            for (int i = 0; i < items.Length; i++) cb.Items.Add(items[i]);
            return cb;
        }

        private static int SortKeyToComboIndex(SortKey key)
        {
            switch (key)
            {
                case SortKey.RamDesc: return 0;
                case SortKey.RamAsc: return 1;
                case SortKey.CpuPctDesc: return 2;
                case SortKey.CpuPctAsc: return 3;
                case SortKey.UptimeDesc: return 4;
                case SortKey.UptimeAsc: return 5;
                case SortKey.NameAsc: return 6;
                case SortKey.NameDesc: return 7;
                case SortKey.StatusAsc: return 8;
                case SortKey.StatusDesc: return 9;
                default: return 0;
            }
        }

        private static SortKey ComboIndexToSortKey(int idx)
        {
            switch (idx)
            {
                case 0: return SortKey.RamDesc;
                case 1: return SortKey.RamAsc;
                case 2: return SortKey.CpuPctDesc;
                case 3: return SortKey.CpuPctAsc;
                case 4: return SortKey.UptimeDesc;
                case 5: return SortKey.UptimeAsc;
                case 6: return SortKey.NameAsc;
                case 7: return SortKey.NameDesc;
                case 8: return SortKey.StatusAsc;
                case 9: return SortKey.StatusDesc;
                default: return SortKey.RamDesc;
            }
        }

        // Value Converters (C# 5, zero dependencies)
        private sealed class BoolToVisConverter : IValueConverter
        {
            public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            {
                return (value is bool && (bool)value) ? Visibility.Visible : Visibility.Collapsed;
            }
            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) { return null; }
        }

        private sealed class BoolToHiddenConverter : IValueConverter
        {
            public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            {
                return (value is bool && (bool)value) ? Visibility.Visible : Visibility.Hidden;
            }
            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) { return null; }
        }

        private sealed class ExpandedChevronConverter : IValueConverter
        {
            public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            {
                return (value is bool && (bool)value) ? "\u25BE" : "\u25B8";
            }
            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) { return null; }
        }

        private sealed class RatioToWidthConverter : IValueConverter
        {
            private readonly double _maxWidth;
            public RatioToWidthConverter(double maxWidth) { _maxWidth = maxWidth; }
            public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            {
                double r = value is double ? (double)value : 0.0;
                return Math.Max(0.0, Math.Min(_maxWidth, r * _maxWidth));
            }
            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) { return null; }
        }

        private sealed class StatusBrushConverter : IValueConverter
        {
            private readonly ThemePalette _p;
            public StatusBrushConverter(ThemePalette p) { _p = p; }
            public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            {
                ProcessRowItem item = value as ProcessRowItem;
                if (item == null || !item.IsRunning) return _p.TextTertiary;
                if (item.IsEfficiency) return _p.Accent;
                if (item.EcoStatus == EcoStatus.Blocked && string.Equals(item.PermanentMode, "efficiency", StringComparison.Ordinal)) return _p.Warning;
                return _p.TextTertiary;
            }
            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) { return null; }
        }

        private sealed class CpuBrushConverter : IValueConverter
        {
            private readonly ThemePalette _p;
            public CpuBrushConverter(ThemePalette p) { _p = p; }
            public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            {
                ProcessRowItem item = value as ProcessRowItem;
                if (item == null || !item.IsRunning || !item.HasCpuDelta) return _p.TextTertiary;
                if (item.CpuPercent >= 45.0) return _p.Danger;
                if (item.CpuPercent >= 18.0) return _p.Warning;
                return _p.TextPrimary;
            }
            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) { return null; }
        }

        private sealed class MemBrushConverter : IValueConverter
        {
            private readonly ThemePalette _p;
            public MemBrushConverter(ThemePalette p) { _p = p; }
            public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            {
                ProcessRowItem item = value as ProcessRowItem;
                if (item == null || !item.IsRunning) return _p.TextTertiary;
                if (item.RamLimitMb > 0 && (item.IsGroup ? item.RamMb : item.RamLimitGroupMb) > item.RamLimitMb) return _p.Danger;
                if (item.RamMb >= 1500.0) return _p.Danger;
                if (item.RamMb >= 600.0) return _p.Warning;
                return _p.TextPrimary;
            }
            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) { return null; }
        }

        private sealed class MemLevelBrushConverter : IValueConverter
        {
            private readonly ThemePalette _p;
            public MemLevelBrushConverter(ThemePalette p) { _p = p; }
            public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            {
                string lvl = value as string;
                if (lvl == "critical") return _p.MemCritical;
                if (lvl == "high") return _p.MemHigh;
                return _p.MemNormal;
            }
            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) { return null; }
        }

        private static ControlTemplate BuildRowActionButtonTemplate()
        {
            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "bd";
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            bd.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;

            Trigger hover = new Trigger();
            hover.Property = UIElement.IsMouseOverProperty;
            hover.Value = true;
            hover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.85, "bd"));
            tpl.Triggers.Add(hover);

            Trigger press = new Trigger();
            press.Property = Button.IsPressedProperty;
            press.Value = true;
            press.Setters.Add(new Setter(UIElement.OpacityProperty, 0.72, "bd"));
            tpl.Triggers.Add(press);

            Trigger focused = new Trigger();
            focused.Property = UIElement.IsKeyboardFocusedProperty;
            focused.Value = true;
            focused.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("Accent"), "bd"));
            tpl.Triggers.Add(focused);

            return tpl;
        }

        private sealed class RowActionBgConverter : IValueConverter
        {
            private readonly ThemePalette _p;
            public RowActionBgConverter(ThemePalette p) { _p = p; }
            public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            {
                ProcessRowItem item = value as ProcessRowItem;
                if (item != null && item.IsRunning && string.Equals(item.PermanentMode, "efficiency", StringComparison.Ordinal))
                {
                    if (item.IsEfficiency) return _p.BgSelected;
                    if (item.EcoStatus != EcoStatus.Retrying) return _p.WarningFill;
                }
                return _p.BgSurface;
            }
            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) { return null; }
        }

        private sealed class RowActionBorderConverter : IValueConverter
        {
            private readonly ThemePalette _p;
            public RowActionBorderConverter(ThemePalette p) { _p = p; }
            public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            {
                ProcessRowItem item = value as ProcessRowItem;
                if (item != null && item.IsRunning && string.Equals(item.PermanentMode, "efficiency", StringComparison.Ordinal))
                {
                    if (item.IsEfficiency) return _p.AccentMuted;
                    if (item.EcoStatus != EcoStatus.Retrying) return _p.Warning;
                }
                return _p.BorderControl;
            }
            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) { return null; }
        }

        private sealed class RowActionFgConverter : IValueConverter
        {
            private readonly ThemePalette _p;
            public RowActionFgConverter(ThemePalette p) { _p = p; }
            public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            {
                ProcessRowItem item = value as ProcessRowItem;
                if (item != null && item.IsRunning && string.Equals(item.PermanentMode, "efficiency", StringComparison.Ordinal))
                {
                    if (item.IsEfficiency) return _p.Accent;
                    if (item.EcoStatus != EcoStatus.Retrying) return _p.Warning;
                }
                return _p.TextPrimary;
            }
            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) { return null; }
        }

        private sealed class OverLimitBrushConverter : IValueConverter
        {
            private readonly ThemePalette _p;
            public OverLimitBrushConverter(ThemePalette p) { _p = p; }
            public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            {
                return (value is bool && (bool)value) ? _p.Danger : _p.TextSecondary;
            }
            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) { return null; }
        }
    }
}
