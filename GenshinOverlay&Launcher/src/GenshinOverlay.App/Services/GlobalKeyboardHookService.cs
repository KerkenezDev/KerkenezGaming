using System.Runtime.InteropServices;
using GenshinOverlay.App.Native;
using GenshinOverlay.Core.Config;

namespace GenshinOverlay.App.Services;

/// <summary>
/// Single shared passive WH_KEYBOARD_LL observer for both combat timers and
/// macro triggers. Immediately chains to CallNextHookEx when disabled
/// (Genshin unfocused or flyout open) for negligible overhead.
/// </summary>
internal sealed class GlobalKeyboardHookService : IDisposable
{
    // Tag placed in dwExtraInfo by Win32MacroInputSender so synthetic keys never self-trigger.
    public const nuint MacroSyntheticTag = 0x4B474D43; // "KGMC"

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

    /// <summary>Non-synthetic key events for combat timer tracking (isKeyDown, vkCode, altDown).</summary>
    public event Action<bool, int, bool>? KeyEvent;

    /// <summary>Key events including modifier bitmask and synthetic flag (isKeyDown, vkCode, modifiers, isSynthetic).</summary>
    public event Action<bool, int, HotkeyModifiers, bool>? RawKeyEvent;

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
            var isSynthetic = info.dwExtraInfo == MacroSyntheticTag;
            var vk = unchecked((int)info.vkCode);

            var mods = HotkeyModifiers.None;
            if ((Win32Interop.GetAsyncKeyState(Win32Interop.VK_CONTROL) & 0x8000) != 0) mods |= HotkeyModifiers.Control;
            if ((info.flags & Win32Interop.LLKHF_ALTDOWN) != 0 ||
                (Win32Interop.GetAsyncKeyState(Win32Interop.VK_MENU) & 0x8000) != 0)
            {
                mods |= HotkeyModifiers.Alt;
            }
            if ((Win32Interop.GetAsyncKeyState(Win32Interop.VK_SHIFT) & 0x8000) != 0) mods |= HotkeyModifiers.Shift;
            if ((Win32Interop.GetAsyncKeyState(Win32Interop.VK_LWIN) & 0x8000) != 0 ||
                (Win32Interop.GetAsyncKeyState(Win32Interop.VK_RWIN) & 0x8000) != 0)
            {
                mods |= HotkeyModifiers.Win;
            }

            RawKeyEvent?.Invoke(isKeyDown, vk, mods, isSynthetic);

            if (!isSynthetic)
            {
                KeyEvent?.Invoke(isKeyDown, vk, mods.HasFlag(HotkeyModifiers.Alt));
            }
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
