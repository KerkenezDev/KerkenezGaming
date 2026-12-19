using GenshinOverlay.Core.Config;

namespace GenshinOverlay.Core.Macros;

public interface IMacroInputSender
{
    void SendKeyDown(int virtualKey);
    void SendKeyUp(int virtualKey);
}

/// <summary>
/// Primitive native macro engine supporting ToggleRepeat, HoldRepeat, and
/// SimpleSequence modes with randomized timing jitter and strict foreground gating.
/// </summary>
public sealed class MacroEngine : IDisposable
{
    private readonly Lock _sync = new();
    private readonly IMacroInputSender _sender;
    private readonly Func<double> _nextUnitRandom;
    private readonly Func<int, CancellationToken, Task> _delayAsync;

    private readonly Dictionary<string, MacroDefinition> _macros = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CancellationTokenSource> _running = new(StringComparer.Ordinal);
    private readonly HashSet<int> _heldTriggers = [];

    private bool _engineEnabled;
    private bool _isGateOpen;
    private bool _disposed;

    public bool EngineEnabled
    {
        get
        {
            lock (_sync)
            {
                return _engineEnabled;
            }
        }
    }

    public bool IsGateOpen
    {
        get
        {
            lock (_sync)
            {
                return _isGateOpen;
            }
        }
    }

    public event Action<IReadOnlyCollection<string>>? RunningMacrosChanged;

    public MacroEngine(
        IMacroInputSender sender,
        Func<double>? nextUnitRandom = null,
        Func<int, CancellationToken, Task>? delayAsync = null)
    {
        _sender = sender ?? throw new ArgumentNullException(nameof(sender));
        _nextUnitRandom = nextUnitRandom ?? (() => Random.Shared.NextDouble());
        _delayAsync = delayAsync ?? ((ms, ct) => Task.Delay(ms, ct));
    }

    public IReadOnlyCollection<string> GetRunningMacroIds()
    {
        lock (_sync)
        {
            return [.. _running.Keys];
        }
    }

    public void Configure(MacroSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        List<CancellationTokenSource> toCancel = [];
        string[]? snapshot = null;

        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _engineEnabled = settings.EngineEnabled;
            _macros.Clear();

            if (settings.Macros is not null)
            {
                foreach (var raw in settings.Macros)
                {
                    if (raw is null)
                    {
                        continue;
                    }

                    var copy = raw.Clone();
                    copy.Normalize();
                    _macros[copy.Id] = copy;
                }
            }

            // Stop any running macros that are disabled, deleted, or if the engine was disabled.
            foreach (var (id, cts) in _running.ToList())
            {
                if (!_engineEnabled || !_macros.TryGetValue(id, out var def) || !def.Enabled)
                {
                    _running.Remove(id);
                    toCancel.Add(cts);
                }
            }

            if (!_engineEnabled)
            {
                _heldTriggers.Clear();
            }

            if (toCancel.Count > 0)
            {
                snapshot = [.. _running.Keys];
            }
        }

        CancelAndDispose(toCancel);
        if (snapshot is not null)
        {
            RunningMacrosChanged?.Invoke(snapshot);
        }
    }

    public void SetGateOpen(bool isOpen)
    {
        var shouldStopAll = false;
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            if (_isGateOpen == isOpen)
            {
                return;
            }

            _isGateOpen = isOpen;
            if (!isOpen)
            {
                shouldStopAll = true;
            }
        }

        if (shouldStopAll)
        {
            StopAll();
        }
    }

    public void OnKeyDown(int virtualKey, HotkeyModifiers modifiers)
    {
        List<CancellationTokenSource> toCancel = [];
        List<(MacroDefinition Macro, CancellationTokenSource Cts)> toStart = [];
        string[]? snapshot = null;

        lock (_sync)
        {
            if (_disposed || !_engineEnabled || !_isGateOpen)
            {
                return;
            }

            // Ignore OS key-repeat while trigger key is already held.
            if (!_heldTriggers.Add(virtualKey))
            {
                return;
            }

            foreach (var macro in _macros.Values)
            {
                if (!macro.Enabled ||
                    macro.TriggerVirtualKey != virtualKey ||
                    macro.TriggerModifiers != modifiers)
                {
                    continue;
                }

                switch (macro.Mode)
                {
                    case MacroMode.ToggleRepeat:
                        if (_running.Remove(macro.Id, out var existingCts))
                        {
                            toCancel.Add(existingCts);
                        }
                        else
                        {
                            var cts = new CancellationTokenSource();
                            _running[macro.Id] = cts;
                            toStart.Add((macro.Clone(), cts));
                        }
                        break;

                    case MacroMode.HoldRepeat:
                        if (!_running.ContainsKey(macro.Id))
                        {
                            var cts = new CancellationTokenSource();
                            _running[macro.Id] = cts;
                            toStart.Add((macro.Clone(), cts));
                        }
                        break;

                    case MacroMode.SimpleSequence:
                        if (macro.SequenceSteps.Count > 0 && !_running.ContainsKey(macro.Id))
                        {
                            var cts = new CancellationTokenSource();
                            _running[macro.Id] = cts;
                            toStart.Add((macro.Clone(), cts));
                        }
                        break;
                }
            }

            if (toCancel.Count > 0 || toStart.Count > 0)
            {
                snapshot = [.. _running.Keys];
            }
        }

        CancelAndDispose(toCancel);

        foreach (var (macro, cts) in toStart)
        {
            _ = macro.Mode == MacroMode.SimpleSequence
                ? RunSequenceAsync(macro, cts)
                : RunRepeatAsync(macro, cts);
        }

        if (snapshot is not null)
        {
            RunningMacrosChanged?.Invoke(snapshot);
        }
    }

    public void OnKeyUp(int virtualKey)
    {
        List<CancellationTokenSource> toCancel = [];
        string[]? snapshot = null;

        lock (_sync)
        {
            _heldTriggers.Remove(virtualKey);

            foreach (var (id, cts) in _running.ToList())
            {
                if (_macros.TryGetValue(id, out var macro) &&
                    macro.Mode == MacroMode.HoldRepeat &&
                    macro.TriggerVirtualKey == virtualKey)
                {
                    _running.Remove(id);
                    toCancel.Add(cts);
                }
            }

            if (toCancel.Count > 0)
            {
                snapshot = [.. _running.Keys];
            }
        }

        CancelAndDispose(toCancel);
        if (snapshot is not null)
        {
            RunningMacrosChanged?.Invoke(snapshot);
        }
    }

    public void StopAll()
    {
        List<CancellationTokenSource> toCancel;
        var changed = false;

        lock (_sync)
        {
            _heldTriggers.Clear();
            changed = _running.Count > 0;
            toCancel = [.. _running.Values];
            _running.Clear();
        }

        CancelAndDispose(toCancel);
        if (changed)
        {
            RunningMacrosChanged?.Invoke([]);
        }
    }

    private async Task RunRepeatAsync(MacroDefinition macro, CancellationTokenSource cts)
    {
        var ct = cts.Token;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await TapKeyAsync(macro.TargetVirtualKey, ct).ConfigureAwait(false);
                var waitMs = MacroTimingCalculator.ComputeJitteredDelayMs(macro.IntervalMs, macro.JitterMs, _nextUnitRandom);
                await _delayAsync(waitMs, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on toggle-off, key-up, focus loss, or stop-all.
        }
        finally
        {
            CleanupCompletedRun(macro.Id, cts);
        }
    }

    private async Task RunSequenceAsync(MacroDefinition macro, CancellationTokenSource cts)
    {
        var ct = cts.Token;
        try
        {
            for (var i = 0; i < macro.SequenceSteps.Count && !ct.IsCancellationRequested; i++)
            {
                var step = macro.SequenceSteps[i];
                await TapKeyAsync(step.VirtualKey, ct).ConfigureAwait(false);

                if (i < macro.SequenceSteps.Count - 1)
                {
                    var waitMs = MacroTimingCalculator.ComputeJitteredDelayMs(step.DelayAfterMs, macro.JitterMs, _nextUnitRandom);
                    await _delayAsync(waitMs, ct).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on cancel/focus loss.
        }
        finally
        {
            CleanupCompletedRun(macro.Id, cts);
        }
    }

    private async Task TapKeyAsync(int virtualKey, CancellationToken ct)
    {
        var keyPressed = false;
        try
        {
            _sender.SendKeyDown(virtualKey);
            keyPressed = true;
            var dwellMs = MacroTimingCalculator.ComputeKeyDwellMs(_nextUnitRandom);
            await _delayAsync(dwellMs, ct).ConfigureAwait(false);
        }
        finally
        {
            if (keyPressed)
            {
                // Always release synthetic key so nothing ever gets stuck down on cancellation.
                _sender.SendKeyUp(virtualKey);
            }
        }
    }

    private void CleanupCompletedRun(string macroId, CancellationTokenSource cts)
    {
        string[]? snapshot = null;
        lock (_sync)
        {
            if (_running.TryGetValue(macroId, out var current) && ReferenceEquals(current, cts))
            {
                _running.Remove(macroId);
                snapshot = [.. _running.Keys];
            }
        }

        cts.Dispose();
        if (snapshot is not null)
        {
            RunningMacrosChanged?.Invoke(snapshot);
        }
    }

    private static void CancelAndDispose(List<CancellationTokenSource> list)
    {
        foreach (var cts in list)
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Completed concurrently.
            }
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        StopAll();
    }
}
