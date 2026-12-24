using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfColor = System.Windows.Media.Color;

namespace FischMacro
{
    public sealed class FischMacroView : UserControl, IDisposable
    {
        private readonly MacroEngine _engine;
        private readonly string _configPath;
        private readonly Func<IntPtr> _resolveRobloxHwnd;
        private readonly Action<string> _externalLogger;

        private MacroTheme _theme;
        private MacroConfig _cfg;
        private List<RodProfile> _catalog;
        private RodProfile _selectedRod;

        // Global hotkey edge-detector & modal guard
        private readonly DispatcherTimer _hotkeyTimer;
        private bool _prevStartDown, _prevOverlayDown, _prevFreezeDown, _prevEmergencyDown;
        private bool _inModalDialog;

        // Area overlays
        private AreaOverlayWindow _fishOverlay;
        private AreaOverlayWindow _shakeOverlay;
        private bool _overlaysVisible;

        // 3 clean pill tabs: 0=Quick Fish, 1=Color Lab (F9), 2=Advanced
        private int _activeTabIndex;
        private readonly List<Button> _navTabButtons = new List<Button>();
        private readonly List<UIElement> _tabViews = new List<UIElement>();

        // Header controls
        private Border _statusBadge;
        private TextBlock _statusBadgeText;
        private TextBlock _headerDetailText;
        private TextBlock _fpsText;
        private Button _startStopBtn;
        private Button _overlayBtn;
        private Button _freezeBtn;

        // Tab 1: Quick Fish (Braindead-Easy Main Screen)
        private TextBox _rodSearchBox;
        private Button _manageRodsBtn;
        private string _rodFilterMode = "All"; // All, CustomUi, User
        private readonly Dictionary<string, Button> _filterButtons = new Dictionary<string, Button>();
        private ListBox _rodListBox;
        private TextBlock _rodTitleText;
        private TextBlock _rodBadgeText;
        private Border _rodBadgeBorder;
        private TextBlock _rodDescriptionText;
        private Canvas _barPreviewCanvas;
        private Border _barLegendTrackSw, _barLegendBoxSw, _barLegendTargetSw;
        private TextBlock _barLegendTrackTxt, _barLegendBoxTxt, _barLegendTargetTxt, _barLegendFpsTxt;
        private TextBlock _quickFeedbackText;
        private TextBlock _ocrStatusText;
        private Button _ocrDetectBtn;
        private Button _resetRodQuickBtn;
        private Button _testCastBtn;

        // Simple Quick-Fish toggles & segmented pills
        private CheckBox _quickAutoCastToggle, _quickUltraFastToggle;
        private WrapPanel _quickCastPanel, _quickShakePanel;
        private readonly List<Button> _castPowerPills = new List<Button>();
        private readonly List<Button> _shakeStylePills = new List<Button>();
        private readonly List<Button> _reelFeelPills = new List<Button>();
        private readonly List<Button> _watchdogPills = new List<Button>();

        // Optional Tracking Monitor & Activity Log (BOTH OFF by default)
        private CheckBox _showMonitorToggle;
        private CheckBox _showLogToggle;
        private Grid _bottomPanelsGrid;
        private Border _liveMonitorCard;
        private Border _activityLogCard;
        private Canvas _liveTrackerCanvas;
        private TextBlock _liveTrackerInfoText;
        private TextBox _activityLogBox;
        private readonly List<string> _logHistory = new List<string>();

        // Tab 2: Color Lab (F9)
        private Bitmap _labSourceBitmap;
        private BarAnalysisResult _labAnalysis;
        private LabTrackerTestResult _labLiveTest;
        private System.Windows.Controls.Image _labPreviewImage;
        private StackPanel _labEmptyStatePanel;
        private Border _labHoverSwatch;
        private TextBlock _labHoverText;
        private TextBlock _labStatusText;
        private Border _labLiveBadgeBorder;
        private TextBlock _labLiveBadgeText;
        private CheckBox _labDimPreviewToggle;
        private ComboBox _eyedropperTargetCombo;
        private TextBox _labNameBox;
        private TextBox _labDescBox;
        private TextBox _labTolTargetBox, _labTolBoxBox, _labFpsBox;
        private CheckBox _labContrastCheck;
        private TextBox _labTrackHexBox, _labTargetHexBox, _labBox1HexBox, _labBox2HexBox, _labBox3HexBox;
        private Button _labUseMatchedBtn, _labSave, _labApply, _labFreezeBtn, _labOcrBtn;
        private TextBlock _labSubtitleText, _labEmptyHintText;
        private int _labGeneration;
        private bool _burstBusy;
        private BurstCalibration _burst;
        private string _verifiedSettings;
        private RodProfile _labMatchedCatalogRod;

        // First-Run Quick Setup Mini-Tutorial (shown automatically on first download, skippable anytime)
        private Border _firstRunTutorialCard;
        private TextBlock _tutStepBadgeText, _tutTitleText, _tutBodyText, _tutStatusText;
        private WrapPanel _tutActionButtonsPanel;
        private Button _tutBackBtn, _tutNextBtn;
        private int _tutStepIndex;
        private bool _tutForceVisible;
        private bool _tutBoxAlignedHint;

        // Tab 3: Advanced (Collapsible Power-User Settings)
        private TextBlock _advFindBoxSummaryText, _advSafeguardSummaryText, _advRodSummaryText, _advCastSummaryText, _advPdSummaryText;
        private CheckBox _autoFindBoxOnStartCheck, _enableShakeBoxCheck;
        private TextBlock _findBoxCoordsText, _findBoxFeedbackText;
        private CheckBox _autoZoomCheck;
        private TextBox _zoomOutStepsBox, _rodSlotBox, _rodFailedCastsBox, _refreshDelayBox;
        private ComboBox _rodSafeguardCombo;
        private Button _testZoomBtn;
        private TextBlock _safeguardFeedbackText, _castSaveFeedbackText, _pdSaveFeedbackText;

        private TextBox _profTargetHexBox, _profBox1HexBox, _profBox2HexBox, _profBox3HexBox, _profTrackHexBox;
        private TextBox _profTolTargetBox, _profTolBoxBox, _profSpeedFpsBox;
        private CheckBox _profContrastCheck, _profDimmingCheck, _profSkipShakeCheck;
        private Button _resetRodAdvBtn;
        private TextBlock _profSaveFeedbackText;

        private CheckBox _autoCastCheck, _dimWatchdogCheck, _autoShakeCheck;
        private TextBox _castHoldBox, _postCatchDelayBox, _noBiteTimeoutBox, _maxCatchTimeoutBox, _castWaitBox;
        private ComboBox _shakeModeCombo, _shakeClickTypeCombo;
        private TextBox _navKeyBox, _enterDelayBox, _navTimeoutBox;
        private TextBox _shakeDelayBox, _shakeClicksBox, _shakeDupBox;
        private TextBox _hkStartBox, _hkOverlayBox, _hkFreezeBox, _hkEmergencyBox;

        private TextBox _kpBox, _kdBox, _dSmoothBox, _deadzoneBox, _minSwitchMsBox, _pdClampBox, _boundaryBox;
        private TextBox _minTargetPxBox, _minBoxPxBox, _lostCooldownBox;
        private TextBox _globalFpsBox, _globalTolBoostBox;
        private CheckBox _globalOverrideFpsCheck, _globalEnhancedTrackingCheck, _enableRodGimmicksCheck;

        private bool _testCastBusy, _testZoomBusy, _labOcrBusy, _hotbarOcrBusy;
        private MacroTelemetry _pendingTelemetry;
        private int _telemetryScheduled;
        private MacroTelemetry _lastRenderedTelemetry;

        private bool _suppressUiEvents;
        private int _disposed;
        private bool IsDisposed { get { return Interlocked.CompareExchange(ref _disposed, 0, 0) != 0; } }

        public FischMacroView(MacroEngine engine, string configPath, MacroTheme initialTheme,
            Func<IntPtr> resolveRobloxHwnd, Action<string> externalLogger)
        {
            _engine = engine;
            _configPath = configPath;
            _resolveRobloxHwnd = resolveRobloxHwnd;
            _externalLogger = externalLogger;
            _theme = initialTheme ?? MacroTheme.CreateDark();
            _cfg = _engine.GetConfigSnapshot();
            _catalog = _engine.GetCatalog().ToList();
            _selectedRod = _engine.GetActiveRodSnapshot();

            // Subscribe Ctrl+V handler ONCE in constructor (never duplicated across theme switches!)
            this.PreviewKeyDown += OnViewPreviewKeyDown;

            BuildVisualTree();
            SyncControlsFromConfig();
            RefreshRodList();
            LoadSelectedRodIntoEditor();
            UpdateOptionalPanelsVisibility();

            _engine.TelemetryUpdated += OnEngineTelemetry;
            _engine.LogMessage += OnEngineLog;
            _engine.RunningStateChanged += OnEngineRunningChanged;
            _engine.AreasAutoUpdated += OnEngineAreasAutoUpdated;

            _hotkeyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(45) };
            _hotkeyTimer.Tick += OnHotkeyPollTick;
            _hotkeyTimer.Start();

            string ocrTag = "unavailable";
            try { ocrTag = RodOcrDetector.GetAvailableLanguageTag() ?? "unavailable"; } catch { }
            AppendLog("FischMacro ready. Profiles: Default UI + " +
                _catalog.Count(r => r.HasCustomUi) + " Custom UIs. OCR: " + ocrTag + ".");
            AppendLog(_engine.StartupNotice);
        }

        public void SetAlwaysOnTop(bool value)
        {
            if (IsDisposed) return;
            _cfg.AlwaysOnTop = value;
            PersistAndApplyConfig();
        }

        public void ApplyTheme(MacroTheme newTheme)
        {
            if (newTheme == null || IsDisposed) return;

            string prevSearch = _rodSearchBox != null ? _rodSearchBox.Text : "";
            int prevEyeIdx = _eyedropperTargetCombo != null ? _eyedropperTargetCombo.SelectedIndex : 0;

            bool hadLab = _labSourceBitmap != null;
            string labTrack = hadLab && _labTrackHexBox != null ? _labTrackHexBox.Text : null;
            string labTarget = hadLab && _labTargetHexBox != null ? _labTargetHexBox.Text : null;
            string labBox1 = hadLab && _labBox1HexBox != null ? _labBox1HexBox.Text : null;
            string labBox2 = hadLab && _labBox2HexBox != null ? _labBox2HexBox.Text : null;
            string labBox3 = hadLab && _labBox3HexBox != null ? _labBox3HexBox.Text : null;
            string labName = hadLab && _labNameBox != null ? _labNameBox.Text : null;
            string labDesc = hadLab && _labDescBox != null ? _labDescBox.Text : null;
            string labTolT = hadLab && _labTolTargetBox != null ? _labTolTargetBox.Text : null;
            string labTolB = hadLab && _labTolBoxBox != null ? _labTolBoxBox.Text : null;
            string labFps = hadLab && _labFpsBox != null ? _labFpsBox.Text : null;
            bool labContrast = hadLab && _labContrastCheck != null && _labContrastCheck.IsChecked == true;
            bool labDim = hadLab && _labDimPreviewToggle != null && _labDimPreviewToggle.IsChecked == true;
            string labStatus = hadLab && _labStatusText != null ? _labStatusText.Text : null;

            _theme = newTheme;
            BuildVisualTree();
            _suppressUiEvents = true;
            try
            {
                if (_rodSearchBox != null) _rodSearchBox.Text = prevSearch ?? "";
                if (_eyedropperTargetCombo != null && prevEyeIdx >= 0 && prevEyeIdx < _eyedropperTargetCombo.Items.Count)
                    _eyedropperTargetCombo.SelectedIndex = prevEyeIdx;
            }
            finally
            {
                _suppressUiEvents = false;
            }
            SyncControlsFromConfig();
            RefreshRodList();
            LoadSelectedRodIntoEditor();
            UpdateOptionalPanelsVisibility();
            if (_cfg.ShowActivityLog) ReplayLogHistoryToBox();
            if (_ocrDetectBtn != null) _ocrDetectBtn.IsEnabled = !_hotbarOcrBusy;
            if (_testCastBtn != null) _testCastBtn.IsEnabled = !_testCastBusy;
            if (_testZoomBtn != null) _testZoomBtn.IsEnabled = !_testZoomBusy;
            if (_labOcrBtn != null) _labOcrBtn.IsEnabled = !_labOcrBusy;
            if (_lastRenderedTelemetry != null) ApplyTelemetryToUi(_lastRenderedTelemetry);

            if (hadLab)
            {
                _suppressUiEvents = true;
                try
                {
                    if (_labTrackHexBox != null && labTrack != null) _labTrackHexBox.Text = labTrack;
                    if (_labTargetHexBox != null && labTarget != null) _labTargetHexBox.Text = labTarget;
                    if (_labBox1HexBox != null && labBox1 != null) _labBox1HexBox.Text = labBox1;
                    if (_labBox2HexBox != null && labBox2 != null) _labBox2HexBox.Text = labBox2;
                    if (_labBox3HexBox != null && labBox3 != null) _labBox3HexBox.Text = labBox3;
                    if (_labNameBox != null && labName != null) _labNameBox.Text = labName;
                    if (_labDescBox != null && labDesc != null) _labDescBox.Text = labDesc;
                    if (_labTolTargetBox != null && labTolT != null) _labTolTargetBox.Text = labTolT;
                    if (_labTolBoxBox != null && labTolB != null) _labTolBoxBox.Text = labTolB;
                    if (_labFpsBox != null && labFps != null) _labFpsBox.Text = labFps;
                    if (_labContrastCheck != null) _labContrastCheck.IsChecked = labContrast;
                    if (_labDimPreviewToggle != null) _labDimPreviewToggle.IsChecked = labDim;
                    if (_labStatusText != null && labStatus != null) _labStatusText.Text = labStatus;
                    if (_labMatchedCatalogRod != null && _labUseMatchedBtn != null)
                    {
                        _labUseMatchedBtn.Content = "Use '" + _labMatchedCatalogRod.Name + "'";
                        _labUseMatchedBtn.Visibility = Visibility.Visible;
                    }
                }
                finally
                {
                    _suppressUiEvents = false;
                }
                RunLiveLabTrackerTest();
            }
        }

        private void OnViewPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (_activeTabIndex == 1 && e.Key == Key.V && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                if (!(Keyboard.FocusedElement is TextBox))
                {
                    PasteFromClipboardToLab();
                    e.Handled = true;
                }
            }
        }

        // =========================================================================
        // VISUAL TREE & HEADER
        // =========================================================================
        private void BuildVisualTree()
        {
            Background = _theme.BgCanvas;
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
            Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = UiFactory.CreateScrollBarStyle(_theme);

            _navTabButtons.Clear();
            _tabViews.Clear();
            _filterButtons.Clear();
            _castPowerPills.Clear();
            _shakeStylePills.Clear();
            _reelFeelPills.Clear();
            _watchdogPills.Clear();

            var root = new Grid { Margin = new Thickness(14, 10, 14, 12) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Command Header
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Integrated Nav + View Toggles
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Optional First-Run Quick Setup Mini-Tutorial
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Body
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Global Optional Monitor & Log

            // --- COMMAND HEADER ---
            var headerCard = new Border
            {
                Background = _theme.BgSurface,
                BorderBrush = _theme.BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(14, 10, 14, 10),
                Margin = new Thickness(0, 0, 0, 8)
            };
            var hdrGrid = new Grid();
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var leftHdr = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var topLine = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            _statusBadge = new Border
            {
                Background = _theme.BgElevated,
                BorderBrush = _theme.BorderStrong,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(999),
                Padding = new Thickness(10, 2, 10, 2),
                Margin = new Thickness(0, 0, 10, 0)
            };
            _statusBadgeText = new TextBlock
            {
                Text = "STOPPED",
                Foreground = _theme.TextSecondary,
                FontWeight = FontWeights.Bold,
                FontSize = 10.5
            };
            _statusBadge.Child = _statusBadgeText;
            topLine.Children.Add(_statusBadge);

            _fpsText = new TextBlock
            {
                Text = "-- FPS",
                Foreground = _theme.TextMuted,
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            topLine.Children.Add(_fpsText);
            leftHdr.Children.Add(topLine);

            _headerDetailText = new TextBlock
            {
                Text = "1) Choose Rod   2) Align Red Box (" + _cfg.ToggleOverlayKey + ")   3) Focus Roblox & Press " + _cfg.StartStopKey,
                Foreground = _theme.TextSecondary,
                FontSize = 11.5,
                Margin = new Thickness(0, 4, 14, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            leftHdr.Children.Add(_headerDetailText);

            Grid.SetColumn(leftHdr, 0);
            hdrGrid.Children.Add(leftHdr);

            var rightBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _startStopBtn = UiFactory.MakeButton(_theme, "Start (" + _cfg.StartStopKey + ")", _theme.GreenBg, _theme.Green, (s, e) => ToggleStartStop());
            _startStopBtn.BorderBrush = _theme.Green;
            _startStopBtn.FontWeight = FontWeights.Bold;
            _startStopBtn.Padding = new Thickness(18, 7, 18, 7);
            _startStopBtn.Margin = new Thickness(0, 0, 8, 0);
            rightBtns.Children.Add(_startStopBtn);

            _overlayBtn = UiFactory.MakeButton(_theme, (_overlaysVisible ? "Lock Boxes (" : "Align Box (") + _cfg.ToggleOverlayKey + ")", _theme.AccentBg, _theme.Accent, (s, e) => ToggleOverlays());
            _overlayBtn.BorderBrush = _theme.Accent;
            _overlayBtn.Padding = new Thickness(12, 7, 12, 7);
            _overlayBtn.Margin = new Thickness(0, 0, 8, 0);
            rightBtns.Children.Add(_overlayBtn);

            _freezeBtn = UiFactory.MakeButton(_theme, "Grab Bar (" + _cfg.FreezeDetectKey + ")", _theme.BgElevated, _theme.Amber, (s, e) => RunFreezeScreenCapture());
            _freezeBtn.BorderBrush = _theme.BorderStrong;
            _freezeBtn.Padding = new Thickness(11, 7, 11, 7);
            rightBtns.Children.Add(_freezeBtn);

            Grid.SetColumn(rightBtns, 1);
            hdrGrid.Children.Add(rightBtns);
            headerCard.Child = hdrGrid;

            Grid.SetRow(headerCard, 0);
            root.Children.Add(headerCard);

            // --- INTEGRATED SLIM NAVIGATION BAR + QUICK VIEW TOGGLES ---
            var navStrip = new Border
            {
                BorderBrush = _theme.BorderSubtle,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(0, 0, 0, 8),
                Margin = new Thickness(0, 0, 0, 10)
            };
            var navGrid = new Grid();
            navGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            navGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var navRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            string[] tabTitles = { "Quick Fish", "Color Lab", "Advanced" };
            for (int i = 0; i < tabTitles.Length; i++)
            {
                int idx = i;
                bool active = (i == _activeTabIndex);
                var btn = UiFactory.MakeButton(_theme, tabTitles[i],
                    active ? _theme.AccentBg : WpfBrushes.Transparent,
                    active ? _theme.Accent : _theme.TextSecondary,
                    (s, e) => SwitchTab(idx), 0, 8);
                btn.BorderBrush = active ? _theme.Accent : WpfBrushes.Transparent;
                btn.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
                btn.Padding = new Thickness(12, 5, 12, 5);
                btn.Margin = new Thickness(0, 0, 6, 0);
                _navTabButtons.Add(btn);
                navRow.Children.Add(btn);
            }
            Grid.SetColumn(navRow, 0);
            navGrid.Children.Add(navRow);

            var viewToggles = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _showMonitorToggle = UiFactory.MakeToggle(_theme, "Live Monitor", _cfg.ShowLivePreview);
            _showMonitorToggle.FontSize = 11.5;
            _showMonitorToggle.Foreground = _theme.TextSecondary;
            _showMonitorToggle.Margin = new Thickness(0, 0, 10, 0);
            _showMonitorToggle.Checked += OnOptionalPanelToggleChanged;
            _showMonitorToggle.Unchecked += OnOptionalPanelToggleChanged;
            viewToggles.Children.Add(_showMonitorToggle);

            _showLogToggle = UiFactory.MakeToggle(_theme, "Activity Log", _cfg.ShowActivityLog);
            _showLogToggle.FontSize = 11.5;
            _showLogToggle.Foreground = _theme.TextSecondary;
            _showLogToggle.Checked += OnOptionalPanelToggleChanged;
            _showLogToggle.Unchecked += OnOptionalPanelToggleChanged;
            viewToggles.Children.Add(_showLogToggle);
            Grid.SetColumn(viewToggles, 1);
            navGrid.Children.Add(viewToggles);

            navStrip.Child = navGrid;
            Grid.SetRow(navStrip, 1);
            root.Children.Add(navStrip);

            // --- FIRST-RUN QUICK SETUP MINI-TUTORIAL (Auto-shown on fresh download, skippable) ---
            _firstRunTutorialCard = BuildFirstRunTutorialCard();
            Grid.SetRow(_firstRunTutorialCard, 2);
            root.Children.Add(_firstRunTutorialCard);

            // --- TAB CONTENT HOST ---
            var contentHost = new Grid();
            _tabViews.Add(BuildQuickFishTab());
            _tabViews.Add(WrapScroll(BuildColorLabTab()));
            _tabViews.Add(WrapScroll(BuildAdvancedTab()));

            for (int i = 0; i < _tabViews.Count; i++)
            {
                _tabViews[i].Visibility = (i == _activeTabIndex) ? Visibility.Visible : Visibility.Collapsed;
                contentHost.Children.Add(_tabViews[i]);
            }

            Grid.SetRow(contentHost, 3);
            root.Children.Add(contentHost);

            // --- GLOBAL OPTIONAL BOTTOM PANELS (Monitor & Log — Visible Across All Tabs) ---
            _bottomPanelsGrid = BuildGlobalBottomPanels();
            Grid.SetRow(_bottomPanelsGrid, 4);
            root.Children.Add(_bottomPanelsGrid);

            Content = root;
            UpdateHeaderHotkeyLabels();
            RefreshFirstRunTutorialCard();
        }

        private Border BuildFirstRunTutorialCard()
        {
            var card = new Border
            {
                Background = _theme.BgSurface,
                BorderBrush = _theme.Accent,
                BorderThickness = new Thickness(1.2),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 9, 12, 9),
                Margin = new Thickness(0, 0, 0, 10),
                Visibility = Visibility.Collapsed
            };

            var stack = new StackPanel();

            // Row 1: Step badge + Title (left) | Skip + Visible X close (right)
            var hdrGrid = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var stepPill = new Border
            {
                Background = _theme.AccentBg,
                BorderBrush = _theme.Accent,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(999),
                Padding = new Thickness(8, 1.5, 8, 1.5),
                Margin = new Thickness(0, 0, 8, 0)
            };
            _tutStepBadgeText = new TextBlock
            {
                Text = "QUICK SETUP · 1/3",
                Foreground = _theme.Accent,
                FontWeight = FontWeights.Bold,
                FontSize = 10
            };
            stepPill.Child = _tutStepBadgeText;
            titleRow.Children.Add(stepPill);

            _tutTitleText = new TextBlock
            {
                Text = "Align Your Rod Box First",
                Foreground = _theme.TextPrimary,
                FontWeight = FontWeights.SemiBold,
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            titleRow.Children.Add(_tutTitleText);
            Grid.SetColumn(titleRow, 0);
            hdrGrid.Children.Add(titleRow);

            var rightHdr = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var skipBtn = UiFactory.MakeButton(_theme, "Skip", WpfBrushes.Transparent, _theme.TextSecondary, (s, e) => DismissFirstRunTutorial(true), 0, 6);
            skipBtn.BorderThickness = new Thickness(0);
            skipBtn.Padding = new Thickness(8, 2, 8, 2);
            skipBtn.FontSize = 11;
            skipBtn.ToolTip = "Skip quick setup tutorial (you can replay it anytime under Advanced → Auto-Find Box Settings).";
            rightHdr.Children.Add(skipBtn);

            var closeBtn = UiFactory.MakeButton(_theme, "✕", _theme.BgElevated, _theme.TextSecondary, (s, e) => DismissFirstRunTutorial(true), 24, 6);
            closeBtn.Padding = new Thickness(0, 1, 0, 1);
            closeBtn.FontSize = 11;
            closeBtn.Margin = new Thickness(4, 0, 0, 0);
            closeBtn.ToolTip = "Close quick setup";
            rightHdr.Children.Add(closeBtn);
            Grid.SetColumn(rightHdr, 1);
            hdrGrid.Children.Add(rightHdr);
            stack.Children.Add(hdrGrid);

            // Row 2: Short clear explanation
            _tutBodyText = new TextBlock
            {
                Foreground = _theme.TextSecondary,
                FontSize = 11.3,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 7)
            };
            stack.Children.Add(_tutBodyText);

            // Row 3: Interactive step action buttons (left) + Back / Next navigation (right)
            var footerGrid = new Grid();
            footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var leftFooter = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            _tutActionButtonsPanel = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            leftFooter.Children.Add(_tutActionButtonsPanel);

            _tutStatusText = new TextBlock
            {
                Foreground = _theme.Green,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 0, 2)
            };
            leftFooter.Children.Add(_tutStatusText);
            Grid.SetColumn(leftFooter, 0);
            footerGrid.Children.Add(leftFooter);

            var navBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _tutBackBtn = UiFactory.MakeButton(_theme, "Back", _theme.BgElevated, _theme.TextPrimary, (s, e) =>
            {
                if (_tutStepIndex > 0) { _tutStepIndex--; RefreshFirstRunTutorialCard(); }
            }, 0, 6);
            _tutBackBtn.Padding = new Thickness(10, 4, 10, 4);
            _tutBackBtn.FontSize = 11;
            _tutBackBtn.Margin = new Thickness(6, 0, 6, 0);
            navBtns.Children.Add(_tutBackBtn);

            _tutNextBtn = UiFactory.MakeButton(_theme, "Next →", _theme.AccentBg, _theme.Accent, (s, e) =>
            {
                if (_tutStepIndex < 2) { _tutStepIndex++; RefreshFirstRunTutorialCard(); }
                else DismissFirstRunTutorial(false);
            }, 0, 6);
            _tutNextBtn.BorderBrush = _theme.Accent;
            _tutNextBtn.Padding = new Thickness(12, 4, 12, 4);
            _tutNextBtn.FontSize = 11;
            navBtns.Children.Add(_tutNextBtn);
            Grid.SetColumn(navBtns, 1);
            footerGrid.Children.Add(navBtns);

            stack.Children.Add(footerGrid);
            card.Child = stack;
            return card;
        }

        private void RefreshFirstRunTutorialCard()
        {
            if (_firstRunTutorialCard == null) return;
            bool show = _tutForceVisible || !_cfg.FirstRunSetupCompleted;
            _firstRunTutorialCard.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (!show) return;

            if (_tutStepIndex < 0) _tutStepIndex = 0;
            if (_tutStepIndex > 2) _tutStepIndex = 2;

            _tutStepBadgeText.Text = string.Format(CultureInfo.InvariantCulture, "QUICK SETUP · {0}/3", _tutStepIndex + 1);
            _tutActionButtonsPanel.Children.Clear();
            _tutStatusText.Text = "";

            if (_tutStepIndex == 0)
            {
                _tutTitleText.Text = "Step 1: Align Your Rod Box First";
                _tutBodyText.Text = string.Format(CultureInfo.InvariantCulture,
                    "Line up the Red Fish Bar Box over Roblox's fishing bar with '{0}' — once locked, it stays saved. You can also click 'Find Box Now' or enable Auto-Find on Start (OFF by default).",
                    _cfg.ToggleOverlayKey);

                var bAlign = UiFactory.MakeButton(_theme, "Align Box (" + _cfg.ToggleOverlayKey + ")", _theme.AccentBg, _theme.Accent, (s, e) => ToggleOverlays(), 0, 6);
                bAlign.BorderBrush = _theme.Accent;
                bAlign.Padding = new Thickness(10, 4, 10, 4);
                bAlign.FontSize = 11;
                bAlign.Margin = new Thickness(0, 0, 6, 2);
                _tutActionButtonsPanel.Children.Add(bAlign);

                var bFind = UiFactory.MakeButton(_theme, "Find Box Now", _theme.BgElevated, _theme.TextPrimary, OnFindBoxNowClick, 0, 6);
                bFind.Padding = new Thickness(10, 4, 10, 4);
                bFind.FontSize = 11;
                bFind.Margin = new Thickness(0, 0, 6, 2);
                _tutActionButtonsPanel.Children.Add(bFind);

                string autoLabel = _cfg.AutoFindBoxOnStart ? "Auto-Find on Start: ON ✓" : "Enable Auto-Find on Start";
                var bAuto = UiFactory.MakeButton(_theme, autoLabel,
                    _cfg.AutoFindBoxOnStart ? _theme.GreenBg : _theme.BgElevated,
                    _cfg.AutoFindBoxOnStart ? _theme.Green : _theme.TextSecondary,
                    (s, e) =>
                    {
                        _cfg.AutoFindBoxOnStart = !_cfg.AutoFindBoxOnStart;
                        PersistAndApplyConfig();
                        SyncControlsFromConfig();
                        RefreshFirstRunTutorialCard();
                    }, 0, 6);
                bAuto.Padding = new Thickness(10, 4, 10, 4);
                bAuto.FontSize = 11;
                bAuto.Margin = new Thickness(0, 0, 6, 2);
                _tutActionButtonsPanel.Children.Add(bAuto);

                if (_tutBoxAlignedHint)
                    _tutStatusText.Text = "✓ Box saved (" + _cfg.FishArea + ")";
            }
            else if (_tutStepIndex == 1)
            {
                _tutTitleText.Text = "Step 2: Choose Your Rod Profile";
                _tutBodyText.Text = "Keep 'Default UI' for standard rods. Using a Custom UI rod (Halibut Harpoon, Stellarwave Melody, Astraeus, etc.)? Click '+ Add Rods...' or auto-detect from your Roblox hotbar.";

                var bAdd = UiFactory.MakeButton(_theme, "+ Add Rods...", _theme.AccentBg, _theme.Accent, OnManageCustomRodsClick, 0, 6);
                bAdd.BorderBrush = _theme.Accent;
                bAdd.Padding = new Thickness(10, 4, 10, 4);
                bAdd.FontSize = 11;
                bAdd.Margin = new Thickness(0, 0, 6, 2);
                _tutActionButtonsPanel.Children.Add(bAdd);

                var bOcr = UiFactory.MakeButton(_theme, "Auto-Detect Rod (OCR)", _theme.BgElevated, _theme.TextPrimary, OnDetectRodOcrClick, 0, 6);
                bOcr.Padding = new Thickness(10, 4, 10, 4);
                bOcr.FontSize = 11;
                bOcr.Margin = new Thickness(0, 0, 6, 2);
                _tutActionButtonsPanel.Children.Add(bOcr);
            }
            else
            {
                _tutTitleText.Text = "Step 3: Focus Roblox & Press " + _cfg.StartStopKey;
                _tutBodyText.Text = string.Format(CultureInfo.InvariantCulture,
                    "Click into Roblox and press {0} (or Start) to begin fishing. Press {1} anytime for instant emergency stop. Toggle Shake Box or Auto-Find anytime in Advanced → Auto-Find Box Settings.",
                    _cfg.StartStopKey, _cfg.EmergencyStopKey);

                var bAdv = UiFactory.MakeButton(_theme, "Open Find Box Settings", _theme.BgElevated, _theme.TextPrimary, (s, e) => SwitchTab(2), 0, 6);
                bAdv.Padding = new Thickness(10, 4, 10, 4);
                bAdv.FontSize = 11;
                bAdv.Margin = new Thickness(0, 0, 6, 2);
                _tutActionButtonsPanel.Children.Add(bAdv);

                var bDone = UiFactory.MakeButton(_theme, "Done — Let's Fish!", _theme.GreenBg, _theme.Green, (s, e) => DismissFirstRunTutorial(false), 0, 6);
                bDone.BorderBrush = _theme.Green;
                bDone.Padding = new Thickness(11, 4, 11, 4);
                bDone.FontSize = 11;
                bDone.Margin = new Thickness(0, 0, 6, 2);
                _tutActionButtonsPanel.Children.Add(bDone);
            }

            _tutBackBtn.Visibility = _tutStepIndex > 0 ? Visibility.Visible : Visibility.Collapsed;
            _tutNextBtn.Content = _tutStepIndex < 2 ? "Next →" : "Finish";
            _tutNextBtn.Background = _tutStepIndex < 2 ? _theme.AccentBg : _theme.GreenBg;
            _tutNextBtn.Foreground = _tutStepIndex < 2 ? _theme.Accent : _theme.Green;
            _tutNextBtn.BorderBrush = _tutStepIndex < 2 ? _theme.Accent : _theme.Green;
        }

        private void DismissFirstRunTutorial(bool skipped)
        {
            _tutForceVisible = false;
            bool needSave = !_cfg.FirstRunSetupCompleted;
            _cfg.FirstRunSetupCompleted = true;
            if (needSave) PersistAndApplyConfig();
            RefreshFirstRunTutorialCard();
            AppendLog(skipped ? "Quick setup skipped (replay anytime in Advanced → Auto-Find Box Settings)." : "Quick setup completed — ready to fish!");
        }

        private void OnReplaySetupGuideClick(object sender, RoutedEventArgs e)
        {
            _tutStepIndex = 0;
            _tutForceVisible = true;
            SwitchTab(0);
            RefreshFirstRunTutorialCard();
        }

        private Grid BuildGlobalBottomPanels()
        {
            var grid = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var liveStack = new StackPanel();
            var liveHdr = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
            _liveTrackerInfoText = new TextBlock { Text = "Waiting for fishing bar...", Foreground = _theme.TextMuted, FontSize = 10.5 };
            DockPanel.SetDock(_liveTrackerInfoText, Dock.Right);
            liveHdr.Children.Add(_liveTrackerInfoText);
            liveHdr.Children.Add(new TextBlock { Text = "Live Tracking Monitor", Foreground = _theme.TextPrimary, FontWeight = FontWeights.SemiBold, FontSize = 11.5 });
            liveStack.Children.Add(liveHdr);

            var liveBorder = new Border
            {
                Background = _theme.BgInput,
                BorderBrush = _theme.BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Height = 46,
                ClipToBounds = true
            };
            _liveTrackerCanvas = new Canvas { Height = 44 };
            liveBorder.Child = _liveTrackerCanvas;
            liveStack.Children.Add(liveBorder);
            _liveMonitorCard = UiFactory.MakeCard(_theme, liveStack, new Thickness(0));
            _liveMonitorCard.Padding = new Thickness(12, 9, 12, 9);

            var logStack = new StackPanel();
            logStack.Children.Add(new TextBlock { Text = "Activity Log", Foreground = _theme.TextPrimary, FontWeight = FontWeights.SemiBold, FontSize = 11.5, Margin = new Thickness(0, 0, 0, 5) });
            _activityLogBox = new TextBox
            {
                IsReadOnly = true,
                IsUndoEnabled = false,
                AcceptsReturn = true,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                TextWrapping = TextWrapping.Wrap,
                Height = 46,
                Background = _theme.BgInput,
                Foreground = _theme.TextSecondary,
                BorderBrush = _theme.BorderSubtle,
                BorderThickness = new Thickness(1),
                FontFamily = new System.Windows.Media.FontFamily("Consolas"),
                FontSize = 10.5,
                Padding = new Thickness(6, 4, 6, 4)
            };
            logStack.Children.Add(_activityLogBox);
            _activityLogCard = UiFactory.MakeCard(_theme, logStack, new Thickness(0));
            _activityLogCard.Padding = new Thickness(12, 9, 12, 9);

            grid.Children.Add(_liveMonitorCard);
            grid.Children.Add(_activityLogCard);
            return grid;
        }

        private void SwitchTab(int index)
        {
            if (index < 0 || index >= _tabViews.Count) return;
            _activeTabIndex = index;
            for (int i = 0; i < _tabViews.Count; i++)
            {
                _tabViews[i].Visibility = (i == index) ? Visibility.Visible : Visibility.Collapsed;
                if (i < _navTabButtons.Count)
                {
                    bool active = (i == index);
                    _navTabButtons[i].Background = active ? _theme.AccentBg : WpfBrushes.Transparent;
                    _navTabButtons[i].Foreground = active ? _theme.Accent : _theme.TextSecondary;
                    _navTabButtons[i].BorderBrush = active ? _theme.Accent : WpfBrushes.Transparent;
                    _navTabButtons[i].FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
                }
            }
            if (index == 0) RenderBarPreviewCanvas();
        }

        private ScrollViewer WrapScroll(UIElement child)
        {
            return new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = child,
                Padding = new Thickness(0, 0, 4, 0)
            };
        }

        // =========================================================================
        // TAB 1: QUICK FISH (ZERO-CLUTTER 2-COLUMN WORKSPACE)
        // =========================================================================
        private UIElement BuildQuickFishTab()
        {
            // --- MAIN 2-COLUMN AREA ---
            var topGrid = new Grid();
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(228) });
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // LEFT: STEP 1 — ROD PICKER + OCR
            var listDock = new DockPanel();

            var ocrBox = new StackPanel { Margin = new Thickness(0, 9, 0, 0) };
            _ocrDetectBtn = UiFactory.MakeButton(_theme, "Auto-Detect Rod (OCR)", _theme.AccentBg, _theme.Accent, OnDetectRodOcrClick);
            _ocrDetectBtn.BorderBrush = _theme.Accent;
            _ocrDetectBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            _ocrDetectBtn.Padding = new Thickness(10, 7, 10, 7);
            ocrBox.Children.Add(_ocrDetectBtn);

            _ocrStatusText = new TextBlock
            {
                Text = "Reads equipped rod name from Roblox hotbar.",
                Foreground = _theme.TextMuted,
                FontSize = 10.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(2, 4, 2, 0)
            };
            ocrBox.Children.Add(_ocrStatusText);
            DockPanel.SetDock(ocrBox, Dock.Bottom);
            listDock.Children.Add(ocrBox);

            var searchArea = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            var rodHdrRow = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            _manageRodsBtn = UiFactory.MakeButton(_theme, "Choose...", _theme.BgElevated, _theme.TextSecondary, OnManageCustomRodsClick, 0, 6);
            _manageRodsBtn.Padding = new Thickness(8, 2, 8, 2);
            _manageRodsBtn.FontSize = 10.5;
            _manageRodsBtn.ToolTip = "Choose exactly which Custom UI rods are displayed in this list";
            DockPanel.SetDock(_manageRodsBtn, Dock.Right);
            rodHdrRow.Children.Add(_manageRodsBtn);
            rodHdrRow.Children.Add(UiFactory.MakeSectionEyebrow(_theme, "STEP 1 · CHOOSE ROD", new Thickness(0, 2, 0, 0)));
            searchArea.Children.Add(rodHdrRow);

            searchArea.Children.Add(UiFactory.MakeSearchInput(_theme, "Search visible rods...", out _rodSearchBox));
            _rodSearchBox.ToolTip = "Filter Default UI or any Custom UI rod by name";
            _rodSearchBox.TextChanged += (s, e) => RefreshRodList();

            var filterGrid = new Grid { Margin = new Thickness(0, 7, 0, 0) };
            filterGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            filterGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
            filterGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            filterGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
            filterGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            AddFilterPillGrid(filterGrid, 0, "All", "All");
            AddFilterPillGrid(filterGrid, 2, "Custom UI", "CustomUi");
            AddFilterPillGrid(filterGrid, 4, "Mine", "User");
            searchArea.Children.Add(filterGrid);

            DockPanel.SetDock(searchArea, Dock.Top);
            listDock.Children.Add(searchArea);

            _rodListBox = new ListBox
            {
                Background = _theme.BgInput,
                Foreground = _theme.TextPrimary,
                BorderBrush = _theme.BorderSubtle,
                BorderThickness = new Thickness(1),
                ItemContainerStyle = UiFactory.CreateListBoxItemStyle(_theme),
                FontSize = 12,
                Padding = new Thickness(2)
            };
            ScrollViewer.SetHorizontalScrollBarVisibility(_rodListBox, ScrollBarVisibility.Disabled);
            _rodListBox.SelectionChanged += OnRodSelectionChanged;
            listDock.Children.Add(_rodListBox);

            var leftCard = UiFactory.MakeCard(_theme, listDock, new Thickness(0));
            leftCard.Padding = new Thickness(13, 12, 13, 12);
            Grid.SetColumn(leftCard, 0);
            topGrid.Children.Add(leftCard);

            // RIGHT: ACTIVE ROD PROFILE + STEP 2 FISHING SETTINGS
            var rightScroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            var rightStack = new StackPanel();

            // --- CARD A: ACTIVE ROD + LIVE COLOR LEGEND + ACTIONS ---
            var rodCardInner = new StackPanel();

            var titleRow = new DockPanel { Margin = new Thickness(0, 0, 0, 3) };
            _resetRodQuickBtn = UiFactory.MakeButton(_theme, "Reset", WpfBrushes.Transparent, _theme.TextMuted, OnResetInlineProfileClick, 0, 6);
            _resetRodQuickBtn.BorderBrush = _theme.BorderSubtle;
            _resetRodQuickBtn.Padding = new Thickness(9, 3, 9, 3);
            _resetRodQuickBtn.FontSize = 11;
            _resetRodQuickBtn.Margin = new Thickness(8, 0, 0, 0);
            _resetRodQuickBtn.ToolTip = "Restore built-in colors & settings for this rod";
            DockPanel.SetDock(_resetRodQuickBtn, Dock.Right);
            titleRow.Children.Add(_resetRodQuickBtn);

            _rodBadgeBorder = new Border
            {
                Background = _theme.AccentBg,
                CornerRadius = new CornerRadius(999),
                Padding = new Thickness(9, 2, 9, 2),
                VerticalAlignment = VerticalAlignment.Center
            };
            _rodBadgeText = new TextBlock { Text = "Default", Foreground = _theme.Accent, FontSize = 10.5, FontWeight = FontWeights.SemiBold };
            _rodBadgeBorder.Child = _rodBadgeText;
            DockPanel.SetDock(_rodBadgeBorder, Dock.Right);
            titleRow.Children.Add(_rodBadgeBorder);

            _rodTitleText = new TextBlock
            {
                Text = RodProfile.DefaultUiName,
                Foreground = _theme.TextPrimary,
                FontSize = 15.5,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            titleRow.Children.Add(_rodTitleText);
            rodCardInner.Children.Add(titleRow);

            _rodDescriptionText = new TextBlock
            {
                Foreground = _theme.TextSecondary,
                FontSize = 11.2,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxHeight = 32,
                Margin = new Thickness(0, 0, 0, 8)
            };
            rodCardInner.Children.Add(_rodDescriptionText);

            // Bar Preview + Inline Color Legend Container
            var previewBox = new Border
            {
                Background = _theme.BgInput,
                BorderBrush = _theme.BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 0, 0, 9)
            };
            var previewInner = new StackPanel();
            _barPreviewCanvas = new Canvas { Height = 30, ClipToBounds = true };
            _barPreviewCanvas.SizeChanged += (s, e) => RenderBarPreviewCanvas();
            previewInner.Children.Add(_barPreviewCanvas);

            var legendRow = new DockPanel { Margin = new Thickness(2, 5, 2, 0) };
            _barLegendFpsTxt = new TextBlock
            {
                Text = "90 FPS",
                Foreground = _theme.Accent,
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(_barLegendFpsTxt, Dock.Right);
            legendRow.Children.Add(_barLegendFpsTxt);

            var swatchesWrap = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            swatchesWrap.Children.Add(MakeLegendSwatchItem("Track", out _barLegendTrackSw, out _barLegendTrackTxt));
            swatchesWrap.Children.Add(MakeLegendSwatchItem("Control Bar", out _barLegendBoxSw, out _barLegendBoxTxt));
            swatchesWrap.Children.Add(MakeLegendSwatchItem("Fish Line", out _barLegendTargetSw, out _barLegendTargetTxt));
            legendRow.Children.Add(swatchesWrap);
            previewInner.Children.Add(legendRow);
            previewBox.Child = previewInner;
            rodCardInner.Children.Add(previewBox);

            // Two clearly separated action groups: Calibrate (left) vs Verify (right)
            var actionBar = new Grid();
            actionBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            actionBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var calGroup = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            var pickLineBtn = UiFactory.MakeButton(_theme, "Pick Fish Line", _theme.BgElevated, _theme.TextPrimary, (s, e) => PickQuickAnchorColor(true), 0, 7);
            pickLineBtn.Padding = new Thickness(11, 5, 11, 5);
            pickLineBtn.FontSize = 11.5;
            pickLineBtn.ToolTip = "Point your mouse directly at the moving fish line in Roblox and left-click.";
            pickLineBtn.Margin = new Thickness(0, 0, 7, 4);
            calGroup.Children.Add(pickLineBtn);

            var pickBarBtn = UiFactory.MakeButton(_theme, "Pick Bar Color", _theme.BgElevated, _theme.TextPrimary, (s, e) => PickQuickAnchorColor(false), 0, 7);
            pickBarBtn.Padding = new Thickness(11, 5, 11, 5);
            pickBarBtn.FontSize = 11.5;
            pickBarBtn.ToolTip = "Point your mouse directly at your sliding control bar in Roblox and left-click.";
            pickBarBtn.Margin = new Thickness(0, 0, 0, 4);
            calGroup.Children.Add(pickBarBtn);
            Grid.SetColumn(calGroup, 0);
            actionBar.Children.Add(calGroup);

            var testGroup = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var testAreaBtn = UiFactory.MakeButton(_theme, "Test Box", _theme.AccentBg, _theme.Accent, OnTestFishAreaClick, 0, 7);
            testAreaBtn.BorderBrush = _theme.Accent;
            testAreaBtn.Padding = new Thickness(11, 5, 11, 5);
            testAreaBtn.FontSize = 11.5;
            testAreaBtn.ToolTip = "Checks right now if your Red Fish Box is clean in IDLE or detects the fishing bar.";
            testAreaBtn.Margin = new Thickness(0, 0, 7, 0);
            testGroup.Children.Add(testAreaBtn);

            _testCastBtn = UiFactory.MakeButton(_theme, "Test Cast", _theme.GreenBg, _theme.Green, OnTestCastClick, 0, 7);
            _testCastBtn.BorderBrush = _theme.Green;
            _testCastBtn.Padding = new Thickness(11, 5, 11, 5);
            _testCastBtn.FontSize = 11.5;
            _testCastBtn.ToolTip = "Focuses Roblox and runs 1 real cast hold to verify left-click holding works.";
            testGroup.Children.Add(_testCastBtn);
            Grid.SetColumn(testGroup, 1);
            actionBar.Children.Add(testGroup);

            rodCardInner.Children.Add(actionBar);

            _quickFeedbackText = new TextBlock
            {
                Text = "Auto-adapts to dimming, glow auras, and red/blue slash VFX.",
                Foreground = _theme.TextMuted,
                FontSize = 10.8,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 6, 0, 0)
            };
            rodCardInner.Children.Add(_quickFeedbackText);

            var rodCard = UiFactory.MakeCard(_theme, rodCardInner, new Thickness(0, 0, 0, 8));
            rodCard.Padding = new Thickness(14, 10, 14, 9);
            rightStack.Children.Add(rodCard);

            // --- CARD B: STEP 2 — FISHING CONTROLS (CLEAN ALIGNED ROWS, ZERO SCROLL!) ---
            var easyCardInner = new StackPanel();
            easyCardInner.Children.Add(UiFactory.MakeSectionEyebrow(_theme, "STEP 2 · FISHING SETTINGS", new Thickness(0, 0, 0, 5)));

            // 1. Auto-Cast
            _quickAutoCastToggle = UiFactory.MakeToggle(_theme, "Enabled", _cfg.AutoCast);
            _quickAutoCastToggle.Checked += OnQuickAutoCastChanged;
            _quickAutoCastToggle.Unchecked += OnQuickAutoCastChanged;
            easyCardInner.Children.Add(MakeQuickControlRow("Auto-Cast", "Auto-recasts after each catch finishes", _quickAutoCastToggle, true));

            // Ultra Fast Catch: sets the cast hold and Auto-Reel itself, so Cast Power and Shake Mode are locked while it is on
            _quickUltraFastToggle = UiFactory.MakeToggle(_theme, "Enabled", _cfg.UltraFastCatch);
            _quickUltraFastToggle.ToolTip = "Casts with a very short hold as soon as the last fish is done. Cast Power and Shake Mode (Auto-Reel) are set for you. Stand close to the water: short casts do not fly far.";
            _quickUltraFastToggle.Checked += OnQuickUltraFastChanged;
            _quickUltraFastToggle.Unchecked += OnQuickUltraFastChanged;
            easyCardInner.Children.Add(MakeQuickControlRow("Ultra Fast Catch", "Sets cast & Auto-Reel", _quickUltraFastToggle, true));

            // 2. Cast Power
            var castPills = _quickCastPanel = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            AddSegmentedPill(castPills, _castPowerPills, "Fast (0.75s)", () => ApplyQuickCastPower(0.75));
            AddSegmentedPill(castPills, _castPowerPills, "Balanced (0.95s)", () => ApplyQuickCastPower(0.95));
            AddSegmentedPill(castPills, _castPowerPills, "Perfect (1.30s)", () => ApplyQuickCastPower(1.30));
            easyCardInner.Children.Add(MakeQuickControlRow("Cast Power", "Left-click hold duration when casting", castPills, true));

            // 3. Shake Mode
            var shakePills = _quickShakePanel = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            AddSegmentedPill(shakePills, _shakeStylePills, "Auto-Reel", () => ApplyQuickShakeStyle(ShakeMode.NoShake));
            AddSegmentedPill(shakePills, _shakeStylePills, "Nav (\\ + Enter)", () => ApplyQuickShakeStyle(ShakeMode.Navigation));
            AddSegmentedPill(shakePills, _shakeStylePills, "Click Shake", () => ApplyQuickShakeStyle(ShakeMode.Click));
            easyCardInner.Children.Add(MakeQuickControlRow("Shake Mode", "Auto-Reel (instant) or Nav (normal)", shakePills, true));

            // 4. Reeling Feel
            var feelPills = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            AddSegmentedPill(feelPills, _reelFeelPills, "Calm", () => ApplyQuickReelFeel(0));
            AddSegmentedPill(feelPills, _reelFeelPills, "Balanced", () => ApplyQuickReelFeel(1));
            AddSegmentedPill(feelPills, _reelFeelPills, "Fast Fish", () => ApplyQuickReelFeel(2));
            easyCardInner.Children.Add(MakeQuickControlRow("Reeling Feel", "Kinetic-energy center-lock (all rods)", feelPills, true));

            // 5. Recast Fallback
            var wdPills = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            AddSegmentedPill(wdPills, _watchdogPills, "5s", () => ApplyQuickWatchdog(5.0));
            AddSegmentedPill(wdPills, _watchdogPills, "7.5s (Best)", () => ApplyQuickWatchdog(7.5));
            AddSegmentedPill(wdPills, _watchdogPills, "10s", () => ApplyQuickWatchdog(10.0));
            easyCardInner.Children.Add(MakeQuickControlRow("Recast Fallback", "Recasts if no bar appears in time", wdPills, false));

            var easyCard = UiFactory.MakeCard(_theme, easyCardInner, new Thickness(0));
            easyCard.Padding = new Thickness(14, 10, 14, 9);
            rightStack.Children.Add(easyCard);
            rightScroll.Content = rightStack;

            Grid.SetColumn(rightScroll, 2);
            topGrid.Children.Add(rightScroll);

            return topGrid;
        }

        private StackPanel MakeLegendSwatchItem(string label, out Border swatch, out TextBlock hexTxt)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
            swatch = new Border
            {
                Width = 10,
                Height = 10,
                CornerRadius = new CornerRadius(3),
                Background = _theme.BgElevated,
                BorderBrush = _theme.BorderStrong,
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 5, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            sp.Children.Add(swatch);
            sp.Children.Add(new TextBlock
            {
                Text = label + " ",
                Foreground = _theme.TextMuted,
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center
            });
            hexTxt = new TextBlock
            {
                Text = "#------",
                Foreground = _theme.TextSecondary,
                FontFamily = new System.Windows.Media.FontFamily("Consolas"),
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            sp.Children.Add(hexTxt);
            return sp;
        }

        private UIElement MakeQuickControlRow(string title, string desc, UIElement control, bool bottomDivider)
        {
            var outer = new Border
            {
                BorderBrush = _theme.BorderSubtle,
                BorderThickness = new Thickness(0, 0, 0, bottomDivider ? 1 : 0),
                Padding = new Thickness(0, 4, 0, bottomDivider ? 5 : 1)
            };

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(168) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            left.Children.Add(new TextBlock
            {
                Text = title,
                Foreground = _theme.TextPrimary,
                FontWeight = FontWeights.SemiBold,
                FontSize = 12.2
            });
            if (!string.IsNullOrWhiteSpace(desc))
            {
                left.Children.Add(new TextBlock
                {
                    Text = desc,
                    Foreground = _theme.TextMuted,
                    FontSize = 10.3,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 1, 0, 0)
                });
            }
            Grid.SetColumn(left, 0);
            row.Children.Add(left);

            var fe = control as FrameworkElement;
            if (fe != null) fe.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(control, 1);
            row.Children.Add(control);

            outer.Child = row;
            return outer;
        }

        private void AddSegmentedPill(Panel parent, List<Button> group, string label, Action onClick)
        {
            var btn = UiFactory.MakeButton(_theme, label, _theme.BgElevated, _theme.TextSecondary, (s, e) => onClick(), 0, 6);
            btn.Padding = new Thickness(10, 4, 10, 4);
            btn.FontSize = 11.2;
            btn.Margin = new Thickness(0, 0, 6, 2);
            group.Add(btn);
            parent.Children.Add(btn);
        }

        private void HighlightSegmentedPill(List<Button> group, int activeIndex)
        {
            for (int i = 0; i < group.Count; i++)
            {
                bool active = (i == activeIndex);
                group[i].Background = active ? _theme.AccentBg : _theme.BgElevated;
                group[i].Foreground = active ? _theme.Accent : _theme.TextSecondary;
                group[i].BorderBrush = active ? _theme.Accent : _theme.BorderSubtle;
                group[i].FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            }
        }

        private void AddFilterPillGrid(Grid grid, int col, string label, string mode)
        {
            bool active = _rodFilterMode == mode;
            var btn = UiFactory.MakeButton(_theme, label, active ? _theme.AccentBg : _theme.BgElevated, active ? _theme.Accent : _theme.TextSecondary, (s, e) =>
            {
                _rodFilterMode = mode;
                foreach (var kv in _filterButtons)
                {
                    bool on = kv.Key == mode;
                    kv.Value.Background = on ? _theme.AccentBg : _theme.BgElevated;
                    kv.Value.Foreground = on ? _theme.Accent : _theme.TextSecondary;
                    kv.Value.BorderBrush = on ? _theme.Accent : _theme.BorderSubtle;
                    kv.Value.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
                }
                RefreshRodList();
            }, 0, 6);
            btn.BorderBrush = active ? _theme.Accent : _theme.BorderSubtle;
            btn.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            btn.Padding = new Thickness(6, 4, 6, 4);
            btn.FontSize = 11;
            btn.HorizontalAlignment = HorizontalAlignment.Stretch;
            Grid.SetColumn(btn, col);
            _filterButtons[mode] = btn;
            grid.Children.Add(btn);
        }

        // =========================================================================
        // TAB 2: COLOR LAB (F9) — LIVE TRACKER VERIFICATION & PRECISION EXTRACTOR
        // =========================================================================
        private UIElement BuildColorLabTab()
        {
            var stack = new StackPanel();

            var topStack = new StackPanel();

            // Row 1: Title + Subtitle on left, green Matched Rod shortcut on right (zero clipping!)
            var labHdr = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
            _labUseMatchedBtn = UiFactory.MakeButton(_theme, "Use Matched Rod", _theme.GreenBg, _theme.Green, OnLabUseMatchedClick, 0, 7);
            _labUseMatchedBtn.BorderBrush = _theme.Green;
            _labUseMatchedBtn.Padding = new Thickness(11, 5, 11, 5);
            _labUseMatchedBtn.FontSize = 11.2;
            _labUseMatchedBtn.VerticalAlignment = VerticalAlignment.Center;
            _labUseMatchedBtn.Visibility = Visibility.Collapsed;
            DockPanel.SetDock(_labUseMatchedBtn, Dock.Right);
            labHdr.Children.Add(_labUseMatchedBtn);

            var labTitles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            labTitles.Children.Add(UiFactory.MakeSectionEyebrow(_theme, "STEP 1 · CAPTURE & LIVE TRACKER TEST", new Thickness(0, 0, 0, 2)));
            _labSubtitleText = new TextBlock
            {
                Text = "Align the red box with " + _cfg.ToggleOverlayKey + ". Use Burst while the fish moves to compare colors across nine frames.",
                Foreground = _theme.TextSecondary,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap
            };
            labTitles.Children.Add(_labSubtitleText);
            labHdr.Children.Add(labTitles);
            topStack.Children.Add(labHdr);

            // Row 2: Dedicated action toolbar (never collides with header text!)
            var btnRow = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 8) };

            _labFreezeBtn = UiFactory.MakeButton(_theme, "Freeze & Crop (" + _cfg.FreezeDetectKey + ")", _theme.AmberBg, _theme.Amber, (s, e) => RunFreezeScreenCapture(), 0, 7);
            _labFreezeBtn.BorderBrush = _theme.Amber;
            _labFreezeBtn.Padding = new Thickness(10, 5, 10, 5);
            _labFreezeBtn.FontSize = 11.2;
            _labFreezeBtn.Margin = new Thickness(0, 0, 6, 4);
            btnRow.Children.Add(_labFreezeBtn);

            var bSnapBox = UiFactory.MakeButton(_theme, "Snap Red Box", _theme.BgElevated, _theme.TextPrimary, OnLabSnapFishAreaClick, 0, 7);
            bSnapBox.Padding = new Thickness(10, 5, 10, 5);
            bSnapBox.FontSize = 11.2;
            bSnapBox.ToolTip = "Instantly captures your calibrated Red Fish Box area straight into Color Lab";
            bSnapBox.Margin = new Thickness(0, 0, 6, 4);
            btnRow.Children.Add(bSnapBox);
            var burst = UiFactory.MakeButton(_theme, "Burst · Auto", _theme.AccentBg, _theme.Accent, CaptureLabBurst, 0, 7);
            burst.ToolTip = "Compare palettes on 9 frames from your visible Red Fish Box while the fish moves.";
            burst.Margin = new Thickness(0, 0, 6, 4);
            burst.Padding = new Thickness(10, 5, 10, 5);
            btnRow.Children.Add(burst);

            var bPaste = UiFactory.MakeButton(_theme, "Paste (Ctrl+V)", _theme.AccentBg, _theme.Accent, (s, e) => PasteFromClipboardToLab(), 0, 7);
            bPaste.BorderBrush = _theme.Accent;
            bPaste.Padding = new Thickness(10, 5, 10, 5);
            bPaste.FontSize = 11.2;
            bPaste.Margin = new Thickness(0, 0, 6, 4);
            btnRow.Children.Add(bPaste);

            var bOpen = UiFactory.MakeButton(_theme, "Open PNG...", _theme.BgElevated, _theme.TextPrimary, OnOpenImageToLabClick, 0, 7);
            bOpen.Padding = new Thickness(10, 5, 10, 5);
            bOpen.FontSize = 11.2;
            bOpen.Margin = new Thickness(0, 0, 6, 4);
            btnRow.Children.Add(bOpen);

            _labOcrBtn = UiFactory.MakeButton(_theme, "OCR Name", _theme.BgElevated, _theme.TextPrimary, OnLabOcrImageClick, 0, 7);
            _labOcrBtn.Padding = new Thickness(10, 5, 10, 5);
            _labOcrBtn.FontSize = 11.2;
            _labOcrBtn.Margin = new Thickness(0, 0, 6, 4);
            btnRow.Children.Add(_labOcrBtn);

            var bReAuto = UiFactory.MakeButton(_theme, "Re-Auto", _theme.BgElevated, _theme.TextSecondary, OnLabReAutoAnalyzeClick, 0, 7);
            bReAuto.Padding = new Thickness(10, 5, 10, 5);
            bReAuto.FontSize = 11.2;
            bReAuto.Margin = new Thickness(0, 0, 0, 4);
            bReAuto.ToolTip = "Re-run automatic Track, Bar & Fish Line extraction on the current screenshot";
            btnRow.Children.Add(bReAuto);

            topStack.Children.Add(btnRow);

            // Image canvas with friendly centered empty-state prompt
            var imgBorder = new Border
            {
                Background = _theme.BgInput,
                BorderBrush = _theme.BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Height = 142,
                Margin = new Thickness(0, 0, 0, 7),
                ClipToBounds = true
            };
            var imgHost = new Grid();
            _labEmptyStatePanel = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false };
            _labEmptyStatePanel.Children.Add(new TextBlock
            {
                Text = "No Bar Screenshot Loaded Yet",
                Foreground = _theme.TextSecondary,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            _labEmptyHintText = new TextBlock
            {
                Text = "Press " + _cfg.FreezeDetectKey + " mid-minigame, click Snap Red Box, or press Ctrl+V to paste a bar screenshot.",
                Foreground = _theme.TextMuted,
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 4, 0, 0)
            };
            _labEmptyStatePanel.Children.Add(_labEmptyHintText);
            imgHost.Children.Add(_labEmptyStatePanel);

            _labPreviewImage = new System.Windows.Controls.Image
            {
                Stretch = Stretch.Uniform,
                Cursor = Cursors.Cross,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            _labPreviewImage.MouseLeftButtonDown += OnLabImageClickEyedropper;
            _labPreviewImage.MouseMove += OnLabImageHoverEyedropper;
            imgHost.Children.Add(_labPreviewImage);
            imgBorder.Child = imgHost;
            topStack.Children.Add(imgBorder);

            // Live Tracker Verification Diagnostics Banner (updates in real time on every color/tol edit!)
            _labLiveBadgeBorder = new Border
            {
                Background = _theme.BgElevated,
                BorderBrush = _theme.BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(10, 5, 10, 5),
                Margin = new Thickness(0, 0, 0, 7)
            };
            var liveRow = new StackPanel();
            _labStatusText = new TextBlock
            {
                Text = "Green box = Control Bar lock · Red line = Fish Line lock",
                Foreground = _theme.TextMuted,
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            liveRow.Children.Add(_labStatusText);

            _labLiveBadgeText = new TextBlock
            {
                Text = "Live Tracker Test: Waiting for screenshot...",
                Foreground = _theme.TextSecondary,
                FontWeight = FontWeights.SemiBold,
                FontSize = 11.2,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            liveRow.Children.Add(_labLiveBadgeText);
            _labLiveBadgeBorder.Child = liveRow;
            topStack.Children.Add(_labLiveBadgeBorder);

            // Eyedropper selector + hover pixel readout + Simulated 45% Dim Toggle
            var eyeBar = new DockPanel();
            _labDimPreviewToggle = UiFactory.MakeToggle(_theme, "Simulate 45% Dimmed Bar", false);
            _labDimPreviewToggle.FontSize = 11.2;
            _labDimPreviewToggle.Foreground = _theme.TextSecondary;
            _labDimPreviewToggle.ToolTip = "Previews how the real FishingTracker locks onto this bar when it dims off-target";
            _labDimPreviewToggle.Checked += (s, e) => RefreshLabPreviewImage();
            _labDimPreviewToggle.Unchecked += (s, e) => RefreshLabPreviewImage();
            DockPanel.SetDock(_labDimPreviewToggle, Dock.Right);
            eyeBar.Children.Add(_labDimPreviewToggle);

            var eyeRow = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            eyeRow.Children.Add(new TextBlock { Text = "Click image to pick:", Foreground = _theme.TextSecondary, FontSize = 11.2, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 2) });
            _eyedropperTargetCombo = UiFactory.MakeComboBox(_theme, 154);
            _eyedropperTargetCombo.Margin = new Thickness(0, 0, 0, 2);
            _eyedropperTargetCombo.Items.Add("Target Line (Fish)");
            _eyedropperTargetCombo.Items.Add("Control Bar Color 1");
            _eyedropperTargetCombo.Items.Add("Control Bar Color 2");
            _eyedropperTargetCombo.Items.Add("Control Bar Color 3");
            _eyedropperTargetCombo.Items.Add("Track Background");
            _eyedropperTargetCombo.SelectedIndex = 0;
            eyeRow.Children.Add(_eyedropperTargetCombo);

            _labHoverSwatch = new Border
            {
                Width = 18,
                Height = 18,
                CornerRadius = new CornerRadius(4),
                Background = _theme.BgElevated,
                BorderBrush = _theme.BorderStrong,
                BorderThickness = new Thickness(1),
                Margin = new Thickness(10, 0, 6, 2)
            };
            eyeRow.Children.Add(_labHoverSwatch);
            _labHoverText = new TextBlock { Text = "Hover image to inspect RGB", Foreground = _theme.TextMuted, FontSize = 11, FontFamily = new System.Windows.Media.FontFamily("Consolas"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 2) };
            eyeRow.Children.Add(_labHoverText);
            eyeBar.Children.Add(eyeRow);
            topStack.Children.Add(eyeBar);

            var labTopCard = UiFactory.MakeCard(_theme, topStack, new Thickness(0, 0, 0, 10));
            labTopCard.Padding = new Thickness(14, 11, 14, 10);
            stack.Children.Add(labTopCard);

            // Bottom Card: Proportional 2-Column Side-by-Side (Left: Name, Tolerances & Actions; Right: 5 Clean Color Rows)
            var bottomInner = new StackPanel();
            bottomInner.Children.Add(UiFactory.MakeSectionEyebrow(_theme, "STEP 2 · FINE-TUNE COLORS, TOLERANCES & SAVE", new Thickness(0, 0, 0, 7)));

            var saveCols = new Grid();
            saveCols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.05, GridUnitType.Star) });
            saveCols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            saveCols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var leftForm = new StackPanel();
            var nameGrid = new Grid { Margin = new Thickness(0, 0, 0, 7) };
            nameGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            nameGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            nameGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var nameCol = new StackPanel();
            nameCol.Children.Add(new TextBlock { Text = "Rod Profile Name", Foreground = _theme.TextSecondary, FontSize = 10.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 2) });
            _labNameBox = UiFactory.MakeTextBox(_theme, "My Custom Rod", double.NaN);
            _labNameBox.HorizontalAlignment = HorizontalAlignment.Stretch;
            nameCol.Children.Add(_labNameBox);
            Grid.SetColumn(nameCol, 0);
            nameGrid.Children.Add(nameCol);

            var noteCol = new StackPanel();
            noteCol.Children.Add(new TextBlock { Text = "Note (Optional)", Foreground = _theme.TextSecondary, FontSize = 10.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 2) });
            _labDescBox = UiFactory.MakeTextBox(_theme, "Color Lab profile", double.NaN);
            _labDescBox.HorizontalAlignment = HorizontalAlignment.Stretch;
            noteCol.Children.Add(_labDescBox);
            Grid.SetColumn(noteCol, 2);
            nameGrid.Children.Add(noteCol);
            leftForm.Children.Add(nameGrid);

            // Live Tolerance + Scan FPS + Contrast Fallback strip
            var tuneRow = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 7) };
            _labTolTargetBox = UiFactory.MakeTextBox(_theme, "18", 46);
            _labTolTargetBox.TextChanged += (s, e) => { if (!_suppressUiEvents) RunLiveLabTrackerTest(); };
            _labTolBoxBox = UiFactory.MakeTextBox(_theme, "18", 46);
            _labTolBoxBox.TextChanged += (s, e) => { if (!_suppressUiEvents) RunLiveLabTrackerTest(); };
            _labFpsBox = UiFactory.MakeTextBox(_theme, "90", 48);

            AddMiniField(tuneRow, "Line Tol", _labTolTargetBox);
            AddMiniField(tuneRow, "Bar Tol", _labTolBoxBox);
            AddMiniField(tuneRow, "FPS", _labFpsBox);

            _labContrastCheck = UiFactory.MakeToggle(_theme, "Contrast", true);
            _labContrastCheck.FontSize = 11;
            _labContrastCheck.Margin = new Thickness(4, 12, 0, 4);
            _labContrastCheck.ToolTip = "Enable adaptive median contrast fallback for dimmed bars & slash auras";
            _labContrastCheck.Checked += (s, e) => { if (!_suppressUiEvents) RunLiveLabTrackerTest(); };
            _labContrastCheck.Unchecked += (s, e) => { if (!_suppressUiEvents) RunLiveLabTrackerTest(); };
            tuneRow.Children.Add(_labContrastCheck);
            leftForm.Children.Add(tuneRow);

            var saveRow = new WrapPanel();
            var saveBtn = UiFactory.MakeButton(_theme, "Save New", _theme.GreenBg, _theme.Green, OnLabSaveProfileClick, 0, 7);
            saveBtn.BorderBrush = _theme.Green;
            saveBtn.Padding = new Thickness(11, 6, 11, 6);
            saveBtn.FontSize = 11.2;
            saveBtn.Margin = new Thickness(0, 0, 6, 4);
            saveRow.Children.Add(saveBtn);

            var applyActiveBtn = UiFactory.MakeButton(_theme, "Apply to Active", _theme.AccentBg, _theme.Accent, OnLabApplyToActiveRodClick, 0, 7);
            applyActiveBtn.BorderBrush = _theme.Accent;
            applyActiveBtn.Padding = new Thickness(10, 6, 10, 6);
            applyActiveBtn.FontSize = 11.2;
            applyActiveBtn.ToolTip = "Saves these extracted colors & tolerances onto your currently selected rod";
            applyActiveBtn.Margin = new Thickness(0, 0, 6, 4);
            saveRow.Children.Add(applyActiveBtn);
            _labApply = applyActiveBtn;
            _labSave = saveBtn;
            _labApply.IsEnabled = _labSave.IsEnabled = false;

            var delBtn = UiFactory.MakeButton(_theme, "Delete", _theme.RedBg, _theme.Red, OnDeleteSelectedCustomRodClick, 0, 7);
            delBtn.BorderBrush = _theme.Red;
            delBtn.Padding = new Thickness(9, 6, 9, 6);
            delBtn.FontSize = 11.2;
            delBtn.Margin = new Thickness(0, 0, 0, 4);
            delBtn.ToolTip = "Delete currently selected [Mine] custom rod";
            saveRow.Children.Add(delBtn);
            leftForm.Children.Add(saveRow);
            Grid.SetColumn(leftForm, 0);
            saveCols.Children.Add(leftForm);

            // Single-column swatch stack keeps every Hex TextBox generous even inside narrow RoMulti Extension panes
            var colorStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            colorStack.Children.Add(BuildCompactColorPickerRow("Fish Line", out _labTargetHexBox, () => RunLiveLabTrackerTest(), false));
            colorStack.Children.Add(BuildCompactColorPickerRow("Track BG", out _labTrackHexBox, () => RunLiveLabTrackerTest(), false));
            colorStack.Children.Add(BuildCompactColorPickerRow("Bar Color 1", out _labBox1HexBox, () => RunLiveLabTrackerTest(), false));
            colorStack.Children.Add(BuildCompactColorPickerRow("Bar Color 2", out _labBox2HexBox, () => RunLiveLabTrackerTest(), true));
            colorStack.Children.Add(BuildCompactColorPickerRow("Bar Color 3", out _labBox3HexBox, () => RunLiveLabTrackerTest(), true));
            Grid.SetColumn(colorStack, 2);
            saveCols.Children.Add(colorStack);

            bottomInner.Children.Add(saveCols);
            var labBottomCard = UiFactory.MakeCard(_theme, bottomInner, new Thickness(0));
            labBottomCard.Padding = new Thickness(14, 11, 14, 11);
            stack.Children.Add(labBottomCard);
            return stack;
        }

        // =========================================================================
        // TAB 3: ADVANCED (COLLAPSIBLE SECTIONS — POWER USERS ONLY)
        // =========================================================================
        private UIElement BuildAdvancedTab()
        {
            var stack = new StackPanel();

            var intro = new TextBlock
            {
                Text = "Most players never need to touch these! Open a section below only if you want fine-grained control over colors, timings, hotkeys, or PD physics.",
                Foreground = _theme.TextSecondary,
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(2, 0, 2, 10)
            };
            stack.Children.Add(intro);

            // --- EXPANDER -1: AUTO-FIND BOX & AREA SETTINGS ---
            var findBoxAdv = new StackPanel();
            _autoFindBoxOnStartCheck = UiFactory.MakeToggle(_theme, "Enabled (OFF by default — finds & saves once per Start)", _cfg.AutoFindBoxOnStart);
            _autoFindBoxOnStartCheck.Checked += OnFindBoxSettingsChanged;
            _autoFindBoxOnStartCheck.Unchecked += OnFindBoxSettingsChanged;

            _enableShakeBoxCheck = UiFactory.MakeToggle(_theme, "Enabled (Uncheck to close/hide Shake Box)", _cfg.EnableShakeBox);
            _enableShakeBoxCheck.Checked += OnFindBoxSettingsChanged;
            _enableShakeBoxCheck.Unchecked += OnFindBoxSettingsChanged;

            findBoxAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "Auto-Find Box on Start",
                "Off by default so your manually aligned box stays fixed. Turn ON to auto-detect the Roblox window & visually snap Fish Bar (and Shake Box) once on Start, then save & lock.", _autoFindBoxOnStartCheck));
            findBoxAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "Show & Auto-Find Shake Box",
                "Includes the Blue Shake Area box in Auto-Find and Align Box. Turn OFF to close/hide the Shake Box and only align/find the Red Fish Bar.", _enableShakeBoxCheck));

            _findBoxCoordsText = new TextBlock
            {
                Foreground = _theme.TextSecondary,
                FontFamily = new System.Windows.Media.FontFamily("Consolas"),
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 8)
            };
            findBoxAdv.Children.Add(_findBoxCoordsText);

            var findBoxBtns = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            var findNowBtn = UiFactory.MakeButton(_theme, "Find Box Now", _theme.AccentBg, _theme.Accent, OnFindBoxNowClick);
            findNowBtn.BorderBrush = _theme.Accent;
            findNowBtn.Margin = new Thickness(0, 0, 8, 4);
            findBoxBtns.Children.Add(findNowBtn);

            var alignNowBtn = UiFactory.MakeButton(_theme, "Align Box (" + _cfg.ToggleOverlayKey + ")", _theme.BgElevated, _theme.TextPrimary, (s, e) => ToggleOverlays());
            alignNowBtn.Margin = new Thickness(0, 0, 8, 4);
            findBoxBtns.Children.Add(alignNowBtn);

            var resetNowBtn = UiFactory.MakeButton(_theme, "Reset to Screen", _theme.BgElevated, _theme.TextPrimary, OnResetAreasClick);
            resetNowBtn.Margin = new Thickness(0, 0, 8, 4);
            findBoxBtns.Children.Add(resetNowBtn);

            var setupGuideBtn = UiFactory.MakeButton(_theme, "Setup Guide", _theme.BgElevated, _theme.TextSecondary, OnReplaySetupGuideClick);
            setupGuideBtn.Margin = new Thickness(0, 0, 10, 4);
            setupGuideBtn.ToolTip = "Re-open the 3-step Quick Setup mini-tutorial.";
            findBoxBtns.Children.Add(setupGuideBtn);

            _findBoxFeedbackText = new TextBlock { Foreground = _theme.Green, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };
            findBoxBtns.Children.Add(_findBoxFeedbackText);
            findBoxAdv.Children.Add(findBoxBtns);

            stack.Children.Add(MakeCollapsibleCard("Auto-Find Box & Area Settings",
                "Optional Auto-Find on Start (OFF by default), close/hide the Blue Shake Box, or replay Quick Setup.", findBoxAdv, true, out _advFindBoxSummaryText));

            // --- EXPANDER 0: CAMERA & SESSION SAFEGUARDS (OPTIONAL) ---
            var safeAdv = new StackPanel();
            _autoZoomCheck = UiFactory.MakeToggle(_theme, "Enabled (Optional — zooms once on Start)", false);
            _zoomOutStepsBox = UiFactory.MakeTextBox(_theme, "1", 56);
            _testZoomBtn = UiFactory.MakeButton(_theme, "Test Zoom", _theme.AccentBg, _theme.Accent, OnTestZoomClick, 0, 6);
            _testZoomBtn.BorderBrush = _theme.Accent;
            _testZoomBtn.Padding = new Thickness(10, 4, 10, 4);
            _testZoomBtn.FontSize = 11;
            _testZoomBtn.Margin = new Thickness(8, 0, 0, 0);
            _testZoomBtn.ToolTip = "Focuses Roblox and runs hold 'I' -> tap 'O' so you can preview the exact camera zoom level.";

            var zoomStepsRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            zoomStepsRow.Children.Add(_zoomOutStepsBox);
            zoomStepsRow.Children.Add(_testZoomBtn);

            safeAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "Auto Zoom-In (1 Step Before FPP)",
                "Holds Roblox 'I' to zoom to first-person, then taps 'O' to back out so avatars, effects & clutter stay off the fishing bar.", _autoZoomCheck));
            safeAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "Zoom-Out Steps ('O' Key Taps)",
                "Number of 'O' taps after zooming in (1 = 1 step before FPP, range 1-5).", zoomStepsRow));

            safeAdv.Children.Add(new Border { Height = 1, Background = _theme.BorderSubtle, Margin = new Thickness(0, 6, 0, 8) });

            _rodSafeguardCombo = UiFactory.MakeComboBox(_theme, 252);
            _rodSafeguardCombo.Items.Add("Off");
            _rodSafeguardCombo.Items.Add("Auto-Recover on Stuck / Nuke (Recommended)");
            _rodSafeguardCombo.Items.Add("Before Every Cast");
            _rodSlotBox = UiFactory.MakeTextBox(_theme, "1", 56);
            _rodFailedCastsBox = UiFactory.MakeTextBox(_theme, "2", 56);
            _refreshDelayBox = UiFactory.MakeTextBox(_theme, "0.45", 72);

            safeAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "Rod Re-Equip Safeguard",
                "Takes your rod back when the game does not accept two casts in a row, for example after a Nuke. The key also puts the rod away, so it is not pressed while the rod still works. Only presses your configured rod slot (never Slot 2).", _rodSafeguardCombo));
            safeAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "Rod Hotbar Slot (1-9)",
                "Roblox hotbar key holding your fishing rod (default 1).", _rodSlotBox));
            safeAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "Failed Casts Before Re-Equip",
                "Only used when your hotbar cannot be read: failed casts in a row before pressing your rod slot (default 2, range 1-6).", _rodFailedCastsBox));
            safeAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "Rod Re-Equip Settle Delay (seconds)",
                "Pause after pressing your rod slot before recasting (0.35-0.60s).", _refreshDelayBox));

            var safeBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
            var saveSafeBtn = UiFactory.MakeButton(_theme, "Save Safeguards", _theme.GreenBg, _theme.Green, (s, e) => SaveSafeguardsFromUi());
            saveSafeBtn.BorderBrush = _theme.Green;
            saveSafeBtn.Margin = new Thickness(0, 0, 10, 0);
            safeBtns.Children.Add(saveSafeBtn);

            _safeguardFeedbackText = new TextBlock { Foreground = _theme.Green, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
            safeBtns.Children.Add(_safeguardFeedbackText);
            safeAdv.Children.Add(safeBtns);

            stack.Children.Add(MakeCollapsibleCard("Camera & Session Safeguards (Optional)",
                "Optional Auto Zoom-In (I/O, 1 step before FPP) and safe Nuke / stuck-cast rod re-equip.", safeAdv, false, out _advSafeguardSummaryText));

            // --- EXPANDER 1: ROD COLORS, TOLERANCES & DETECTION SPEED ---
            var rodAdv = new StackPanel();
            var colorGrid = new Grid { Margin = new Thickness(0, 4, 0, 8) };
            colorGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            colorGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            colorGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            colorGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            colorGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            colorGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            AddProfileColorField(colorGrid, 0, 0, "Fish Line", out _profTargetHexBox, false);
            AddProfileColorField(colorGrid, 0, 2, "Track BG", out _profTrackHexBox, false);
            AddProfileColorField(colorGrid, 1, 0, "Bar Color 1", out _profBox1HexBox, false);
            AddProfileColorField(colorGrid, 1, 2, "Bar Color 2", out _profBox2HexBox, true);
            AddProfileColorField(colorGrid, 2, 0, "Bar Color 3", out _profBox3HexBox, true);
            rodAdv.Children.Add(colorGrid);

            var tolRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 8), VerticalAlignment = VerticalAlignment.Center };
            _profTolTargetBox = UiFactory.MakeTextBox(_theme, "24", 48);
            _profTolBoxBox = UiFactory.MakeTextBox(_theme, "24", 48);
            _profSpeedFpsBox = UiFactory.MakeTextBox(_theme, "90", 52);

            AddMiniField(tolRow, "Line Tol (±RGB)", _profTolTargetBox);
            AddMiniField(tolRow, "Bar Tol (±RGB)", _profTolBoxBox);
            AddMiniField(tolRow, "Scan Speed (FPS)", _profSpeedFpsBox);

            foreach (int presetFps in new[] { 60, 90, 120 })
            {
                int fVal = presetFps;
                var b = UiFactory.MakeButton(_theme, fVal.ToString(CultureInfo.InvariantCulture), _theme.BgElevated, _theme.TextSecondary, (s, e) => _profSpeedFpsBox.Text = fVal.ToString(CultureInfo.InvariantCulture));
                b.Padding = new Thickness(7, 3, 7, 3);
                b.FontSize = 10.5;
                b.Margin = new Thickness(0, 14, 4, 0);
                tolRow.Children.Add(b);
            }
            rodAdv.Children.Add(tolRow);

            var flagsRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            _profSkipShakeCheck = UiFactory.MakeToggle(_theme, "Skip Shake (Instant Auto-Reel)", false);
            _profSkipShakeCheck.Margin = new Thickness(0, 0, 14, 4);
            flagsRow.Children.Add(_profSkipShakeCheck);

            _profDimmingCheck = UiFactory.MakeToggle(_theme, "Screen Dimming Compensation", true);
            _profDimmingCheck.Margin = new Thickness(0, 0, 14, 4);
            flagsRow.Children.Add(_profDimmingCheck);

            _profContrastCheck = UiFactory.MakeToggle(_theme, "Contrast Fallback (Animated Bars)", false);
            _profContrastCheck.Margin = new Thickness(0, 0, 0, 4);
            flagsRow.Children.Add(_profContrastCheck);
            rodAdv.Children.Add(flagsRow);

            var profBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var saveProfBtn = UiFactory.MakeButton(_theme, "Save Rod Settings", _theme.GreenBg, _theme.Green, OnSaveInlineProfileClick);
            saveProfBtn.BorderBrush = _theme.Green;
            saveProfBtn.Margin = new Thickness(0, 0, 8, 0);
            profBtns.Children.Add(saveProfBtn);

            _resetRodAdvBtn = UiFactory.MakeButton(_theme, "Reset Rod to Default", _theme.BgElevated, _theme.TextPrimary, OnResetInlineProfileClick);
            _resetRodAdvBtn.Margin = new Thickness(0, 0, 10, 0);
            profBtns.Children.Add(_resetRodAdvBtn);

            _profSaveFeedbackText = new TextBlock { Foreground = _theme.Green, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
            profBtns.Children.Add(_profSaveFeedbackText);
            rodAdv.Children.Add(profBtns);

            stack.Children.Add(MakeCollapsibleCard("Active Rod Colors, Tolerances & Scan Speed",
                "Fine-tune exact RGB anchors, tolerances, and 15-144 FPS scan rate.", rodAdv, false, out _advRodSummaryText));

            // --- EXPANDER 2: CAST, POST-CATCH, WATCHDOG, SHAKE & HOTKEYS ---
            var castAdv = new StackPanel();
            _autoCastCheck = UiFactory.MakeToggle(_theme, "Enabled", true);
            _castHoldBox = UiFactory.MakeTextBox(_theme, "0.95", 80);
            _postCatchDelayBox = UiFactory.MakeTextBox(_theme, "1.6", 80);
            _noBiteTimeoutBox = UiFactory.MakeTextBox(_theme, "7.5", 80);
            _maxCatchTimeoutBox = UiFactory.MakeTextBox(_theme, "90", 80);
            _dimWatchdogCheck = UiFactory.MakeToggle(_theme, "Enabled", true);
            _castWaitBox = UiFactory.MakeTextBox(_theme, "2.2", 80);

            castAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "Auto-Cast", "Automatically holds left-click to cast whenever returning to IDLE.", _autoCastCheck));
            castAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "Cast Hold Duration (seconds)", "Short casts use this duration. Longer casts can release early when the charge meter is detected.", _castHoldBox));
            castAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "Post-Catch Animation Delay (seconds)", "Pause after catching a fish so Fisch's catch popup finishes before next cast (recommended 1.5-2.0s).", _postCatchDelayBox));
            castAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "No-Dim / No-Bar Recast Watchdog (seconds)", "Auto-recasts if screen doesn't dim and no bar appears after cast (default 7.5s).", _noBiteTimeoutBox));
            castAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "Screen-Dimming Watchdog & Boost", "Detects >=12% screen dimming after cast to immediately boost bar lock.", _dimWatchdogCheck));
            castAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "Max Catch Safety Timeout (seconds)", "Hard safety limit so the macro can never get permanently stuck holding mouse (default 90s).", _maxCatchTimeoutBox));
            castAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "Bobber Settle / Click-Shake Wait (seconds)", "Buffer for bobber landing before shaking starts (recommended 1.8-2.5s).", _castWaitBox));

            castAdv.Children.Add(new Border { Height = 1, Background = _theme.BorderSubtle, Margin = new Thickness(0, 6, 0, 8) });

            _autoShakeCheck = UiFactory.MakeToggle(_theme, "Enabled", true);
            _shakeModeCombo = UiFactory.MakeComboBox(_theme, 210);
            _shakeModeCombo.Items.Add("Navigation (Recommended)");
            _shakeModeCombo.Items.Add("Click (Click Shake Button)");
            _shakeModeCombo.Items.Add("No Shake (Auto-Reel / Instant)");

            _shakeClickTypeCombo = UiFactory.MakeComboBox(_theme, 185);
            _shakeClickTypeCombo.Items.Add("Auto-Scaled Circle");
            _shakeClickTypeCombo.Items.Add("White Cluster");

            _navKeyBox = UiFactory.MakeTextBox(_theme, "\\", 80);
            _enterDelayBox = UiFactory.MakeTextBox(_theme, "0.10", 80);
            _navTimeoutBox = UiFactory.MakeTextBox(_theme, "9.0", 80);
            _shakeDelayBox = UiFactory.MakeTextBox(_theme, "60", 80);
            _shakeClicksBox = UiFactory.MakeTextBox(_theme, "2", 80);
            _shakeDupBox = UiFactory.MakeTextBox(_theme, "900", 80);

            castAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "Enable Auto-Shake", "Shakes the bobber until a fish bites.", _autoShakeCheck));
            castAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "Shake Mode", "Navigation (\\ + Enter), Click Shake, or No Shake (Auto-Reel).", _shakeModeCombo));
            castAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "[Nav] UI Navigation Key", "Must match Roblox 'UI Navigation Toggle' (default '\\' or '#').", _navKeyBox));
            castAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "[Nav] Enter Spam Delay (seconds)", "Interval between Enter presses (0.08-0.15s).", _enterDelayBox));
            castAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "[Nav] Recast Timeout (seconds)", "Exits Navigation and recasts if no bite happens within this time.", _navTimeoutBox));
            castAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "[Click] Detection Method", "Auto-Scaled Circle adapts to 720p/1080p/1440p; White Cluster finds dense white blobs.", _shakeClickTypeCombo));
            castAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "[Click] Click Delay (ms)", "Pause between Shake clicks (40-100ms).", _shakeDelayBox));
            castAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "[Click] Clicks Per Target", "1 = single click, 2 = double click.", _shakeClicksBox));
            castAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "[Click] Same-Spot Override (ms)", "Wait before clicking the exact same spot again (800-1000ms).", _shakeDupBox));

            castAdv.Children.Add(new Border { Height = 1, Background = _theme.BorderSubtle, Margin = new Thickness(0, 6, 0, 8) });

            _hkStartBox = UiFactory.MakeTextBox(_theme, "F6", 80);
            _hkOverlayBox = UiFactory.MakeTextBox(_theme, "F8", 80);
            _hkFreezeBox = UiFactory.MakeTextBox(_theme, "F7", 80);
            _hkEmergencyBox = UiFactory.MakeTextBox(_theme, "End", 80);

            castAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "Start / Stop Hotkey", "Starts or stops the macro globally (default F6).", _hkStartBox));
            castAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "Align Box Overlay Hotkey", "Shows/hides the Red Fish Area & Blue Shake Area boxes (default F8).", _hkOverlayBox));
            castAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "Freeze & Grab Bar Hotkey", "Freezes screen to crop the bar into Color Lab (default F7 — avoids Roblox F9 console).", _hkFreezeBox));
            castAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "Emergency Stop Hotkey", "Instantly halts macro and releases left mouse button (default End — avoids Roblox F12 video).", _hkEmergencyBox));

            var castBtns = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
            var saveCastBtn = UiFactory.MakeButton(_theme, "Save Cast, Shake & Hotkeys", _theme.GreenBg, _theme.Green, (s, e) => SaveCastShakeHotkeysFromUi());
            saveCastBtn.BorderBrush = _theme.Green;
            saveCastBtn.Margin = new Thickness(0, 0, 8, 4);
            castBtns.Children.Add(saveCastBtn);

            var resetAreaBtn = UiFactory.MakeButton(_theme, "Reset Box Areas to Screen", _theme.BgElevated, _theme.TextPrimary, OnResetAreasClick);
            resetAreaBtn.Margin = new Thickness(0, 0, 10, 4);
            castBtns.Children.Add(resetAreaBtn);

            _castSaveFeedbackText = new TextBlock { Foreground = _theme.Green, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 4) };
            castBtns.Children.Add(_castSaveFeedbackText);
            castAdv.Children.Add(castBtns);

            stack.Children.Add(MakeCollapsibleCard("Cast Timing, Post-Catch Delay, Watchdog, Shake & Hotkeys",
                "Configure cast hold, post-catch pause (1.6s), recast watchdog (7.5s), and hotkeys.", castAdv, false, out _advCastSummaryText));

            // --- EXPANDER 3: GLOBAL TRACKING (ALL CUSTOM UIs) & PD TUNING ---
            var pdAdv = new StackPanel();

            var fpsPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _globalFpsBox = UiFactory.MakeTextBox(_theme, "90", 54);
            _globalFpsBox.Margin = new Thickness(0, 0, 6, 0);
            fpsPanel.Children.Add(_globalFpsBox);
            foreach (int gFps in new[] { 60, 90, 120 })
            {
                int val = gFps;
                var fb = UiFactory.MakeButton(_theme, val.ToString(CultureInfo.InvariantCulture), _theme.BgElevated, _theme.TextSecondary,
                    (s, e) => _globalFpsBox.Text = val.ToString(CultureInfo.InvariantCulture), 0, 6);
                fb.Padding = new Thickness(8, 3, 8, 3);
                fb.FontSize = 10.5;
                fb.Margin = new Thickness(0, 0, 4, 0);
                fpsPanel.Children.Add(fb);
            }
            _globalOverrideFpsCheck = UiFactory.MakeToggle(_theme, "Apply to all Custom UIs", true);
            _globalEnhancedTrackingCheck = UiFactory.MakeToggle(_theme, "Enabled (Recommended)", true);
            _enableRodGimmicksCheck = UiFactory.MakeToggle(_theme, "Enabled (Halibut ! & Stellarwave Zodiac)", true);
            _globalTolBoostBox = UiFactory.MakeTextBox(_theme, "0", 80);

            pdAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "Global Scan Speed (FPS)", "High-speed capture rate shared across Default UI + all Custom UI rods (90 or 120 recommended).", fpsPanel));
            pdAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "Override Per-Rod 60 FPS Cap", "Ensures all built-in Custom UI rods run at least at Global Scan Speed.", _globalOverrideFpsCheck));
            pdAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "Universal Enhanced Tracking (All Rods)", "Enables RGB-segment gradient lock, edge-clip width recovery, slash-split target lock & VFX immunity for every Custom UI.", _globalEnhancedTrackingCheck));
            pdAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "Auto Rod Gimmicks (Halibut & Stellarwave)", "Auto-aligns Halibut Harpoon '!' landing zones with the fish and auto-clicks Stellarwave Melody's 12 Zodiac signs in order.", _enableRodGimmicksCheck));
            pdAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "Global Color Tolerance Boost (+RGB)", "Extra active-fishing RGB headroom (0-18) applied globally across all Custom UIs (0 = exact defaults).", _globalTolBoostBox));
            pdAdv.Children.Add(new Border { Height = 1, Background = _theme.BorderSubtle, Margin = new Thickness(0, 6, 0, 8) });

            _kpBox = UiFactory.MakeTextBox(_theme, "1.45", 80);
            _kdBox = UiFactory.MakeTextBox(_theme, "0.28", 80);
            _dSmoothBox = UiFactory.MakeTextBox(_theme, "0.50", 80);
            _deadzoneBox = UiFactory.MakeTextBox(_theme, "2.0", 80);
            _minSwitchMsBox = UiFactory.MakeTextBox(_theme, "75", 80);
            _pdClampBox = UiFactory.MakeTextBox(_theme, "45.0", 80);
            _boundaryBox = UiFactory.MakeTextBox(_theme, "0.50", 80);
            _minTargetPxBox = UiFactory.MakeTextBox(_theme, "6", 80);
            _minBoxPxBox = UiFactory.MakeTextBox(_theme, "28", 80);
            _lostCooldownBox = UiFactory.MakeTextBox(_theme, "1.15", 80);

            pdAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "KP (Proportional Strength)", "How strongly the bar chases the fish line (1.0-2.0).", _kpBox));
            pdAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "KD (Predictive Braking)", "Slows the bar before reaching center to prevent overshoot (0.20-0.40).", _kdBox));
            pdAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "Derivative Smoothing (0.1-1.0)", "Smooths pixel velocity jitter (0.45-0.60 recommended).", _dSmoothBox));
            pdAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "Center Deadzone (px)", "Calm center hover tolerance (1.2-2.5 px).", _deadzoneBox));
            pdAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "Natural Click Rhythm / Min Dwell (ms)", "Human-like tap cadence near center (45-75ms). Edge-Shield overrides in 0ms.", _minSwitchMsBox));
            pdAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "PD Signal Clamp", "Max control output (always kept > Deadzone + 5).", _pdClampBox));
            pdAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "Wall Boundary Factor (0.15-0.90)", "How close to left/right walls to hold continuously (0.50 recommended).", _boundaryBox));
            pdAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "Min Target Line Pixels", "Minimum fish-line pixels to start reeling (default 6).", _minTargetPxBox));
            pdAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "Min Control Bar Pixels", "Minimum slider-box pixels to confirm bar presence (default 28).", _minBoxPxBox));
            pdAdv.Children.Add(UiFactory.MakeSettingRow(_theme, "Target Lost Cooldown (seconds)", "How long the fish line stays gone before catch finishes (1.0-1.4s).", _lostCooldownBox));

            var pdBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
            var savePdBtn = UiFactory.MakeButton(_theme, "Save Global Tracking & PD", _theme.GreenBg, _theme.Green, (s, e) => SaveGlobalPdFromUi());
            savePdBtn.BorderBrush = _theme.Green;
            savePdBtn.Margin = new Thickness(0, 0, 10, 0);
            pdBtns.Children.Add(savePdBtn);

            _pdSaveFeedbackText = new TextBlock { Foreground = _theme.Green, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
            pdBtns.Children.Add(_pdSaveFeedbackText);
            pdAdv.Children.Add(pdBtns);

            stack.Children.Add(MakeCollapsibleCard("Global Tracking (All Custom UIs) & PD Controller",
                "Global Scan FPS, Universal Gradient/Slash/Edge-Clip Tracking, Tolerance Boost, and PD physics.", pdAdv, false, out _advPdSummaryText));

            return stack;
        }

        private Border MakeCollapsibleCard(string title, string subtitle, UIElement innerBody, bool expanded, out TextBlock summaryText)
        {
            var hdrGrid = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(new TextBlock
            {
                Text = title,
                Foreground = _theme.TextPrimary,
                FontWeight = FontWeights.SemiBold,
                FontSize = 13,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            left.Children.Add(new TextBlock
            {
                Text = subtitle,
                Foreground = _theme.TextMuted,
                FontSize = 11,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 2, 0, 0)
            });
            Grid.SetColumn(left, 0);
            hdrGrid.Children.Add(left);

            var sumPill = new Border
            {
                Background = _theme.BgElevated,
                BorderBrush = _theme.BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(999),
                Padding = new Thickness(10, 3, 10, 3),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 0, 0)
            };
            summaryText = new TextBlock
            {
                Text = "",
                Foreground = _theme.TextSecondary,
                FontFamily = new System.Windows.Media.FontFamily("Consolas"),
                FontSize = 10.5
            };
            sumPill.Child = summaryText;
            Grid.SetColumn(sumPill, 1);
            hdrGrid.Children.Add(sumPill);

            var contentWrap = new Border
            {
                Padding = new Thickness(0, 10, 0, 2),
                BorderBrush = _theme.BorderSubtle,
                BorderThickness = new Thickness(0, 1, 0, 0),
                Margin = new Thickness(0, 8, 0, 0),
                Child = innerBody
            };

            var exp = new Expander
            {
                Header = hdrGrid,
                IsExpanded = expanded,
                Style = UiFactory.CreateExpanderStyle(_theme),
                Content = contentWrap
            };

            var card = UiFactory.MakeCard(_theme, exp, new Thickness(0, 0, 0, 10));
            card.Padding = new Thickness(14, 11, 14, 11);
            return card;
        }

        private void AddMiniField(Panel parent, string label, TextBox box)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 0, 10, 4) };
            sp.Children.Add(new TextBlock { Text = label, Foreground = _theme.TextMuted, FontSize = 10, Margin = new Thickness(0, 0, 0, 2) });
            sp.Children.Add(box);
            parent.Children.Add(sp);
        }

        private void AddProfileColorField(Grid grid, int row, int col, string label, out TextBox hexBox, bool allowNone)
        {
            var sp = BuildCompactColorPickerRow(label, out hexBox, null, allowNone);
            Grid.SetRow(sp, row);
            Grid.SetColumn(sp, col);
            grid.Children.Add(sp);
        }

        private DockPanel BuildCompactColorPickerRow(string label, out TextBox hexBox, Action onColorChanged, bool allowNone)
        {
            var dp = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var lbl = new TextBlock
            {
                Text = label,
                Foreground = _theme.TextSecondary,
                FontSize = 11,
                Width = 62,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(lbl, Dock.Left);
            dp.Children.Add(lbl);

            var sw = new Border
            {
                Width = 20,
                Height = 20,
                CornerRadius = new CornerRadius(5),
                BorderBrush = _theme.BorderStrong,
                BorderThickness = new Thickness(1),
                Background = _theme.BgElevated,
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(sw, Dock.Left);
            dp.Children.Add(sw);

            var tb = UiFactory.MakeTextBox(_theme, allowNone ? "None" : "#000000", double.NaN);
            tb.HorizontalAlignment = HorizontalAlignment.Stretch;
            tb.FontFamily = new System.Windows.Media.FontFamily("Consolas");
            tb.FontSize = 11;
            tb.Padding = new Thickness(6, 3, 6, 3);
            tb.TextChanged += (s, e) =>
            {
                string txt = (tb.Text ?? "").Trim();
                bool isExplicitBlack = txt == "#000000" || txt == "000000";
                int rgb = RodProfile.ParseHex(txt, -1);
                sw.Background = isExplicitBlack
                    ? MacroTheme.FromRgbInt(0, false)
                    : (rgb > 0 ? MacroTheme.FromRgbInt(rgb, false) : _theme.BgElevated);
                if (!_suppressUiEvents && onColorChanged != null) onColorChanged();
            };

            var pickBtn = UiFactory.MakeButton(_theme, "Pick", _theme.BgElevated, _theme.Accent, (s, e) => LaunchScreenColorPicker(label, tb, allowNone));
            pickBtn.Padding = new Thickness(7, 3, 7, 3);
            pickBtn.FontSize = 10.5;
            pickBtn.Margin = new Thickness(5, 0, 0, 0);
            pickBtn.ToolTip = "Pick color directly with your mouse cursor (11x11 magnifier)";
            DockPanel.SetDock(pickBtn, Dock.Right);
            dp.Children.Add(pickBtn);
            dp.Children.Add(tb);

            hexBox = tb;
            return dp;
        }

        // =========================================================================
        // QUICK-FISH SIMPLE ACTIONS
        // =========================================================================
        private void OnQuickAutoCastChanged(object sender, RoutedEventArgs e)
        {
            if (_suppressUiEvents) return;
            _cfg.AutoCast = _quickAutoCastToggle.IsChecked == true;
            _autoCastCheck.IsChecked = _cfg.AutoCast;
            PersistAndApplyConfig();
            AppendLog("Auto-Cast " + (_cfg.AutoCast ? "enabled." : "disabled."));
        }

        private void OnQuickUltraFastChanged(object sender, RoutedEventArgs e)
        {
            if (_suppressUiEvents) return;
            _cfg.UltraFastCatch = _quickUltraFastToggle.IsChecked == true;
            PersistAndApplyConfig();
            SyncControlsFromConfig();
            AppendLog(_cfg.UltraFastCatch
                ? "Ultra Fast Catch enabled: it sets the cast hold and Auto-Reel. Stand close to the water."
                : "Ultra Fast Catch disabled: your Cast Power and Shake Mode are used again.");
        }

        private void ApplyQuickCastPower(double holdSeconds)
        {
            _cfg.CastHoldSeconds = holdSeconds;
            PersistAndApplyConfig();
            SyncControlsFromConfig();
            AppendLog(string.Format("Cast power set to {0:0.00}s.", holdSeconds));
        }

        private void ApplyQuickShakeStyle(ShakeMode mode)
        {
            _cfg.ShakeMode = mode;
            _cfg.AutoShake = (mode != ShakeMode.NoShake);
            PersistAndApplyConfig();
            SyncControlsFromConfig();
            if (mode != ShakeMode.NoShake && _selectedRod != null && _selectedRod.SkipShake)
            {
                _quickFeedbackText.Text = "Global Shake set to " + mode + " (note: '" + _selectedRod.Name + "' has Rod Skip-Shake ON in Advanced).";
                AppendLog("Global Shake mode set to " + mode + " (active rod '" + _selectedRod.Name + "' still has SkipShake=ON).");
            }
            else
            {
                AppendLog("Global Shake mode set to " + mode + ".");
            }
        }

        private void ApplyQuickReelFeel(int level)
        {
            if (level == 0)
            {
                _cfg.Kp = 1.15; _cfg.Kd = 0.24; _cfg.DerivativeSmoothing = 0.45; _cfg.DeadzonePx = 2.5; _cfg.MinSwitchIntervalMs = 105; _cfg.PdClamp = 40;
            }
            else if (level == 2)
            {
                _cfg.Kp = 1.90; _cfg.Kd = 0.34; _cfg.DerivativeSmoothing = 0.58; _cfg.DeadzonePx = 1.4; _cfg.MinSwitchIntervalMs = 48; _cfg.PdClamp = 55;
            }
            else
            {
                _cfg.Kp = 1.45; _cfg.Kd = 0.28; _cfg.DerivativeSmoothing = 0.50; _cfg.DeadzonePx = 2.0; _cfg.MinSwitchIntervalMs = 75; _cfg.PdClamp = 45;
            }
            _cfg.Sanitize();
            PersistAndApplyConfig();
            SyncControlsFromConfig();
            AppendLog("Reeling feel updated (" + (level == 0 ? "Calm" : (level == 2 ? "Fast Fish" : "Balanced")) + ").");
        }

        private void ApplyQuickWatchdog(double seconds)
        {
            _cfg.NoBiteRecastTimeoutSeconds = seconds;
            _cfg.EnableScreenDimWatchdog = true;
            PersistAndApplyConfig();
            SyncControlsFromConfig();
            AppendLog(string.Format("Recast watchdog set to {0:0.0}s.", seconds));
        }

        private void PickQuickAnchorColor(bool isFishLine)
        {
            if (_selectedRod == null || _inModalDialog) return;
            var targetBox = isFishLine ? _profTargetHexBox : _profBox1HexBox;
            string label = isFishLine ? "Fish Line" : "Control Bar";
            if (LaunchScreenColorPicker(label, targetBox, false))
            {
                if (isFishLine)
                    _selectedRod.TargetLineColor = RodProfile.ParseHex(targetBox.Text, _selectedRod.TargetLineColor);
                else
                    _selectedRod.BoxColor1 = RodProfile.ParseHex(targetBox.Text, _selectedRod.BoxColor1);

                UpsertUserRodOverride(_selectedRod);
                PersistAndApplyConfig();
                RenderBarPreviewCanvas();
                _quickFeedbackText.Text = label + " anchor updated to " + targetBox.Text + " and saved!";
            }
        }

        private IntPtr ResolveTargetRobloxHwnd()
        {
            IntPtr hwnd = IntPtr.Zero;
            if (_resolveRobloxHwnd != null) { try { hwnd = _resolveRobloxHwnd(); } catch { } }
            return hwnd != IntPtr.Zero ? hwnd : NativeMethods.FindRobloxWindow();
        }

        private static Bitmap CaptureVirtualScreen(out int vl, out int vt)
        {
            int vw, vh;
            NativeMethods.GetVirtualScreenBounds(out vl, out vt, out vw, out vh);
            if (vw <= 0 || vh <= 0) NativeMethods.GetPrimaryScreenSize(out vw, out vh);
            return NativeMethods.CaptureScreenRegion(vl, vt, vw, vh);
        }

        private bool LaunchScreenColorPicker(string slotLabel, TextBox targetHexBox, bool allowNone = false)
        {
            if (_inModalDialog || IsDisposed) return false;
            _inModalDialog = true;
            try
            {
                int vl, vt;
                using (var screen = CaptureVirtualScreen(out vl, out vt))
                {
                    if (screen == null) return false;
                    var picker = new ScreenColorPickerWindow(screen, slotLabel, vl, vt);
                    bool? res = picker.ShowDialog();
                    if (IsDisposed) return false;
                    if (res == true && picker.PickedRgb >= 0)
                    {
                        string hex = RodProfile.ToHex(picker.PickedRgb, allowNone);
                        targetHexBox.Text = hex;
                        AppendLog("Picked " + slotLabel + " color via cursor: " + hex);
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                if (!IsDisposed) AppendLog("Color picker error: " + ex.Message);
            }
            finally
            {
                _inModalDialog = false;
            }
            return false;
        }

        // =========================================================================
        // SYNC, ROD PROFILE & GLOBAL SETTINGS
        // =========================================================================
        private void UpdateOptionalPanelsVisibility()
        {
            if (_bottomPanelsGrid == null) return;
            bool showMon = _cfg.ShowLivePreview;
            bool showLog = _cfg.ShowActivityLog;

            if (!showMon && !showLog)
            {
                _bottomPanelsGrid.Visibility = Visibility.Collapsed;
                return;
            }

            _bottomPanelsGrid.Visibility = Visibility.Visible;
            _liveMonitorCard.Visibility = showMon ? Visibility.Visible : Visibility.Collapsed;
            _activityLogCard.Visibility = showLog ? Visibility.Visible : Visibility.Collapsed;

            if (showMon && showLog)
            {
                _bottomPanelsGrid.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
                _bottomPanelsGrid.ColumnDefinitions[1].Width = new GridLength(10);
                _bottomPanelsGrid.ColumnDefinitions[2].Width = new GridLength(1, GridUnitType.Star);
                Grid.SetColumn(_liveMonitorCard, 0);
                Grid.SetColumn(_activityLogCard, 2);
            }
            else if (showMon)
            {
                _bottomPanelsGrid.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
                _bottomPanelsGrid.ColumnDefinitions[1].Width = new GridLength(0);
                _bottomPanelsGrid.ColumnDefinitions[2].Width = new GridLength(0);
                Grid.SetColumn(_liveMonitorCard, 0);
            }
            else
            {
                _bottomPanelsGrid.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
                _bottomPanelsGrid.ColumnDefinitions[1].Width = new GridLength(0);
                _bottomPanelsGrid.ColumnDefinitions[2].Width = new GridLength(0);
                Grid.SetColumn(_activityLogCard, 0);
            }
        }

        private void OnOptionalPanelToggleChanged(object sender, RoutedEventArgs e)
        {
            if (_suppressUiEvents) return;
            bool wasLog = _cfg.ShowActivityLog;
            bool wasMon = _cfg.ShowLivePreview;
            _cfg.ShowLivePreview = _showMonitorToggle.IsChecked == true;
            _cfg.ShowActivityLog = _showLogToggle.IsChecked == true;
            PersistAndApplyConfig();
            UpdateOptionalPanelsVisibility();
            if (!wasLog && _cfg.ShowActivityLog) ReplayLogHistoryToBox();
            if (!wasMon && _cfg.ShowLivePreview && _lastRenderedTelemetry != null)
                RenderLiveTrackerCanvas(_lastRenderedTelemetry);
        }

        private void SyncQuickFeedbackSummary()
        {
            if (_quickFeedbackText == null) return;
            string msg = string.Format(CultureInfo.InvariantCulture,
                "Global Tracking ({0} FPS): {1}{2}",
                _cfg.TargetFps,
                _cfg.GlobalEnhancedTracking ? "Gradient + Slash + Dimming + Edge-Shield ON" : "Standard mode",
                _cfg.GlobalToleranceBoost > 0 ? " · Tol +" + _cfg.GlobalToleranceBoost : "");
            if (_cfg.AutoZoomIn)
                msg += " · Auto-Zoom (I/O×" + _cfg.AutoZoomOutSteps + ")";
            if (_cfg.RodSafeguard != RodSafeguardMode.Off)
                msg += " · Rod Safeguard (Slot " + _cfg.RodHotbarSlot + ")";
            if (_selectedRod != null && _selectedRod.SkipShake && _cfg.AutoShake && _cfg.ShakeMode != ShakeMode.NoShake)
                msg += " · Rod Skip-Shake ON";
            if (_cfg.EnableRodGimmicks && HalibutHarpoonGimmick.IsHalibutRod(_selectedRod))
                msg += " · Gimmick: Auto ! Harpoon Dual-Cover ON";
            else if (_cfg.EnableRodGimmicks && StellarwaveZodiacSolver.IsStellarwaveRod(_selectedRod))
                msg += " · Gimmick: Auto 12-Sign Zodiac Wheel ON";
            _quickFeedbackText.Text = msg;
        }

        private void SyncControlsFromConfig()
        {
            _suppressUiEvents = true;
            try
            {
                _showMonitorToggle.IsChecked = _cfg.ShowLivePreview;
                _showLogToggle.IsChecked = _cfg.ShowActivityLog;
                _quickAutoCastToggle.IsChecked = _cfg.AutoCast;

                // Highlight Quick-Fish segmented pills
                int castIdx = _cfg.CastHoldSeconds <= 0.82 ? 0 : (_cfg.CastHoldSeconds >= 1.15 ? 2 : 1);
                HighlightSegmentedPill(_castPowerPills, _cfg.UltraFastCatch ? -1 : castIdx);

                bool isNoShake = !_cfg.AutoShake || _cfg.ShakeMode == ShakeMode.NoShake;
                int shakeIdx = isNoShake ? 0 : (_cfg.ShakeMode == ShakeMode.Navigation ? 1 : 2);
                HighlightSegmentedPill(_shakeStylePills, _cfg.UltraFastCatch ? 0 : shakeIdx);

                _quickUltraFastToggle.IsChecked = _cfg.UltraFastCatch;
                _quickCastPanel.IsEnabled = _quickShakePanel.IsEnabled = !_cfg.UltraFastCatch;

                int feelIdx = _cfg.Kp <= 1.20 ? 0 : (_cfg.Kp >= 1.75 ? 2 : 1);
                HighlightSegmentedPill(_reelFeelPills, feelIdx);

                int wdIdx = _cfg.NoBiteRecastTimeoutSeconds <= 6.0 ? 0 : (_cfg.NoBiteRecastTimeoutSeconds >= 9.0 ? 2 : 1);
                HighlightSegmentedPill(_watchdogPills, wdIdx);

                // Sync Safeguards (Expander 0)
                _autoZoomCheck.IsChecked = _cfg.AutoZoomIn;
                _zoomOutStepsBox.Text = _cfg.AutoZoomOutSteps.ToString(CultureInfo.InvariantCulture);
                _rodSafeguardCombo.SelectedIndex = _cfg.RodSafeguard == RodSafeguardMode.Off ? 0
                    : (_cfg.RodSafeguard == RodSafeguardMode.OnStuckOrNuke ? 1 : 2);
                _rodSlotBox.Text = _cfg.RodHotbarSlot.ToString(CultureInfo.InvariantCulture);
                _rodFailedCastsBox.Text = _cfg.RodSafeguardFailedCasts.ToString(CultureInfo.InvariantCulture);
                _refreshDelayBox.Text = _cfg.RefreshRodDelaySeconds.ToString("0.00", CultureInfo.InvariantCulture);

                // Sync Advanced fields (Expander 2)
                _autoCastCheck.IsChecked = _cfg.AutoCast;
                _castHoldBox.IsEnabled = _autoShakeCheck.IsEnabled = _shakeModeCombo.IsEnabled = !_cfg.UltraFastCatch;
                _castHoldBox.Text = _cfg.CastHoldSeconds.ToString("0.00", CultureInfo.InvariantCulture);
                _postCatchDelayBox.Text = _cfg.PostCatchDelaySeconds.ToString("0.0", CultureInfo.InvariantCulture);
                _noBiteTimeoutBox.Text = _cfg.NoBiteRecastTimeoutSeconds.ToString("0.0", CultureInfo.InvariantCulture);
                _maxCatchTimeoutBox.Text = _cfg.MaxCatchTimeoutSeconds.ToString("0", CultureInfo.InvariantCulture);
                _dimWatchdogCheck.IsChecked = _cfg.EnableScreenDimWatchdog;
                _castWaitBox.Text = _cfg.CastWaitSeconds.ToString("0.0", CultureInfo.InvariantCulture);

                _autoShakeCheck.IsChecked = _cfg.AutoShake;
                _shakeModeCombo.SelectedIndex = _cfg.ShakeMode == ShakeMode.Navigation ? 0 : (_cfg.ShakeMode == ShakeMode.Click ? 1 : 2);
                _shakeClickTypeCombo.SelectedIndex = _cfg.ShakeClickType == ShakeClickType.AutoScaledCircle ? 0 : 1;
                _navKeyBox.Text = _cfg.NavigationKey;
                _enterDelayBox.Text = _cfg.EnterSpamDelaySeconds.ToString("0.00", CultureInfo.InvariantCulture);
                _navTimeoutBox.Text = _cfg.NavigationRecastTimeoutSeconds.ToString("0.0", CultureInfo.InvariantCulture);
                _shakeDelayBox.Text = _cfg.ShakeClickDelayMs.ToString(CultureInfo.InvariantCulture);
                _shakeClicksBox.Text = _cfg.ShakeClickCount.ToString(CultureInfo.InvariantCulture);
                _shakeDupBox.Text = _cfg.ShakeDuplicateOverrideMs.ToString(CultureInfo.InvariantCulture);

                _hkStartBox.Text = _cfg.StartStopKey;
                _hkOverlayBox.Text = _cfg.ToggleOverlayKey;
                _hkFreezeBox.Text = _cfg.FreezeDetectKey;
                _hkEmergencyBox.Text = _cfg.EmergencyStopKey;

                if (_globalFpsBox != null) _globalFpsBox.Text = _cfg.TargetFps.ToString(CultureInfo.InvariantCulture);
                if (_globalOverrideFpsCheck != null) _globalOverrideFpsCheck.IsChecked = _cfg.GlobalOverrideFps;
                if (_globalEnhancedTrackingCheck != null) _globalEnhancedTrackingCheck.IsChecked = _cfg.GlobalEnhancedTracking;
                if (_enableRodGimmicksCheck != null) _enableRodGimmicksCheck.IsChecked = _cfg.EnableRodGimmicks;
                if (_globalTolBoostBox != null) _globalTolBoostBox.Text = _cfg.GlobalToleranceBoost.ToString(CultureInfo.InvariantCulture);

                _kpBox.Text = _cfg.Kp.ToString("0.00", CultureInfo.InvariantCulture);
                _kdBox.Text = _cfg.Kd.ToString("0.00", CultureInfo.InvariantCulture);
                _dSmoothBox.Text = _cfg.DerivativeSmoothing.ToString("0.00", CultureInfo.InvariantCulture);
                _deadzoneBox.Text = _cfg.DeadzonePx.ToString("0.0", CultureInfo.InvariantCulture);
                _minSwitchMsBox.Text = _cfg.MinSwitchIntervalMs.ToString(CultureInfo.InvariantCulture);
                _pdClampBox.Text = _cfg.PdClamp.ToString("0.0", CultureInfo.InvariantCulture);
                _boundaryBox.Text = _cfg.BoundaryMarginFactor.ToString("0.00", CultureInfo.InvariantCulture);

                _minTargetPxBox.Text = _cfg.MinTargetLinePixelsToStart.ToString(CultureInfo.InvariantCulture);
                _minBoxPxBox.Text = _cfg.MinBoxPixelsToStart.ToString(CultureInfo.InvariantCulture);
                _lostCooldownBox.Text = _cfg.TargetLostCooldownSeconds.ToString("0.00", CultureInfo.InvariantCulture);

                if (_autoFindBoxOnStartCheck != null) _autoFindBoxOnStartCheck.IsChecked = _cfg.AutoFindBoxOnStart;
                if (_enableShakeBoxCheck != null) _enableShakeBoxCheck.IsChecked = _cfg.EnableShakeBox;
                UpdateFindBoxSummaryUi();

                if (_advSafeguardSummaryText != null)
                {
                    string zoomSum = _cfg.AutoZoomIn ? ("Zoom ON (I/O×" + _cfg.AutoZoomOutSteps + ")") : "Zoom OFF";
                    string rodSum = _cfg.RodSafeguard == RodSafeguardMode.Off
                        ? "Rod Recovery OFF"
                        : (_cfg.RodSafeguard == RodSafeguardMode.OnStuckOrNuke
                            ? string.Format(CultureInfo.InvariantCulture, "Rod Slot {0} (Stuck/Nuke ×{1})", _cfg.RodHotbarSlot, _cfg.RodSafeguardFailedCasts)
                            : string.Format(CultureInfo.InvariantCulture, "Rod Slot {0} (Every Cast)", _cfg.RodHotbarSlot));
                    _advSafeguardSummaryText.Text = zoomSum + " · " + rodSum;
                }
                if (_advCastSummaryText != null)
                {
                    _advCastSummaryText.Text = string.Format(CultureInfo.InvariantCulture,
                        (_cfg.UltraFastCatch ? "Ultra Fast Catch" : "Cast {0:0.00}s") + " · Watchdog {1:0.0}s · {2}/{3}/{4}",
                        _cfg.CastHoldSeconds, _cfg.NoBiteRecastTimeoutSeconds,
                        _cfg.StartStopKey, _cfg.ToggleOverlayKey, _cfg.FreezeDetectKey);
                }
                if (_advPdSummaryText != null)
                {
                    _advPdSummaryText.Text = string.Format(CultureInfo.InvariantCulture,
                        "{0} FPS · {1} · Tol +{2} · KP {3:0.00}",
                        _cfg.TargetFps,
                        _cfg.GlobalEnhancedTracking ? "Global+" : "Standard",
                        _cfg.GlobalToleranceBoost,
                        _cfg.Kp);
                }
                SyncQuickFeedbackSummary();
            }
            finally
            {
                _suppressUiEvents = false;
            }
        }

        private void LoadSelectedRodIntoEditor()
        {
            if (_selectedRod == null || _rodTitleText == null) return;
            _suppressUiEvents = true;
            try
            {
                _rodTitleText.Text = _selectedRod.Name;
                bool isCustom = _selectedRod.HasCustomUi || _selectedRod.IsUserCreated;
                _rodBadgeText.Text = _selectedRod.Category ?? (isCustom ? "Custom UI" : "Default");
                _rodBadgeBorder.Background = isCustom ? _theme.AmberBg : _theme.AccentBg;
                _rodBadgeText.Foreground = isCustom ? _theme.Amber : _theme.Accent;

                _rodDescriptionText.Text = string.IsNullOrWhiteSpace(_selectedRod.Description)
                    ? "Fisch fishing bar UI profile."
                    : _selectedRod.Description;
                _rodDescriptionText.ToolTip = _rodDescriptionText.Text;

                bool canReset = !_selectedRod.IsUserCreated;
                string resetTip = canReset
                    ? "Restore built-in colors & settings for this rod"
                    : "Custom [Mine] rods have no built-in default (use Delete in Color Lab)";
                if (_resetRodQuickBtn != null)
                {
                    _resetRodQuickBtn.IsEnabled = canReset;
                    _resetRodQuickBtn.Opacity = canReset ? 1.0 : 0.45;
                    _resetRodQuickBtn.ToolTip = resetTip;
                }
                if (_resetRodAdvBtn != null)
                {
                    _resetRodAdvBtn.IsEnabled = canReset;
                    _resetRodAdvBtn.Opacity = canReset ? 1.0 : 0.45;
                    _resetRodAdvBtn.ToolTip = resetTip;
                }

                _profTargetHexBox.Text = RodProfile.ToHex(_selectedRod.TargetLineColor, false);
                _profBox1HexBox.Text = RodProfile.ToHex(_selectedRod.BoxColor1, false);
                _profBox2HexBox.Text = RodProfile.ToHex(_selectedRod.BoxColor2, true);
                _profBox3HexBox.Text = RodProfile.ToHex(_selectedRod.BoxColor3, true);
                _profTrackHexBox.Text = RodProfile.ToHex(_selectedRod.TrackColor, false);

                _profTolTargetBox.Text = _selectedRod.TargetLineTolerance.ToString(CultureInfo.InvariantCulture);
                _profTolBoxBox.Text = _selectedRod.BoxColorTolerance.ToString(CultureInfo.InvariantCulture);
                int fps = _selectedRod.DetectionFps >= 15 ? _selectedRod.DetectionFps : _cfg.TargetFps;
                int effFps = _cfg.GlobalOverrideFps ? Math.Max(_cfg.TargetFps, fps) : fps;
                _profSpeedFpsBox.Text = fps.ToString(CultureInfo.InvariantCulture);
                _profSkipShakeCheck.IsChecked = _selectedRod.SkipShake;
                _profDimmingCheck.IsChecked = _selectedRod.AdaptiveDimming;
                _profContrastCheck.IsChecked = _selectedRod.UseContrastFallback;
                _profSaveFeedbackText.Text = "";

                if (_advRodSummaryText != null)
                {
                    string fpsNote = (_cfg.GlobalOverrideFps && effFps > fps)
                        ? string.Format(CultureInfo.InvariantCulture, "{0} FPS (eff. {1})", fps, effFps)
                        : string.Format(CultureInfo.InvariantCulture, "{0} FPS", fps);
                    _advRodSummaryText.Text = string.Format(CultureInfo.InvariantCulture,
                        "{0} · Line ±{1} · Bar ±{2}",
                        fpsNote, _selectedRod.TargetLineTolerance, _selectedRod.BoxColorTolerance);
                }

                SyncQuickFeedbackSummary();
            }
            finally
            {
                _suppressUiEvents = false;
            }
            RenderBarPreviewCanvas();
        }

        private void OnSaveInlineProfileClick(object sender, RoutedEventArgs e)
        {
            if (_selectedRod == null) return;
            _selectedRod.TargetLineColor = RodProfile.ParseHex(_profTargetHexBox.Text, _selectedRod.TargetLineColor);
            _selectedRod.BoxColor1 = RodProfile.ParseHex(_profBox1HexBox.Text, _selectedRod.BoxColor1);
            _selectedRod.BoxColor2 = RodProfile.ParseHex(_profBox2HexBox.Text, 0);
            _selectedRod.BoxColor3 = RodProfile.ParseHex(_profBox3HexBox.Text, 0);
            _selectedRod.TrackColor = RodProfile.ParseHex(_profTrackHexBox.Text, _selectedRod.TrackColor);

            _selectedRod.TargetLineTolerance = Math.Max(0, Math.Min(45, ParseI(_profTolTargetBox.Text, _selectedRod.TargetLineTolerance)));
            _selectedRod.BoxColorTolerance = Math.Max(0, Math.Min(45, ParseI(_profTolBoxBox.Text, _selectedRod.BoxColorTolerance)));
            _selectedRod.DetectionFps = Math.Max(15, Math.Min(144, ParseI(_profSpeedFpsBox.Text, _cfg.TargetFps)));
            _selectedRod.SkipShake = _profSkipShakeCheck.IsChecked == true;
            _selectedRod.AdaptiveDimming = _profDimmingCheck.IsChecked == true;
            _selectedRod.UseContrastFallback = _profContrastCheck.IsChecked == true;

            UpsertUserRodOverride(_selectedRod);
            _cfg.SelectedRodName = _selectedRod.Name;
            PersistAndApplyConfig();
            LoadSelectedRodIntoEditor();
            int effFps = _cfg.GlobalOverrideFps ? Math.Max(_cfg.TargetFps, _selectedRod.DetectionFps) : _selectedRod.DetectionFps;
            _profSaveFeedbackText.Text = (_cfg.GlobalOverrideFps && effFps > _selectedRod.DetectionFps)
                ? string.Format(CultureInfo.InvariantCulture, "Saved ({0} FPS; effective {1} FPS via Global Override)", _selectedRod.DetectionFps, effFps)
                : string.Format(CultureInfo.InvariantCulture, "Saved ({0} FPS)", _selectedRod.DetectionFps);
            AppendLog("Rod profile '" + _selectedRod.Name + "' saved.");
        }

        private void OnResetInlineProfileClick(object sender, RoutedEventArgs e)
        {
            if (_selectedRod == null) return;
            if (_selectedRod.IsUserCreated)
            {
                string msg = "Custom [Mine] rods have no built-in default (use Delete in Color Lab).";
                if (_quickFeedbackText != null) _quickFeedbackText.Text = msg;
                if (_profSaveFeedbackText != null) _profSaveFeedbackText.Text = msg;
                return;
            }
            string name = _selectedRod.Name;
            var builtIn = RodCatalog.GetBuiltInDefaultByName(name);
            if (_cfg.CustomRods != null)
                _cfg.CustomRods.RemoveAll(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));
            _selectedRod = builtIn;
            _cfg.SelectedRodName = builtIn.Name;
            PersistAndApplyConfig();
            RefreshRodList();
            LoadSelectedRodIntoEditor();
            _quickFeedbackText.Text = "'" + name + "' reset to clean defaults.";
            _profSaveFeedbackText.Text = "Reset to default";
            AppendLog("Profile '" + name + "' reset to defaults.");
        }

        private void RenderBarPreviewCanvas()
        {
            if (_barPreviewCanvas == null || _selectedRod == null) return;
            _barPreviewCanvas.Children.Clear();

            double w = _barPreviewCanvas.ActualWidth;
            double h = _barPreviewCanvas.ActualHeight;
            if (w < 60) w = 420;
            if (h < 24) h = 40;

            // Always render strictly from the persisted/active _selectedRod (never unsaved Tab 3 edits!)
            int trackRgb = _selectedRod.TrackColor;
            int box1Rgb = _selectedRod.BoxColor1;
            int box2Rgb = _selectedRod.BoxColor2;
            int box3Rgb = _selectedRod.BoxColor3;
            int targetRgb = _selectedRod.TargetLineColor;

            double padX = 14;
            double trackW = Math.Max(40, w - padX * 2);
            double trackH = 20;
            double trackY = (h - trackH) * 0.5;

            var trackRect = new System.Windows.Shapes.Rectangle
            {
                Width = trackW,
                Height = trackH,
                RadiusX = 5,
                RadiusY = 5,
                Fill = MacroTheme.FromRgbInt(trackRgb, false),
                Stroke = _theme.BorderStrong,
                StrokeThickness = 1
            };
            Canvas.SetLeft(trackRect, padX);
            Canvas.SetTop(trackRect, trackY);
            _barPreviewCanvas.Children.Add(trackRect);

            double sliderW = trackW * 0.36;
            double sliderX = padX + (trackW - sliderW) * 0.44;

            System.Windows.Media.Brush sliderBrush;
            if (box2Rgb > 0 && box2Rgb != box1Rgb)
            {
                byte r1, g1, b1, r2, g2, b2;
                RodProfile.SplitRgb(box1Rgb, out r1, out g1, out b1);
                RodProfile.SplitRgb(box2Rgb, out r2, out g2, out b2);
                var lg = new LinearGradientBrush(WpfColor.FromRgb(r1, g1, b1), WpfColor.FromRgb(r2, g2, b2), 0.0);
                if (box3Rgb > 0)
                {
                    byte r3, g3, b3;
                    RodProfile.SplitRgb(box3Rgb, out r3, out g3, out b3);
                    lg.GradientStops.Add(new GradientStop(WpfColor.FromRgb(r3, g3, b3), 1.0));
                }
                sliderBrush = lg;
            }
            else
            {
                sliderBrush = MacroTheme.FromRgbInt(box1Rgb, false);
            }

            var sliderRect = new System.Windows.Shapes.Rectangle
            {
                Width = sliderW,
                Height = trackH - 4,
                RadiusX = 3,
                RadiusY = 3,
                Fill = sliderBrush,
                Stroke = MacroTheme.B(255, 255, 255),
                StrokeThickness = 0.7
            };
            Canvas.SetLeft(sliderRect, sliderX);
            Canvas.SetTop(sliderRect, trackY + 2);
            _barPreviewCanvas.Children.Add(sliderRect);

            double targetX = sliderX + sliderW * 0.50;
            var targetLine = new System.Windows.Shapes.Rectangle
            {
                Width = 4,
                Height = trackH + 6,
                RadiusX = 1.5,
                RadiusY = 1.5,
                Fill = MacroTheme.FromRgbInt(targetRgb, false),
                Stroke = MacroTheme.B(255, 255, 255),
                StrokeThickness = 0.5
            };
            Canvas.SetLeft(targetLine, targetX - 2);
            Canvas.SetTop(targetLine, trackY - 3);
            _barPreviewCanvas.Children.Add(targetLine);

            // Sync inline bar color legend swatches (0x000000 is pure black on rods like Onirifalx/Chrysalis!)
            if (_barLegendTrackSw != null)
            {
                _barLegendTrackSw.Background = MacroTheme.FromRgbInt(trackRgb, false);
                _barLegendTrackTxt.Text = RodProfile.ToHex(trackRgb, false);
                _barLegendBoxSw.Background = MacroTheme.FromRgbInt(box1Rgb, false);
                _barLegendBoxTxt.Text = RodProfile.ToHex(box1Rgb, false);
                _barLegendTargetSw.Background = MacroTheme.FromRgbInt(targetRgb, false);
                _barLegendTargetTxt.Text = RodProfile.ToHex(targetRgb, false);
                int rodFps = _selectedRod.DetectionFps >= 15 ? _selectedRod.DetectionFps : _cfg.TargetFps;
                int effFps = _cfg.GlobalOverrideFps ? Math.Max(_cfg.TargetFps, rodFps) : rodFps;
                _barLegendFpsTxt.Text = _cfg.GlobalOverrideFps && effFps > rodFps
                    ? effFps + " FPS (Global)"
                    : effFps + " FPS";
            }
        }

        private void OnTestFishAreaClick(object sender, RoutedEventArgs e)
        {
            if (_selectedRod == null) return;
            using (var bmp = NativeMethods.CaptureScreenRegion(_cfg.FishArea.X, _cfg.FishArea.Y, _cfg.FishArea.Width, _cfg.FishArea.Height))
            {
                if (bmp == null)
                {
                    _quickFeedbackText.Text = "Capture failed — check Red Box coordinates (press " + _cfg.ToggleOverlayKey + ").";
                    return;
                }
                var t = new FishingTracker();
                var f = t.AnalyzeFishFrame(bmp, _selectedRod, false, 1.0, false, _cfg.GlobalToleranceBoost, _cfg.GlobalEnhancedTracking);
                bool triggers = FishingTracker.IsUsable(f, _cfg);
                string msg = triggers
                    ? string.Format("BAR DETECTED ({0}) — Target={1}px, Bar={2}px, Track={3:0}%", f.TrackingMode, f.TargetPixelCount, f.BoxPixelCount, f.TrackCoverage * 100.0)
                    : string.Format("IDLE Clean (Auto-Cast OK) — Target={0}px, Bar={1}px, Track={2:0}%", f.TargetPixelCount, f.BoxPixelCount, f.TrackCoverage * 100.0);
                _quickFeedbackText.Text = msg;
                AppendLog("[Test Box] " + msg);
            }
        }

        private async void OnTestCastClick(object sender, RoutedEventArgs e)
        {
            if (_testCastBusy || _testZoomBusy) return;
            if (_engine.IsRunning)
            {
                _quickFeedbackText.Text = "Stop macro first before running Test Cast.";
                return;
            }
            _testCastBusy = true;
            if (_testCastBtn != null) _testCastBtn.IsEnabled = false;

            // Hand focus to Roblox right on the UI thread (owns foreground) before worker runs the hold!
            IntPtr hwnd = ResolveTargetRobloxHwnd();
            if (hwnd != IntPtr.Zero) NativeMethods.TryFocusWindow(hwnd);

            _quickFeedbackText.Text = "Running Test Cast in Roblox...";
            try
            {
                string msg = await Task.Run(() => _engine.PerformSingleTestCast());
                if (!IsDisposed)
                {
                    _quickFeedbackText.Text = msg;
                    AppendLog("[Test Cast] " + msg);
                }
            }
            catch (Exception ex)
            {
                if (!IsDisposed) _quickFeedbackText.Text = "Test Cast error: " + ex.Message;
            }
            finally
            {
                _testCastBusy = false;
                if (!IsDisposed && _testCastBtn != null) _testCastBtn.IsEnabled = true;
            }
        }

        private async void OnTestZoomClick(object sender, RoutedEventArgs e)
        {
            if (_testZoomBusy || _testCastBusy) return;
            if (_engine.IsRunning)
            {
                if (_safeguardFeedbackText != null)
                {
                    _safeguardFeedbackText.Foreground = _theme.Amber;
                    _safeguardFeedbackText.Text = "Stop macro first before running Test Zoom.";
                }
                return;
            }

            // Apply currently typed Zoom-Out Steps so Test Zoom immediately previews the edited step count
            _cfg.AutoZoomOutSteps = ParseI(_zoomOutStepsBox != null ? _zoomOutStepsBox.Text : "1", _cfg.AutoZoomOutSteps);
            _cfg.Sanitize();
            PersistAndApplyConfig();
            if (_zoomOutStepsBox != null) _zoomOutStepsBox.Text = _cfg.AutoZoomOutSteps.ToString(CultureInfo.InvariantCulture);

            _testZoomBusy = true;
            if (_testZoomBtn != null) _testZoomBtn.IsEnabled = false;

            IntPtr hwnd = ResolveTargetRobloxHwnd();
            if (hwnd != IntPtr.Zero) NativeMethods.TryFocusWindow(hwnd);

            if (_safeguardFeedbackText != null)
            {
                _safeguardFeedbackText.Foreground = _theme.TextSecondary;
                _safeguardFeedbackText.Text = "Running Auto Zoom-In test in Roblox...";
            }
            try
            {
                string msg = await Task.Run(() => _engine.PerformManualZoomIn());
                if (!IsDisposed)
                {
                    if (_safeguardFeedbackText != null)
                    {
                        _safeguardFeedbackText.Foreground = _theme.Green;
                        _safeguardFeedbackText.Text = msg;
                    }
                    AppendLog("[Test Zoom] " + msg);
                }
            }
            catch (Exception ex)
            {
                if (!IsDisposed && _safeguardFeedbackText != null)
                {
                    _safeguardFeedbackText.Foreground = _theme.Red;
                    _safeguardFeedbackText.Text = "Test Zoom error: " + ex.Message;
                }
            }
            finally
            {
                _testZoomBusy = false;
                if (!IsDisposed && _testZoomBtn != null) _testZoomBtn.IsEnabled = true;
            }
        }

        private void SaveSafeguardsFromUi()
        {
            if (_suppressUiEvents) return;
            _cfg.AutoZoomIn = _autoZoomCheck.IsChecked == true;
            _cfg.AutoZoomOutSteps = ParseI(_zoomOutStepsBox.Text, _cfg.AutoZoomOutSteps);
            _cfg.RodSafeguard = _rodSafeguardCombo.SelectedIndex == 0 ? RodSafeguardMode.Off
                : (_rodSafeguardCombo.SelectedIndex == 2 ? RodSafeguardMode.BeforeEveryCast : RodSafeguardMode.OnStuckOrNuke);
            _cfg.RodHotbarSlot = ParseI(_rodSlotBox.Text, _cfg.RodHotbarSlot);
            _cfg.RodSafeguardFailedCasts = ParseI(_rodFailedCastsBox.Text, _cfg.RodSafeguardFailedCasts);
            _cfg.RefreshRodDelaySeconds = ParseD(_refreshDelayBox.Text, _cfg.RefreshRodDelaySeconds);

            _cfg.Sanitize();
            PersistAndApplyConfig();
            SyncControlsFromConfig();
            if (_safeguardFeedbackText != null)
            {
                _safeguardFeedbackText.Foreground = _theme.Green;
                _safeguardFeedbackText.Text = "Safeguards saved.";
            }
            AppendLog("Camera & Session Safeguards saved (" + (_advSafeguardSummaryText != null ? _advSafeguardSummaryText.Text : "") + ").");
        }

        private void SaveCastShakeHotkeysFromUi()
        {
            if (_suppressUiEvents) return;

            string hkStart = string.IsNullOrWhiteSpace(_hkStartBox.Text) ? "F6" : _hkStartBox.Text.Trim();
            string hkOverlay = string.IsNullOrWhiteSpace(_hkOverlayBox.Text) ? "F8" : _hkOverlayBox.Text.Trim();
            string hkFreeze = string.IsNullOrWhiteSpace(_hkFreezeBox.Text) ? "F7" : _hkFreezeBox.Text.Trim();
            string hkEmergency = string.IsNullOrWhiteSpace(_hkEmergencyBox.Text) ? "End" : _hkEmergencyBox.Text.Trim();

            string[] names = { "Start/Stop", "Align Box", "Grab Bar", "Emergency Stop" };
            string[] keys = { hkStart, hkOverlay, hkFreeze, hkEmergency };
            var usedVks = new Dictionary<ushort, string>();
            for (int i = 0; i < keys.Length; i++)
            {
                ushort vk = NativeMethods.CharToVk(keys[i]);
                if (vk == 0)
                {
                    string err = "Invalid " + names[i] + " hotkey '" + keys[i] + "' (use F1-F12, End, Home, Insert, Pause, or A-Z/0-9).";
                    if (_castSaveFeedbackText != null) { _castSaveFeedbackText.Foreground = _theme.Red; _castSaveFeedbackText.Text = err; }
                    AppendLog(err);
                    return;
                }
                string existing;
                if (usedVks.TryGetValue(vk, out existing))
                {
                    string err = "Duplicate hotkey '" + keys[i] + "' shared by " + existing + " and " + names[i] + ".";
                    if (_castSaveFeedbackText != null) { _castSaveFeedbackText.Foreground = _theme.Red; _castSaveFeedbackText.Text = err; }
                    AppendLog(err);
                    return;
                }
                usedVks[vk] = names[i];
            }

            _cfg.AutoCast = _autoCastCheck.IsChecked == true;
            _cfg.CastHoldSeconds = ParseD(_castHoldBox.Text, _cfg.CastHoldSeconds);
            _cfg.PostCatchDelaySeconds = ParseD(_postCatchDelayBox.Text, _cfg.PostCatchDelaySeconds);
            _cfg.NoBiteRecastTimeoutSeconds = ParseD(_noBiteTimeoutBox.Text, _cfg.NoBiteRecastTimeoutSeconds);
            _cfg.MaxCatchTimeoutSeconds = ParseD(_maxCatchTimeoutBox.Text, _cfg.MaxCatchTimeoutSeconds);
            _cfg.EnableScreenDimWatchdog = _dimWatchdogCheck.IsChecked == true;
            _cfg.CastWaitSeconds = ParseD(_castWaitBox.Text, _cfg.CastWaitSeconds);

            _cfg.AutoShake = _autoShakeCheck.IsChecked == true;
            _cfg.ShakeMode = _shakeModeCombo.SelectedIndex == 0 ? ShakeMode.Navigation
                : (_shakeModeCombo.SelectedIndex == 1 ? ShakeMode.Click : ShakeMode.NoShake);
            _cfg.ShakeClickType = _shakeClickTypeCombo.SelectedIndex == 0 ? ShakeClickType.AutoScaledCircle : ShakeClickType.WhiteCluster;
            _cfg.NavigationKey = string.IsNullOrWhiteSpace(_navKeyBox.Text) ? "\\" : _navKeyBox.Text.Trim();
            _cfg.EnterSpamDelaySeconds = ParseD(_enterDelayBox.Text, _cfg.EnterSpamDelaySeconds);
            _cfg.NavigationRecastTimeoutSeconds = ParseD(_navTimeoutBox.Text, _cfg.NavigationRecastTimeoutSeconds);
            _cfg.ShakeClickDelayMs = ParseI(_shakeDelayBox.Text, _cfg.ShakeClickDelayMs);
            _cfg.ShakeClickCount = ParseI(_shakeClicksBox.Text, _cfg.ShakeClickCount);
            _cfg.ShakeDuplicateOverrideMs = ParseI(_shakeDupBox.Text, _cfg.ShakeDuplicateOverrideMs);

            _cfg.StartStopKey = hkStart;
            _cfg.ToggleOverlayKey = hkOverlay;
            _cfg.FreezeDetectKey = hkFreeze;
            _cfg.EmergencyStopKey = hkEmergency;

            _cfg.Sanitize();
            PersistAndApplyConfig();
            SyncControlsFromConfig();
            UpdateHeaderHotkeyLabels();
            if (_castSaveFeedbackText != null)
            {
                _castSaveFeedbackText.Foreground = _theme.Green;
                _castSaveFeedbackText.Text = "Saved.";
            }
            AppendLog("Cast, Shake & Hotkey settings saved.");
        }

        private void SaveGlobalPdFromUi()
        {
            if (_suppressUiEvents) return;

            if (_globalFpsBox != null) _cfg.TargetFps = ParseI(_globalFpsBox.Text, _cfg.TargetFps);
            if (_globalOverrideFpsCheck != null) _cfg.GlobalOverrideFps = _globalOverrideFpsCheck.IsChecked == true;
            if (_globalEnhancedTrackingCheck != null) _cfg.GlobalEnhancedTracking = _globalEnhancedTrackingCheck.IsChecked == true;
            if (_enableRodGimmicksCheck != null) _cfg.EnableRodGimmicks = _enableRodGimmicksCheck.IsChecked == true;
            if (_globalTolBoostBox != null) _cfg.GlobalToleranceBoost = ParseI(_globalTolBoostBox.Text, _cfg.GlobalToleranceBoost);

            _cfg.Kp = ParseD(_kpBox.Text, _cfg.Kp);
            _cfg.Kd = ParseD(_kdBox.Text, _cfg.Kd);
            _cfg.DerivativeSmoothing = ParseD(_dSmoothBox.Text, _cfg.DerivativeSmoothing);
            _cfg.DeadzonePx = ParseD(_deadzoneBox.Text, _cfg.DeadzonePx);
            _cfg.MinSwitchIntervalMs = ParseI(_minSwitchMsBox.Text, _cfg.MinSwitchIntervalMs);
            _cfg.PdClamp = ParseD(_pdClampBox.Text, _cfg.PdClamp);
            _cfg.BoundaryMarginFactor = ParseD(_boundaryBox.Text, _cfg.BoundaryMarginFactor);

            _cfg.MinTargetLinePixelsToStart = ParseI(_minTargetPxBox.Text, _cfg.MinTargetLinePixelsToStart);
            _cfg.MinBoxPixelsToStart = ParseI(_minBoxPxBox.Text, _cfg.MinBoxPixelsToStart);
            _cfg.TargetLostCooldownSeconds = ParseD(_lostCooldownBox.Text, _cfg.TargetLostCooldownSeconds);

            _cfg.Sanitize();
            PersistAndApplyConfig();
            SyncControlsFromConfig();
            LoadSelectedRodIntoEditor();
            RunLiveLabTrackerTest();
            if (_pdSaveFeedbackText != null)
            {
                _pdSaveFeedbackText.Foreground = _theme.Green;
                _pdSaveFeedbackText.Text = "Saved.";
            }
            AppendLog("Global Tracking & PD settings saved for all rods.");
        }

        private void PersistAndApplyConfig()
        {
            _engine.ApplyConfig(_cfg);
            _catalog = _engine.GetCatalog().ToList();
            try { _cfg.Save(_configPath); } catch (Exception ex) { AppendLog("Config save error: " + ex.Message); }
        }

        private void UpsertUserRodOverride(RodProfile rod)
        {
            if (_cfg.CustomRods == null) _cfg.CustomRods = new List<RodProfile>();
            int idx = _cfg.CustomRods.FindIndex(r => string.Equals(r.Name, rod.Name, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) _cfg.CustomRods[idx] = rod.Clone();
            else _cfg.CustomRods.Add(rod.Clone());
        }

        private void OnManageCustomRodsClick(object sender, RoutedEventArgs e)
        {
            if (_inModalDialog || IsDisposed) return;
            _inModalDialog = true;
            try
            {
                var dlg = new ManageCustomRodsWindow(_theme, _catalog, _cfg, _selectedRod != null ? _selectedRod.Name : "");
                var owner = Window.GetWindow(this);
                if (owner != null && owner.IsLoaded) dlg.Owner = owner;
                bool? ok = dlg.ShowDialog();
                if (IsDisposed) return;
                if (ok == true)
                {
                    _cfg.FilterCustomUiRods = dlg.ResultFilterEnabled;
                    _cfg.VisibleCustomRodNames = dlg.ResultVisibleNames ?? new List<string>();
                    PersistAndApplyConfig();
                    RefreshRodList();
                    AppendLog(_cfg.FilterCustomUiRods
                        ? string.Format("Custom UI list filtered: showing {0} chosen rod(s).", _cfg.VisibleCustomRodNames.Count)
                        : "Custom UI list reset: showing all built-in Custom UI rods.");
                }
            }
            catch (Exception ex)
            {
                if (!IsDisposed) AppendLog("Manage Custom UI rods error: " + ex.Message);
            }
            finally
            {
                _inModalDialog = false;
            }
        }

        private void UpdateManageRodsButtonLabel()
        {
            if (_manageRodsBtn == null) return;
            int totalCustom = _catalog.Count(r => r.HasCustomUi && !r.IsUserCreated && !string.Equals(r.Name, RodProfile.DefaultUiName, StringComparison.OrdinalIgnoreCase));
            if (_cfg.FilterCustomUiRods)
            {
                int shown = _catalog.Count(r => r.HasCustomUi && !r.IsUserCreated && !string.Equals(r.Name, RodProfile.DefaultUiName, StringComparison.OrdinalIgnoreCase) && _cfg.IsCustomUiRodVisible(r));
                _manageRodsBtn.Content = shown == 0 ? "+ Add Rods..." : string.Format("Shown {0}/{1}", shown, totalCustom);
                _manageRodsBtn.Background = _theme.AccentBg;
                _manageRodsBtn.Foreground = _theme.Accent;
                _manageRodsBtn.BorderBrush = _theme.Accent;
            }
            else
            {
                _manageRodsBtn.Content = "Choose UIs...";
                _manageRodsBtn.Background = _theme.BgElevated;
                _manageRodsBtn.Foreground = _theme.TextSecondary;
                _manageRodsBtn.BorderBrush = _theme.BorderSubtle;
            }
        }

        private void RefreshRodList()
        {
            if (_rodListBox == null) return;
            UpdateManageRodsButtonLabel();
            string q = (_rodSearchBox != null ? _rodSearchBox.Text : "").Trim();

            var filtered = _catalog.Where(r =>
            {
                if (!_cfg.IsCustomUiRodVisible(r)) return false;
                if (_rodFilterMode == "CustomUi" && !r.HasCustomUi) return false;
                if (_rodFilterMode == "User" && !r.IsUserCreated) return false;
                if (q.Length > 0 && r.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
                    (r.Category ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)
                    return false;
                return true;
            }).ToList();

            _suppressUiEvents = true;
            try
            {
                _rodListBox.Items.Clear();
                int selIdx = -1;
                for (int i = 0; i < filtered.Count; i++)
                {
                    var r = filtered[i];
                    var row = new DockPanel { LastChildFill = true };

                    var dot = new Border
                    {
                        Width = 10,
                        Height = 10,
                        CornerRadius = new CornerRadius(3),
                        Background = MacroTheme.FromRgbInt(r.BoxColor1),
                        BorderBrush = _theme.BorderStrong,
                        BorderThickness = new Thickness(1),
                        Margin = new Thickness(0, 0, 8, 0),
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    DockPanel.SetDock(dot, Dock.Left);
                    row.Children.Add(dot);

                    bool isDef = string.Equals(r.Name, RodProfile.DefaultUiName, StringComparison.OrdinalIgnoreCase);
                    if (r.IsUserCreated || isDef)
                    {
                        var tagPill = new Border
                        {
                            Background = r.IsUserCreated ? _theme.GreenBg : _theme.BgElevated,
                            CornerRadius = new CornerRadius(4),
                            Padding = new Thickness(5, 1, 5, 1),
                            Margin = new Thickness(6, 0, 0, 0),
                            VerticalAlignment = VerticalAlignment.Center
                        };
                        tagPill.Child = new TextBlock
                        {
                            Text = r.IsUserCreated ? "Mine" : "Default",
                            Foreground = r.IsUserCreated ? _theme.Green : _theme.TextMuted,
                            FontSize = 9.5,
                            FontWeight = FontWeights.SemiBold
                        };
                        DockPanel.SetDock(tagPill, Dock.Right);
                        row.Children.Add(tagPill);
                    }

                    row.Children.Add(new TextBlock
                    {
                        Text = r.Name,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        VerticalAlignment = VerticalAlignment.Center
                    });

                    _rodListBox.Items.Add(new ListBoxItem { Content = row, Tag = r });
                    if (_selectedRod != null && string.Equals(r.Name, _selectedRod.Name, StringComparison.OrdinalIgnoreCase))
                        selIdx = i;
                }
                if (selIdx >= 0)
                {
                    _rodListBox.SelectedIndex = selIdx;
                    _rodListBox.ScrollIntoView(_rodListBox.SelectedItem);
                }
            }
            finally
            {
                _suppressUiEvents = false;
            }
        }

        private void OnRodSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressUiEvents) return;
            var item = _rodListBox.SelectedItem as ListBoxItem;
            var rod = item != null ? item.Tag as RodProfile : null;
            if (rod == null) return;
            SelectRodProfile(rod, true);
        }

        private void SelectRodProfile(RodProfile rod, bool persist)
        {
            if (rod == null) return;
            _selectedRod = rod.Clone();
            if (_selectedRod.DetectionFps <= 0) _selectedRod.DetectionFps = _cfg.TargetFps;
            _cfg.SelectedRodName = _selectedRod.Name;
            if (persist) PersistAndApplyConfig();
            LoadSelectedRodIntoEditor();
            AppendLog("Active rod: " + _selectedRod.Name);
        }

        // =========================================================================
        // OCR AUTO-DETECT ROD (GUARDS DISPOSED + TRY/CATCH!)
        // =========================================================================
        private async void OnDetectRodOcrClick(object sender, RoutedEventArgs e)
        {
            if (_hotbarOcrBusy || IsDisposed) return;
            _hotbarOcrBusy = true;
            if (_ocrDetectBtn != null) _ocrDetectBtn.IsEnabled = false;
            _ocrStatusText.Text = "Scanning Roblox hotbar with Windows OCR...";
            try
            {
                IntPtr hwnd = ResolveTargetRobloxHwnd();
                var catSnapshot = _catalog.ToList();
                var res = await Task.Run(() => RodOcrDetector.DetectRodFromScreenAsync(catSnapshot, hwnd));
                if (IsDisposed) return;

                string msg = res != null && !string.IsNullOrEmpty(res.StatusMessage) ? res.StatusMessage : "OCR returned no result.";
                _ocrStatusText.Text = msg;
                AppendLog("[OCR] " + msg);

                if (res != null && res.BestMatch != null && res.BestMatch.Rod != null)
                {
                    _cfg.EnsureCustomUiRodVisible(res.BestMatch.Rod);
                    SelectRodProfile(res.BestMatch.Rod, true);
                    RefreshRodList();
                }
            }
            catch (Exception ex)
            {
                if (!IsDisposed) _ocrStatusText.Text = "OCR failed: " + ex.Message;
            }
            finally
            {
                _hotbarOcrBusy = false;
                if (!IsDisposed && _ocrDetectBtn != null) _ocrDetectBtn.IsEnabled = true;
            }
        }

        // =========================================================================
        // COLOR LAB ACTIONS (FIXED STREAM LIFETIME & FILE LOCKS!)
        // =========================================================================
        private void PasteFromClipboardToLab()
        {
            try
            {
                if (!Clipboard.ContainsImage())
                {
                    _labStatusText.Text = "Clipboard does not contain an image. Take a screenshot (Win+Shift+S) or press " + _cfg.FreezeDetectKey + ".";
                    return;
                }
                var src = Clipboard.GetImage();
                if (src == null) return;
                LoadBitmapIntoColorLab(BitmapSourceToDrawingBitmap(src), "Clipboard Screenshot");
            }
            catch (Exception ex)
            {
                _labStatusText.Text = "Failed to read clipboard: " + ex.Message;
            }
        }

        private void OnOpenImageToLabClick(object sender, RoutedEventArgs e)
        {
            if (_inModalDialog || IsDisposed) return;
            _inModalDialog = true;
            try
            {
                var dlg = new OpenFileDialog
                {
                    Title = "Select Fisch Fishing Bar Screenshot",
                    Filter = "Image Files (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp|All Files (*.*)|*.*"
                };
                bool? ok = dlg.ShowDialog();
                if (IsDisposed || ok != true) return;

                // Load via bytes -> detached Bitmap so the file on disk is NEVER locked!
                byte[] fileBytes = File.ReadAllBytes(dlg.FileName);
                using (var ms = new MemoryStream(fileBytes))
                using (var tmp = new Bitmap(ms))
                {
                    LoadBitmapIntoColorLab(new Bitmap(tmp), Path.GetFileNameWithoutExtension(dlg.FileName));
                }
            }
            catch (Exception ex)
            {
                if (!IsDisposed) _labStatusText.Text = "Failed to open image: " + ex.Message;
            }
            finally
            {
                _inModalDialog = false;
            }
        }

        public void RunFreezeScreenCapture()
        {
            if (_inModalDialog || IsDisposed) return;
            _inModalDialog = true;
            try
            {
                int vl, vt;
                using (var screen = CaptureVirtualScreen(out vl, out vt))
                {
                    if (screen == null) return;
                    var win = new FreezeCaptureWindow(screen, vl, vt);
                    bool? ok = win.ShowDialog();
                    if (IsDisposed)
                    {
                        if (win.CroppedResult != null) win.CroppedResult.Dispose();
                        return;
                    }
                    if (ok == true && win.CroppedResult != null)
                    {
                        // Transfer CroppedResult ownership directly (zero redundant Bitmap clone!)
                        var cropped = win.CroppedResult;
                        SwitchTab(1);
                        LoadBitmapIntoColorLab(cropped, "Captured Bar");
                    }
                    else if (win.CroppedResult != null)
                    {
                        win.CroppedResult.Dispose();
                    }
                }
            }
            catch (Exception ex)
            {
                if (!IsDisposed) AppendLog("Freeze capture error: " + ex.Message);
            }
            finally
            {
                _inModalDialog = false;
            }
        }

        private void InvalidateLabSample()
        {
            _labGeneration++;
            _labMatchedCatalogRod = null;
            _labUseMatchedBtn.Visibility = Visibility.Collapsed;
            _labLiveTest = null;
            _labAnalysis = null;
            _burst = null;
            _verifiedSettings = null;
            _labSave.IsEnabled = _labApply.IsEnabled = false;
            _labLiveBadgeText.Text = "Waiting for a new sample";
            _labLiveBadgeBorder.Background = _theme.BgElevated;
            _labLiveBadgeBorder.BorderBrush = _theme.BorderSubtle;
            _labLiveBadgeText.Foreground = _theme.TextSecondary;
            if (_labSourceBitmap != null) _labSourceBitmap.Dispose();
            _labSourceBitmap = null;
            _labPreviewImage.Source = null;
            _labEmptyStatePanel.Visibility = Visibility.Visible;
            _suppressUiEvents = true;
            try
            {
                foreach (var box in new[] { _labNameBox, _labTargetHexBox, _labTrackHexBox, _labBox1HexBox,
                    _labBox2HexBox, _labBox3HexBox }) box.Text = "";
            }
            finally { _suppressUiEvents = false; }
        }

        private async void CaptureLabBurst(object sender, RoutedEventArgs e)
        {
            if (_burstBusy) return;
            InvalidateLabSample();
            var r = _cfg.FishArea;
            if (r == null || !r.IsValid || (long)r.Width * r.Height > 1000000)
            {
                _labStatusText.Text = "Align the red box closely around the fishing track first.";
                return;
            }
            int generation = _labGeneration;
            var frames = new List<Bitmap>();
            _burstBusy = true;
            _labStatusText.Text = "Sampling the moving track…";
            try
            {
                for (int i = 0; i < 9; i++)
                {
                    if (IsDisposed || generation != _labGeneration) return;
                    var bmp = NativeMethods.CaptureScreenRegion(r.X, r.Y, r.Width, r.Height);
                    if (bmp == null) throw new InvalidOperationException("Capture failed.");
                    frames.Add(bmp);
                    if (i < 8) await Task.Delay(40);
                }
                var cfg = _cfg.Clone();
                var catalog = _engine.GetCatalog();
                var result = await Task.Run(() => BarImageAnalyzer.SelectBurst(frames, catalog, cfg));
                if (IsDisposed || generation != _labGeneration) return;
                var source = frames[result.SourceIndex];
                frames[result.SourceIndex] = null;
                if (cfg.GlobalEnhancedTracking != _cfg.GlobalEnhancedTracking || cfg.GlobalToleranceBoost != _cfg.GlobalToleranceBoost ||
                    cfg.MinTargetLinePixelsToStart != _cfg.MinTargetLinePixelsToStart || cfg.MinBoxPixelsToStart != _cfg.MinBoxPixelsToStart)
                    result.Verified = false;
                LoadLabSample(source, "Burst profile", result);
            }
            catch (Exception ex)
            {
                if (!IsDisposed && generation == _labGeneration)
                {
                    _labStatusText.Text = "Burst failed. " + ex.Message;
                    _labLiveTest = null;
                    _labUseMatchedBtn.Visibility = Visibility.Collapsed;
                    _labMatchedCatalogRod = null;
                }
            }
            finally
            {
                foreach (var frame in frames) if (frame != null) frame.Dispose();
                _burstBusy = false;
            }
        }

        private void OnLabSnapFishAreaClick(object sender, RoutedEventArgs e)
        {
            InvalidateLabSample();
            var r = _cfg.FishArea;
            if (r == null || !r.IsValid)
            {
                _labStatusText.Text = "Red Fish Box is not calibrated yet — press " + _cfg.ToggleOverlayKey + " first.";
                return;
            }
            var bmp = NativeMethods.CaptureScreenRegion(r.X, r.Y, r.Width, r.Height);
            if (bmp == null)
            {
                _labStatusText.Text = "Failed to capture Red Fish Box area.";
                return;
            }
            LoadBitmapIntoColorLab(bmp, _selectedRod != null ? _selectedRod.Name + " (Snap)" : "Snapped Bar");
        }

        private void OnLabReAutoAnalyzeClick(object sender, RoutedEventArgs e)
        {
            if (_labSourceBitmap == null)
            {
                _labStatusText.Text = "Load or snap a bar image first.";
                return;
            }
            var copy = new Bitmap(_labSourceBitmap);
            LoadBitmapIntoColorLab(copy, _labNameBox != null ? _labNameBox.Text : "My Custom Rod");
        }

        private RodProfile BuildLabDraftRodProfile()
        {
            int tgtRgb = RodProfile.ParseHex(_labTargetHexBox != null ? _labTargetHexBox.Text : "", 0x434B5B);
            int trkRgb = RodProfile.ParseHex(_labTrackHexBox != null ? _labTrackHexBox.Text : "", 0x26282E);
            int b1Rgb = RodProfile.ParseHex(_labBox1HexBox != null ? _labBox1HexBox.Text : "", 0xF1F1F1);
            int b2Rgb = RodProfile.ParseHex(_labBox2HexBox != null ? _labBox2HexBox.Text : "", 0);
            int b3Rgb = RodProfile.ParseHex(_labBox3HexBox != null ? _labBox3HexBox.Text : "", 0);

            int tTol = Math.Max(0, Math.Min(45, ParseI(_labTolTargetBox != null ? _labTolTargetBox.Text : "18", 18)));
            int bTol = Math.Max(0, Math.Min(45, ParseI(_labTolBoxBox != null ? _labTolBoxBox.Text : "18", 18)));
            int fps = Math.Max(15, Math.Min(144, ParseI(_labFpsBox != null ? _labFpsBox.Text : "90", _cfg.TargetFps)));
            bool useContrast = _labContrastCheck == null || _labContrastCheck.IsChecked == true;

            return new RodProfile
            {
                Name = (_labNameBox != null ? (_labNameBox.Text ?? "").Trim() : "My Custom Rod"),
                Category = "User Custom",
                ControlStat = _labAnalysis != null ? _labAnalysis.EstimatedControlStat : 0.0,
                HasCustomUi = true,
                HasWikiColors = true,
                IsUserCreated = true,
                Description = (_labDescBox != null ? (_labDescBox.Text ?? "").Trim() : "Color Lab profile"),
                TrackColor = trkRgb,
                TargetLineColor = tgtRgb,
                BoxColor1 = b1Rgb,
                BoxColor2 = b2Rgb,
                BoxColor3 = b3Rgb,
                ArrowColor = 0,
                TargetLineTolerance = tTol,
                BoxColorTolerance = bTol,
                ArrowTolerance = 0,
                DetectionFps = fps,
                AdaptiveDimming = true,
                SkipShake = false,
                UseContrastFallback = useContrast
            };
        }

        private string LabSettingsKey(RodProfile r)
        {
            return string.Join("/", r.TrackColor, r.TargetLineColor, r.BoxColor1, r.BoxColor2, r.BoxColor3,
                r.TargetLineTolerance, r.BoxColorTolerance, r.UseContrastFallback,
                _cfg.GlobalToleranceBoost, _cfg.GlobalEnhancedTracking, _cfg.MinTargetLinePixelsToStart, _cfg.MinBoxPixelsToStart);
        }

        private bool LabCanSave()
        {
            if (_labSourceBitmap == null || _labLiveTest == null || !_labLiveTest.PassedNormal) return false;
            foreach (var box in new[] { _labTargetHexBox, _labTrackHexBox, _labBox1HexBox, _labBox2HexBox, _labBox3HexBox })
            {
                string value = (box.Text ?? "").Trim();
                if ((value.Length == 0 || value.Equals("None", StringComparison.OrdinalIgnoreCase)) &&
                    (box == _labBox2HexBox || box == _labBox3HexBox)) continue;
                if (value.StartsWith("#")) value = value.Substring(1);
                if (value.Length != 6 || RodProfile.ParseHex(value, -1) < 0) return false;
            }
            return _burst == null || (_burst.Verified && _verifiedSettings == LabSettingsKey(BuildLabDraftRodProfile()));
        }

        private void RunLiveLabTrackerTest()
        {
            if (_labSourceBitmap == null || _labLiveBadgeText == null) return;
            var draft = BuildLabDraftRodProfile();
            _labLiveTest = BarImageAnalyzer.TestWithLiveTracker(_labSourceBitmap, _labAnalysis, draft, _cfg);
            _labLiveBadgeText.Text = _labLiveTest.Summary;

            bool valid = LabCanSave();
            _labSave.IsEnabled = _labApply.IsEnabled = valid;
            if (_burst != null)
            {
                _labLiveBadgeText.Text = valid
                    ? string.Format("Motion checked · {0}/{1} frames agree · Dim 45% {2}", _burst.Matches, _burst.Samples, _labLiveTest.PassedDimmed ? "OK" : "uncertain")
                    : "Unverified. Run Burst again while the bar moves, or Re-Auto for single-frame editing.";
            }
            if (valid && _burst != null && _labLiveTest.PassedDimmed)
            {
                _labLiveBadgeBorder.Background = _theme.GreenBg;
                _labLiveBadgeBorder.BorderBrush = _theme.Green;
                _labLiveBadgeText.Foreground = _theme.Green;
            }
            else if (valid)
            {
                _labLiveBadgeBorder.Background = _theme.AccentBg;
                _labLiveBadgeBorder.BorderBrush = _theme.Accent;
                _labLiveBadgeText.Foreground = _theme.Accent;
            }
            else
            {
                _labLiveBadgeBorder.Background = _theme.AmberBg;
                _labLiveBadgeBorder.BorderBrush = _theme.Amber;
                _labLiveBadgeText.Foreground = _theme.Amber;
            }

            RefreshLabPreviewImage();
        }

        private void LoadBitmapIntoColorLab(Bitmap bmp, string suggestedName)
        {
            LoadLabSample(bmp, suggestedName, null);
        }

        private void LoadLabSample(Bitmap bmp, string suggestedName, BurstCalibration burst)
        {
            InvalidateLabSample();
            _burst = burst;
            _verifiedSettings = burst != null && burst.Profile != null ? LabSettingsKey(burst.Profile) : null;
            _labSourceBitmap = bmp;
            _labAnalysis = BarImageAnalyzer.Analyze(bmp, _catalog);

            _suppressUiEvents = true;
            try
            {
                _labDescBox.Text = "Color Lab profile";
                if (_labAnalysis.Success)
                {
                    if (burst != null && burst.Profile != null)
                    {
                        var r = burst.Profile;
                        _labAnalysis.TrackColor = r.TrackColor;
                        _labAnalysis.TargetLineColor = r.TargetLineColor;
                        _labAnalysis.BoxColor1 = r.BoxColor1;
                        _labAnalysis.BoxColor2 = r.BoxColor2;
                        _labAnalysis.BoxColor3 = r.BoxColor3;
                        _labAnalysis.SuggestedTargetTolerance = r.TargetLineTolerance;
                        _labAnalysis.SuggestedBoxTolerance = r.BoxColorTolerance;
                        _labAnalysis.RecommendContrastFallback = r.UseContrastFallback;
                        _labAnalysis.DiagnosticNote = "Auto-selected palette · Line ±" + r.TargetLineTolerance + " · Bar ±" + r.BoxColorTolerance;
                    }
                    _labTrackHexBox.Text = RodProfile.ToHex(_labAnalysis.TrackColor, false);
                    _labTargetHexBox.Text = RodProfile.ToHex(_labAnalysis.TargetLineColor, false);
                    _labBox1HexBox.Text = RodProfile.ToHex(_labAnalysis.BoxColor1, false);
                    _labBox2HexBox.Text = RodProfile.ToHex(_labAnalysis.BoxColor2, true);
                    _labBox3HexBox.Text = RodProfile.ToHex(_labAnalysis.BoxColor3, true);

                    if (_labTolTargetBox != null) _labTolTargetBox.Text = _labAnalysis.SuggestedTargetTolerance.ToString(CultureInfo.InvariantCulture);
                    if (_labTolBoxBox != null) _labTolBoxBox.Text = _labAnalysis.SuggestedBoxTolerance.ToString(CultureInfo.InvariantCulture);
                    if (_labFpsBox != null) _labFpsBox.Text = _cfg.TargetFps.ToString(CultureInfo.InvariantCulture);
                    if (_labContrastCheck != null) _labContrastCheck.IsChecked = _labAnalysis.RecommendContrastFallback;

                    if ((burst == null || burst.Verified) && _labAnalysis.ClosestCatalogMatch != null && _labAnalysis.ClosestCatalogMatch.Rod != null
                        && _labAnalysis.ClosestCatalogMatch.Score >= 0.65)
                    {
                        _labMatchedCatalogRod = _labAnalysis.ClosestCatalogMatch.Rod;
                        _labUseMatchedBtn.Content = "Use '" + _labMatchedCatalogRod.Name + "'";
                        _labUseMatchedBtn.Visibility = Visibility.Visible;
                        _labNameBox.Text = _labMatchedCatalogRod.Name + " (My Colors)";
                    }
                    else
                    {
                        _labMatchedCatalogRod = null;
                        _labUseMatchedBtn.Visibility = Visibility.Collapsed;
                        _labNameBox.Text = string.IsNullOrWhiteSpace(suggestedName) ? "My Custom Rod" : suggestedName;
                    }
                }
            }
            finally
            {
                _suppressUiEvents = false;
            }

            _labStatusText.Text = !string.IsNullOrEmpty(_labAnalysis.DiagnosticNote) ? _labAnalysis.DiagnosticNote : _labAnalysis.Summary;
            RunLiveLabTrackerTest();
        }

        private void RefreshLabPreviewImage()
        {
            if (_labSourceBitmap == null || _labPreviewImage == null) return;
            if (_labEmptyStatePanel != null) _labEmptyStatePanel.Visibility = Visibility.Collapsed;
            bool showDim = _labDimPreviewToggle != null && _labDimPreviewToggle.IsChecked == true;
            var draft = BuildLabDraftRodProfile();
            using (var annotated = BarImageAnalyzer.RenderAnnotatedPreview(_labSourceBitmap, _labAnalysis, _labLiveTest, showDim, draft.TrackColor))
            {
                _labPreviewImage.Source = FreezeCaptureWindow.BitmapToImageSource(annotated);
            }
        }

        private void OnLabImageHoverEyedropper(object sender, MouseEventArgs e)
        {
            if (_labSourceBitmap == null || _labPreviewImage.ActualWidth <= 1 || _labPreviewImage.ActualHeight <= 1) return;
            var pos = e.GetPosition(_labPreviewImage);
            int px = (int)Math.Round(pos.X * _labSourceBitmap.Width / _labPreviewImage.ActualWidth);
            int py = (int)Math.Round(pos.Y * _labSourceBitmap.Height / _labPreviewImage.ActualHeight);
            int rgb = BarImageAnalyzer.SamplePixelRgb(_labSourceBitmap, px, py);
            string hex = RodProfile.ToHex(rgb, false);
            if (_labHoverSwatch != null) _labHoverSwatch.Background = MacroTheme.FromRgbInt(rgb, false);
            if (_labHoverText != null) _labHoverText.Text = string.Format("({0},{1})  {2}", px, py, hex);
        }

        private void OnLabImageClickEyedropper(object sender, MouseButtonEventArgs e)
        {
            if (_labSourceBitmap == null || _labPreviewImage.ActualWidth <= 1 || _labPreviewImage.ActualHeight <= 1) return;
            var pos = e.GetPosition(_labPreviewImage);
            int px = (int)Math.Round(pos.X * _labSourceBitmap.Width / _labPreviewImage.ActualWidth);
            int py = (int)Math.Round(pos.Y * _labSourceBitmap.Height / _labPreviewImage.ActualHeight);
            int rgb = BarImageAnalyzer.SamplePixelRgb(_labSourceBitmap, px, py);
            string hex = RodProfile.ToHex(rgb, false);

            switch (_eyedropperTargetCombo.SelectedIndex)
            {
                case 0: _labTargetHexBox.Text = hex; break;
                case 1: _labBox1HexBox.Text = hex; break;
                case 2: _labBox2HexBox.Text = hex; break;
                case 3: _labBox3HexBox.Text = hex; break;
                case 4: _labTrackHexBox.Text = hex; break;
            }
            _labStatusText.Text = string.Format("Picked {0} -> applied to {1}.", hex, _eyedropperTargetCombo.SelectedItem);
        }

        private async void OnLabOcrImageClick(object sender, RoutedEventArgs e)
        {
            if (_labOcrBusy || IsDisposed) return;
            if (_labSourceBitmap == null)
            {
                _labStatusText.Text = "Load or paste an image first.";
                return;
            }
            _labOcrBusy = true;
            if (_labOcrBtn != null) _labOcrBtn.IsEnabled = false;
            int generation = _labGeneration;
            _labStatusText.Text = "Running Windows OCR on image...";
            Bitmap copy = null;
            try
            {
                copy = new Bitmap(_labSourceBitmap);
                var catSnapshot = _catalog.ToList();
                var res = await Task.Run(() => RodOcrDetector.DetectRodFromBitmapAsync(copy, catSnapshot));
                if (IsDisposed || generation != _labGeneration) return;

                _labStatusText.Text = res != null && !string.IsNullOrEmpty(res.StatusMessage) ? res.StatusMessage : "OCR returned no result.";
                if (res != null && res.BestMatch != null && res.BestMatch.Rod != null)
                {
                    _labNameBox.Text = res.BestMatch.DetectedRodName ?? res.BestMatch.Rod.Name;
                    _labDescBox.Text = res.BestMatch.Rod.Description;
                }
            }
            catch (Exception ex)
            {
                if (!IsDisposed && generation == _labGeneration) _labStatusText.Text = "OCR error: " + ex.Message;
            }
            finally
            {
                if (copy != null) copy.Dispose();
                _labOcrBusy = false;
                if (!IsDisposed && _labOcrBtn != null) _labOcrBtn.IsEnabled = true;
            }
        }

        private void OnLabUseMatchedClick(object sender, RoutedEventArgs e)
        {
            if (_labMatchedCatalogRod == null) return;
            _cfg.EnsureCustomUiRodVisible(_labMatchedCatalogRod);
            SelectRodProfile(_labMatchedCatalogRod, true);
            RefreshRodList();
            SwitchTab(0);
        }

        private void OnLabApplyToActiveRodClick(object sender, RoutedEventArgs e)
        {
            if (_selectedRod == null || !LabCanSave()) return;
            var draft = BuildLabDraftRodProfile();
            _selectedRod.TrackColor = draft.TrackColor;
            _selectedRod.TargetLineColor = draft.TargetLineColor;
            _selectedRod.BoxColor1 = draft.BoxColor1;
            _selectedRod.BoxColor2 = draft.BoxColor2;
            _selectedRod.BoxColor3 = draft.BoxColor3;
            _selectedRod.ArrowColor = draft.ArrowColor;
            _selectedRod.TargetLineTolerance = draft.TargetLineTolerance;
            _selectedRod.BoxColorTolerance = draft.BoxColorTolerance;
            _selectedRod.ArrowTolerance = draft.ArrowTolerance;
            _selectedRod.DetectionFps = draft.DetectionFps;
            _selectedRod.UseContrastFallback = draft.UseContrastFallback;
            _selectedRod.AdaptiveDimming = true;

            UpsertUserRodOverride(_selectedRod);
            _cfg.EnsureCustomUiRodVisible(_selectedRod);
            _cfg.SelectedRodName = _selectedRod.Name;
            PersistAndApplyConfig();
            LoadSelectedRodIntoEditor();
            RefreshRodList();
            SwitchTab(0);
            _quickFeedbackText.Text = "Updated '" + _selectedRod.Name + "' with Color Lab colors & tolerances!";
            AppendLog("Color Lab applied to active rod '" + _selectedRod.Name + "'.");
        }

        private void OnLabSaveProfileClick(object sender, RoutedEventArgs e)
        {
            string name = (_labNameBox.Text ?? "").Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                _labStatusText.Text = "Rod Profile Name cannot be empty.";
                return;
            }

            if (!LabCanSave()) return;
            if (_catalog.Any(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                _labStatusText.Text = "Name already exists. Rename it or use Apply to Active.";
                return;
            }
            var prof = BuildLabDraftRodProfile();
            prof.Name = name;

            UpsertUserRodOverride(prof);
            _cfg.SelectedRodName = prof.Name;
            PersistAndApplyConfig();
            SelectRodProfile(prof, false);
            RefreshRodList();
            SwitchTab(0);
            _quickFeedbackText.Text = "Saved & activated custom rod '" + prof.Name + "'!";
        }

        private void OnDeleteSelectedCustomRodClick(object sender, RoutedEventArgs e)
        {
            if (_selectedRod == null || !_selectedRod.IsUserCreated)
            {
                _labStatusText.Text = "Only your own custom rods ([Mine]) can be deleted.";
                return;
            }
            string victim = _selectedRod.Name;
            if (_cfg.CustomRods != null)
                _cfg.CustomRods.RemoveAll(r => string.Equals(r.Name, victim, StringComparison.OrdinalIgnoreCase));
            _cfg.SelectedRodName = RodProfile.DefaultUiName;
            PersistAndApplyConfig();
            if (_catalog != null && _catalog.Count > 0) SelectRodProfile(_catalog[0], false);
            RefreshRodList();
            _labStatusText.Text = "Deleted custom rod '" + victim + "'.";
        }

        // =========================================================================
        // OVERLAYS, START/STOP & GLOBAL HOTKEYS (FIXED MODAL & TEXTBOX GUARDS!)
        // =========================================================================
        public void ToggleStartStop()
        {
            if (_engine.IsRunning)
            {
                _engine.Stop();
            }
            else
            {
                if (_testCastBusy || _testZoomBusy)
                {
                    AppendLog("Wait for the active Test Cast / Test Zoom action to finish before starting.");
                    return;
                }
                if (_overlaysVisible) HideOverlays(true);
                // Hand foreground focus directly to Roblox on the UI thread (clicking Start in FischMacro now focuses Roblox 100%!)
                IntPtr hwnd = ResolveTargetRobloxHwnd();
                if (hwnd != IntPtr.Zero) NativeMethods.TryFocusWindow(hwnd);
                _engine.Start();
            }
        }

        public void ToggleOverlays()
        {
            if (_overlaysVisible) HideOverlays(true);
            else ShowOverlays();
        }

        private void UpdateFindBoxSummaryUi()
        {
            if (_advFindBoxSummaryText != null)
            {
                string af = _cfg.AutoFindBoxOnStart ? "Auto-Find ON" : "Auto-Find OFF";
                string sb = _cfg.EnableShakeBox ? "Shake Box ON" : "Shake Box Closed";
                _advFindBoxSummaryText.Text = af + " · " + sb;
            }
            if (_findBoxCoordsText != null)
            {
                string shakeStr = _cfg.EnableShakeBox
                    ? _cfg.ShakeArea.ToString()
                    : "Closed / Hidden (watchdog uses Roblox center)";
                _findBoxCoordsText.Text = "Saved Fish Box: " + _cfg.FishArea + "   |   Shake Box: " + shakeStr;
            }
        }

        private void OnFindBoxSettingsChanged(object sender, RoutedEventArgs e)
        {
            if (_suppressUiEvents || IsDisposed) return;
            bool prevShakeEnabled = _cfg.EnableShakeBox;
            if (_autoFindBoxOnStartCheck != null) _cfg.AutoFindBoxOnStart = _autoFindBoxOnStartCheck.IsChecked == true;
            if (_enableShakeBoxCheck != null) _cfg.EnableShakeBox = _enableShakeBoxCheck.IsChecked == true;
            PersistAndApplyConfig();
            UpdateFindBoxSummaryUi();

            // Immediately close or open the Blue Shake Box overlay if Align Box overlays are currently visible
            if (_overlaysVisible && prevShakeEnabled != _cfg.EnableShakeBox)
            {
                if (!_cfg.EnableShakeBox && _shakeOverlay != null)
                {
                    try
                    {
                        _shakeOverlay.Closed -= OnAnyOverlayClosedExternally;
                        _shakeOverlay.Close();
                    }
                    catch { }
                    _shakeOverlay = null;
                }
                else if (_cfg.EnableShakeBox && _shakeOverlay == null)
                {
                    _shakeOverlay = new AreaOverlayWindow("SHAKE / WATCHDOG AREA  (Covers middle screen)", WpfColor.FromRgb(59, 130, 246), _cfg.ShakeArea, r => { _cfg.ShakeArea = r; });
                    _shakeOverlay.Closed += OnAnyOverlayClosedExternally;
                    _shakeOverlay.Show();
                }
            }

            if (_findBoxFeedbackText != null)
            {
                _findBoxFeedbackText.Foreground = _theme.Green;
                _findBoxFeedbackText.Text = "Saved.";
            }
            AppendLog(string.Format("Find Box settings updated: Auto-Find on Start={0}, Shake Box={1}.",
                _cfg.AutoFindBoxOnStart ? "ON" : "OFF", _cfg.EnableShakeBox ? "ON" : "Closed"));
        }

        private void OnFindBoxNowClick(object sender, RoutedEventArgs e)
        {
            if (IsDisposed) return;
            if (_overlaysVisible) HideOverlays(true);
            ScreenRect foundFish, foundShake;
            bool visual;
            string msg;
            bool ok = _engine.RunAutoFindBoxesNow(out foundFish, out foundShake, out visual, out msg);
            if (_findBoxFeedbackText != null)
            {
                _findBoxFeedbackText.Foreground = ok ? _theme.Green : _theme.Amber;
                _findBoxFeedbackText.Text = msg;
            }
            if (ok)
            {
                _tutBoxAlignedHint = true;
                RefreshFirstRunTutorialCard();
            }
            UpdateFindBoxSummaryUi();
        }

        private void OnEngineAreasAutoUpdated(ScreenRect fishArea, ScreenRect shakeArea, bool shakeIncluded)
        {
            if (IsDisposed) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (IsDisposed) return;
                bool changed = false;
                if (fishArea != null && fishArea.IsValid)
                {
                    _cfg.FishArea = fishArea.Clone();
                    changed = true;
                    if (_fishOverlay != null && _fishOverlay.IsLoaded) _fishOverlay.ApplyPhysicalRect(fishArea);
                }
                if (shakeIncluded && shakeArea != null && shakeArea.IsValid)
                {
                    _cfg.ShakeArea = shakeArea.Clone();
                    changed = true;
                    if (_shakeOverlay != null && _shakeOverlay.IsLoaded) _shakeOverlay.ApplyPhysicalRect(shakeArea);
                }
                if (changed)
                {
                    _cfg.Sanitize();
                    try { _cfg.Save(_configPath); } catch (Exception ex) { AppendLog("Config save error: " + ex.Message); }
                    UpdateFindBoxSummaryUi();
                }
            }));
        }

        private void ShowOverlays()
        {
            if (_overlaysVisible) return;
            _cfg.Sanitize();
            _fishOverlay = new AreaOverlayWindow("FISH BAR BOX  (Drag edges to match fishing bar)", WpfColor.FromRgb(239, 68, 68), _cfg.FishArea, r => { _cfg.FishArea = r; });
            _fishOverlay.Closed += OnAnyOverlayClosedExternally;
            _fishOverlay.Show();
            if (_cfg.EnableShakeBox)
            {
                _shakeOverlay = new AreaOverlayWindow("SHAKE / WATCHDOG AREA  (Covers middle screen)", WpfColor.FromRgb(59, 130, 246), _cfg.ShakeArea, r => { _cfg.ShakeArea = r; });
                _shakeOverlay.Closed += OnAnyOverlayClosedExternally;
                _shakeOverlay.Show();
            }
            _overlaysVisible = true;
            _overlayBtn.Content = "Lock Boxes (" + _cfg.ToggleOverlayKey + ")";
            AppendLog(_cfg.EnableShakeBox
                ? "Overlay boxes shown — align Red Box over the fishing bar, then press " + _cfg.ToggleOverlayKey + " to lock."
                : "Red Fish Box shown (Shake Box closed in Find Box Settings) — press " + _cfg.ToggleOverlayKey + " to lock.");
        }

        private void OnAnyOverlayClosedExternally(object sender, EventArgs e)
        {
            if (_overlaysVisible && !IsDisposed)
            {
                HideOverlays(true);
            }
        }

        private void HideOverlays(bool saveAndLog = true)
        {
            if (!_overlaysVisible) return;
            _overlaysVisible = false;
            if (_fishOverlay != null)
            {
                try
                {
                    _fishOverlay.Closed -= OnAnyOverlayClosedExternally;
                    if (saveAndLog && _fishOverlay.IsLoaded) _cfg.FishArea = _fishOverlay.GetPhysicalRect();
                    _fishOverlay.Close();
                }
                catch { }
                _fishOverlay = null;
            }
            if (_shakeOverlay != null)
            {
                try
                {
                    _shakeOverlay.Closed -= OnAnyOverlayClosedExternally;
                    if (saveAndLog && _shakeOverlay.IsLoaded) _cfg.ShakeArea = _shakeOverlay.GetPhysicalRect();
                    _shakeOverlay.Close();
                }
                catch { }
                _shakeOverlay = null;
            }
            if (!saveAndLog) return;
            _cfg.Sanitize();
            PersistAndApplyConfig();
            UpdateFindBoxSummaryUi();
            _tutBoxAlignedHint = true;
            RefreshFirstRunTutorialCard();
            if (_overlayBtn != null) _overlayBtn.Content = "Align Box (" + _cfg.ToggleOverlayKey + ")";
            AppendLog(_cfg.EnableShakeBox
                ? "Box areas saved: Fish=" + _cfg.FishArea + ", Shake=" + _cfg.ShakeArea
                : "Fish Box saved: Fish=" + _cfg.FishArea + " (Shake Box closed)");
        }

        private void OnResetAreasClick(object sender, RoutedEventArgs e)
        {
            if (_overlaysVisible) HideOverlays(true);
            var fresh = new MacroConfig();
            _cfg.FishArea = fresh.FishArea;
            if (_cfg.EnableShakeBox) _cfg.ShakeArea = fresh.ShakeArea;
            PersistAndApplyConfig();
            UpdateFindBoxSummaryUi();
            AppendLog("Box areas reset to current screen resolution: Fish=" + _cfg.FishArea);
        }

        private void OnHotkeyPollTick(object sender, EventArgs e)
        {
            if (IsDisposed) return;

            bool startDown = IsKeyDown(_cfg.StartStopKey);
            bool overlayDown = IsKeyDown(_cfg.ToggleOverlayKey);
            bool freezeDown = IsKeyDown(_cfg.FreezeDetectKey);
            bool emergencyDown = IsKeyDown(_cfg.EmergencyStopKey);

            // Capture rising edges & update _prev* BEFORE invoking any handler (prevents re-entrancy on ShowDialog!)
            bool startPressed = startDown && !_prevStartDown;
            bool overlayPressed = overlayDown && !_prevOverlayDown;
            bool freezePressed = freezeDown && !_prevFreezeDown;
            bool emergencyPressed = emergencyDown && !_prevEmergencyDown;

            _prevStartDown = startDown;
            _prevOverlayDown = overlayDown;
            _prevFreezeDown = freezeDown;
            _prevEmergencyDown = emergencyDown;

            // Emergency stop ALWAYS works (even inside modals, TextBoxes, or with modifier keys held!)
            if (emergencyPressed && _engine.IsRunning)
            {
                _engine.Stop();
                AppendLog("EMERGENCY STOP (" + _cfg.EmergencyStopKey + ") triggered!");
                return;
            }

            if (_inModalDialog) return;
            if (Keyboard.FocusedElement is TextBox) return;

            // Ignore Shift/Ctrl/Alt chords (e.g., Alt+F8, Ctrl+F6) so system/IDE shortcuts never misfire!
            bool anyModifierDown =
                (NativeMethods.GetAsyncKeyState(0x10) & 0x8000) != 0 ||
                (NativeMethods.GetAsyncKeyState(0x11) & 0x8000) != 0 ||
                (NativeMethods.GetAsyncKeyState(0x12) & 0x8000) != 0;
            if (anyModifierDown) return;

            if (startPressed) ToggleStartStop();
            if (overlayPressed) ToggleOverlays();
            if (freezePressed) RunFreezeScreenCapture();
        }

        private static bool IsKeyDown(string keyName)
        {
            ushort vk = NativeMethods.CharToVk(keyName);
            if (vk == 0) return false;
            return (NativeMethods.GetAsyncKeyState(vk) & 0x8000) != 0;
        }

        // =========================================================================
        // TELEMETRY & LOGGING (COALESCED UI DISPATCH + BOUNDED LOG)
        // =========================================================================
        private void OnEngineTelemetry(MacroTelemetry t)
        {
            if (IsDisposed || t == null) return;
            Interlocked.Exchange(ref _pendingTelemetry, t);
            if (Interlocked.Exchange(ref _telemetryScheduled, 1) != 0) return;

            Dispatcher.BeginInvoke(new Action(() =>
            {
                Interlocked.Exchange(ref _telemetryScheduled, 0);
                if (IsDisposed) return;
                var latest = Interlocked.Exchange(ref _pendingTelemetry, null);
                if (latest != null)
                {
                    _lastRenderedTelemetry = latest;
                    ApplyTelemetryToUi(latest);
                }
            }), DispatcherPriority.Background);
        }

        private void ApplyTelemetryToUi(MacroTelemetry t)
        {
            if (IsDisposed || t == null || _statusBadgeText == null) return;
            _statusBadgeText.Text = t.State.ToString().ToUpperInvariant();
            if (t.State == MacroState.Fishing)
            {
                _statusBadge.Background = _theme.GreenBg;
                _statusBadge.BorderBrush = _theme.Green;
                _statusBadgeText.Foreground = _theme.Green;
            }
            else if (t.State == MacroState.Casting || t.State == MacroState.Shaking)
            {
                _statusBadge.Background = _theme.AmberBg;
                _statusBadge.BorderBrush = _theme.Amber;
                _statusBadgeText.Foreground = _theme.Amber;
            }
            else if (t.State == MacroState.Idle)
            {
                _statusBadge.Background = _theme.AccentBg;
                _statusBadge.BorderBrush = _theme.Accent;
                _statusBadgeText.Foreground = _theme.Accent;
            }
            else
            {
                _statusBadge.Background = _theme.BgElevated;
                _statusBadge.BorderBrush = _theme.BorderStrong;
                _statusBadgeText.Foreground = _theme.TextSecondary;
            }

            _fpsText.Text = t.ActualFps > 1 ? string.Format("{0:0} FPS", t.ActualFps) : "-- FPS";
            if (t.ScanMs > 0) _fpsText.Text += string.Format(" · Scan {0:0.0} ms", t.ScanMs);
            _headerDetailText.Text = t.StatusDetail ?? "";

            if (_cfg.ShowLivePreview)
                RenderLiveTrackerCanvas(t);
        }

        private void RenderLiveTrackerCanvas(MacroTelemetry t)
        {
            if (_liveTrackerCanvas == null) return;
            _liveTrackerCanvas.Children.Clear();
            var f = t.LastFrame;
            if (f == null || f.FrameWidth <= 0 || (!f.BoxFound && !f.TargetFound))
            {
                _liveTrackerInfoText.Text = "No fishing bar on screen (IDLE / Waiting)...";
                return;
            }

            double cw = _liveTrackerCanvas.ActualWidth > 40 ? _liveTrackerCanvas.ActualWidth : 340;
            double ch = _liveTrackerCanvas.ActualHeight > 20 ? _liveTrackerCanvas.ActualHeight : 54;
            double scale = cw / f.FrameWidth;

            if (f.BoxFound)
            {
                double bx = f.BoxLeftX * scale;
                double bw = Math.Max(6, f.BoxLengthPx * scale);
                var box = new System.Windows.Shapes.Rectangle
                {
                    Width = bw,
                    Height = ch - 12,
                    RadiusX = 4,
                    RadiusY = 4,
                    Fill = t.IsHoldingMouse ? _theme.GreenBg : _theme.AccentBg,
                    Stroke = t.IsHoldingMouse ? _theme.Green : _theme.Accent,
                    StrokeThickness = 2
                };
                Canvas.SetLeft(box, bx);
                Canvas.SetTop(box, 6);
                _liveTrackerCanvas.Children.Add(box);
            }

            if (f.TargetFound)
            {
                double tx = f.TargetLineX * scale;
                var line = new System.Windows.Shapes.Rectangle
                {
                    Width = 4,
                    Height = ch - 4,
                    RadiusX = 2,
                    RadiusY = 2,
                    Fill = _theme.Red
                };
                Canvas.SetLeft(line, Math.Max(0, tx - 2));
                Canvas.SetTop(line, 2);
                _liveTrackerCanvas.Children.Add(line);
            }

            _liveTrackerInfoText.Text = string.Format(CultureInfo.InvariantCulture,
                "{0} ({1}ms) | {2:0.0}s | {3}",
                t.IsHoldingMouse ? "HOLD" : "REL",
                t.LastControl != null ? t.LastControl.CurrentHoldDwellMs : 0,
                t.CatchElapsedSec,
                f.TrackingMode);
        }

        private void OnEngineRunningChanged(bool running)
        {
            if (IsDisposed) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (IsDisposed) return;
                UpdateHeaderHotkeyLabels();
            }));
        }

        private void UpdateHeaderHotkeyLabels()
        {
            if (_startStopBtn == null) return;
            bool running = _engine.IsRunning;
            _startStopBtn.Content = (running ? "Stop (" : "Start (") + _cfg.StartStopKey + ")";
            _startStopBtn.Background = running ? _theme.RedBg : _theme.GreenBg;
            _startStopBtn.Foreground = running ? _theme.Red : _theme.Green;
            _startStopBtn.BorderBrush = running ? _theme.Red : _theme.Green;
            if (_overlayBtn != null)
                _overlayBtn.Content = (_overlaysVisible ? "Lock Boxes (" : "Align Box (") + _cfg.ToggleOverlayKey + ")";
            if (_freezeBtn != null)
                _freezeBtn.Content = "Grab Bar (" + _cfg.FreezeDetectKey + ")";
            if (!running && _headerDetailText != null && (_lastRenderedTelemetry == null || _lastRenderedTelemetry.State == MacroState.Stopped))
            {
                _headerDetailText.Text = "1) Choose Rod   2) Align Red Box (" + _cfg.ToggleOverlayKey + ")   3) Focus Roblox & Press " + _cfg.StartStopKey;
            }
            if (_labFreezeBtn != null)
                _labFreezeBtn.Content = "Freeze & Crop (" + _cfg.FreezeDetectKey + ")";
            if (_labSubtitleText != null)
                _labSubtitleText.Text = "Align the red box with " + _cfg.ToggleOverlayKey + ". Use Burst while the fish moves to compare colors across nine frames.";
            if (_labEmptyHintText != null)
                _labEmptyHintText.Text = "Press " + _cfg.FreezeDetectKey + " mid-minigame, click Snap Red Box, or press Ctrl+V to paste a bar screenshot.";
            RefreshFirstRunTutorialCard();
        }

        private void OnEngineLog(string msg)
        {
            if (IsDisposed) return;
            if (_externalLogger != null) _externalLogger(msg);
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!IsDisposed) AppendLog(msg);
            }));
        }

        private void AppendLog(string msg)
        {
            if (string.IsNullOrEmpty(msg)) return;
            string line = string.Format("[{0:HH:mm:ss}] {1}", DateTime.Now, msg);
            _logHistory.Add(line);
            if (_logHistory.Count > 120) _logHistory.RemoveAt(0);
            if (_activityLogBox != null && _cfg.ShowActivityLog)
            {
                if (_activityLogBox.LineCount > 150)
                {
                    _activityLogBox.Text = string.Join(Environment.NewLine, _logHistory);
                }
                else
                {
                    _activityLogBox.AppendText((_activityLogBox.Text.Length > 0 ? Environment.NewLine : "") + line);
                }
                _activityLogBox.ScrollToEnd();
            }
        }

        private void ReplayLogHistoryToBox()
        {
            if (_activityLogBox == null) return;
            _activityLogBox.Text = string.Join(Environment.NewLine, _logHistory);
            _activityLogBox.ScrollToEnd();
        }

        public void RaiseThemeToggle(bool dark)
        {
            _cfg.DarkTheme = dark;
            PersistAndApplyConfig();
            ApplyTheme(dark ? MacroTheme.CreateDark() : MacroTheme.CreateLight());
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            _engine.TelemetryUpdated -= OnEngineTelemetry;
            _engine.LogMessage -= OnEngineLog;
            _engine.RunningStateChanged -= OnEngineRunningChanged;
            _engine.AreasAutoUpdated -= OnEngineAreasAutoUpdated;

            Action cleanupUi = () =>
            {
                try { this.PreviewKeyDown -= OnViewPreviewKeyDown; } catch { }
                try
                {
                    _hotkeyTimer.Tick -= OnHotkeyPollTick;
                    _hotkeyTimer.Stop();
                }
                catch { }
                HideOverlays(false);
                if (_labSourceBitmap != null) { _labSourceBitmap.Dispose(); _labSourceBitmap = null; }
            };

            if (Dispatcher == null || Dispatcher.CheckAccess())
            {
                cleanupUi();
            }
            else if (!Dispatcher.HasShutdownStarted)
            {
                try { Dispatcher.BeginInvoke(cleanupUi); } catch { }
            }
        }

        private static Bitmap BitmapSourceToDrawingBitmap(BitmapSource src)
        {
            using (var ms = new MemoryStream())
            {
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(src));
                enc.Save(ms);
                ms.Position = 0;
                // Clone into detached Bitmap before disposing MemoryStream (prevents GDI+ ExternalException!)
                using (var tmp = new Bitmap(ms))
                {
                    return new Bitmap(tmp);
                }
            }
        }

        private static double ParseD(string s, double fallback)
        {
            double v;
            return double.TryParse((s ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : fallback;
        }

        private static int ParseI(string s, int fallback)
        {
            int v;
            return int.TryParse((s ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : fallback;
        }
    }
}
