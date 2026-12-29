using System.Globalization;
using System.Reflection;

namespace GenshinOverlay.Core.SystemIntegration;

public static class AppVersionHelper
{
    private const string DefaultVersion = "1.0.0";

    public static string GetDisplayVersion(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return NormalizeDisplayVersion(informational, assembly.GetName().Version);
    }

    public static string NormalizeDisplayVersion(string? rawVersion, Version? fallbackVersion)
    {
        if (!string.IsNullOrWhiteSpace(rawVersion))
        {
            var trimmed = rawVersion.Trim();
            var plusIndex = trimmed.IndexOf('+');
            if (plusIndex >= 0)
            {
                trimmed = trimmed[..plusIndex];
            }

            if (trimmed.Length > 1 && (trimmed[0] == 'v' || trimmed[0] == 'V') && char.IsDigit(trimmed[1]))
            {
                trimmed = trimmed[1..];
            }

            if (!string.IsNullOrWhiteSpace(trimmed))
            {
                return trimmed;
            }
        }

        if (fallbackVersion is not null)
        {
            var major = Math.Max(0, fallbackVersion.Major);
            var minor = Math.Max(0, fallbackVersion.Minor);
            var patch = Math.Max(0, fallbackVersion.Build);
            return $"{major}.{minor}.{patch}";
        }

        return DefaultVersion;
    }

    public static (int Major, int Minor) ParseMajorMinor(string displayVersion)
    {
        if (string.IsNullOrWhiteSpace(displayVersion))
        {
            return (1, 0);
        }

        var core = displayVersion.Trim();
        var dashIndex = core.IndexOf('-');
        if (dashIndex >= 0)
        {
            core = core[..dashIndex];
        }

        var plusIndex = core.IndexOf('+');
        if (plusIndex >= 0)
        {
            core = core[..plusIndex];
        }

        if (core.Length > 1 && (core[0] == 'v' || core[0] == 'V') && char.IsDigit(core[1]))
        {
            core = core[1..];
        }

        var parts = core.Split('.');
        var major = parts.Length > 0 && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedMajor)
            ? Math.Max(0, parsedMajor)
            : 0;
        var minor = parts.Length > 1 && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedMinor)
            ? Math.Max(0, parsedMinor)
            : 0;

        return (major, minor);
    }
}
