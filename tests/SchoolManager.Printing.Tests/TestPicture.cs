using System.Buffers.Binary;
using System.IO.Compression;

namespace SchoolManager.Printing.Tests;

/// <summary>Made-up pictures for the tests: a 3 by 3 grid of plain colours, so that a crop can be told by the colour at a place. None is from the real app.</summary>
internal static class TestPicture
{
    /// <summary>The nine colours, row by row, so that every cell can be told from the others.</summary>
    public static readonly (byte R, byte G, byte B)[] Cells =
    [
        (220, 30, 30), (30, 160, 30), (30, 30, 220),
        (240, 230, 40), (30, 160, 160), (160, 30, 160),
        (120, 70, 20), (200, 90, 30), (30, 90, 200),
    ];

    /// <summary>A PNG of the given size, in 3 by 3 cells of plain colour. With <paramref name="clearLeft"/>, the left third has no colour at all (transparent).</summary>
    public static byte[] Grid(int width, int height, bool clearLeft = false)
    {
        var raw = new byte[height * ((width * 4) + 1)];

        for (var y = 0; y < height; y++)
        {
            var line = y * ((width * 4) + 1);
            raw[line] = 0;

            for (var x = 0; x < width; x++)
            {
                var (r, g, b) = Cells[(y * 3 / height * 3) + (x * 3 / width)];
                var at = line + 1 + (x * 4);
                var clear = clearLeft && x * 3 < width;
                raw[at] = clear ? (byte)0 : r;
                raw[at + 1] = clear ? (byte)0 : g;
                raw[at + 2] = clear ? (byte)0 : b;
                raw[at + 3] = clear ? (byte)0 : (byte)255;
            }
        }

        using var packed = new MemoryStream();
        using (var zlib = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(raw);
        }

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8;
        header[9] = 6;

        using var file = new MemoryStream();
        file.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        Chunk(file, "IHDR", header);
        Chunk(file, "IDAT", packed.ToArray());
        Chunk(file, "IEND", []);
        return file.ToArray();
    }

    private static void Chunk(MemoryStream file, string type, byte[] data)
    {
        var length = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        file.Write(length);

        var body = new byte[4 + data.Length];
        System.Text.Encoding.ASCII.GetBytes(type).CopyTo(body, 0);
        data.CopyTo(body, 4);
        file.Write(body);

        var crc = ~body.Aggregate(0xFFFFFFFFu, (value, next) =>
        {
            value ^= next;

            for (var bit = 0; bit < 8; bit++)
            {
                value = (value & 1) != 0 ? (value >> 1) ^ 0xEDB88320u : value >> 1;
            }

            return value;
        });
        var sum = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(sum, crc);
        file.Write(sum);
    }

    /// <summary>Which of the nine colours a dot is, or -1 when it is none of them (paper, text, a card colour, the edge of a picture).</summary>
    public static int CellAt(Png page, int x, int y)
    {
        var at = ((y * page.Width) + x) * page.Channels;

        for (var cell = 0; cell < Cells.Length; cell++)
        {
            var (r, g, b) = Cells[cell];

            if (Math.Abs(page.Dots[at] - r) <= 8 && Math.Abs(page.Dots[at + 1] - g) <= 8 && Math.Abs(page.Dots[at + 2] - b) <= 8)
            {
                return cell;
            }
        }

        return -1;
    }

    /// <summary>The box round every dot of the nine colours on the page (the photo, because nothing else on a card has them), and how many dots there are.</summary>
    public static (int Left, int Top, int Right, int Bottom, int Dots) Find(Png page)
    {
        int left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1, dots = 0;

        for (var y = 0; y < page.Height; y++)
        {
            for (var x = 0; x < page.Width; x++)
            {
                if (CellAt(page, x, y) >= 0)
                {
                    left = Math.Min(left, x);
                    top = Math.Min(top, y);
                    right = Math.Max(right, x);
                    bottom = Math.Max(bottom, y);
                    dots++;
                }
            }
        }

        return (left, top, right, bottom, dots);
    }
}
