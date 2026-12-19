namespace GenshinOverlay.Core.Config;

public sealed class AppConfig
{
    public int SchemaVersion { get; set; } = 2;
    public LauncherSettings Launcher { get; set; } = new();
    public HotkeyConfig FlyoutHotkey { get; set; } = HotkeyConfig.DefaultFlyout;
    public CombatKeybindSettings CombatKeybinds { get; set; } = new();
    public List<CharacterProfile> Characters { get; set; } = [];
    public List<TeamTemplate> Teams { get; set; } = [];
    public string? ActiveTeamId { get; set; }
    public string LastSelectedTab { get; set; } = "Team";
}
