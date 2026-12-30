using System.Runtime.InteropServices;
using System.Windows;

namespace SchoolManager.Desktop.Shell;

/// <summary>
/// A maximised window with a WindowChrome overhangs the screen by the size of its resize border, so the top bar and the edges
/// are cut off. The window pads its content by this much while it is maximised, and not otherwise.
/// </summary>
public static class MaximisedEdge
{
    private const int SizeFrameX = 32;
    private const int SizeFrameY = 33;
    private const int PaddedBorder = 92;

    /// <summary>The border of a maximised window, in device independent pixels, for the screen it is on.</summary>
    /// <param name="scale">The screen's scale: 1 at 100%, 1.25 at 125%.</param>
    public static Thickness For(double scale)
    {
        try
        {
            var dpi = (uint)Math.Round(96 * Math.Max(scale, 1));
            var padded = GetSystemMetricsForDpi(PaddedBorder, dpi);
            var across = (GetSystemMetricsForDpi(SizeFrameX, dpi) + padded) / scale;
            var down = (GetSystemMetricsForDpi(SizeFrameY, dpi) + padded) / scale;

            if (across > 0 && down > 0)
            {
                return new Thickness(across, down, across, down);
            }
        }
        catch (EntryPointNotFoundException)
        {
            // Windows before 10 version 1607 has no per screen sizes.
        }

        return SystemParameters.WindowResizeBorderThickness;
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetricsForDpi(int index, uint dpi);
}
