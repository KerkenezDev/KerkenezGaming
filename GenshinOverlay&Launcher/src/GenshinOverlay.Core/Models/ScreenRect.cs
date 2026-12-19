namespace GenshinOverlay.Core.Models;

/// <summary>
/// Integer rectangle in screen or client-area pixels, with helpers for
/// resolution-independent normalization relative to a game client viewport.
/// </summary>
public readonly record struct ScreenRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public bool IsEmpty => Width <= 0 || Height <= 0;

    public (double Nx, double Ny, double Nw, double Nh) NormalizeRelativeTo(ScreenRect container)
    {
        if (container.IsEmpty)
        {
            throw new ArgumentException("Container rectangle must have positive width and height.", nameof(container));
        }

        return (
            (X - container.X) / (double)container.Width,
            (Y - container.Y) / (double)container.Height,
            Width / (double)container.Width,
            Height / (double)container.Height
        );
    }

    public static ScreenRect FromNormalized(ScreenRect container, double nx, double ny, double nw, double nh)
    {
        if (container.IsEmpty)
        {
            throw new ArgumentException("Container rectangle must have positive width and height.", nameof(container));
        }

        var x = container.X + (int)Math.Round(nx * container.Width);
        var y = container.Y + (int)Math.Round(ny * container.Height);
        var width = (int)Math.Round(nw * container.Width);
        var height = (int)Math.Round(nh * container.Height);

        return new ScreenRect(x, y, width, height);
    }
}
