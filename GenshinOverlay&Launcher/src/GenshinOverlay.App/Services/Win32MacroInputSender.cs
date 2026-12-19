using System.Runtime.InteropServices;
using GenshinOverlay.App.Native;
using GenshinOverlay.Core.Macros;

namespace GenshinOverlay.App.Services;

internal sealed class Win32MacroInputSender : IMacroInputSender
{
    private static readonly int InputStructSize = Marshal.SizeOf<Win32Interop.INPUT>();

    public void SendKeyDown(int virtualKey) => SendKey(virtualKey, keyUp: false);

    public void SendKeyUp(int virtualKey) => SendKey(virtualKey, keyUp: true);

    private static void SendKey(int virtualKey, bool keyUp)
    {
        var vk = unchecked((ushort)virtualKey);
        var scan = unchecked((ushort)Win32Interop.MapVirtualKeyW(vk, Win32Interop.MAPVK_VK_TO_VSC));

        var flags = keyUp ? Win32Interop.KEYEVENTF_KEYUP : 0u;
        if (IsExtendedKey(virtualKey))
        {
            flags |= Win32Interop.KEYEVENTF_EXTENDEDKEY;
        }

        var inputs = new Win32Interop.INPUT[1];
        inputs[0] = new Win32Interop.INPUT
        {
            type = Win32Interop.INPUT_KEYBOARD,
            u = new Win32Interop.INPUTUNION
            {
                ki = new Win32Interop.KEYBDINPUT
                {
                    wVk = vk,
                    wScan = scan,
                    dwFlags = flags,
                    time = 0,
                    dwExtraInfo = GlobalKeyboardHookService.MacroSyntheticTag
                }
            }
        };

        _ = Win32Interop.SendInput(1, inputs, InputStructSize);
    }

    private static bool IsExtendedKey(int vk) => vk is
        0x21 or 0x22 or 0x23 or 0x24 or // PageUp, PageDown, End, Home
        0x25 or 0x26 or 0x27 or 0x28 or // Arrows
        0x2D or 0x2E or                 // Insert, Delete
        0x6F or                         // Numpad Divide
        0x90 or                         // NumLock
        0xA3 or 0xA5;                   // Right Ctrl, Right Alt
}
