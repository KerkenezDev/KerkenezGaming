using GenshinOverlay.Core.Config;
using GenshinOverlay.Core.Models;

namespace GenshinOverlay.Core.Combat;

/// <summary>
/// Deterministic combat input and cooldown/item timer state machine driven by
/// explicit timestamps for exact unit-testability.
/// </summary>
public sealed class CombatTimerEngine
{
    private static readonly PartySlotIndex[] AllSlots =
    [
        PartySlotIndex.Slot1,
        PartySlotIndex.Slot2,
        PartySlotIndex.Slot3,
        PartySlotIndex.Slot4
    ];

    private readonly Dictionary<PartySlotIndex, SlotTimerState> _slots = AllSlots.ToDictionary(s => s, _ => new SlotTimerState());
    private CombatKeybindSettings _keybinds = new();

    private bool _skillKeyHeld;
    private TimeSpan _skillKeyDownAt;
    private PartySlotIndex? _skillKeyDownSlot;

    private bool _hasTicked;
    private TimeSpan _lastTickAt;

    public PartySlotIndex? ActiveSlot { get; private set; }

    public void UpdateKeybinds(CombatKeybindSettings keybinds)
    {
        ArgumentNullException.ThrowIfNull(keybinds);
        var copy = new CombatKeybindSettings
        {
            Slot1Key = keybinds.Slot1Key,
            Slot2Key = keybinds.Slot2Key,
            Slot3Key = keybinds.Slot3Key,
            Slot4Key = keybinds.Slot4Key,
            SkillEKey = keybinds.SkillEKey,
            BurstQKey = keybinds.BurstQKey,
            EnableAltSlotInstantBurst = keybinds.EnableAltSlotInstantBurst
        };
        copy.Normalize();
        _keybinds = copy;
    }

    public void ConfigureTeam(IReadOnlyDictionary<PartySlotIndex, CharacterProfile?> slotProfiles)
    {
        ArgumentNullException.ThrowIfNull(slotProfiles);

        foreach (var slot in AllSlots)
        {
            slotProfiles.TryGetValue(slot, out var profile);
            _slots[slot].SetProfile(profile);
        }

        ActiveSlot = null;
        ClearHeldKeys();
        _hasTicked = false;
        _lastTickAt = TimeSpan.Zero;
    }

    public void ResetAllTimers()
    {
        foreach (var state in _slots.Values)
        {
            state.ResetTimers();
        }

        ActiveSlot = null;
        ClearHeldKeys();
        _hasTicked = false;
        _lastTickAt = TimeSpan.Zero;
    }

    public void ClearHeldKeys()
    {
        _skillKeyHeld = false;
        _skillKeyDownSlot = null;
        _skillKeyDownAt = TimeSpan.Zero;
    }

    public void SetActiveSlot(PartySlotIndex slot, TimeSpan now)
    {
        AdvanceClock(now);

        if (ActiveSlot == slot)
        {
            return;
        }

        if (ActiveSlot is PartySlotIndex previous)
        {
            _slots[previous].OnSwapOut();
        }

        ClearHeldKeys();
        ActiveSlot = slot;
        _slots[slot].OnSwapIn();
    }

    /// <summary>
    /// Seeds ActiveSlot from HUD detection when no slot key (1-4) has been pressed yet,
    /// so E/Q presses immediately track cooldowns right after launching or switching teams.
    /// </summary>
    public void SyncDetectedActiveSlot(PartySlotIndex? detectedSlot)
    {
        if (ActiveSlot is null && detectedSlot is PartySlotIndex slot)
        {
            ActiveSlot = slot;
        }
    }

    public void OnKeyDown(int virtualKey, bool altHeld, TimeSpan now)
    {
        AdvanceClock(now);

        if (TryMapSlotKey(virtualKey, out var targetSlot))
        {
            SetActiveSlot(targetSlot, now);

            if (altHeld && _keybinds.EnableAltSlotInstantBurst)
            {
                _slots[targetSlot].TriggerBurst();
            }

            return;
        }

        if (virtualKey == _keybinds.SkillEKey)
        {
            if (ActiveSlot is not PartySlotIndex active || _skillKeyHeld)
            {
                return;
            }

            var slotState = _slots[active];
            var profile = slotState.Profile;
            if (profile is null)
            {
                return;
            }

            _skillKeyHeld = true;
            if (!profile.HasHoldSkill)
            {
                var dur = profile.HasSkillDuration ? profile.SkillDurationSeconds : 0.0;
                slotState.TriggerSkill(profile.TapSkillCooldownSeconds, dur);
                _skillKeyDownSlot = null;
            }
            else
            {
                _skillKeyDownAt = now;
                _skillKeyDownSlot = active;
            }

            return;
        }

        if (virtualKey == _keybinds.BurstQKey)
        {
            if (ActiveSlot is PartySlotIndex active)
            {
                _slots[active].TriggerBurst();
            }
        }
    }

    public void OnKeyUp(int virtualKey, TimeSpan now)
    {
        AdvanceClock(now);

        if (virtualKey != _keybinds.SkillEKey || !_skillKeyHeld)
        {
            return;
        }

        var downSlot = _skillKeyDownSlot;
        var downAt = _skillKeyDownAt;
        ClearHeldKeys();

        if (downSlot is not PartySlotIndex slot || slot != ActiveSlot)
        {
            return;
        }

        var slotState = _slots[slot];
        var profile = slotState.Profile;
        if (profile is null || !profile.HasHoldSkill)
        {
            return;
        }

        var heldSeconds = Math.Max(0.0, (now - downAt).TotalSeconds);
        var isHold = heldSeconds >= profile.HoldThresholdSeconds;
        var cooldown = isHold
            ? profile.HoldSkillCooldownSeconds
            : profile.TapSkillCooldownSeconds;
        var duration = !profile.HasSkillDuration
            ? 0.0
            : isHold && profile.HoldSkillDurationSeconds > 0.0
                ? profile.HoldSkillDurationSeconds
                : profile.SkillDurationSeconds;
        slotState.TriggerSkill(cooldown, duration);
    }

    public void Tick(TimeSpan now) => AdvanceClock(now);

    public CombatEngineSnapshot GetSnapshot(TimeSpan now)
    {
        AdvanceClock(now);

        var dict = new Dictionary<PartySlotIndex, SlotTimerSnapshot>(4);
        foreach (var slot in AllSlots)
        {
            dict[slot] = _slots[slot].ToSnapshot(slot, isActiveOnField: ActiveSlot == slot);
        }

        return new CombatEngineSnapshot(ActiveSlot, dict);
    }

    private void AdvanceClock(TimeSpan now)
    {
        if (!_hasTicked)
        {
            _hasTicked = true;
            _lastTickAt = now;
            return;
        }

        var delta = (now - _lastTickAt).TotalSeconds;
        if (delta <= 0.0)
        {
            return;
        }

        _lastTickAt = now;
        foreach (var state in _slots.Values)
        {
            state.Advance(delta);
        }
    }

    private bool TryMapSlotKey(int vk, out PartySlotIndex slot)
    {
        if (vk == _keybinds.Slot1Key) { slot = PartySlotIndex.Slot1; return true; }
        if (vk == _keybinds.Slot2Key) { slot = PartySlotIndex.Slot2; return true; }
        if (vk == _keybinds.Slot3Key) { slot = PartySlotIndex.Slot3; return true; }
        if (vk == _keybinds.Slot4Key) { slot = PartySlotIndex.Slot4; return true; }

        slot = default;
        return false;
    }
}
