using QuestPDF.Drawing.Exceptions;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using SchoolManager.Application.Students;

namespace SchoolManager.Printing.Common;

/// <summary>
/// A person's photo in a frame of its own shape (3:4 on the ID cards, 4:5 on the report card). The photo fills the frame, cut from
/// its centre and never stretched: a wide or a square picture loses its sides, a tall one its top and foot. It is a plain picture
/// of the page (not a picture inside a drawing), so the PDF keeps it in its small packed form, and the file stays small.
/// </summary>
internal static class PhotoFrame
{
    /// <summary>
    /// Draws the photo into <paramref name="box"/>, which is <paramref name="width"/> x <paramref name="height"/> mm, with a line round it
    /// of <paramref name="linePoints"/> (points, as the line round the empty frame). Returns false, and draws nothing, when there is no
    /// photo or it is not a picture that can be drawn: the caller then shows the empty frame. A round frame has no line of its own (the card draws its ring).
    /// </summary>
    public static bool Draw(IContainer box, byte[]? photo, float width, float height, string? line, float linePoints, string behind, bool round = false)
    {
        if (photo is not { Length: > 0 } || FileKind.MimeType(photo) is not ("image/jpeg" or "image/png"))
        {
            return false;
        }

        Image picture;
        ImageSize size;

        try
        {
            picture = Image.FromBinaryData(photo);
            size = picture.Size;
        }
        catch (Exception error) when (error is DocumentComposeException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            // A damaged file: the card keeps its empty frame, and the other cards of the class still print.
            return false;
        }

        if (size.Width < 1 || size.Height < 1)
        {
            return false;
        }

        // The picture is scaled until it covers the frame, and its middle is put on the middle of the frame.
        var scale = Math.Max(width / size.Width, height / size.Height);
        var drawnWidth = size.Width * scale;
        var drawnHeight = size.Height * scale;

        box.Layers(layers =>
        {
            layers.PrimaryLayer().Background(behind).CornerRadius(round ? Math.Min(width, height) / 2 : 0.01f, Unit.Millimetre).Element(clipped => clipped
                .Unconstrained()
                .OffsetX((width - drawnWidth) / 2, Unit.Millimetre)
                .OffsetY((height - drawnHeight) / 2, Unit.Millimetre)
                .Width(drawnWidth, Unit.Millimetre).Height(drawnHeight, Unit.Millimetre)
                .Image(picture).FitUnproportionally());

            if (line is not null)
            {
                layers.Layer().Border(linePoints).BorderColor(line);
            }
        });

        return true;
    }
}
