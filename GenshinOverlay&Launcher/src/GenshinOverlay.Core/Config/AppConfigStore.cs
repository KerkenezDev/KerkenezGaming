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

            Sanitize(loaded);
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
        Sanitize(config);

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

    private static void Sanitize(AppConfig config)
    {
        config.Launcher ??= new LauncherSettings();
        config.FlyoutHotkey ??= HotkeyConfig.DefaultFlyout;
        config.RedetectHudHotkey ??= new HotkeyConfig
        {
            Enabled = true,
            Modifiers = HotkeyModifiers.Control | HotkeyModifiers.Alt,
            VirtualKey = 0x52
        };
        config.CombatKeybinds ??= new CombatKeybindSettings();
        config.CombatKeybinds.Normalize();
        config.Overlay ??= new OverlaySettings();
        config.Overlay.Normalize();
        config.Macros ??= new MacroSettings();
        config.Macros.Normalize();
        config.HudCalibrationCache ??= [];

        config.Characters ??= [];
        var validCharacterIds = new HashSet<string>(StringComparer.Ordinal);
        var cleanCharacters = new List<CharacterProfile>(config.Characters.Count);

        foreach (var character in config.Characters)
        {
            if (character is null)
            {
                continue;
            }

            character.Normalize();
            if (string.IsNullOrWhiteSpace(character.Name))
            {
                continue;
            }

            if (validCharacterIds.Add(character.Id))
            {
                cleanCharacters.Add(character);
            }
        }

        config.Characters = cleanCharacters;

        config.Teams ??= [];
        var validTeamIds = new HashSet<string>(StringComparer.Ordinal);
        var cleanTeams = new List<TeamTemplate>(config.Teams.Count);

        foreach (var team in config.Teams)
        {
            if (team is null)
            {
                continue;
            }

            team.Normalize();
            for (var i = 0; i < TeamTemplate.SlotCount; i++)
            {
                var slotCharId = team.SlotCharacterIds[i];
                if (slotCharId is not null && !validCharacterIds.Contains(slotCharId))
                {
                    team.SlotCharacterIds[i] = null;
                }
            }

            if (validTeamIds.Add(team.Id))
            {
                cleanTeams.Add(team);
            }
        }

        config.Teams = cleanTeams;

        if (config.ActiveTeamId is null || !validTeamIds.Contains(config.ActiveTeamId))
        {
            config.ActiveTeamId = config.Teams.FirstOrDefault()?.Id;
        }

        if (string.IsNullOrWhiteSpace(config.LastSelectedTab))
        {
            config.LastSelectedTab = "Team";
        }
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
