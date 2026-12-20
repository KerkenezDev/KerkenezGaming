using System.Buffers.Binary;
using System.IO.Compression;
using GenshinOverlay.Core.Models;
using GenshinOverlay.Core.Vision;

namespace GenshinOverlay.Tests;

/// <summary>
/// Minimal zero-dependency decoder for 8-bit non-interlaced RGB/RGBA PNG files
/// so automated tests can validate PartyHudDetector against local reference screenshots.
/// </summary>
internal static class TestPngLoader
{
    private static readonly byte[] Signature = [137, 80, 78, 71, 13, 10, 26, 10];

    public static BgraFrame LoadRoiAsBgraFrame(string path, ScreenRect? roiOverride = null) =>
        LoadRoiAsBgraFrame(path, roiOverride.HasValue ? _ => roiOverride.Value : PartyHudDetector.ComputeSearchRoi);

    public static BgraFrame LoadRoiAsBgraFrame(string path, Func<ScreenRect, ScreenRect> roiSelector)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length < 8 || !bytes.AsSpan(0, 8).SequenceEqual(Signature))
        {
            throw new InvalidDataException($"Not a valid PNG file: {path}");
        }

        var pos = 8;
        int width = 0, height = 0;
        byte bitDepth = 0, colorType = 0, interlace = 0;
        using var idat = new MemoryStream();

        while (pos + 8 <= bytes.Length)
        {
            var len = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(pos, 4));
            var type = System.Text.Encoding.ASCII.GetString(bytes, pos + 4, 4);
            pos += 8;

            if (type == "IHDR")
            {
                width = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(pos, 4));
                height = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(pos + 4, 4));
                bitDepth = bytes[pos + 8];
                colorType = bytes[pos + 9];
                interlace = bytes[pos + 12];
            }
            else if (type == "IDAT")
            {
                idat.Write(bytes, pos, len);
            }
            else if (type == "IEND")
            {
                break;
            }

            pos += len + 4; // skip CRC
        }

        if (bitDepth != 8 || interlace != 0 || colorType is not (2 or 6))
        {
            throw new NotSupportedException(
                $"Unsupported PNG format (bitDepth={bitDepth}, colorType={colorType}, interlace={interlace}) in {path}");
        }

        var bpp = colorType == 6 ? 4 : 3;
        var rawStride = width * bpp;
        idat.Position = 0;

        byte[] decoded;
        using (var zlib = new ZLibStream(idat, CompressionMode.Decompress))
        using (var ms = new MemoryStream((rawStride + 1) * height))
        {
            zlib.CopyTo(ms);
            decoded = ms.ToArray();
        }

        var clientRect = new ScreenRect(0, 0, width, height);
        var roi = roiSelector(clientRect);
        var bgraStride = roi.Width * 4;
        var bgra = new byte[bgraStride * roi.Height];

        var prevRow = new byte[rawStride];
        var curRow = new byte[rawStride];

        for (var y = 0; y < roi.Bottom; y++)
        {
            var srcOffset = y * (rawStride + 1);
            var filter = decoded[srcOffset];
            Buffer.BlockCopy(decoded, srcOffset + 1, curRow, 0, rawStride);
            UnfilterRow(filter, curRow, prevRow, bpp);

            if (y >= roi.Y)
            {
                var dstY = y - roi.Y;
                var dstRowOffset = dstY * bgraStride;
                for (var x = 0; x < roi.Width; x++)
                {
                    var sx = (roi.X + x) * bpp;
                    var dx = dstRowOffset + (x * 4);
                    bgra[dx] = curRow[sx + 2];     // B
                    bgra[dx + 1] = curRow[sx + 1]; // G
                    bgra[dx + 2] = curRow[sx];     // R
                    bgra[dx + 3] = bpp == 4 ? curRow[sx + 3] : (byte)255;
                }
            }

            (prevRow, curRow) = (curRow, prevRow);
        }

        return new BgraFrame(bgra, roi.Width, roi.Height, bgraStride, roi, clientRect);
    }

    private static void UnfilterRow(byte filter, byte[] row, byte[] prev, int bpp)
    {
        switch (filter)
        {
            case 0: // None
                break;
            case 1: // Sub
                for (var i = bpp; i < row.Length; i++)
                {
                    row[i] = unchecked((byte)(row[i] + row[i - bpp]));
                }
                break;
            case 2: // Up
                for (var i = 0; i < row.Length; i++)
                {
                    row[i] = unchecked((byte)(row[i] + prev[i]));
                }
                break;
            case 3: // Average
                for (var i = 0; i < row.Length; i++)
                {
                    var left = i >= bpp ? row[i - bpp] : 0;
                    row[i] = unchecked((byte)(row[i] + ((left + prev[i]) >> 1)));
                }
                break;
            case 4: // Paeth
                for (var i = 0; i < row.Length; i++)
                {
                    var a = i >= bpp ? row[i - bpp] : 0;
                    var b = prev[i];
                    var c = i >= bpp ? prev[i - bpp] : 0;
                    row[i] = unchecked((byte)(row[i] + PaethPredictor(a, b, c)));
                }
                break;
            default:
                throw new InvalidDataException($"Unknown PNG filter byte: {filter}");
        }
    }

    private static int PaethPredictor(int a, int b, int c)
    {
        var p = a + b - c;
        var pa = Math.Abs(p - a);
        var pb = Math.Abs(p - b);
        var pc = Math.Abs(p - c);
        if (pa <= pb && pa <= pc) return a;
        if (pb <= pc) return b;
        return c;
    }
}
