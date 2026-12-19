using GenshinOverlay.Core.Config;
using GenshinOverlay.Core.Models;

namespace GenshinOverlay.Core.Combat;

public enum ItemTimerPhase
{
    Disabled,
    Armed,
    Lasting,
    Arming,
    Expired
}

public enum TimerVisualState
{
    Idle,
    SkillCooldown,
    BurstCooldown,
    ItemLasting,
    ItemArming
}

public sealed record WhiteBoxTimerReadout(
    bool IsTicking,
    WhiteBoxTimerKind? SourceKind,
    TimerVisualState VisualState,
    string PhaseLabel,
    double RemainingSeconds,
    double TotalSeconds)
{
    public static readonly WhiteBoxTimerReadout Idle = new(
        IsTicking: false,
        SourceKind: null,
        VisualState: TimerVisualState.Idle,
        PhaseLabel: string.Empty,
        RemainingSeconds: 0.0,
        TotalSeconds: 0.0);
}

public sealed record SlotTimerSnapshot(
    PartySlotIndex Slot,
    string? CharacterId,
    string? CharacterName,
    bool IsActiveOnField,
    int CurrentSkillCharges,
    int MaxSkillCharges,
    bool IsSkillReady,
    bool IsSkillRecharging,
    double SkillRemainingSeconds,
    double SkillTotalSeconds,
    bool IsBurstReady,
    double BurstRemainingSeconds,
    double BurstTotalSeconds,
    ItemTimerPhase ItemPhase,
    string? ItemName,
    double ItemRemainingSeconds,
    double ItemTotalSeconds,
    WhiteBoxTimerReadout WhiteBox);

public sealed record CombatEngineSnapshot(
    PartySlotIndex? ActiveSlot,
    IReadOnlyDictionary<PartySlotIndex, SlotTimerSnapshot> Slots);
