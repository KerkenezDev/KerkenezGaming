namespace GenshinOverlay.Core.Config;

public enum MacroMode
{
    ToggleRepeat,
    HoldRepeat,
    SimpleSequence
}

public enum MacroIndicatorCorner
{
    None,
    BottomLeft,
    BottomRight,
    TopLeft,
    TopRight
}

public sealed class MacroSequenceStep
{
    public int VirtualKey { get; set; } = 0x46; // 'F'
    public int DelayAfterMs { get; set; } = 120;

    public MacroSequenceStep Clone() => new()
    {
        VirtualKey = VirtualKey,
        DelayAfterMs = DelayAfterMs
    };

    public void Normalize()
    {
        if (VirtualKey <= 0 || HotkeyConfig.IsModifierVirtualKey(VirtualKey))
        {
            VirtualKey = 0x46;
        }

        DelayAfterMs = Math.Clamp(DelayAfterMs, 15, 10000);
    }
}

public sealed class MacroDefinition
{
    public const string DefaultIndicatorColorHex = "#00FF00";

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "New Macro";
    public bool Enabled { get; set; } = true;
    public MacroMode Mode { get; set; } = MacroMode.ToggleRepeat;
    public HotkeyModifiers TriggerModifiers { get; set; } = HotkeyModifiers.Alt;
    public int TriggerVirtualKey { get; set; } = 0x46; // 'F'
    public int TargetVirtualKey { get; set; } = 0x46;  // 'F'
    public int IntervalMs { get; set; } = 200;
    public int JitterMs { get; set; } = 25;
    public MacroIndicatorCorner IndicatorCorner { get; set; } = MacroIndicatorCorner.None;
    public string IndicatorColorHex { get; set; } = DefaultIndicatorColorHex;
    public List<MacroSequenceStep> SequenceSteps { get; set; } = [];

    public MacroDefinition Clone(string? newId = null, string? newName = null) => new()
    {
        Id = newId ?? Id,
        Name = newName ?? Name,
        Enabled = Enabled,
        Mode = Mode,
        TriggerModifiers = TriggerModifiers,
        TriggerVirtualKey = TriggerVirtualKey,
        TargetVirtualKey = TargetVirtualKey,
        IntervalMs = IntervalMs,
        JitterMs = JitterMs,
        IndicatorCorner = IndicatorCorner,
        IndicatorColorHex = IndicatorColorHex,
        SequenceSteps = (SequenceSteps ?? []).Select(s => s.Clone()).ToList()
    };

    public void Normalize()
    {
        if (string.IsNullOrWhiteSpace(Id))
        {
            Id = Guid.NewGuid().ToString("N");
        }

        Name = string.IsNullOrWhiteSpace(Name) ? "New Macro" : Name.Trim();

        if (!Enum.IsDefined(Mode))
        {
            Mode = MacroMode.ToggleRepeat;
        }

        if (!Enum.IsDefined(IndicatorCorner))
        {
            IndicatorCorner = MacroIndicatorCorner.None;
        }

        IndicatorColorHex = OverlaySettings.NormalizeHexColor(IndicatorColorHex, DefaultIndicatorColorHex);

        if (TriggerVirtualKey <= 0 || HotkeyConfig.IsModifierVirtualKey(TriggerVirtualKey))
        {
            TriggerVirtualKey = 0x46;
        }

        if (TargetVirtualKey <= 0 || HotkeyConfig.IsModifierVirtualKey(TargetVirtualKey))
        {
            TargetVirtualKey = 0x46;
        }

        IntervalMs = Math.Clamp(IntervalMs, 20, 10000);
        JitterMs = Math.Clamp(JitterMs, 0, 2000);

        SequenceSteps ??= [];
        var cleanSteps = new List<MacroSequenceStep>(SequenceSteps.Count);
        foreach (var step in SequenceSteps)
        {
            if (step is null)
            {
                continue;
            }

            step.Normalize();
            cleanSteps.Add(step);
        }

        SequenceSteps = cleanSteps;
    }

    public static string FormatIndicatorCornerName(MacroIndicatorCorner corner) => corner switch
    {
        MacroIndicatorCorner.BottomLeft => "Bottom-Left",
        MacroIndicatorCorner.BottomRight => "Bottom-Right",
        MacroIndicatorCorner.TopLeft => "Top-Left",
        MacroIndicatorCorner.TopRight => "Top-Right",
        _ => "None"
    };

    public string FormatTriggerDisplay()
    {
        var temp = new HotkeyConfig
        {
            Enabled = true,
            Modifiers = TriggerModifiers,
            VirtualKey = TriggerVirtualKey
        };
        return temp.FormatDisplayString();
    }

    public string FormatSummary()
    {
        var target = HotkeyConfig.FormatVirtualKeyName(TargetVirtualKey);
        var jitterText = JitterMs > 0 ? $" ±{JitterMs} ms" : string.Empty;

        return Mode switch
        {
            MacroMode.ToggleRepeat => $"Toggle  •  {target} every {IntervalMs} ms{jitterText}",
            MacroMode.HoldRepeat => $"Hold  •  {target} every {IntervalMs} ms{jitterText}",
            MacroMode.SimpleSequence => SequenceSteps.Count == 0
                ? "Sequence  •  No steps"
                : $"Sequence ({SequenceSteps.Count}): {string.Join(" → ", SequenceSteps.Select(s => HotkeyConfig.FormatVirtualKeyName(s.VirtualKey)))}{jitterText}",
            _ => Mode.ToString()
        };
    }
}

public sealed class MacroSettings
{
    /// <summary>
    /// Strictly disabled by default per safety & ToS requirements.
    /// </summary>
    public bool EngineEnabled { get; set; } = false;

    public int IndicatorSizeDip { get; set; } = 14;

    public List<MacroDefinition> Macros { get; set; } = [];

    public void Normalize()
    {
        IndicatorSizeDip = Math.Clamp(IndicatorSizeDip, 8, 48);
        Macros ??= [];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var clean = new List<MacroDefinition>(Macros.Count);

        foreach (var macro in Macros)
        {
            if (macro is null)
            {
                continue;
            }

            macro.Normalize();
            if (seen.Add(macro.Id))
            {
                clean.Add(macro);
            }
        }

        Macros = clean;
    }

    public static MacroDefinition CreateSampleAutoInteract() => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        Name = "Auto-Interact (F Spam)",
        Enabled = true,
        Mode = MacroMode.ToggleRepeat,
        TriggerModifiers = HotkeyModifiers.Alt,
        TriggerVirtualKey = 0x46, // 'F'
        TargetVirtualKey = 0x46,  // 'F'
        IntervalMs = 200,
        JitterMs = 25,
        IndicatorCorner = MacroIndicatorCorner.BottomLeft,
        IndicatorColorHex = MacroDefinition.DefaultIndicatorColorHex
    };
}
