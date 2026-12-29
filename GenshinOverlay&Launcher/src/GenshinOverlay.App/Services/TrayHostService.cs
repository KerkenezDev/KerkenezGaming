using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using GenshinOverlay.App.Native;
using GenshinOverlay.Core;
using GenshinOverlay.Core.Config;

namespace GenshinOverlay.App.Services;

internal sealed class TrayHostService : IDisposable
{
    private const uint TrayIconId = 1001;
    private const int FlyoutHotkeyId = 9001;
    private const int RedetectHudHotkeyId = 9002;

    private HwndSource? _hwndSource;
    private Win32Interop.NOTIFYICONDATAW _nid;
    private nint _hIcon;
    private uint _taskbarCreatedMessage;
    private uint _requestExitMessage;
    private bool _hotkeyRegistered;
    private bool _redetectHotkeyRegistered;
    private bool _iconAdded;
    private bool _disposed;

    public event Action<int, int>? TrayLeftClicked;
    public event Action<int, int>? TrayRightClicked;
    public event Action? HotkeyPressed;
    public event Action? RedetectHotkeyPressed;
    public event Action? ExternalExitRequested;

    public void Initialize(string initialTooltip)
    {
        var parameters = new HwndSourceParameters("KerkenezGenshinTrayHost")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0
        };

        _hwndSource = new HwndSource(parameters);
        _hwndSource.AddHook(WndProc);
        _taskbarCreatedMessage = Win32Interop.RegisterWindowMessageW("TaskbarCreated");
        _requestExitMessage = Win32Interop.RegisterWindowMessageW(AppInfo.RequestExitWindowMessageName);
        if (_requestExitMessage != 0)
        {
            Win32Interop.ChangeWindowMessageFilterEx(_hwndSource.Handle, _requestExitMessage, Win32Interop.MSGFLT_ALLOW, nint.Zero);
        }

        _hIcon = LoadEmbeddedTrayIcon(32);

        _nid = new Win32Interop.NOTIFYICONDATAW
        {
            cbSize = (uint)Marshal.SizeOf<Win32Interop.NOTIFYICONDATAW>(),
            hWnd = _hwndSource.Handle,
            uID = TrayIconId,
            uFlags = Win32Interop.NIF_MESSAGE | Win32Interop.NIF_ICON | Win32Interop.NIF_TIP,
            uCallbackMessage = Win32Interop.WM_TRAYICON,
            hIcon = _hIcon,
            szTip = ClampTooltip(initialTooltip)
        };

        _iconAdded = Win32Interop.Shell_NotifyIconW(Win32Interop.NIM_ADD, ref _nid);
    }

    public void UpdateTooltip(string tooltip)
    {
        if (_disposed || !_iconAdded || _hwndSource is null)
        {
            return;
        }

        _nid.uFlags = Win32Interop.NIF_TIP;
        _nid.szTip = ClampTooltip(tooltip);
        Win32Interop.Shell_NotifyIconW(Win32Interop.NIM_MODIFY, ref _nid);
    }

    public (bool Success, string? Error) ApplyHotkey(HotkeyConfig config)
    {
        UnregisterHotkey();

        if (_disposed || _hwndSource is null || !config.Enabled)
        {
            return (true, null);
        }

        if (!config.IsValid)
        {
            return (false, "Select a non-modifier key for the shortcut.");
        }

        var ok = Win32Interop.RegisterHotKey(
            _hwndSource.Handle,
            FlyoutHotkeyId,
            (uint)config.Modifiers | Win32Interop.MOD_NOREPEAT,
            (uint)config.VirtualKey);

        if (!ok)
        {
            var err = Marshal.GetLastWin32Error();
            return (false, err == 1409
                ? "Shortcut is already in use by another app."
                : $"Could not register shortcut (Win32 error {err}).");
        }

        _hotkeyRegistered = true;
        return (true, null);
    }

    public void UnregisterHotkey()
    {
        if (_hotkeyRegistered && _hwndSource is not null)
        {
            Win32Interop.UnregisterHotKey(_hwndSource.Handle, FlyoutHotkeyId);
            _hotkeyRegistered = false;
        }
    }

    public (bool Success, string? Error) ApplyRedetectHotkey(HotkeyConfig config)
    {
        UnregisterRedetectHotkey();

        if (_disposed || _hwndSource is null || !config.Enabled)
        {
            return (true, null);
        }

        if (!config.IsValid)
        {
            return (false, "Select a non-modifier key for the shortcut.");
        }

        var ok = Win32Interop.RegisterHotKey(
            _hwndSource.Handle,
            RedetectHudHotkeyId,
            (uint)config.Modifiers | Win32Interop.MOD_NOREPEAT,
            (uint)config.VirtualKey);

        if (!ok)
        {
            var err = Marshal.GetLastWin32Error();
            return (false, err == 1409
                ? "Shortcut is already in use by another app."
                : $"Could not register shortcut (Win32 error {err}).");
        }

        _redetectHotkeyRegistered = true;
        return (true, null);
    }

    public void UnregisterRedetectHotkey()
    {
        if (_redetectHotkeyRegistered && _hwndSource is not null)
        {
            Win32Interop.UnregisterHotKey(_hwndSource.Handle, RedetectHudHotkeyId);
            _redetectHotkeyRegistered = false;
        }
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == Win32Interop.WM_HOTKEY)
        {
            var id = wParam.ToInt32();
            if (id == FlyoutHotkeyId)
            {
                HotkeyPressed?.Invoke();
                handled = true;
                return nint.Zero;
            }

            if (id == RedetectHudHotkeyId)
            {
                RedetectHotkeyPressed?.Invoke();
                handled = true;
                return nint.Zero;
            }
        }

        if (msg == Win32Interop.WM_TRAYICON)
        {
            var eventId = (int)(lParam.ToInt64() & 0xFFFF);
            if (eventId == Win32Interop.WM_LBUTTONUP)
            {
                var (x, y) = GetCursorPosition();
                TrayLeftClicked?.Invoke(x, y);
                handled = true;
            }
            else if (eventId is Win32Interop.WM_RBUTTONUP or Win32Interop.WM_CONTEXTMENU)
            {
                var (x, y) = GetCursorPosition();
                TrayRightClicked?.Invoke(x, y);
                handled = true;
            }

            return nint.Zero;
        }

        if (_taskbarCreatedMessage != 0 && (uint)msg == _taskbarCreatedMessage)
        {
            _nid.uFlags = Win32Interop.NIF_MESSAGE | Win32Interop.NIF_ICON | Win32Interop.NIF_TIP;
            _iconAdded = Win32Interop.Shell_NotifyIconW(Win32Interop.NIM_ADD, ref _nid);
            handled = true;
            return nint.Zero;
        }

        if (_requestExitMessage != 0 && (uint)msg == _requestExitMessage)
        {
            ExternalExitRequested?.Invoke();
            handled = true;
            return nint.Zero;
        }

        return nint.Zero;
    }

    private static (int X, int Y) GetCursorPosition() =>
        Win32Interop.GetCursorPos(out var pt) ? (pt.X, pt.Y) : (0, 0);

    private static string ClampTooltip(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "Kerkenez Genshin";
        }

        return text.Length > 120 ? text[..117] + "..." : text;
    }

    private static nint LoadEmbeddedTrayIcon(int desiredSize)
    {
        try
        {
            var uri = new Uri("pack://application:,,,/Assets/app.ico", UriKind.Absolute);
            var streamInfo = Application.GetResourceStream(uri);
            if (streamInfo is null)
            {
                return nint.Zero;
            }

            using var stream = streamInfo.Stream;
            using var reader = new BinaryReader(stream);
            _ = reader.ReadUInt16(); // reserved
            var type = reader.ReadUInt16();
            var count = reader.ReadUInt16();
            if (type != 1 || count == 0)
            {
                return nint.Zero;
            }

            var bestOffset = 0u;
            var bestSize = 0u;
            var bestDiff = int.MaxValue;

            for (var i = 0; i < count; i++)
            {
                var rawW = reader.ReadByte();
                _ = reader.ReadByte(); // height
                _ = reader.ReadByte(); // colors
                _ = reader.ReadByte(); // reserved
                _ = reader.ReadUInt16(); // planes
                _ = reader.ReadUInt16(); // bpp
                var bytesInRes = reader.ReadUInt32();
                var imageOffset = reader.ReadUInt32();

                var width = rawW == 0 ? 256 : rawW;
                var diff = Math.Abs(width - desiredSize);
                if (diff < bestDiff)
                {
                    bestDiff = diff;
                    bestOffset = imageOffset;
                    bestSize = bytesInRes;
                }
            }

            if (bestSize == 0)
            {
                return nint.Zero;
            }

            stream.Position = bestOffset;
            var bytes = reader.ReadBytes((int)bestSize);
            return Win32Interop.CreateIconFromResourceEx(
                bytes,
                (uint)bytes.Length,
                fIcon: true,
                dwVer: 0x00030000,
                desiredSize,
                desiredSize,
                flags: 0);
        }
        catch
        {
            return nint.Zero;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        UnregisterHotkey();
        UnregisterRedetectHotkey();

        if (_iconAdded && _hwndSource is not null)
        {
            Win32Interop.Shell_NotifyIconW(Win32Interop.NIM_DELETE, ref _nid);
            _iconAdded = false;
        }

        if (_hIcon != nint.Zero)
        {
            Win32Interop.DestroyIcon(_hIcon);
            _hIcon = nint.Zero;
        }

        if (_hwndSource is not null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource.Dispose();
            _hwndSource = null;
        }
    }
}
