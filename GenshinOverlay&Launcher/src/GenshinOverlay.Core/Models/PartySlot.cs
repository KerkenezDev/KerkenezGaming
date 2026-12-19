namespace GenshinOverlay.Core.Models;

public enum PartySlotIndex
{
    Slot1 = 1,
    Slot2 = 2,
    Slot3 = 3,
    Slot4 = 4
}

/// <summary>
/// Calibrated HUD geometry for Genshin's right-side party number boxes,
/// bound to a specific client rectangle and monitor DPI scale.
/// </summary>
public sealed record PartyHudAnchor(
    ScreenRect ClientRect,
    IReadOnlyDictionary<PartySlotIndex, ScreenRect> SlotBoxes,
    bool IsPartialPartyWarning,
    double DpiScale
);
