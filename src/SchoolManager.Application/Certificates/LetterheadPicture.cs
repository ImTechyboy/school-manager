using SchoolManager.Application.Common;

namespace SchoolManager.Application.Certificates;

/// <summary>A picture the school chose for its letterhead, not saved yet (DEC-121).</summary>
public sealed record LetterheadPicture(string FileName, byte[] Content);

/// <summary>What is checked about the school's letterhead picture before it is kept (DEC-121).</summary>
public static class LetterheadRules
{
    /// <summary>The limit of the attachment table.</summary>
    public const int LargestBytes = 2 * 1024 * 1024;

    public const string TooBig = "This picture is bigger than 2 MB. Choose a smaller picture or a ready design.";
    public const string WrongKind = "This is not a JPEG or PNG picture. Choose another picture or a ready design.";
    public const string NotA4 = "This picture is not A4 portrait. Choose another picture or a ready design.";
    public const string NoPicture = "Choose a picture for the letterhead first.";
    public const string WrongSpace = "The space at the top and at the bottom must be whole millimetres from 0 to 100.";
    public const string DoesNotFit = "These details do not fit in the space left on this letterhead. Reduce the space at the top or bottom, or choose a ready design.";

    /// <summary>Width to height of A4 portrait, 1 to 1.414. A picture within 3% of it is accepted.</summary>
    public const double A4Ratio = 210.0 / 297.0;

    public const double Tolerance = 0.03;

    /// <summary>The image kind and its size in dots, or null if the bytes are not a JPEG or PNG picture.</summary>
    public static (string Mime, int Width, int Height)? Read(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);

        if (content.Length >= 24 && content[0] == 0x89 && content[1] == 0x50 && content[2] == 0x4E && content[3] == 0x47)
        {
            // The first chunk of a PNG is IHDR: width and height, four bytes each, from byte 16.
            var width = (content[16] << 24) | (content[17] << 16) | (content[18] << 8) | content[19];
            var height = (content[20] << 24) | (content[21] << 16) | (content[22] << 8) | content[23];

            return width > 0 && height > 0 ? ("image/png", width, height) : null;
        }

        if (content.Length >= 4 && content[0] == 0xFF && content[1] == 0xD8)
        {
            // A JPEG is a list of segments. The first "start of frame" has the size.
            var at = 2;

            while (at + 9 < content.Length)
            {
                if (content[at] != 0xFF)
                {
                    return null;
                }

                var marker = content[at + 1];

                if (marker is 0xD8 or 0x01 or (>= 0xD0 and <= 0xD7))
                {
                    at += 2;
                    continue;
                }

                var length = (content[at + 2] << 8) | content[at + 3];

                if (marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
                {
                    var height = (content[at + 5] << 8) | content[at + 6];
                    var width = (content[at + 7] << 8) | content[at + 8];

                    return width > 0 && height > 0 ? ("image/jpeg", width, height) : null;
                }

                at += 2 + length;
            }
        }

        return null;
    }

    /// <summary>Why the picture is refused, or null if it can be kept.</summary>
    public static string? Problem(LetterheadPicture picture)
    {
        ArgumentNullException.ThrowIfNull(picture);

        if (picture.Content.Length > LargestBytes)
        {
            return TooBig;
        }

        var info = Read(picture.Content);

        if (info is null)
        {
            return WrongKind;
        }

        var (_, width, height) = info.Value;

        return Math.Abs((double)width / height - A4Ratio) / A4Ratio > Tolerance ? NotA4 : null;
    }
}
