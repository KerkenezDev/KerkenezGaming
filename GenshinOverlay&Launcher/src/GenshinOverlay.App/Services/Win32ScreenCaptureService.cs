using System.Runtime.InteropServices;
using GenshinOverlay.App.Native;
using GenshinOverlay.Core.Models;
using GenshinOverlay.Core.Vision;

namespace GenshinOverlay.App.Services;

/// <summary>
/// Lightweight Win32 GDI ROI capture (zero memory reading, captures only the
/// requested right-side party HUD band).
/// </summary>
internal static class Win32ScreenCaptureService
{
    public static double GetWindowDpiScale(nint hwnd)
    {
        if (hwnd == nint.Zero)
        {
            return 1.0;
        }

        try
        {
            var dpi = Win32Interop.GetDpiForWindow(hwnd);
            if (dpi > 0)
            {
                return Math.Max(0.5, dpi / 96.0);
            }
        }
        catch
        {
            // Fall back to 100% scale on older Windows builds.
        }

        return 1.0;
    }

    public static BgraFrame? CaptureClientRoi(ScreenRect clientRect, ScreenRect roiInClient)
    {
        if (clientRect.IsEmpty || roiInClient.IsEmpty)
        {
            return null;
        }

        var width = roiInClient.Width;
        var height = roiInClient.Height;
        var srcX = clientRect.X + roiInClient.X;
        var srcY = clientRect.Y + roiInClient.Y;

        var screenDc = nint.Zero;
        var memDc = nint.Zero;
        var bitmap = nint.Zero;
        var oldBitmap = nint.Zero;

        try
        {
            screenDc = Win32Interop.GetDC(nint.Zero);
            if (screenDc == nint.Zero)
            {
                return null;
            }

            memDc = Win32Interop.CreateCompatibleDC(screenDc);
            if (memDc == nint.Zero)
            {
                return null;
            }

            bitmap = Win32Interop.CreateCompatibleBitmap(screenDc, width, height);
            if (bitmap == nint.Zero)
            {
                return null;
            }

            oldBitmap = Win32Interop.SelectObject(memDc, bitmap);
            if (!Win32Interop.BitBlt(memDc, 0, 0, width, height, screenDc, srcX, srcY, Win32Interop.SRCCOPY))
            {
                return null;
            }

            var stride = width * 4;
            var pixels = new byte[stride * height];
            var bi = new Win32Interop.BITMAPINFO
            {
                bmiHeader = new Win32Interop.BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<Win32Interop.BITMAPINFOHEADER>(),
                    biWidth = width,
                    biHeight = -height, // negative = top-down BGRA
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = Win32Interop.BI_RGB,
                    biSizeImage = (uint)pixels.Length
                }
            };

            var scanLines = Win32Interop.GetDIBits(
                memDc,
                bitmap,
                0,
                (uint)height,
                pixels,
                ref bi,
                Win32Interop.DIB_RGB_COLORS);

            if (scanLines == 0)
            {
                return null;
            }

            return new BgraFrame(pixels, width, height, stride, roiInClient, clientRect);
        }
        finally
        {
            if (oldBitmap != nint.Zero && memDc != nint.Zero)
            {
                Win32Interop.SelectObject(memDc, oldBitmap);
            }

            if (bitmap != nint.Zero)
            {
                Win32Interop.DeleteObject(bitmap);
            }

            if (memDc != nint.Zero)
            {
                Win32Interop.DeleteDC(memDc);
            }

            if (screenDc != nint.Zero)
            {
                Win32Interop.ReleaseDC(nint.Zero, screenDc);
            }
        }
    }
}
