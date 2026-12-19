using GenshinOverlay.Core.Layout;
using GenshinOverlay.Core.Models;

namespace GenshinOverlay.Tests;

public class FlyoutPositionerTests
{
    [Fact]
    public void ComputeAnchoredPlacement_Default_AlignsBottomRightAboveTaskbar()
    {
        var workArea = new ScreenRect(0, 0, 1920, 1032);
        var placement = FlyoutPositioner.ComputeAnchoredPlacement(workArea, 430, 580, margin: 12);

        Assert.Equal(1478, placement.Left);
        Assert.Equal(440, placement.Top);
    }

    [Fact]
    public void ComputeAnchoredPlacement_WithCursorAnchor_CentersAndClamps()
    {
        var workArea = new ScreenRect(0, 0, 1920, 1032);

        var centered = FlyoutPositioner.ComputeAnchoredPlacement(workArea, 430, 580, margin: 12, anchorX: 1000);
        Assert.Equal(785, centered.Left);
        Assert.Equal(440, centered.Top);

        var clampedRight = FlyoutPositioner.ComputeAnchoredPlacement(workArea, 430, 580, margin: 12, anchorX: 1910);
        Assert.Equal(1478, clampedRight.Left);

        var clampedLeft = FlyoutPositioner.ComputeAnchoredPlacement(workArea, 430, 580, margin: 12, anchorX: 5);
        Assert.Equal(12, clampedLeft.Left);
    }

    [Fact]
    public void ComputeAnchoredPlacement_NegativeSecondaryMonitor_StaysWithinMonitor()
    {
        var leftMonitor = new ScreenRect(-1920, 0, 1920, 1032);
        var placement = FlyoutPositioner.ComputeAnchoredPlacement(leftMonitor, 430, 580, margin: 10, anchorX: -100);

        Assert.Equal(-440, placement.Left);
        Assert.Equal(442, placement.Top);
    }

    [Fact]
    public void ComputeAnchoredPlacement_SmallWorkArea_CentersWithoutOutOfBoundsNegativeOverflow()
    {
        var tiny = new ScreenRect(0, 0, 400, 500);
        var placement = FlyoutPositioner.ComputeAnchoredPlacement(tiny, 430, 580, margin: 12);

        Assert.Equal(0, placement.Left);
        Assert.Equal(0, placement.Top);
    }
}
