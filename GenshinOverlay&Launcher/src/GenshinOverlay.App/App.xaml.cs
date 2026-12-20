using System.Windows;
using GenshinOverlay.App.Services;
using GenshinOverlay.App.UI;
using GenshinOverlay.Core.Config;
using GenshinOverlay.Core.Monitoring;

namespace GenshinOverlay.App;

public partial class App : Application
{
    private const string SingleInstanceMutexName = @"Local\Kerkenez_GenshinOverlayLauncher_SingleInstance";
    private const string ShowFlyoutEventName = @"Local\Kerkenez_GenshinOverlayLauncher_ShowFlyout";
    private const string SteamPlayEventName = @"Local\Kerkenez_GenshinOverlayLauncher_SteamPlay";

    internal static bool LaunchedFromSteam { get; set; }

    private Mutex? _instanceMutex;
    private EventWaitHandle? _showEvent;
    private RegisteredWaitHandle? _showEventWait;
    private EventWaitHandle? _steamPlayEvent;
    private RegisteredWaitHandle? _steamPlayEventWait;

    private AppConfigStore? _configStore;
    private AppConfig? _config;
    private TrayHostService? _trayHost;
    private GameProcessMonitor? _gameMonitor;
    private GlobalKeyboardHookService? _keyboardHook;
    private CombatSessionController? _combatController;
    private MacroSessionController? _macroController;
    private DialogueDiagnosticController? _dialogueDiagController;
    private HudDetectionController? _hudController;
    private OverlayRenderController? _overlayController;
    private FlyoutWindow? _flyoutWindow;
    private FlyoutWindow? _popoutWindow;

    private (bool Success, string? Error) _flyoutHotkeyStatus = (true, null);
    private (bool Success, string? Error) _redetectHotkeyStatus = (true, null);
    private bool _syncingSibling;
    private bool _isGameFocused;
    private bool _isFlyoutOpen;
    private bool _isShuttingDown;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _instanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out var createdNew);
        if (!createdNew)
        {
            TrySignalExistingInstance(LaunchedFromSteam ? SteamPlayEventName : ShowFlyoutEventName);
            Shutdown(0);
            return;
        }

        _configStore = new AppConfigStore();
        _config = _configStore.Load();

        _trayHost = new TrayHostService();
        _trayHost.Initialize("Kerkenez Genshin — Waiting for game");

        _keyboardHook = new GlobalKeyboardHookService();
        _keyboardHook.Start();

        _combatController = new CombatSessionController(_keyboardHook);
        _combatController.SyncTeamAndKeybinds(_config);

        _macroController = new MacroSessionController(_keyboardHook);
        _macroController.SyncSettings(_config.Macros);

        _dialogueDiagController = new DialogueDiagnosticController(_keyboardHook, Dispatcher);

        _hudController = new HudDetectionController(_config, Dispatcher);
        _hudController.CalibrationSaved += () =>
        {
            try
            {
                _configStore.Save(_config);
            }
            catch
            {
                // Ignore transient disk write failures during periodic calibration cache saves.
            }
        };

        _overlayController = new OverlayRenderController(
            _config,
            () => _combatController.GetCurrentSnapshot(),
            () => _macroController.GetRunningMacroIds(),
            Dispatcher,
            () => _dialogueDiagController.ToOverlayState());

        _flyoutWindow = CreateWindow(isPopout: false);
        _flyoutWindow.IsVisibleChanged += (_, _) =>
        {
            _isFlyoutOpen = _flyoutWindow.IsVisible;
            UpdateHookGate();
        };

        _macroController.RunningMacrosChanged += ids =>
            Dispatcher.Invoke(() =>
            {
                _overlayController?.UpdateRunningMacros();
                _flyoutWindow?.UpdateRunningMacros(ids);
                _popoutWindow?.UpdateRunningMacros(ids);
            });

        _dialogueDiagController.SnapshotUpdated += (snap, log) =>
            Dispatcher.Invoke(() =>
            {
                _overlayController?.UpdateDialogueDiagnostic();
                _flyoutWindow?.UpdateDialogueDiagnostic(snap, log);
                _popoutWindow?.UpdateDialogueDiagnostic(snap, log);
            });

        _hudController.HudStateChanged += result => Dispatcher.Invoke(() =>
        {
            _overlayController.UpdateHudState(result);
            _flyoutWindow?.UpdateHudDetectionState(result);
            _popoutWindow?.UpdateHudDetectionState(result);
        });

        _flyoutHotkeyStatus = _trayHost.ApplyHotkey(_config.FlyoutHotkey);
        _flyoutWindow.SetHotkeyStatus(_flyoutHotkeyStatus.Success, _flyoutHotkeyStatus.Error);

        _redetectHotkeyStatus = _trayHost.ApplyRedetectHotkey(_config.RedetectHudHotkey);
        _flyoutWindow.SetRedetectHotkeyStatus(_redetectHotkeyStatus.Success, _redetectHotkeyStatus.Error);

        _trayHost.TrayLeftClicked += (x, y) => Dispatcher.Invoke(() => _flyoutWindow.ToggleFlyout(x, y));
        _trayHost.TrayRightClicked += (x, y) => Dispatcher.Invoke(() => _flyoutWindow.ToggleFlyout(x, y));
        _trayHost.HotkeyPressed += () => Dispatcher.Invoke(() => _flyoutWindow.ToggleFlyout());
        _trayHost.RedetectHotkeyPressed += () => Dispatcher.Invoke(() =>
        {
            var res = _hudController.ForceRedetectNow();
            _overlayController.UpdateHudState(res);
            _flyoutWindow.UpdateHudDetectionState(res);
            _popoutWindow?.UpdateHudDetectionState(res);
        });

        SetupShowEventListener();

        _gameMonitor = new GameProcessMonitor(Dispatcher);
        _gameMonitor.StateChanged += OnGameStateChanged;
        _gameMonitor.GameExited += OnGameExited;
        _gameMonitor.Start();

        // Sync initial UI state, hook gate, HUD detector, overlay, and tooltip.
        OnGameStateChanged(_gameMonitor.Current);
        _flyoutWindow.UpdateHudDetectionState(_hudController.Current);

        if (_config.Launcher.AutoLaunchGameOnStartup && !_gameMonitor.Current.IsRunning)
        {
            var (ok, msg) = GameLauncherService.Launch(_config.Launcher);
            if (!ok)
            {
                _flyoutWindow.ShowLaunchFeedback(false, msg);
                _flyoutWindow.ShowFlyout();
            }
        }
        else if (LaunchedFromSteam && !_gameMonitor.Current.IsRunning)
        {
            // Give Steam players immediate visual confirmation when auto-launch is off.
            _flyoutWindow.ShowFlyout();
        }
    }

    private FlyoutWindow CreateWindow(bool isPopout) =>
        new(
            _config!,
            _configStore!,
            GameLauncherService.Launch,
            hotkey =>
            {
                _flyoutHotkeyStatus = _trayHost!.ApplyHotkey(hotkey);
                _flyoutWindow?.SetHotkeyStatus(_flyoutHotkeyStatus.Success, _flyoutHotkeyStatus.Error);
                _popoutWindow?.SetHotkeyStatus(_flyoutHotkeyStatus.Success, _flyoutHotkeyStatus.Error);
                return _flyoutHotkeyStatus;
            },
            () => _trayHost!.UnregisterHotkey(),
            hotkey =>
            {
                _redetectHotkeyStatus = _trayHost!.ApplyRedetectHotkey(hotkey);
                _flyoutWindow?.SetRedetectHotkeyStatus(_redetectHotkeyStatus.Success, _redetectHotkeyStatus.Error);
                _popoutWindow?.SetRedetectHotkeyStatus(_redetectHotkeyStatus.Success, _redetectHotkeyStatus.Error);
                return _redetectHotkeyStatus;
            },
            () => _trayHost!.UnregisterRedetectHotkey(),
            () => _hudController!.ForceRedetectNow(),
            () => _hudController!.ClearCache(),
            () => _hudController!.CacheEntryCount,
            () => _overlayController!.ApplySettings(),
            () => _overlayController!.StartPreview(TimeSpan.FromSeconds(5)),
            () =>
            {
                _macroController!.SyncSettings(_config!.Macros);
                _overlayController!.ApplySettings();
            },
            () => _macroController!.StopAll(),
            () => _macroController!.GetRunningMacroIds(),
            () => _overlayController!.StartMacroMarkerPreview(TimeSpan.FromSeconds(3)),
            () => _combatController!.SyncTeamAndKeybinds(_config!),
            () => _combatController!.GetCurrentSnapshot(),
            () => _combatController!.IsHookActive,
            () => _combatController!.ResetTimers(),
            RequestExit,
            isPopout: isPopout,
            popOutAction: isPopout ? null : OpenOrFocusPopoutWindow,
            onAnyConfigSaved: () => SyncSiblingWindow(isPopout),
            setDialogueDiagEnabled: enabled =>
            {
                _dialogueDiagController!.SetEnabled(enabled);
                _flyoutWindow?.SetDialogueDiagToggleState(enabled);
                _popoutWindow?.SetDialogueDiagToggleState(enabled);
                _overlayController?.UpdateDialogueDiagnostic();
            },
            resetDialogueDiag: () =>
            {
                _dialogueDiagController!.ResetCounters();
                _overlayController?.UpdateDialogueDiagnostic();
            });

    private void OpenOrFocusPopoutWindow()
    {
        if (_popoutWindow is not null)
        {
            if (_popoutWindow.WindowState == WindowState.Minimized)
            {
                _popoutWindow.WindowState = WindowState.Normal;
            }

            _popoutWindow.Activate();
            return;
        }

        _popoutWindow = CreateWindow(isPopout: true);
        _popoutWindow.Closed += (_, _) => _popoutWindow = null;

        if (_gameMonitor is not null)
        {
            _popoutWindow.UpdateGameState(_gameMonitor.Current);
        }

        if (_hudController is not null)
        {
            _popoutWindow.UpdateHudDetectionState(_hudController.Current);
        }

        if (_macroController is not null)
        {
            _popoutWindow.UpdateRunningMacros(_macroController.GetRunningMacroIds());
        }

        if (_dialogueDiagController is not null)
        {
            _popoutWindow.SetDialogueDiagToggleState(_dialogueDiagController.IsEnabled);
            _popoutWindow.UpdateDialogueDiagnostic(_dialogueDiagController.Current, _dialogueDiagController.RecentTransitions);
        }

        _popoutWindow.SetHotkeyStatus(_flyoutHotkeyStatus.Success, _flyoutHotkeyStatus.Error);
        _popoutWindow.SetRedetectHotkeyStatus(_redetectHotkeyStatus.Success, _redetectHotkeyStatus.Error);
        _popoutWindow.Show();
    }

    private void SyncSiblingWindow(bool savedFromPopout)
    {
        if (_syncingSibling)
        {
            return;
        }

        _syncingSibling = true;
        try
        {
            var target = savedFromPopout ? _flyoutWindow : _popoutWindow;
            target?.RefreshFromSharedConfig();
        }
        finally
        {
            _syncingSibling = false;
        }
    }

    private void UpdateHookGate()
    {
        if (_keyboardHook is not null)
        {
            _keyboardHook.IsEnabled = _isGameFocused && !_isFlyoutOpen;
        }

        _combatController?.SetFlyoutOpen(_isFlyoutOpen);
        _macroController?.SetFlyoutOpen(_isFlyoutOpen);
    }

    private void OnGameStateChanged(GameProcessSnapshot snapshot)
    {
        _isGameFocused = snapshot.IsForeground;
        UpdateHookGate();
        _combatController?.SetGameFocused(snapshot.IsForeground);
        _macroController?.SetGameFocused(snapshot.IsForeground);
        _hudController?.UpdateGameSnapshot(snapshot);
        _dialogueDiagController?.UpdateGameSnapshot(snapshot);
        _overlayController?.UpdateGameSnapshot(snapshot, Win32ScreenCaptureService.GetWindowDpiScale(snapshot.MainWindowHandle));
        _flyoutWindow?.UpdateGameState(snapshot);
        _popoutWindow?.UpdateGameState(snapshot);

        var tip = snapshot.Status switch
        {
            GameRunStatus.RunningFocused => $"Kerkenez Genshin — Focused ({snapshot.ProcessName})",
            GameRunStatus.RunningBackground => $"Kerkenez Genshin — Running ({snapshot.ProcessName})",
            _ => "Kerkenez Genshin — Waiting for game"
        };
        _trayHost?.UpdateTooltip(tip);
    }

    private void OnGameExited(GameProcessSnapshot _)
    {
        if (_config?.Launcher.AutoExitWhenGameCloses == true)
        {
            RequestExit();
        }
    }

    private void SetupShowEventListener()
    {
        try
        {
            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowFlyoutEventName);
            _showEventWait = ThreadPool.RegisterWaitForSingleObject(
                _showEvent,
                (_, timedOut) =>
                {
                    if (!timedOut)
                    {
                        Dispatcher.Invoke(() => _flyoutWindow?.ShowFlyout());
                    }
                },
                null,
                Timeout.Infinite,
                executeOnlyOnce: false);
        }
        catch
        {
            // Secondary instance wakeup is best-effort.
        }
        try
        {
            _steamPlayEvent = new EventWaitHandle(false, EventResetMode.AutoReset, SteamPlayEventName);
            _steamPlayEventWait = ThreadPool.RegisterWaitForSingleObject(
                _steamPlayEvent,
                (_, timedOut) =>
                {
                    if (!timedOut)
                    {
                        Dispatcher.Invoke(HandleSteamPlaySignal);
                    }
                },
                null,
                Timeout.Infinite,
                executeOnlyOnce: false);
        }
        catch
        {
            // Secondary Steam wakeup is best-effort.
        }
    }

    private void HandleSteamPlaySignal()
    {
        if (_config is not null &&
            _gameMonitor is not null &&
            !_gameMonitor.Current.IsRunning &&
            !string.IsNullOrWhiteSpace(_config.Launcher.GameExecutablePath))
        {
            var (ok, msg) = GameLauncherService.Launch(_config.Launcher);
            _flyoutWindow?.ShowLaunchFeedback(ok, msg);
            if (!ok)
            {
                _flyoutWindow?.ShowFlyout();
            }

            return;
        }

        _flyoutWindow?.ShowFlyout();
    }

    private static void TrySignalExistingInstance(string eventName)
    {
        try
        {
            using var existing = EventWaitHandle.OpenExisting(eventName);
            existing.Set();
        }
        catch
        {
            // Ignore if the existing instance is still initializing or shutting down.
        }
    }

    private void RequestExit()
    {
        if (_isShuttingDown)
        {
            return;
        }

        _isShuttingDown = true;
        Shutdown(0);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _showEventWait?.Unregister(null);
        _showEvent?.Dispose();
        _steamPlayEventWait?.Unregister(null);
        _steamPlayEvent?.Dispose();

        _gameMonitor?.Dispose();
        _overlayController?.Dispose();
        _hudController?.Dispose();
        _dialogueDiagController?.Dispose();
        _macroController?.Dispose();
        _combatController?.Dispose();
        _keyboardHook?.Dispose();
        _trayHost?.Dispose();
        _popoutWindow?.Close();
        _flyoutWindow?.Close();

        if (_instanceMutex is not null)
        {
            try
            {
                _instanceMutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Not owned by this thread/instance.
            }

            _instanceMutex.Dispose();
        }

        base.OnExit(e);
    }
}
