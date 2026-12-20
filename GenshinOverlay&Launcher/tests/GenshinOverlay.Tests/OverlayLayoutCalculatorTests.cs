using GenshinOverlay.Core.Combat;
using GenshinOverlay.Core.Config;
using GenshinOverlay.Core.Models;
using GenshinOverlay.Core.Overlay;
using GenshinOverlay.Core.Vision;

namespace GenshinOverlay.Tests;

public class OverlayLayoutCalculatorTests
{
    [Fact]
    public void BuildFrame_HiddenWhenDisabledOrHudNotVisible()
    {
        var hud = CreateSampleHud(visible: false);
        var combat = CreateEmptyCombat();
        var settings = new OverlaySettings();

        Assert.False(OverlayLayoutCalculator.BuildFrame(hud, combat, settings, 1.0, 1.0).ShouldShowWindow);

        var visibleHud = CreateSampleHud(visible: true);
        settings.Enabled = false;
        Assert.False(OverlayLayoutCalculator.BuildFrame(visibleHud, combat, settings, 1.0, 1.0).ShouldShowWindow);

        settings.Enabled = true;
        settings.ShowWhiteBoxes = false;
        settings.ShowRightStrips = false;
        Assert.False(OverlayLayoutCalculator.BuildFrame(visibleHud, combat, settings, 1.0, 1.0).ShouldShowWindow);
    }

    [Fact]
    public void BuildFrame_WhiteBoxShowsOnlyWhenTicking_AndStripSplitsTopEToBottomQ()
    {
        var hud = CreateSampleHud(visible: true, isPartial: false);
        var slots = new Dictionary<PartySlotIndex, SlotTimerSnapshot>
        {
            [PartySlotIndex.Slot1] = new(
                PartySlotIndex.Slot1, "c1", "Neuv", true, 1, 1, true, false, 0, 0, true, 0, 0,
                ItemTimerPhase.Lasting, "Sacrificial Jade", 7.3, 10.0,
                new WhiteBoxTimerReadout(true, WhiteBoxTimerKind.ItemTimer, TimerVisualState.ItemLasting, "Item", 7.3, 10.0)),
            [PartySlotIndex.Slot2] = new(
                PartySlotIndex.Slot2, "c2", "Furina", false, 0, 1, false, true, 4.0, 20.0, false, 5.0, 15.0,
                ItemTimerPhase.Disabled, null, 0, 0,
                WhiteBoxTimerReadout.Idle)
        };
        var combat = new CombatEngineSnapshot(PartySlotIndex.Slot1, slots);
        var settings = new OverlaySettings
        {
            ShowWhiteBoxes = true,
            ShowRightStrips = true,
            StripWidthPx = 8,
            StripGapPx = 6,
            ShowDecimals = false
        };

        var plan = OverlayLayoutCalculator.BuildFrame(hud, combat, settings, 1.0, 1.0);

        Assert.True(plan.ShouldShowWindow);

        var s1 = plan.Slots[PartySlotIndex.Slot1];
        Assert.True(s1.ShowWhiteBox);
        Assert.Equal("8", s1.WhiteBoxText); // ceil(7.3)
        Assert.False(s1.ShowPartialPartyDot);
        Assert.True(s1.ShowStrip);
        Assert.True(s1.IsSkillReady);
        Assert.True(s1.IsBurstReady);
        Assert.Equal(0.0, s1.SkillCooldownFraction, 3);
        Assert.Equal(0.0, s1.BurstCooldownFraction, 3);
        Assert.True(s1.BurstStripRect.Top > s1.SkillStripRect.Bottom); // Top = E, Bottom = Q
        Assert.Equal(s1.WhiteBoxRect.Top, s1.SkillStripRect.Top, 2);
        Assert.Equal(s1.WhiteBoxRect.Bottom, s1.BurstStripRect.Bottom, 2);

        var s2 = plan.Slots[PartySlotIndex.Slot2];
        Assert.False(s2.ShowWhiteBox); // Idle white box hides so native box shows through!
        Assert.True(s2.ShowStrip);
        Assert.False(s2.IsSkillReady);
        Assert.Equal(0.2, s2.SkillCooldownFraction, 3); // 4/20
        Assert.False(s2.IsBurstReady);
        Assert.Equal(1.0 / 3.0, s2.BurstCooldownFraction, 3); // 5/15
    }

    [Theory]
    [InlineData(1.0, 1.0)]
    [InlineData(1.25, 1.25)]
    [InlineData(1.5, 1.5)]
    public void BuildFrame_ScalesWindowAndBoxesByDpi_AndHandlesWindowedOffset(double dpiX, double dpiY)
    {
        var client = new ScreenRect(150, 90, 1920, 1080);
        var slot1 = new ScreenRect(150 + 1850, 90 + 330, 30, 26);
        var hud = new HudDetectionResult(
            true, true, null, client, dpiX,
            new Dictionary<PartySlotIndex, ScreenRect> { [PartySlotIndex.Slot1] = slot1 },
            HudDetectionResult.EmptyRects, 1, false);

        var plan = OverlayLayoutCalculator.BuildFrame(hud, CreateEmptyCombat(), new OverlaySettings(), dpiX, dpiY);

        Assert.Equal(client.X / dpiX, plan.WindowDipRect.Left, 2);
        Assert.Equal(client.Y / dpiY, plan.WindowDipRect.Top, 2);
        Assert.Equal(client.Width / dpiX, plan.WindowDipRect.Width, 2);
        Assert.Equal(client.Height / dpiY, plan.WindowDipRect.Height, 2);

        var s1 = plan.Slots[PartySlotIndex.Slot1];
        Assert.True(s1.ShowPartialPartyDot);
        Assert.Equal(1850 / dpiX, s1.WhiteBoxRect.Left, 2);
        Assert.Equal(330 / dpiY, s1.WhiteBoxRect.Top, 2);
        Assert.Equal(30 / dpiX, s1.WhiteBoxRect.Width, 2);
        Assert.Equal(26 / dpiY, s1.WhiteBoxRect.Height, 2);
    }

    [Fact]
    public void FormatCountdown_HandlesIntegersDecimalsAndSubSecond()
    {
        Assert.Equal("10", OverlayLayoutCalculator.FormatCountdown(9.1, showDecimals: false));
        Assert.Equal("1", OverlayLayoutCalculator.FormatCountdown(1.0, showDecimals: false));
        Assert.Equal("0.8", OverlayLayoutCalculator.FormatCountdown(0.8, showDecimals: false));
        Assert.Equal("0.1", OverlayLayoutCalculator.FormatCountdown(0.01, showDecimals: false));
        Assert.Equal("7.3", OverlayLayoutCalculator.FormatCountdown(7.32, showDecimals: true));
        Assert.Equal("0", OverlayLayoutCalculator.FormatCountdown(0.0, showDecimals: true));
    }

    [Fact]
    public void OverlaySettings_Normalize_ClampsAndValidatesColors()
    {
        var s = new OverlaySettings
        {
            StripWidthPx = 99,
            StripGapPx = 0,
            Opacity = 0.01,
            RefreshRateHz = 144,
            BoxBackgroundHex = "not-a-color",
            ReadyColorHex = "#00ff00",
            FontFamily = "   "
        };

        s.Normalize();

        Assert.Equal(24, s.StripWidthPx);
        Assert.Equal(2, s.StripGapPx);
        Assert.Equal(0.20, s.Opacity, 3);
        Assert.Equal(60, s.RefreshRateHz);
        Assert.Equal(OverlaySettings.DefaultBoxBackgroundHex, s.BoxBackgroundHex);
        Assert.Equal("#00FF00", s.ReadyColorHex);
        Assert.Equal(OverlaySettings.DefaultFontFamily, s.FontFamily);
    }

    [Fact]
    public void BuildFrame_OnlySkillDurationEnabled_SplitsEWithTop20PercentTip_AndKeepsQSingle()
    {
        var hud = CreateSampleHud(visible: true);
        var slots = new Dictionary<PartySlotIndex, SlotTimerSnapshot>
        {
            [PartySlotIndex.Slot1] = new(
                PartySlotIndex.Slot1, "c1", "Furina", false, 0, 1, false, true, 10.0, 20.0, true, 0, 0,
                ItemTimerPhase.Disabled, null, 0, 0, WhiteBoxTimerReadout.Idle,
                HasSkillDuration: true, IsSkillDurationActive: true, SkillDurationRemainingSeconds: 20.0, SkillDurationTotalSeconds: 30.0)
        };

        var plan = OverlayLayoutCalculator.BuildFrame(
            hud,
            new CombatEngineSnapshot(PartySlotIndex.Slot1, slots),
            new OverlaySettings(),
            1.0,
            1.0);

        var s1 = plan.Slots[PartySlotIndex.Slot1];
        Assert.True(s1.HasSkillDurationTip);
        Assert.Equal(DurationTipState.Active, s1.SkillTipState);
        Assert.Equal(s1.WhiteBoxRect.Top, s1.SkillDurationTipRect.Top, 2);
        Assert.Equal(s1.WhiteBoxRect.Height * 0.20, s1.SkillDurationTipRect.Height, 2);
        Assert.True(s1.SkillStripRect.Top > s1.SkillDurationTipRect.Bottom);
        Assert.Equal(2.0 / 3.0, s1.SkillDurationFraction, 3);

        // Q has no duration -> stays single piece!
        Assert.False(s1.HasBurstDurationTip);
        Assert.Equal(DurationTipState.None, s1.BurstTipState);
    }

    [Fact]
    public void BuildFrame_OnlyBurstDurationEnabled_SplitsQWithBottom20PercentTip_AndKeepsESingle()
    {
        var hud = CreateSampleHud(visible: true);
        var slots = new Dictionary<PartySlotIndex, SlotTimerSnapshot>
        {
            [PartySlotIndex.Slot1] = new(
                PartySlotIndex.Slot1, "c1", "Bennett", false, 1, 1, true, false, 0, 0, false, 5.0, 15.0,
                ItemTimerPhase.Disabled, null, 0, 0, WhiteBoxTimerReadout.Idle,
                HasBurstDuration: true, IsBurstDurationActive: true, BurstDurationRemainingSeconds: 6.0, BurstDurationTotalSeconds: 12.0)
        };

        var plan = OverlayLayoutCalculator.BuildFrame(
            hud,
            new CombatEngineSnapshot(PartySlotIndex.Slot1, slots),
            new OverlaySettings(),
            1.0,
            1.0);

        var s1 = plan.Slots[PartySlotIndex.Slot1];
        Assert.False(s1.HasSkillDurationTip);
        Assert.True(s1.HasBurstDurationTip);
        Assert.Equal(DurationTipState.Active, s1.BurstTipState);
        Assert.Equal(s1.WhiteBoxRect.Bottom, s1.BurstDurationTipRect.Bottom, 2);
        Assert.Equal(s1.WhiteBoxRect.Height * 0.20, s1.BurstDurationTipRect.Height, 2);
        Assert.True(s1.BurstDurationTipRect.Top > s1.BurstStripRect.Bottom);
        Assert.Equal(0.5, s1.BurstDurationFraction, 3);
    }

    [Theory]
    [InlineData(false, true, DurationTipState.Active)]           // On CD + Active -> Green tip + Red body
    [InlineData(true, true, DurationTipState.Active)]            // Ready + Active -> Green tip + Green body
    [InlineData(true, false, DurationTipState.ReadyInactive)]    // Ready + Inactive -> Yellow tip + Green body
    [InlineData(false, false, DurationTipState.CooldownInactive)]// On CD + Inactive -> Red tip + Red body
    public void BuildFrame_DurationTipStates_MatchAll4Combinations(
        bool isCooldownReady, bool isDurationActive, DurationTipState expected)
    {
        var hud = CreateSampleHud(visible: true);
        var slots = new Dictionary<PartySlotIndex, SlotTimerSnapshot>
        {
            [PartySlotIndex.Slot1] = new(
                PartySlotIndex.Slot1, "c1", "Test", false,
                isCooldownReady ? 1 : 0, 1, isCooldownReady, !isCooldownReady,
                isCooldownReady ? 0 : 10, 20, true, 0, 0,
                ItemTimerPhase.Disabled, null, 0, 0, WhiteBoxTimerReadout.Idle,
                HasSkillDuration: true,
                IsSkillDurationActive: isDurationActive,
                SkillDurationRemainingSeconds: isDurationActive ? 5 : 0,
                SkillDurationTotalSeconds: isDurationActive ? 10 : 0)
        };

        var plan = OverlayLayoutCalculator.BuildFrame(
            hud,
            new CombatEngineSnapshot(PartySlotIndex.Slot1, slots),
            new OverlaySettings(),
            1.0,
            1.0);

        Assert.Equal(expected, plan.Slots[PartySlotIndex.Slot1].SkillTipState);
    }

    [Theory]
    [InlineData(1920, 1080, 1.0)]
    [InlineData(2560, 1600, 1.5)]
    [InlineData(3440, 1440, 1.25)]
    public void BuildFrame_MacroCornerMarkers_FitAll4CornersAcrossResolutionsAndDpi(int widthPx, int heightPx, double dpi)
    {
        var client = new ScreenRect(0, 0, widthPx, heightPx);
        var hiddenHud = HudDetectionResult.Hidden(client, dpi);
        var disabledOverlay = new OverlaySettings { Enabled = false };
        var markers = new List<ActiveMacroMarkerInput>
        {
            new(MacroIndicatorCorner.TopLeft, "#00ff00"),
            new(MacroIndicatorCorner.TopRight, "#ff0000"),
            new(MacroIndicatorCorner.BottomLeft, "#00ccff"),
            new(MacroIndicatorCorner.BottomRight, "#facc15"),
            // Duplicate corner & None must be ignored
            new(MacroIndicatorCorner.TopLeft, "#ffffff"),
            new(MacroIndicatorCorner.None, "#ffffff")
        };

        var plan = OverlayLayoutCalculator.BuildFrame(
            hiddenHud,
            CreateEmptyCombat(),
            disabledOverlay,
            dpi,
            dpi,
            markers,
            macroIndicatorSizeDip: 14);

        Assert.True(plan.ShouldShowWindow);
        Assert.Equal(1.0, plan.Opacity, 3);
        Assert.Empty(plan.Slots);
        Assert.Equal(4, plan.ActiveMacroMarkers.Count);

        var winW = widthPx / dpi;
        var winH = heightPx / dpi;
        var byCorner = plan.ActiveMacroMarkers.ToDictionary(m => m.Corner);

        Assert.Equal(new DipRect(0, 0, 14, 14), byCorner[MacroIndicatorCorner.TopLeft].CornerRect);
        Assert.Equal("#00FF00", byCorner[MacroIndicatorCorner.TopLeft].ColorHex); // first wins
        Assert.Equal(new DipRect(winW - 14, 0, 14, 14), byCorner[MacroIndicatorCorner.TopRight].CornerRect);
        Assert.Equal(new DipRect(0, winH - 14, 14, 14), byCorner[MacroIndicatorCorner.BottomLeft].CornerRect);
        Assert.Equal(new DipRect(winW - 14, winH - 14, 14, 14), byCorner[MacroIndicatorCorner.BottomRight].CornerRect);
    }

    private static HudDetectionResult CreateSampleHud(bool visible, bool isPartial = false)
    {
        var client = new ScreenRect(0, 0, 2560, 1600);
        var boxes = new Dictionary<PartySlotIndex, ScreenRect>
        {
            [PartySlotIndex.Slot1] = new(2476, 492, 40, 34),
            [PartySlotIndex.Slot2] = new(2476, 613, 40, 34)
        };

        return new HudDetectionResult(
            visible, isPartial, PartySlotIndex.Slot1, client, 1.0,
            visible ? boxes : HudDetectionResult.EmptyRects,
            HudDetectionResult.EmptyRects, visible ? 2 : 0, false);
    }

    private static CombatEngineSnapshot CreateEmptyCombat() =>
        new(null, new Dictionary<PartySlotIndex, SlotTimerSnapshot>());
}
