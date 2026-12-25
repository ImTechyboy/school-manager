using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SchoolManager.Application.Common;
using SchoolManager.Application.Students;

namespace SchoolManager.Desktop.Common;

/// <summary>
/// Makes a student's photo at most 400 x 500 and 100 KB (TASK-024), with the picture parts that come
/// with Windows. A photo from a phone is turned the right way up first.
/// </summary>
public sealed class PhotoShrinker : IPhotoShrinker
{
    private const int MaxWidth = 400;
    private const int MaxHeight = 500;

    public Result<byte[]> Shrink(byte[] photo)
    {
        ArgumentNullException.ThrowIfNull(photo);

        try
        {
            using var input = new MemoryStream(photo);
            var frame = BitmapFrame.Create(input, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var upright = Upright(frame);
            var scale = Math.Min(1.0, Math.Min(
                (double)MaxWidth / upright.PixelWidth, (double)MaxHeight / upright.PixelHeight));

            // Ever poorer, then ever smaller, until it is small enough.
            while (true)
            {
                var picture = Drawn(
                    upright,
                    Math.Max(1, (int)(upright.PixelWidth * scale)),
                    Math.Max(1, (int)(upright.PixelHeight * scale)));

                for (var quality = 90; quality >= 50; quality -= 10)
                {
                    var encoder = new JpegBitmapEncoder { QualityLevel = quality };
                    encoder.Frames.Add(BitmapFrame.Create(picture));
                    using var output = new MemoryStream();
                    encoder.Save(output);

                    if (output.Length <= IPhotoShrinker.MaxBytes)
                    {
                        return Result.Success(output.ToArray());
                    }
                }

                scale *= 0.8;
            }
        }
        catch (Exception error) when (error is NotSupportedException or IOException or FileFormatException
            or ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            return Result.Failure<byte[]>(new AppError(AppErrorKind.Input, "This file is not a photo the app can read."));
        }
    }

    // Phones often store a photo on its side, with a number saying how to turn it.
    private static BitmapSource Upright(BitmapFrame frame)
    {
        var turn = frame.Metadata is BitmapMetadata { Format: "jpg" } data && data.GetQuery("/app1/ifd/{ushort=274}") is ushort way
            ? way switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 }
            : 0;

        return turn == 0 ? frame : new TransformedBitmap(frame, new RotateTransform(turn));
    }

    // On white, because a JPEG has no see-through parts and would show them black.
    private static RenderTargetBitmap Drawn(BitmapSource source, int width, int height)
    {
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);

        using (var drawing = visual.RenderOpen())
        {
            var all = new Rect(0, 0, width, height);
            drawing.DrawRectangle(Brushes.White, null, all);
            drawing.DrawImage(source, all);
        }

        var picture = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        picture.Render(visual);
        return picture;
    }
}
