namespace GenshinOverlay.Core.Vision;

public enum DialogueDiagnosticState
{
    Idle,
    WaitingChoiceOrLock,
    LineStarting,
    Typing,
    Revealed
}

public sealed record DialogueFrameMeasurement(
    bool HasSeparator,
    bool HasBottomDiamond,
    bool HasTopLeftControl,
    int SeparatorY,
    int SeparatorLeftX,
    int SeparatorRightX,
    double SeparatorWidthNorm,
    double SeparatorGoldDensity,
    int OutlinedWhitePixelCount,
    double LeftGapRatio,
    double RightGapRatio,
    double FillRatio,
    bool IsLine1Incomplete,
    bool IsDialogueActive)
{
    public static readonly DialogueFrameMeasurement Empty = new(
        HasSeparator: false,
        HasBottomDiamond: false,
        HasTopLeftControl: false,
        SeparatorY: -1,
        SeparatorLeftX: 0,
        SeparatorRightX: 0,
        SeparatorWidthNorm: 0.0,
        SeparatorGoldDensity: 0.0,
        OutlinedWhitePixelCount: 0,
        LeftGapRatio: 1.0,
        RightGapRatio: 1.0,
        FillRatio: 0.0,
        IsLine1Incomplete: false,
        IsDialogueActive: false);
}

public sealed record DialogueDiagnosticSnapshot(
    DialogueDiagnosticState State,
    bool WouldClickNow,
    bool IsClickFlashActive,
    int SimulatedClickCount,
    int SimulatedClicksOnCurrentLine,
    int WhitePixelCount,
    int DeltaWhitePixels,
    double SeparatorWidthNorm,
    double RightGapRatio,
    double FillRatio,
    bool HasSeparator,
    bool HasBottomDiamond,
    bool HasTopLeftControl,
    double CaptureAndAnalyzeMs,
    string Reason,
    DateTimeOffset TimestampUtc)
{
    public static readonly DialogueDiagnosticSnapshot Initial = new(
        State: DialogueDiagnosticState.Idle,
        WouldClickNow: false,
        IsClickFlashActive: false,
        SimulatedClickCount: 0,
        SimulatedClicksOnCurrentLine: 0,
        WhitePixelCount: 0,
        DeltaWhitePixels: 0,
        SeparatorWidthNorm: 0.0,
        RightGapRatio: 1.0,
        FillRatio: 0.0,
        HasSeparator: false,
        HasBottomDiamond: false,
        HasTopLeftControl: false,
        CaptureAndAnalyzeMs: 0.0,
        Reason: "Waiting",
        TimestampUtc: DateTimeOffset.MinValue);
}

public sealed record DialogueTransitionLogEntry(
    DateTimeOffset TimestampUtc,
    DialogueDiagnosticState State,
    bool SimulatedClick,
    int WhitePixelCount,
    int DeltaWhitePixels,
    double RightGapRatio,
    string Reason);
