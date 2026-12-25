using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SchoolManager.Application.SchoolSettings;

namespace SchoolManager.Desktop.Screens.UI42_Settings;

/// <summary>Makes a chosen logo small enough for TBL-07: a PNG at most 600 dots on its longer side.</summary>
public static class LogoShrinker
{
    private const long LargestFile = 20 * 1024 * 1024;
    private const int LargestKept = 2 * 1024 * 1024;

    /// <summary>Null if the file is too large, not a picture, or cannot be read.</summary>
    public static LogoImage? From(string path)
    {
        try
        {
            if (new FileInfo(path).Length > LargestFile)
            {
                return null;
            }

            using var file = File.OpenRead(path);
            var picture = BitmapDecoder.Create(file, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];

            foreach (var side in new[] { 600, 300 })
            {
                var content = Png(picture, side);

                if (content.Length <= LargestKept)
                {
                    return new LogoImage(Path.GetFileName(path), "image/png", content);
                }
            }

            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException
            or ArgumentException or FormatException or OverflowException or OutOfMemoryException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    private static byte[] Png(BitmapSource picture, int longest)
    {
        var scale = Math.Min(1.0, (double)longest / Math.Max(picture.PixelWidth, picture.PixelHeight));
        BitmapSource small = scale < 1 ? new TransformedBitmap(picture, new ScaleTransform(scale, scale)) : picture;
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(small));
        using var bytes = new MemoryStream();
        encoder.Save(bytes);
        return bytes.ToArray();
    }
}
