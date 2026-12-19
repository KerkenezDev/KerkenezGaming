using GenshinOverlay.Core.Config;
using GenshinOverlay.Core.Models;

namespace GenshinOverlay.Tests;

public class RosterManagerTests
{
    [Fact]
    public void CharacterCrud_CreateEditDuplicateDelete_WorksAndClearsTeamSlots()
    {
        var config = new AppConfig();
        var roster = new RosterManager(config);

        var neuv = roster.SaveCharacter(RosterManager.CreateSampleNeuvillette());
        Assert.Single(config.Characters);
        Assert.Equal("Neuvillette", neuv.Name);
        Assert.True(neuv.ItemTimer.Enabled);
        Assert.Equal("Sacrificial Jade", neuv.ItemTimer.Name);

        // Edit existing
        neuv.BurstCooldownSeconds = 17.5;
        roster.SaveCharacter(neuv);
        Assert.Single(config.Characters);
        Assert.Equal(17.5, config.Characters[0].BurstCooldownSeconds);

        // Duplicate generates unique suffixes
        var copy1 = roster.DuplicateCharacter(neuv.Id);
        var copy2 = roster.DuplicateCharacter(neuv.Id);
        Assert.NotNull(copy1);
        Assert.NotNull(copy2);
        Assert.Equal("Neuvillette (Copy)", copy1.Name);
        Assert.Equal("Neuvillette (Copy 2)", copy2.Name);
        Assert.Equal(3, config.Characters.Count);

        // Assign into team and verify deleting clears every matching slot
        var team = roster.CreateTeam("Abyss 1");
        Assert.True(roster.AssignSlot(team.Id, PartySlotIndex.Slot1, neuv.Id));
        Assert.True(roster.AssignSlot(team.Id, PartySlotIndex.Slot3, copy1.Id));
        Assert.Equal(2, team.AssignedSlotCount());

        Assert.True(roster.DeleteCharacter(neuv.Id));
        Assert.Null(team.GetSlot(PartySlotIndex.Slot1));
        Assert.Equal(copy1.Id, team.GetSlot(PartySlotIndex.Slot3));
        Assert.Equal(1, team.AssignedSlotCount());
    }

    [Fact]
    public void SaveCharacter_WithBlankName_ThrowsArgumentException()
    {
        var roster = new RosterManager(new AppConfig());
        Assert.Throws<ArgumentException>(() => roster.SaveCharacter(new CharacterProfile { Name = "   " }));
    }

    [Fact]
    public void TeamCrud_CreateRenameSwitchDelete_MaintainsValidActiveTeam()
    {
        var config = new AppConfig();
        var roster = new RosterManager(config);

        var t1 = roster.CreateTeam("Alpha");
        var t2 = roster.CreateTeam("Beta");
        Assert.Equal(t1.Id, config.ActiveTeamId);

        Assert.True(roster.RenameTeam(t1.Id, "Neuv Hyper"));
        Assert.Equal("Neuv Hyper", roster.FindTeam(t1.Id)!.Name);

        Assert.True(roster.SetActiveTeam(t2.Id));
        Assert.Equal(t2.Id, roster.GetActiveTeam()!.Id);
        Assert.False(roster.SetActiveTeam("missing-id"));

        // Deleting active team falls back to first remaining team
        Assert.True(roster.DeleteTeam(t2.Id));
        Assert.Equal(t1.Id, config.ActiveTeamId);

        // Deleting last remaining team clears ActiveTeamId
        Assert.True(roster.DeleteTeam(t1.Id));
        Assert.Null(config.ActiveTeamId);
    }

    [Fact]
    public void AssignSlot_RejectsUnknownCharacter_AndAllowsClearingWithNull()
    {
        var config = new AppConfig();
        var roster = new RosterManager(config);
        var ch = roster.SaveCharacter(new CharacterProfile { Name = "Furina", TapSkillCooldownSeconds = 20, BurstCooldownSeconds = 15 });
        var team = roster.CreateTeam("Main");

        Assert.False(roster.AssignSlot(team.Id, PartySlotIndex.Slot2, "does-not-exist"));
        Assert.True(roster.AssignSlot(team.Id, PartySlotIndex.Slot2, ch.Id));
        var resolved = roster.ResolveSlots(team);
        Assert.Equal("Furina", resolved[PartySlotIndex.Slot2]?.Name);

        Assert.True(roster.AssignSlot(team.Id, PartySlotIndex.Slot2, null));
        Assert.Null(team.GetSlot(PartySlotIndex.Slot2));
    }

    [Fact]
    public void CharacterProfile_Normalize_ClampsInvalidValues()
    {
        var ch = new CharacterProfile
        {
            Id = "",
            Name = "  Kazuha  ",
            TapSkillCooldownSeconds = -3,
            HoldSkillCooldownSeconds = double.NaN,
            HoldThresholdSeconds = 0.001,
            SkillMaxCharges = 0,
            BurstCooldownSeconds = -1,
            ItemTimer = new ItemPassiveTimerConfig
            {
                Enabled = true,
                Name = "  Freedom-Sworn ",
                OffFieldArmSeconds = -5,
                OnFieldLastingSeconds = double.PositiveInfinity
            }
        };

        ch.Normalize();

        Assert.False(string.IsNullOrWhiteSpace(ch.Id));
        Assert.Equal("Kazuha", ch.Name);
        Assert.Equal(0, ch.TapSkillCooldownSeconds);
        Assert.Equal(15.0, ch.HoldSkillCooldownSeconds);
        Assert.Equal(0.05, ch.HoldThresholdSeconds);
        Assert.Equal(1, ch.SkillMaxCharges);
        Assert.Equal(0, ch.BurstCooldownSeconds);
        Assert.Equal("Freedom-Sworn", ch.ItemTimer.Name);
        Assert.Equal(0, ch.ItemTimer.OffFieldArmSeconds);
        Assert.Equal(10.0, ch.ItemTimer.OnFieldLastingSeconds);
    }

    [Fact]
    public void WhiteBoxDisplayPreference_NormalizeAndEffectiveOrder_WorkForAllModes()
    {
        var pref = new WhiteBoxDisplayPreference
        {
            Mode = WhiteBoxDisplayMode.PriorityOrder,
            PriorityOrder = [WhiteBoxTimerKind.BurstQ, WhiteBoxTimerKind.BurstQ]
        };

        var order = pref.GetEffectiveOrder();
        Assert.Equal(
            [WhiteBoxTimerKind.BurstQ, WhiteBoxTimerKind.ItemTimer, WhiteBoxTimerKind.SkillE],
            order);

        pref.Mode = WhiteBoxDisplayMode.ItemTimerOnly;
        Assert.Equal([WhiteBoxTimerKind.ItemTimer], pref.GetEffectiveOrder());

        pref.Mode = WhiteBoxDisplayMode.SkillEOnly;
        Assert.Equal([WhiteBoxTimerKind.SkillE], pref.GetEffectiveOrder());

        pref.Mode = WhiteBoxDisplayMode.BurstQOnly;
        Assert.Equal([WhiteBoxTimerKind.BurstQ], pref.GetEffectiveOrder());

        pref.Mode = WhiteBoxDisplayMode.Disabled;
        Assert.Empty(pref.GetEffectiveOrder());
    }
}
