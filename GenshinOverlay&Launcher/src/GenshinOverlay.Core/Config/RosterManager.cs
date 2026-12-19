using GenshinOverlay.Core.Models;

namespace GenshinOverlay.Core.Config;

public sealed class RosterManager
{
    private readonly AppConfig _config;

    public RosterManager(AppConfig config)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
    }

    public CharacterProfile SaveCharacter(CharacterProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var copy = profile.Clone();
        copy.Normalize();

        if (string.IsNullOrWhiteSpace(copy.Name))
        {
            throw new ArgumentException("Character name is required.", nameof(profile));
        }

        var existingIndex = _config.Characters.FindIndex(c => string.Equals(c.Id, copy.Id, StringComparison.Ordinal));
        if (existingIndex >= 0)
        {
            _config.Characters[existingIndex] = copy;
        }
        else
        {
            _config.Characters.Add(copy);
        }

        return copy;
    }

    public CharacterProfile? DuplicateCharacter(string characterId)
    {
        var original = FindCharacter(characterId);
        if (original is null)
        {
            return null;
        }

        var copyName = GenerateUniqueCharacterName(original.Name);
        var copy = original.Clone(newId: Guid.NewGuid().ToString("N"), newName: copyName);
        copy.Normalize();
        _config.Characters.Add(copy);
        return copy;
    }

    public bool DeleteCharacter(string characterId)
    {
        var removed = _config.Characters.RemoveAll(c => string.Equals(c.Id, characterId, StringComparison.Ordinal)) > 0;
        if (!removed)
        {
            return false;
        }

        foreach (var team in _config.Teams)
        {
            team.Normalize();
            for (var i = 0; i < TeamTemplate.SlotCount; i++)
            {
                if (string.Equals(team.SlotCharacterIds[i], characterId, StringComparison.Ordinal))
                {
                    team.SlotCharacterIds[i] = null;
                }
            }
        }

        return true;
    }

    public CharacterProfile? FindCharacter(string? characterId)
    {
        if (string.IsNullOrWhiteSpace(characterId))
        {
            return null;
        }

        return _config.Characters.FirstOrDefault(c => string.Equals(c.Id, characterId, StringComparison.Ordinal));
    }

    public TeamTemplate CreateTeam(string name, string?[]? slotCharacterIds = null)
    {
        var team = new TeamTemplate
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = string.IsNullOrWhiteSpace(name) ? GenerateUniqueTeamName() : name.Trim(),
            SlotCharacterIds = slotCharacterIds is null
                ? new string?[TeamTemplate.SlotCount]
                : (string?[])slotCharacterIds.Clone()
        };

        team.Normalize();

        // Clear any slot references that do not exist in the character library.
        for (var i = 0; i < TeamTemplate.SlotCount; i++)
        {
            if (team.SlotCharacterIds[i] is not null && FindCharacter(team.SlotCharacterIds[i]) is null)
            {
                team.SlotCharacterIds[i] = null;
            }
        }

        _config.Teams.Add(team);
        if (string.IsNullOrWhiteSpace(_config.ActiveTeamId))
        {
            _config.ActiveTeamId = team.Id;
        }

        return team;
    }

    public bool RenameTeam(string teamId, string newName)
    {
        var team = FindTeam(teamId);
        if (team is null || string.IsNullOrWhiteSpace(newName))
        {
            return false;
        }

        team.Name = newName.Trim();
        return true;
    }

    public bool DeleteTeam(string teamId)
    {
        var removed = _config.Teams.RemoveAll(t => string.Equals(t.Id, teamId, StringComparison.Ordinal)) > 0;
        if (!removed)
        {
            return false;
        }

        if (string.Equals(_config.ActiveTeamId, teamId, StringComparison.Ordinal))
        {
            _config.ActiveTeamId = _config.Teams.FirstOrDefault()?.Id;
        }

        return true;
    }

    public bool SetActiveTeam(string? teamId)
    {
        if (string.IsNullOrWhiteSpace(teamId))
        {
            _config.ActiveTeamId = null;
            return true;
        }

        if (FindTeam(teamId) is null)
        {
            return false;
        }

        _config.ActiveTeamId = teamId;
        return true;
    }

    public TeamTemplate? GetActiveTeam()
    {
        if (!string.IsNullOrWhiteSpace(_config.ActiveTeamId))
        {
            var active = FindTeam(_config.ActiveTeamId);
            if (active is not null)
            {
                return active;
            }
        }

        return null;
    }

    public TeamTemplate? FindTeam(string? teamId)
    {
        if (string.IsNullOrWhiteSpace(teamId))
        {
            return null;
        }

        return _config.Teams.FirstOrDefault(t => string.Equals(t.Id, teamId, StringComparison.Ordinal));
    }

    public bool AssignSlot(string teamId, PartySlotIndex slot, string? characterId)
    {
        var team = FindTeam(teamId);
        if (team is null)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(characterId) && FindCharacter(characterId) is null)
        {
            return false;
        }

        team.SetSlot(slot, characterId);
        return true;
    }

    public IReadOnlyDictionary<PartySlotIndex, CharacterProfile?> ResolveSlots(TeamTemplate team)
    {
        ArgumentNullException.ThrowIfNull(team);
        team.Normalize();

        return new Dictionary<PartySlotIndex, CharacterProfile?>
        {
            [PartySlotIndex.Slot1] = FindCharacter(team.GetSlot(PartySlotIndex.Slot1)),
            [PartySlotIndex.Slot2] = FindCharacter(team.GetSlot(PartySlotIndex.Slot2)),
            [PartySlotIndex.Slot3] = FindCharacter(team.GetSlot(PartySlotIndex.Slot3)),
            [PartySlotIndex.Slot4] = FindCharacter(team.GetSlot(PartySlotIndex.Slot4))
        };
    }

    public static CharacterProfile CreateSampleNeuvillette() => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        Name = "Neuvillette",
        TapSkillCooldownSeconds = 12.0,
        HasHoldSkill = false,
        HoldSkillCooldownSeconds = 12.0,
        HoldThresholdSeconds = 0.45,
        SkillMaxCharges = 1,
        BurstCooldownSeconds = 18.0,
        ItemTimer = new ItemPassiveTimerConfig
        {
            Enabled = true,
            Name = "Sacrificial Jade",
            OffFieldArmSeconds = 5.0,
            OnFieldLastingSeconds = 10.0
        },
        WhiteBoxDisplay = new WhiteBoxDisplayPreference
        {
            Mode = WhiteBoxDisplayMode.PriorityOrder,
            PriorityOrder =
            [
                WhiteBoxTimerKind.ItemTimer,
                WhiteBoxTimerKind.SkillE,
                WhiteBoxTimerKind.BurstQ
            ]
        }
    };

    private string GenerateUniqueCharacterName(string baseName)
    {
        var candidate = $"{baseName} (Copy)";
        if (!NameExists(candidate))
        {
            return candidate;
        }

        var suffix = 2;
        while (NameExists($"{baseName} (Copy {suffix})"))
        {
            suffix++;
        }

        return $"{baseName} (Copy {suffix})";
    }

    private bool NameExists(string name) =>
        _config.Characters.Any(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

    private string GenerateUniqueTeamName()
    {
        var n = _config.Teams.Count + 1;
        while (_config.Teams.Any(t => string.Equals(t.Name, $"Team {n}", StringComparison.OrdinalIgnoreCase)))
        {
            n++;
        }

        return $"Team {n}";
    }
}
