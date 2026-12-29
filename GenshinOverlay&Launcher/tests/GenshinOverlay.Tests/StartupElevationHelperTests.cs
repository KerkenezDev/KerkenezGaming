using GenshinOverlay.Core.Launcher;

namespace GenshinOverlay.Tests;

public class StartupElevationHelperTests
{
    [Fact]
    public void IsSteamLaunch_DetectsSteamEnvironmentVariablesAndFlags()
    {
        var emptyEnv = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

        Assert.False(StartupElevationHelper.IsSteamLaunch(emptyEnv, []));
        Assert.True(StartupElevationHelper.IsSteamLaunch(emptyEnv, [StartupElevationHelper.SteamLaunchFlag]));
        Assert.True(StartupElevationHelper.IsSteamLaunch(emptyEnv, ["--steam"]));
        Assert.True(StartupElevationHelper.IsSteamLaunch(emptyEnv, [StartupElevationHelper.WaitElevatedFlag]));

        var steamEnv = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["SteamAppId"] = "2891728492"
        };
        Assert.True(StartupElevationHelper.IsSteamLaunch(steamEnv, []));

        var compatEnv = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["steam_compat_client_install_path"] = @"C:\Program Files (x86)\Steam"
        };
        Assert.True(StartupElevationHelper.IsSteamLaunch(compatEnv, []));

        var blankSteamEnv = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["SteamAppId"] = "   "
        };
        Assert.False(StartupElevationHelper.IsSteamLaunch(blankSteamEnv, []));
    }

    [Fact]
    public void ShouldRequestElevation_PreventsLoopAndRespectsNoElevate()
    {
        Assert.True(StartupElevationHelper.ShouldRequestElevation(isAlreadyElevated: false, []));
        Assert.False(StartupElevationHelper.ShouldRequestElevation(isAlreadyElevated: true, []));
        Assert.False(StartupElevationHelper.ShouldRequestElevation(isAlreadyElevated: false, [StartupElevationHelper.NoElevateFlag]));
        Assert.False(StartupElevationHelper.ShouldRequestElevation(isAlreadyElevated: false, [StartupElevationHelper.ElevatedRelaunchFlag]));
        Assert.False(StartupElevationHelper.ShouldRequestElevation(isAlreadyElevated: false, ["--ELEVATED-RELAUNCH"]));
        Assert.False(StartupElevationHelper.ShouldRequestElevation(isAlreadyElevated: false, [StartupElevationHelper.UninstallFlag]));
        Assert.False(StartupElevationHelper.ShouldRequestElevation(isAlreadyElevated: false, ["/uninstall"]));
    }

    [Fact]
    public void IsUninstallRequestAndQuietMode_RecognizeAllSupportedFlags()
    {
        Assert.False(StartupElevationHelper.IsUninstallRequest([]));
        Assert.True(StartupElevationHelper.IsUninstallRequest(["--uninstall"]));
        Assert.True(StartupElevationHelper.IsUninstallRequest(["/UNINSTALL"]));

        Assert.False(StartupElevationHelper.IsQuietMode([]));
        Assert.True(StartupElevationHelper.IsQuietMode(["--quiet"]));
        Assert.True(StartupElevationHelper.IsQuietMode(["/quiet"]));
        Assert.True(StartupElevationHelper.IsQuietMode(["-q"]));
        Assert.True(StartupElevationHelper.IsQuietMode(["/S"]));
    }

    [Fact]
    public void BuildElevatedRelaunchArguments_QuotesSpacesDeduplicatesAndMarksSteam()
    {
        var args = new[]
        {
            "--custom",
            @"C:\My Games\Genshin",
            StartupElevationHelper.ElevatedRelaunchFlag,
            StartupElevationHelper.SteamLaunchFlag
        };

        var builtSteam = StartupElevationHelper.BuildElevatedRelaunchArguments(args, isSteamLaunch: true);
        Assert.Equal("--custom \"C:\\My Games\\Genshin\" --elevated-relaunch --steam-launch", builtSteam);

        var builtNormal = StartupElevationHelper.BuildElevatedRelaunchArguments(["--foo"], isSteamLaunch: false);
        Assert.Equal("--foo --elevated-relaunch", builtNormal);
    }
}
