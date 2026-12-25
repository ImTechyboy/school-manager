using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SchoolManager.Application.Students;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Gallery;

/// <summary>The photo rule of TASK-024, which needs the picture parts of Windows. It makes no pictures.</summary>
internal static class PhotoCheck
{
    public static IEnumerable<string> Run()
    {
        var shrinker = new PhotoShrinker();

        // Noise is the hardest to make small.
        var noise = new byte[2400 * 1800 * 4];
        new Random(1).NextBytes(noise);

        foreach (var problem in Fits("A large noisy photo", shrinker, Png(2400, 1800, noise), maxWidth: 400, maxHeight: 300))
        {
            yield return problem;
        }

        foreach (var problem in Fits("A tall photo", shrinker, Png(500, 2000, Flat(500, 2000, 255)), maxWidth: 125, maxHeight: 500))
        {
            yield return problem;
        }

        foreach (var problem in Fits("A small photo", shrinker, Png(120, 90, Flat(120, 90, 255)), maxWidth: 120, maxHeight: 90))
        {
            yield return problem;
        }

        // Stored on its side, with the mark that says to turn it.
        foreach (var problem in Fits("A photo on its side", shrinker, SideJpeg(), maxWidth: 200, maxHeight: 300))
        {
            yield return problem;
        }

        var clear = shrinker.Shrink(Png(50, 50, Flat(50, 50, 0)));
        var pixel = new byte[4];

        if (clear.IsSuccess)
        {
            var frame = Read(clear.Value);
            new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0)
                .CopyPixels(new System.Windows.Int32Rect(25, 25, 1, 1), pixel, 4, 0);
        }

        if (pixel[0] < 250 || pixel[1] < 250 || pixel[2] < 250)
        {
            yield return "A see-through picture did not turn white";
        }

        if (shrinker.Shrink([0xFF, 0xD8, 0xFF, 1, 2, 3]).IsSuccess || shrinker.Shrink([1, 2, 3]).IsSuccess)
        {
            yield return "A file that is not a picture was accepted as a photo";
        }
    }

    private static IEnumerable<string> Fits(string what, PhotoShrinker shrinker, byte[] photo, int maxWidth, int maxHeight)
    {
        var small = shrinker.Shrink(photo);

        if (!small.IsSuccess)
        {
            yield return $"{what} was refused";
            yield break;
        }

        var frame = Read(small.Value);

        if (small.Value.Length > IPhotoShrinker.MaxBytes || small.Value is not [0xFF, 0xD8, ..]
            || frame.PixelWidth > maxWidth || frame.PixelHeight > maxHeight)
        {
            yield return $"{what} came out as {frame.PixelWidth} x {frame.PixelHeight}, {small.Value.Length} bytes";
        }

        // Noise may have to be made smaller than the box. The others fill it.
        if (!what.Contains("noisy", StringComparison.Ordinal)
            && (frame.PixelWidth != maxWidth || frame.PixelHeight != maxHeight))
        {
            yield return $"{what} is {frame.PixelWidth} x {frame.PixelHeight}, not {maxWidth} x {maxHeight}";
        }
    }

    private static byte[] Flat(int width, int height, byte value)
    {
        var pixels = new byte[width * height * 4];
        Array.Fill(pixels, value);
        return pixels;
    }

    private static byte[] Png(int width, int height, byte[] bgra) =>
        Saved(new PngBitmapEncoder(), Picture(width, height, bgra), null);

    // 300 wide and 200 high as stored, to be shown a quarter turn round.
    private static byte[] SideJpeg()
    {
        var metadata = new BitmapMetadata("jpg");
        metadata.SetQuery("/app1/ifd/{ushort=274}", (ushort)6);
        return Saved(new JpegBitmapEncoder(), Picture(300, 200, Flat(300, 200, 200)), metadata);
    }

    private static BitmapSource Picture(int width, int height, byte[] bgra) =>
        BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, bgra, width * 4);

    private static byte[] Saved(BitmapEncoder encoder, BitmapSource picture, BitmapMetadata? metadata)
    {
        encoder.Frames.Add(BitmapFrame.Create(picture, null, metadata, null));
        using var output = new MemoryStream();
        encoder.Save(output);
        return output.ToArray();
    }

    private static BitmapFrame Read(byte[] bytes)
    {
        using var input = new MemoryStream(bytes);
        return BitmapFrame.Create(input, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
    }
}
