using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using GenshinOverlay.App.Native;
using GenshinOverlay.Core.Config;
using GenshinOverlay.Core.Launcher;
using GenshinOverlay.Core.Layout;
using GenshinOverlay.Core.Models;
using GenshinOverlay.Core.Monitoring;
using Microsoft.Win32;

namespace GenshinOverlay.App.UI;

public partial class FlyoutWindow : Window
{
    private readonly AppConfig _config;
    private readonly AppConfigStore _configStore;
    private readonly Func<LauncherSettings, (bool Success, string Message)> _launchAction;
    private readonly Func<HotkeyConfig, (bool Success, string? Error)> _applyHotkeyAction;
    private readonly Action _exitAction;

    private bool _loadingControls;
    private bool _suppressDeactivate;
    private bool _capturingHotkey;
    private DateTime _lastDeactivatedUtc = DateTime.MinValue;

    public FlyoutWindow(
        AppConfig config,
        AppConfigStore configStore,
        Func<LauncherSettings, (bool Success, string Message)> launchAction,
        Func<HotkeyConfig, (bool Success, string? Error)> applyHotkeyAction,
        Action exitAction)
    {
        InitializeComponent();

        _config = config;
        _configStore = configStore;
        _launchAction = launchAction;
        _applyHotkeyAction = applyHotkeyAction;
        _exitAction = exitAction;

        LoadConfigIntoControls();
        SelectTab(_config.LastSelectedTab, persist: false);
        FooterConfigText.Text = $"v0.1.0  •  {_configStore.ConfigFilePath}";

        Deactivated += OnWindowDeactivated;
        PreviewKeyDown += OnWindowPreviewKeyDown;
    }

    public void UpdateGameState(GameProcessSnapshot snapshot)
    {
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
    }

    public void HideFlyout()
    {
        StopHotkeyCapture();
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
        }
        finally
        {
            _loadingControls = false;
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
        if (_capturingHotkey)
        {
            e.Handled = true;
            HandleHotkeyCaptureKeyDown(e);
            return;
        }

        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            HideFlyout();
        }
    }

    private void HandleHotkeyCaptureKeyDown(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape)
        {
            StopHotkeyCapture();
            return;
        }

        var vk = KeyInterop.VirtualKeyFromKey(key);
        if (HotkeyConfig.IsModifierVirtualKey(vk))
        {
            return;
        }

        var mods = HotkeyModifiers.None;
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) mods |= HotkeyModifiers.Control;
        if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0) mods |= HotkeyModifiers.Alt;
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) mods |= HotkeyModifiers.Shift;
        if ((Keyboard.Modifiers & ModifierKeys.Windows) != 0) mods |= HotkeyModifiers.Win;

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

    private void OnHideButtonClick(object sender, RoutedEventArgs e) => HideFlyout();

    private void OnExitAppClick(object sender, RoutedEventArgs e) => _exitAction();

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
        _capturingHotkey = true;
        HotkeyCaptureButton.Content = "Press keys... (Esc cancels)";
        HotkeyStatusText.Text = "Listening for shortcut...";
        HotkeyStatusText.Foreground = (Brush)FindResource("AccentHoverBrush");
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
