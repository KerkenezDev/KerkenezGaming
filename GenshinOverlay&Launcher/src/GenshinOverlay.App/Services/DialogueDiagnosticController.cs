using System.Diagnostics;
using System.Windows.Threading;
using GenshinOverlay.Core.Config;
using GenshinOverlay.Core.Monitoring;
using GenshinOverlay.Core.Overlay;
using GenshinOverlay.Core.Vision;

namespace GenshinOverlay.App.Services;

/// <summary>
/// Strictly read-only Phase 8 dialogue diagnostic runner (20 Hz when enabled and
/// Genshin is focused). Never calls SendInput or sends any mouse/keyboard events.
/// </summary>
internal sealed class DialogueDiagnosticController : IDisposable
{
    private const int VkSpace = 0x20;
    private const int VkF = 0x46;

    private readonly GlobalKeyboardHookService _hook;
    private readonly DialogueStateTracker _tracker = new();
    private readonly DispatcherTimer _timer;

    private GameProcessSnapshot _gameSnapshot = GameProcessSnapshot.NotRunning;
    private bool _isEnabled;
    private bool _disposed;

    public bool IsEnabled => _isEnabled;
    public DialogueDiagnosticSnapshot Current => _tracker.Current;
    public IReadOnlyList<DialogueTransitionLogEntry> RecentTransitions => _tracker.GetRecentTransitions();

    public event Action<DialogueDiagnosticSnapshot, IReadOnlyList<DialogueTransitionLogEntry>>? SnapshotUpdated;

    public DialogueDiagnosticController(GlobalKeyboardHookService sharedHook, Dispatcher dispatcher)
    {
        _hook = sharedHook ?? throw new ArgumentNullException(nameof(sharedHook));
        _timer = new DispatcherTimer(DispatcherPriority.Normal, dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(40)
        };
        _timer.Tick += (_, _) => ScanTick();
        _hook.RawKeyEvent += OnRawKeyEvent;
    }

    public void SetEnabled(bool enabled)
    {
        if (_disposed || _isEnabled == enabled)
        {
            return;
        }

        _isEnabled = enabled;
        if (!enabled)
        {
            _timer.Stop();
            _tracker.Reset();
            PublishCurrent();
            return;
        }

        UpdateTimerState();
        PublishCurrent();
    }

    public void UpdateGameSnapshot(GameProcessSnapshot snapshot)
    {
        _gameSnapshot = snapshot;
        UpdateTimerState();
    }

    public void ResetCounters()
    {
        _tracker.Reset();
        PublishCurrent();
    }

    public DialogueDiagnosticOverlayState? ToOverlayState()
    {
        if (!_isEnabled || !_gameSnapshot.IsRunning || !_gameSnapshot.IsForeground)
        {
            return null;
        }

        var snap = _tracker.Current;
        var (badge, accent) = snap.IsClickFlashActive
            ? ("WOULD CLICK", "#22D3EE")
            : snap.State switch
            {
                DialogueDiagnosticState.WaitingChoiceOrLock => ("CHOICE / LOCK", "#A78BFA"),
                DialogueDiagnosticState.LineStarting => ("LINE START", "#38BDF8"),
                DialogueDiagnosticState.Typing => ("TYPING", "#F59E0B"),
                DialogueDiagnosticState.Revealed => ("REVEALED", "#22C55E"),
                _ => ("IDLE", "#94A3B8")
            };

        var sep = snap.HasSeparator ? "S" : "-";
        var dia = snap.HasBottomDiamond ? "D" : "-";
        var tl = snap.HasTopLeftControl ? "T" : "-";
        var sign = snap.DeltaWhitePixels >= 0 ? "+" : string.Empty;
        var gapPct = (int)Math.Round(snap.RightGapRatio * 100.0);

        var metrics =
            $"{sep}{dia}{tl}  px:{snap.WhitePixelCount} ({sign}{snap.DeltaWhitePixels})  gap:{gapPct}%  sim:{snap.SimulatedClickCount}  {snap.CaptureAndAnalyzeMs:0.0}ms  [{snap.Reason}]";

        return new DialogueDiagnosticOverlayState(
            IsVisible: true,
            BadgeText: badge,
            AccentHex: accent,
            MetricsText: metrics);
    }

    private void UpdateTimerState()
    {
        if (_disposed)
        {
            return;
        }

        var shouldRun = _isEnabled &&
                        _gameSnapshot.IsRunning &&
                        _gameSnapshot.IsForeground &&
                        !_gameSnapshot.ClientRect.IsEmpty;

        if (shouldRun)
        {
            if (!_timer.IsEnabled)
            {
                _timer.Start();
                ScanTick();
            }
        }
        else
        {
            _timer.Stop();
        }
    }

    private void ScanTick()
    {
        if (_disposed || !_isEnabled || !_gameSnapshot.IsRunning || !_gameSnapshot.IsForeground || _gameSnapshot.ClientRect.IsEmpty)
        {
            return;
        }

        var sw = Stopwatch.StartNew();
        var clientRect = _gameSnapshot.ClientRect;
        var bottomRoi = DialogueDetector.ComputeBottomRoi(clientRect);
        var topLeftRoi = DialogueDetector.ComputeTopLeftRoi(clientRect);

        var bottomFrame = Win32ScreenCaptureService.CaptureClientRoi(clientRect, bottomRoi);
        if (bottomFrame is null)
        {
            return;
        }

        var topLeftFrame = Win32ScreenCaptureService.CaptureClientRoi(clientRect, topLeftRoi);
        var measurement = DialogueDetector.AnalyzeFrame(bottomFrame, topLeftFrame);
        sw.Stop();

        var snap = _tracker.Update(measurement, DateTimeOffset.UtcNow, sw.Elapsed.TotalMilliseconds);
        SnapshotUpdated?.Invoke(snap, _tracker.GetRecentTransitions());
    }

    private void OnRawKeyEvent(bool isKeyDown, int vkCode, HotkeyModifiers modifiers, bool isSynthetic)
    {
        if (!_isEnabled || !isKeyDown || isSynthetic)
        {
            return;
        }

        if (vkCode is VkF or VkSpace)
        {
            _tracker.NotifyUserAdvance(DateTimeOffset.UtcNow);
        }
    }

    private void PublishCurrent() =>
        SnapshotUpdated?.Invoke(_tracker.Current, _tracker.GetRecentTransitions());

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _hook.RawKeyEvent -= OnRawKeyEvent;
        _timer.Stop();
    }
}
