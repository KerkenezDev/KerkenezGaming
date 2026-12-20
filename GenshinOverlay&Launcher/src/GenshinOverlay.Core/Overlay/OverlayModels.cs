using GenshinOverlay.Core.Combat;
using GenshinOverlay.Core.Config;
using GenshinOverlay.Core.Models;

namespace GenshinOverlay.Core.Overlay;

public enum DurationTipState
{
    None,
    Active,
    ReadyInactive,
    CooldownInactive
}

public readonly record struct DipRect(double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;
    public double Bottom => Top + Height;
    public bool IsEmpty => Width <= 0 || Height <= 0;
}

public sealed record OverlaySlotRenderState(
    PartySlotIndex Slot,
    bool ShowWhiteBox,
    DipRect WhiteBoxRect,
    string WhiteBoxText,
    TimerVisualState WhiteBoxVisualState,
    bool ShowPartialPartyDot,
    bool ShowStrip,
    DipRect SkillStripRect,
    DipRect BurstStripRect,
    bool IsSkillReady,
    double SkillCooldownFraction,
    bool IsBurstReady,
    double BurstCooldownFraction,
    bool HasSkillDurationTip = false,
    DipRect SkillDurationTipRect = default,
    DurationTipState SkillTipState = DurationTipState.None,
    double SkillDurationFraction = 0.0,
    bool HasBurstDurationTip = false,
    DipRect BurstDurationTipRect = default,
    DurationTipState BurstTipState = DurationTipState.None,
    double BurstDurationFraction = 0.0);

public sealed record ActiveMacroMarkerInput(MacroIndicatorCorner Corner, string ColorHex);

public sealed record MacroCornerMarkerRenderState(
    MacroIndicatorCorner Corner,
    DipRect CornerRect,
    string ColorHex);

public sealed record DialogueDiagnosticOverlayState(
    bool IsVisible,
    string BadgeText,
    string AccentHex,
    string MetricsText);

public sealed record OverlayFramePlan(
    bool ShouldShowWindow,
    DipRect WindowDipRect,
    double Opacity,
    IReadOnlyDictionary<PartySlotIndex, OverlaySlotRenderState> Slots,
    IReadOnlyList<MacroCornerMarkerRenderState>? MacroMarkers = null,
    DialogueDiagnosticOverlayState? DialogueDiagnostic = null)
{
    public IReadOnlyList<MacroCornerMarkerRenderState> ActiveMacroMarkers => MacroMarkers ?? [];

    public static readonly OverlayFramePlan Hidden = new(
        ShouldShowWindow: false,
        WindowDipRect: default,
        Opacity: 0.0,
        Slots: new Dictionary<PartySlotIndex, OverlaySlotRenderState>(),
        MacroMarkers: [],
        DialogueDiagnostic: null);
}
