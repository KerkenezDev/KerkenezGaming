using System.Globalization;
using GenshinOverlay.Core.Combat;
using GenshinOverlay.Core.Config;
using GenshinOverlay.Core.Models;
using GenshinOverlay.Core.Vision;

namespace GenshinOverlay.Core.Overlay;

public static class OverlayLayoutCalculator
{
    private const double StripPieceGapDip = 1.5;

    public static OverlayFramePlan BuildFrame(
        HudDetectionResult hud,
        CombatEngineSnapshot combat,
        OverlaySettings settings,
        double dpiScaleX,
        double dpiScaleY)
    {
        ArgumentNullException.ThrowIfNull(hud);
        ArgumentNullException.ThrowIfNull(combat);
        ArgumentNullException.ThrowIfNull(settings);

        if (!settings.Enabled ||
            !hud.IsHudVisible ||
            hud.ClientRect.IsEmpty ||
            hud.SlotBoxes.Count == 0 ||
            (!settings.ShowWhiteBoxes && !settings.ShowRightStrips))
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

        var slots = new Dictionary<PartySlotIndex, OverlaySlotRenderState>(hud.SlotBoxes.Count);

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

            // Right-side 2-piece strip: Top = E, Bottom = Q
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
            var pieceHeightDip = Math.Max(2.0, (boxH - StripPieceGapDip) / 2.0);

            var skillStripRect = new DipRect(stripLeftDip, boxTop, stripWidthDip, pieceHeightDip);
            var burstStripRect = new DipRect(stripLeftDip, boxTop + pieceHeightDip + StripPieceGapDip, stripWidthDip, pieceHeightDip);

            var isSkillReady = timer?.IsSkillReady ?? true;
            var skillCdFraction = timer is { IsSkillRecharging: true, SkillTotalSeconds: > 0 }
                ? Math.Clamp(timer.SkillRemainingSeconds / timer.SkillTotalSeconds, 0.0, 1.0)
                : 0.0;

            var isBurstReady = timer?.IsBurstReady ?? true;
            var burstCdFraction = timer is { IsBurstReady: false, BurstTotalSeconds: > 0 }
                ? Math.Clamp(timer.BurstRemainingSeconds / timer.BurstTotalSeconds, 0.0, 1.0)
                : 0.0;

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
                BurstCooldownFraction: burstCdFraction);
        }

        if (slots.Count == 0)
        {
            return OverlayFramePlan.Hidden;
        }

        return new OverlayFramePlan(
            ShouldShowWindow: true,
            WindowDipRect: windowDip,
            Opacity: Math.Clamp(settings.Opacity, 0.20, 1.00),
            Slots: slots);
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
