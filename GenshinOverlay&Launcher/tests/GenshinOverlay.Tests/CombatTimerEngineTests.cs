using GenshinOverlay.Core.Combat;
using GenshinOverlay.Core.Config;
using GenshinOverlay.Core.Models;

namespace GenshinOverlay.Tests;

public class CombatTimerEngineTests
{
    private const int Vk1 = 0x31;
    private const int Vk2 = 0x32;
    private const int Vk3 = 0x33;
    private const int Vk4 = 0x34;
    private const int VkE = 0x45;
    private const int VkQ = 0x51;

    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    private static CombatTimerEngine CreateDefaultEngine(
        CharacterProfile? slot1 = null,
        CharacterProfile? slot2 = null,
        CharacterProfile? slot3 = null,
        CharacterProfile? slot4 = null,
        bool enableAltInstantBurst = true)
    {
        var engine = new CombatTimerEngine();
        engine.UpdateKeybinds(new CombatKeybindSettings
        {
            EnableAltSlotInstantBurst = enableAltInstantBurst
        });

        engine.ConfigureTeam(new Dictionary<PartySlotIndex, CharacterProfile?>
        {
            [PartySlotIndex.Slot1] = slot1,
            [PartySlotIndex.Slot2] = slot2,
            [PartySlotIndex.Slot3] = slot3,
            [PartySlotIndex.Slot4] = slot4
        });

        return engine;
    }

    [Fact]
    public void ActiveSlotTracking_SwitchesAndIgnoresDuplicateSameSlot()
    {
        var neuv = RosterManager.CreateSampleNeuvillette();
        var engine = CreateDefaultEngine(slot1: neuv, slot2: new CharacterProfile { Name = "Furina" });

        engine.OnKeyDown(Vk1, altHeld: false, S(0));
        var s1 = engine.GetSnapshot(S(0)).Slots[PartySlotIndex.Slot1];
        Assert.True(s1.IsActiveOnField);
        Assert.Equal(ItemTimerPhase.Lasting, s1.ItemPhase);
        Assert.Equal(10.0, s1.ItemRemainingSeconds, 3);

        // Advance 4s, press 1 again — must NOT reset or swap-out!
        engine.OnKeyDown(Vk1, altHeld: false, S(4));
        s1 = engine.GetSnapshot(S(4)).Slots[PartySlotIndex.Slot1];
        Assert.Equal(ItemTimerPhase.Lasting, s1.ItemPhase);
        Assert.Equal(6.0, s1.ItemRemainingSeconds, 3);
    }

    [Fact]
    public void SingleModeSkillE_TriggersOnKeyDownAndIgnoresKeyRepeat()
    {
        var furina = new CharacterProfile
        {
            Name = "Furina",
            TapSkillCooldownSeconds = 20.0,
            HasHoldSkill = false,
            SkillMaxCharges = 1,
            BurstCooldownSeconds = 15.0
        };

        var engine = CreateDefaultEngine(slot1: furina);
        engine.OnKeyDown(Vk1, false, S(0));
        engine.OnKeyDown(VkE, false, S(1));
        engine.OnKeyDown(VkE, false, S(2)); // OS key-repeat ignored
        engine.OnKeyUp(VkE, S(2.5));

        var s1 = engine.GetSnapshot(S(3)).Slots[PartySlotIndex.Slot1];
        Assert.True(s1.IsSkillRecharging);
        Assert.Equal(0, s1.CurrentSkillCharges);
        Assert.Equal(18.0, s1.SkillRemainingSeconds, 3);
    }

    [Fact]
    public void HoldEnabledSkillE_DistinguishesTapVsHoldByThreshold()
    {
        var kazuha = new CharacterProfile
        {
            Name = "Kazuha",
            TapSkillCooldownSeconds = 6.0,
            HasHoldSkill = true,
            HoldSkillCooldownSeconds = 9.0,
            HoldThresholdSeconds = 0.45,
            SkillMaxCharges = 1,
            BurstCooldownSeconds = 15.0
        };

        var engine = CreateDefaultEngine(slot1: kazuha);
        engine.OnKeyDown(Vk1, false, S(0));

        // Tap (0.2s < 0.45s) -> 6s cooldown
        engine.OnKeyDown(VkE, false, S(1.0));
        Assert.False(engine.GetSnapshot(S(1.1)).Slots[PartySlotIndex.Slot1].IsSkillRecharging);
        engine.OnKeyUp(VkE, S(1.2));
        Assert.Equal(6.0, engine.GetSnapshot(S(1.2)).Slots[PartySlotIndex.Slot1].SkillRemainingSeconds, 3);

        // Wait for cooldown to finish
        Assert.True(engine.GetSnapshot(S(8.0)).Slots[PartySlotIndex.Slot1].IsSkillReady);

        // Hold (0.6s >= 0.45s) -> 9s cooldown
        engine.OnKeyDown(VkE, false, S(10.0));
        engine.OnKeyUp(VkE, S(10.6));
        Assert.Equal(9.0, engine.GetSnapshot(S(10.6)).Slots[PartySlotIndex.Slot1].SkillRemainingSeconds, 3);
    }

    [Fact]
    public void HoldEnabledSkillE_SwapOrClearHeldKeysMidHold_CancelsPendingCast()
    {
        var zhongli = new CharacterProfile
        {
            Name = "Zhongli",
            TapSkillCooldownSeconds = 4.0,
            HasHoldSkill = true,
            HoldSkillCooldownSeconds = 12.0,
            HoldThresholdSeconds = 0.4,
            SkillMaxCharges = 1
        };

        var engine = CreateDefaultEngine(slot1: zhongli, slot2: new CharacterProfile { Name = "Flex" });
        engine.OnKeyDown(Vk1, false, S(0));
        engine.OnKeyDown(VkE, false, S(1.0));
        engine.OnKeyDown(Vk2, false, S(1.5)); // swapped mid-hold
        engine.OnKeyUp(VkE, S(1.6));

        Assert.False(engine.GetSnapshot(S(1.6)).Slots[PartySlotIndex.Slot1].IsSkillRecharging);

        engine.OnKeyDown(Vk1, false, S(2.0));
        engine.OnKeyDown(VkE, false, S(2.1));
        engine.ClearHeldKeys(); // focus lost mid-hold
        engine.OnKeyUp(VkE, S(3.0));

        Assert.False(engine.GetSnapshot(S(3.0)).Slots[PartySlotIndex.Slot1].IsSkillRecharging);
    }

    [Fact]
    public void MultiChargeSkillE_RechargesSequentiallyWithOverflowCarryover()
    {
        var xiao = new CharacterProfile
        {
            Name = "Xiao",
            TapSkillCooldownSeconds = 10.0,
            SkillMaxCharges = 2
        };

        var engine = CreateDefaultEngine(slot1: xiao);
        engine.OnKeyDown(Vk1, false, S(0));

        // 1st charge used at t=0 -> 1/2 ready, recharging 10s
        engine.OnKeyDown(VkE, false, S(0));
        engine.OnKeyUp(VkE, S(0.1));
        var s = engine.GetSnapshot(S(3)).Slots[PartySlotIndex.Slot1];
        Assert.Equal(1, s.CurrentSkillCharges);
        Assert.True(s.IsSkillReady);
        Assert.True(s.IsSkillRecharging);
        Assert.Equal(7.0, s.SkillRemainingSeconds, 3);

        // 2nd charge used at t=3 -> 0/2 ready, 2nd recharge queued behind remaining 7s
        engine.OnKeyDown(VkE, false, S(3));
        engine.OnKeyUp(VkE, S(3.1));
        s = engine.GetSnapshot(S(3.1)).Slots[PartySlotIndex.Slot1];
        Assert.Equal(0, s.CurrentSkillCharges);
        Assert.False(s.IsSkillReady);
        Assert.Equal(6.9, s.SkillRemainingSeconds, 3);

        // Mashing E at 0 charges does NOT reset cooldown
        engine.OnKeyDown(VkE, false, S(5));
        engine.OnKeyUp(VkE, S(5.1));
        Assert.Equal(4.9, engine.GetSnapshot(S(5.1)).Slots[PartySlotIndex.Slot1].SkillRemainingSeconds, 3);

        // Advance past 1st recharge completion (t=12 = 2s overflow into 2nd recharge!)
        s = engine.GetSnapshot(S(12)).Slots[PartySlotIndex.Slot1];
        Assert.Equal(1, s.CurrentSkillCharges);
        Assert.True(s.IsSkillReady);
        Assert.True(s.IsSkillRecharging);
        Assert.Equal(8.0, s.SkillRemainingSeconds, 3);

        // Advance to t=20 -> back to 2/2, idle
        s = engine.GetSnapshot(S(20)).Slots[PartySlotIndex.Slot1];
        Assert.Equal(2, s.CurrentSkillCharges);
        Assert.False(s.IsSkillRecharging);
        Assert.Equal(0.0, s.SkillRemainingSeconds, 3);
    }

    [Fact]
    public void AltSlotInstantBurst_SwapsAndTriggersBurstWhenEnabled()
    {
        var bennett = new CharacterProfile { Name = "Bennett", BurstCooldownSeconds = 15.0 };
        var xiangling = new CharacterProfile { Name = "Xiangling", BurstCooldownSeconds = 20.0 };

        var engine = CreateDefaultEngine(slot1: bennett, slot2: xiangling, enableAltInstantBurst: true);
        engine.OnKeyDown(VkAltTest(Vk2), altHeld: true, S(0));

        var snap = engine.GetSnapshot(S(0));
        Assert.Equal(PartySlotIndex.Slot2, snap.ActiveSlot);
        Assert.False(snap.Slots[PartySlotIndex.Slot2].IsBurstReady);
        Assert.Equal(20.0, snap.Slots[PartySlotIndex.Slot2].BurstRemainingSeconds, 3);

        // When disabled, Alt+1 swaps without triggering burst
        engine.UpdateKeybinds(new CombatKeybindSettings { EnableAltSlotInstantBurst = false });
        engine.OnKeyDown(Vk1, altHeld: true, S(1));
        snap = engine.GetSnapshot(S(1));
        Assert.Equal(PartySlotIndex.Slot1, snap.ActiveSlot);
        Assert.True(snap.Slots[PartySlotIndex.Slot1].IsBurstReady);

        // Normal Q triggers burst, repeated Q does not reset it
        engine.OnKeyDown(VkQ, altHeld: false, S(2));
        engine.OnKeyDown(VkQ, altHeld: false, S(7));
        Assert.Equal(10.0, engine.GetSnapshot(S(7)).Slots[PartySlotIndex.Slot1].BurstRemainingSeconds, 3);
    }

    [Fact]
    public void SacrificialJade_FullSwapInAndSwapOutCycle_AndEarlySwapInCancel()
    {
        var neuv = RosterManager.CreateSampleNeuvillette(); // 5s off-field arm, 10s on-field lasting
        var kazuha = new CharacterProfile { Name = "Kazuha", TapSkillCooldownSeconds = 6, BurstCooldownSeconds = 15 };

        var engine = CreateDefaultEngine(slot1: neuv, slot2: kazuha);

        // Starts Armed (idle, not ticking)
        var s1 = engine.GetSnapshot(S(0)).Slots[PartySlotIndex.Slot1];
        Assert.Equal(ItemTimerPhase.Armed, s1.ItemPhase);
        Assert.False(s1.WhiteBox.IsTicking);

        // Swap in to Neuvillette -> 10s Lasting
        engine.OnKeyDown(Vk1, false, S(0));
        s1 = engine.GetSnapshot(S(0)).Slots[PartySlotIndex.Slot1];
        Assert.Equal(ItemTimerPhase.Lasting, s1.ItemPhase);
        Assert.True(s1.WhiteBox.IsTicking);
        Assert.Equal(TimerVisualState.ItemLasting, s1.WhiteBox.VisualState);
        Assert.Equal(10.0, s1.WhiteBox.RemainingSeconds, 3);

        // Stay on-field 10s -> Expired (WhiteBox hides)
        s1 = engine.GetSnapshot(S(10)).Slots[PartySlotIndex.Slot1];
        Assert.Equal(ItemTimerPhase.Expired, s1.ItemPhase);
        Assert.False(s1.WhiteBox.IsTicking);

        // Swap off-field to Kazuha -> Arming 5s
        engine.OnKeyDown(Vk2, false, S(12));
        s1 = engine.GetSnapshot(S(14)).Slots[PartySlotIndex.Slot1];
        Assert.Equal(ItemTimerPhase.Arming, s1.ItemPhase);
        Assert.True(s1.WhiteBox.IsTicking);
        Assert.Equal(TimerVisualState.ItemArming, s1.WhiteBox.VisualState);
        Assert.Equal(3.0, s1.WhiteBox.RemainingSeconds, 3);

        // Finish 5s off-field -> Armed again (not ticking)
        s1 = engine.GetSnapshot(S(17)).Slots[PartySlotIndex.Slot1];
        Assert.Equal(ItemTimerPhase.Armed, s1.ItemPhase);
        Assert.False(s1.WhiteBox.IsTicking);

        // Swap back in -> Lasting 10s again!
        engine.OnKeyDown(Vk1, false, S(18));
        s1 = engine.GetSnapshot(S(18)).Slots[PartySlotIndex.Slot1];
        Assert.Equal(ItemTimerPhase.Lasting, s1.ItemPhase);
        Assert.Equal(10.0, s1.ItemRemainingSeconds, 3);

        // Early swap-in edge case: off-field only 3s (still Arming), then back on-field -> Expired!
        engine.OnKeyDown(Vk2, false, S(20));
        Assert.Equal(ItemTimerPhase.Arming, engine.GetSnapshot(S(23)).Slots[PartySlotIndex.Slot1].ItemPhase);
        engine.OnKeyDown(Vk1, false, S(23));
        s1 = engine.GetSnapshot(S(23)).Slots[PartySlotIndex.Slot1];
        Assert.Equal(ItemTimerPhase.Expired, s1.ItemPhase);
        Assert.False(s1.WhiteBox.IsTicking);
    }

    [Fact]
    public void WhiteBoxPriority_FallsBackFromItemToEToQ_AndRespectsModeOverrides()
    {
        var neuv = RosterManager.CreateSampleNeuvillette(); // Item -> E (12s) -> Q (18s)
        var engine = CreateDefaultEngine(slot1: neuv);

        engine.OnKeyDown(Vk1, false, S(0)); // Item Lasting 10s
        engine.OnKeyDown(VkE, false, S(1)); // E 12s (ends at t=13)
        engine.OnKeyDown(VkQ, false, S(2)); // Q 18s (ends at t=20)

        // At t=5: Item takes priority over E and Q
        Assert.Equal(WhiteBoxTimerKind.ItemTimer, engine.GetSnapshot(S(5)).Slots[PartySlotIndex.Slot1].WhiteBox.SourceKind);
        // At t=11: Item expired, falls back to E
        Assert.Equal(WhiteBoxTimerKind.SkillE, engine.GetSnapshot(S(11)).Slots[PartySlotIndex.Slot1].WhiteBox.SourceKind);
        // At t=14: E finished, falls back to Q
        Assert.Equal(WhiteBoxTimerKind.BurstQ, engine.GetSnapshot(S(14)).Slots[PartySlotIndex.Slot1].WhiteBox.SourceKind);
        // At t=21: All finished -> Idle
        Assert.False(engine.GetSnapshot(S(21)).Slots[PartySlotIndex.Slot1].WhiteBox.IsTicking);

        // Disabled mode always stays Idle even while timers tick
        neuv.WhiteBoxDisplay.Mode = WhiteBoxDisplayMode.Disabled;
        engine.ConfigureTeam(new Dictionary<PartySlotIndex, CharacterProfile?> { [PartySlotIndex.Slot1] = neuv });
        engine.OnKeyDown(Vk1, false, S(0));
        engine.OnKeyDown(VkE, false, S(0));
        Assert.False(engine.GetSnapshot(S(1)).Slots[PartySlotIndex.Slot1].WhiteBox.IsTicking);
    }

    [Fact]
    public void SkillDuration_LongerThanCooldown_TransitionsCleanlyAndRefreshesOnRecast()
    {
        var furina = new CharacterProfile
        {
            Name = "Furina",
            TapSkillCooldownSeconds = 20.0,
            HasSkillDuration = true,
            SkillDurationSeconds = 30.0,
            SkillMaxCharges = 1
        };

        var engine = CreateDefaultEngine(slot1: furina);
        engine.OnKeyDown(Vk1, false, S(0));
        engine.OnKeyDown(VkE, false, S(0));
        engine.OnKeyUp(VkE, S(0.1));

        // t=10: On CD (10s left) + Duration Active (20s left)
        var s = engine.GetSnapshot(S(10)).Slots[PartySlotIndex.Slot1];
        Assert.True(s.HasSkillDuration);
        Assert.False(s.IsSkillReady);
        Assert.True(s.IsSkillDurationActive);
        Assert.Equal(10.0, s.SkillRemainingSeconds, 3);
        Assert.Equal(20.0, s.SkillDurationRemainingSeconds, 3);

        // t=25: CD Finished (Ready!) + Duration still Active (5s left!)
        s = engine.GetSnapshot(S(25)).Slots[PartySlotIndex.Slot1];
        Assert.True(s.IsSkillReady);
        Assert.True(s.IsSkillDurationActive);
        Assert.Equal(5.0, s.SkillDurationRemainingSeconds, 3);

        // Recast at t=26 -> refreshes duration back to 30s
        engine.OnKeyDown(VkE, false, S(26));
        engine.OnKeyUp(VkE, S(26.1));
        s = engine.GetSnapshot(S(26.1)).Slots[PartySlotIndex.Slot1];
        Assert.False(s.IsSkillReady);
        Assert.True(s.IsSkillDurationActive);
        Assert.Equal(29.9, s.SkillDurationRemainingSeconds, 3);

        // t=60: CD Finished + Duration Expired (Inactive!)
        s = engine.GetSnapshot(S(60)).Slots[PartySlotIndex.Slot1];
        Assert.True(s.IsSkillReady);
        Assert.False(s.IsSkillDurationActive);
    }

    [Fact]
    public void SkillDuration_ShorterThanCooldown_ExpiresWhileStillOnCooldown()
    {
        var fischl = new CharacterProfile
        {
            Name = "Fischl",
            TapSkillCooldownSeconds = 25.0,
            HasSkillDuration = true,
            SkillDurationSeconds = 10.0
        };

        var engine = CreateDefaultEngine(slot1: fischl);
        engine.OnKeyDown(Vk1, false, S(0));
        engine.OnKeyDown(VkE, false, S(0));
        engine.OnKeyUp(VkE, S(0.1));

        var s = engine.GetSnapshot(S(12)).Slots[PartySlotIndex.Slot1];
        Assert.False(s.IsSkillReady);
        Assert.False(s.IsSkillDurationActive);
        Assert.Equal(13.0, s.SkillRemainingSeconds, 3);
    }

    [Fact]
    public void HoldSkillDuration_UsesHoldDurationWhenHeld_AndTapDurationWhenTapped()
    {
        var ch = new CharacterProfile
        {
            Name = "HoldDur",
            TapSkillCooldownSeconds = 5.0,
            HasHoldSkill = true,
            HoldSkillCooldownSeconds = 12.0,
            HoldThresholdSeconds = 0.4,
            HasSkillDuration = true,
            SkillDurationSeconds = 4.0,
            HoldSkillDurationSeconds = 20.0
        };

        var engine = CreateDefaultEngine(slot1: ch);
        engine.OnKeyDown(Vk1, false, S(0));

        // Tap (0.1s)
        engine.OnKeyDown(VkE, false, S(0));
        engine.OnKeyUp(VkE, S(0.1));
        Assert.Equal(4.0, engine.GetSnapshot(S(0.1)).Slots[PartySlotIndex.Slot1].SkillDurationRemainingSeconds, 3);

        // Hold (0.6s) after CD ready
        engine.OnKeyDown(VkE, false, S(10.0));
        engine.OnKeyUp(VkE, S(10.6));
        var s = engine.GetSnapshot(S(10.6)).Slots[PartySlotIndex.Slot1];
        Assert.Equal(12.0, s.SkillRemainingSeconds, 3);
        Assert.Equal(20.0, s.SkillDurationRemainingSeconds, 3);
    }

    [Fact]
    public void BurstDuration_TriggeredByQAndAltSlot_TracksIndependentlyOfCooldown()
    {
        var bennett = new CharacterProfile
        {
            Name = "Bennett",
            BurstCooldownSeconds = 15.0,
            HasBurstDuration = true,
            BurstDurationSeconds = 12.0
        };

        var engine = CreateDefaultEngine(slot1: bennett, enableAltInstantBurst: true);
        engine.OnKeyDown(Vk1, altHeld: true, S(0));

        var s = engine.GetSnapshot(S(5)).Slots[PartySlotIndex.Slot1];
        Assert.True(s.HasBurstDuration);
        Assert.False(s.IsBurstReady);
        Assert.True(s.IsBurstDurationActive);
        Assert.Equal(10.0, s.BurstRemainingSeconds, 3);
        Assert.Equal(7.0, s.BurstDurationRemainingSeconds, 3);

        // At t=13: Q duration expired while Q still on CD (2s left)
        s = engine.GetSnapshot(S(13)).Slots[PartySlotIndex.Slot1];
        Assert.False(s.IsBurstReady);
        Assert.False(s.IsBurstDurationActive);
    }

    [Fact]
    public void SyncDetectedActiveSlot_SeedsWhenNull_AndAllowsImmediateSkillTracking()
    {
        var char2 = new CharacterProfile { Name = "Ineffa", TapSkillCooldownSeconds = 16.0 };
        var engine = CreateDefaultEngine(slot2: char2);

        Assert.Null(engine.ActiveSlot);
        engine.SyncDetectedActiveSlot(PartySlotIndex.Slot2);
        Assert.Equal(PartySlotIndex.Slot2, engine.ActiveSlot);

        // Subsequent detections must not override an already-known active slot.
        engine.SyncDetectedActiveSlot(PartySlotIndex.Slot4);
        Assert.Equal(PartySlotIndex.Slot2, engine.ActiveSlot);

        // E press immediately triggers Slot2 cooldown & white box without needing a 1-4 press first.
        engine.OnKeyDown(VkE, altHeld: false, S(0));
        var s2 = engine.GetSnapshot(S(2)).Slots[PartySlotIndex.Slot2];
        Assert.False(s2.IsSkillReady);
        Assert.True(s2.WhiteBox.IsTicking);
        Assert.Equal(14.0, s2.WhiteBox.RemainingSeconds, 3);
    }

    private static int VkAltTest(int vk) => vk;
}
