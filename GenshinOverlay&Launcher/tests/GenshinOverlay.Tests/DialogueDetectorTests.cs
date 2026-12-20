using GenshinOverlay.Core.Models;
using GenshinOverlay.Core.Vision;

namespace GenshinOverlay.Tests;

public class DialogueDetectorTests
{
    [Theory]
    [InlineData(1920, 1080)]
    [InlineData(2560, 1600)]
    [InlineData(3440, 1440)]
    [InlineData(1280, 720)]
    public void ComputeRois_StayWithinClientBoundsAcrossAspectRatios(int width, int height)
    {
        var client = new ScreenRect(0, 0, width, height);
        var bottom = DialogueDetector.ComputeBottomRoi(client);
        var topLeft = DialogueDetector.ComputeTopLeftRoi(client);

        Assert.False(bottom.IsEmpty);
        Assert.True(bottom.X >= 0 && bottom.Y >= 0);
        Assert.True(bottom.Right <= width && bottom.Bottom <= height);
        // Horizontally centered for ultrawide as well
        Assert.InRange(Math.Abs((bottom.X + bottom.Right) - width), 0, 2);

        Assert.False(topLeft.IsEmpty);
        Assert.True(topLeft.X >= 0 && topLeft.Y >= 0);
        Assert.True(topLeft.Right <= width && topLeft.Bottom <= height);
    }

    [Fact]
    public void RealReferenceScreenshots_ClassifyDialogueRevealedTypingAndNegativeCases()
    {
        var refsDir = FindReferencesDirectory();
        if (refsDir is null)
        {
            // Local-only (.gitignored); pass gracefully in CI.
            return;
        }

        // Complete / revealed dialogue screenshots
        foreach (var file in new[]
        {
            "Screenshot 2026-12-19 225006.png",
            "Screenshot 2026-12-19 230239.png",
            "Screenshot 2026-12-19 230242.png"
        })
        {
            var m = AnalyzeReference(Path.Combine(refsDir, file));
            Assert.True(m.HasSeparator, $"Expected separator in {file}");
            Assert.True(m.HasBottomDiamond, $"Expected bottom diamond in {file}");
            Assert.True(m.HasTopLeftControl, $"Expected top-left control in {file}");
            Assert.True(m.IsDialogueActive, $"Expected IsDialogueActive in {file}");
            Assert.False(m.IsLine1Incomplete, $"Expected complete line in {file} (leftGap={m.LeftGapRatio:F2}, rightGap={m.RightGapRatio:F2})");
        }

        // Actively typing (incomplete line 1) dialogue screenshots
        foreach (var file in new[]
        {
            "Screenshot 2026-12-19 225009.png",
            "Screenshot 2026-12-19 225012.png"
        })
        {
            var m = AnalyzeReference(Path.Combine(refsDir, file));
            Assert.True(m.HasSeparator, $"Expected separator in {file}");
            Assert.True(m.HasBottomDiamond, $"Expected bottom diamond in {file}");
            Assert.True(m.HasTopLeftControl, $"Expected top-left control in {file}");
            Assert.True(m.IsDialogueActive, $"Expected IsDialogueActive in {file}");
            Assert.True(m.IsLine1Incomplete, $"Expected incomplete typing line in {file} (leftGap={m.LeftGapRatio:F2}, rightGap={m.RightGapRatio:F2})");
        }

        // Non-dialogue screenshots (overworld, map, minigame, cutscene without dialogue)
        foreach (var file in new[]
        {
            "Screenshot 2026-12-19 162348.png",
            "Screenshot 2026-12-19 162716.png",
            "Screenshot 2026-12-19 223240.png",
            "Screenshot 2026-12-19 232019.png",
            "Screenshot 2026-12-19 235326.png"
        })
        {
            var m = AnalyzeReference(Path.Combine(refsDir, file));
            Assert.False(m.HasSeparator, $"Unexpected separator in {file} (y={m.SeparatorY}, density={m.SeparatorGoldDensity:F2})");
            Assert.False(m.IsDialogueActive, $"Unexpected IsDialogueActive in {file}");
        }
    }

    [Fact]
    public void StateTracker_TypingWithSpacePause_EmitsOneClickThenLocksOnReveal()
    {
        var tracker = new DialogueStateTracker();
        var t0 = DateTimeOffset.UtcNow;

        // Tick 0: line starts incomplete
        var s0 = tracker.Update(Measure(sep: true, diamond: true, px: 300, rightGap: 0.65, incomplete: true), t0);
        Assert.Equal(DialogueDiagnosticState.LineStarting, s0.State);
        Assert.False(s0.WouldClickNow);

        // Tick 1 (+50ms): growing
        var s1 = tracker.Update(Measure(sep: true, diamond: true, px: 420, rightGap: 0.58, incomplete: true), t0.AddMilliseconds(50));
        Assert.Equal(DialogueDiagnosticState.LineStarting, s1.State);
        Assert.False(s1.WouldClickNow);

        // Tick 2 (+100ms): space pause (delta = 0), but space bridge + incomplete keeps Typing & fires 1st click
        var s2 = tracker.Update(Measure(sep: true, diamond: true, px: 420, rightGap: 0.58, incomplete: true), t0.AddMilliseconds(100));
        Assert.Equal(DialogueDiagnosticState.Typing, s2.State);
        Assert.True(s2.WouldClickNow);
        Assert.Equal(1, s2.SimulatedClickCount);

        // Tick 3 (+150ms): reveal jump snaps text to full!
        var s3 = tracker.Update(Measure(sep: true, diamond: true, px: 2100, rightGap: 0.04, incomplete: false), t0.AddMilliseconds(150));
        Assert.Equal(DialogueDiagnosticState.Revealed, s3.State);
        Assert.False(s3.WouldClickNow);

        // Tick 4 (+300ms): static revealed line never clicks again
        var s4 = tracker.Update(Measure(sep: true, diamond: true, px: 2105, rightGap: 0.04, incomplete: false), t0.AddMilliseconds(300));
        Assert.Equal(DialogueDiagnosticState.Revealed, s4.State);
        Assert.False(s4.WouldClickNow);
        Assert.Equal(1, s4.SimulatedClickCount);
    }

    [Fact]
    public void StateTracker_EatenClick_RetriesAfterInterval_AndRespectsMaxCap()
    {
        var tracker = new DialogueStateTracker();
        var t0 = DateTimeOffset.UtcNow;

        tracker.Update(Measure(sep: true, diamond: true, px: 200, rightGap: 0.70, incomplete: true), t0);
        tracker.Update(Measure(sep: true, diamond: true, px: 300, rightGap: 0.65, incomplete: true), t0.AddMilliseconds(50));

        // 1st simulated click at +100ms
        var c1 = tracker.Update(Measure(sep: true, diamond: true, px: 400, rightGap: 0.60, incomplete: true), t0.AddMilliseconds(100));
        Assert.True(c1.WouldClickNow);
        Assert.Equal(1, c1.SimulatedClicksOnCurrentLine);

        // +200ms (only 100ms since click): must NOT retry yet
        var wait = tracker.Update(Measure(sep: true, diamond: true, px: 500, rightGap: 0.55, incomplete: true), t0.AddMilliseconds(200));
        Assert.False(wait.WouldClickNow);

        // +300ms (200ms since click): retry #2
        var c2 = tracker.Update(Measure(sep: true, diamond: true, px: 600, rightGap: 0.50, incomplete: true), t0.AddMilliseconds(300));
        Assert.True(c2.WouldClickNow);
        Assert.Equal(2, c2.SimulatedClicksOnCurrentLine);

        // +500ms: retry #3
        var c3 = tracker.Update(Measure(sep: true, diamond: true, px: 700, rightGap: 0.45, incomplete: true), t0.AddMilliseconds(500));
        Assert.True(c3.WouldClickNow);
        Assert.Equal(3, c3.SimulatedClicksOnCurrentLine);

        // +750ms: capped at 3 clicks/line
        var capped = tracker.Update(Measure(sep: true, diamond: true, px: 800, rightGap: 0.40, incomplete: true), t0.AddMilliseconds(750));
        Assert.False(capped.WouldClickNow);
        Assert.Equal(3, capped.SimulatedClicksOnCurrentLine);
    }

    [Fact]
    public void StateTracker_AlreadyFullStaticLine_AndChoiceScreen_NeverClick()
    {
        var tracker = new DialogueStateTracker();
        var t0 = DateTimeOffset.UtcNow;

        // Static full line
        for (var i = 0; i < 6; i++)
        {
            var s = tracker.Update(Measure(sep: true, diamond: true, px: 1200, rightGap: 0.04, incomplete: false), t0.AddMilliseconds(i * 50));
            Assert.Equal(DialogueDiagnosticState.Revealed, s.State);
            Assert.False(s.WouldClickNow);
        }

        // Choice / locked screen (separator present, bottom diamond absent)
        var choice = tracker.Update(Measure(sep: true, diamond: false, px: 500, rightGap: 0.50, incomplete: true), t0.AddMilliseconds(350));
        Assert.Equal(DialogueDiagnosticState.WaitingChoiceOrLock, choice.State);
        Assert.False(choice.WouldClickNow);
        Assert.Equal(0, choice.SimulatedClickCount);
    }

    [Fact]
    public void StateTracker_NewLineSeparatorChange_ResetsLockout()
    {
        var tracker = new DialogueStateTracker();
        var t0 = DateTimeOffset.UtcNow;

        // Line 1 already revealed
        var l1 = tracker.Update(Measure(sep: true, diamond: true, px: 2000, rightGap: 0.04, incomplete: false, sepWidth: 0.65), t0);
        Assert.Equal(DialogueDiagnosticState.Revealed, l1.State);

        // Line 2 has noticeably different separator width & starts incomplete
        var l2a = tracker.Update(Measure(sep: true, diamond: true, px: 250, rightGap: 0.60, incomplete: true, sepWidth: 0.42), t0.AddMilliseconds(100));
        Assert.Equal(DialogueDiagnosticState.LineStarting, l2a.State);

        var l2b = tracker.Update(Measure(sep: true, diamond: true, px: 380, rightGap: 0.52, incomplete: true, sepWidth: 0.42), t0.AddMilliseconds(200));
        Assert.Equal(DialogueDiagnosticState.Typing, l2b.State);
        Assert.True(l2b.WouldClickNow);
        Assert.Equal(1, l2b.SimulatedClickCount);
    }

    private static DialogueFrameMeasurement AnalyzeReference(string path)
    {
        var bottom = TestPngLoader.LoadRoiAsBgraFrame(path, DialogueDetector.ComputeBottomRoi);
        var topLeft = TestPngLoader.LoadRoiAsBgraFrame(path, DialogueDetector.ComputeTopLeftRoi);
        return DialogueDetector.AnalyzeFrame(bottom, topLeft);
    }

    private static DialogueFrameMeasurement Measure(
        bool sep,
        bool diamond,
        int px,
        double rightGap,
        bool incomplete,
        double sepWidth = 0.50) => new(
        HasSeparator: sep,
        HasBottomDiamond: diamond,
        HasTopLeftControl: sep,
        SeparatorY: sep ? 1360 : -1,
        SeparatorLeftX: 400,
        SeparatorRightX: 1800,
        SeparatorWidthNorm: sep ? sepWidth : 0.0,
        SeparatorGoldDensity: sep ? 0.85 : 0.0,
        OutlinedWhitePixelCount: px,
        LeftGapRatio: 0.04,
        RightGapRatio: rightGap,
        FillRatio: Math.Max(0.0, 1.0 - rightGap),
        IsLine1Incomplete: incomplete,
        IsDialogueActive: sep && diamond);

    private static string? FindReferencesDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 8 && dir is not null; i++)
        {
            var candidate = Path.Combine(dir.FullName, "references");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        return null;
    }
}
