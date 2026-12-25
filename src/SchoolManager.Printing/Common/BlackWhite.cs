using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace SchoolManager.Printing.Common;

/// <summary>
/// A picture of pure black and white dots, which any thermal printer driver can print. Every dot
/// darker than one fixed limit becomes black and the rest white. There are no grey patterns.
/// </summary>
public sealed class BlackWhite
{
    // 0 is black and 255 is white. Above the middle, so that the thin strokes of Hindi letters stay.
    private const int Limit = 160;

    // One byte for each dot, 0 or 255, row after row.
    private readonly byte[] _dots;

    private BlackWhite(int width, int height, byte[] dots, int unclear)
    {
        UnclearDots = unclear;
        Width = width;
        Height = height;
        _dots = dots;
    }

    public int Width { get; }

    public int Height { get; }

    /// <summary>How many dots were grey or coloured before they became black or white.</summary>
    internal int UnclearDots { get; }

    /// <summary>Reads an 8-bit colour PNG, which is what QuestPDF makes.</summary>
    public static BlackWhite From(byte[] png)
    {
        int width = 0, height = 0, channels = 0;
        using var packed = new MemoryStream();

        for (var at = 8; at < png.Length;)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at));
            var type = Encoding.ASCII.GetString(png, at + 4, 4);
            var data = png.AsSpan(at + 8, length);

            if (type == "IHDR")
            {
                width = BinaryPrimitives.ReadInt32BigEndian(data);
                height = BinaryPrimitives.ReadInt32BigEndian(data[4..]);
                channels = (data[8], data[9], data[12]) switch
                {
                    (8, 2, 0) => 3,
                    (8, 6, 0) => 4,
                    _ => throw new NotSupportedException($"PNG of depth {data[8]} and type {data[9]}"),
                };
            }
            else if (type == "IDAT")
            {
                packed.Write(data);
            }

            at += length + 12;
        }

        packed.Position = 0;
        using var rows = new ZLibStream(packed, CompressionMode.Decompress);
        var stride = width * channels;
        var line = new byte[stride];
        var above = new byte[stride];
        var dots = new byte[width * height];
        var unclear = 0;

        for (var y = 0; y < height; y++)
        {
            var filter = rows.ReadByte();
            rows.ReadExactly(line);
            Unfilter(filter, line, above, channels);

            for (var x = 0; x < width; x++)
            {
                var at = x * channels;
                // How bright the eye finds the colour.
                var shade = ((299 * line[at]) + (587 * line[at + 1]) + (114 * line[at + 2])) / 1000;
                var (least, most) = (Math.Min(line[at], Math.Min(line[at + 1], line[at + 2])), Math.Max(line[at], Math.Max(line[at + 1], line[at + 2])));
                unclear += most - least > 48 || shade is >= 64 and < 192 ? 1 : 0;
                dots[(y * width) + x] = shade < Limit ? (byte)0 : (byte)255;
            }

            (line, above) = (above, line);
        }

        return new(width, height, dots, unclear);
    }

    public bool IsWhiteRow(int y) => !_dots.AsSpan(y * Width, Width).Contains((byte)0);

    /// <summary>
    /// The picture cut into pages of at most so many rows. A cut is made in a blank row, so no line of
    /// text is halved, unless a whole page has no blank row.
    /// </summary>
    internal IEnumerable<(int First, int Rows)> Pieces(int rowsPerPage)
    {
        for (var first = 0; first < Height;)
        {
            var end = Math.Min(first + rowsPerPage, Height);
            var cut = end;

            while (cut < Height && cut > first + 1 && !IsWhiteRow(cut - 1))
            {
                cut--;
            }

            if (cut > first + 1 || end == first + 1)
            {
                end = cut;
            }

            yield return (first, end - first);
            first = end;
        }
    }

    public byte[] ToPng(int dotsPerInch) => ToPng(dotsPerInch, 0, Height);

    /// <summary>A PNG of some of the rows, marked with its dots per inch so that it has a true size.</summary>
    public byte[] ToPng(int dotsPerInch, int firstRow, int rows)
    {
        using var packed = new MemoryStream();

        using (var lines = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
        {
            for (var y = firstRow; y < firstRow + rows; y++)
            {
                lines.WriteByte(0); // No filter.
                lines.Write(_dots, y * Width, Width);
            }
        }

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, Width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), rows);
        header[8] = 8; // 8-bit grey, holding only black and white.

        var size = new byte[9];
        var dotsPerMetre = (int)Math.Round(dotsPerInch / 0.0254);
        BinaryPrimitives.WriteInt32BigEndian(size, dotsPerMetre);
        BinaryPrimitives.WriteInt32BigEndian(size.AsSpan(4), dotsPerMetre);
        size[8] = 1; // The unit is the metre.

        using var png = new MemoryStream();
        png.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        Chunk(png, "IHDR", header);
        Chunk(png, "pHYs", size);
        Chunk(png, "IDAT", packed.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    // Each row is stored as the difference from its neighbours (PNG section 9).
    private static void Unfilter(int filter, byte[] line, byte[] above, int channels)
    {
        for (var x = 0; x < line.Length; x++)
        {
            int left = x >= channels ? line[x - channels] : 0;
            int up = above[x];
            int corner = x >= channels ? above[x - channels] : 0;

            line[x] += (byte)(filter switch
            {
                0 => 0,
                1 => left,
                2 => up,
                3 => (left + up) / 2,
                _ => Nearest(left, up, corner),
            });
        }
    }

    private static int Nearest(int left, int up, int corner)
    {
        var guess = left + up - corner;
        var (a, b, c) = (Math.Abs(guess - left), Math.Abs(guess - up), Math.Abs(guess - corner));
        return a <= b && a <= c ? left : b <= c ? up : corner;
    }

    private static void Chunk(Stream png, string type, byte[] data)
    {
        var chunk = new byte[data.Length + 12];
        BinaryPrimitives.WriteInt32BigEndian(chunk, data.Length);
        Encoding.ASCII.GetBytes(type, chunk.AsSpan(4));
        data.CopyTo(chunk, 8);
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(data.Length + 8), Checksum(chunk.AsSpan(4, data.Length + 4)));
        png.Write(chunk);
    }

    // The CRC-32 that PNG asks for.
    private static uint Checksum(ReadOnlySpan<byte> data)
    {
        var sum = uint.MaxValue;

        foreach (var value in data)
        {
            sum ^= value;

            for (var bit = 0; bit < 8; bit++)
            {
                sum = (sum & 1) != 0 ? 0xEDB88320u ^ (sum >> 1) : sum >> 1;
            }
        }

        return ~sum;
    }
}
