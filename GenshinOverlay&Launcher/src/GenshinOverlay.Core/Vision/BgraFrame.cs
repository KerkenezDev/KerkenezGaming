using GenshinOverlay.Core.Models;

namespace GenshinOverlay.Core.Vision;

/// <summary>
/// Platform-neutral top-down 32-bit BGRA pixel buffer representing a captured
/// ROI inside the game client area.
/// </summary>
public sealed class BgraFrame
{
    public byte[] Pixels { get; }
    public int Width { get; }
    public int Height { get; }
    public int Stride { get; }
    public ScreenRect RoiInClient { get; }
    public ScreenRect ClientRect { get; }

    public BgraFrame(
        byte[] pixels,
        int width,
        int height,
        int stride,
        ScreenRect roiInClient,
        ScreenRect clientRect)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentException("Frame dimensions must be positive.");
        }

        if (stride < width * 4)
        {
            throw new ArgumentException("Stride must be at least width * 4.", nameof(stride));
        }

        if (pixels.Length < stride * height)
        {
            throw new ArgumentException("Pixel buffer is smaller than stride * height.", nameof(pixels));
        }

        Pixels = pixels;
        Width = width;
        Height = height;
        Stride = stride;
        RoiInClient = roiInClient;
        ClientRect = clientRect;
    }

    public (byte B, byte G, byte R) GetBgr(int x, int y)
    {
        var idx = (y * Stride) + (x * 4);
        return (Pixels[idx], Pixels[idx + 1], Pixels[idx + 2]);
    }
}
