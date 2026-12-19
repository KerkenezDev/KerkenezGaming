using GenshinOverlay.Core.Models;

namespace GenshinOverlay.Core.Layout;

public readonly record struct FlyoutPlacement(double Left, double Top);

public static class FlyoutPositioner
{
    public static FlyoutPlacement ComputeAnchoredPlacement(
        ScreenRect workAreaDip,
        double flyoutWidth,
        double flyoutHeight,
        double margin = 12,
        double? anchorX = null)
    {
        var minLeft = workAreaDip.X + margin;
        var maxLeft = workAreaDip.Right - flyoutWidth - margin;
        var desiredLeft = anchorX.HasValue
            ? anchorX.Value - (flyoutWidth / 2.0)
            : maxLeft;

        var left = maxLeft < minLeft
            ? workAreaDip.X + Math.Max(0, (workAreaDip.Width - flyoutWidth) / 2.0)
            : Math.Clamp(desiredLeft, minLeft, maxLeft);

        var minTop = workAreaDip.Y + margin;
        var maxTop = workAreaDip.Bottom - flyoutHeight - margin;
        var top = maxTop < minTop
            ? workAreaDip.Y + Math.Max(0, (workAreaDip.Height - flyoutHeight) / 2.0)
            : maxTop;

        return new FlyoutPlacement(Math.Round(left), Math.Round(top));
    }
}
