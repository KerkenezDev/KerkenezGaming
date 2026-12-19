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

        Assert.Equal(1, config.SchemaVersion);
        Assert.True(config.Launcher.UsePopupWindow);
        Assert.False(config.Launcher.AutoExitWhenGameCloses);
        Assert.False(config.Launcher.AutoLaunchGameOnStartup);
        Assert.True(config.FlyoutHotkey.Enabled);
        Assert.Equal("Team", config.LastSelectedTab);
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
