using GenshinOverlay.Core.Models;
using GenshinOverlay.Core.Monitoring;

namespace GenshinOverlay.Tests;

public class GameLifecycleTrackerTests
{
    [Fact]
    public void Update_NotRunningInitially_DoesNotRaiseSpuriousExit()
    {
        var tracker = new GameLifecycleTracker();
        var exitCount = 0;
        var stateCount = 0;
        tracker.GameExited += _ => exitCount++;
        tracker.StateChanged += _ => stateCount++;

        tracker.Update(GameProcessSnapshot.NotRunning);

        Assert.Equal(0, exitCount);
        Assert.Equal(0, stateCount);
        Assert.Equal(GameRunStatus.NotRunning, tracker.Current.Status);
    }

    [Fact]
    public void Update_FullLifecycle_EmitsExpectedEventsWithoutDuplicates()
    {
        var tracker = new GameLifecycleTracker();
        var events = new List<string>();
        tracker.GameStarted += s => events.Add($"start:{s.ProcessName}");
        tracker.GameExited += _ => events.Add("exit");
        tracker.FocusChanged += (focused, _) => events.Add($"focus:{focused}");

        var bg = new GameProcessSnapshot(true, false, 42, "GenshinImpact", 100, new ScreenRect(0, 0, 2560, 1600));
        var fg = bg with { IsForeground = true };

        tracker.Update(bg);
        tracker.Update(bg); // duplicate ignored
        tracker.Update(fg);
        tracker.Update(bg);
        tracker.Update(GameProcessSnapshot.NotRunning);
        tracker.Update(GameProcessSnapshot.NotRunning); // duplicate ignored

        Assert.Equal(
            ["start:GenshinImpact", "focus:True", "focus:False", "exit"],
            events);
    }

    [Fact]
    public void Update_StartedAlreadyFocused_AndExitedWhileFocused_EmitsFocusTransitions()
    {
        var tracker = new GameLifecycleTracker();
        var events = new List<string>();
        tracker.GameStarted += _ => events.Add("start");
        tracker.GameExited += _ => events.Add("exit");
        tracker.FocusChanged += (focused, _) => events.Add($"focus:{focused}");

        var fg = new GameProcessSnapshot(true, true, 99, "YuanShen", 200, new ScreenRect(0, 0, 1920, 1080));
        tracker.Update(fg);
        tracker.Update(GameProcessSnapshot.NotRunning);

        Assert.Equal(["start", "focus:True", "exit", "focus:False"], events);
    }
}
