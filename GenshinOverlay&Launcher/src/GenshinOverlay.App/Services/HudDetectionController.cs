using System.Windows.Threading;
using GenshinOverlay.Core.Config;
using GenshinOverlay.Core.Monitoring;
using GenshinOverlay.Core.Vision;

namespace GenshinOverlay.App.Services;

internal sealed class HudDetectionController : IDisposable
{
    private const int AutoHideMissThreshold = 2;
    private const int HiddenRedetectStride = 3;

    private readonly HudGeometryCache _cache;
    private readonly DispatcherTimer _timer;
    private GameProcessSnapshot _gameSnapshot = GameProcessSnapshot.NotRunning;
    private HudDetectionResult _current = HudDetectionResult.Hidden(default, 1.0);
    private int _consecutiveMisses;
    private int _hiddenZeroMatchTicks;
    private bool _disposed;

    public HudDetectionResult Current => _current;
    public int CacheEntryCount => _cache.Count;

    public event Action<HudDetectionResult>? HudStateChanged;
    public event Action? CalibrationSaved;

    public HudDetectionController(AppConfig config, Dispatcher dispatcher)
    {
        _cache = new HudGeometryCache(config);
        _timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(400)
        };
        _timer.Tick += (_, _) => ScanTick(forceFullDetect: false);
    }

    public void UpdateGameSnapshot(GameProcessSnapshot snapshot)
    {
        _gameSnapshot = snapshot;

        if (!snapshot.IsRunning || !snapshot.IsForeground || snapshot.ClientRect.IsEmpty)
        {
            _timer.Stop();
            _consecutiveMisses = 0;
            _hiddenZeroMatchTicks = 0;
            PublishResult(HudDetectionResult.Hidden(snapshot.ClientRect, Win32ScreenCaptureService.GetWindowDpiScale(snapshot.MainWindowHandle)));
            return;
        }

        if (!_timer.IsEnabled && !_disposed)
        {
            _timer.Start();
            ScanTick(forceFullDetect: false);
        }
    }

    public HudDetectionResult ForceRedetectNow()
    {
        if (_disposed || !_gameSnapshot.IsRunning || _gameSnapshot.ClientRect.IsEmpty)
        {
            return _current;
        }

        var dpi = Win32ScreenCaptureService.GetWindowDpiScale(_gameSnapshot.MainWindowHandle);
        var key = HudCacheKey.FromDpi(_gameSnapshot.ClientRect.Width, _gameSnapshot.ClientRect.Height, dpi);
        _cache.Remove(key);
        CalibrationSaved?.Invoke();

        _consecutiveMisses = 0;
        _hiddenZeroMatchTicks = 0;
        ScanTick(forceFullDetect: true);
        return _current;
    }

    public void ClearCache()
    {
        _cache.Clear();
        CalibrationSaved?.Invoke();
    }

    private void ScanTick(bool forceFullDetect)
    {
        if (_disposed || !_gameSnapshot.IsRunning || _gameSnapshot.ClientRect.IsEmpty)
        {
            return;
        }

        var clientRect = _gameSnapshot.ClientRect;
        var dpi = Win32ScreenCaptureService.GetWindowDpiScale(_gameSnapshot.MainWindowHandle);
        var roi = PartyHudDetector.ComputeSearchRoi(clientRect);
        var frame = Win32ScreenCaptureService.CaptureClientRoi(clientRect, roi);
        if (frame is null)
        {
            return;
        }

        var key = HudCacheKey.FromDpi(clientRect.Width, clientRect.Height, dpi);

        if (!forceFullDetect && _cache.TryGet(key, out var cached) && cached is not null)
        {
            var (isVisible, visibleCount, suggestRedetect) = PartyHudDetector.VerifyCalibrationVisible(frame, cached);
            if (isVisible)
            {
                _consecutiveMisses = 0;
                _hiddenZeroMatchTicks = 0;
                PublishResult(HudGeometryCache.ToResult(cached, clientRect, dpi, visibleCount));
                return;
            }

            // Re-detect immediately when 1 cached box matches (e.g. co-op transition), or periodically
            // when 0 boxes match so shifted/stale cached placements self-heal without manual cache resets.
            var shouldTryRedetect = suggestRedetect &&
                                    (visibleCount >= 1 || (_hiddenZeroMatchTicks % HiddenRedetectStride) == 0);
            _hiddenZeroMatchTicks++;

            if (shouldTryRedetect)
            {
                var redetected = PartyHudDetector.Detect(frame, dpi);
                if (redetected.IsHudVisible)
                {
                    _consecutiveMisses = 0;
                    _hiddenZeroMatchTicks = 0;
                    if (!redetected.IsPartialPartyWarning && redetected.SlotBoxes.Count == 4)
                    {
                        _cache.Set(redetected);
                        CalibrationSaved?.Invoke();
                    }

                    PublishResult(redetected);
                    return;
                }
            }

            HandleMiss(clientRect, dpi);
            return;
        }

        var detected = PartyHudDetector.Detect(frame, dpi);
        if (detected.IsHudVisible)
        {
            _consecutiveMisses = 0;
            _hiddenZeroMatchTicks = 0;
            if (!detected.IsPartialPartyWarning && detected.SlotBoxes.Count == 4)
            {
                _cache.Set(detected);
                CalibrationSaved?.Invoke();
            }

            PublishResult(detected);
            return;
        }

        HandleMiss(clientRect, dpi);
    }

    private void HandleMiss(GenshinOverlay.Core.Models.ScreenRect clientRect, double dpi)
    {
        _consecutiveMisses++;
        if (_consecutiveMisses >= AutoHideMissThreshold || !_current.IsHudVisible)
        {
            PublishResult(HudDetectionResult.Hidden(clientRect, dpi));
        }
    }

    private void PublishResult(HudDetectionResult next)
    {
        var changed = _current.IsHudVisible != next.IsHudVisible
                      || _current.IsPartialPartyWarning != next.IsPartialPartyWarning
                      || _current.DetectedActiveSlot != next.DetectedActiveSlot
                      || _current.FromCache != next.FromCache
                      || _current.DetectedWhiteBoxCount != next.DetectedWhiteBoxCount
                      || _current.ClientRect != next.ClientRect
                      || !AreSlotBoxesEqual(_current.SlotBoxes, next.SlotBoxes);

        _current = next;
        if (changed)
        {
            HudStateChanged?.Invoke(next);
        }
    }

    private static bool AreSlotBoxesEqual(
        IReadOnlyDictionary<GenshinOverlay.Core.Models.PartySlotIndex, GenshinOverlay.Core.Models.ScreenRect> a,
        IReadOnlyDictionary<GenshinOverlay.Core.Models.PartySlotIndex, GenshinOverlay.Core.Models.ScreenRect> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        foreach (var (slot, rectA) in a)
        {
            if (!b.TryGetValue(slot, out var rectB) || rectA != rectB)
            {
                return false;
            }
        }

        return true;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _timer.Stop();
    }
}
