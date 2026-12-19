using GenshinOverlay.Core.Config;
using GenshinOverlay.Core.Launcher;

namespace GenshinOverlay.Tests;

public class GameLaunchCommandBuilderTests
{
    [Fact]
    public void Build_WithEmptyPath_ReturnsValidationError()
    {
        var result = GameLaunchCommandBuilder.Build(new LauncherSettings());
        Assert.False(result.IsValid);
        Assert.Null(result.Plan);
        Assert.NotNull(result.ErrorMessage);
    }

    [Fact]
    public void Build_WhenFileDoesNotExist_ReturnsValidationError()
    {
        var settings = new LauncherSettings { GameExecutablePath = @"C:\Missing\GenshinImpact.exe" };
        var result = GameLaunchCommandBuilder.Build(settings, _ => false);

        Assert.False(result.IsValid);
        Assert.Contains("not found", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Build_WithPopupWindowEnabled_AddsFlagAndWorkingDir()
    {
        var settings = new LauncherSettings
        {
            GameExecutablePath = @"C:\Games\Genshin\GenshinImpact.exe",
            UsePopupWindow = true,
            ExtraLaunchArguments = "-screen-fullscreen 0"
        };

        var result = GameLaunchCommandBuilder.Build(settings, _ => true);

        Assert.True(result.IsValid);
        Assert.NotNull(result.Plan);
        Assert.Equal("-popupwindow -screen-fullscreen 0", result.Plan.Arguments);
        Assert.Equal(@"C:\Games\Genshin", result.Plan.WorkingDirectory);
    }

    [Fact]
    public void Build_WhenExtraArgsAlreadyContainPopupWindow_DoesNotDuplicate()
    {
        var settings = new LauncherSettings
        {
            GameExecutablePath = @"C:\Games\Genshin\GenshinImpact.exe",
            UsePopupWindow = true,
            ExtraLaunchArguments = "-POPUPWINDOW -screen-width 1920"
        };

        var result = GameLaunchCommandBuilder.Build(settings, _ => true);

        Assert.True(result.IsValid);
        Assert.Equal("-POPUPWINDOW -screen-width 1920", result.Plan!.Arguments);
    }

    [Fact]
    public void Build_WithPopupWindowDisabled_OmitsFlag()
    {
        var settings = new LauncherSettings
        {
            GameExecutablePath = @"C:\Games\Genshin\GenshinImpact.exe",
            UsePopupWindow = false,
            ExtraLaunchArguments = string.Empty
        };

        var result = GameLaunchCommandBuilder.Build(settings, _ => true);

        Assert.True(result.IsValid);
        Assert.Equal(string.Empty, result.Plan!.Arguments);
    }

    [Fact]
    public void FindCommonGameExecutable_ReturnsFirstExistingCandidate()
    {
        var expected = @"D:\HoYoPlay\games\Genshin Impact game\GenshinImpact.exe";
        var found = GameLaunchCommandBuilder.FindCommonGameExecutable(p => p == expected);

        Assert.Equal(expected, found);
        Assert.Null(GameLaunchCommandBuilder.FindCommonGameExecutable(_ => false));
    }
}
