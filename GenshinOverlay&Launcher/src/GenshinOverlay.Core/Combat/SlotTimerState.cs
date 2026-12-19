using GenshinOverlay.Core.Config;
using GenshinOverlay.Core.Models;

namespace GenshinOverlay.Core.Combat;

internal sealed class SlotTimerState
{
    private const double Epsilon = 1e-6;

    private readonly Queue<double> _pendingRecharges = new();

    public CharacterProfile? Profile { get; private set; }
    public int MaxCharges { get; private set; } = 1;
    public int CurrentCharges { get; private set; } = 1;
    public double RechargeRemaining { get; private set; }
    public double RechargeTotal { get; private set; }

    public double BurstRemaining { get; private set; }
    public double BurstTotal { get; private set; }

    public double SkillDurationRemaining { get; private set; }
    public double SkillDurationTotal { get; private set; }
    public double BurstDurationRemaining { get; private set; }
    public double BurstDurationTotal { get; private set; }

    public ItemTimerPhase ItemPhase { get; private set; } = ItemTimerPhase.Disabled;
    public double ItemRemaining { get; private set; }
    public double ItemTotal { get; private set; }

    public bool IsSkillRecharging => RechargeRemaining > Epsilon;

    public void SetProfile(CharacterProfile? profile)
    {
        Profile = profile?.Clone();
        Profile?.Normalize();
        ResetTimers();
    }

    public void ResetTimers()
    {
        _pendingRecharges.Clear();
        MaxCharges = Profile is null ? 1 : Math.Max(1, Profile.SkillMaxCharges);
        CurrentCharges = MaxCharges;
        RechargeRemaining = 0.0;
        RechargeTotal = 0.0;

        BurstRemaining = 0.0;
        BurstTotal = 0.0;
        SkillDurationRemaining = 0.0;
        SkillDurationTotal = 0.0;
        BurstDurationRemaining = 0.0;
        BurstDurationTotal = 0.0;

        if (Profile?.ItemTimer.Enabled == true)
        {
            ItemPhase = ItemTimerPhase.Armed;
            ItemRemaining = 0.0;
            ItemTotal = 0.0;
        }
        else
        {
            ItemPhase = ItemTimerPhase.Disabled;
            ItemRemaining = 0.0;
            ItemTotal = 0.0;
        }
    }

    public void TriggerSkill(double cooldownSeconds, double durationSeconds = 0.0)
    {
        if (Profile is null)
        {
            return;
        }

        if (cooldownSeconds > Epsilon && CurrentCharges <= 0)
        {
            return;
        }

        if (cooldownSeconds > Epsilon)
        {
            CurrentCharges--;

            if (!IsSkillRecharging)
            {
                RechargeRemaining = cooldownSeconds;
                RechargeTotal = cooldownSeconds;
            }
            else
            {
                _pendingRecharges.Enqueue(cooldownSeconds);
            }
        }

        if (durationSeconds > Epsilon)
        {
            SkillDurationRemaining = durationSeconds;
            SkillDurationTotal = durationSeconds;
        }
    }

    public void TriggerBurst()
    {
        if (Profile is null || BurstRemaining > Epsilon)
        {
            return;
        }

        if (Profile.BurstCooldownSeconds > Epsilon)
        {
            BurstRemaining = Profile.BurstCooldownSeconds;
            BurstTotal = Profile.BurstCooldownSeconds;
        }

        if (Profile.HasBurstDuration && Profile.BurstDurationSeconds > Epsilon)
        {
            BurstDurationRemaining = Profile.BurstDurationSeconds;
            BurstDurationTotal = Profile.BurstDurationSeconds;
        }
    }

    public void OnSwapIn()
    {
        if (Profile?.ItemTimer.Enabled != true)
        {
            return;
        }

        if (ItemPhase == ItemTimerPhase.Armed)
        {
            if (Profile.ItemTimer.OnFieldLastingSeconds > Epsilon)
            {
                ItemPhase = ItemTimerPhase.Lasting;
                ItemRemaining = Profile.ItemTimer.OnFieldLastingSeconds;
                ItemTotal = Profile.ItemTimer.OnFieldLastingSeconds;
            }
            else
            {
                ItemPhase = ItemTimerPhase.Expired;
                ItemRemaining = 0.0;
                ItemTotal = 0.0;
            }
        }
        else if (ItemPhase == ItemTimerPhase.Arming)
        {
            // Returned on-field before finishing off-field arming duration.
            ItemPhase = ItemTimerPhase.Expired;
            ItemRemaining = 0.0;
            ItemTotal = 0.0;
        }
    }

    public void OnSwapOut()
    {
        if (Profile?.ItemTimer.Enabled != true)
        {
            return;
        }

        if (Profile.ItemTimer.OffFieldArmSeconds > Epsilon)
        {
            ItemPhase = ItemTimerPhase.Arming;
            ItemRemaining = Profile.ItemTimer.OffFieldArmSeconds;
            ItemTotal = Profile.ItemTimer.OffFieldArmSeconds;
        }
        else
        {
            ItemPhase = ItemTimerPhase.Armed;
            ItemRemaining = 0.0;
            ItemTotal = 0.0;
        }
    }

    public void Advance(double deltaSeconds)
    {
        if (deltaSeconds <= 0.0)
        {
            return;
        }

        AdvanceSkillRecharge(deltaSeconds);
        AdvanceBurst(deltaSeconds);
        AdvanceSkillDuration(deltaSeconds);
        AdvanceBurstDuration(deltaSeconds);
        AdvanceItem(deltaSeconds);
    }

    public SlotTimerSnapshot ToSnapshot(PartySlotIndex slot, bool isActiveOnField)
    {
        var skillRecharging = IsSkillRecharging;
        var whiteBox = ResolveWhiteBox(skillRecharging);
        var hasSkillDur = Profile?.HasSkillDuration == true &&
                          (Profile.SkillDurationSeconds > Epsilon ||
                           (Profile.HasHoldSkill && Profile.HoldSkillDurationSeconds > Epsilon));
        var hasBurstDur = Profile?.HasBurstDuration == true && Profile.BurstDurationSeconds > Epsilon;
        var skillDurActive = SkillDurationRemaining > Epsilon;
        var burstDurActive = BurstDurationRemaining > Epsilon;

        return new SlotTimerSnapshot(
            Slot: slot,
            CharacterId: Profile?.Id,
            CharacterName: Profile?.Name,
            IsActiveOnField: isActiveOnField,
            CurrentSkillCharges: CurrentCharges,
            MaxSkillCharges: MaxCharges,
            IsSkillReady: CurrentCharges > 0,
            IsSkillRecharging: skillRecharging,
            SkillRemainingSeconds: skillRecharging ? RechargeRemaining : 0.0,
            SkillTotalSeconds: skillRecharging ? RechargeTotal : 0.0,
            IsBurstReady: BurstRemaining <= Epsilon,
            BurstRemainingSeconds: BurstRemaining > Epsilon ? BurstRemaining : 0.0,
            BurstTotalSeconds: BurstRemaining > Epsilon ? BurstTotal : 0.0,
            ItemPhase: ItemPhase,
            ItemName: Profile?.ItemTimer.Enabled == true && !string.IsNullOrWhiteSpace(Profile.ItemTimer.Name)
                ? Profile.ItemTimer.Name
                : null,
            ItemRemainingSeconds: ItemRemaining > Epsilon ? ItemRemaining : 0.0,
            ItemTotalSeconds: ItemRemaining > Epsilon ? ItemTotal : 0.0,
            WhiteBox: whiteBox,
            HasSkillDuration: hasSkillDur,
            IsSkillDurationActive: skillDurActive,
            SkillDurationRemainingSeconds: skillDurActive ? SkillDurationRemaining : 0.0,
            SkillDurationTotalSeconds: skillDurActive ? SkillDurationTotal : 0.0,
            HasBurstDuration: hasBurstDur,
            IsBurstDurationActive: burstDurActive,
            BurstDurationRemainingSeconds: burstDurActive ? BurstDurationRemaining : 0.0,
            BurstDurationTotalSeconds: burstDurActive ? BurstDurationTotal : 0.0);
    }

    private void AdvanceSkillRecharge(double deltaSeconds)
    {
        if (!IsSkillRecharging)
        {
            return;
        }

        var remainingDelta = deltaSeconds;
        while (remainingDelta > 0.0 && IsSkillRecharging)
        {
            if (remainingDelta + Epsilon < RechargeRemaining)
            {
                RechargeRemaining -= remainingDelta;
                remainingDelta = 0.0;
                break;
            }

            remainingDelta = Math.Max(0.0, remainingDelta - RechargeRemaining);
            CurrentCharges = Math.Min(MaxCharges, CurrentCharges + 1);

            if (_pendingRecharges.Count > 0)
            {
                var nextCd = _pendingRecharges.Dequeue();
                RechargeTotal = nextCd;
                RechargeRemaining = nextCd;
            }
            else
            {
                RechargeRemaining = 0.0;
                RechargeTotal = 0.0;
                break;
            }
        }
    }

    private void AdvanceBurst(double deltaSeconds)
    {
        if (BurstRemaining <= Epsilon)
        {
            BurstRemaining = 0.0;
            BurstTotal = 0.0;
            return;
        }

        BurstRemaining -= deltaSeconds;
        if (BurstRemaining <= Epsilon)
        {
            BurstRemaining = 0.0;
            BurstTotal = 0.0;
        }
    }

    private void AdvanceSkillDuration(double deltaSeconds)
    {
        if (SkillDurationRemaining <= Epsilon)
        {
            SkillDurationRemaining = 0.0;
            SkillDurationTotal = 0.0;
            return;
        }

        SkillDurationRemaining -= deltaSeconds;
        if (SkillDurationRemaining <= Epsilon)
        {
            SkillDurationRemaining = 0.0;
            SkillDurationTotal = 0.0;
        }
    }

    private void AdvanceBurstDuration(double deltaSeconds)
    {
        if (BurstDurationRemaining <= Epsilon)
        {
            BurstDurationRemaining = 0.0;
            BurstDurationTotal = 0.0;
            return;
        }

        BurstDurationRemaining -= deltaSeconds;
        if (BurstDurationRemaining <= Epsilon)
        {
            BurstDurationRemaining = 0.0;
            BurstDurationTotal = 0.0;
        }
    }

    private void AdvanceItem(double deltaSeconds)
    {
        if (ItemPhase is not (ItemTimerPhase.Lasting or ItemTimerPhase.Arming))
        {
            return;
        }

        ItemRemaining -= deltaSeconds;
        if (ItemRemaining <= Epsilon)
        {
            ItemRemaining = 0.0;
            ItemTotal = 0.0;
            ItemPhase = ItemPhase == ItemTimerPhase.Lasting
                ? ItemTimerPhase.Expired
                : ItemTimerPhase.Armed;
        }
    }

    private WhiteBoxTimerReadout ResolveWhiteBox(bool skillRecharging)
    {
        if (Profile is null)
        {
            return WhiteBoxTimerReadout.Idle;
        }

        var order = Profile.WhiteBoxDisplay.GetEffectiveOrder();
        foreach (var kind in order)
        {
            switch (kind)
            {
                case WhiteBoxTimerKind.ItemTimer:
                    if (ItemPhase == ItemTimerPhase.Lasting && ItemRemaining > Epsilon)
                    {
                        return new WhiteBoxTimerReadout(
                            IsTicking: true,
                            SourceKind: WhiteBoxTimerKind.ItemTimer,
                            VisualState: TimerVisualState.ItemLasting,
                            PhaseLabel: string.IsNullOrWhiteSpace(Profile.ItemTimer.Name) ? "Active" : Profile.ItemTimer.Name,
                            RemainingSeconds: ItemRemaining,
                            TotalSeconds: ItemTotal);
                    }

                    if (ItemPhase == ItemTimerPhase.Arming && ItemRemaining > Epsilon)
                    {
                        return new WhiteBoxTimerReadout(
                            IsTicking: true,
                            SourceKind: WhiteBoxTimerKind.ItemTimer,
                            VisualState: TimerVisualState.ItemArming,
                            PhaseLabel: "Arming",
                            RemainingSeconds: ItemRemaining,
                            TotalSeconds: ItemTotal);
                    }
                    break;

                case WhiteBoxTimerKind.SkillE:
                    if (skillRecharging)
                    {
                        return new WhiteBoxTimerReadout(
                            IsTicking: true,
                            SourceKind: WhiteBoxTimerKind.SkillE,
                            VisualState: TimerVisualState.SkillCooldown,
                            PhaseLabel: "E",
                            RemainingSeconds: RechargeRemaining,
                            TotalSeconds: RechargeTotal);
                    }
                    break;

                case WhiteBoxTimerKind.BurstQ:
                    if (BurstRemaining > Epsilon)
                    {
                        return new WhiteBoxTimerReadout(
                            IsTicking: true,
                            SourceKind: WhiteBoxTimerKind.BurstQ,
                            VisualState: TimerVisualState.BurstCooldown,
                            PhaseLabel: "Q",
                            RemainingSeconds: BurstRemaining,
                            TotalSeconds: BurstTotal);
                    }
                    break;
            }
        }

        return WhiteBoxTimerReadout.Idle;
    }
}
