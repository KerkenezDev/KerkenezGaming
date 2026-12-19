using GenshinOverlay.Core.Models;

namespace GenshinOverlay.Core.Vision;

public readonly record struct DigitMatch(PartySlotIndex Digit, double Confidence);

/// <summary>
/// Lightweight resolution-independent template matcher for Genshin's party box
/// digits (1-4). Tightly crops the dark glyph, resamples to an 8x10 normalized
/// mask, and scores weighted IoU + pixel agreement + glyph aspect ratio.
/// </summary>
public static class DigitTemplateMatcher
{
    public const int TemplateWidth = 8;
    public const int TemplateHeight = 10;

    private static readonly (PartySlotIndex Digit, double ExpectedAspect, string[] Rows)[] Templates =
    [
        (PartySlotIndex.Slot1, 0.35, [
            "......##",
            ".#######",
            ".#######",
            "...#####",
            "...#####",
            "...#####",
            "...#####",
            "...#####",
            "...#####",
            "....###."
        ]),
        (PartySlotIndex.Slot2, 0.68, [
            ".######.",
            "###..###",
            "###..###",
            "##...###",
            ".....##.",
            "...###..",
            "..###...",
            ".##.....",
            "########",
            "########"
        ]),
        (PartySlotIndex.Slot3, 0.68, [
            ".######.",
            "##...###",
            "##...###",
            ".....###",
            "..#####.",
            ".....###",
            "##...###",
            "##...###",
            "########",
            ".######."
        ]),
        (PartySlotIndex.Slot4, 0.80, [
            "....##..",
            "...###..",
            "..####..",
            "..#.##..",
            ".#..##..",
            "##..##..",
            "########",
            ".######.",
            "....##..",
            "....#..."
        ])
    ];

    private static readonly (PartySlotIndex Digit, double ExpectedAspect, bool[] Mask)[] CompiledTemplates =
        Templates.Select(t => (t.Digit, t.ExpectedAspect, Compile(t.Rows))).ToArray();

    private static bool[] Compile(string[] rows)
    {
        var mask = new bool[TemplateWidth * TemplateHeight];
        for (var y = 0; y < TemplateHeight; y++)
        {
            for (var x = 0; x < TemplateWidth; x++)
            {
                mask[(y * TemplateWidth) + x] = rows[y][x] == '#';
            }
        }

        return mask;
    }

    public static DigitMatch MatchDigit(BgraFrame frame, ScreenRect boxInRoi)
    {
        ArgumentNullException.ThrowIfNull(frame);

        var padX = Math.Max(2, (int)Math.Round(boxInRoi.Width * 0.12));
        var padY = Math.Max(2, (int)Math.Round(boxInRoi.Height * 0.08));

        var x0 = Math.Clamp(boxInRoi.X + padX, 0, frame.Width - 1);
        var x1 = Math.Clamp(boxInRoi.Right - padX, x0 + 1, frame.Width);
        var y0 = Math.Clamp(boxInRoi.Y + padY, 0, frame.Height - 1);
        var y1 = Math.Clamp(boxInRoi.Bottom - padY, y0 + 1, frame.Height);

        var innerW = x1 - x0;
        var innerH = y1 - y0;
        if (innerW < 4 || innerH < 6)
        {
            return new DigitMatch(PartySlotIndex.Slot1, 0.0);
        }

        var lum = new double[innerW * innerH];
        var minLum = double.MaxValue;
        var maxLum = double.MinValue;

        for (var y = 0; y < innerH; y++)
        {
            for (var x = 0; x < innerW; x++)
            {
                var (b, g, r) = frame.GetBgr(x0 + x, y0 + y);
                var l = (0.299 * r) + (0.587 * g) + (0.114 * b);
                lum[(y * innerW) + x] = l;
                if (l < minLum) minLum = l;
                if (l > maxLum) maxLum = l;
            }
        }

        if (maxLum - minLum < 60.0)
        {
            return new DigitMatch(PartySlotIndex.Slot1, 0.0);
        }

        var threshold = (minLum + maxLum) * 0.52;
        var minGX = innerW;
        var maxGX = -1;
        var minGY = innerH;
        var maxGY = -1;

        for (var y = 0; y < innerH; y++)
        {
            for (var x = 0; x < innerW; x++)
            {
                if (lum[(y * innerW) + x] < threshold)
                {
                    if (x < minGX) minGX = x;
                    if (x > maxGX) maxGX = x;
                    if (y < minGY) minGY = y;
                    if (y > maxGY) maxGY = y;
                }
            }
        }

        if (maxGX < minGX || maxGY < minGY)
        {
            return new DigitMatch(PartySlotIndex.Slot1, 0.0);
        }

        var gw = maxGX - minGX + 1;
        var gh = maxGY - minGY + 1;
        if (gh < 5 || gw < 2)
        {
            return new DigitMatch(PartySlotIndex.Slot1, 0.0);
        }

        var glyphAspect = gw / (double)gh;
        var sampled = ResampleMask(lum, innerW, minGX, minGY, gw, gh, threshold);

        return MatchNormalizedMask(sampled, glyphAspect);
    }

    internal static DigitMatch MatchNormalizedMask(bool[] sampled, double glyphAspect)
    {
        var bestDigit = PartySlotIndex.Slot1;
        var bestScore = -1.0;

        foreach (var (digit, expectedAspect, template) in CompiledTemplates)
        {
            var intersection = 0;
            var union = 0;
            var matches = 0;

            for (var i = 0; i < template.Length; i++)
            {
                var a = sampled[i];
                var b = template[i];
                if (a == b) matches++;
                if (a && b) intersection++;
                if (a || b) union++;
            }

            var iou = union > 0 ? intersection / (double)union : 0.0;
            var agreement = matches / (double)template.Length;
            var aspectDiff = Math.Abs(glyphAspect - expectedAspect);
            var aspectScore = Math.Clamp(1.0 - (aspectDiff / 0.50), 0.0, 1.0);

            var score = (iou * 0.45) + (agreement * 0.25) + (aspectScore * 0.30);
            if (score > bestScore)
            {
                bestScore = score;
                bestDigit = digit;
            }
        }

        return new DigitMatch(bestDigit, Math.Clamp(bestScore, 0.0, 1.0));
    }

    internal static bool[] ResampleMask(
        double[] lum,
        int strideWidth,
        int minX,
        int minY,
        int glyphWidth,
        int glyphHeight,
        double threshold)
    {
        var output = new bool[TemplateWidth * TemplateHeight];
        for (var ty = 0; ty < TemplateHeight; ty++)
        {
            var srcY0 = minY + ((ty * glyphHeight) / (double)TemplateHeight);
            var srcY1 = minY + (((ty + 1) * glyphHeight) / (double)TemplateHeight);
            var iy0 = Math.Max(minY, (int)Math.Floor(srcY0));
            var iy1 = Math.Min(minY + glyphHeight - 1, (int)Math.Ceiling(srcY1) - 1);
            if (iy1 < iy0) iy1 = iy0;

            for (var tx = 0; tx < TemplateWidth; tx++)
            {
                var srcX0 = minX + ((tx * glyphWidth) / (double)TemplateWidth);
                var srcX1 = minX + (((tx + 1) * glyphWidth) / (double)TemplateWidth);
                var ix0 = Math.Max(minX, (int)Math.Floor(srcX0));
                var ix1 = Math.Min(minX + glyphWidth - 1, (int)Math.Ceiling(srcX1) - 1);
                if (ix1 < ix0) ix1 = ix0;

                var dark = 0;
                var total = 0;
                for (var sy = iy0; sy <= iy1; sy++)
                {
                    for (var sx = ix0; sx <= ix1; sx++)
                    {
                        total++;
                        if (lum[(sy * strideWidth) + sx] < threshold)
                        {
                            dark++;
                        }
                    }
                }

                output[(ty * TemplateWidth) + tx] = total > 0 && (dark / (double)total) >= 0.42;
            }
        }

        return output;
    }

    /// <summary>
    /// Exposes compiled 8x10 template bitmap for synthetic multi-resolution unit tests.
    /// </summary>
    internal static bool[] GetTemplateMask(PartySlotIndex digit)
    {
        var entry = CompiledTemplates.First(t => t.Digit == digit);
        return (bool[])entry.Mask.Clone();
    }

    internal static double GetExpectedAspect(PartySlotIndex digit) =>
        CompiledTemplates.First(t => t.Digit == digit).ExpectedAspect;
}
