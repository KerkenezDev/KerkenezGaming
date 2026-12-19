using GenshinOverlay.Core.Models;

namespace GenshinOverlay.Core.Vision;

public sealed record HudCacheKey(int ClientWidth, int ClientHeight, int DpiScalePercent)
{
    public string ToStorageKey() => $"{ClientWidth}x{ClientHeight}@{DpiScalePercent}";

    public static HudCacheKey FromDpi(int clientWidth, int clientHeight, double dpiScale)
    {
        var safeDpi = double.IsFinite(dpiScale) && dpiScale > 0 ? dpiScale : 1.0;
        var percent = (int)Math.Round(safeDpi * 100.0);
        return new HudCacheKey(clientWidth, clientHeight, percent);
    }
}

public sealed record HudDetectionResult(
    bool IsHudVisible,
    bool IsPartialPartyWarning,
    PartySlotIndex? DetectedActiveSlot,
    ScreenRect ClientRect,
    double DpiScale,
    IReadOnlyDictionary<PartySlotIndex, ScreenRect> SlotBoxes,
    IReadOnlyDictionary<PartySlotIndex, ScreenRect> RightStripRects,
    int DetectedWhiteBoxCount,
    bool FromCache)
{
    public static readonly IReadOnlyDictionary<PartySlotIndex, ScreenRect> EmptyRects =
        new Dictionary<PartySlotIndex, ScreenRect>();

    public static HudDetectionResult Hidden(ScreenRect clientRect, double dpiScale) =>
        new(
            IsHudVisible: false,
            IsPartialPartyWarning: false,
            DetectedActiveSlot: null,
            ClientRect: clientRect,
            DpiScale: dpiScale,
            SlotBoxes: EmptyRects,
            RightStripRects: EmptyRects,
            DetectedWhiteBoxCount: 0,
            FromCache: false);
}

/// <summary>
/// Serializable geometry cache entry stored in AppConfig. Slot boxes are stored
/// relative to client origin (0, 0) so windowed moves reuse the same calibration.
/// </summary>
public sealed class CachedHudCalibration
{
    public int ClientWidth { get; set; }
    public int ClientHeight { get; set; }
    public int DpiScalePercent { get; set; } = 100;
    public bool IsPartialPartyWarning { get; set; }
    public Dictionary<string, ScreenRect> SlotBoxes { get; set; } = [];

    public IReadOnlyDictionary<PartySlotIndex, ScreenRect> GetClientRelativeSlots()
    {
        var result = new Dictionary<PartySlotIndex, ScreenRect>(4);
        if (SlotBoxes is null)
        {
            return result;
        }

        foreach (var (key, rect) in SlotBoxes)
        {
            if (rect.IsEmpty)
            {
                continue;
            }

            if (Enum.TryParse<PartySlotIndex>(key, ignoreCase: true, out var slot) && Enum.IsDefined(slot))
            {
                result[slot] = rect;
            }
        }

        return result;
    }

    public static CachedHudCalibration FromDetection(
        HudDetectionResult result,
        HudCacheKey key)
    {
        var clientSlots = new Dictionary<string, ScreenRect>(result.SlotBoxes.Count);
        foreach (var (slot, screenRect) in result.SlotBoxes)
        {
            var rel = new ScreenRect(
                screenRect.X - result.ClientRect.X,
                screenRect.Y - result.ClientRect.Y,
                screenRect.Width,
                screenRect.Height);
            clientSlots[slot.ToString()] = rel;
        }

        return new CachedHudCalibration
        {
            ClientWidth = key.ClientWidth,
            ClientHeight = key.ClientHeight,
            DpiScalePercent = key.DpiScalePercent,
            IsPartialPartyWarning = result.IsPartialPartyWarning,
            SlotBoxes = clientSlots
        };
    }
}
