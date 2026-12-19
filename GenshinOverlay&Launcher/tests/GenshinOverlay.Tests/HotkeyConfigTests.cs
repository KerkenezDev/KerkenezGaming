using GenshinOverlay.Core.Config;

namespace GenshinOverlay.Tests;

public class HotkeyConfigTests
{
    [Fact]
    public void FormatDisplayString_FormatsDefaultAndFunctionKeys()
    {
        var def = HotkeyConfig.DefaultFlyout;
        Assert.True(def.IsValid);
        Assert.Equal("Ctrl + Alt + G", def.FormatDisplayString());

        var f9 = new HotkeyConfig
        {
            Modifiers = HotkeyModifiers.Alt | HotkeyModifiers.Shift,
            VirtualKey = 0x78
        };
        Assert.True(f9.IsValid);
        Assert.Equal("Alt + Shift + F9", f9.FormatDisplayString());

        var space = new HotkeyConfig
        {
            Modifiers = HotkeyModifiers.Control,
            VirtualKey = 0x20
        };
        Assert.Equal("Ctrl + Space", space.FormatDisplayString());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0x10)] // Shift
    [InlineData(0x11)] // Control
    [InlineData(0x12)] // Alt
    [InlineData(0x5B)] // Left Win
    [InlineData(0xA2)] // Left Control
    public void IsValid_RejectsZeroAndModifierOnlyKeys(int vk)
    {
        var hk = new HotkeyConfig { VirtualKey = vk };
        Assert.False(hk.IsValid);
    }
}
