using GenshinOverlay.Core.Models;

namespace GenshinOverlay.Core.Monitoring;

public enum GameRunStatus
{
    NotRunning,
    RunningBackground,
    RunningFocused
}

public sealed record GameProcessSnapshot(
    bool IsRunning,
    bool IsForeground,
    int? ProcessId,
    string? ProcessName,
    nint MainWindowHandle,
    ScreenRect ClientRect)
{
    public static readonly GameProcessSnapshot NotRunning = new(
        IsRunning: false,
        IsForeground: false,
        ProcessId: null,
        ProcessName: null,
        MainWindowHandle: 0,
        ClientRect: default);

    public GameRunStatus Status => !IsRunning
        ? GameRunStatus.NotRunning
        : IsForeground
            ? GameRunStatus.RunningFocused
            : GameRunStatus.RunningBackground;
}
