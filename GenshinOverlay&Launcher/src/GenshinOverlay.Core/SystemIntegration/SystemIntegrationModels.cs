namespace GenshinOverlay.Core.SystemIntegration;

public sealed record UninstallRegistryPayload(
    string DisplayName,
    string DisplayVersion,
    string Publisher,
    string InstallLocation,
    string DisplayIcon,
    string UninstallString,
    string QuietUninstallString,
    string UrlInfoAbout,
    string HelpLink,
    int MajorVersion,
    int MinorVersion,
    int EstimatedSizeKb,
    int NoModify = 1,
    int NoRepair = 1);

public sealed record ShortcutMetadata(
    string TargetPath,
    string WorkingDirectory,
    string IconLocation,
    int IconIndex,
    string Description);

public static class SystemIntegrationModels
{
    public const string UninstallRegistrySubKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + AppInfo.UninstallKeyName;
    public const string RunRegistrySubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static readonly IReadOnlyList<string> LegacyUninstallRegistrySubKeys =
    [
        @"Software\Microsoft\Windows\CurrentVersion\Uninstall\KerkenezGaming"
    ];

    public static readonly IReadOnlyList<string> RunValueNames =
    [
        AppInfo.UninstallKeyName,
        AppInfo.AppName
    ];

    public static readonly IReadOnlyList<string> LegacyRunValueNames =
    [
        "KerkenezGaming"
    ];

    public static readonly IReadOnlyList<string> LegacyShortcutFileNames =
    [
        "Kerkenez Gaming.lnk",
        "Genshin Overlay Launcher.lnk"
    ];

    public static bool IsOwnedByThisApp(string? value) =>
        !string.IsNullOrWhiteSpace(value) &&
        value.Contains(AppInfo.AppName, StringComparison.OrdinalIgnoreCase);

    public static bool IsLegacyUninstallKeyOwnedByThisApp(
        string? displayIcon,
        string? uninstallString,
        string? installLocation,
        string? displayName)
    {
        if (IsOwnedByThisApp(displayIcon) || IsOwnedByThisApp(uninstallString) || IsOwnedByThisApp(installLocation))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(displayIcon) && string.IsNullOrWhiteSpace(uninstallString))
        {
            return string.Equals(displayName?.Trim(), "Kerkenez Gaming", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(displayName?.Trim(), "Genshin Overlay Launcher", StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    public static UninstallRegistryPayload BuildUninstallPayload(string exePath, string displayVersion, long exeSizeBytes)
    {
        if (string.IsNullOrWhiteSpace(exePath))
        {
            throw new ArgumentException("Executable path must not be empty.", nameof(exePath));
        }

        var fullExePath = Path.GetFullPath(exePath);
        var installLocation = Path.GetDirectoryName(fullExePath) ?? string.Empty;
        var normalizedVersion = AppVersionHelper.NormalizeDisplayVersion(displayVersion, fallbackVersion: null);
        var (major, minor) = AppVersionHelper.ParseMajorMinor(normalizedVersion);
        var estimatedSizeKb = exeSizeBytes <= 0
            ? 1
            : (int)Math.Max(1L, Math.Min(int.MaxValue, (exeSizeBytes + 1023L) / 1024L));

        return new UninstallRegistryPayload(
            DisplayName: AppInfo.UninstallDisplayName,
            DisplayVersion: normalizedVersion,
            Publisher: AppInfo.Publisher,
            InstallLocation: installLocation,
            DisplayIcon: $"{fullExePath},0",
            UninstallString: $"\"{fullExePath}\" {Launcher.StartupElevationHelper.UninstallFlag}",
            QuietUninstallString: $"\"{fullExePath}\" {Launcher.StartupElevationHelper.UninstallFlag} {Launcher.StartupElevationHelper.QuietFlag}",
            UrlInfoAbout: AppInfo.UrlInfoAbout,
            HelpLink: AppInfo.UrlInfoAbout,
            MajorVersion: major,
            MinorVersion: minor,
            EstimatedSizeKb: estimatedSizeKb);
    }

    public static bool TryHealRunCommandValue(string existingValue, string currentExePath, out string healedValue)
    {
        healedValue = existingValue;
        if (string.IsNullOrWhiteSpace(existingValue) || string.IsNullOrWhiteSpace(currentExePath))
        {
            return false;
        }

        var fullCurrentExe = Path.GetFullPath(currentExePath);
        var (targetPath, trailingArgs) = SplitCommandLine(existingValue.Trim());
        if (string.IsNullOrWhiteSpace(targetPath))
        {
            return false;
        }

        var normalizedExisting = TryNormalizePath(targetPath);
        if (normalizedExisting is not null &&
            string.Equals(normalizedExisting, fullCurrentExe, StringComparison.OrdinalIgnoreCase))
        {
            var expectedCanonical = string.IsNullOrEmpty(trailingArgs)
                ? $"\"{fullCurrentExe}\""
                : $"\"{fullCurrentExe}\" {trailingArgs}";

            if (string.Equals(existingValue.Trim(), expectedCanonical, StringComparison.Ordinal))
            {
                return false;
            }

            healedValue = expectedCanonical;
            return true;
        }

        healedValue = string.IsNullOrEmpty(trailingArgs)
            ? $"\"{fullCurrentExe}\""
            : $"\"{fullCurrentExe}\" {trailingArgs}";
        return true;
    }

    public static bool ShortcutNeedsHeal(ShortcutMetadata existing, string currentExePath, string expectedDescription)
    {
        ArgumentNullException.ThrowIfNull(existing);
        if (string.IsNullOrWhiteSpace(currentExePath))
        {
            return false;
        }

        var fullCurrentExe = Path.GetFullPath(currentExePath);
        var expectedWorkDir = Path.GetDirectoryName(fullCurrentExe) ?? string.Empty;

        var target = TryNormalizePath(existing.TargetPath);
        if (!string.Equals(target, fullCurrentExe, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var workDir = TryNormalizePath(existing.WorkingDirectory);
        if (!string.Equals(workDir, expectedWorkDir, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var iconPath = string.IsNullOrWhiteSpace(existing.IconLocation)
            ? null
            : TryNormalizePath(existing.IconLocation);
        if (!string.Equals(iconPath, fullCurrentExe, StringComparison.OrdinalIgnoreCase) || existing.IconIndex != 0)
        {
            return true;
        }

        if (!string.Equals(existing.Description ?? string.Empty, expectedDescription ?? string.Empty, StringComparison.Ordinal))
        {
            return true;
        }

        return false;
    }

    private static (string TargetPath, string TrailingArgs) SplitCommandLine(string commandLine)
    {
        if (commandLine.StartsWith('"'))
        {
            var closingQuote = commandLine.IndexOf('"', 1);
            if (closingQuote < 0)
            {
                return (commandLine[1..].Trim(), string.Empty);
            }

            var path = commandLine[1..closingQuote].Trim();
            var args = commandLine[(closingQuote + 1)..].Trim();
            return (path, args);
        }

        var exeIndex = commandLine.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeIndex >= 0)
        {
            var splitPos = exeIndex + 4;
            if (splitPos == commandLine.Length || char.IsWhiteSpace(commandLine[splitPos]))
            {
                return (commandLine[..splitPos].Trim(), commandLine[splitPos..].Trim());
            }
        }

        var firstSpace = commandLine.IndexOfAny([' ', '\t']);
        if (firstSpace < 0)
        {
            return (commandLine, string.Empty);
        }

        return (commandLine[..firstSpace].Trim(), commandLine[(firstSpace + 1)..].Trim());
    }

    private static string? TryNormalizePath(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return null;
        }

        try
        {
            return Path.GetFullPath(Environment.ExpandEnvironmentVariables(rawPath.Trim()))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch
        {
            return rawPath.Trim();
        }
    }
}
