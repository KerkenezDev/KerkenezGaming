using GenshinOverlay.Core.Config;
using GenshinOverlay.Core.Models;
using GenshinOverlay.Core.Vision;

namespace GenshinOverlay.Tests;

public class PartyHudDetectorTests
{
    [Theory]
    [InlineData(1920, 1080, PartySlotIndex.Slot1)]
    [InlineData(1920, 1080, PartySlotIndex.Slot2)]
    [InlineData(2560, 1440, PartySlotIndex.Slot3)]
    [InlineData(2560, 1600, PartySlotIndex.Slot2)]
    [InlineData(3440, 1440, PartySlotIndex.Slot4)]
    [InlineData(1280, 720, PartySlotIndex.Slot1)]
    public void Detect_SyntheticFullParty_AnchorsAll4SlotsAcrossResolutions(
        int clientW, int clientH, PartySlotIndex activeSlot)
    {
        var client = new ScreenRect(0, 0, clientW, clientH);
        var roi = PartyHudDetector.ComputeSearchRoi(client);
        var frame = CreateBlankFrame(client, roi);

        var (boxW, boxH, boxX, slot1Y, pitch) = ComputeSyntheticPartyLayout(clientW, clientH);

        for (var i = 1; i <= 4; i++)
        {
            var slot = (PartySlotIndex)i;
            var y = (int)Math.Round(slot1Y + ((i - 1) * pitch));
            var isDimmedActive = slot == activeSlot;
            DrawSyntheticBox(frame, new ScreenRect(boxX - roi.X, y - roi.Y, boxW, boxH), slot, isDimmedActive);
        }

        var result = PartyHudDetector.Detect(frame, dpiScale: 1.25);

        Assert.True(result.IsHudVisible);
        Assert.False(result.IsPartialPartyWarning);
        Assert.Equal(activeSlot, result.DetectedActiveSlot);
        Assert.Equal(4, result.SlotBoxes.Count);
        Assert.Equal(4, result.RightStripRects.Count);

        for (var i = 1; i <= 4; i++)
        {
            var slot = (PartySlotIndex)i;
            var expectedY = (int)Math.Round(slot1Y + ((i - 1) * pitch));
            var box = result.SlotBoxes[slot];
            Assert.InRange(Math.Abs(box.X - boxX), 0, 2);
            Assert.InRange(Math.Abs(box.Y - expectedY), 0, 2);
            Assert.InRange(Math.Abs(box.Width - boxW), 0, 2);
            Assert.InRange(Math.Abs(box.Height - boxH), 0, 2);

            var strip = result.RightStripRects[slot];
            Assert.True(strip.X >= box.Right);
            Assert.Equal(box.Y, strip.Y);
            Assert.Equal(box.Height, strip.Height);
        }

        // Lightweight auto-hide check succeeds on visible HUD and fails on blank frame.
        var cacheKey = HudCacheKey.FromDpi(clientW, clientH, 1.25);
        var cached = CachedHudCalibration.FromDetection(result, cacheKey);
        var visibleCheck = PartyHudDetector.VerifyCalibrationVisible(frame, cached);
        Assert.True(visibleCheck.IsVisible);

        var blank = CreateBlankFrame(client, roi);
        var hiddenCheck = PartyHudDetector.VerifyCalibrationVisible(blank, cached);
        Assert.False(hiddenCheck.IsVisible);
        Assert.True(hiddenCheck.SuggestRedetect);
    }

    [Fact]
    public void Detect_PartialCoopParty_1And2Boxes_FlagsPartialPartyWarning()
    {
        var client = new ScreenRect(0, 0, 2560, 1440);
        var roi = PartyHudDetector.ComputeSearchRoi(client);
        var (boxW, boxH, boxX, slot1Y, pitch) = ComputeSyntheticPartyLayout(client.Width, client.Height);

        // 2-box co-op party (Slots 1 and 2)
        var twoBoxFrame = CreateBlankFrame(client, roi);
        DrawSyntheticBox(twoBoxFrame, new ScreenRect(boxX - roi.X, slot1Y - roi.Y, boxW, boxH), PartySlotIndex.Slot1, false);
        DrawSyntheticBox(twoBoxFrame, new ScreenRect(boxX - roi.X, (int)Math.Round(slot1Y + pitch) - roi.Y, boxW, boxH), PartySlotIndex.Slot2, false);

        var twoResult = PartyHudDetector.Detect(twoBoxFrame, dpiScale: 1.0);
        Assert.True(twoResult.IsHudVisible);
        Assert.True(twoResult.IsPartialPartyWarning);
        Assert.Equal(2, twoResult.SlotBoxes.Count);
        Assert.True(twoResult.SlotBoxes.ContainsKey(PartySlotIndex.Slot1));
        Assert.True(twoResult.SlotBoxes.ContainsKey(PartySlotIndex.Slot2));

        // 1-box co-op party (Slot 3)
        var oneBoxFrame = CreateBlankFrame(client, roi);
        DrawSyntheticBox(oneBoxFrame, new ScreenRect(boxX - roi.X, (int)Math.Round(slot1Y + (2 * pitch)) - roi.Y, boxW, boxH), PartySlotIndex.Slot3, false);

        var oneResult = PartyHudDetector.Detect(oneBoxFrame, dpiScale: 1.0);
        Assert.True(oneResult.IsHudVisible);
        Assert.True(oneResult.IsPartialPartyWarning);
        Assert.Single(oneResult.SlotBoxes);
        Assert.True(oneResult.SlotBoxes.ContainsKey(PartySlotIndex.Slot3));
    }

    [Fact]
    public void Detect_LowerMinigameBoxes_AndBlankFrame_ReturnHidden()
    {
        var client = new ScreenRect(0, 0, 2560, 1600);
        var roi = PartyHudDetector.ComputeSearchRoi(client);

        // Verify ROI excludes minigame vertical band (0.69H..0.85H)
        Assert.True(roi.Bottom <= (int)Math.Ceiling(client.Height * 0.65) + 1);

        var blank = CreateBlankFrame(client, roi);
        Assert.False(PartyHudDetector.Detect(blank, 1.0).IsHudVisible);
    }

    [Fact]
    public void HudGeometryCache_SeparatesKeysByResolutionAndDpi_AndPersistsInConfig()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "GenshinHudCacheTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var configPath = Path.Combine(tempDir, "config.json");
            var store = new AppConfigStore(configPath);
            var config = new AppConfig();
            var cache = new HudGeometryCache(config);

            var r1 = new HudDetectionResult(
                true, false, PartySlotIndex.Slot2,
                new ScreenRect(100, 50, 1920, 1080), 1.0,
                new Dictionary<PartySlotIndex, ScreenRect>
                {
                    [PartySlotIndex.Slot1] = new(100 + 1850, 50 + 330, 30, 26),
                    [PartySlotIndex.Slot2] = new(100 + 1850, 50 + 412, 30, 26),
                    [PartySlotIndex.Slot3] = new(100 + 1850, 50 + 494, 30, 26),
                    [PartySlotIndex.Slot4] = new(100 + 1850, 50 + 576, 30, 26)
                },
                HudDetectionResult.EmptyRects, 3, false);

            cache.Set(r1);

            // Partial-party detections must NOT overwrite a valid 4-slot cached fit.
            var partial = new HudDetectionResult(
                true, true, null,
                new ScreenRect(100, 50, 1920, 1080), 1.0,
                new Dictionary<PartySlotIndex, ScreenRect>
                {
                    [PartySlotIndex.Slot1] = new(100 + 1850, 50 + 400, 30, 26)
                },
                HudDetectionResult.EmptyRects, 1, false);
            cache.Set(partial);

            store.Save(config);

            var loaded = store.Load();
            var loadedCache = new HudGeometryCache(loaded);

            Assert.True(loadedCache.TryGet(HudCacheKey.FromDpi(1920, 1080, 1.0), out var entry));
            Assert.False(entry!.IsPartialPartyWarning);
            Assert.Equal(4, entry.GetClientRelativeSlots().Count);
            Assert.False(loadedCache.TryGet(HudCacheKey.FromDpi(1920, 1080, 1.25), out _));
            Assert.False(loadedCache.TryGet(HudCacheKey.FromDpi(2560, 1600, 1.0), out _));

            // Moving a windowed client shifts screen coordinates automatically from client-relative cache!
            var moved = HudGeometryCache.ToResult(entry!, new ScreenRect(200, 100, 1920, 1080), 1.0, 3);
            Assert.True(moved.FromCache);
            Assert.Equal(200 + 1850, moved.SlotBoxes[PartySlotIndex.Slot1].X);
            Assert.Equal(100 + 330, moved.SlotBoxes[PartySlotIndex.Slot1].Y);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void RealReferenceScreenshots_MatchExpectedPartyHudAndAutoHideCases()
    {
        var refsDir = FindReferencesDirectory();
        if (refsDir is null)
        {
            // Reference screenshots are local-only (.gitignored); pass gracefully in CI.
            return;
        }

        // Positive: 4-slot party HUD (active slot 2 is dimmed)
        var positivePath = Path.Combine(refsDir, "Screenshot 2026-12-19 162348.png");
        if (File.Exists(positivePath))
        {
            var frame = TestPngLoader.LoadRoiAsBgraFrame(positivePath);
            var res = PartyHudDetector.Detect(frame, dpiScale: 1.0);

            Assert.True(res.IsHudVisible, "Expected party HUD to be detected in Screenshot 2026-12-19 162348.png");
            Assert.False(res.IsPartialPartyWarning);
            Assert.Equal(PartySlotIndex.Slot2, res.DetectedActiveSlot);
            Assert.Equal(4, res.SlotBoxes.Count);

            var expectedYs = new Dictionary<PartySlotIndex, int>
            {
                [PartySlotIndex.Slot1] = 492,
                [PartySlotIndex.Slot2] = 613,
                [PartySlotIndex.Slot3] = 735,
                [PartySlotIndex.Slot4] = 857
            };

            foreach (var (slot, expectedY) in expectedYs)
            {
                var box = res.SlotBoxes[slot];
                Assert.InRange(Math.Abs(box.X - 2476), 0, 3);
                Assert.InRange(Math.Abs(box.Y - expectedY), 0, 3);
                Assert.InRange(Math.Abs(box.Width - 40), 0, 3);
                Assert.InRange(Math.Abs(box.Height - 34), 0, 3);
            }
        }

        // Negative: Map, Minigame, Dialogue, Cutscene screenshots MUST all return hidden
        var negativeFiles = new[]
        {
            "Screenshot 2026-12-19 162716.png", // Map
            "Screenshot 2026-12-19 223240.png", // Minigame weapon boxes [1][2][3]
            "Screenshot 2026-12-19 232019.png", // Minigame weapon boxes [1][2][3]
            "Screenshot 2026-12-19 225006.png", // Dialogue
            "Screenshot 2026-12-19 225009.png", // Dialogue mid-typing
            "Screenshot 2026-12-19 225012.png", // Dialogue mid-typing
            "Screenshot 2026-12-19 230239.png", // Dialogue
            "Screenshot 2026-12-19 230242.png", // Dialogue
            "Screenshot 2026-12-19 235326.png"  // Cutscene
        };

        foreach (var fileName in negativeFiles)
        {
            var fullPath = Path.Combine(refsDir, fileName);
            if (!File.Exists(fullPath))
            {
                continue;
            }

            var frame = TestPngLoader.LoadRoiAsBgraFrame(fullPath);
            var res = PartyHudDetector.Detect(frame, dpiScale: 1.0);
            Assert.False(res.IsHudVisible, $"Expected HUD hidden (no false positive) for {fileName}");
        }
    }

    private static (int BoxW, int BoxH, int BoxX, int Slot1Y, double Pitch) ComputeSyntheticPartyLayout(int w, int h)
    {
        var boxH = Math.Max(14, (int)Math.Round(h * 0.0213));
        var boxW = (int)Math.Round(boxH * 1.18);
        var boxX = w - (int)Math.Round(h * 0.052);
        var slot1Y = (int)Math.Round(h * 0.308);
        var pitch = h * 0.076;
        return (boxW, boxH, boxX, slot1Y, pitch);
    }

    private static BgraFrame CreateBlankFrame(ScreenRect client, ScreenRect roi)
    {
        var stride = roi.Width * 4;
        var pixels = new byte[stride * roi.Height];
        // Fill with dark teal overworld-like background
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 95;
            pixels[i + 1] = 75;
            pixels[i + 2] = 35;
            pixels[i + 3] = 255;
        }

        return new BgraFrame(pixels, roi.Width, roi.Height, stride, roi, client);
    }

    private static void DrawSyntheticBox(BgraFrame frame, ScreenRect rectInRoi, PartySlotIndex digit, bool isDimmed)
    {
        byte bgB = isDimmed ? (byte)190 : (byte)250;
        byte bgG = isDimmed ? (byte)172 : (byte)250;
        byte bgR = isDimmed ? (byte)145 : (byte)248;

        for (var y = rectInRoi.Y; y < rectInRoi.Bottom; y++)
        {
            var row = y * frame.Stride;
            for (var x = rectInRoi.X; x < rectInRoi.Right; x++)
            {
                var px = row + (x * 4);
                frame.Pixels[px] = bgB;
                frame.Pixels[px + 1] = bgG;
                frame.Pixels[px + 2] = bgR;
                frame.Pixels[px + 3] = 255;
            }
        }

        var mask = DigitTemplateMatcher.GetTemplateMask(digit);
        var aspect = DigitTemplateMatcher.GetExpectedAspect(digit);
        var glyphH = Math.Max(8, (int)Math.Round(rectInRoi.Height * 0.62));
        var glyphW = Math.Max(3, (int)Math.Round(glyphH * aspect));
        var gx0 = rectInRoi.X + ((rectInRoi.Width - glyphW) / 2);
        var gy0 = rectInRoi.Y + ((rectInRoi.Height - glyphH) / 2);

        for (var y = 0; y < glyphH; y++)
        {
            var ty = Math.Min(DigitTemplateMatcher.TemplateHeight - 1, (y * DigitTemplateMatcher.TemplateHeight) / glyphH);
            for (var x = 0; x < glyphW; x++)
            {
                var tx = Math.Min(DigitTemplateMatcher.TemplateWidth - 1, (x * DigitTemplateMatcher.TemplateWidth) / glyphW);
                if (mask[(ty * DigitTemplateMatcher.TemplateWidth) + tx])
                {
                    var px = ((gy0 + y) * frame.Stride) + ((gx0 + x) * 4);
                    frame.Pixels[px] = 45;
                    frame.Pixels[px + 1] = 40;
                    frame.Pixels[px + 2] = 35;
                    frame.Pixels[px + 3] = 255;
                }
            }
        }
    }

    private static string? FindReferencesDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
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
