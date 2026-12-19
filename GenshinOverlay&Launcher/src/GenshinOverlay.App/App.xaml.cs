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

    private Mutex? _instanceMutex;
    private EventWaitHandle? _showEvent;
    private RegisteredWaitHandle? _showEventWait;

    private AppConfigStore? _configStore;
    private AppConfig? _config;
    private TrayHostService? _trayHost;
    private GameProcessMonitor? _gameMonitor;
    private CombatSessionController? _combatController;
    private FlyoutWindow? _flyoutWindow;
    private bool _isShuttingDown;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _instanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out var createdNew);
        if (!createdNew)
        {
            TrySignalExistingInstance();
            Shutdown(0);
            return;
        }

        _configStore = new AppConfigStore();
        _config = _configStore.Load();

        _trayHost = new TrayHostService();
        _trayHost.Initialize("Kerkenez Genshin — Waiting for game");

        _combatController = new CombatSessionController();
        _combatController.SyncTeamAndKeybinds(_config);
        _combatController.Start();

        _flyoutWindow = new FlyoutWindow(
            _config,
            _configStore,
            GameLauncherService.Launch,
            hotkey => _trayHost.ApplyHotkey(hotkey),
            () => _trayHost.UnregisterHotkey(),
            () => _combatController.SyncTeamAndKeybinds(_config),
            () => _combatController.GetCurrentSnapshot(),
            () => _combatController.IsHookActive,
            () => _combatController.ResetTimers(),
            RequestExit);

        _flyoutWindow.IsVisibleChanged += (_, _) => _combatController.SetFlyoutOpen(_flyoutWindow.IsVisible);

        var (hotkeyOk, hotkeyErr) = _trayHost.ApplyHotkey(_config.FlyoutHotkey);
        _flyoutWindow.SetHotkeyStatus(hotkeyOk, hotkeyErr);

        _trayHost.TrayLeftClicked += (x, y) => Dispatcher.Invoke(() => _flyoutWindow.ToggleFlyout(x, y));
        _trayHost.TrayRightClicked += (x, y) => Dispatcher.Invoke(() => _flyoutWindow.ToggleFlyout(x, y));
        _trayHost.HotkeyPressed += () => Dispatcher.Invoke(() => _flyoutWindow.ToggleFlyout());

        SetupShowEventListener();

        _gameMonitor = new GameProcessMonitor(Dispatcher);
        _gameMonitor.StateChanged += OnGameStateChanged;
        _gameMonitor.GameExited += OnGameExited;
        _gameMonitor.Start();

        // Sync initial UI state, hook gate, and tooltip.
        OnGameStateChanged(_gameMonitor.Current);

        if (_config.Launcher.AutoLaunchGameOnStartup && !_gameMonitor.Current.IsRunning)
        {
            var (ok, msg) = GameLauncherService.Launch(_config.Launcher);
            if (!ok)
            {
                _flyoutWindow.ShowLaunchFeedback(false, msg);
            }
        }
    }

    private void OnGameStateChanged(GameProcessSnapshot snapshot)
    {
        _combatController?.SetGameFocused(snapshot.IsForeground);
        _flyoutWindow?.UpdateGameState(snapshot);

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
    }

    private static void TrySignalExistingInstance()
    {
        try
        {
            using var existing = EventWaitHandle.OpenExisting(ShowFlyoutEventName);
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

        _gameMonitor?.Dispose();
        _combatController?.Dispose();
        _trayHost?.Dispose();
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
