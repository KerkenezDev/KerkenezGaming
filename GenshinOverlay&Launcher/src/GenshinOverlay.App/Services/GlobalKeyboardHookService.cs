using System.Runtime.InteropServices;
using GenshinOverlay.App.Native;

namespace GenshinOverlay.App.Services;

/// <summary>
/// Strictly passive WH_KEYBOARD_LL observer. Immediately chains to CallNextHookEx
/// when disabled (Genshin unfocused or flyout open) for negligible overhead.
/// </summary>
internal sealed class GlobalKeyboardHookService : IDisposable
{
    private readonly Win32Interop.LowLevelKeyboardProc _proc;
    private nint _hookId;
    private volatile bool _isEnabled;
    private bool _disposed;

    public bool IsEnabled
    {
        get => _isEnabled;
        set => _isEnabled = value;
    }

    public bool IsInstalled => _hookId != nint.Zero;

    public event Action<bool, int, bool>? KeyEvent;

    public GlobalKeyboardHookService()
    {
        _proc = HookCallback;
    }

    public bool Start()
    {
        if (_disposed || _hookId != nint.Zero)
        {
            return _hookId != nint.Zero;
        }

        var moduleHandle = Win32Interop.GetModuleHandleW(null);
        _hookId = Win32Interop.SetWindowsHookExW(
            Win32Interop.WH_KEYBOARD_LL,
            _proc,
            moduleHandle,
            dwThreadId: 0);

        return _hookId != nint.Zero;
    }

    private nint HookCallback(int nCode, nint wParam, nint lParam)
    {
        if (nCode < 0 || !_isEnabled)
        {
            return Win32Interop.CallNextHookEx(_hookId, nCode, wParam, lParam);
        }

        var msg = wParam.ToInt32();
        var isKeyDown = msg is Win32Interop.WM_KEYDOWN or Win32Interop.WM_SYSKEYDOWN;
        var isKeyUp = msg is Win32Interop.WM_KEYUP or Win32Interop.WM_SYSKEYUP;

        if (isKeyDown || isKeyUp)
        {
            var info = Marshal.PtrToStructure<Win32Interop.KBDLLHOOKSTRUCT>(lParam);
            var altDown = (info.flags & Win32Interop.LLKHF_ALTDOWN) != 0
                          || (Win32Interop.GetAsyncKeyState(Win32Interop.VK_MENU) & 0x8000) != 0;

            KeyEvent?.Invoke(isKeyDown, unchecked((int)info.vkCode), altDown);
        }

        return Win32Interop.CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _isEnabled = false;

        if (_hookId != nint.Zero)
        {
            Win32Interop.UnhookWindowsHookEx(_hookId);
            _hookId = nint.Zero;
        }
    }
}
