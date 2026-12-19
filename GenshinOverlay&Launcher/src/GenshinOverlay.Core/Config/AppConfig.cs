using GenshinOverlay.Core.Vision;

namespace GenshinOverlay.Core.Config;

public sealed class AppConfig
{
    public int SchemaVersion { get; set; } = 5;
    public LauncherSettings Launcher { get; set; } = new();
    public HotkeyConfig FlyoutHotkey { get; set; } = HotkeyConfig.DefaultFlyout;
    public HotkeyConfig RedetectHudHotkey { get; set; } = new()
    {
        Enabled = true,
        Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Alt,
        VirtualKey = 0x52 // 'R'
    };
    public CombatKeybindSettings CombatKeybinds { get; set; } = new();
    public OverlaySettings Overlay { get; set; } = new();
    public MacroSettings Macros { get; set; } = new();
    public List<CharacterProfile> Characters { get; set; } = [];
    public List<TeamTemplate> Teams { get; set; } = [];
    public string? ActiveTeamId { get; set; }
    public Dictionary<string, CachedHudCalibration> HudCalibrationCache { get; set; } = [];
    public string LastSelectedTab { get; set; } = "Team";
}
