using GenshinOverlay.Core.Models;

namespace GenshinOverlay.Core.Config;

public sealed class CombatKeybindSettings
{
    public const int DefaultSlot1Key = 0x31; // '1'
    public const int DefaultSlot2Key = 0x32; // '2'
    public const int DefaultSlot3Key = 0x33; // '3'
    public const int DefaultSlot4Key = 0x34; // '4'
    public const int DefaultSkillEKey = 0x45; // 'E'
    public const int DefaultBurstQKey = 0x51; // 'Q'

    public int Slot1Key { get; set; } = DefaultSlot1Key;
    public int Slot2Key { get; set; } = DefaultSlot2Key;
    public int Slot3Key { get; set; } = DefaultSlot3Key;
    public int Slot4Key { get; set; } = DefaultSlot4Key;
    public int SkillEKey { get; set; } = DefaultSkillEKey;
    public int BurstQKey { get; set; } = DefaultBurstQKey;
    public bool EnableAltSlotInstantBurst { get; set; } = true;

    public int GetSlotKey(PartySlotIndex slot) => slot switch
    {
        PartySlotIndex.Slot1 => Slot1Key,
        PartySlotIndex.Slot2 => Slot2Key,
        PartySlotIndex.Slot3 => Slot3Key,
        PartySlotIndex.Slot4 => Slot4Key,
        _ => throw new ArgumentOutOfRangeException(nameof(slot), slot, "Invalid party slot index.")
    };

    public void SetSlotKey(PartySlotIndex slot, int virtualKey)
    {
        if (!IsValidKey(virtualKey))
        {
            throw new ArgumentException("Key must be a non-modifier virtual key.", nameof(virtualKey));
        }

        switch (slot)
        {
            case PartySlotIndex.Slot1: Slot1Key = virtualKey; break;
            case PartySlotIndex.Slot2: Slot2Key = virtualKey; break;
            case PartySlotIndex.Slot3: Slot3Key = virtualKey; break;
            case PartySlotIndex.Slot4: Slot4Key = virtualKey; break;
            default: throw new ArgumentOutOfRangeException(nameof(slot), slot, "Invalid party slot index.");
        }
    }

    public void ResetToDefaults()
    {
        Slot1Key = DefaultSlot1Key;
        Slot2Key = DefaultSlot2Key;
        Slot3Key = DefaultSlot3Key;
        Slot4Key = DefaultSlot4Key;
        SkillEKey = DefaultSkillEKey;
        BurstQKey = DefaultBurstQKey;
        EnableAltSlotInstantBurst = true;
    }

    public void Normalize()
    {
        Slot1Key = IsValidKey(Slot1Key) ? Slot1Key : DefaultSlot1Key;
        Slot2Key = IsValidKey(Slot2Key) ? Slot2Key : DefaultSlot2Key;
        Slot3Key = IsValidKey(Slot3Key) ? Slot3Key : DefaultSlot3Key;
        Slot4Key = IsValidKey(Slot4Key) ? Slot4Key : DefaultSlot4Key;
        SkillEKey = IsValidKey(SkillEKey) ? SkillEKey : DefaultSkillEKey;
        BurstQKey = IsValidKey(BurstQKey) ? BurstQKey : DefaultBurstQKey;
    }

    public static bool IsValidKey(int vk) => vk > 0 && !HotkeyConfig.IsModifierVirtualKey(vk);
}
