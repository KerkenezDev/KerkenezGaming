namespace GenshinOverlay.Core.Launcher;

public static class StartupElevationHelper
{
    public const string ElevatedRelaunchFlag = "--elevated-relaunch";
    public const string NoElevateFlag = "--no-elevate";
    public const string SteamLaunchFlag = "--steam-launch";
    public const string WaitElevatedFlag = "--wait-elevated";
    public const string UninstallFlag = "--uninstall";
    public const string QuietFlag = "--quiet";

    private static readonly string[] SteamEnvKeys =
    [
        "SteamAppId",
        "SteamGameId",
        "SteamClientLaunch",
        "STEAM_COMPAT_CLIENT_INSTALL_PATH"
    ];

    public static bool IsSteamLaunch(
        IReadOnlyDictionary<string, string?> environment,
        IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(args);

        if (HasFlag(args, SteamLaunchFlag) ||
            HasFlag(args, "--steam") ||
            HasFlag(args, WaitElevatedFlag))
        {
            return true;
        }

        foreach (var (key, value) in environment)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            foreach (var steamKey in SteamEnvKeys)
            {
                if (string.Equals(key, steamKey, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    public static bool IsUninstallRequest(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return HasFlag(args, UninstallFlag) || HasFlag(args, "/uninstall");
    }

    public static bool IsQuietMode(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return HasFlag(args, QuietFlag) ||
               HasFlag(args, "/quiet") ||
               HasFlag(args, "-q") ||
               HasFlag(args, "/S");
    }

    public static bool ShouldRequestElevation(bool isAlreadyElevated, IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);

        if (isAlreadyElevated || IsUninstallRequest(args))
        {
            return false;
        }

        if (HasFlag(args, NoElevateFlag) || HasFlag(args, ElevatedRelaunchFlag))
        {
            return false;
        }

        return true;
    }

    public static bool HasFlag(IReadOnlyList<string> args, string flag)
    {
        ArgumentNullException.ThrowIfNull(args);
        foreach (var arg in args)
        {
            if (string.Equals(arg, flag, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static string BuildElevatedRelaunchArguments(IReadOnlyList<string> originalArgs, bool isSteamLaunch)
    {
        ArgumentNullException.ThrowIfNull(originalArgs);

        var result = new List<string>(originalArgs.Count + 2);
        foreach (var arg in originalArgs)
        {
            if (string.Equals(arg, ElevatedRelaunchFlag, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(arg, SteamLaunchFlag, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            result.Add(QuoteArgumentIfNeeded(arg));
        }

        result.Add(ElevatedRelaunchFlag);
        if (isSteamLaunch)
        {
            result.Add(SteamLaunchFlag);
        }

        return string.Join(' ', result);
    }

    private static string QuoteArgumentIfNeeded(string arg)
    {
        if (string.IsNullOrEmpty(arg))
        {
            return "\"\"";
        }

        if (!arg.Contains(' ') && !arg.Contains('\t') && !arg.Contains('"'))
        {
            return arg;
        }

        return "\"" + arg.Replace("\"", "\\\"") + "\"";
    }
}
