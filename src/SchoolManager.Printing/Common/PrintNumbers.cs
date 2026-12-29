using System.Globalization;

namespace SchoolManager.Printing.Common;

/// <summary>
/// The plain numbers one print used, for the Stage 0 report (issue 168). Numbers only: no printer
/// name, no PC name and nothing about a person.
/// </summary>
/// <param name="DotsPerInchX">What the printer reports, across.</param>
/// <param name="DotsPerInchY">What the printer reports, down.</param>
/// <param name="PrintableAcross">HORZRES: the dots across that can be printed.</param>
/// <param name="PrintableDown">VERTRES: the dots down that can be printed.</param>
/// <param name="PaperAcross">PHYSICALWIDTH: the dots across the whole sheet.</param>
/// <param name="PaperDown">PHYSICALHEIGHT: the dots down the whole sheet.</param>
/// <param name="UnprintedLeft">PHYSICALOFFSETX.</param>
/// <param name="UnprintedTop">PHYSICALOFFSETY.</param>
/// <param name="PictureWidth">The picture sent, in its own dots.</param>
/// <param name="PictureHeight">The picture sent, in its own dots.</param>
/// <param name="GraphicsDpiX">What the drawing system (GDI+) says the page's dots per inch are.</param>
/// <param name="GraphicsDpiY">The same, down.</param>
/// <param name="ClipAcross">The width of the page as the drawing system counts it, in its own pixels.</param>
/// <param name="ClipDown">The height of the page as the drawing system counts it, in its own pixels.</param>
/// <param name="Where">The rectangle the picture was drawn in, in the drawing system's pixels.</param>
/// <param name="Awareness">How the printing thread sees the screen scale: 0 not aware, 1 system, 2 per monitor, -1 not known.</param>
public sealed record PrintNumbers(
    int DotsPerInchX, int DotsPerInchY, int PrintableAcross, int PrintableDown, int PaperAcross, int PaperDown,
    int UnprintedLeft, int UnprintedTop, int PictureWidth, int PictureHeight,
    double GraphicsDpiX, double GraphicsDpiY, double ClipAcross, double ClipDown, DrawRectangle Where, int Awareness = -1)
{
    public string Words() => string.Create(CultureInfo.InvariantCulture,
        $"dpi {DotsPerInchX}x{DotsPerInchY}; printable dots {PrintableAcross}x{PrintableDown}; sheet dots {PaperAcross}x{PaperDown}; " +
        $"unprinted {UnprintedLeft},{UnprintedTop}; picture {PictureWidth}x{PictureHeight}; " +
        $"drawing system dpi {GraphicsDpiX:0.##}x{GraphicsDpiY:0.##}; drawing system page {ClipAcross:0.##}x{ClipDown:0.##}; " +
        $"drawn at {Where.Left},{Where.Top} size {Where.Width}x{Where.Height}; thread dpi awareness {Awareness}");
}

/// <summary>Where a picture is drawn, in the drawing system's pixels.</summary>
public sealed record DrawRectangle(int Left, int Top, int Width, int Height);

/// <summary>
/// The sums for drawing a page at its true size. The size comes from what the printer reports and
/// from how the drawing system counts the page. It never depends on the screen, and no factor is
/// fixed in the code.
/// </summary>
internal static class PrintGeometry
{
    /// <summary>
    /// How many of the drawing system's pixels fit in one printer dot. 1 when the drawing system counts
    /// the page in printer dots, as it should. Anything that is not believable is taken as 1.
    /// </summary>
    internal static double PixelsPerDot(double drawingPixels, int printerDots)
    {
        if (drawingPixels <= 0 || printerDots <= 0)
        {
            return 1;
        }

        var ratio = drawingPixels / printerDots;
        return ratio is >= 0.1 and <= 10 ? ratio : 1;
    }

    /// <summary>A sheet of A4, 210 x 297 mm, from the corner of the paper.</summary>
    internal static DrawRectangle A4(int dotsPerInchX, int dotsPerInchY, int unprintedLeft, int unprintedTop, double pixelsPerDotX, double pixelsPerDotY) =>
        new(
            (int)Math.Round(-unprintedLeft * pixelsPerDotX),
            (int)Math.Round(-unprintedTop * pixelsPerDotY),
            (int)Math.Round(210 * dotsPerInchX / 25.4 * pixelsPerDotX),
            (int)Math.Round(297 * dotsPerInchY / 25.4 * pixelsPerDotY));

    /// <summary>A picture that is already sized in printer dots, from the left edge of what can be printed.</summary>
    internal static DrawRectangle Dots(int width, int height, double pixelsPerDotX, double pixelsPerDotY) =>
        new(0, 0, (int)Math.Round(width * pixelsPerDotX), (int)Math.Round(height * pixelsPerDotY));

    /// <summary>
    /// One bar of the ruler pages (issue 168), 100 mm long, with ticks every 10 mm and one small square more for
    /// each way of drawing it (method 0, 1, 2), down the page 40 mm apart. Page n also has n + 1 small squares at the right.
    /// All in millimetres from the corner of the paper.
    /// </summary>
    internal static IReadOnlyList<(double X, double Y, double Width, double Height)> RulerShapes(int method, int page)
    {
        var top = 20 + (method * 40);
        List<(double, double, double, double)> shapes = [(20, top, 100, 5)];

        for (var mark = 0; mark <= 10; mark++)
        {
            shapes.Add((20 + (mark * 10) - 0.25, top + 7, 0.5, 6));
        }

        for (var count = 0; count <= method; count++)
        {
            shapes.Add((20 + (count * 10), top + 16, 5, 5));
        }

        for (var count = 0; count <= page; count++)
        {
            shapes.Add((150, 20 + (count * 10), 5, 5));
        }

        return shapes;
    }
}
