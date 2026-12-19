using GenshinOverlay.Core;
using GenshinOverlay.Core.Models;

namespace GenshinOverlay.Tests;

public class CoreGeometryTests
{
    [Fact]
    public void ScreenRect_EdgesAndEmpty_AreComputedCorrectly()
    {
        var rect = new ScreenRect(100, 200, 40, 34);
        Assert.Equal(140, rect.Right);
        Assert.Equal(234, rect.Bottom);
        Assert.False(rect.IsEmpty);

        Assert.True(new ScreenRect(0, 0, 0, 34).IsEmpty);
        Assert.True(new ScreenRect(0, 0, 40, -1).IsEmpty);
    }

    [Theory]
    [InlineData(0, 0, 2560, 1600)]    // 16:10 reference
    [InlineData(0, 0, 1920, 1080)]    // 16:9 standard
    [InlineData(0, 0, 3440, 1440)]    // 21:9 ultrawide
    [InlineData(120, 80, 1600, 900)]  // windowed with offset
    public void ScreenRect_NormalizeAndDenormalize_RoundTripsAcrossResolutions(
        int containerX, int containerY, int containerWidth, int containerHeight)
    {
        var container = new ScreenRect(containerX, containerY, containerWidth, containerHeight);
        const double nx = 0.9672;
        const double ny = 0.3075;
        const double nw = 0.0156;
        const double nh = 0.0213;

        var rect = ScreenRect.FromNormalized(container, nx, ny, nw, nh);
        var (actualNx, actualNy, actualNw, actualNh) = rect.NormalizeRelativeTo(container);

        Assert.InRange(actualNx, nx - 0.002, nx + 0.002);
        Assert.InRange(actualNy, ny - 0.002, ny + 0.002);
        Assert.InRange(actualNw, nw - 0.002, nw + 0.002);
        Assert.InRange(actualNh, nh - 0.002, nh + 0.002);
    }

    [Fact]
    public void ScreenRect_EmptyContainer_ThrowsArgumentException()
    {
        var empty = new ScreenRect(0, 0, 0, 0);
        var rect = new ScreenRect(10, 10, 20, 20);

        Assert.Throws<ArgumentException>(() => rect.NormalizeRelativeTo(empty));
        Assert.Throws<ArgumentException>(() => ScreenRect.FromNormalized(empty, 0.1, 0.1, 0.1, 0.1));
    }

    [Fact]
    public void AppInfo_SupportedGameProcesses_ContainsGlobalAndCnClients()
    {
        Assert.Contains("GenshinImpact", AppInfo.SupportedGameProcessNames);
        Assert.Contains("YuanShen", AppInfo.SupportedGameProcessNames);
    }

    [Fact]
    public void PartyHudAnchor_StoresSlotBoxesAndWarningFlag()
    {
        var client = new ScreenRect(0, 0, 2560, 1600);
        var slots = new Dictionary<PartySlotIndex, ScreenRect>
        {
            [PartySlotIndex.Slot1] = new(2476, 492, 40, 34),
            [PartySlotIndex.Slot2] = new(2476, 613, 40, 34)
        };

        var anchor = new PartyHudAnchor(client, slots, IsPartialPartyWarning: true, DpiScale: 1.5);

        Assert.True(anchor.IsPartialPartyWarning);
        Assert.Equal(2, anchor.SlotBoxes.Count);
        Assert.Equal(1.5, anchor.DpiScale);
    }
}
