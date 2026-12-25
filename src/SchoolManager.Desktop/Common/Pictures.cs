using System.IO;
using System.Windows.Media.Imaging;

namespace SchoolManager.Desktop.Common;

/// <summary>Turns the bytes of a JPG or PNG into something to show.</summary>
internal static class Pictures
{
    /// <param name="width">Read no wider than this, to save memory. 0 for the full size.</param>
    /// <returns>Null if it is not a picture that can be shown.</returns>
    public static BitmapSource? From(byte[]? content, int width = 0)
    {
        if (content is null)
        {
            return null;
        }

        try
        {
            using var stream = new MemoryStream(content);
            var picture = new BitmapImage();
            picture.BeginInit();
            picture.CacheOption = BitmapCacheOption.OnLoad;
            picture.DecodePixelWidth = width;
            picture.StreamSource = stream;
            picture.EndInit();
            picture.Freeze();
            return picture;
        }
        catch (Exception error) when (error is NotSupportedException or IOException or FileFormatException
            or ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }
}
