namespace GenshinOverlay.Core.Config;

public sealed class AppConfig
{
    public int SchemaVersion { get; set; } = 1;
    public LauncherSettings Launcher { get; set; } = new();
    public HotkeyConfig FlyoutHotkey { get; set; } = HotkeyConfig.DefaultFlyout;
    public string LastSelectedTab { get; set; } = "Team";
}
