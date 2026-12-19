using GenshinOverlay.Core.Config;
using GenshinOverlay.Core.Models;

namespace GenshinOverlay.Tests;

public class CombatKeybindSettingsTests
{
    [Fact]
    public void Defaults_MatchGenshinStandardBindings()
    {
        var kb = new CombatKeybindSettings();
        Assert.Equal(0x31, kb.GetSlotKey(PartySlotIndex.Slot1));
        Assert.Equal(0x32, kb.GetSlotKey(PartySlotIndex.Slot2));
        Assert.Equal(0x33, kb.GetSlotKey(PartySlotIndex.Slot3));
        Assert.Equal(0x34, kb.GetSlotKey(PartySlotIndex.Slot4));
        Assert.Equal(0x45, kb.SkillEKey);
        Assert.Equal(0x51, kb.BurstQKey);
        Assert.True(kb.EnableAltSlotInstantBurst);
    }

    [Fact]
    public void SetSlotKey_RejectsModifierAndZero_AcceptsNormalKey()
    {
        var kb = new CombatKeybindSettings();
        Assert.Throws<ArgumentException>(() => kb.SetSlotKey(PartySlotIndex.Slot1, 0x10)); // Shift
        Assert.Throws<ArgumentException>(() => kb.SetSlotKey(PartySlotIndex.Slot2, 0));

        kb.SetSlotKey(PartySlotIndex.Slot1, 0x70); // F1
        Assert.Equal(0x70, kb.Slot1Key);
    }

    [Fact]
    public void NormalizeAndReset_RestoreDefaultsForInvalidKeys()
    {
        var kb = new CombatKeybindSettings
        {
            Slot1Key = 0,
            Slot2Key = 0x11, // Control
            SkillEKey = -1,
            BurstQKey = 0x52, // R (valid)
            EnableAltSlotInstantBurst = false
        };

        kb.Normalize();
        Assert.Equal(CombatKeybindSettings.DefaultSlot1Key, kb.Slot1Key);
        Assert.Equal(CombatKeybindSettings.DefaultSlot2Key, kb.Slot2Key);
        Assert.Equal(CombatKeybindSettings.DefaultSkillEKey, kb.SkillEKey);
        Assert.Equal(0x52, kb.BurstQKey);

        kb.ResetToDefaults();
        Assert.Equal(CombatKeybindSettings.DefaultBurstQKey, kb.BurstQKey);
        Assert.True(kb.EnableAltSlotInstantBurst);
    }
}
