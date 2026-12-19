using System.Diagnostics;
using System.Windows.Threading;
using GenshinOverlay.App.Native;
using GenshinOverlay.Core;
using GenshinOverlay.Core.Models;
using GenshinOverlay.Core.Monitoring;

namespace GenshinOverlay.App.Services;

internal sealed class GameProcessMonitor : IDisposable
{
    private readonly GameLifecycleTracker _tracker = new();
    private readonly DispatcherTimer _pollTimer;
    private readonly Win32Interop.WinEventDelegate _winEventDelegate;
    private nint _winEventHook;
    private bool _disposed;

    public GameProcessSnapshot Current => _tracker.Current;

    public event Action<GameProcessSnapshot>? GameStarted
    {
        add => _tracker.GameStarted += value;
        remove => _tracker.GameStarted -= value;
    }

    public event Action<GameProcessSnapshot>? GameExited
    {
        add => _tracker.GameExited += value;
        remove => _tracker.GameExited -= value;
    }

    public event Action<bool, GameProcessSnapshot>? FocusChanged
    {
        add => _tracker.FocusChanged += value;
        remove => _tracker.FocusChanged -= value;
    }

    public event Action<GameProcessSnapshot>? StateChanged
    {
        add => _tracker.StateChanged += value;
        remove => _tracker.StateChanged -= value;
    }

    public GameProcessMonitor(Dispatcher dispatcher)
    {
        _winEventDelegate = OnForegroundWindowChanged;
        _pollTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(1500)
        };
        _pollTimer.Tick += (_, _) => ScanNow();
    }

    public void Start()
    {
        if (_disposed)
        {
            return;
        }

        // Immediate scan detects Genshin if it is already running on startup.
        ScanNow();

        if (_winEventHook == nint.Zero)
        {
            _winEventHook = Win32Interop.SetWinEventHook(
                Win32Interop.EVENT_SYSTEM_FOREGROUND,
                Win32Interop.EVENT_SYSTEM_FOREGROUND,
                nint.Zero,
                _winEventDelegate,
                0,
                0,
                Win32Interop.WINEVENT_OUTOFCONTEXT);
        }

        _pollTimer.Start();
    }

    public void ScanNow()
    {
        if (_disposed)
        {
            return;
        }

        var snapshot = ProbeGameProcess();
        _tracker.Update(snapshot);
    }

    private void OnForegroundWindowChanged(
        nint hWinEventHook,
        uint eventType,
        nint hwnd,
        int idObject,
        int idChild,
        uint idEventThread,
        uint dwmsEventTime)
    {
        if (_disposed || eventType != Win32Interop.EVENT_SYSTEM_FOREGROUND)
        {
            return;
        }

        // Re-scan quickly so focus gain/loss feels instant.
        ScanNow();
    }

    private static GameProcessSnapshot ProbeGameProcess()
    {
        var foregroundHwnd = Win32Interop.GetForegroundWindow();
        uint foregroundPid = 0;
        if (foregroundHwnd != nint.Zero)
        {
            _ = Win32Interop.GetWindowThreadProcessId(foregroundHwnd, out foregroundPid);
        }

        foreach (var procName in AppInfo.SupportedGameProcessNames)
        {
            Process[] matches;
            try
            {
                matches = Process.GetProcessesByName(procName);
            }
            catch
            {
                continue;
            }

            try
            {
                if (matches.Length == 0)
                {
                    continue;
                }

                // Prefer the process that owns the foreground window or has a visible main window.
                var chosen = matches[0];
                foreach (var candidate in matches)
                {
                    if ((uint)candidate.Id == foregroundPid)
                    {
                        chosen = candidate;
                        break;
                    }

                    if (candidate.MainWindowHandle != nint.Zero && chosen.MainWindowHandle == nint.Zero)
                    {
                        chosen = candidate;
                    }
                }

                var pid = chosen.Id;
                var name = chosen.ProcessName;
                var hwnd = chosen.MainWindowHandle;
                var isForeground = foregroundHwnd != nint.Zero && (uint)pid == foregroundPid;
                if (isForeground && hwnd == nint.Zero)
                {
                    hwnd = foregroundHwnd;
                }

                var clientRect = ReadClientRectScreen(hwnd);
                return new GameProcessSnapshot(
                    IsRunning: true,
                    IsForeground: isForeground,
                    ProcessId: pid,
                    ProcessName: name,
                    MainWindowHandle: hwnd,
                    ClientRect: clientRect);
            }
            finally
            {
                foreach (var p in matches)
                {
                    p.Dispose();
                }
            }
        }

        return GameProcessSnapshot.NotRunning;
    }

    private static ScreenRect ReadClientRectScreen(nint hwnd)
    {
        if (hwnd == nint.Zero || !Win32Interop.IsWindowVisible(hwnd) || Win32Interop.IsIconic(hwnd))
        {
            return default;
        }

        if (!Win32Interop.GetClientRect(hwnd, out var rect))
        {
            return default;
        }

        var origin = new Win32Interop.POINT { X = 0, Y = 0 };
        if (!Win32Interop.ClientToScreen(hwnd, ref origin))
        {
            return default;
        }

        var width = rect.Right - rect.Left;
        var height = rect.Bottom - rect.Top;
        return width > 0 && height > 0
            ? new ScreenRect(origin.X, origin.Y, width, height)
            : default;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _pollTimer.Stop();

        if (_winEventHook != nint.Zero)
        {
            Win32Interop.UnhookWinEvent(_winEventHook);
            _winEventHook = nint.Zero;
        }
    }
}
