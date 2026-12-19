namespace GenshinOverlay.Core.Monitoring;

public sealed class GameLifecycleTracker
{
    public GameProcessSnapshot Current { get; private set; } = GameProcessSnapshot.NotRunning;

    public event Action<GameProcessSnapshot>? GameStarted;
    public event Action<GameProcessSnapshot>? GameExited;
    public event Action<bool, GameProcessSnapshot>? FocusChanged;
    public event Action<GameProcessSnapshot>? StateChanged;

    public void Update(GameProcessSnapshot next)
    {
        ArgumentNullException.ThrowIfNull(next);

        var previous = Current;
        if (next == previous)
        {
            return;
        }

        Current = next;

        var started = !previous.IsRunning && next.IsRunning;
        var exited = previous.IsRunning && !next.IsRunning;
        var focusChanged = previous.IsForeground != next.IsForeground;

        if (started)
        {
            GameStarted?.Invoke(next);
        }

        if (exited)
        {
            GameExited?.Invoke(next);
        }

        if (focusChanged)
        {
            FocusChanged?.Invoke(next.IsForeground, next);
        }

        StateChanged?.Invoke(next);
    }
}
