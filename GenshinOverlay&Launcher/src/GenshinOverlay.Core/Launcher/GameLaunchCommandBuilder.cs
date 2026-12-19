using GenshinOverlay.Core.Config;

namespace GenshinOverlay.Core.Launcher;

public sealed record GameLaunchPlan(string ExecutablePath, string Arguments, string WorkingDirectory);

public sealed record GameLaunchValidationResult(bool IsValid, GameLaunchPlan? Plan, string? ErrorMessage);

public static class GameLaunchCommandBuilder
{
    private const string PopupWindowFlag = "-popupwindow";

    private static readonly string[] CommonCandidatePaths =
    [
        @"C:\Program Files\HoYoPlay\games\Genshin Impact game\GenshinImpact.exe",
        @"C:\Program Files\Genshin Impact\Genshin Impact game\GenshinImpact.exe",
        @"C:\Games\Genshin Impact\Genshin Impact game\GenshinImpact.exe",
        @"D:\Program Files\HoYoPlay\games\Genshin Impact game\GenshinImpact.exe",
        @"D:\HoYoPlay\games\Genshin Impact game\GenshinImpact.exe",
        @"D:\Games\Genshin Impact\Genshin Impact game\GenshinImpact.exe",
        @"D:\Genshin Impact\Genshin Impact game\GenshinImpact.exe",
        @"C:\Program Files\Genshin Impact\Genshin Impact game\YuanShen.exe",
        @"C:\Program Files\miHoYo Launcher\games\Genshin Impact Game\YuanShen.exe"
    ];

    public static GameLaunchValidationResult Build(LauncherSettings settings, Func<string, bool>? fileExists = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        fileExists ??= File.Exists;

        var rawPath = settings.GameExecutablePath?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(rawPath))
        {
            return new GameLaunchValidationResult(
                false,
                null,
                "Set the Genshin executable path in Settings before launching.");
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(rawPath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return new GameLaunchValidationResult(false, null, $"Invalid executable path: {ex.Message}");
        }

        if (!fileExists(fullPath))
        {
            return new GameLaunchValidationResult(
                false,
                null,
                $"Executable not found: {fullPath}");
        }

        var extraArgs = settings.ExtraLaunchArguments?.Trim() ?? string.Empty;
        var argsList = new List<string>(2);

        if (settings.UsePopupWindow && !ContainsToken(extraArgs, PopupWindowFlag))
        {
            argsList.Add(PopupWindowFlag);
        }

        if (!string.IsNullOrEmpty(extraArgs))
        {
            argsList.Add(extraArgs);
        }

        var arguments = string.Join(' ', argsList);
        var workingDirectory = Path.GetDirectoryName(fullPath) ?? string.Empty;

        return new GameLaunchValidationResult(
            true,
            new GameLaunchPlan(fullPath, arguments, workingDirectory),
            null);
    }

    public static string? FindCommonGameExecutable(Func<string, bool>? fileExists = null)
    {
        fileExists ??= File.Exists;
        foreach (var candidate in CommonCandidatePaths)
        {
            if (fileExists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static bool ContainsToken(string args, string token)
    {
        if (string.IsNullOrWhiteSpace(args))
        {
            return false;
        }

        var parts = args.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in parts)
        {
            if (string.Equals(part, token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
