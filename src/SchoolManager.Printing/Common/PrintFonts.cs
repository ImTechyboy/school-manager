using QuestPDF;
using QuestPDF.Drawing;
using QuestPDF.Infrastructure;

namespace SchoolManager.Printing.Common;

/// <summary>
/// Prepares QuestPDF once: the licence, and only the fonts inside the app (DEC-03). Every
/// document calls <see cref="Register"/> before it is drawn.
/// </summary>
public static class PrintFonts
{
    public const string Latin = "Noto Sans";

    /// <summary>The font of the ID cards (DEC-125).</summary>
    public const string Card = "Inter";

    /// <summary>Used for the letters that <see cref="Latin"/> does not have.</summary>
    public const string Hindi = "Noto Sans Devanagari";

    private static readonly Lazy<bool> Setup = new(Load);

    public static void Register() => _ = Setup.Value;

    private static bool Load()
    {
        // QuestPDF Community is free below US$1 million yearly revenue (DEC-08). This is the one place.
        Settings.License = LicenseType.Community;
        Settings.UseSystemFonts = false;
        Settings.FontDiscoveryPath = null;
        Settings.ThrowOnMissingFontFamilies = true;
        // A rare symbol in a name prints as a box. It must not stop the receipt from printing.
        Settings.ThrowOnMissingTextGlyphs = false;

        var assembly = typeof(PrintFonts).Assembly;

        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.EndsWith(".ttf", StringComparison.Ordinal) || n.EndsWith(".otf", StringComparison.Ordinal)))
        {
            using var font = assembly.GetManifestResourceStream(name)!;
            FontManager.RegisterFontFromStream(font);
        }

        return true;
    }
}
