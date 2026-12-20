using GenshinOverlay.Core.Config;

namespace GenshinOverlay.Tests;

public class AppConfigStoreTests : IDisposable
{
    private readonly string _tempDir;

    public AppConfigStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "GenshinOverlayTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void Load_WhenFileMissing_ReturnsDefaults()
    {
        var store = new AppConfigStore(Path.Combine(_tempDir, "missing.json"));
        var config = store.Load();

        Assert.Equal(5, config.SchemaVersion);
        Assert.False(config.Macros.EngineEnabled);
        Assert.Empty(config.Macros.Macros);
        Assert.True(config.Launcher.UsePopupWindow);
        Assert.False(config.Launcher.AutoExitWhenGameCloses);
        Assert.False(config.Launcher.AutoLaunchGameOnStartup);
        Assert.True(config.FlyoutHotkey.Enabled);
        Assert.True(config.CombatKeybinds.EnableAltSlotInstantBurst);
        Assert.Empty(config.Characters);
        Assert.Empty(config.Teams);
        Assert.Null(config.ActiveTeamId);
        Assert.Equal("Team", config.LastSelectedTab);
    }

    [Fact]
    public void SaveAndLoad_RoundTripsCharactersTeamsActiveTeamAndKeybinds()
    {
        var path = Path.Combine(_tempDir, "roster", "config.json");
        var store = new AppConfigStore(path);

        var config = new AppConfig();
        var roster = new RosterManager(config);
        var neuv = roster.SaveCharacter(RosterManager.CreateSampleNeuvillette());
        var kazuha = roster.SaveCharacter(new CharacterProfile
        {
            Name = "Kazuha",
            TapSkillCooldownSeconds = 6,
            HasSkillDuration = true,
            SkillDurationSeconds = 8,
            HasHoldSkill = true,
            HoldSkillCooldownSeconds = 9,
            HoldSkillDurationSeconds = 12,
            HoldThresholdSeconds = 0.4,
            SkillMaxCharges = 1,
            BurstCooldownSeconds = 15,
            HasBurstDuration = true,
            BurstDurationSeconds = 8,
            WhiteBoxDisplay = new WhiteBoxDisplayPreference
            {
                Mode = WhiteBoxDisplayMode.SkillEOnly
            }
        });

        config.Overlay.DurationInactiveColorHex = "#FFD54F";

        var team1 = roster.CreateTeam("Team A", [neuv.Id, kazuha.Id, null, null]);
        var team2 = roster.CreateTeam("Team B", [kazuha.Id, null, null, null]);
        roster.SetActiveTeam(team2.Id);

        config.Macros.EngineEnabled = true;
        config.Macros.IndicatorSizeDip = 18;
        var sampleMacro = MacroSettings.CreateSampleAutoInteract();
        sampleMacro.IndicatorCorner = MacroIndicatorCorner.TopRight;
        sampleMacro.IndicatorColorHex = "#38BDF8";
        config.Macros.Macros.Add(sampleMacro);

        config.CombatKeybinds.SkillEKey = 0x52; // R
        config.CombatKeybinds.EnableAltSlotInstantBurst = false;

        store.Save(config);

        var loaded = store.Load();
        Assert.Equal(2, loaded.Characters.Count);
        Assert.Equal("Sacrificial Jade", loaded.Characters[0].ItemTimer.Name);
        Assert.True(loaded.Characters[1].HasHoldSkill);
        Assert.Equal(9, loaded.Characters[1].HoldSkillCooldownSeconds);
        Assert.True(loaded.Characters[1].HasSkillDuration);
        Assert.Equal(8, loaded.Characters[1].SkillDurationSeconds);
        Assert.Equal(12, loaded.Characters[1].HoldSkillDurationSeconds);
        Assert.True(loaded.Characters[1].HasBurstDuration);
        Assert.Equal(8, loaded.Characters[1].BurstDurationSeconds);
        Assert.Equal("#FFD54F", loaded.Overlay.DurationInactiveColorHex);
        Assert.Equal(WhiteBoxDisplayMode.SkillEOnly, loaded.Characters[1].WhiteBoxDisplay.Mode);
        Assert.Equal(team2.Id, loaded.ActiveTeamId);
        Assert.Equal(team1.Id, loaded.Teams[0].Id);
        Assert.Equal(0x52, loaded.CombatKeybinds.SkillEKey);
        Assert.False(loaded.CombatKeybinds.EnableAltSlotInstantBurst);
        Assert.Equal(18, loaded.Macros.IndicatorSizeDip);
        Assert.Single(loaded.Macros.Macros);
        Assert.Equal(MacroIndicatorCorner.TopRight, loaded.Macros.Macros[0].IndicatorCorner);
        Assert.Equal("#38BDF8", loaded.Macros.Macros[0].IndicatorColorHex);
    }

    [Fact]
    public void Load_SanitizesDanglingSlotReferencesAndInvalidActiveTeam()
    {
        var path = Path.Combine(_tempDir, "sanitize.json");
        File.WriteAllText(path, """
        {
          "schemaVersion": 2,
          "characters": [
            { "id": "c1", "name": "Neuvillette", "tapSkillCooldownSeconds": 12, "skillMaxCharges": 1, "burstCooldownSeconds": 18 }
          ],
          "teams": [
            { "id": "t1", "name": "Main", "slotCharacterIds": ["c1", "deleted-id", "", null] }
          ],
          "activeTeamId": "nonexistent-team"
        }
        """);

        var store = new AppConfigStore(path);
        var loaded = store.Load();

        Assert.Equal("t1", loaded.ActiveTeamId);
        Assert.Equal("c1", loaded.Teams[0].SlotCharacterIds[0]);
        Assert.Null(loaded.Teams[0].SlotCharacterIds[1]);
        Assert.Null(loaded.Teams[0].SlotCharacterIds[2]);
        Assert.Null(loaded.Teams[0].SlotCharacterIds[3]);
    }

    [Fact]
    public void SaveAndLoad_RoundTripsAllSettings()
    {
        var path = Path.Combine(_tempDir, "nested", "config.json");
        var store = new AppConfigStore(path);

        var original = new AppConfig
        {
            SchemaVersion = 1,
            LastSelectedTab = "Settings",
            Launcher = new LauncherSettings
            {
                GameExecutablePath = @"C:\Games\GenshinImpact.exe",
                UsePopupWindow = false,
                ExtraLaunchArguments = "-screen-width 1920 -screen-height 1080",
                AutoLaunchGameOnStartup = true,
                AutoExitWhenGameCloses = true
            },
            FlyoutHotkey = new HotkeyConfig
            {
                Enabled = true,
                Modifiers = HotkeyModifiers.Alt | HotkeyModifiers.Shift,
                VirtualKey = 0x78 // F9
            }
        };

        store.Save(original);
        Assert.True(File.Exists(path));
        Assert.False(File.Exists(path + ".tmp"));

        var loaded = store.Load();
        Assert.Equal("Settings", loaded.LastSelectedTab);
        Assert.Equal(@"C:\Games\GenshinImpact.exe", loaded.Launcher.GameExecutablePath);
        Assert.False(loaded.Launcher.UsePopupWindow);
        Assert.Equal("-screen-width 1920 -screen-height 1080", loaded.Launcher.ExtraLaunchArguments);
        Assert.True(loaded.Launcher.AutoLaunchGameOnStartup);
        Assert.True(loaded.Launcher.AutoExitWhenGameCloses);
        Assert.Equal(HotkeyModifiers.Alt | HotkeyModifiers.Shift, loaded.FlyoutHotkey.Modifiers);
        Assert.Equal(0x78, loaded.FlyoutHotkey.VirtualKey);
    }

    [Fact]
    public void Load_WhenJsonCorrupt_BacksUpFileAndReturnsDefaults()
    {
        var path = Path.Combine(_tempDir, "config.json");
        File.WriteAllText(path, "{ broken json !!!");

        var store = new AppConfigStore(path);
        var loaded = store.Load();

        Assert.NotNull(loaded.Launcher);
        Assert.NotNull(loaded.FlyoutHotkey);
        Assert.True(loaded.Launcher.UsePopupWindow);
        Assert.True(File.Exists(path + ".corrupt.bak"));
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Ignore temp cleanup races.
        }
    }
}
