using System.Globalization;
using GenshinOverlay.Core.Combat;
using GenshinOverlay.Core.Config;
using GenshinOverlay.Core.Models;
using GenshinOverlay.Core.Vision;

namespace GenshinOverlay.Core.Overlay;

public static class OverlayLayoutCalculator
{
    private const double StripPieceGapDip = 1.5;
    private const double TipSubGapDip = 1.0;
    private const double DurationTipHeightFraction = 0.20;

    public static OverlayFramePlan BuildFrame(
        HudDetectionResult hud,
        CombatEngineSnapshot combat,
        OverlaySettings settings,
        double dpiScaleX,
        double dpiScaleY,
        IReadOnlyList<ActiveMacroMarkerInput>? activeMacroMarkers = null,
        int macroIndicatorSizeDip = 14,
        DialogueDiagnosticOverlayState? dialogueDiagnostic = null)
    {
        ArgumentNullException.ThrowIfNull(hud);
        ArgumentNullException.ThrowIfNull(combat);
        ArgumentNullException.ThrowIfNull(settings);

        if (hud.ClientRect.IsEmpty)
        {
            return OverlayFramePlan.Hidden;
        }

        var sx = double.IsFinite(dpiScaleX) && dpiScaleX >= 0.5 ? dpiScaleX : 1.0;
        var sy = double.IsFinite(dpiScaleY) && dpiScaleY >= 0.5 ? dpiScaleY : 1.0;

        var windowDip = new DipRect(
            hud.ClientRect.X / sx,
            hud.ClientRect.Y / sy,
            hud.ClientRect.Width / sx,
            hud.ClientRect.Height / sy);

        var macroMarkers = BuildMacroCornerMarkers(windowDip, activeMacroMarkers, macroIndicatorSizeDip);
        var slots = new Dictionary<PartySlotIndex, OverlaySlotRenderState>(hud.SlotBoxes.Count);

        var shouldBuildSlots = settings.Enabled &&
                               hud.IsHudVisible &&
                               hud.SlotBoxes.Count > 0 &&
                               (settings.ShowWhiteBoxes || settings.ShowRightStrips);

        if (shouldBuildSlots)
        {
            foreach (var (slot, screenBox) in hud.SlotBoxes)
            {
            if (screenBox.IsEmpty)
            {
                continue;
            }

            combat.Slots.TryGetValue(slot, out var timer);

            // Overlay window is anchored at clientRect origin, so slot coordinates are client-relative DIPs.
            var boxLeft = (screenBox.X - hud.ClientRect.X) / sx;
            var boxTop = (screenBox.Y - hud.ClientRect.Y) / sy;
            var boxW = screenBox.Width / sx;
            var boxH = screenBox.Height / sy;
            var whiteBoxRect = new DipRect(boxLeft, boxTop, boxW, boxH);

            var whiteBoxTicking = timer?.WhiteBox.IsTicking == true;
            var showWhiteBox = settings.ShowWhiteBoxes && whiteBoxTicking;
            var whiteBoxText = showWhiteBox
                ? FormatCountdown(timer!.WhiteBox.RemainingSeconds, settings.ShowDecimals)
                : string.Empty;
            var whiteBoxVisual = showWhiteBox ? timer!.WhiteBox.VisualState : TimerVisualState.Idle;

            // Right-side 2-piece strip: Top half = E, Bottom half = Q
            var stripWidthPx = settings.StripWidthPx > 0
                ? settings.StripWidthPx
                : Math.Max(6.0, Math.Round(screenBox.Width * 0.22));
            var stripGapPx = Math.Max(2.0, settings.StripGapPx);

            var stripLeftPx = (screenBox.Right - hud.ClientRect.X) + stripGapPx;
            if (stripLeftPx + stripWidthPx > hud.ClientRect.Width)
            {
                stripLeftPx = Math.Max(0.0, hud.ClientRect.Width - stripWidthPx);
            }

            var stripLeftDip = stripLeftPx / sx;
            var stripWidthDip = stripWidthPx / sx;
            var halfHeightDip = Math.Max(4.0, (boxH - StripPieceGapDip) / 2.0);
            var tipHeightDip = Math.Max(2.0, boxH * DurationTipHeightFraction);

            var isSkillReady = timer?.IsSkillReady ?? true;
            var skillCdFraction = timer is { IsSkillRecharging: true, SkillTotalSeconds: > 0 }
                ? Math.Clamp(timer.SkillRemainingSeconds / timer.SkillTotalSeconds, 0.0, 1.0)
                : 0.0;

            var isBurstReady = timer?.IsBurstReady ?? true;
            var burstCdFraction = timer is { IsBurstReady: false, BurstTotalSeconds: > 0 }
                ? Math.Clamp(timer.BurstRemainingSeconds / timer.BurstTotalSeconds, 0.0, 1.0)
                : 0.0;

            // Top half (E): optional outer top 20% duration tip
            DipRect skillStripRect;
            var hasSkillTip = timer?.HasSkillDuration == true;
            DipRect skillTipRect = default;
            var skillTipState = DurationTipState.None;
            var skillDurFraction = 0.0;

            if (hasSkillTip && timer is not null)
            {
                skillTipRect = new DipRect(stripLeftDip, boxTop, stripWidthDip, tipHeightDip);
                var bodyH = Math.Max(2.0, halfHeightDip - tipHeightDip - TipSubGapDip);
                skillStripRect = new DipRect(stripLeftDip, boxTop + tipHeightDip + TipSubGapDip, stripWidthDip, bodyH);
                skillTipState = ResolveTipState(timer.IsSkillDurationActive, isSkillReady);
                skillDurFraction = timer.IsSkillDurationActive && timer.SkillDurationTotalSeconds > 0
                    ? Math.Clamp(timer.SkillDurationRemainingSeconds / timer.SkillDurationTotalSeconds, 0.0, 1.0)
                    : 0.0;
            }
            else
            {
                skillStripRect = new DipRect(stripLeftDip, boxTop, stripWidthDip, halfHeightDip);
            }

            // Bottom half (Q): optional outer bottom 20% duration tip
            var qTop = boxTop + halfHeightDip + StripPieceGapDip;
            DipRect burstStripRect;
            var hasBurstTip = timer?.HasBurstDuration == true;
            DipRect burstTipRect = default;
            var burstTipState = DurationTipState.None;
            var burstDurFraction = 0.0;

            if (hasBurstTip && timer is not null)
            {
                var bodyH = Math.Max(2.0, halfHeightDip - tipHeightDip - TipSubGapDip);
                burstStripRect = new DipRect(stripLeftDip, qTop, stripWidthDip, bodyH);
                burstTipRect = new DipRect(stripLeftDip, qTop + bodyH + TipSubGapDip, stripWidthDip, tipHeightDip);
                burstTipState = ResolveTipState(timer.IsBurstDurationActive, isBurstReady);
                burstDurFraction = timer.IsBurstDurationActive && timer.BurstDurationTotalSeconds > 0
                    ? Math.Clamp(timer.BurstDurationRemainingSeconds / timer.BurstDurationTotalSeconds, 0.0, 1.0)
                    : 0.0;
            }
            else
            {
                burstStripRect = new DipRect(stripLeftDip, qTop, stripWidthDip, halfHeightDip);
            }

            slots[slot] = new OverlaySlotRenderState(
                Slot: slot,
                ShowWhiteBox: showWhiteBox,
                WhiteBoxRect: whiteBoxRect,
                WhiteBoxText: whiteBoxText,
                WhiteBoxVisualState: whiteBoxVisual,
                ShowPartialPartyDot: hud.IsPartialPartyWarning,
                ShowStrip: settings.ShowRightStrips,
                SkillStripRect: skillStripRect,
                BurstStripRect: burstStripRect,
                IsSkillReady: isSkillReady,
                SkillCooldownFraction: skillCdFraction,
                IsBurstReady: isBurstReady,
                BurstCooldownFraction: burstCdFraction,
                HasSkillDurationTip: hasSkillTip,
                SkillDurationTipRect: skillTipRect,
                SkillTipState: skillTipState,
                SkillDurationFraction: skillDurFraction,
                HasBurstDurationTip: hasBurstTip,
                BurstDurationTipRect: burstTipRect,
                BurstTipState: burstTipState,
                BurstDurationFraction: burstDurFraction);
            }
        }

        var hasDialogueDiag = dialogueDiagnostic?.IsVisible == true;
        if (slots.Count == 0 && macroMarkers.Count == 0 && !hasDialogueDiag)
        {
            return OverlayFramePlan.Hidden;
        }

        return new OverlayFramePlan(
            ShouldShowWindow: true,
            WindowDipRect: windowDip,
            Opacity: slots.Count > 0 ? Math.Clamp(settings.Opacity, 0.20, 1.00) : 1.0,
            Slots: slots,
            MacroMarkers: macroMarkers,
            DialogueDiagnostic: hasDialogueDiag ? dialogueDiagnostic : null);
    }

    private static List<MacroCornerMarkerRenderState> BuildMacroCornerMarkers(
        DipRect windowDip,
        IReadOnlyList<ActiveMacroMarkerInput>? activeMacroMarkers,
        int macroIndicatorSizeDip)
    {
        if (activeMacroMarkers is null || activeMacroMarkers.Count == 0)
        {
            return [];
        }

        var maxAllowedSize = Math.Min(windowDip.Width, windowDip.Height) * 0.25;
        var size = Math.Min(Math.Clamp(macroIndicatorSizeDip, 8, 48), maxAllowedSize);
        if (size <= 0)
        {
            return [];
        }

        var usedCorners = new HashSet<MacroIndicatorCorner>();
        var markers = new List<MacroCornerMarkerRenderState>(Math.Min(4, activeMacroMarkers.Count));

        foreach (var input in activeMacroMarkers)
        {
            if (input is null || input.Corner == MacroIndicatorCorner.None || !Enum.IsDefined(input.Corner))
            {
                continue;
            }

            if (!usedCorners.Add(input.Corner))
            {
                continue;
            }

            var rect = input.Corner switch
            {
                MacroIndicatorCorner.TopLeft => new DipRect(0, 0, size, size),
                MacroIndicatorCorner.TopRight => new DipRect(windowDip.Width - size, 0, size, size),
                MacroIndicatorCorner.BottomLeft => new DipRect(0, windowDip.Height - size, size, size),
                MacroIndicatorCorner.BottomRight => new DipRect(windowDip.Width - size, windowDip.Height - size, size, size),
                _ => default
            };

            if (rect.IsEmpty)
            {
                continue;
            }

            var colorHex = OverlaySettings.NormalizeHexColor(input.ColorHex, MacroDefinition.DefaultIndicatorColorHex);
            markers.Add(new MacroCornerMarkerRenderState(input.Corner, rect, colorHex));

            if (markers.Count >= 4)
            {
                break;
            }
        }

        return markers;
    }

    private static DurationTipState ResolveTipState(bool isDurationActive, bool isCooldownReady)
    {
        if (isDurationActive)
        {
            return DurationTipState.Active;
        }

        return isCooldownReady ? DurationTipState.ReadyInactive : DurationTipState.CooldownInactive;
    }

    public static string FormatCountdown(double remainingSeconds, bool showDecimals)
    {
        if (!double.IsFinite(remainingSeconds) || remainingSeconds <= 0.0)
        {
            return "0";
        }

        if (showDecimals || remainingSeconds < 1.0)
        {
            var clamped = Math.Max(0.1, remainingSeconds);
            return clamped.ToString("0.0", CultureInfo.InvariantCulture);
        }

        return ((int)Math.Ceiling(remainingSeconds)).ToString(CultureInfo.InvariantCulture);
    }
}
