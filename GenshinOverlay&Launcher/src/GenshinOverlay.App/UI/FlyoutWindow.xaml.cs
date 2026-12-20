using System.Globalization;
using System.Security.Principal;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using GenshinOverlay.App.Native;
using GenshinOverlay.App.Services;
using GenshinOverlay.Core.Combat;
using GenshinOverlay.Core.Config;
using GenshinOverlay.Core.Launcher;
using GenshinOverlay.Core.Layout;
using GenshinOverlay.Core.Models;
using GenshinOverlay.Core.Monitoring;
using GenshinOverlay.Core.Vision;
using Microsoft.Win32;

namespace GenshinOverlay.App.UI;

public partial class FlyoutWindow : Window
{
    private sealed record SlotPickerItem(string Id, string DisplayName);
    private sealed record WhiteBoxModeOption(WhiteBoxDisplayMode Mode, string Label);
    private sealed record StripModeOption(StripFillMode Mode, string Label);
    private sealed record RefreshRateOption(int Hz, string Label);
    private sealed record MacroModeOption(MacroMode Mode, string Label);
    private sealed record MacroCornerOption(MacroIndicatorCorner Corner, string Label);

    private static readonly MacroCornerOption[] MacroCornerOptions =
    [
        new(MacroIndicatorCorner.None, "None (no marker)"),
        new(MacroIndicatorCorner.BottomLeft, "Bottom-Left"),
        new(MacroIndicatorCorner.BottomRight, "Bottom-Right"),
        new(MacroIndicatorCorner.TopLeft, "Top-Left"),
        new(MacroIndicatorCorner.TopRight, "Top-Right")
    ];

    private static readonly MacroModeOption[] MacroModeOptions =
    [
        new(MacroMode.ToggleRepeat, "Toggle Repeat"),
        new(MacroMode.HoldRepeat, "Hold Repeat"),
        new(MacroMode.SimpleSequence, "Simple Sequence")
    ];

    private static readonly StripModeOption[] StripModeOptions =
    [
        new(StripFillMode.Solid, "Solid (Green / Red)"),
        new(StripFillMode.DrainingProgress, "Draining Progress Bar")
    ];

    private static readonly RefreshRateOption[] RefreshRateOptions =
    [
        new(30, "30 Hz"),
        new(60, "60 Hz")
    ];

    private static readonly WhiteBoxModeOption[] WhiteBoxModeOptions =
    [
        new(WhiteBoxDisplayMode.PriorityOrder, "Priority Order (first active)"),
        new(WhiteBoxDisplayMode.ItemTimerOnly, "Item / Passive Timer Only"),
        new(WhiteBoxDisplayMode.SkillEOnly, "Skill (E) Only"),
        new(WhiteBoxDisplayMode.BurstQOnly, "Burst (Q) Only"),
        new(WhiteBoxDisplayMode.Disabled, "Disabled (always native)")
    ];

    private readonly AppConfig _config;
    private readonly AppConfigStore _configStore;
    private readonly RosterManager _roster;
    private readonly Func<LauncherSettings, (bool Success, string Message)> _launchAction;
    private readonly Func<HotkeyConfig, (bool Success, string? Error)> _applyHotkeyAction;
    private readonly Action _suspendHotkeyAction;
    private readonly Func<HotkeyConfig, (bool Success, string? Error)> _applyRedetectHotkeyAction;
    private readonly Action _suspendRedetectHotkeyAction;
    private readonly Func<HudDetectionResult> _redetectHudAction;
    private readonly Action _clearHudCacheAction;
    private readonly Func<int> _getHudCacheCount;
    private readonly Action _onOverlaySettingsChanged;
    private readonly Action _previewOverlayAction;
    private readonly Action _onMacrosChanged;
    private readonly Action _stopAllMacrosAction;
    private readonly Func<IReadOnlyCollection<string>> _getRunningMacroIds;
    private readonly Action _previewMacroMarkersAction;
    private readonly Action _onCombatConfigChanged;
    private readonly Func<CombatEngineSnapshot> _getCombatSnapshot;
    private readonly Func<bool> _isHookActive;
    private readonly Action _resetCombatTimers;
    private readonly Action _exitAction;
    private readonly bool _isPopout;
    private readonly Action? _popOutAction;
    private readonly Action? _onAnyConfigSaved;
    private readonly Action<bool>? _setDialogueDiagEnabled;
    private readonly Action? _resetDialogueDiag;
    private readonly DispatcherTimer _liveTimerRefresh;

    private HwndSource? _hwndSource;
    private bool _loadingControls;
    private bool _suppressDeactivate;
    private bool _capturingHotkey;
    private bool _capturingRedetectHotkey;
    private string? _capturingCombatBindTag;
    private bool _capturingMacroTrigger;
    private bool _capturingMacroTarget;
    private int? _capturingMacroStepIndex;
    private string? _editingMacroId;
    private HotkeyModifiers _editingMacroTriggerMods = HotkeyModifiers.Alt;
    private int _editingMacroTriggerVk = 0x46;
    private int _editingMacroTargetVk = 0x46;
    private List<MacroSequenceStep> _editingMacroSteps = [];
    private HashSet<string> _runningMacroIds = new(StringComparer.Ordinal);
    private bool _isGameFocusedForUi;
    private bool _creatingNewTeam;
    private string? _editingCharacterId;
    private List<WhiteBoxTimerKind> _editingPriorityOrder =
    [
        WhiteBoxTimerKind.ItemTimer,
        WhiteBoxTimerKind.SkillE,
        WhiteBoxTimerKind.BurstQ
    ];
    private DateTime _lastDeactivatedUtc = DateTime.MinValue;

    public FlyoutWindow(
        AppConfig config,
        AppConfigStore configStore,
        Func<LauncherSettings, (bool Success, string Message)> launchAction,
        Func<HotkeyConfig, (bool Success, string? Error)> applyHotkeyAction,
        Action suspendHotkeyAction,
        Func<HotkeyConfig, (bool Success, string? Error)> applyRedetectHotkeyAction,
        Action suspendRedetectHotkeyAction,
        Func<HudDetectionResult> redetectHudAction,
        Action clearHudCacheAction,
        Func<int> getHudCacheCount,
        Action onOverlaySettingsChanged,
        Action previewOverlayAction,
        Action onMacrosChanged,
        Action stopAllMacrosAction,
        Func<IReadOnlyCollection<string>> getRunningMacroIds,
        Action previewMacroMarkersAction,
        Action onCombatConfigChanged,
        Func<CombatEngineSnapshot> getCombatSnapshot,
        Func<bool> isHookActive,
        Action resetCombatTimers,
        Action exitAction,
        bool isPopout = false,
        Action? popOutAction = null,
        Action? onAnyConfigSaved = null,
        Action<bool>? setDialogueDiagEnabled = null,
        Action? resetDialogueDiag = null)
    {
        InitializeComponent();

        _config = config;
        _configStore = configStore;
        _roster = new RosterManager(config);
        _launchAction = launchAction;
        _applyHotkeyAction = applyHotkeyAction;
        _suspendHotkeyAction = suspendHotkeyAction;
        _applyRedetectHotkeyAction = applyRedetectHotkeyAction;
        _suspendRedetectHotkeyAction = suspendRedetectHotkeyAction;
        _redetectHudAction = redetectHudAction;
        _clearHudCacheAction = clearHudCacheAction;
        _getHudCacheCount = getHudCacheCount;
        _onOverlaySettingsChanged = onOverlaySettingsChanged;
        _previewOverlayAction = previewOverlayAction;
        _onMacrosChanged = onMacrosChanged;
        _stopAllMacrosAction = stopAllMacrosAction;
        _getRunningMacroIds = getRunningMacroIds;
        _previewMacroMarkersAction = previewMacroMarkersAction;
        _onCombatConfigChanged = onCombatConfigChanged;
        _getCombatSnapshot = getCombatSnapshot;
        _isHookActive = isHookActive;
        _resetCombatTimers = resetCombatTimers;
        _exitAction = exitAction;
        _isPopout = isPopout;
        _popOutAction = popOutAction;
        _onAnyConfigSaved = onAnyConfigSaved;
        _setDialogueDiagEnabled = setDialogueDiagEnabled;
        _resetDialogueDiag = resetDialogueDiag;

        ConfigureWindowChromeMode();

        _liveTimerRefresh = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(100)
        };
        _liveTimerRefresh.Tick += (_, _) => RefreshLiveTimersPanel();

        CharWhiteBoxModeComboBox.ItemsSource = WhiteBoxModeOptions;
        OverlayStripModeComboBox.ItemsSource = StripModeOptions;
        OverlayRefreshComboBox.ItemsSource = RefreshRateOptions;
        MacroModeComboBox.ItemsSource = MacroModeOptions;
        MacroIndicatorCornerComboBox.ItemsSource = MacroCornerOptions;

        LoadConfigIntoControls();
        RefreshRosterUi();
        RefreshMacroUi();
        UpdateElevationStatusText();
        SelectTab(_config.LastSelectedTab, persist: false);
        FooterConfigText.Text = $"v0.1.0  •  {_configStore.ConfigFilePath}";

        SourceInitialized += OnWindowSourceInitialized;
        Closed += OnWindowClosed;
        PreviewKeyDown += OnWindowPreviewKeyDown;

        if (_isPopout)
        {
            Loaded += (_, _) =>
            {
                RefreshLiveTimersPanel();
                _liveTimerRefresh.Start();
            };
        }
        else
        {
            Deactivated += OnWindowDeactivated;
        }
    }

    private void ConfigureWindowChromeMode()
    {
        Topmost = true;
        if (_isPopout)
        {
            WindowStyle = WindowStyle.SingleBorderWindow;
            AllowsTransparency = false;
            Background = (Brush)FindResource("WindowBaseBgBrush");
            ShowInTaskbar = true;
            ResizeMode = ResizeMode.CanResize;
            MinWidth = 420;
            MinHeight = 520;
            Width = 456;
            Height = 640;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            RootCard.Margin = new Thickness(0);
            RootCard.CornerRadius = new CornerRadius(0);
            RootCard.BorderThickness = new Thickness(0);
            RootCard.Effect = null;

            PopOutButton.Visibility = Visibility.Collapsed;
            FooterActionButton.Content = "Close";
        }
        else
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;

            PopOutButton.Visibility = Visibility.Visible;
            FooterActionButton.Content = "Exit App";
        }
    }

    public void SetDialogueDiagToggleState(bool enabled)
    {
        _loadingControls = true;
        try
        {
            DialogueDiagEnabledCheckBox.IsChecked = enabled;
            if (!enabled)
            {
                DialogueDiagLiveStatusText.Text = "Off";
                DialogueDiagLogText.Text = "No transitions yet.";
            }
        }
        finally
        {
            _loadingControls = false;
        }
    }

    public void UpdateDialogueDiagnostic(
        DialogueDiagnosticSnapshot snapshot,
        IReadOnlyList<DialogueTransitionLogEntry> transitions)
    {
        var enabled = DialogueDiagEnabledCheckBox.IsChecked == true;
        if (!enabled)
        {
            DialogueDiagLiveStatusText.Text = "Off";
            return;
        }

        var sign = snapshot.DeltaWhitePixels >= 0 ? "+" : string.Empty;
        var flags =
            $"{(snapshot.HasSeparator ? "S" : "-")}{(snapshot.HasBottomDiamond ? "D" : "-")}{(snapshot.HasTopLeftControl ? "T" : "-")}";
        DialogueDiagLiveStatusText.Text =
            $"{snapshot.State} [{flags}]  px:{snapshot.WhitePixelCount} ({sign}{snapshot.DeltaWhitePixels})  gap:{snapshot.RightGapRatio:P0}  sim:{snapshot.SimulatedClickCount}  {snapshot.CaptureAndAnalyzeMs:0.0}ms";

        if (transitions.Count == 0)
        {
            DialogueDiagLogText.Text = "No transitions yet.";
            return;
        }

        var lines = transitions
            .Take(8)
            .Select(e =>
            {
                var clickMark = e.SimulatedClick ? " *CLICK*" : string.Empty;
                var dSign = e.DeltaWhitePixels >= 0 ? "+" : string.Empty;
                return $"{e.TimestampUtc.ToLocalTime():HH:mm:ss.ff}  {e.State,-11}{clickMark}  px:{e.WhitePixelCount} ({dSign}{e.DeltaWhitePixels})  {e.Reason}";
            });
        DialogueDiagLogText.Text = string.Join(Environment.NewLine, lines);
    }

    private void OnDialogueDiagToggleChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingControls)
        {
            return;
        }

        var enabled = DialogueDiagEnabledCheckBox.IsChecked == true;
        _setDialogueDiagEnabled?.Invoke(enabled);
        ShowLaunchFeedback(
            true,
            enabled
                ? "Dialogue diagnostic active (read-only). Open a conversation in Genshin to see the top-center pill."
                : "Dialogue diagnostic stopped.");
    }

    private void OnResetDialogueDiagClick(object sender, RoutedEventArgs e)
    {
        _resetDialogueDiag?.Invoke();
    }

    public void RefreshFromSharedConfig()
    {
        _loadingControls = true;
        try
        {
            LoadConfigIntoControls();
            RefreshRosterUi();
            RefreshMacroUi();
        }
        finally
        {
            _loadingControls = false;
        }
    }

    private void OnWindowSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != nint.Zero)
        {
            _hwndSource = HwndSource.FromHwnd(hwnd);
            _hwndSource?.AddHook(WndProc);

            if (_isPopout)
            {
                ApplyDarkTitleBar(hwnd);
            }
        }
    }

    private static void ApplyDarkTitleBar(nint hwnd)
    {
        try
        {
            var dark = 1;
            if (Win32Interop.DwmSetWindowAttribute(hwnd, Win32Interop.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int)) != 0)
            {
                _ = Win32Interop.DwmSetWindowAttribute(hwnd, Win32Interop.DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1, ref dark, sizeof(int));
            }

            // COLORREF is 0x00BBGGRR
            var captionBgr = 0x00100C0C; // #0C0C10
            var textBgr = 0x00F9F5F4;    // #F4F5F9
            var borderBgr = 0x00262220;  // #202226

            _ = Win32Interop.DwmSetWindowAttribute(hwnd, Win32Interop.DWMWA_CAPTION_COLOR, ref captionBgr, sizeof(int));
            _ = Win32Interop.DwmSetWindowAttribute(hwnd, Win32Interop.DWMWA_TEXT_COLOR, ref textBgr, sizeof(int));
            _ = Win32Interop.DwmSetWindowAttribute(hwnd, Win32Interop.DWMWA_BORDER_COLOR, ref borderBgr, sizeof(int));
        }
        catch
        {
            // Ignore on older Windows builds.
        }
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _liveTimerRefresh.Stop();

        if (_capturingHotkey)
        {
            StopHotkeyCapture();
            _ = _applyHotkeyAction(_config.FlyoutHotkey);
        }

        if (_capturingRedetectHotkey)
        {
            StopRedetectHotkeyCapture();
            _ = _applyRedetectHotkeyAction(_config.RedetectHudHotkey);
        }

        StopCombatKeybindCapture();
        StopMacroKeyCaptures();

        if (_hwndSource is not null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (!IsAnyKeyCaptureActive())
        {
            return nint.Zero;
        }

        if (msg == Win32Interop.WM_CHAR)
        {
            handled = true;
            return nint.Zero;
        }

        if (msg is Win32Interop.WM_KEYDOWN or Win32Interop.WM_SYSKEYDOWN)
        {
            var vk = wParam.ToInt32();
            handled = true;

            if (_capturingHotkey)
            {
                HandleHotkeyCaptureVirtualKey(vk);
            }
            else if (_capturingRedetectHotkey)
            {
                HandleRedetectHotkeyCaptureVirtualKey(vk);
            }
            else if (_capturingMacroTrigger)
            {
                HandleMacroTriggerCaptureVirtualKey(vk);
            }
            else if (_capturingMacroTarget)
            {
                HandleMacroTargetCaptureVirtualKey(vk);
            }
            else if (_capturingMacroStepIndex is int stepIdx)
            {
                HandleMacroStepCaptureVirtualKey(stepIdx, vk);
            }
            else if (_capturingCombatBindTag is not null)
            {
                HandleCombatKeybindCaptureVirtualKey(vk);
            }
        }

        return nint.Zero;
    }

    private bool IsAnyKeyCaptureActive() =>
        _capturingHotkey ||
        _capturingRedetectHotkey ||
        _capturingMacroTrigger ||
        _capturingMacroTarget ||
        _capturingMacroStepIndex.HasValue ||
        _capturingCombatBindTag is not null;

    public void UpdateGameState(GameProcessSnapshot snapshot)
    {
        _isGameFocusedForUi = snapshot.IsForeground;
        var (label, dotColor) = snapshot.Status switch
        {
            GameRunStatus.RunningFocused => ($"Focused ({snapshot.ProcessName})", Color.FromRgb(0x34, 0xD3, 0x99)),
            GameRunStatus.RunningBackground => ($"Running ({snapshot.ProcessName})", Color.FromRgb(0xFB, 0xBF, 0x24)),
            _ => ("Not Running", Color.FromRgb(0x6E, 0x74, 0x87))
        };

        StatusText.Text = label;
        StatusDot.Fill = new SolidColorBrush(dotColor);

        TeamSessionDetail.Text = snapshot.IsRunning
            ? $"Detected {snapshot.ProcessName} (PID {snapshot.ProcessId})." +
              (snapshot.IsForeground ? " Currently focused." : " Running in background.")
            : "Waiting for GenshinImpact.exe or YuanShen.exe.";

        TelProcess.Text = snapshot.IsRunning
            ? $"{snapshot.ProcessName} (PID {snapshot.ProcessId})"
            : "—";
        TelFocus.Text = snapshot.IsRunning
            ? (snapshot.IsForeground ? "Foreground (Focused)" : "Background")
            : "Not focused";

        if (!snapshot.ClientRect.IsEmpty)
        {
            TelClientRect.Text = $"{snapshot.ClientRect.Width}×{snapshot.ClientRect.Height} at ({snapshot.ClientRect.X}, {snapshot.ClientRect.Y})";
            TelAspect.Text = FormatAspectRatio(snapshot.ClientRect.Width, snapshot.ClientRect.Height);
        }
        else
        {
            TelClientRect.Text = "—";
            TelAspect.Text = "—";
        }

        UpdateMacroStatusBanner();
    }

    public void UpdateRunningMacros(IReadOnlyCollection<string> runningIds)
    {
        _runningMacroIds = new HashSet<string>(runningIds, StringComparer.Ordinal);
        RefreshMacroUi();
    }

    public void SetHotkeyStatus(bool success, string? error)
    {
        if (!_config.FlyoutHotkey.Enabled)
        {
            HotkeyStatusText.Text = "Disabled";
            HotkeyStatusText.Foreground = (Brush)FindResource("TextMutedBrush");
            return;
        }

        if (success)
        {
            HotkeyStatusText.Text = $"Registered: {_config.FlyoutHotkey.FormatDisplayString()}";
            HotkeyStatusText.Foreground = (Brush)FindResource("SuccessBrush");
        }
        else
        {
            HotkeyStatusText.Text = error ?? "Could not register hotkey.";
            HotkeyStatusText.Foreground = (Brush)FindResource("DangerBrush");
        }
    }

    public void SetRedetectHotkeyStatus(bool success, string? error)
    {
        if (!_config.RedetectHudHotkey.Enabled)
        {
            RedetectHotkeyStatusText.Text = "Disabled";
            RedetectHotkeyStatusText.Foreground = (Brush)FindResource("TextMutedBrush");
            return;
        }

        if (success)
        {
            RedetectHotkeyStatusText.Text = $"Registered: {_config.RedetectHudHotkey.FormatDisplayString()}";
            RedetectHotkeyStatusText.Foreground = (Brush)FindResource("SuccessBrush");
        }
        else
        {
            RedetectHotkeyStatusText.Text = error ?? "Could not register hotkey.";
            RedetectHotkeyStatusText.Foreground = (Brush)FindResource("DangerBrush");
        }
    }

    public void UpdateHudDetectionState(HudDetectionResult result)
    {
        var cacheCount = _getHudCacheCount();
        if (result.IsHudVisible)
        {
            if (result.IsPartialPartyWarning)
            {
                HudBadgeText.Text = $"Partial ({result.SlotBoxes.Count})";
                HudBadgeText.Foreground = (Brush)FindResource("WarningBrush");
                HudBadgeBorder.Background = (Brush)FindResource("WarningSoftBgBrush");
            }
            else
            {
                HudBadgeText.Text = $"Visible ({result.SlotBoxes.Count}/4)";
                HudBadgeText.Foreground = (Brush)FindResource("SuccessBrush");
                HudBadgeBorder.Background = new SolidColorBrush(Color.FromArgb(0x28, 0x34, 0xD3, 0x99));
            }

            HudCacheStatusText.Text = result.FromCache
                ? $"Cached snap-in ({cacheCount} saved)"
                : $"Live detected ({cacheCount} saved)";

            var firstBox = result.SlotBoxes.Values.FirstOrDefault();
            var activeText = result.DetectedActiveSlot is PartySlotIndex a ? $"  •  Active #{(int)a}" : string.Empty;
            HudBoxGeometryText.Text = firstBox.IsEmpty ? "—" : $"{firstBox.Width}×{firstBox.Height} px{activeText}";
            HudDpiText.Text = $"{Math.Round(result.DpiScale * 100)}%";
        }
        else
        {
            HudBadgeText.Text = result.ClientRect.IsEmpty ? "Waiting" : "Auto-Hidden";
            HudBadgeText.Foreground = (Brush)FindResource("TextSecondaryBrush");
            HudBadgeBorder.Background = new SolidColorBrush(Color.FromArgb(0x1E, 0xFF, 0xFF, 0xFF));
            HudCacheStatusText.Text = cacheCount == 0 ? "Not calibrated" : $"{cacheCount} cached resolution(s)";
            HudBoxGeometryText.Text = "—";
            HudDpiText.Text = result.ClientRect.IsEmpty ? "—" : $"{Math.Round(result.DpiScale * 100)}%";
        }
    }

    public void ToggleFlyout(int? cursorScreenX = null, int? cursorScreenY = null)
    {
        if (IsVisible)
        {
            HideFlyout();
            return;
        }

        // Ignore bounce right after clicking the tray icon while the flyout was already focused.
        if ((DateTime.UtcNow - _lastDeactivatedUtc).TotalMilliseconds < 180)
        {
            return;
        }

        ShowFlyout(cursorScreenX, cursorScreenY);
    }

    public void ShowFlyout(int? cursorScreenX = null, int? cursorScreenY = null)
    {
        var (workAreaDip, anchorDipX) = ResolveWorkAreaAndAnchorDip(cursorScreenX, cursorScreenY);
        var placement = FlyoutPositioner.ComputeAnchoredPlacement(
            workAreaDip,
            Width,
            Height,
            margin: 10,
            anchorX: anchorDipX);

        Left = placement.Left;
        Top = placement.Top;

        RootCard.Opacity = 0;
        SlideTransform.Y = 12;

        Show();
        Activate();
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != nint.Zero)
        {
            _ = Win32Interop.SetForegroundWindow(hwnd);
        }

        PlayOpenAnimation();
        RefreshLiveTimersPanel();
        _liveTimerRefresh.Start();
    }

    public void HideFlyout()
    {
        _liveTimerRefresh.Stop();

        if (_capturingHotkey)
        {
            StopHotkeyCapture();
            var (ok, err) = _applyHotkeyAction(_config.FlyoutHotkey);
            SetHotkeyStatus(ok, err);
        }

        if (_capturingRedetectHotkey)
        {
            StopRedetectHotkeyCapture();
            var (ok, err) = _applyRedetectHotkeyAction(_config.RedetectHudHotkey);
            SetRedetectHotkeyStatus(ok, err);
        }

        StopCombatKeybindCapture();
        StopMacroKeyCaptures();
        Hide();
    }

    public void ShowLaunchFeedback(bool success, string message)
    {
        FeedbackText.Text = message;
        FeedbackBanner.Background = (Brush)FindResource(success ? "AccentSoftBgBrush" : "DangerSoftBgBrush");
        FeedbackBanner.BorderBrush = (Brush)FindResource(success ? "AccentBrush" : "DangerBrush");
        FeedbackBanner.Visibility = Visibility.Visible;
    }

    private void LoadConfigIntoControls()
    {
        _loadingControls = true;
        try
        {
            GamePathTextBox.Text = _config.Launcher.GameExecutablePath;
            PopupWindowCheckBox.IsChecked = _config.Launcher.UsePopupWindow;
            ExtraArgsTextBox.Text = _config.Launcher.ExtraLaunchArguments;
            AutoLaunchCheckBox.IsChecked = _config.Launcher.AutoLaunchGameOnStartup;
            AutoExitCheckBox.IsChecked = _config.Launcher.AutoExitWhenGameCloses;

            HotkeyEnabledCheckBox.IsChecked = _config.FlyoutHotkey.Enabled;
            HotkeyCaptureButton.Content = _config.FlyoutHotkey.FormatDisplayString();

            RedetectHotkeyEnabledCheckBox.IsChecked = _config.RedetectHudHotkey.Enabled;
            RedetectHotkeyCaptureButton.Content = _config.RedetectHudHotkey.FormatDisplayString();

            LoadOverlaySettingsIntoControls();
            MacroEngineEnabledCheckBox.IsChecked = _config.Macros.EngineEnabled;
            RefreshCombatKeybindButtons();
        }
        finally
        {
            _loadingControls = false;
        }
    }

    private void LoadOverlaySettingsIntoControls()
    {
        var ov = _config.Overlay;
        OverlayEnabledCheckBox.IsChecked = ov.Enabled;
        OverlayWhiteBoxesCheckBox.IsChecked = ov.ShowWhiteBoxes;
        OverlayStripsCheckBox.IsChecked = ov.ShowRightStrips;
        OverlayDecimalsCheckBox.IsChecked = ov.ShowDecimals;
        OverlayStripModeComboBox.SelectedValue = ov.StripMode;
        OverlayRefreshComboBox.SelectedValue = ov.RefreshRateHz;
        OverlayStripWidthTextBox.Text = ov.StripWidthPx.ToString(CultureInfo.InvariantCulture);
        OverlayStripGapTextBox.Text = ov.StripGapPx.ToString(CultureInfo.InvariantCulture);
        OverlayOpacityTextBox.Text = Math.Round(ov.Opacity * 100.0).ToString(CultureInfo.InvariantCulture);
        OverlayFontTextBox.Text = ov.FontFamily;
        OverlayBoxBgTextBox.Text = ov.BoxBackgroundHex;
        OverlayBoxTextTextBox.Text = ov.BoxTextColorHex;
        OverlayReadyColorTextBox.Text = ov.ReadyColorHex;
        OverlayCooldownColorTextBox.Text = ov.CooldownColorHex;
        OverlayDurationInactiveColorTextBox.Text = ov.DurationInactiveColorHex;
    }

    private void OnOverlaySettingChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingControls)
        {
            return;
        }

        _config.Overlay.Enabled = OverlayEnabledCheckBox.IsChecked == true;
        _config.Overlay.ShowWhiteBoxes = OverlayWhiteBoxesCheckBox.IsChecked == true;
        _config.Overlay.ShowRightStrips = OverlayStripsCheckBox.IsChecked == true;
        _config.Overlay.ShowDecimals = OverlayDecimalsCheckBox.IsChecked == true;
        SaveConfig();
        _onOverlaySettingsChanged();
    }

    private void OnOverlayComboChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingControls)
        {
            return;
        }

        if (OverlayStripModeComboBox.SelectedValue is StripFillMode mode)
        {
            _config.Overlay.StripMode = mode;
        }

        if (OverlayRefreshComboBox.SelectedValue is int hz)
        {
            _config.Overlay.RefreshRateHz = hz;
        }

        SaveConfig();
        _onOverlaySettingsChanged();
    }

    private void OnOverlayTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loadingControls)
        {
            return;
        }

        if (int.TryParse(OverlayStripWidthTextBox.Text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var w))
        {
            _config.Overlay.StripWidthPx = w <= 0 ? 0 : Math.Clamp(w, 4, 24);
        }

        if (int.TryParse(OverlayStripGapTextBox.Text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var gap))
        {
            _config.Overlay.StripGapPx = Math.Clamp(gap, 2, 32);
        }

        if (TryParseDoubleFlexible(OverlayOpacityTextBox.Text, out var opacityPct))
        {
            _config.Overlay.Opacity = Math.Clamp(opacityPct / 100.0, 0.20, 1.00);
        }

        var font = OverlayFontTextBox.Text?.Trim();
        if (!string.IsNullOrEmpty(font))
        {
            _config.Overlay.FontFamily = font;
        }

        if (OverlaySettings.IsValidHexColor(OverlayBoxBgTextBox.Text))
        {
            _config.Overlay.BoxBackgroundHex = OverlayBoxBgTextBox.Text.Trim().ToUpperInvariant();
        }

        if (OverlaySettings.IsValidHexColor(OverlayBoxTextTextBox.Text))
        {
            _config.Overlay.BoxTextColorHex = OverlayBoxTextTextBox.Text.Trim().ToUpperInvariant();
        }

        if (OverlaySettings.IsValidHexColor(OverlayReadyColorTextBox.Text))
        {
            _config.Overlay.ReadyColorHex = OverlayReadyColorTextBox.Text.Trim().ToUpperInvariant();
        }

        if (OverlaySettings.IsValidHexColor(OverlayCooldownColorTextBox.Text))
        {
            _config.Overlay.CooldownColorHex = OverlayCooldownColorTextBox.Text.Trim().ToUpperInvariant();
        }

        if (OverlaySettings.IsValidHexColor(OverlayDurationInactiveColorTextBox.Text))
        {
            _config.Overlay.DurationInactiveColorHex = OverlayDurationInactiveColorTextBox.Text.Trim().ToUpperInvariant();
        }

        SaveConfig();
        _onOverlaySettingsChanged();
    }

    private void OnPreviewOverlayClick(object sender, RoutedEventArgs e)
    {
        _previewOverlayAction();
        ShowLaunchFeedback(true, "Showing 5-second click-through overlay preview.");
    }

    private void OnResetOverlayStyleClick(object sender, RoutedEventArgs e)
    {
        _config.Overlay.ResetAppearanceDefaults();
        _loadingControls = true;
        try
        {
            LoadOverlaySettingsIntoControls();
        }
        finally
        {
            _loadingControls = false;
        }

        SaveConfig();
        _onOverlaySettingsChanged();
        ShowLaunchFeedback(true, "Overlay appearance reset to defaults.");
    }

    private void RefreshCombatKeybindButtons()
    {
        var kb = _config.CombatKeybinds;
        BindSlot1Button.Content = HotkeyConfig.FormatVirtualKeyName(kb.Slot1Key);
        BindSlot2Button.Content = HotkeyConfig.FormatVirtualKeyName(kb.Slot2Key);
        BindSlot3Button.Content = HotkeyConfig.FormatVirtualKeyName(kb.Slot3Key);
        BindSlot4Button.Content = HotkeyConfig.FormatVirtualKeyName(kb.Slot4Key);
        BindSkillEButton.Content = HotkeyConfig.FormatVirtualKeyName(kb.SkillEKey);
        BindBurstQButton.Content = HotkeyConfig.FormatVirtualKeyName(kb.BurstQKey);
        AltInstantBurstCheckBox.IsChecked = kb.EnableAltSlotInstantBurst;
    }

    private void RefreshRosterUi()
    {
        _loadingControls = true;
        try
        {
            RefreshQuickTeamSwitcher();
            RefreshTeamEditorPanel();
            RefreshCharacterLibraryPanel();
        }
        finally
        {
            _loadingControls = false;
        }
    }

    private void RefreshQuickTeamSwitcher()
    {
        QuickTeamComboBox.ItemsSource = null;
        QuickTeamComboBox.ItemsSource = _config.Teams;
        QuickTeamComboBox.IsEnabled = _config.Teams.Count > 0;

        var active = _roster.GetActiveTeam();
        if (active is not null)
        {
            QuickTeamComboBox.SelectedValue = active.Id;
            QuickTeamCountText.Text = $"{active.AssignedSlotCount()}/4";
        }
        else
        {
            QuickTeamComboBox.SelectedIndex = -1;
            QuickTeamCountText.Text = _config.Teams.Count == 0 ? "None" : "0/4";
        }
    }

    private void RefreshTeamEditorPanel()
    {
        var active = _roster.GetActiveTeam();
        var hasTeam = active is not null;

        RenameTeamButton.IsEnabled = hasTeam;
        DeleteTeamButton.IsEnabled = hasTeam;
        NoTeamsPanel.Visibility = hasTeam ? Visibility.Collapsed : Visibility.Visible;
        TeamSlotsPanel.Visibility = hasTeam ? Visibility.Visible : Visibility.Collapsed;

        if (!hasTeam || active is null)
        {
            return;
        }

        var pickerItems = new List<SlotPickerItem>(_config.Characters.Count + 1)
        {
            new(string.Empty, "(Empty)")
        };
        foreach (var ch in _config.Characters)
        {
            pickerItems.Add(new SlotPickerItem(ch.Id, ch.Name));
        }

        var slotControls = new (ComboBox Combo, TextBlock Summary, PartySlotIndex Index)[]
        {
            (Slot1ComboBox, Slot1Summary, PartySlotIndex.Slot1),
            (Slot2ComboBox, Slot2Summary, PartySlotIndex.Slot2),
            (Slot3ComboBox, Slot3Summary, PartySlotIndex.Slot3),
            (Slot4ComboBox, Slot4Summary, PartySlotIndex.Slot4)
        };

        foreach (var (combo, summary, index) in slotControls)
        {
            combo.ItemsSource = pickerItems;
            var charId = active.GetSlot(index) ?? string.Empty;
            combo.SelectedValue = charId;

            var ch = _roster.FindCharacter(charId);
            summary.Text = ch is null ? "Empty slot" : FormatCharacterSummary(ch);
            summary.Foreground = (Brush)FindResource(ch is null ? "TextMutedBrush" : "TextSecondaryBrush");
        }
    }

    private void RefreshCharacterLibraryPanel()
    {
        CharacterCardsHost.Children.Clear();
        EmptyCharactersCard.Visibility = _config.Characters.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var cardStyle = (Style)FindResource("KerkenezCardStyle");
        var frostedStyle = (Style)FindResource("FrostedButtonStyle");
        var dangerStyle = (Style)FindResource("DangerButtonStyle");
        var primaryBrush = (Brush)FindResource("TextPrimaryBrush");
        var secondaryBrush = (Brush)FindResource("TextSecondaryBrush");
        var mutedBrush = (Brush)FindResource("TextMutedBrush");

        foreach (var ch in _config.Characters)
        {
            var card = new Border
            {
                Style = cardStyle,
                Margin = new Thickness(0, 0, 0, 7),
                Padding = new Thickness(11, 9, 11, 9)
            };

            var root = new StackPanel();

            var headerGrid = new Grid();
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var title = new TextBlock
            {
                Text = ch.Name,
                Foreground = primaryBrush,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(title, 0);
            headerGrid.Children.Add(title);

            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            var editBtn = new Button
            {
                Content = "Edit",
                Style = frostedStyle,
                Padding = new Thickness(8, 3, 8, 3),
                FontSize = 11,
                Margin = new Thickness(0, 0, 4, 0),
                Tag = ch.Id
            };
            editBtn.Click += OnEditCharacterClick;

            var dupBtn = new Button
            {
                Content = "Duplicate",
                Style = frostedStyle,
                Padding = new Thickness(8, 3, 8, 3),
                FontSize = 11,
                Margin = new Thickness(0, 0, 4, 0),
                Tag = ch.Id
            };
            dupBtn.Click += OnDuplicateCharacterClick;

            var delBtn = new Button
            {
                Content = "Delete",
                Style = dangerStyle,
                Padding = new Thickness(8, 3, 8, 3),
                FontSize = 11,
                Tag = ch.Id
            };
            delBtn.Click += OnDeleteCharacterClick;

            actions.Children.Add(editBtn);
            actions.Children.Add(dupBtn);
            actions.Children.Add(delBtn);
            Grid.SetColumn(actions, 1);
            headerGrid.Children.Add(actions);

            root.Children.Add(headerGrid);

            root.Children.Add(new TextBlock
            {
                Text = FormatCharacterSummary(ch),
                Foreground = secondaryBrush,
                FontSize = 11,
                Margin = new Thickness(0, 4, 0, 0),
                TextWrapping = TextWrapping.Wrap
            });

            root.Children.Add(new TextBlock
            {
                Text = $"White box: {FormatWhiteBoxSummary(ch.WhiteBoxDisplay)}",
                Foreground = mutedBrush,
                FontSize = 10.5,
                Margin = new Thickness(0, 2, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            card.Child = root;
            CharacterCardsHost.Children.Add(card);
        }
    }

    private void OpenCharacterEditor(CharacterProfile? existing)
    {
        _loadingControls = true;
        try
        {
            _editingCharacterId = existing?.Id;
            CharEditorTitle.Text = existing is null ? "New Character" : $"Edit {existing.Name}";

            var source = existing ?? new CharacterProfile();
            CharNameTextBox.Text = source.Name;
            CharTapECdTextBox.Text = FormatSeconds(source.TapSkillCooldownSeconds);
            CharChargesTextBox.Text = source.SkillMaxCharges.ToString(CultureInfo.InvariantCulture);
            CharHasHoldECheckBox.IsChecked = source.HasHoldSkill;
            CharHoldECdTextBox.Text = FormatSeconds(source.HoldSkillCooldownSeconds);
            CharHoldThresholdTextBox.Text = FormatSeconds(source.HoldThresholdSeconds);
            CharHasSkillDurationCheckBox.IsChecked = source.HasSkillDuration;
            CharSkillDurationTextBox.Text = FormatSeconds(source.SkillDurationSeconds);
            CharHoldSkillDurationTextBox.Text = FormatSeconds(source.HoldSkillDurationSeconds);
            CharQCdTextBox.Text = FormatSeconds(source.BurstCooldownSeconds);
            CharHasBurstDurationCheckBox.IsChecked = source.HasBurstDuration;
            CharBurstDurationTextBox.Text = FormatSeconds(source.BurstDurationSeconds);

            CharItemEnabledCheckBox.IsChecked = source.ItemTimer.Enabled;
            CharItemNameTextBox.Text = source.ItemTimer.Name;
            CharItemArmTextBox.Text = FormatSeconds(source.ItemTimer.OffFieldArmSeconds);
            CharItemLastTextBox.Text = FormatSeconds(source.ItemTimer.OnFieldLastingSeconds);

            source.WhiteBoxDisplay.Normalize();
            CharWhiteBoxModeComboBox.SelectedValue = source.WhiteBoxDisplay.Mode;
            _editingPriorityOrder = [.. source.WhiteBoxDisplay.PriorityOrder];

            UpdateCharEditorConditionalPanels();
            RenderPriorityOrderRows();

            CharacterListView.Visibility = Visibility.Collapsed;
            CharacterEditorView.Visibility = Visibility.Visible;
            CharNameTextBox.Focus();
        }
        finally
        {
            _loadingControls = false;
        }
    }

    private void CloseCharacterEditor()
    {
        _editingCharacterId = null;
        CharacterEditorView.Visibility = Visibility.Collapsed;
        CharacterListView.Visibility = Visibility.Visible;
    }

    private void UpdateCharEditorConditionalPanels()
    {
        CharHoldEPanel.Visibility = CharHasHoldECheckBox.IsChecked == true
            ? Visibility.Visible
            : Visibility.Collapsed;
        CharSkillDurationPanel.Visibility = CharHasSkillDurationCheckBox.IsChecked == true
            ? Visibility.Visible
            : Visibility.Collapsed;
        CharHoldSkillDurationStack.Visibility =
            CharHasSkillDurationCheckBox.IsChecked == true && CharHasHoldECheckBox.IsChecked == true
                ? Visibility.Visible
                : Visibility.Collapsed;
        CharBurstDurationPanel.Visibility = CharHasBurstDurationCheckBox.IsChecked == true
            ? Visibility.Visible
            : Visibility.Collapsed;
        CharItemPanel.Visibility = CharItemEnabledCheckBox.IsChecked == true
            ? Visibility.Visible
            : Visibility.Collapsed;

        var mode = CharWhiteBoxModeComboBox.SelectedValue is WhiteBoxDisplayMode m
            ? m
            : WhiteBoxDisplayMode.PriorityOrder;
        CharPriorityPanel.Visibility = mode == WhiteBoxDisplayMode.PriorityOrder
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void RenderPriorityOrderRows()
    {
        CharPriorityPanel.Children.Clear();

        var frostedStyle = (Style)FindResource("FrostedButtonStyle");
        var secondaryBrush = (Brush)FindResource("TextSecondaryBrush");
        var primaryBrush = (Brush)FindResource("TextPrimaryBrush");
        var borderBrush = (Brush)FindResource("SubtleBorderBrush");

        CharPriorityPanel.Children.Add(new TextBlock
        {
            Text = "Priority Order (top wins when multiple timers tick)",
            Foreground = secondaryBrush,
            FontSize = 10.5,
            Margin = new Thickness(0, 0, 0, 4)
        });

        for (var i = 0; i < _editingPriorityOrder.Count; i++)
        {
            var idx = i;
            var kind = _editingPriorityOrder[i];

            var row = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF)),
                BorderBrush = borderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 4, 5, 4),
                Margin = new Thickness(0, 0, 0, 4)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var label = new TextBlock
            {
                Text = $"{i + 1}. {FormatTimerKind(kind)}",
                Foreground = primaryBrush,
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(label, 0);
            grid.Children.Add(label);

            var btns = new StackPanel { Orientation = Orientation.Horizontal };
            var upBtn = new Button
            {
                Content = "↑",
                Style = frostedStyle,
                Padding = new Thickness(7, 1, 7, 1),
                FontSize = 11,
                Margin = new Thickness(0, 0, 4, 0),
                IsEnabled = i > 0
            };
            upBtn.Click += (_, _) =>
            {
                (_editingPriorityOrder[idx - 1], _editingPriorityOrder[idx]) = (_editingPriorityOrder[idx], _editingPriorityOrder[idx - 1]);
                RenderPriorityOrderRows();
            };

            var downBtn = new Button
            {
                Content = "↓",
                Style = frostedStyle,
                Padding = new Thickness(7, 1, 7, 1),
                FontSize = 11,
                IsEnabled = i < _editingPriorityOrder.Count - 1
            };
            downBtn.Click += (_, _) =>
            {
                (_editingPriorityOrder[idx + 1], _editingPriorityOrder[idx]) = (_editingPriorityOrder[idx], _editingPriorityOrder[idx + 1]);
                RenderPriorityOrderRows();
            };

            btns.Children.Add(upBtn);
            btns.Children.Add(downBtn);
            Grid.SetColumn(btns, 1);
            grid.Children.Add(btns);

            row.Child = grid;
            CharPriorityPanel.Children.Add(row);
        }
    }

    private void SaveConfig()
    {
        if (_loadingControls)
        {
            return;
        }

        try
        {
            _configStore.Save(_config);
            _onAnyConfigSaved?.Invoke();
        }
        catch (Exception ex)
        {
            ShowLaunchFeedback(false, $"Failed to save config: {ex.Message}");
        }
    }

    private void SelectTab(string tabName, bool persist)
    {
        var normalized = tabName switch
        {
            "Characters" or "Overlay" or "Macros" or "Settings" => tabName,
            _ => "Team"
        };

        TabTeam.IsChecked = normalized == "Team";
        TabCharacters.IsChecked = normalized == "Characters";
        TabOverlay.IsChecked = normalized == "Overlay";
        TabMacros.IsChecked = normalized == "Macros";
        TabSettings.IsChecked = normalized == "Settings";

        PanelTeam.Visibility = normalized == "Team" ? Visibility.Visible : Visibility.Collapsed;
        PanelCharacters.Visibility = normalized == "Characters" ? Visibility.Visible : Visibility.Collapsed;
        PanelOverlay.Visibility = normalized == "Overlay" ? Visibility.Visible : Visibility.Collapsed;
        PanelMacros.Visibility = normalized == "Macros" ? Visibility.Visible : Visibility.Collapsed;
        PanelSettings.Visibility = normalized == "Settings" ? Visibility.Visible : Visibility.Collapsed;

        if (persist)
        {
            _config.LastSelectedTab = normalized;
            SaveConfig();
        }
    }

    private (ScreenRect WorkAreaDip, double? AnchorDipX) ResolveWorkAreaAndAnchorDip(int? cursorScreenX, int? cursorScreenY)
    {
        Win32Interop.POINT pt;
        if (cursorScreenX.HasValue && cursorScreenY.HasValue)
        {
            pt = new Win32Interop.POINT { X = cursorScreenX.Value, Y = cursorScreenY.Value };
        }
        else if (!Win32Interop.GetCursorPos(out pt))
        {
            pt = default;
        }

        var hMonitor = Win32Interop.MonitorFromPoint(pt, Win32Interop.MONITOR_DEFAULTTONEAREST);
        var mi = new Win32Interop.MONITORINFO
        {
            cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Win32Interop.MONITORINFO>()
        };

        if (hMonitor != nint.Zero && Win32Interop.GetMonitorInfoW(hMonitor, ref mi))
        {
            var source = PresentationSource.FromVisual(this);
            var scaleX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
            var scaleY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

            var x = (int)Math.Round(mi.rcWork.Left / scaleX);
            var y = (int)Math.Round(mi.rcWork.Top / scaleY);
            var w = (int)Math.Round((mi.rcWork.Right - mi.rcWork.Left) / scaleX);
            var h = (int)Math.Round((mi.rcWork.Bottom - mi.rcWork.Top) / scaleY);
            double? anchorDip = cursorScreenX.HasValue ? cursorScreenX.Value / scaleX : null;

            return (new ScreenRect(x, y, w, h), anchorDip);
        }

        var fallback = SystemParameters.WorkArea;
        return (new ScreenRect((int)fallback.Left, (int)fallback.Top, (int)fallback.Width, (int)fallback.Height), null);
    }

    private void PlayOpenAnimation()
    {
        var duration = TimeSpan.FromMilliseconds(140);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        RootCard.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        SlideTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(12, 0, duration) { EasingFunction = ease });
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        if (_suppressDeactivate)
        {
            return;
        }

        _lastDeactivatedUtc = DateTime.UtcNow;
        HideFlyout();
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (IsAnyKeyCaptureActive())
        {
            // Handled reliably at the Win32 WndProc level (supports Alt/SysKey and prevents double processing).
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (TeamNameEditRow.Visibility == Visibility.Visible)
            {
                TeamNameEditRow.Visibility = Visibility.Collapsed;
                _creatingNewTeam = false;
                return;
            }

            if (CharacterEditorView.Visibility == Visibility.Visible)
            {
                CloseCharacterEditor();
                return;
            }

            if (MacroEditorView.Visibility == Visibility.Visible)
            {
                CloseMacroEditor();
                return;
            }

            if (!_isPopout)
            {
                HideFlyout();
            }
        }
    }

    private void HandleHotkeyCaptureVirtualKey(int vk)
    {
        if (vk == Win32Interop.VK_ESCAPE)
        {
            StopHotkeyCapture();
            var (cancelOk, cancelErr) = _applyHotkeyAction(_config.FlyoutHotkey);
            SetHotkeyStatus(cancelOk, cancelErr);
            return;
        }

        if (HotkeyConfig.IsModifierVirtualKey(vk))
        {
            return;
        }

        var mods = HotkeyModifiers.None;
        if (Win32Interop.GetKeyState(Win32Interop.VK_CONTROL) < 0) mods |= HotkeyModifiers.Control;
        if (Win32Interop.GetKeyState(Win32Interop.VK_MENU) < 0) mods |= HotkeyModifiers.Alt;
        if (Win32Interop.GetKeyState(Win32Interop.VK_SHIFT) < 0) mods |= HotkeyModifiers.Shift;
        if (Win32Interop.GetKeyState(Win32Interop.VK_LWIN) < 0 || Win32Interop.GetKeyState(Win32Interop.VK_RWIN) < 0)
        {
            mods |= HotkeyModifiers.Win;
        }

        _config.FlyoutHotkey.Modifiers = mods;
        _config.FlyoutHotkey.VirtualKey = vk;
        _config.FlyoutHotkey.Enabled = true;

        _loadingControls = true;
        HotkeyEnabledCheckBox.IsChecked = true;
        _loadingControls = false;

        StopHotkeyCapture();
        SaveConfig();
        var (ok, err) = _applyHotkeyAction(_config.FlyoutHotkey);
        SetHotkeyStatus(ok, err);
    }

    private void StopHotkeyCapture()
    {
        _capturingHotkey = false;
        HotkeyCaptureButton.Content = _config.FlyoutHotkey.FormatDisplayString();
    }

    private void HandleRedetectHotkeyCaptureVirtualKey(int vk)
    {
        if (vk == Win32Interop.VK_ESCAPE)
        {
            StopRedetectHotkeyCapture();
            var (cancelOk, cancelErr) = _applyRedetectHotkeyAction(_config.RedetectHudHotkey);
            SetRedetectHotkeyStatus(cancelOk, cancelErr);
            return;
        }

        if (HotkeyConfig.IsModifierVirtualKey(vk))
        {
            return;
        }

        var mods = HotkeyModifiers.None;
        if (Win32Interop.GetKeyState(Win32Interop.VK_CONTROL) < 0) mods |= HotkeyModifiers.Control;
        if (Win32Interop.GetKeyState(Win32Interop.VK_MENU) < 0) mods |= HotkeyModifiers.Alt;
        if (Win32Interop.GetKeyState(Win32Interop.VK_SHIFT) < 0) mods |= HotkeyModifiers.Shift;
        if (Win32Interop.GetKeyState(Win32Interop.VK_LWIN) < 0 || Win32Interop.GetKeyState(Win32Interop.VK_RWIN) < 0)
        {
            mods |= HotkeyModifiers.Win;
        }

        _config.RedetectHudHotkey.Modifiers = mods;
        _config.RedetectHudHotkey.VirtualKey = vk;
        _config.RedetectHudHotkey.Enabled = true;

        _loadingControls = true;
        RedetectHotkeyEnabledCheckBox.IsChecked = true;
        _loadingControls = false;

        StopRedetectHotkeyCapture();
        SaveConfig();
        var (ok, err) = _applyRedetectHotkeyAction(_config.RedetectHudHotkey);
        SetRedetectHotkeyStatus(ok, err);
    }

    private void StopRedetectHotkeyCapture()
    {
        _capturingRedetectHotkey = false;
        RedetectHotkeyCaptureButton.Content = _config.RedetectHudHotkey.FormatDisplayString();
    }

    private void OnRedetectHudClick(object sender, RoutedEventArgs e)
    {
        var result = _redetectHudAction();
        UpdateHudDetectionState(result);
        ShowLaunchFeedback(
            result.IsHudVisible,
            result.IsHudVisible
                ? $"Detected {result.SlotBoxes.Count} slot(s){(result.IsPartialPartyWarning ? " (partial party warning)" : string.Empty)}."
                : "Party HUD not visible in current frame. Switch to overworld view in borderless/windowed mode.");
    }

    private void OnClearHudCacheClick(object sender, RoutedEventArgs e)
    {
        _clearHudCacheAction();
        HudCacheStatusText.Text = "Not calibrated (0 saved)";
        ShowLaunchFeedback(true, "Cleared cached HUD calibrations.");
    }

    private void OnRedetectHotkeyToggleChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingControls)
        {
            return;
        }

        _config.RedetectHudHotkey.Enabled = RedetectHotkeyEnabledCheckBox.IsChecked == true;
        SaveConfig();
        var (ok, err) = _applyRedetectHotkeyAction(_config.RedetectHudHotkey);
        SetRedetectHotkeyStatus(ok, err);
    }

    private void OnRedetectHotkeyCaptureClick(object sender, RoutedEventArgs e)
    {
        StopCombatKeybindCapture();
        if (_capturingHotkey)
        {
            StopHotkeyCapture();
            var (ok, err) = _applyHotkeyAction(_config.FlyoutHotkey);
            SetHotkeyStatus(ok, err);
        }

        _suspendRedetectHotkeyAction();
        _capturingRedetectHotkey = true;
        RedetectHotkeyCaptureButton.Content = "Press keys... (Esc cancels)";
        RedetectHotkeyStatusText.Text = "Listening for shortcut...";
        RedetectHotkeyStatusText.Foreground = (Brush)FindResource("AccentHoverBrush");
        FocusForKeyCapture();
    }

    private void OnRedetectHotkeyResetClick(object sender, RoutedEventArgs e)
    {
        _config.RedetectHudHotkey.Enabled = true;
        _config.RedetectHudHotkey.Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Alt;
        _config.RedetectHudHotkey.VirtualKey = 0x52;

        _loadingControls = true;
        RedetectHotkeyEnabledCheckBox.IsChecked = true;
        _loadingControls = false;

        StopRedetectHotkeyCapture();
        SaveConfig();
        var (ok, err) = _applyRedetectHotkeyAction(_config.RedetectHudHotkey);
        SetRedetectHotkeyStatus(ok, err);
    }

    private void HandleCombatKeybindCaptureVirtualKey(int vk)
    {
        if (vk == Win32Interop.VK_ESCAPE)
        {
            StopCombatKeybindCapture();
            return;
        }

        if (!CombatKeybindSettings.IsValidKey(vk))
        {
            return;
        }

        switch (_capturingCombatBindTag)
        {
            case "Slot1": _config.CombatKeybinds.Slot1Key = vk; break;
            case "Slot2": _config.CombatKeybinds.Slot2Key = vk; break;
            case "Slot3": _config.CombatKeybinds.Slot3Key = vk; break;
            case "Slot4": _config.CombatKeybinds.Slot4Key = vk; break;
            case "SkillE": _config.CombatKeybinds.SkillEKey = vk; break;
            case "BurstQ": _config.CombatKeybinds.BurstQKey = vk; break;
        }

        StopCombatKeybindCapture();
        SaveConfig();
        _onCombatConfigChanged();
    }

    private void StopMacroKeyCaptures()
    {
        _capturingMacroTrigger = false;
        _capturingMacroTarget = false;
        _capturingMacroStepIndex = null;
        MacroTriggerCaptureButton.Content = FormatCombo(_editingMacroTriggerMods, _editingMacroTriggerVk);
        MacroTargetCaptureButton.Content = HotkeyConfig.FormatVirtualKeyName(_editingMacroTargetVk);
        if (MacroEditorView.Visibility == Visibility.Visible)
        {
            RenderMacroSequenceSteps();
        }
    }

    private void ClearOtherCaptures()
    {
        StopCombatKeybindCapture();
        StopMacroKeyCaptures();
        if (_capturingHotkey)
        {
            StopHotkeyCapture();
            var (ok, err) = _applyHotkeyAction(_config.FlyoutHotkey);
            SetHotkeyStatus(ok, err);
        }

        if (_capturingRedetectHotkey)
        {
            StopRedetectHotkeyCapture();
            var (ok, err) = _applyRedetectHotkeyAction(_config.RedetectHudHotkey);
            SetRedetectHotkeyStatus(ok, err);
        }
    }

    private static HotkeyModifiers ReadLiveWin32Modifiers()
    {
        var mods = HotkeyModifiers.None;
        if (Win32Interop.GetKeyState(Win32Interop.VK_CONTROL) < 0) mods |= HotkeyModifiers.Control;
        if (Win32Interop.GetKeyState(Win32Interop.VK_MENU) < 0) mods |= HotkeyModifiers.Alt;
        if (Win32Interop.GetKeyState(Win32Interop.VK_SHIFT) < 0) mods |= HotkeyModifiers.Shift;
        if (Win32Interop.GetKeyState(Win32Interop.VK_LWIN) < 0 || Win32Interop.GetKeyState(Win32Interop.VK_RWIN) < 0)
        {
            mods |= HotkeyModifiers.Win;
        }

        return mods;
    }

    private static string FormatCombo(HotkeyModifiers mods, int vk) =>
        new HotkeyConfig { Enabled = true, Modifiers = mods, VirtualKey = vk }.FormatDisplayString();

    private void UpdateElevationStatusText()
    {
        var isAdmin = false;
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            isAdmin = principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            // Ignore identity lookup failure.
        }

        ElevationStatusText.Text = isAdmin
            ? "Running Elevated (Admin) — hooks, macros, and single-UAC Genshin launch active."
            : "Running Standard User — elevate app to control Admin Genshin (hooks/macros).";
        ElevationStatusText.Foreground = (Brush)FindResource(isAdmin ? "SuccessBrush" : "WarningBrush");
    }

    // --- Macros Tab ---

    private void RefreshMacroUi()
    {
        _loadingControls = true;
        try
        {
            MacroEngineEnabledCheckBox.IsChecked = _config.Macros.EngineEnabled;
            MacroIndicatorSizeTextBox.Text = _config.Macros.IndicatorSizeDip.ToString(CultureInfo.InvariantCulture);
            UpdateMacroStatusBanner();
            RenderMacroCards();
        }
        finally
        {
            _loadingControls = false;
        }
    }

    private void UpdateMacroStatusBanner()
    {
        var running = _getRunningMacroIds();
        _runningMacroIds = new HashSet<string>(running, StringComparer.Ordinal);
        MacroStopAllButton.IsEnabled = _runningMacroIds.Count > 0;

        if (!_config.Macros.EngineEnabled)
        {
            MacroStatusText.Text = "Disabled (default)";
            MacroStatusDot.Fill = (Brush)FindResource("TextMutedBrush");
        }
        else if (_runningMacroIds.Count > 0)
        {
            var names = _config.Macros.Macros
                .Where(m => _runningMacroIds.Contains(m.Id))
                .Select(m => m.Name);
            MacroStatusText.Text = $"Running: {string.Join(", ", names)}";
            MacroStatusDot.Fill = (Brush)FindResource("SuccessBrush");
        }
        else if (_isGameFocusedForUi)
        {
            MacroStatusText.Text = "Armed — Genshin focused";
            MacroStatusDot.Fill = (Brush)FindResource("SuccessBrush");
        }
        else
        {
            MacroStatusText.Text = "Paused — waiting for Genshin focus";
            MacroStatusDot.Fill = (Brush)FindResource("WarningBrush");
        }
    }

    private void RenderMacroCards()
    {
        MacroCardsHost.Children.Clear();
        EmptyMacrosCard.Visibility = _config.Macros.Macros.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var cardStyle = (Style)FindResource("KerkenezCardStyle");
        var frostedStyle = (Style)FindResource("FrostedButtonStyle");
        var dangerStyle = (Style)FindResource("DangerButtonStyle");
        var switchStyle = (Style)FindResource("KerkenezToggleSwitchStyle");
        var primaryBrush = (Brush)FindResource("TextPrimaryBrush");
        var secondaryBrush = (Brush)FindResource("TextSecondaryBrush");
        var accentHoverBrush = (Brush)FindResource("AccentHoverBrush");
        var successBrush = (Brush)FindResource("SuccessBrush");

        foreach (var macro in _config.Macros.Macros)
        {
            var isRunning = _runningMacroIds.Contains(macro.Id);
            var card = new Border
            {
                Style = cardStyle,
                Margin = new Thickness(0, 0, 0, 7),
                Padding = new Thickness(11, 9, 11, 9)
            };

            var root = new StackPanel();

            var topGrid = new Grid();
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            titleRow.Children.Add(new TextBlock
            {
                Text = macro.Name,
                Foreground = primaryBrush,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            if (macro.IndicatorCorner != MacroIndicatorCorner.None)
            {
                var cornerGlyph = macro.IndicatorCorner switch
                {
                    MacroIndicatorCorner.TopLeft => "◤",
                    MacroIndicatorCorner.TopRight => "◥",
                    MacroIndicatorCorner.BottomLeft => "◢",
                    MacroIndicatorCorner.BottomRight => "◣",
                    _ => "◢"
                };

                var markerBrush = CreateMacroColorBrush(macro.IndicatorColorHex);
                var markerRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                markerRow.Children.Add(new TextBlock
                {
                    Text = cornerGlyph,
                    Foreground = markerBrush,
                    FontSize = 10.5,
                    Margin = new Thickness(0, 0, 3, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
                markerRow.Children.Add(new TextBlock
                {
                    Text = MacroDefinition.FormatIndicatorCornerName(macro.IndicatorCorner),
                    Foreground = secondaryBrush,
                    FontSize = 9.5,
                    FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center
                });

                titleRow.Children.Add(new Border
                {
                    Margin = new Thickness(6, 0, 0, 0),
                    Padding = new Thickness(5, 1, 5, 1),
                    CornerRadius = new CornerRadius(4),
                    Background = new SolidColorBrush(Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF)),
                    Child = markerRow
                });
            }

            if (isRunning)
            {
                titleRow.Children.Add(new Border
                {
                    Margin = new Thickness(6, 0, 0, 0),
                    Padding = new Thickness(6, 1, 6, 1),
                    CornerRadius = new CornerRadius(4),
                    Background = new SolidColorBrush(Color.FromArgb(0x2E, 0x34, 0xD3, 0x99)),
                    Child = new TextBlock
                    {
                        Text = "RUNNING",
                        Foreground = successBrush,
                        FontSize = 9.5,
                        FontWeight = FontWeights.Bold
                    }
                });
            }

            Grid.SetColumn(titleRow, 0);
            topGrid.Children.Add(titleRow);

            var toggle = new CheckBox
            {
                Style = switchStyle,
                IsChecked = macro.Enabled,
                Tag = macro.Id,
                VerticalAlignment = VerticalAlignment.Center
            };
            toggle.Checked += OnMacroItemEnabledChanged;
            toggle.Unchecked += OnMacroItemEnabledChanged;
            Grid.SetColumn(toggle, 1);
            topGrid.Children.Add(toggle);

            root.Children.Add(topGrid);

            var metaRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 6) };
            metaRow.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0x28, 0x6C, 0x7C, 0xFF)),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(6, 2, 6, 2),
                Margin = new Thickness(0, 0, 7, 0),
                Child = new TextBlock
                {
                    Text = macro.FormatTriggerDisplay(),
                    Foreground = accentHoverBrush,
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold
                }
            });
            metaRow.Children.Add(new TextBlock
            {
                Text = macro.FormatSummary(),
                Foreground = secondaryBrush,
                FontSize = 10.8,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            root.Children.Add(metaRow);

            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var editBtn = new Button
            {
                Content = "Edit",
                Style = frostedStyle,
                Padding = new Thickness(9, 3, 9, 3),
                FontSize = 10.5,
                Margin = new Thickness(0, 0, 5, 0),
                Tag = macro.Id
            };
            editBtn.Click += OnEditMacroClick;

            var delBtn = new Button
            {
                Content = "Delete",
                Style = dangerStyle,
                Padding = new Thickness(9, 3, 9, 3),
                FontSize = 10.5,
                Tag = macro.Id
            };
            delBtn.Click += OnDeleteMacroClick;

            actions.Children.Add(editBtn);
            actions.Children.Add(delBtn);
            root.Children.Add(actions);

            card.Child = root;
            MacroCardsHost.Children.Add(card);
        }
    }

    private void OpenMacroEditor(MacroDefinition? existing)
    {
        _loadingControls = true;
        try
        {
            _editingMacroId = existing?.Id;
            MacroEditorTitle.Text = existing is null ? "New Macro" : $"Edit {existing.Name}";

            var source = existing?.Clone() ?? new MacroDefinition
            {
                Name = $"Macro {_config.Macros.Macros.Count + 1}",
                Mode = MacroMode.ToggleRepeat,
                TriggerModifiers = HotkeyModifiers.Alt,
                TriggerVirtualKey = 0x46,
                TargetVirtualKey = 0x46,
                IntervalMs = 200,
                JitterMs = 25
            };

            MacroNameTextBox.Text = source.Name;
            MacroModeComboBox.SelectedValue = source.Mode;
            _editingMacroTriggerMods = source.TriggerModifiers;
            _editingMacroTriggerVk = source.TriggerVirtualKey;
            _editingMacroTargetVk = source.TargetVirtualKey;
            MacroIntervalTextBox.Text = source.IntervalMs.ToString(CultureInfo.InvariantCulture);
            MacroJitterTextBox.Text = source.JitterMs.ToString(CultureInfo.InvariantCulture);
            MacroIndicatorCornerComboBox.SelectedValue = source.IndicatorCorner;
            MacroIndicatorColorTextBox.Text = source.IndicatorColorHex;
            UpdateMacroIndicatorColorControls();
            _editingMacroSteps = source.SequenceSteps.Count > 0
                ? source.SequenceSteps.Select(s => s.Clone()).ToList()
                : [new MacroSequenceStep { VirtualKey = 0x46, DelayAfterMs = 120 }];

            MacroTriggerCaptureButton.Content = FormatCombo(_editingMacroTriggerMods, _editingMacroTriggerVk);
            MacroTargetCaptureButton.Content = HotkeyConfig.FormatVirtualKeyName(_editingMacroTargetVk);
            UpdateMacroEditorPanels();
            RenderMacroSequenceSteps();

            MacroListView.Visibility = Visibility.Collapsed;
            MacroEditorView.Visibility = Visibility.Visible;
            MacroNameTextBox.Focus();
        }
        finally
        {
            _loadingControls = false;
        }
    }

    private void CloseMacroEditor()
    {
        StopMacroKeyCaptures();
        _editingMacroId = null;
        MacroEditorView.Visibility = Visibility.Collapsed;
        MacroListView.Visibility = Visibility.Visible;
    }

    private void UpdateMacroEditorPanels()
    {
        var mode = MacroModeComboBox.SelectedValue is MacroMode m ? m : MacroMode.ToggleRepeat;
        MacroRepeatPanel.Visibility = mode != MacroMode.SimpleSequence ? Visibility.Visible : Visibility.Collapsed;
        MacroSequencePanel.Visibility = mode == MacroMode.SimpleSequence ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RenderMacroSequenceSteps()
    {
        MacroSequenceStepsHost.Children.Clear();
        var frostedStyle = (Style)FindResource("FrostedButtonStyle");
        var dangerStyle = (Style)FindResource("DangerButtonStyle");
        var textBoxStyle = (Style)FindResource("KerkenezTextBoxStyle");
        var secondaryBrush = (Brush)FindResource("TextSecondaryBrush");

        for (var i = 0; i < _editingMacroSteps.Count; i++)
        {
            var idx = i;
            var step = _editingMacroSteps[i];

            var grid = new Grid { Margin = new Thickness(0, 0, 0, 5) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(68) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var num = new TextBlock
            {
                Text = $"{i + 1}.",
                Foreground = secondaryBrush,
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(num, 0);
            grid.Children.Add(num);

            var keyBtn = new Button
            {
                Content = _capturingMacroStepIndex == i ? "Press key..." : HotkeyConfig.FormatVirtualKeyName(step.VirtualKey),
                Style = frostedStyle,
                Padding = new Thickness(6, 4, 6, 4),
                FontSize = 11,
                Margin = new Thickness(0, 0, 5, 0)
            };
            keyBtn.Click += (_, _) =>
            {
                ClearOtherCaptures();
                _capturingMacroStepIndex = idx;
                RenderMacroSequenceSteps();
                FocusForKeyCapture();
            };
            Grid.SetColumn(keyBtn, 1);
            grid.Children.Add(keyBtn);

            var delayBox = new TextBox
            {
                Text = step.DelayAfterMs.ToString(CultureInfo.InvariantCulture),
                Style = textBoxStyle,
                Padding = new Thickness(6, 4, 6, 4),
                FontSize = 11,
                Margin = new Thickness(0, 0, 5, 0),
                ToolTip = "Delay after step (ms)"
            };
            delayBox.TextChanged += (_, _) =>
            {
                if (int.TryParse(delayBox.Text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ms))
                {
                    step.DelayAfterMs = Math.Clamp(ms, 15, 10000);
                }
            };
            Grid.SetColumn(delayBox, 2);
            grid.Children.Add(delayBox);

            var delBtn = new Button
            {
                Content = "×",
                Style = dangerStyle,
                Padding = new Thickness(7, 3, 7, 3),
                FontSize = 11,
                IsEnabled = _editingMacroSteps.Count > 1
            };
            delBtn.Click += (_, _) =>
            {
                _editingMacroSteps.RemoveAt(idx);
                RenderMacroSequenceSteps();
            };
            Grid.SetColumn(delBtn, 3);
            grid.Children.Add(delBtn);

            MacroSequenceStepsHost.Children.Add(grid);
        }
    }

    private void OnMacroEngineToggleChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingControls)
        {
            return;
        }

        _config.Macros.EngineEnabled = MacroEngineEnabledCheckBox.IsChecked == true;
        SaveConfig();
        _onMacrosChanged();
        UpdateMacroStatusBanner();
    }

    private void OnMacroStopAllClick(object sender, RoutedEventArgs e)
    {
        _stopAllMacrosAction();
        UpdateMacroStatusBanner();
    }

    private void OnMacroIndicatorSizeChanged(object sender, TextChangedEventArgs e)
    {
        if (_loadingControls)
        {
            return;
        }

        if (!int.TryParse(MacroIndicatorSizeTextBox.Text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var size))
        {
            return;
        }

        _config.Macros.IndicatorSizeDip = Math.Clamp(size, 8, 48);
        SaveConfig();
        _onMacrosChanged();
    }

    private void OnPreviewMacroMarkersClick(object sender, RoutedEventArgs e)
    {
        _previewMacroMarkersAction();
        ShowLaunchFeedback(true, "Showing macro corner markers for 3 seconds.");
    }

    private void OnMacroIndicatorCornerChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingControls)
        {
            return;
        }

        UpdateMacroIndicatorColorControls();
    }

    private void OnMacroIndicatorColorTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loadingControls)
        {
            return;
        }

        UpdateMacroIndicatorColorPreview();
    }

    private void UpdateMacroIndicatorColorControls()
    {
        var corner = MacroIndicatorCornerComboBox.SelectedValue is MacroIndicatorCorner c
            ? c
            : MacroIndicatorCorner.None;
        MacroIndicatorColorTextBox.IsEnabled = corner != MacroIndicatorCorner.None;
        UpdateMacroIndicatorColorPreview();
    }

    private void UpdateMacroIndicatorColorPreview()
    {
        MacroIndicatorColorPreview.Background = CreateMacroColorBrush(MacroIndicatorColorTextBox.Text);
    }

    private static SolidColorBrush CreateMacroColorBrush(string? hex)
    {
        var normalized = OverlaySettings.NormalizeHexColor(hex, MacroDefinition.DefaultIndicatorColorHex);
        try
        {
            if (ColorConverter.ConvertFromString(normalized) is Color c)
            {
                var brush = new SolidColorBrush(c);
                brush.Freeze();
                return brush;
            }
        }
        catch
        {
            // Fall back safely.
        }

        var fallback = new SolidColorBrush(Color.FromRgb(0x00, 0xFF, 0x00));
        fallback.Freeze();
        return fallback;
    }

    private void OnAddSampleMacroClick(object sender, RoutedEventArgs e)
    {
        _config.Macros.Macros.Add(MacroSettings.CreateSampleAutoInteract());
        SaveConfig();
        _onMacrosChanged();
        RefreshMacroUi();
        ShowLaunchFeedback(true, "Added sample macro: Alt+F → F spam (200 ms ±25 ms). Enable engine when ready.");
    }

    private void OnNewMacroClick(object sender, RoutedEventArgs e) => OpenMacroEditor(null);

    private void OnEditMacroClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string id)
        {
            var found = _config.Macros.Macros.FirstOrDefault(m => m.Id == id);
            if (found is not null)
            {
                OpenMacroEditor(found);
            }
        }
    }

    private void OnDeleteMacroClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string id)
        {
            var found = _config.Macros.Macros.FirstOrDefault(m => m.Id == id);
            if (found is not null)
            {
                _config.Macros.Macros.Remove(found);
                SaveConfig();
                _onMacrosChanged();
                RefreshMacroUi();
                ShowLaunchFeedback(true, $"Deleted macro \"{found.Name}\".");
            }
        }
    }

    private void OnMacroItemEnabledChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingControls || sender is not CheckBox cb || cb.Tag is not string id)
        {
            return;
        }

        var found = _config.Macros.Macros.FirstOrDefault(m => m.Id == id);
        if (found is not null)
        {
            found.Enabled = cb.IsChecked == true;
            SaveConfig();
            _onMacrosChanged();
            UpdateMacroStatusBanner();
        }
    }

    private void OnMacroModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingControls)
        {
            return;
        }

        UpdateMacroEditorPanels();
    }

    private void OnMacroTriggerCaptureClick(object sender, RoutedEventArgs e)
    {
        ClearOtherCaptures();
        _capturingMacroTrigger = true;
        MacroTriggerCaptureButton.Content = "Press shortcut...";
        FocusForKeyCapture();
    }

    private void OnMacroTargetCaptureClick(object sender, RoutedEventArgs e)
    {
        ClearOtherCaptures();
        _capturingMacroTarget = true;
        MacroTargetCaptureButton.Content = "Press key...";
        FocusForKeyCapture();
    }

    private void OnAddMacroStepClick(object sender, RoutedEventArgs e)
    {
        _editingMacroSteps.Add(new MacroSequenceStep { VirtualKey = 0x46, DelayAfterMs = 120 });
        RenderMacroSequenceSteps();
    }

    private void OnCancelMacroEditClick(object sender, RoutedEventArgs e) => CloseMacroEditor();

    private void OnSaveMacroEditClick(object sender, RoutedEventArgs e)
    {
        var name = MacroNameTextBox.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(name))
        {
            ShowLaunchFeedback(false, "Macro name is required.");
            return;
        }

        if (!int.TryParse(MacroIntervalTextBox.Text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var intervalMs) || intervalMs < 20)
        {
            ShowLaunchFeedback(false, "Interval must be at least 20 ms.");
            return;
        }

        if (!int.TryParse(MacroJitterTextBox.Text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var jitterMs) || jitterMs < 0)
        {
            ShowLaunchFeedback(false, "Jitter must be 0 or greater (ms).");
            return;
        }

        var indicatorCorner = MacroIndicatorCornerComboBox.SelectedValue is MacroIndicatorCorner c
            ? c
            : MacroIndicatorCorner.None;
        var indicatorColorHex = MacroIndicatorColorTextBox.Text?.Trim() ?? string.Empty;
        if (indicatorCorner != MacroIndicatorCorner.None && !OverlaySettings.IsValidHexColor(indicatorColorHex))
        {
            ShowLaunchFeedback(false, "Marker color must be a valid hex code (e.g. #00FF00).");
            return;
        }

        var existing = _editingMacroId is not null
            ? _config.Macros.Macros.FirstOrDefault(x => x.Id == _editingMacroId)
            : null;

        var mode = MacroModeComboBox.SelectedValue is MacroMode m ? m : MacroMode.ToggleRepeat;
        var def = new MacroDefinition
        {
            Id = _editingMacroId ?? Guid.NewGuid().ToString("N"),
            Name = name,
            Enabled = existing?.Enabled ?? true,
            Mode = mode,
            TriggerModifiers = _editingMacroTriggerMods,
            TriggerVirtualKey = _editingMacroTriggerVk,
            TargetVirtualKey = _editingMacroTargetVk,
            IntervalMs = intervalMs,
            JitterMs = jitterMs,
            IndicatorCorner = indicatorCorner,
            IndicatorColorHex = OverlaySettings.IsValidHexColor(indicatorColorHex)
                ? indicatorColorHex
                : MacroDefinition.DefaultIndicatorColorHex,
            SequenceSteps = _editingMacroSteps.Select(s => s.Clone()).ToList()
        };
        def.Normalize();

        var idx = _config.Macros.Macros.FindIndex(x => x.Id == def.Id);
        if (idx >= 0)
        {
            _config.Macros.Macros[idx] = def;
        }
        else
        {
            _config.Macros.Macros.Add(def);
        }

        SaveConfig();
        _onMacrosChanged();
        CloseMacroEditor();
        RefreshMacroUi();
        ShowLaunchFeedback(true, $"Saved macro \"{def.Name}\".");
    }

    private void HandleMacroTriggerCaptureVirtualKey(int vk)
    {
        if (vk == Win32Interop.VK_ESCAPE)
        {
            StopMacroKeyCaptures();
            return;
        }

        if (HotkeyConfig.IsModifierVirtualKey(vk))
        {
            return;
        }

        _editingMacroTriggerMods = ReadLiveWin32Modifiers();
        _editingMacroTriggerVk = vk;
        StopMacroKeyCaptures();
    }

    private void HandleMacroTargetCaptureVirtualKey(int vk)
    {
        if (vk == Win32Interop.VK_ESCAPE)
        {
            StopMacroKeyCaptures();
            return;
        }

        if (!CombatKeybindSettings.IsValidKey(vk))
        {
            return;
        }

        _editingMacroTargetVk = vk;
        StopMacroKeyCaptures();
    }

    private void HandleMacroStepCaptureVirtualKey(int stepIdx, int vk)
    {
        if (vk == Win32Interop.VK_ESCAPE)
        {
            StopMacroKeyCaptures();
            return;
        }

        if (!CombatKeybindSettings.IsValidKey(vk))
        {
            return;
        }

        if (stepIdx >= 0 && stepIdx < _editingMacroSteps.Count)
        {
            _editingMacroSteps[stepIdx].VirtualKey = vk;
        }

        StopMacroKeyCaptures();
    }

    private void StopCombatKeybindCapture()
    {
        _capturingCombatBindTag = null;
        RefreshCombatKeybindButtons();
    }

    private void FocusForKeyCapture()
    {
        Activate();
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != nint.Zero)
        {
            _ = Win32Interop.SetForegroundWindow(hwnd);
        }

        Keyboard.Focus(this);
    }

    private void RefreshLiveTimersPanel()
    {
        if (!IsVisible || PanelOverlay.Visibility != Visibility.Visible)
        {
            return;
        }

        var hookActive = _isHookActive();
        TelHookStatus.Text = hookActive
            ? "Input hook: Active in Genshin"
            : "Input hook: Paused (game unfocused or flyout open)";
        TelHookStatus.Foreground = (Brush)FindResource(hookActive ? "SuccessBrush" : "TextMutedBrush");

        var snapshot = _getCombatSnapshot();
        LiveTimersHost.Children.Clear();

        var primaryBrush = (Brush)FindResource("TextPrimaryBrush");
        var secondaryBrush = (Brush)FindResource("TextSecondaryBrush");
        var mutedBrush = (Brush)FindResource("TextMutedBrush");
        var accentBrush = (Brush)FindResource("AccentHoverBrush");

        foreach (var kv in snapshot.Slots.OrderBy(p => (int)p.Key))
        {
            var s = kv.Value;
            var name = string.IsNullOrWhiteSpace(s.CharacterName) ? "(Empty)" : s.CharacterName;
            var slotLabel = $"{(int)s.Slot}. {name}" + (s.IsActiveOnField ? "  ★" : string.Empty);

            var parts = new List<string>(3);
            if (s.CharacterName is not null)
            {
                parts.Add(s.IsSkillRecharging
                    ? $"E {s.SkillRemainingSeconds:0.0}s ({s.CurrentSkillCharges}/{s.MaxSkillCharges})"
                    : $"E Ready ({s.CurrentSkillCharges}/{s.MaxSkillCharges})");
                if (s.IsSkillDurationActive)
                {
                    parts.Add($"E Dur {s.SkillDurationRemainingSeconds:0.0}s");
                }
                parts.Add(s.IsBurstReady ? "Q Ready" : $"Q {s.BurstRemainingSeconds:0.0}s");
                if (s.IsBurstDurationActive)
                {
                    parts.Add($"Q Dur {s.BurstDurationRemainingSeconds:0.0}s");
                }
                if (s.ItemPhase is ItemTimerPhase.Lasting or ItemTimerPhase.Arming)
                {
                    parts.Add($"{s.ItemPhase} {s.ItemRemainingSeconds:0.0}s");
                }
                else if (s.ItemPhase == ItemTimerPhase.Armed)
                {
                    parts.Add("Item Armed");
                }
            }

            var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var left = new TextBlock
            {
                Text = slotLabel,
                Foreground = s.IsActiveOnField ? accentBrush : (s.CharacterName is null ? mutedBrush : primaryBrush),
                FontSize = 11,
                FontWeight = s.IsActiveOnField ? FontWeights.SemiBold : FontWeights.Normal,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            var right = new TextBlock
            {
                Text = parts.Count == 0 ? "—" : string.Join("  •  ", parts),
                Foreground = parts.Count == 0 ? mutedBrush : secondaryBrush,
                FontSize = 10.5,
                HorizontalAlignment = HorizontalAlignment.Right,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(left, 0);
            Grid.SetColumn(right, 1);
            row.Children.Add(left);
            row.Children.Add(right);
            LiveTimersHost.Children.Add(row);
        }
    }

    private void OnResetCombatTimersClick(object sender, RoutedEventArgs e)
    {
        _resetCombatTimers();
        RefreshLiveTimersPanel();
    }

    private void OnNavTabChecked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || sender is not RadioButton rb || rb.Tag is not string tag)
        {
            return;
        }

        SelectTab(tag, persist: true);
    }

    private void OnLaunchButtonClick(object sender, RoutedEventArgs e)
    {
        var (success, message) = _launchAction(_config.Launcher);
        ShowLaunchFeedback(success, message);
        if (!success && string.IsNullOrWhiteSpace(_config.Launcher.GameExecutablePath))
        {
            SelectTab("Settings", persist: true);
        }
    }

    private void OnPopOutButtonClick(object sender, RoutedEventArgs e)
    {
        HideFlyout();
        _popOutAction?.Invoke();
    }

    private void OnExitAppClick(object sender, RoutedEventArgs e)
    {
        if (_isPopout)
        {
            Close();
        }
        else
        {
            _exitAction();
        }
    }

    // --- Quick Team Switcher & Team Templates ---

    private void OnQuickTeamSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingControls || QuickTeamComboBox.SelectedValue is not string teamId)
        {
            return;
        }

        if (_roster.SetActiveTeam(teamId))
        {
            SaveConfig();
            _onCombatConfigChanged();
            RefreshRosterUi();
        }
    }

    private void OnNewTeamClick(object sender, RoutedEventArgs e)
    {
        _creatingNewTeam = true;
        TeamNameEditTextBox.Text = $"Team {_config.Teams.Count + 1}";
        TeamNameEditRow.Visibility = Visibility.Visible;
        TeamNameEditTextBox.Focus();
        TeamNameEditTextBox.SelectAll();
    }

    private void OnRenameTeamClick(object sender, RoutedEventArgs e)
    {
        var active = _roster.GetActiveTeam();
        if (active is null)
        {
            return;
        }

        _creatingNewTeam = false;
        TeamNameEditTextBox.Text = active.Name;
        TeamNameEditRow.Visibility = Visibility.Visible;
        TeamNameEditTextBox.Focus();
        TeamNameEditTextBox.SelectAll();
    }

    private void OnConfirmTeamNameClick(object sender, RoutedEventArgs e) => CommitTeamNameEdit();

    private void OnCancelTeamNameClick(object sender, RoutedEventArgs e)
    {
        TeamNameEditRow.Visibility = Visibility.Collapsed;
        _creatingNewTeam = false;
    }

    private void OnTeamNameEditKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            CommitTeamNameEdit();
        }
    }

    private void CommitTeamNameEdit()
    {
        var name = TeamNameEditTextBox.Text?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            ShowLaunchFeedback(false, "Team name cannot be empty.");
            return;
        }

        if (_creatingNewTeam)
        {
            var created = _roster.CreateTeam(name);
            _roster.SetActiveTeam(created.Id);
            ShowLaunchFeedback(true, $"Created team \"{created.Name}\".");
        }
        else
        {
            var active = _roster.GetActiveTeam();
            if (active is not null)
            {
                _roster.RenameTeam(active.Id, name);
                ShowLaunchFeedback(true, $"Renamed team to \"{name}\".");
            }
        }

        _creatingNewTeam = false;
        TeamNameEditRow.Visibility = Visibility.Collapsed;
        SaveConfig();
        _onCombatConfigChanged();
        RefreshRosterUi();
    }

    private void OnDeleteTeamClick(object sender, RoutedEventArgs e)
    {
        var active = _roster.GetActiveTeam();
        if (active is null)
        {
            return;
        }

        var oldName = active.Name;
        if (_roster.DeleteTeam(active.Id))
        {
            TeamNameEditRow.Visibility = Visibility.Collapsed;
            SaveConfig();
            _onCombatConfigChanged();
            RefreshRosterUi();
            ShowLaunchFeedback(true, $"Deleted team \"{oldName}\".");
        }
    }

    private void OnSlotSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingControls || sender is not ComboBox combo || combo.Tag is not string tag)
        {
            return;
        }

        var active = _roster.GetActiveTeam();
        if (active is null || !int.TryParse(tag, out var slotNum) || slotNum is < 1 or > 4)
        {
            return;
        }

        var selectedId = combo.SelectedValue as string;
        var charId = string.IsNullOrWhiteSpace(selectedId) ? null : selectedId;
        var slot = (PartySlotIndex)slotNum;

        if (_roster.AssignSlot(active.Id, slot, charId))
        {
            SaveConfig();
            _onCombatConfigChanged();
            RefreshRosterUi();
        }
    }

    // --- Saved Character Library ---

    private void OnNewCharacterClick(object sender, RoutedEventArgs e) => OpenCharacterEditor(null);

    private void OnAddSampleCharacterClick(object sender, RoutedEventArgs e)
    {
        var sample = RosterManager.CreateSampleNeuvillette();
        _roster.SaveCharacter(sample);
        SaveConfig();
        RefreshRosterUi();
        ShowLaunchFeedback(true, "Added sample character: Neuvillette (Sacrificial Jade).");
    }

    private void OnEditCharacterClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string id && _roster.FindCharacter(id) is CharacterProfile ch)
        {
            OpenCharacterEditor(ch);
        }
    }

    private void OnDuplicateCharacterClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string id)
        {
            var copy = _roster.DuplicateCharacter(id);
            if (copy is not null)
            {
                SaveConfig();
                RefreshRosterUi();
                ShowLaunchFeedback(true, $"Duplicated as \"{copy.Name}\".");
            }
        }
    }

    private void OnDeleteCharacterClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string id)
        {
            var ch = _roster.FindCharacter(id);
            if (ch is not null && _roster.DeleteCharacter(id))
            {
                SaveConfig();
                _onCombatConfigChanged();
                RefreshRosterUi();
                ShowLaunchFeedback(true, $"Deleted character \"{ch.Name}\".");
            }
        }
    }

    private void OnCharEditorToggleChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingControls)
        {
            return;
        }

        UpdateCharEditorConditionalPanels();
    }

    private void OnCharWhiteBoxModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingControls)
        {
            return;
        }

        UpdateCharEditorConditionalPanels();
    }

    private void OnCancelCharacterEditClick(object sender, RoutedEventArgs e) => CloseCharacterEditor();

    private void OnSaveCharacterEditClick(object sender, RoutedEventArgs e)
    {
        var name = CharNameTextBox.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(name))
        {
            ShowLaunchFeedback(false, "Character name is required.");
            CharNameTextBox.Focus();
            return;
        }

        if (!TryParseDoubleFlexible(CharTapECdTextBox.Text, out var tapE) || tapE < 0)
        {
            ShowLaunchFeedback(false, "Tap E cooldown must be a valid non-negative number.");
            return;
        }

        if (!int.TryParse(CharChargesTextBox.Text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var charges) || charges < 1)
        {
            ShowLaunchFeedback(false, "E max charges must be an integer >= 1.");
            return;
        }

        if (!TryParseDoubleFlexible(CharQCdTextBox.Text, out var burstQ) || burstQ < 0)
        {
            ShowLaunchFeedback(false, "Q cooldown must be a valid non-negative number.");
            return;
        }

        var hasHoldE = CharHasHoldECheckBox.IsChecked == true;
        var holdE = 15.0;
        var holdThreshold = 0.45;
        if (hasHoldE)
        {
            if (!TryParseDoubleFlexible(CharHoldECdTextBox.Text, out holdE) || holdE < 0)
            {
                ShowLaunchFeedback(false, "Hold E cooldown must be a valid non-negative number.");
                return;
            }

            if (!TryParseDoubleFlexible(CharHoldThresholdTextBox.Text, out holdThreshold) || holdThreshold < 0.05)
            {
                ShowLaunchFeedback(false, "Hold threshold must be at least 0.05 seconds.");
                return;
            }
        }

        var hasSkillDur = CharHasSkillDurationCheckBox.IsChecked == true;
        var skillDur = 0.0;
        var holdSkillDur = 0.0;
        if (hasSkillDur)
        {
            if (!TryParseDoubleFlexible(CharSkillDurationTextBox.Text, out skillDur) || skillDur < 0)
            {
                ShowLaunchFeedback(false, "E duration must be a valid non-negative number.");
                return;
            }

            if (hasHoldE && (!TryParseDoubleFlexible(CharHoldSkillDurationTextBox.Text, out holdSkillDur) || holdSkillDur < 0))
            {
                ShowLaunchFeedback(false, "Hold E duration must be a valid non-negative number.");
                return;
            }
        }

        var hasBurstDur = CharHasBurstDurationCheckBox.IsChecked == true;
        var burstDur = 0.0;
        if (hasBurstDur)
        {
            if (!TryParseDoubleFlexible(CharBurstDurationTextBox.Text, out burstDur) || burstDur < 0)
            {
                ShowLaunchFeedback(false, "Q duration must be a valid non-negative number.");
                return;
            }
        }

        var itemEnabled = CharItemEnabledCheckBox.IsChecked == true;
        var itemArm = 5.0;
        var itemLast = 10.0;
        if (itemEnabled)
        {
            if (!TryParseDoubleFlexible(CharItemArmTextBox.Text, out itemArm) || itemArm < 0)
            {
                ShowLaunchFeedback(false, "Off-field arming duration must be >= 0.");
                return;
            }

            if (!TryParseDoubleFlexible(CharItemLastTextBox.Text, out itemLast) || itemLast < 0)
            {
                ShowLaunchFeedback(false, "On-field lasting duration must be >= 0.");
                return;
            }
        }

        var mode = CharWhiteBoxModeComboBox.SelectedValue is WhiteBoxDisplayMode m
            ? m
            : WhiteBoxDisplayMode.PriorityOrder;

        var profile = new CharacterProfile
        {
            Id = _editingCharacterId ?? Guid.NewGuid().ToString("N"),
            Name = name,
            TapSkillCooldownSeconds = tapE,
            HasSkillDuration = hasSkillDur,
            SkillDurationSeconds = skillDur,
            HasHoldSkill = hasHoldE,
            HoldSkillCooldownSeconds = holdE,
            HoldSkillDurationSeconds = holdSkillDur,
            HoldThresholdSeconds = holdThreshold,
            SkillMaxCharges = charges,
            BurstCooldownSeconds = burstQ,
            HasBurstDuration = hasBurstDur,
            BurstDurationSeconds = burstDur,
            ItemTimer = new ItemPassiveTimerConfig
            {
                Enabled = itemEnabled,
                Name = CharItemNameTextBox.Text?.Trim() ?? string.Empty,
                OffFieldArmSeconds = itemArm,
                OnFieldLastingSeconds = itemLast
            },
            WhiteBoxDisplay = new WhiteBoxDisplayPreference
            {
                Mode = mode,
                PriorityOrder = [.. _editingPriorityOrder]
            }
        };

        var saved = _roster.SaveCharacter(profile);
        SaveConfig();
        _onCombatConfigChanged();
        CloseCharacterEditor();
        RefreshRosterUi();
        ShowLaunchFeedback(true, $"Saved character \"{saved.Name}\".");
    }

    // --- Combat Keybinds ---

    private void OnCombatKeybindCaptureClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string tag)
        {
            return;
        }

        if (_capturingHotkey)
        {
            StopHotkeyCapture();
            var (ok, err) = _applyHotkeyAction(_config.FlyoutHotkey);
            SetHotkeyStatus(ok, err);
        }

        if (_capturingRedetectHotkey)
        {
            StopRedetectHotkeyCapture();
            var (ok, err) = _applyRedetectHotkeyAction(_config.RedetectHudHotkey);
            SetRedetectHotkeyStatus(ok, err);
        }

        RefreshCombatKeybindButtons();
        _capturingCombatBindTag = tag;
        btn.Content = "Press key...";
        FocusForKeyCapture();
    }

    private void OnAltInstantBurstToggleChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingControls)
        {
            return;
        }

        _config.CombatKeybinds.EnableAltSlotInstantBurst = AltInstantBurstCheckBox.IsChecked == true;
        SaveConfig();
        _onCombatConfigChanged();
    }

    private void OnResetCombatKeybindsClick(object sender, RoutedEventArgs e)
    {
        _config.CombatKeybinds.ResetToDefaults();
        StopCombatKeybindCapture();
        SaveConfig();
        _onCombatConfigChanged();
        ShowLaunchFeedback(true, "Combat keybinds reset to defaults (1-4, E, Q).");
    }

    // --- Launcher & Global Hotkey ---

    private void OnLauncherFieldChanged(object sender, TextChangedEventArgs e)
    {
        if (_loadingControls)
        {
            return;
        }

        _config.Launcher.GameExecutablePath = GamePathTextBox.Text;
        _config.Launcher.ExtraLaunchArguments = ExtraArgsTextBox.Text;
        SaveConfig();
    }

    private void OnLauncherToggleChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingControls)
        {
            return;
        }

        _config.Launcher.UsePopupWindow = PopupWindowCheckBox.IsChecked == true;
        _config.Launcher.AutoLaunchGameOnStartup = AutoLaunchCheckBox.IsChecked == true;
        _config.Launcher.AutoExitWhenGameCloses = AutoExitCheckBox.IsChecked == true;
        SaveConfig();
    }

    private void OnBrowseGamePathClick(object sender, RoutedEventArgs e)
    {
        _suppressDeactivate = true;
        try
        {
            var dialog = new OpenFileDialog
            {
                Title = "Select Genshin Impact Executable",
                Filter = "Executables (*.exe)|*.exe|All Files (*.*)|*.*",
                CheckFileExists = true
            };

            if (dialog.ShowDialog(this) == true)
            {
                GamePathTextBox.Text = dialog.FileName;
                ShowLaunchFeedback(true, $"Selected: {System.IO.Path.GetFileName(dialog.FileName)}");
            }
        }
        finally
        {
            _suppressDeactivate = false;
            Activate();
        }
    }

    private void OnAutoDetectPathClick(object sender, RoutedEventArgs e)
    {
        var found = GameLaunchCommandBuilder.FindCommonGameExecutable();
        if (found is not null)
        {
            GamePathTextBox.Text = found;
            ShowLaunchFeedback(true, $"Found install: {found}");
        }
        else
        {
            ShowLaunchFeedback(false, "Could not auto-detect GenshinImpact.exe. Use Browse to select it.");
        }
    }

    private void OnHotkeyToggleChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingControls)
        {
            return;
        }

        _config.FlyoutHotkey.Enabled = HotkeyEnabledCheckBox.IsChecked == true;
        SaveConfig();
        var (ok, err) = _applyHotkeyAction(_config.FlyoutHotkey);
        SetHotkeyStatus(ok, err);
    }

    private void OnHotkeyCaptureClick(object sender, RoutedEventArgs e)
    {
        StopCombatKeybindCapture();
        if (_capturingRedetectHotkey)
        {
            StopRedetectHotkeyCapture();
            var (ok, err) = _applyRedetectHotkeyAction(_config.RedetectHudHotkey);
            SetRedetectHotkeyStatus(ok, err);
        }

        _suspendHotkeyAction();
        _capturingHotkey = true;
        HotkeyCaptureButton.Content = "Press keys... (Esc cancels)";
        HotkeyStatusText.Text = "Listening for shortcut...";
        HotkeyStatusText.Foreground = (Brush)FindResource("AccentHoverBrush");
        FocusForKeyCapture();
    }

    private void OnHotkeyResetClick(object sender, RoutedEventArgs e)
    {
        var def = HotkeyConfig.DefaultFlyout;
        _config.FlyoutHotkey.Enabled = def.Enabled;
        _config.FlyoutHotkey.Modifiers = def.Modifiers;
        _config.FlyoutHotkey.VirtualKey = def.VirtualKey;

        _loadingControls = true;
        HotkeyEnabledCheckBox.IsChecked = true;
        _loadingControls = false;

        StopHotkeyCapture();
        SaveConfig();
        var (ok, err) = _applyHotkeyAction(_config.FlyoutHotkey);
        SetHotkeyStatus(ok, err);
    }

    // --- Formatting & Parsing Helpers ---

    private static bool TryParseDoubleFlexible(string? raw, out double value)
    {
        var normalized = (raw ?? string.Empty).Trim().Replace(',', '.');
        return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
    }

    private static string FormatSeconds(double seconds) =>
        seconds.ToString("0.##", CultureInfo.InvariantCulture);

    private static string FormatCharacterSummary(CharacterProfile ch)
    {
        var parts = new List<string>(5)
        {
            $"E {FormatSeconds(ch.TapSkillCooldownSeconds)}s"
            + (ch.HasSkillDuration && ch.SkillDurationSeconds > 0 ? $"/{FormatSeconds(ch.SkillDurationSeconds)}s dur" : string.Empty)
            + (ch.SkillMaxCharges > 1 ? $" (×{ch.SkillMaxCharges})" : string.Empty)
        };

        if (ch.HasHoldSkill)
        {
            parts.Add($"Hold E {FormatSeconds(ch.HoldSkillCooldownSeconds)}s"
                      + (ch.HasSkillDuration && ch.HoldSkillDurationSeconds > 0 ? $"/{FormatSeconds(ch.HoldSkillDurationSeconds)}s dur" : string.Empty));
        }

        parts.Add($"Q {FormatSeconds(ch.BurstCooldownSeconds)}s"
                  + (ch.HasBurstDuration && ch.BurstDurationSeconds > 0 ? $"/{FormatSeconds(ch.BurstDurationSeconds)}s dur" : string.Empty));

        if (ch.ItemTimer.Enabled)
        {
            var label = string.IsNullOrWhiteSpace(ch.ItemTimer.Name) ? "Item" : ch.ItemTimer.Name;
            parts.Add($"{label}: {FormatSeconds(ch.ItemTimer.OffFieldArmSeconds)}s/{FormatSeconds(ch.ItemTimer.OnFieldLastingSeconds)}s");
        }

        return string.Join("  •  ", parts);
    }

    private static string FormatWhiteBoxSummary(WhiteBoxDisplayPreference pref)
    {
        pref.Normalize();
        return pref.Mode switch
        {
            WhiteBoxDisplayMode.PriorityOrder => string.Join(" → ", pref.PriorityOrder.Select(FormatTimerKindShort)),
            WhiteBoxDisplayMode.ItemTimerOnly => "Item Timer only",
            WhiteBoxDisplayMode.SkillEOnly => "Skill E only",
            WhiteBoxDisplayMode.BurstQOnly => "Burst Q only",
            WhiteBoxDisplayMode.Disabled => "Disabled",
            _ => "Priority"
        };
    }

    private static string FormatTimerKind(WhiteBoxTimerKind kind) => kind switch
    {
        WhiteBoxTimerKind.ItemTimer => "Item / Passive Timer",
        WhiteBoxTimerKind.SkillE => "Skill (E) Cooldown",
        WhiteBoxTimerKind.BurstQ => "Burst (Q) Cooldown",
        _ => kind.ToString()
    };

    private static string FormatTimerKindShort(WhiteBoxTimerKind kind) => kind switch
    {
        WhiteBoxTimerKind.ItemTimer => "Item",
        WhiteBoxTimerKind.SkillE => "E",
        WhiteBoxTimerKind.BurstQ => "Q",
        _ => kind.ToString()
    };

    private static string FormatAspectRatio(int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            return "—";
        }

        var ratio = width / (double)height;
        var common = ratio switch
        {
            >= 1.58 and <= 1.62 => "16:10",
            >= 1.75 and <= 1.80 => "16:9",
            >= 2.30 and <= 2.42 => "21:9",
            >= 1.31 and <= 1.36 => "4:3",
            _ => null
        };

        return common is null ? $"{ratio:F2}:1" : $"{common} ({ratio:F2}:1)";
    }
}
