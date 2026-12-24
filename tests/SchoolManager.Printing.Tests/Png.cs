using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace SchoolManager.Printing.Tests;

/// <summary>Reads the plain 8-bit PNG files that QuestPDF makes, so pictures can be compared dot by dot.</summary>
internal sealed record Png(int Width, int Height, int Channels, byte[] Dots)
{
    public static Png Read(byte[] file)
    {
        int width = 0, height = 0, channels = 0;
        using var packed = new MemoryStream();

        for (var at = 8; at < file.Length;)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(at));
            var type = Encoding.ASCII.GetString(file, at + 4, 4);
            var data = file.AsSpan(at + 8, length);

            if (type == "IHDR")
            {
                width = BinaryPrimitives.ReadInt32BigEndian(data);
                height = BinaryPrimitives.ReadInt32BigEndian(data[4..]);
                channels = (data[8], data[9], data[12]) switch
                {
                    (8, 0, 0) => 1,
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
        using var lines = new ZLibStream(packed, CompressionMode.Decompress);
        var stride = width * channels;
        var dots = new byte[stride * height];

        for (var y = 0; y < height; y++)
        {
            var filter = lines.ReadByte();
            var line = dots.AsSpan(y * stride, stride);
            lines.ReadExactly(line);

            // Each line is stored as the difference from its neighbours (PNG section 9).
            for (var x = 0; x < stride; x++)
            {
                int left = x >= channels ? line[x - channels] : 0;
                int up = y > 0 ? dots[((y - 1) * stride) + x] : 0;
                int corner = y > 0 && x >= channels ? dots[((y - 1) * stride) + x - channels] : 0;

                line[x] += (byte)(filter switch
                {
                    0 => 0,
                    1 => left,
                    2 => up,
                    3 => (left + up) / 2,
                    _ => Paeth(left, up, corner),
                });
            }
        }

        return new(width, height, channels, dots);
    }

    /// <summary>Red is enough, because every print is black on white.</summary>
    public int Shade(int x, int y) => Dots[((y * Width) + x) * Channels];

    private static int Paeth(int left, int up, int corner)
    {
        var guess = left + up - corner;
        var (a, b, c) = (Math.Abs(guess - left), Math.Abs(guess - up), Math.Abs(guess - corner));
        return a <= b && a <= c ? left : b <= c ? up : corner;
    }
}
