using System.Globalization;
using System.Text;
using SchoolManager.Application.Students;

namespace SchoolManager.Printing.Common;

/// <summary>
/// A person's photo in a frame of its own shape (3:4 on the ID cards, 4:5 on the report card). The photo fills the frame, cut from
/// its centre and never stretched: a wide or a square picture loses its sides, a tall one its top and foot. The frame is a picture
/// of its own (SVG), so that all prints cut a photo the same way, and the round ID card does it the same way.
/// </summary>
internal static class PhotoFrame
{
    /// <summary>The picture of the frame, in millimetres, or null when there is no photo of a kind that can be drawn (the caller then shows the empty frame).</summary>
    public static string? Svg(byte[]? photo, float width, float height, string line, float lineWidth, string behind)
    {
        if (photo is not { Length: > 0 } || FileKind.MimeType(photo) is not { } mime || !mime.StartsWith("image/", StringComparison.Ordinal))
        {
            return null;
        }

        var inner = lineWidth / 2;
        var innerWidth = width - lineWidth;
        var innerHeight = height - lineWidth;
        var svg = new StringBuilder();
        svg.Append(CultureInfo.InvariantCulture, $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {F(width)} {F(height)}\">");

        // The colour behind shows through where the picture is clear (a cut-out photo on no background), instead of the bare paper.
        svg.Append(CultureInfo.InvariantCulture, $"<rect x=\"0\" y=\"0\" width=\"{F(width)}\" height=\"{F(height)}\" fill=\"{behind}\"/>");
        svg.Append(CultureInfo.InvariantCulture, $"<defs><clipPath id=\"frame\"><rect x=\"{F(inner)}\" y=\"{F(inner)}\" width=\"{F(innerWidth)}\" height=\"{F(innerHeight)}\"/></clipPath></defs>");
        svg.Append(CultureInfo.InvariantCulture, $"<image x=\"{F(inner)}\" y=\"{F(inner)}\" width=\"{F(innerWidth)}\" height=\"{F(innerHeight)}\" preserveAspectRatio=\"xMidYMid slice\" clip-path=\"url(#frame)\" href=\"data:{mime};base64,{Convert.ToBase64String(photo)}\"/>");
        svg.Append(CultureInfo.InvariantCulture, $"<rect x=\"{F(inner)}\" y=\"{F(inner)}\" width=\"{F(innerWidth)}\" height=\"{F(innerHeight)}\" fill=\"none\" stroke=\"{line}\" stroke-width=\"{F(lineWidth)}\"/>");
        svg.Append("</svg>");

        return svg.ToString();
    }

    private static string F(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
