using GenshinOverlay.Core.Combat;
using GenshinOverlay.Core.Models;

namespace GenshinOverlay.Core.Overlay;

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
    double BurstCooldownFraction);

public sealed record OverlayFramePlan(
    bool ShouldShowWindow,
    DipRect WindowDipRect,
    double Opacity,
    IReadOnlyDictionary<PartySlotIndex, OverlaySlotRenderState> Slots)
{
    public static readonly OverlayFramePlan Hidden = new(
        ShouldShowWindow: false,
        WindowDipRect: default,
        Opacity: 0.0,
        Slots: new Dictionary<PartySlotIndex, OverlaySlotRenderState>());
}
