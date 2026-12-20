namespace GenshinOverlay.Core.Vision;

/// <summary>
/// Pure deterministic multi-frame state machine for Phase 8 dialogue diagnostic mode.
/// Tracks frame-to-frame subtitle white-pixel growth, space-character pauses,
/// line transitions, and simulated reveal-click lockouts without sending any input.
/// </summary>
public sealed class DialogueStateTracker
{
    public static readonly TimeSpan SpaceBridgeWindow = TimeSpan.FromMilliseconds(180);
    public static readonly TimeSpan ClickOnsetDelay = TimeSpan.FromMilliseconds(85);
    public static readonly TimeSpan ClickRetryInterval = TimeSpan.FromMilliseconds(190);
    public static readonly TimeSpan ClickFlashDuration = TimeSpan.FromMilliseconds(350);
    public const int MaxSimulatedClicksPerLine = 3;
    public const int MinGrowthPixels = 12;
    public const int MaxLogEntries = 16;

    private readonly Lock _sync = new();
    private readonly List<DialogueTransitionLogEntry> _log = [];

    private DialogueDiagnosticState _state = DialogueDiagnosticState.Idle;
    private bool _hasPrevInLine;
    private int _lastWhitePixels;
    private double _lastSepWidthNorm;
    private bool _lineLockedRevealed;
    private bool _userAdvancedPending;
    private int _typingTicksOnLine;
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
            _lineLockedRevealed = false;
            _lastGrowthUtc = null;
            _typingTicksOnLine = 0;
            _simulatedClicksOnCurrentLine = 0;
            _lineStartUtc = nowUtc;
            _lastSimulatedClickUtc = null;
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
            _lineLockedRevealed = false;
            _userAdvancedPending = false;
            _typingTicksOnLine = 0;
            _simulatedClickCount = 0;
            _simulatedClicksOnCurrentLine = 0;
            _lineStartUtc = DateTimeOffset.MinValue;
            _lastGrowthUtc = null;
            _lastSimulatedClickUtc = null;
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

            if (!measurement.HasSeparator)
            {
                nextState = DialogueDiagnosticState.Idle;
                ResetLineTracking();
                reason = "No separator";
            }
            else if (!measurement.HasBottomDiamond)
            {
                nextState = DialogueDiagnosticState.WaitingChoiceOrLock;
                ResetLineTracking();
                reason = "Choice / no diamond";
            }
            else
            {
                var isNewLine =
                    prevState is DialogueDiagnosticState.Idle or DialogueDiagnosticState.WaitingChoiceOrLock ||
                    _userAdvancedPending ||
                    (_hasPrevInLine && Math.Abs(measurement.SeparatorWidthNorm - _lastSepWidthNorm) > 0.025) ||
                    (_hasPrevInLine && _lastWhitePixels > 120 && measurement.OutlinedWhitePixelCount < _lastWhitePixels * 0.72);

                if (isNewLine)
                {
                    ResetLineTracking();
                    _lineStartUtc = nowUtc;
                    _userAdvancedPending = false;
                }

                deltaPx = _hasPrevInLine ? measurement.OutlinedWhitePixelCount - _lastWhitePixels : 0;

                // Sudden reveal jump after a simulated click confirms the line snapped to full.
                if (_simulatedClicksOnCurrentLine > 0 &&
                    deltaPx >= Math.Max(150, (int)Math.Round(_lastWhitePixels * 0.25)) &&
                    !measurement.IsLine1Incomplete)
                {
                    _lineLockedRevealed = true;
                }

                var isGrowingNow = deltaPx >= MinGrowthPixels;
                if (isGrowingNow)
                {
                    _lastGrowthUtc = nowUtc;
                    _typingTicksOnLine++;
                }

                var inSpaceBridge = _lastGrowthUtc.HasValue && (nowUtc - _lastGrowthUtc.Value) < SpaceBridgeWindow;
                var isTyping = !_lineLockedRevealed && (measurement.IsLine1Incomplete || isGrowingNow || inSpaceBridge);

                if (isTyping)
                {
                    var elapsedOnLine = nowUtc - _lineStartUtc;
                    if (elapsedOnLine < ClickOnsetDelay && _typingTicksOnLine < 2)
                    {
                        nextState = DialogueDiagnosticState.LineStarting;
                        reason = measurement.IsLine1Incomplete ? "New line (incomplete)" : "Onset check";
                    }
                    else
                    {
                        nextState = DialogueDiagnosticState.Typing;
                        reason = isGrowingNow
                            ? $"Growing (+{deltaPx} px)"
                            : measurement.IsLine1Incomplete
                                ? $"Line 1 gap ({measurement.RightGapRatio:P0})"
                                : "Space bridge";

                        var canRetry =
                            _lastSimulatedClickUtc.HasValue &&
                            (nowUtc - _lastSimulatedClickUtc.Value) >= ClickRetryInterval &&
                            (isGrowingNow || measurement.IsLine1Incomplete);

                        if (_simulatedClicksOnCurrentLine < MaxSimulatedClicksPerLine &&
                            (_simulatedClicksOnCurrentLine == 0 || canRetry))
                        {
                            wouldClickNow = true;
                            _simulatedClickCount++;
                            _simulatedClicksOnCurrentLine++;
                            _lastSimulatedClickUtc = nowUtc;
                            reason = _simulatedClicksOnCurrentLine == 1
                                ? "Sim click (reveal)"
                                : $"Sim retry #{_simulatedClicksOnCurrentLine}";
                        }
                    }
                }
                else
                {
                    nextState = DialogueDiagnosticState.Revealed;
                    _lineLockedRevealed = true;
                    reason = _simulatedClicksOnCurrentLine > 0 ? "Revealed (locked)" : "Already full";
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

    private void ResetLineTracking()
    {
        _hasPrevInLine = false;
        _lastWhitePixels = 0;
        _lastSepWidthNorm = 0.0;
        _lineLockedRevealed = false;
        _typingTicksOnLine = 0;
        _simulatedClicksOnCurrentLine = 0;
        _lastGrowthUtc = null;
        _lastSimulatedClickUtc = null;
    }
}
