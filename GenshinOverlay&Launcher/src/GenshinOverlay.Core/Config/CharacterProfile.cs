namespace GenshinOverlay.Core.Config;

public enum WhiteBoxTimerKind
{
    ItemTimer,
    SkillE,
    BurstQ
}

public enum WhiteBoxDisplayMode
{
    PriorityOrder,
    ItemTimerOnly,
    SkillEOnly,
    BurstQOnly,
    Disabled
}

public sealed class ItemPassiveTimerConfig
{
    public bool Enabled { get; set; }
    public string Name { get; set; } = string.Empty;
    public double OffFieldArmSeconds { get; set; } = 5.0;
    public double OnFieldLastingSeconds { get; set; } = 10.0;

    public ItemPassiveTimerConfig Clone() => new()
    {
        Enabled = Enabled,
        Name = Name,
        OffFieldArmSeconds = OffFieldArmSeconds,
        OnFieldLastingSeconds = OnFieldLastingSeconds
    };

    public void Normalize()
    {
        Name = Name?.Trim() ?? string.Empty;
        OffFieldArmSeconds = ClampNonNegative(OffFieldArmSeconds, 5.0);
        OnFieldLastingSeconds = ClampNonNegative(OnFieldLastingSeconds, 10.0);
    }

    private static double ClampNonNegative(double value, double fallback) =>
        double.IsFinite(value) ? Math.Max(0.0, value) : fallback;
}

public sealed class WhiteBoxDisplayPreference
{
    private static readonly WhiteBoxTimerKind[] DefaultOrder =
    [
        WhiteBoxTimerKind.ItemTimer,
        WhiteBoxTimerKind.SkillE,
        WhiteBoxTimerKind.BurstQ
    ];

    public WhiteBoxDisplayMode Mode { get; set; } = WhiteBoxDisplayMode.PriorityOrder;

    public List<WhiteBoxTimerKind> PriorityOrder { get; set; } = [.. DefaultOrder];

    public WhiteBoxDisplayPreference Clone() => new()
    {
        Mode = Mode,
        PriorityOrder = [.. PriorityOrder]
    };

    public void Normalize()
    {
        var seen = new HashSet<WhiteBoxTimerKind>();
        var normalized = new List<WhiteBoxTimerKind>(3);

        if (PriorityOrder is not null)
        {
            foreach (var kind in PriorityOrder)
            {
                if (Enum.IsDefined(kind) && seen.Add(kind))
                {
                    normalized.Add(kind);
                }
            }
        }

        foreach (var kind in DefaultOrder)
        {
            if (seen.Add(kind))
            {
                normalized.Add(kind);
            }
        }

        PriorityOrder = normalized;

        if (!Enum.IsDefined(Mode))
        {
            Mode = WhiteBoxDisplayMode.PriorityOrder;
        }
    }

    public IReadOnlyList<WhiteBoxTimerKind> GetEffectiveOrder()
    {
        Normalize();
        return Mode switch
        {
            WhiteBoxDisplayMode.PriorityOrder => PriorityOrder,
            WhiteBoxDisplayMode.ItemTimerOnly => [WhiteBoxTimerKind.ItemTimer],
            WhiteBoxDisplayMode.SkillEOnly => [WhiteBoxTimerKind.SkillE],
            WhiteBoxDisplayMode.BurstQOnly => [WhiteBoxTimerKind.BurstQ],
            WhiteBoxDisplayMode.Disabled => [],
            _ => PriorityOrder
        };
    }
}

public sealed class CharacterProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public double TapSkillCooldownSeconds { get; set; } = 10.0;
    public bool HasSkillDuration { get; set; }
    public double SkillDurationSeconds { get; set; }
    public bool HasHoldSkill { get; set; }
    public double HoldSkillCooldownSeconds { get; set; } = 15.0;
    public double HoldSkillDurationSeconds { get; set; }
    public double HoldThresholdSeconds { get; set; } = 0.45;
    public int SkillMaxCharges { get; set; } = 1;
    public double BurstCooldownSeconds { get; set; } = 15.0;
    public bool HasBurstDuration { get; set; }
    public double BurstDurationSeconds { get; set; }
    public ItemPassiveTimerConfig ItemTimer { get; set; } = new();
    public WhiteBoxDisplayPreference WhiteBoxDisplay { get; set; } = new();

    public CharacterProfile Clone(string? newId = null, string? newName = null) => new()
    {
        Id = newId ?? Id,
        Name = newName ?? Name,
        TapSkillCooldownSeconds = TapSkillCooldownSeconds,
        HasSkillDuration = HasSkillDuration,
        SkillDurationSeconds = SkillDurationSeconds,
        HasHoldSkill = HasHoldSkill,
        HoldSkillCooldownSeconds = HoldSkillCooldownSeconds,
        HoldSkillDurationSeconds = HoldSkillDurationSeconds,
        HoldThresholdSeconds = HoldThresholdSeconds,
        SkillMaxCharges = SkillMaxCharges,
        BurstCooldownSeconds = BurstCooldownSeconds,
        HasBurstDuration = HasBurstDuration,
        BurstDurationSeconds = BurstDurationSeconds,
        ItemTimer = (ItemTimer ?? new ItemPassiveTimerConfig()).Clone(),
        WhiteBoxDisplay = (WhiteBoxDisplay ?? new WhiteBoxDisplayPreference()).Clone()
    };

    public void Normalize()
    {
        if (string.IsNullOrWhiteSpace(Id))
        {
            Id = Guid.NewGuid().ToString("N");
        }

        Name = Name?.Trim() ?? string.Empty;
        TapSkillCooldownSeconds = ClampNonNegative(TapSkillCooldownSeconds, 10.0);
        SkillDurationSeconds = ClampNonNegative(SkillDurationSeconds, 0.0);
        HoldSkillCooldownSeconds = ClampNonNegative(HoldSkillCooldownSeconds, 15.0);
        HoldSkillDurationSeconds = ClampNonNegative(HoldSkillDurationSeconds, 0.0);
        HoldThresholdSeconds = double.IsFinite(HoldThresholdSeconds)
            ? Math.Max(0.05, HoldThresholdSeconds)
            : 0.45;
        SkillMaxCharges = Math.Max(1, SkillMaxCharges);
        BurstCooldownSeconds = ClampNonNegative(BurstCooldownSeconds, 15.0);
        BurstDurationSeconds = ClampNonNegative(BurstDurationSeconds, 0.0);

        ItemTimer ??= new ItemPassiveTimerConfig();
        ItemTimer.Normalize();

        WhiteBoxDisplay ??= new WhiteBoxDisplayPreference();
        WhiteBoxDisplay.Normalize();
    }

    private static double ClampNonNegative(double value, double fallback) =>
        double.IsFinite(value) ? Math.Max(0.0, value) : fallback;
}
