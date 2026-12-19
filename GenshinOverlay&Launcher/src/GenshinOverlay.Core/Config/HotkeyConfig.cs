namespace GenshinOverlay.Core.Config;

[Flags]
public enum HotkeyModifiers : uint
{
    None = 0,
    Alt = 0x0001,
    Control = 0x0002,
    Shift = 0x0004,
    Win = 0x0008
}

public sealed class HotkeyConfig
{
    public bool Enabled { get; set; } = true;
    public HotkeyModifiers Modifiers { get; set; } = HotkeyModifiers.Control | HotkeyModifiers.Alt;
    public int VirtualKey { get; set; } = 0x47; // 'G'

    public static HotkeyConfig DefaultFlyout => new()
    {
        Enabled = true,
        Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Alt,
        VirtualKey = 0x47
    };

    public bool IsValid => VirtualKey > 0 && !IsModifierVirtualKey(VirtualKey);

    public HotkeyConfig Clone() => new()
    {
        Enabled = Enabled,
        Modifiers = Modifiers,
        VirtualKey = VirtualKey
    };

    public string FormatDisplayString()
    {
        if (VirtualKey <= 0)
        {
            return "Unassigned";
        }

        var parts = new List<string>(5);
        if (Modifiers.HasFlag(HotkeyModifiers.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(HotkeyModifiers.Win)) parts.Add("Win");
        parts.Add(FormatVirtualKeyName(VirtualKey));

        return string.Join(" + ", parts);
    }

    public static bool IsModifierVirtualKey(int vk) => vk is
        0x10 or 0x11 or 0x12 or        // VK_SHIFT, VK_CONTROL, VK_MENU
        0x5B or 0x5C or                // VK_LWIN, VK_RWIN
        0xA0 or 0xA1 or                // VK_LSHIFT, VK_RSHIFT
        0xA2 or 0xA3 or                // VK_LCONTROL, VK_RCONTROL
        0xA4 or 0xA5;                  // VK_LMENU, VK_RMENU

    public static string FormatVirtualKeyName(int vk) => vk switch
    {
        >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),
        >= 0x70 and <= 0x87 => $"F{vk - 0x6F}",
        >= 0x60 and <= 0x69 => $"Num{vk - 0x60}",
        0x08 => "Backspace",
        0x09 => "Tab",
        0x0D => "Enter",
        0x1B => "Esc",
        0x20 => "Space",
        0x21 => "PageUp",
        0x22 => "PageDown",
        0x23 => "End",
        0x24 => "Home",
        0x25 => "Left",
        0x26 => "Up",
        0x27 => "Right",
        0x28 => "Down",
        0x2D => "Insert",
        0x2E => "Delete",
        0x6A => "Num*",
        0x6B => "Num+",
        0x6D => "Num-",
        0x6E => "Num.",
        0x6F => "Num/",
        0xBA => ";",
        0xBB => "=",
        0xBC => ",",
        0xBD => "-",
        0xBE => ".",
        0xBF => "/",
        0xC0 => "`",
        0xDB => "[",
        0xDC => "\\",
        0xDD => "]",
        0xDE => "'",
        _ => $"VK_0x{vk:X2}"
    };
}
