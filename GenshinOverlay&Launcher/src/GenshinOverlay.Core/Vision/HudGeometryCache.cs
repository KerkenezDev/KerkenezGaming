using GenshinOverlay.Core.Config;
using GenshinOverlay.Core.Models;

namespace GenshinOverlay.Core.Vision;

public sealed class HudGeometryCache
{
    private readonly AppConfig _config;

    public HudGeometryCache(AppConfig config)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _config.HudCalibrationCache ??= [];
    }

    public int Count => _config.HudCalibrationCache.Count;

    public bool TryGet(HudCacheKey key, out CachedHudCalibration? calibration)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (_config.HudCalibrationCache.TryGetValue(key.ToStorageKey(), out var found) &&
            found is not null &&
            !found.IsPartialPartyWarning &&
            found.GetClientRelativeSlots().Count == 4)
        {
            calibration = found;
            return true;
        }

        calibration = null;
        return false;
    }

    public void Set(HudDetectionResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        // Never poison the persistent cache with partial-party (1-2 box) or transitional detections.
        if (!result.IsHudVisible ||
            result.IsPartialPartyWarning ||
            result.ClientRect.IsEmpty ||
            result.SlotBoxes.Count != 4)
        {
            return;
        }

        var key = HudCacheKey.FromDpi(result.ClientRect.Width, result.ClientRect.Height, result.DpiScale);
        _config.HudCalibrationCache[key.ToStorageKey()] = CachedHudCalibration.FromDetection(result, key);
    }

    public bool Remove(HudCacheKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return _config.HudCalibrationCache.Remove(key.ToStorageKey());
    }

    public void Clear() => _config.HudCalibrationCache.Clear();

    public static HudDetectionResult ToResult(
        CachedHudCalibration calibration,
        ScreenRect clientRect,
        double dpiScale,
        int visibleWhiteBoxCount)
    {
        var relSlots = calibration.GetClientRelativeSlots();
        var screenSlots = new Dictionary<PartySlotIndex, ScreenRect>(relSlots.Count);
        foreach (var (slot, rel) in relSlots)
        {
            screenSlots[slot] = new ScreenRect(
                clientRect.X + rel.X,
                clientRect.Y + rel.Y,
                rel.Width,
                rel.Height);
        }

        var strips = PartyHudDetector.ComputeRightStripRects(screenSlots, clientRect);
        return new HudDetectionResult(
            IsHudVisible: true,
            IsPartialPartyWarning: calibration.IsPartialPartyWarning,
            DetectedActiveSlot: null,
            ClientRect: clientRect,
            DpiScale: dpiScale,
            SlotBoxes: screenSlots,
            RightStripRects: strips,
            DetectedWhiteBoxCount: visibleWhiteBoxCount,
            FromCache: true);
    }
}
