using GenshinOverlay.Core.Config;
using GenshinOverlay.Core.Macros;

namespace GenshinOverlay.Tests;

public class MacroEngineTests
{
    private const int VkF = 0x46;
    private const int Vk1 = 0x31;
    private const int Vk2 = 0x32;
    private const int VkE = 0x45;

    private sealed class RecordingSender : IMacroInputSender
    {
        public readonly Lock Sync = new();
        public List<(bool Down, int Vk)> Events { get; } = [];
        public TaskCompletionSource FirstDown { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void SendKeyDown(int virtualKey)
        {
            lock (Sync)
            {
                Events.Add((true, virtualKey));
            }
            FirstDown.TrySetResult();
        }

        public void SendKeyUp(int virtualKey)
        {
            lock (Sync)
            {
                Events.Add((false, virtualKey));
            }
        }

        public int CountDowns(int vk)
        {
            lock (Sync)
            {
                return Events.Count(e => e.Down && e.Vk == vk);
            }
        }

        public int CountUps(int vk)
        {
            lock (Sync)
            {
                return Events.Count(e => !e.Down && e.Vk == vk);
            }
        }
    }

    [Fact]
    public void Defaults_EngineDisabledByDefault()
    {
        var settings = new MacroSettings();
        Assert.False(settings.EngineEnabled);
        Assert.Empty(settings.Macros);
    }

    [Fact]
    public void TimingCalculator_RespectsJitterBoundsMinFloorAndDwellRange()
    {
        Assert.Equal(175, MacroTimingCalculator.ComputeJitteredDelayMs(200, 25, () => 0.0));
        Assert.Equal(200, MacroTimingCalculator.ComputeJitteredDelayMs(200, 25, () => 0.5));
        Assert.Equal(225, MacroTimingCalculator.ComputeJitteredDelayMs(200, 25, () => 1.0));
        Assert.Equal(MacroTimingCalculator.MinDelayMs, MacroTimingCalculator.ComputeJitteredDelayMs(20, 50, () => 0.0));
        Assert.Equal(200, MacroTimingCalculator.ComputeJitteredDelayMs(200, 0, () => 0.99));

        Assert.Equal(MacroTimingCalculator.MinDwellMs, MacroTimingCalculator.ComputeKeyDwellMs(() => 0.0));
        Assert.Equal(MacroTimingCalculator.MaxDwellMs, MacroTimingCalculator.ComputeKeyDwellMs(() => 1.0));
    }

    [Fact]
    public void Engine_IgnoresTriggersWhenDisabledOrGateClosed()
    {
        var sender = new RecordingSender();
        using var engine = new MacroEngine(sender, () => 0.5, (_, _) => Task.CompletedTask);

        var settings = new MacroSettings
        {
            EngineEnabled = false,
            Macros = [MacroSettings.CreateSampleAutoInteract()]
        };

        engine.Configure(settings);
        engine.SetGateOpen(true);
        engine.OnKeyDown(VkF, HotkeyModifiers.Alt);
        Assert.Empty(engine.GetRunningMacroIds());
        Assert.Empty(sender.Events);

        settings.EngineEnabled = true;
        engine.Configure(settings);
        engine.SetGateOpen(false);
        engine.OnKeyDown(VkF, HotkeyModifiers.Alt);
        Assert.Empty(engine.GetRunningMacroIds());
        Assert.Empty(sender.Events);
    }

    [Fact]
    public async Task ToggleRepeat_StartsOnAltF_IgnoresRepeat_AndPairsKeyUpOnFocusLoss()
    {
        var sender = new RecordingSender();
        var holdGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var engine = new MacroEngine(
            sender,
            () => 0.5,
            async (_, ct) =>
            {
                await holdGate.Task.WaitAsync(ct);
            });

        var sample = MacroSettings.CreateSampleAutoInteract();
        engine.Configure(new MacroSettings { EngineEnabled = true, Macros = [sample] });
        engine.SetGateOpen(true);

        // Plain F (no Alt) does not trigger
        engine.OnKeyDown(VkF, HotkeyModifiers.None);
        engine.OnKeyUp(VkF);
        Assert.Empty(engine.GetRunningMacroIds());

        // Alt+F starts toggle repeat
        engine.OnKeyDown(VkF, HotkeyModifiers.Alt);
        Assert.Contains(sample.Id, engine.GetRunningMacroIds());

        // OS key repeat while still held must NOT toggle off
        engine.OnKeyDown(VkF, HotkeyModifiers.Alt);
        Assert.Contains(sample.Id, engine.GetRunningMacroIds());

        await sender.FirstDown.Task.WaitAsync(TimeSpan.FromSeconds(2));

        // Focus loss cancels mid-press and MUST still release F!
        engine.SetGateOpen(false);
        Assert.Empty(engine.GetRunningMacroIds());

        // Allow finally block to finish sending KeyUp
        await WaitUntilAsync(() => sender.CountUps(VkF) == sender.CountDowns(VkF));
        Assert.Equal(1, sender.CountDowns(VkF));
        Assert.Equal(1, sender.CountUps(VkF));
    }

    [Fact]
    public async Task HoldRepeat_RunsOnKeyDown_StopsOnKeyUp()
    {
        var sender = new RecordingSender();
        var dwellGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var engine = new MacroEngine(
            sender,
            () => 0.5,
            (_, ct) => dwellGate.Task.WaitAsync(ct));

        var holdMacro = new MacroDefinition
        {
            Name = "Hold F",
            Mode = MacroMode.HoldRepeat,
            TriggerModifiers = HotkeyModifiers.None,
            TriggerVirtualKey = VkF,
            TargetVirtualKey = VkF,
            IntervalMs = 100,
            JitterMs = 10
        };

        engine.Configure(new MacroSettings { EngineEnabled = true, Macros = [holdMacro] });
        engine.SetGateOpen(true);

        engine.OnKeyDown(VkF, HotkeyModifiers.None);
        Assert.Contains(holdMacro.Id, engine.GetRunningMacroIds());
        await sender.FirstDown.Task.WaitAsync(TimeSpan.FromSeconds(2));

        engine.OnKeyUp(VkF);
        Assert.Empty(engine.GetRunningMacroIds());

        await WaitUntilAsync(() => sender.CountUps(VkF) == sender.CountDowns(VkF));
        Assert.Equal(1, sender.CountDowns(VkF));
        Assert.Equal(1, sender.CountUps(VkF));
    }

    [Fact]
    public async Task SimpleSequence_ExecutesOrderedStepsWithJitteredDelays()
    {
        var sender = new RecordingSender();
        var recordedDelays = new List<int>();
        using var engine = new MacroEngine(
            sender,
            () => 1.0, // max positive jitter
            (ms, _) =>
            {
                lock (sender.Sync)
                {
                    recordedDelays.Add(ms);
                }
                return Task.CompletedTask;
            });

        var seq = new MacroDefinition
        {
            Name = "Quick Combo",
            Mode = MacroMode.SimpleSequence,
            TriggerModifiers = HotkeyModifiers.Control,
            TriggerVirtualKey = Vk1,
            JitterMs = 20,
            SequenceSteps =
            [
                new MacroSequenceStep { VirtualKey = Vk1, DelayAfterMs = 100 },
                new MacroSequenceStep { VirtualKey = VkE, DelayAfterMs = 150 },
                new MacroSequenceStep { VirtualKey = Vk2, DelayAfterMs = 80 }
            ]
        };

        engine.Configure(new MacroSettings { EngineEnabled = true, Macros = [seq] });
        engine.SetGateOpen(true);

        engine.OnKeyDown(Vk1, HotkeyModifiers.Control);
        await WaitUntilAsync(() => !engine.GetRunningMacroIds().Contains(seq.Id));

        Assert.Equal(
            [(true, Vk1), (false, Vk1), (true, VkE), (false, VkE), (true, Vk2), (false, Vk2)],
            sender.Events);

        // Expect: dwell(34), step1(100+20), dwell(34), step2(150+20), dwell(34)
        Assert.Equal([34, 120, 34, 170, 34], recordedDelays);
    }

    [Fact]
    public void MacroDefinitionAndSettings_NormalizeAndCloneCornerMarkers()
    {
        var settings = new MacroSettings { IndicatorSizeDip = 100 };
        var def = new MacroDefinition
        {
            Name = "Corner Test",
            IndicatorCorner = (MacroIndicatorCorner)99,
            IndicatorColorHex = "invalid"
        };
        settings.Macros.Add(def);
        settings.Normalize();

        Assert.Equal(48, settings.IndicatorSizeDip);
        Assert.Equal(MacroIndicatorCorner.None, def.IndicatorCorner);
        Assert.Equal(MacroDefinition.DefaultIndicatorColorHex, def.IndicatorColorHex);

        def.IndicatorCorner = MacroIndicatorCorner.TopRight;
        def.IndicatorColorHex = "#38bdf8";
        def.Normalize();
        var clone = def.Clone();

        Assert.Equal(MacroIndicatorCorner.TopRight, clone.IndicatorCorner);
        Assert.Equal("#38BDF8", clone.IndicatorColorHex);
        Assert.Equal("Top-Right", MacroDefinition.FormatIndicatorCornerName(clone.IndicatorCorner));

        var sample = MacroSettings.CreateSampleAutoInteract();
        Assert.Equal(MacroIndicatorCorner.BottomLeft, sample.IndicatorCorner);
        Assert.Equal(MacroDefinition.DefaultIndicatorColorHex, sample.IndicatorColorHex);
    }

    [Fact]
    public void MacroSettings_PersistRoundTripInConfigStore()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "GenshinMacroTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var store = new AppConfigStore(Path.Combine(tempDir, "config.json"));
            var config = new AppConfig();
            config.Macros.EngineEnabled = true;
            config.Macros.Macros.Add(MacroSettings.CreateSampleAutoInteract());
            config.Macros.Macros.Add(new MacroDefinition
            {
                Name = "Seq Test",
                Mode = MacroMode.SimpleSequence,
                TriggerModifiers = HotkeyModifiers.Control | HotkeyModifiers.Shift,
                TriggerVirtualKey = VkE,
                JitterMs = 15,
                SequenceSteps =
                [
                    new MacroSequenceStep { VirtualKey = Vk1, DelayAfterMs = 120 },
                    new MacroSequenceStep { VirtualKey = VkE, DelayAfterMs = 90 }
                ]
            });

            store.Save(config);
            var loaded = store.Load();

            Assert.True(loaded.Macros.EngineEnabled);
            Assert.Equal(2, loaded.Macros.Macros.Count);
            Assert.Equal(MacroMode.ToggleRepeat, loaded.Macros.Macros[0].Mode);
            Assert.Equal(25, loaded.Macros.Macros[0].JitterMs);
            Assert.Equal(2, loaded.Macros.Macros[1].SequenceSteps.Count);
            Assert.Equal(120, loaded.Macros.Macros[1].SequenceSteps[0].DelayAfterMs);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 2000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("Condition was not met in time.");
            }

            await Task.Delay(5);
        }
    }
}
