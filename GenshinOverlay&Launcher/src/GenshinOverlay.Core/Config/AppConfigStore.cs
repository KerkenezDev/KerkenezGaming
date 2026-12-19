using System.Text.Json;
using System.Text.Json.Serialization;

namespace GenshinOverlay.Core.Config;

public sealed class AppConfigStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    public string ConfigFilePath { get; }

    public AppConfigStore()
        : this(GetDefaultConfigPath())
    {
    }

    public AppConfigStore(string configFilePath)
    {
        if (string.IsNullOrWhiteSpace(configFilePath))
        {
            throw new ArgumentException("Config file path must not be empty.", nameof(configFilePath));
        }

        ConfigFilePath = configFilePath;
    }

    public static string GetDefaultConfigPath() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            AppInfo.AppDataFolderName,
            "config.json");

    public AppConfig Load()
    {
        if (!File.Exists(ConfigFilePath))
        {
            return new AppConfig();
        }

        try
        {
            var json = File.ReadAllText(ConfigFilePath);
            var loaded = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
            if (loaded is null)
            {
                return new AppConfig();
            }

            loaded.Launcher ??= new LauncherSettings();
            loaded.FlyoutHotkey ??= HotkeyConfig.DefaultFlyout;
            if (string.IsNullOrWhiteSpace(loaded.LastSelectedTab))
            {
                loaded.LastSelectedTab = "Team";
            }

            return loaded;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            TryBackupCorruptFile();
            return new AppConfig();
        }
    }

    public void Save(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var directory = Path.GetDirectoryName(ConfigFilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(config, JsonOptions);
        var tempPath = ConfigFilePath + ".tmp";
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, ConfigFilePath, overwrite: true);
    }

    private void TryBackupCorruptFile()
    {
        try
        {
            if (File.Exists(ConfigFilePath))
            {
                var backupPath = ConfigFilePath + ".corrupt.bak";
                File.Copy(ConfigFilePath, backupPath, overwrite: true);
            }
        }
        catch
        {
            // Ignore backup failures; returning defaults is safer than crashing startup.
        }
    }
}
