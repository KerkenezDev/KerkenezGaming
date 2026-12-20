namespace GenshinOverlay.Core.Vision;

/// <summary>
/// Pure deterministic multi-frame state machine for Phase 8 dialogue diagnostic mode.
/// Tracks rolling and per-tick subtitle white-pixel growth, space-character pauses,
/// empty-box line starts, line transitions, and simulated reveal-click lockouts
/// without sending any input.
/// </summary>
public sealed class DialogueStateTracker
{
    public static readonly TimeSpan RollingGrowthWindow = TimeSpan.FromMilliseconds(160);
    public static readonly TimeSpan SpaceBridgeWindow = TimeSpan.FromMilliseconds(260);
    public static readonly TimeSpan ClickOnsetDelay = TimeSpan.FromMilliseconds(100);
    public static readonly TimeSpan ClickRetryInterval = TimeSpan.FromMilliseconds(190);
    public static readonly TimeSpan ClickFlashDuration = TimeSpan.FromMilliseconds(350);
    public const int MaxSimulatedClicksPerLine = 3;
    public const int MinTickGrowthPixels = 6;
    public const int MinRollingGrowthPixels = 20;
    public const int MinVisibleTextPixels = 30;
    public const int MaxLogEntries = 16;

    private readonly Lock _sync = new();
    private readonly List<DialogueTransitionLogEntry> _log = [];
    private readonly Queue<(DateTimeOffset Time, int Pixels)> _recentSamples = new();

    private DialogueDiagnosticState _state = DialogueDiagnosticState.Idle;
    private bool _hasPrevInLine;
    private int _lastWhitePixels;
    private double _lastSepWidthNorm;
    private bool _clickLockedForLine;
    private bool _userAdvancedPending;
    private int _simulatedClickCount;
    private int _simulatedClicksOnCurrentLine;
    private DateTimeOffset _lineStartUtc;
    private DateTimeOffset? _lastGrowthUtc;
    private DateTimeOffset? _lastSimulatedClickUtc;

    public DialogueDiagnosticSnapshot Current { get; private set; } = DialogueDiagnosticSnapshot.Initial;

    public IReadOnlyList<DialogueTransitionLogEntry> GetRecentTransitions()
    {
        lock (_sync)
        {
            return [.. _log];
        }
    }

    public void NotifyUserAdvance(DateTimeOffset nowUtc)
    {
        lock (_sync)
        {
            _userAdvancedPending = true;
            _clickLockedForLine = false;
            _lastGrowthUtc = null;
            _simulatedClicksOnCurrentLine = 0;
            _lineStartUtc = nowUtc;
            _lastSimulatedClickUtc = null;
            _recentSamples.Clear();
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            _state = DialogueDiagnosticState.Idle;
            _hasPrevInLine = false;
            _lastWhitePixels = 0;
            _lastSepWidthNorm = 0.0;
            _clickLockedForLine = false;
            _userAdvancedPending = false;
            _simulatedClickCount = 0;
            _simulatedClicksOnCurrentLine = 0;
            _lineStartUtc = DateTimeOffset.MinValue;
            _lastGrowthUtc = null;
            _lastSimulatedClickUtc = null;
            _recentSamples.Clear();
            _log.Clear();
            Current = DialogueDiagnosticSnapshot.Initial;
        }
    }

    public DialogueDiagnosticSnapshot Update(
        DialogueFrameMeasurement measurement,
        DateTimeOffset nowUtc,
        double captureAndAnalyzeMs = 0.0)
    {
        ArgumentNullException.ThrowIfNull(measurement);

        lock (_sync)
        {
            var prevState = _state;
            DialogueDiagnosticState nextState;
            var wouldClickNow = false;
            var deltaPx = 0;
            string reason;

            if (!measurement.HasSeparator || (!measurement.HasBottomDiamond && !measurement.HasTopLeftControl))
            {
                nextState = DialogueDiagnosticState.Idle;
                ResetLineTracking();
                reason = !measurement.HasSeparator ? "No separator" : "No dialogue chrome";
            }
            else
            {
                var peekRollingGrowth = ComputeRollingGrowthPreview(measurement.OutlinedWhitePixelCount, nowUtc);

                var isNewLine =
                    prevState == DialogueDiagnosticState.Idle ||
                    _userAdvancedPending ||
                    (_hasPrevInLine && Math.Abs(measurement.SeparatorWidthNorm - _lastSepWidthNorm) > 0.025) ||
                    (_hasPrevInLine && _lastWhitePixels > 120 && measurement.OutlinedWhitePixelCount < _lastWhitePixels * 0.72) ||
                    (prevState == DialogueDiagnosticState.Revealed && (measurement.IsLine1Incomplete || peekRollingGrowth >= 30));

                if (isNewLine)
                {
                    ResetLineTracking();
                    _lineStartUtc = nowUtc;
                    _userAdvancedPending = false;
                }

                deltaPx = _hasPrevInLine ? measurement.OutlinedWhitePixelCount - _lastWhitePixels : 0;
                var rollingGrowth = RecordSampleAndComputeRollingGrowth(measurement.OutlinedWhitePixelCount, nowUtc);

                if (measurement.OutlinedWhitePixelCount < MinVisibleTextPixels)
                {
                    // Never latch click-lock or Revealed while the box is still empty / fading in.
                    nextState = DialogueDiagnosticState.LineStarting;
                    reason = measurement.HasBottomDiamond ? "Waiting for text" : "Waiting for text (no D)";
                }
                else
                {
                    // Sudden reveal jump after a simulated click locks further clicks on this line.
                    if (_simulatedClicksOnCurrentLine > 0 &&
                        deltaPx >= Math.Max(150, (int)Math.Round(_lastWhitePixels * 0.25)) &&
                        !measurement.IsLine1Incomplete)
                    {
                        _clickLockedForLine = true;
                    }

                    var isGrowingNow = deltaPx >= MinTickGrowthPixels || rollingGrowth >= MinRollingGrowthPixels;
                    if (isGrowingNow)
                    {
                        _lastGrowthUtc = nowUtc;
                    }

                    var inSpaceBridge = _lastGrowthUtc.HasValue && (nowUtc - _lastGrowthUtc.Value) < SpaceBridgeWindow;
                    var isTyping = !_clickLockedForLine && (measurement.IsLine1Incomplete || isGrowingNow || inSpaceBridge);

                    if (isTyping)
                    {
                        // Immediately show TYPING (even before bottom diamond fades in); onset only gates clicks.
                        nextState = DialogueDiagnosticState.Typing;
                        var noDiamondSuffix = measurement.HasBottomDiamond ? string.Empty : " (no D)";

                        reason = isGrowingNow
                            ? $"Growing (+{deltaPx} / r+{rollingGrowth}){noDiamondSuffix}"
                            : measurement.IsLine1Incomplete
                                ? $"Line 1 gap ({measurement.RightGapRatio:P0}){noDiamondSuffix}"
                                : $"Space bridge{noDiamondSuffix}";

                        var elapsedOnLine = nowUtc - _lineStartUtc;
                        var canRetry =
                            _lastSimulatedClickUtc.HasValue &&
                            (nowUtc - _lastSimulatedClickUtc.Value) >= ClickRetryInterval &&
                            (isGrowingNow || measurement.IsLine1Incomplete);

                        if (elapsedOnLine >= ClickOnsetDelay &&
                            _simulatedClicksOnCurrentLine < MaxSimulatedClicksPerLine &&
                            (_simulatedClicksOnCurrentLine == 0 || canRetry))
                        {
                            wouldClickNow = true;
                            _simulatedClickCount++;
                            _simulatedClicksOnCurrentLine++;
                            _lastSimulatedClickUtc = nowUtc;
                            reason = (_simulatedClicksOnCurrentLine == 1
                                ? "Sim click (reveal)"
                                : $"Sim retry #{_simulatedClicksOnCurrentLine}") + noDiamondSuffix;
                        }
                    }
                    else if (!measurement.HasBottomDiamond)
                    {
                        nextState = DialogueDiagnosticState.WaitingChoiceOrLock;
                        reason = "Choice / no diamond";
                    }
                    else
                    {
                        nextState = DialogueDiagnosticState.Revealed;
                        _clickLockedForLine = true;
                        reason = _simulatedClicksOnCurrentLine > 0 ? "Revealed (locked)" : "Already full";
                    }
                }

                _hasPrevInLine = true;
                _lastWhitePixels = measurement.OutlinedWhitePixelCount;
                _lastSepWidthNorm = measurement.SeparatorWidthNorm;
            }

            _state = nextState;
            var isClickFlashActive = _lastSimulatedClickUtc.HasValue &&
                                     (nowUtc - _lastSimulatedClickUtc.Value) >= TimeSpan.Zero &&
                                     (nowUtc - _lastSimulatedClickUtc.Value) < ClickFlashDuration;

            if (nextState != prevState || wouldClickNow)
            {
                _log.Insert(0, new DialogueTransitionLogEntry(
                    TimestampUtc: nowUtc,
                    State: nextState,
                    SimulatedClick: wouldClickNow,
                    WhitePixelCount: measurement.OutlinedWhitePixelCount,
                    DeltaWhitePixels: deltaPx,
                    RightGapRatio: measurement.RightGapRatio,
                    Reason: reason));

                if (_log.Count > MaxLogEntries)
                {
                    _log.RemoveRange(MaxLogEntries, _log.Count - MaxLogEntries);
                }
            }

            var snapshot = new DialogueDiagnosticSnapshot(
                State: nextState,
                WouldClickNow: wouldClickNow,
                IsClickFlashActive: isClickFlashActive,
                SimulatedClickCount: _simulatedClickCount,
                SimulatedClicksOnCurrentLine: _simulatedClicksOnCurrentLine,
                WhitePixelCount: measurement.OutlinedWhitePixelCount,
                DeltaWhitePixels: deltaPx,
                SeparatorWidthNorm: measurement.SeparatorWidthNorm,
                RightGapRatio: measurement.RightGapRatio,
                FillRatio: measurement.FillRatio,
                HasSeparator: measurement.HasSeparator,
                HasBottomDiamond: measurement.HasBottomDiamond,
                HasTopLeftControl: measurement.HasTopLeftControl,
                CaptureAndAnalyzeMs: captureAndAnalyzeMs,
                Reason: reason,
                TimestampUtc: nowUtc);

            Current = snapshot;
            return snapshot;
        }
    }

    private int ComputeRollingGrowthPreview(int currentPixels, DateTimeOffset nowUtc)
    {
        var cutoff = nowUtc - RollingGrowthWindow;
        var minPx = currentPixels;
        foreach (var (time, px) in _recentSamples)
        {
            if (time >= cutoff && px < minPx)
            {
                minPx = px;
            }
        }

        return currentPixels - minPx;
    }

    private int RecordSampleAndComputeRollingGrowth(int currentPixels, DateTimeOffset nowUtc)
    {
        var cutoff = nowUtc - RollingGrowthWindow;
        while (_recentSamples.Count > 0 && _recentSamples.Peek().Time < cutoff)
        {
            _recentSamples.Dequeue();
        }

        _recentSamples.Enqueue((nowUtc, currentPixels));

        var minPx = currentPixels;
        foreach (var (_, px) in _recentSamples)
        {
            if (px < minPx)
            {
                minPx = px;
            }
        }

        return currentPixels - minPx;
    }

    private void ResetLineTracking()
    {
        _hasPrevInLine = false;
        _lastWhitePixels = 0;
        _lastSepWidthNorm = 0.0;
        _clickLockedForLine = false;
        _simulatedClicksOnCurrentLine = 0;
        _lastGrowthUtc = null;
        _lastSimulatedClickUtc = null;
        _recentSamples.Clear();
    }
}
