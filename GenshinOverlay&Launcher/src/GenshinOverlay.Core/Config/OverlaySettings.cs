using System.Text.RegularExpressions;

namespace GenshinOverlay.Core.Config;

public enum StripFillMode
{
    Solid,
    DrainingProgress
}

public sealed partial class OverlaySettings
{
    public const string DefaultBoxBackgroundHex = "#FFFFFF";
    public const string DefaultBoxBorderHex = "#D2D2D2";
    public const string DefaultBoxTextColorHex = "#3B4255";
    public const string DefaultReadyColorHex = "#22C55E";
    public const string DefaultCooldownColorHex = "#EF4444";
    public const string DefaultDurationInactiveColorHex = "#FACC15";
    public const string DefaultFontFamily = "Segoe UI";

    public bool Enabled { get; set; } = true;
    public bool ShowWhiteBoxes { get; set; } = true;
    public bool ShowRightStrips { get; set; } = true;
    public StripFillMode StripMode { get; set; } = StripFillMode.Solid;
    public int StripWidthPx { get; set; } = 8; // 0 = auto from box width
    public int StripGapPx { get; set; } = 6;
    public double Opacity { get; set; } = 0.95;
    public bool ShowDecimals { get; set; } = false;
    public int RefreshRateHz { get; set; } = 30;
    public string BoxBackgroundHex { get; set; } = DefaultBoxBackgroundHex;
    public string BoxBorderHex { get; set; } = DefaultBoxBorderHex;
    public string BoxTextColorHex { get; set; } = DefaultBoxTextColorHex;
    public string ReadyColorHex { get; set; } = DefaultReadyColorHex;
    public string CooldownColorHex { get; set; } = DefaultCooldownColorHex;
    public string DurationInactiveColorHex { get; set; } = DefaultDurationInactiveColorHex;
    public string FontFamily { get; set; } = DefaultFontFamily;

    public void Normalize()
    {
        if (!Enum.IsDefined(StripMode))
        {
            StripMode = StripFillMode.Solid;
        }

        StripWidthPx = StripWidthPx <= 0 ? 0 : Math.Clamp(StripWidthPx, 4, 24);
        StripGapPx = Math.Clamp(StripGapPx, 2, 32);
        Opacity = double.IsFinite(Opacity) ? Math.Clamp(Opacity, 0.20, 1.00) : 0.95;
        RefreshRateHz = RefreshRateHz >= 45 ? 60 : 30;

        BoxBackgroundHex = NormalizeHexColor(BoxBackgroundHex, DefaultBoxBackgroundHex);
        BoxBorderHex = NormalizeHexColor(BoxBorderHex, DefaultBoxBorderHex);
        BoxTextColorHex = NormalizeHexColor(BoxTextColorHex, DefaultBoxTextColorHex);
        ReadyColorHex = NormalizeHexColor(ReadyColorHex, DefaultReadyColorHex);
        CooldownColorHex = NormalizeHexColor(CooldownColorHex, DefaultCooldownColorHex);
        DurationInactiveColorHex = NormalizeHexColor(DurationInactiveColorHex, DefaultDurationInactiveColorHex);
        FontFamily = string.IsNullOrWhiteSpace(FontFamily) ? DefaultFontFamily : FontFamily.Trim();
    }

    public void ResetAppearanceDefaults()
    {
        StripMode = StripFillMode.Solid;
        StripWidthPx = 8;
        StripGapPx = 6;
        Opacity = 0.95;
        ShowDecimals = false;
        RefreshRateHz = 30;
        BoxBackgroundHex = DefaultBoxBackgroundHex;
        BoxBorderHex = DefaultBoxBorderHex;
        BoxTextColorHex = DefaultBoxTextColorHex;
        ReadyColorHex = DefaultReadyColorHex;
        CooldownColorHex = DefaultCooldownColorHex;
        DurationInactiveColorHex = DefaultDurationInactiveColorHex;
        FontFamily = DefaultFontFamily;
    }

    public static bool IsValidHexColor(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        return HexColorRegex().IsMatch(value.Trim());
    }

    private static string NormalizeHexColor(string? value, string fallback)
    {
        var trimmed = value?.Trim() ?? string.Empty;
        return IsValidHexColor(trimmed) ? trimmed.ToUpperInvariant() : fallback;
    }

    [GeneratedRegex("^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$")]
    private static partial Regex HexColorRegex();
}
