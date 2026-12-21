using GenshinOverlay.Core.Models;

namespace GenshinOverlay.Core.Vision;

/// <summary>
/// Strictly resolution-, aspect-ratio-, and DPI-independent detector for
/// Genshin Impact's right-side white party number boxes (1-4).
/// </summary>
public static class PartyHudDetector
{
    private const double RoiStartXRatio = 0.82;
    private const double RoiStartYRatio = 0.20;
    private const double RoiEndYRatio = 0.65;

    private sealed record BoxCandidate(
        ScreenRect RectInRoi,
        double WhiteFillRatio,
        double DarkInteriorRatio,
        double BorderWhiteRatio,
        DigitMatch Match);

    /// <summary>
    /// Computes the client-relative search ROI covering the party list across
    /// 4:3, 16:10, 16:9, 21:9, and 32:9 screens while excluding top-right menu
    /// icons and lower minigame weapon boxes (y in [0.69H, 0.85H]).
    /// </summary>
    public static ScreenRect ComputeSearchRoi(ScreenRect clientRect)
    {
        if (clientRect.IsEmpty)
        {
            return default;
        }

        var x = (int)Math.Floor(clientRect.Width * RoiStartXRatio);
        var y = (int)Math.Floor(clientRect.Height * RoiStartYRatio);
        var endY = (int)Math.Ceiling(clientRect.Height * RoiEndYRatio);

        var width = Math.Max(0, clientRect.Width - x);
        var height = Math.Max(0, endY - y);

        return new ScreenRect(x, y, width, height);
    }

    public static HudDetectionResult Detect(BgraFrame frame, double dpiScale)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (frame.ClientRect.IsEmpty)
        {
            return HudDetectionResult.Hidden(frame.ClientRect, dpiScale);
        }

        var candidates = FindWhiteBoxCandidates(frame);
        if (candidates.Count == 0)
        {
            return HudDetectionResult.Hidden(frame.ClientRect, dpiScale);
        }

        var bestColumn = SelectBestColumn(candidates);
        if (bestColumn.Count == 0)
        {
            return HudDetectionResult.Hidden(frame.ClientRect, dpiScale);
        }

        var ordered = bestColumn.OrderBy(c => c.RectInRoi.Y).ToList();

        if (ordered.Count >= 3)
        {
            var full = TryAnchorFullParty(frame, ordered, dpiScale);
            if (full is not null)
            {
                return full;
            }
        }

        var partial = TryAnchorPartialParty(frame, ordered, dpiScale);
        return partial ?? HudDetectionResult.Hidden(frame.ClientRect, dpiScale);
    }

    /// <summary>
    /// Lightweight periodic verification checking only calibrated slot rects
    /// to auto-hide cleanly during Map, Menus, Dialogue, and Loading screens.
    /// </summary>
    public static (bool IsVisible, int VisibleBoxCount, bool SuggestRedetect) VerifyCalibrationVisible(
        BgraFrame frame,
        CachedHudCalibration calibration)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(calibration);

        var relSlots = calibration.GetClientRelativeSlots();
        if (relSlots.Count == 0)
        {
            return (false, 0, true);
        }

        var visibleCount = 0;
        foreach (var (_, clientRelRect) in relSlots)
        {
            var roiRect = new ScreenRect(
                clientRelRect.X - frame.RoiInClient.X,
                clientRelRect.Y - frame.RoiInClient.Y,
                clientRelRect.Width,
                clientRelRect.Height);

            if (roiRect.X < 0 || roiRect.Y < 0 || roiRect.Right > frame.Width || roiRect.Bottom > frame.Height)
            {
                continue;
            }

            var (whiteFill, darkInterior, borderWhite) = MeasureBoxStats(frame, roiRect);
            if (whiteFill >= 0.65 && darkInterior >= 0.015 && borderWhite >= 0.68)
            {
                visibleCount++;
            }
        }

        if (calibration.IsPartialPartyWarning)
        {
            // Always suggest re-detect for legacy/partial calibrations so full 4-slot parties recover immediately.
            return (visibleCount >= 1, visibleCount, true);
        }

        // Normal 4-slot party has 3 bright white boxes (active slot is dimmed).
        // Require >= 2 valid white boxes to stay visible; if dropped below 2, suggest re-detect
        // so shifted layouts (co-op, trial character, resize) self-heal instead of locking out.
        if (visibleCount >= 2)
        {
            return (true, visibleCount, false);
        }

        return (false, visibleCount, true);
    }

    public static IReadOnlyDictionary<PartySlotIndex, ScreenRect> ComputeRightStripRects(
        IReadOnlyDictionary<PartySlotIndex, ScreenRect> slotBoxesScreen,
        ScreenRect clientRect)
    {
        var strips = new Dictionary<PartySlotIndex, ScreenRect>(slotBoxesScreen.Count);
        foreach (var (slot, box) in slotBoxesScreen)
        {
            if (box.IsEmpty)
            {
                continue;
            }

            var gap = Math.Max(4, (int)Math.Round(box.Width * 0.18));
            var stripWidth = Math.Max(6, (int)Math.Round(box.Width * 0.22));
            var x = Math.Min(box.Right + gap, clientRect.Right - stripWidth);
            if (x < box.Right)
            {
                x = Math.Max(clientRect.X, clientRect.Right - stripWidth);
            }

            strips[slot] = new ScreenRect(x, box.Y, stripWidth, box.Height);
        }

        return strips;
    }

    private static List<BoxCandidate> FindWhiteBoxCandidates(BgraFrame frame)
    {
        var w = frame.Width;
        var h = frame.Height;
        var clientH = frame.ClientRect.Height;

        var minBoxH = Math.Max(12, (int)Math.Floor(clientH * 0.013));
        var maxBoxH = Math.Max(minBoxH + 8, (int)Math.Ceiling(clientH * 0.045));
        var minBoxW = Math.Max(14, (int)Math.Floor(minBoxH * 0.92));
        var maxBoxW = Math.Max(minBoxW + 8, (int)Math.Ceiling(maxBoxH * 1.48));

        var isWhite = new bool[w * h];
        for (var y = 0; y < h; y++)
        {
            var rowOffset = y * frame.Stride;
            var maskOffset = y * w;
            for (var x = 0; x < w; x++)
            {
                var px = rowOffset + (x * 4);
                var b = frame.Pixels[px];
                var g = frame.Pixels[px + 1];
                var r = frame.Pixels[px + 2];
                isWhite[maskOffset + x] = IsNeutralBrightWhite(r, g, b);
            }
        }

        var visited = new bool[w * h];
        var queue = new Queue<int>();
        var results = new List<BoxCandidate>();

        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var startIdx = (y * w) + x;
                if (!isWhite[startIdx] || visited[startIdx])
                {
                    continue;
                }

                visited[startIdx] = true;
                queue.Enqueue(startIdx);

                var minX = x;
                var maxX = x;
                var minY = y;
                var maxY = y;
                var whiteCount = 0;

                while (queue.Count > 0)
                {
                    var cur = queue.Dequeue();
                    whiteCount++;

                    var cx = cur % w;
                    var cy = cur / w;

                    if (cx < minX) minX = cx;
                    if (cx > maxX) maxX = cx;
                    if (cy < minY) minY = cy;
                    if (cy > maxY) maxY = cy;

                    if (cx > 0) TryEnqueue(cur - 1, isWhite, visited, queue);
                    if (cx + 1 < w) TryEnqueue(cur + 1, isWhite, visited, queue);
                    if (cy > 0) TryEnqueue(cur - w, isWhite, visited, queue);
                    if (cy + 1 < h) TryEnqueue(cur + w, isWhite, visited, queue);
                }

                var bw = maxX - minX + 1;
                var bh = maxY - minY + 1;
                if (bh < minBoxH || bh > maxBoxH || bw < minBoxW || bw > maxBoxW)
                {
                    continue;
                }

                var aspect = bw / (double)bh;
                if (aspect is < 0.92 or > 1.48)
                {
                    continue;
                }

                var boxRect = new ScreenRect(minX, minY, bw, bh);
                var (whiteFill, darkInterior, borderWhite) = MeasureBoxStats(frame, boxRect);
                if (whiteFill is < 0.68 or > 0.96)
                {
                    continue;
                }

                if (darkInterior is < 0.02 or > 0.24)
                {
                    continue;
                }

                if (borderWhite < 0.72)
                {
                    continue;
                }

                var match = DigitTemplateMatcher.MatchDigit(frame, boxRect);
                results.Add(new BoxCandidate(boxRect, whiteFill, darkInterior, borderWhite, match));
            }
        }

        return results;
    }

    private static List<BoxCandidate> SelectBestColumn(List<BoxCandidate> candidates)
    {
        var groups = new List<List<BoxCandidate>>();

        foreach (var cand in candidates)
        {
            var placed = false;
            foreach (var group in groups)
            {
                var rep = group[0].RectInRoi;
                var xTol = Math.Max(4, rep.Width * 0.15);
                var wTol = Math.Max(4, rep.Width * 0.18);
                var hTol = Math.Max(4, rep.Height * 0.18);

                if (Math.Abs(cand.RectInRoi.X - rep.X) <= xTol &&
                    Math.Abs(cand.RectInRoi.Width - rep.Width) <= wTol &&
                    Math.Abs(cand.RectInRoi.Height - rep.Height) <= hTol)
                {
                    group.Add(cand);
                    placed = true;
                    break;
                }
            }

            if (!placed)
            {
                groups.Add([cand]);
            }
        }

        return groups
            .OrderByDescending(g => g.Count)
            .ThenByDescending(g => g.Sum(c => c.Match.Confidence))
            .First();
    }

    private static HudDetectionResult? TryAnchorFullParty(
        BgraFrame frame,
        List<BoxCandidate> ordered,
        double dpiScale)
    {
        // Use up to 4 vertical candidates (take best 4 if extra noise somehow slipped in).
        var work = ordered.Count > 4
            ? ordered.OrderByDescending(c => c.Match.Confidence).Take(4).OrderBy(c => c.RectInRoi.Y).ToList()
            : ordered;

        var avgW = work.Average(c => c.RectInRoi.Width);
        var avgH = work.Average(c => c.RectInRoi.Height);
        var avgX = work.Average(c => c.RectInRoi.X);

        var gaps = new List<int>(work.Count - 1);
        for (var i = 0; i < work.Count - 1; i++)
        {
            gaps.Add(work[i + 1].RectInRoi.Y - work[i].RectInRoi.Y);
        }

        if (gaps.Any(g => g <= 0))
        {
            return null;
        }

        var minGap = gaps.Min();
        var pitchRatio = minGap / avgH;
        if (pitchRatio is < 2.5 or > 4.8)
        {
            return null;
        }

        // Map each observed box to a slot step offset (0..3) relative to the first detected box.
        var offsets = new int[work.Count];
        offsets[0] = 0;
        for (var i = 0; i < gaps.Count; i++)
        {
            var step = (int)Math.Round(gaps[i] / (double)minGap);
            if (step is < 1 or > 2)
            {
                return null;
            }

            var expected = step * minGap;
            if (Math.Abs(gaps[i] - expected) > Math.Max(6, avgH * 0.35))
            {
                return null;
            }

            offsets[i + 1] = offsets[i] + step;
        }

        var span = offsets[^1];
        if (span > 3)
        {
            return null;
        }

        // Refine pitch using all pairwise steps.
        var pitch = (work[^1].RectInRoi.Y - work[0].RectInRoi.Y) / (double)span;
        if ((pitch / avgH) is < 2.5 or > 4.8)
        {
            return null;
        }

        // Require at least 1 strong digit recognition match.
        if (work.Max(c => c.Match.Confidence) < 0.55)
        {
            return null;
        }

        // Vote for the starting slot index (1..4) that fits span inside [1..4].
        var maxBaseSlot = 4 - span;
        var bestBase = 1;
        var bestVote = double.MinValue;

        for (var baseSlot = 1; baseSlot <= maxBaseSlot; baseSlot++)
        {
            var vote = 0.0;
            for (var i = 0; i < work.Count; i++)
            {
                var expectedDigit = (PartySlotIndex)(baseSlot + offsets[i]);
                if (work[i].Match.Digit == expectedDigit)
                {
                    vote += work[i].Match.Confidence;
                }
            }

            if (vote > bestVote)
            {
                bestVote = vote;
                bestBase = baseSlot;
            }
        }

        if (bestVote < 0.55)
        {
            return null;
        }

        var boxW = (int)Math.Round(avgW);
        var boxH = (int)Math.Round(avgH);
        var slot1RoiX = (int)Math.Round(avgX);
        var slot1RoiY = work[0].RectInRoi.Y - ((bestBase - 1) * pitch);

        var detectedSlots = new HashSet<PartySlotIndex>();
        for (var i = 0; i < work.Count; i++)
        {
            detectedSlots.Add((PartySlotIndex)(bestBase + offsets[i]));
        }

        var slotBoxesScreen = new Dictionary<PartySlotIndex, ScreenRect>(4);
        for (var slotNum = 1; slotNum <= 4; slotNum++)
        {
            var slot = (PartySlotIndex)slotNum;
            var roiY = (int)Math.Round(slot1RoiY + ((slotNum - 1) * pitch));
            var screenX = frame.ClientRect.X + frame.RoiInClient.X + slot1RoiX;
            var screenY = frame.ClientRect.Y + frame.RoiInClient.Y + roiY;
            slotBoxesScreen[slot] = new ScreenRect(screenX, screenY, boxW, boxH);
        }

        PartySlotIndex? activeSlot = null;
        if (detectedSlots.Count == 3)
        {
            for (var s = 1; s <= 4; s++)
            {
                var idx = (PartySlotIndex)s;
                if (!detectedSlots.Contains(idx))
                {
                    activeSlot = idx;
                    break;
                }
            }
        }

        var strips = ComputeRightStripRects(slotBoxesScreen, frame.ClientRect);

        return new HudDetectionResult(
            IsHudVisible: true,
            IsPartialPartyWarning: false,
            DetectedActiveSlot: activeSlot,
            ClientRect: frame.ClientRect,
            DpiScale: dpiScale,
            SlotBoxes: slotBoxesScreen,
            RightStripRects: strips,
            DetectedWhiteBoxCount: work.Count,
            FromCache: false);
    }

    private static HudDetectionResult? TryAnchorPartialParty(
        BgraFrame frame,
        List<BoxCandidate> ordered,
        double dpiScale)
    {
        var slotBoxesScreen = new Dictionary<PartySlotIndex, ScreenRect>();

        if (ordered.Count == 2)
        {
            var avgH = (ordered[0].RectInRoi.Height + ordered[1].RectInRoi.Height) / 2.0;
            var gap = ordered[1].RectInRoi.Y - ordered[0].RectInRoi.Y;
            var ratio = gap / avgH;

            // Accept 1-pitch or 2-pitch gap between two visible co-op slots.
            if (ratio is not ((>= 2.5 and <= 4.8) or (>= 5.0 and <= 9.5)))
            {
                return null;
            }

            if (Math.Max(ordered[0].Match.Confidence, ordered[1].Match.Confidence) < 0.65)
            {
                return null;
            }

            var step = ratio >= 5.0 ? 2 : 1;
            PartySlotIndex s0;
            PartySlotIndex s1;

            if (ordered[0].Match.Confidence >= ordered[1].Match.Confidence &&
                (int)ordered[0].Match.Digit + step <= 4)
            {
                s0 = ordered[0].Match.Digit;
                s1 = (PartySlotIndex)((int)s0 + step);
            }
            else if ((int)ordered[1].Match.Digit - step >= 1)
            {
                s1 = ordered[1].Match.Digit;
                s0 = (PartySlotIndex)((int)s1 - step);
            }
            else
            {
                return null;
            }

            slotBoxesScreen[s0] = ToScreenRect(frame, ordered[0].RectInRoi);
            slotBoxesScreen[s1] = ToScreenRect(frame, ordered[1].RectInRoi);
        }
        else if (ordered.Count == 1)
        {
            var single = ordered[0];
            if (single.WhiteFillRatio < 0.74 || single.Match.Confidence < 0.72)
            {
                return null;
            }

            slotBoxesScreen[single.Match.Digit] = ToScreenRect(frame, single.RectInRoi);
        }
        else
        {
            return null;
        }

        var strips = ComputeRightStripRects(slotBoxesScreen, frame.ClientRect);

        return new HudDetectionResult(
            IsHudVisible: true,
            IsPartialPartyWarning: true,
            DetectedActiveSlot: null,
            ClientRect: frame.ClientRect,
            DpiScale: dpiScale,
            SlotBoxes: slotBoxesScreen,
            RightStripRects: strips,
            DetectedWhiteBoxCount: ordered.Count,
            FromCache: false);
    }

    private static ScreenRect ToScreenRect(BgraFrame frame, ScreenRect rectInRoi) =>
        new(
            frame.ClientRect.X + frame.RoiInClient.X + rectInRoi.X,
            frame.ClientRect.Y + frame.RoiInClient.Y + rectInRoi.Y,
            rectInRoi.Width,
            rectInRoi.Height);

    private static (double WhiteFill, double DarkInterior, double BorderWhite) MeasureBoxStats(
        BgraFrame frame,
        ScreenRect rect)
    {
        var total = 0;
        var white = 0;
        var darkInterior = 0;
        var interiorTotal = 0;
        var borderWhite = 0;
        var borderTotal = 0;

        for (var y = rect.Y; y < rect.Bottom; y++)
        {
            var dy = y - rect.Y;
            var onBorderY = dy < 2 || dy >= rect.Height - 2;
            var rowOffset = y * frame.Stride;

            for (var x = rect.X; x < rect.Right; x++)
            {
                var dx = x - rect.X;
                var onBorder = onBorderY || dx < 2 || dx >= rect.Width - 2;
                var px = rowOffset + (x * 4);
                var b = frame.Pixels[px];
                var g = frame.Pixels[px + 1];
                var r = frame.Pixels[px + 2];

                total++;
                var neutralWhite = IsNeutralBrightWhite(r, g, b);
                if (neutralWhite)
                {
                    white++;
                }

                if (onBorder)
                {
                    borderTotal++;
                    if (neutralWhite)
                    {
                        borderWhite++;
                    }
                }
                else
                {
                    interiorTotal++;
                    if (r < 120 && g < 120 && b < 120)
                    {
                        darkInterior++;
                    }
                }
            }
        }

        if (total == 0)
        {
            return (0, 0, 0);
        }

        return (
            white / (double)total,
            interiorTotal > 0 ? darkInterior / (double)interiorTotal : 0,
            borderTotal > 0 ? borderWhite / (double)borderTotal : 0);
    }

    private static bool IsNeutralBrightWhite(byte r, byte g, byte b)
    {
        if (r < 218 || g < 218 || b < 218)
        {
            return false;
        }

        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        return (max - min) <= 32;
    }

    private static void TryEnqueue(int idx, bool[] isWhite, bool[] visited, Queue<int> queue)
    {
        if (!visited[idx] && isWhite[idx])
        {
            visited[idx] = true;
            queue.Enqueue(idx);
        }
    }
}
