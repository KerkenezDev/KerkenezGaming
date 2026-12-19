namespace GenshinOverlay.Core.Macros;

public static class MacroTimingCalculator
{
    public const int MinDelayMs = 15;
    public const int MinDwellMs = 18;
    public const int MaxDwellMs = 34;

    public static int ComputeJitteredDelayMs(int baseMs, int jitterMs, Func<double>? nextUnitRandom = null)
    {
        var safeBase = Math.Max(MinDelayMs, baseMs);
        var safeJitter = Math.Max(0, jitterMs);
        if (safeJitter == 0)
        {
            return safeBase;
        }

        var unit = SampleUnit(nextUnitRandom);
        var offset = (int)Math.Round(((unit * 2.0) - 1.0) * safeJitter);
        return Math.Max(MinDelayMs, safeBase + offset);
    }

    public static int ComputeKeyDwellMs(Func<double>? nextUnitRandom = null)
    {
        var unit = SampleUnit(nextUnitRandom);
        return MinDwellMs + (int)Math.Round(unit * (MaxDwellMs - MinDwellMs));
    }

    private static double SampleUnit(Func<double>? nextUnitRandom)
    {
        var value = nextUnitRandom is null ? Random.Shared.NextDouble() : nextUnitRandom();
        return double.IsFinite(value) ? Math.Clamp(value, 0.0, 1.0) : 0.5;
    }
}
