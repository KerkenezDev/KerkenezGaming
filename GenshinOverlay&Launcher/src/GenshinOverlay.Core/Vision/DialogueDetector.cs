using GenshinOverlay.Core.Models;

namespace GenshinOverlay.Core.Vision;

/// <summary>
/// Strictly read-only, resolution- and aspect-ratio-independent detector for
/// Genshin Impact's dialogue nameplate separator, bottom-center diamond,
/// top-left play circle, and shadow-outlined subtitle white text.
/// </summary>
public static class DialogueDetector
{
    public static ScreenRect ComputeBottomRoi(ScreenRect clientRect)
    {
        if (clientRect.IsEmpty)
        {
            return default;
        }

        var w = clientRect.Width;
        var h = clientRect.Height;

        var roiW = Math.Min(w, (int)Math.Round(h * 1.85));
        var roiX = Math.Clamp((w - roiW) / 2, 0, Math.Max(0, w - 1));
        roiW = Math.Clamp(roiW, 1, w - roiX);

        var roiY = Math.Clamp((int)Math.Floor(h * 0.76), 0, Math.Max(0, h - 1));
        var roiBottom = Math.Clamp((int)Math.Ceiling(h * 0.995), roiY + 1, h);
        var roiH = Math.Max(1, roiBottom - roiY);

        return new ScreenRect(roiX, roiY, roiW, roiH);
    }

    public static ScreenRect ComputeTopLeftRoi(ScreenRect clientRect)
    {
        if (clientRect.IsEmpty)
        {
            return default;
        }

        var w = clientRect.Width;
        var h = clientRect.Height;

        var roiX = Math.Clamp((int)Math.Floor(h * 0.020), 0, Math.Max(0, w - 1));
        var roiRight = Math.Clamp((int)Math.Ceiling(h * 0.090), roiX + 1, w);
        var roiY = Math.Clamp((int)Math.Floor(h * 0.018), 0, Math.Max(0, h - 1));
        var roiBottom = Math.Clamp((int)Math.Ceiling(h * 0.065), roiY + 1, h);

        return new ScreenRect(roiX, roiY, Math.Max(1, roiRight - roiX), Math.Max(1, roiBottom - roiY));
    }

    public static DialogueFrameMeasurement AnalyzeFrame(BgraFrame bottomRoi, BgraFrame? topLeftRoi = null)
    {
        ArgumentNullException.ThrowIfNull(bottomRoi);

        var clientW = bottomRoi.ClientRect.Width;
        var clientH = bottomRoi.ClientRect.Height;
        if (clientW <= 0 || clientH <= 0)
        {
            return DialogueFrameMeasurement.Empty;
        }

        var hasTopLeftControl = topLeftRoi is not null && DetectTopLeftControl(topLeftRoi);
        var hasBottomDiamond = DetectBottomDiamond(bottomRoi, clientW, clientH);

        var (hasSep, sepYClient, sepLClient, sepRClient, sepGoldDensity) =
            FindCenteredGoldenSeparator(bottomRoi, clientW, clientH);

        if (!hasSep)
        {
            return new DialogueFrameMeasurement(
                HasSeparator: false,
                HasBottomDiamond: hasBottomDiamond,
                HasTopLeftControl: hasTopLeftControl,
                SeparatorY: -1,
                SeparatorLeftX: 0,
                SeparatorRightX: 0,
                SeparatorWidthNorm: 0.0,
                SeparatorGoldDensity: 0.0,
                OutlinedWhitePixelCount: 0,
                LeftGapRatio: 1.0,
                RightGapRatio: 1.0,
                FillRatio: 0.0,
                IsLine1Incomplete: false,
                IsDialogueActive: false);
        }

        var sepW = Math.Max(1, sepRClient - sepLClient);
        var sepWidthNorm = (double)sepW / clientW;

        var (whiteCount, txtLClient, txtRClient) =
            MeasureOutlinedSubtitleText(bottomRoi, clientH, sepYClient, sepLClient, sepRClient);

        var leftGapRatio = whiteCount > 0 ? Math.Max(0.0, (double)(txtLClient - sepLClient) / sepW) : 1.0;
        var rightGapRatio = whiteCount > 0 ? Math.Max(0.0, (double)(sepRClient - txtRClient) / sepW) : 1.0;
        var fillRatio = whiteCount > 0 ? Math.Clamp((double)(txtRClient - sepLClient) / sepW, 0.0, 1.2) : 0.0;

        var isLine1Incomplete = whiteCount > 0 &&
                                rightGapRatio >= 0.14 &&
                                (rightGapRatio - leftGapRatio) >= 0.10;

        return new DialogueFrameMeasurement(
            HasSeparator: true,
            HasBottomDiamond: hasBottomDiamond,
            HasTopLeftControl: hasTopLeftControl,
            SeparatorY: sepYClient,
            SeparatorLeftX: sepLClient,
            SeparatorRightX: sepRClient,
            SeparatorWidthNorm: sepWidthNorm,
            SeparatorGoldDensity: sepGoldDensity,
            OutlinedWhitePixelCount: whiteCount,
            LeftGapRatio: leftGapRatio,
            RightGapRatio: rightGapRatio,
            FillRatio: fillRatio,
            IsLine1Incomplete: isLine1Incomplete,
            IsDialogueActive: hasBottomDiamond || hasTopLeftControl);
    }

    private static bool DetectTopLeftControl(BgraFrame topLeftRoi)
    {
        var w = topLeftRoi.Width;
        var h = topLeftRoi.Height;
        var total = w * h;
        if (total <= 0)
        {
            return false;
        }

        var whiteCount = 0;
        for (var y = 0; y < h; y++)
        {
            var row = y * topLeftRoi.Stride;
            for (var x = 0; x < w; x++)
            {
                var idx = row + (x * 4);
                var b = topLeftRoi.Pixels[idx];
                var g = topLeftRoi.Pixels[idx + 1];
                var r = topLeftRoi.Pixels[idx + 2];
                if (r > 210 && g > 210 && b > 200 && Math.Abs(r - b) < 25)
                {
                    whiteCount++;
                }
            }
        }

        return (double)whiteCount / total >= 0.08;
    }

    private static bool DetectBottomDiamond(BgraFrame bottomRoi, int clientW, int clientH)
    {
        var halfSpan = Math.Max(8, (int)Math.Round(clientH * 0.022));
        var centerX = clientW / 2;
        var xStartClient = Math.Max(bottomRoi.RoiInClient.X, centerX - halfSpan);
        var xEndClient = Math.Min(bottomRoi.RoiInClient.Right - 1, centerX + halfSpan);
        var yStartClient = Math.Max(bottomRoi.RoiInClient.Y, (int)Math.Floor(clientH * 0.945));
        var yEndClient = Math.Min(bottomRoi.RoiInClient.Bottom - 1, (int)Math.Ceiling(clientH * 0.992));

        if (xEndClient < xStartClient || yEndClient < yStartClient)
        {
            return false;
        }

        var goldCount = 0;
        var rx0 = xStartClient - bottomRoi.RoiInClient.X;
        var rx1 = xEndClient - bottomRoi.RoiInClient.X;
        var ry0 = yStartClient - bottomRoi.RoiInClient.Y;
        var ry1 = yEndClient - bottomRoi.RoiInClient.Y;

        for (var y = ry0; y <= ry1; y++)
        {
            var row = y * bottomRoi.Stride;
            for (var x = rx0; x <= rx1; x++)
            {
                var idx = row + (x * 4);
                var b = bottomRoi.Pixels[idx];
                var g = bottomRoi.Pixels[idx + 1];
                var r = bottomRoi.Pixels[idx + 2];
                if (r > 150 && g > 100 && (r - b) > 70)
                {
                    goldCount++;
                }
            }
        }

        var threshold = Math.Max(12, (int)Math.Round(clientH * clientH * 0.000028));
        return goldCount >= threshold;
    }

    private static (bool Found, int SepY, int SepL, int SepR, double Density)
        FindCenteredGoldenSeparator(BgraFrame bottomRoi, int clientW, int clientH)
    {
        var yStartClient = Math.Max(bottomRoi.RoiInClient.Y, (int)Math.Floor(clientH * 0.76));
        var yEndClient = Math.Min(bottomRoi.RoiInClient.Bottom - 1, (int)Math.Ceiling(clientH * 0.895));

        var refSpanHalf = (int)Math.Round(Math.Min(clientW * 0.40, clientH * 0.74));
        var centerX = clientW / 2;
        var xStartClient = Math.Max(bottomRoi.RoiInClient.X, centerX - refSpanHalf);
        var xEndClient = Math.Min(bottomRoi.RoiInClient.Right - 1, centerX + refSpanHalf);

        if (xEndClient <= xStartClient || yEndClient < yStartClient)
        {
            return (false, -1, 0, 0, 0.0);
        }

        var stepX = Math.Max(1, clientH / 800);
        var minSpan = Math.Max(32, (int)Math.Round(clientH * 0.08));
        var maxCenterOffset = Math.Max(20.0, clientW * 0.035);
        var minSamples = Math.Max(16, 32 / stepX);

        var rx0 = xStartClient - bottomRoi.RoiInClient.X;
        var rx1 = xEndClient - bottomRoi.RoiInClient.X;
        var ry0 = yStartClient - bottomRoi.RoiInClient.Y;
        var ry1 = yEndClient - bottomRoi.RoiInClient.Y;

        var bestGold = 0;
        var bestY = -1;
        var bestL = 0;
        var bestR = 0;
        var bestDensity = 0.0;

        for (var ry = ry0; ry <= ry1; ry++)
        {
            var row = ry * bottomRoi.Stride;
            var gold = 0;
            var firstX = -1;
            var lastX = -1;

            for (var rx = rx0; rx <= rx1; rx += stepX)
            {
                var idx = row + (rx * 4);
                var b = bottomRoi.Pixels[idx];
                var g = bottomRoi.Pixels[idx + 1];
                var r = bottomRoi.Pixels[idx + 2];
                if (IsWarmGold(r, g, b))
                {
                    gold++;
                    var cx = rx + bottomRoi.RoiInClient.X;
                    if (firstX < 0)
                    {
                        firstX = cx;
                    }

                    lastX = cx;
                }
            }

            if (gold < minSamples || firstX < 0)
            {
                continue;
            }

            var span = lastX - firstX;
            if (span < minSpan)
            {
                continue;
            }

            var rowCenter = (firstX + lastX) * 0.5;
            if (Math.Abs(rowCenter - (clientW * 0.5)) > maxCenterOffset)
            {
                continue;
            }

            var totalSamplesInSpan = Math.Max(1, (span / stepX) + 1);
            var density = (double)gold / totalSamplesInSpan;
            if (density < 0.30)
            {
                continue;
            }

            if (gold > bestGold)
            {
                bestGold = gold;
                bestY = ry + bottomRoi.RoiInClient.Y;
                bestL = firstX;
                bestR = lastX;
                bestDensity = density;
            }
        }

        return bestY >= 0
            ? (true, bestY, bestL, bestR, bestDensity)
            : (false, -1, 0, 0, 0.0);
    }

    private static (int Count, int LeftClient, int RightClient) MeasureOutlinedSubtitleText(
        BgraFrame bottomRoi,
        int clientH,
        int sepYClient,
        int sepLClient,
        int sepRClient)
    {
        var padX = (int)Math.Round(clientH * 0.008);
        var shadowDist = Math.Max(1, (int)Math.Round(clientH * 0.002));
        var step = Math.Max(1, clientH / 800);

        var x0Client = Math.Max(bottomRoi.RoiInClient.X + shadowDist, sepLClient - padX);
        var x1Client = Math.Min(bottomRoi.RoiInClient.Right - 1 - shadowDist, sepRClient + padX);
        var y0Client = Math.Max(bottomRoi.RoiInClient.Y + shadowDist, sepYClient + Math.Max(3, (int)Math.Round(clientH * 0.004)));
        var y1Client = Math.Min(
            Math.Min(bottomRoi.RoiInClient.Bottom - 1 - shadowDist, (int)Math.Floor(clientH * 0.945)),
            sepYClient + (int)Math.Round(clientH * 0.125));

        if (x1Client < x0Client || y1Client < y0Client)
        {
            return (0, 0, 0);
        }

        var rx0 = x0Client - bottomRoi.RoiInClient.X;
        var rx1 = x1Client - bottomRoi.RoiInClient.X;
        var ry0 = y0Client - bottomRoi.RoiInClient.Y;
        var ry1 = y1Client - bottomRoi.RoiInClient.Y;

        var pixels = bottomRoi.Pixels;
        var stride = bottomRoi.Stride;
        var count = 0;
        var minX = int.MaxValue;
        var maxX = int.MinValue;

        for (var ry = ry0; ry <= ry1; ry += step)
        {
            var row = ry * stride;
            for (var rx = rx0; rx <= rx1; rx += step)
            {
                var idx = row + (rx * 4);
                var b = pixels[idx];
                var g = pixels[idx + 1];
                var r = pixels[idx + 2];

                if (!IsNeutralBrightWhite(r, g, b))
                {
                    continue;
                }

                if (HasDarkShadowNeighbor(pixels, stride, rx, ry, shadowDist))
                {
                    count++;
                    var cx = rx + bottomRoi.RoiInClient.X;
                    if (cx < minX) minX = cx;
                    if (cx > maxX) maxX = cx;
                }
            }
        }

        return count > 0 ? (count, minX, maxX) : (0, 0, 0);
    }

    private static bool IsWarmGold(byte r, byte g, byte b) =>
        r > 105 && g > 75 && (r - b) > 35 && (g - b) > 15 && r >= g;

    private static bool IsNeutralBrightWhite(byte r, byte g, byte b)
    {
        if (r <= 220 || g <= 220 || b <= 220)
        {
            return false;
        }

        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        return (max - min) < 26;
    }

    private static bool HasDarkShadowNeighbor(byte[] pixels, int stride, int rx, int ry, int d) =>
        IsDarkPixel(pixels, ((ry + d) * stride) + ((rx + d) * 4)) ||
        IsDarkPixel(pixels, ((ry + d) * stride) + (rx * 4)) ||
        IsDarkPixel(pixels, (ry * stride) + ((rx + d) * 4)) ||
        IsDarkPixel(pixels, ((ry + d) * stride) + ((rx - d) * 4)) ||
        IsDarkPixel(pixels, ((ry - d) * stride) + (rx * 4));

    private static bool IsDarkPixel(byte[] pixels, int idx) =>
        (pixels[idx] + pixels[idx + 1] + pixels[idx + 2]) < 280;
}
