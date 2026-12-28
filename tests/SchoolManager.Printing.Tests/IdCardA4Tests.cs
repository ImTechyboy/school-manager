using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using SchoolManager.Application.Fees;
using SchoolManager.Application.IdCards;
using SchoolManager.Printing.IdCards;
using Xunit;

namespace SchoolManager.Printing.Tests;

/// <summary>TASK-068: student ID cards, 10 on an A4 page (REQ-57, UI-35, TEST-170).</summary>
public sealed class IdCardA4Tests
{
    // 10 dots to the millimetre, so that a card is 856 dots wide and 540 high.
    private const int Dpi = 254;

    private static readonly byte[] Picture = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/q842iQAAAABJRU5ErkJggg==");

    private static readonly SchoolSnapshot School = new(
        "Vidya Public School", "विद्या पब्लिक स्कूल", "12 Station Road, Jaipur", null, "0141-000000", null, null, null, "Principal");

    private static IdCardFace Face(int number, bool photo = true, string? name = null, string? hindi = "कृष्ण क्षेत्रपाल") => new(
        new IdCardStudent(number, name ?? $"Krishna Kshetrapal {number}", hindi, $"{1000 + number}", "Class 8 A", "Sunita Kshetrapal", "9876543210", photo),
        photo ? Picture : null);

    private static IdCardSheet Sheet(int cards, bool hindi = true, byte[]? logo = null) =>
        new(School, logo, "2026-27", hindi, [.. Enumerable.Range(1, cards).Select(number => Face(number))]);

    // TEST-170: 10 cards fill one page and 11 need two.
    [Theory]
    [InlineData(1, 1)]
    [InlineData(10, 1)]
    [InlineData(11, 2)]
    [InlineData(20, 2)]
    [InlineData(21, 3)]
    public void Ten_cards_fill_a_page(int cards, int pages)
    {
        Assert.Equal(pages, PdfText.Pages(new IdCardA4(Sheet(cards)).GeneratePdf()).Count);
        Assert.Equal(pages, IdCardRules.Pages(cards));
    }

    // TEST-170: the outlines are 85.6 x 54 mm, give or take 1 mm, and nothing is cut off at the edge of the page.
    [Fact]
    public void A_card_is_85_point_6_by_54_millimetres_and_the_page_has_room_for_all_ten()
    {
        var page = Pictures(new IdCardA4(Sheet(10, logo: Picture))).Single();

        // Only when a person asks for the picture, to be looked at (as with the certificates).
        if (Environment.GetEnvironmentVariable("SCHOOLMANAGER_SAVE_RECEIPTS") is { Length: > 0 } folder)
        {
            File.WriteAllBytes(
                Path.Combine(folder, "id-cards-a4.png"),
                new IdCardA4(Sheet(10, logo: Picture)).GenerateImages(new() { ImageFormat = ImageFormat.Png, RasterDpi = 100 }).Single());
        }

        // The outline of a card is a long dark line. Across, the lines of one card are 856 dots apart.
        var columns = Enumerable.Range(0, page.Width).Where(x => LongestRun(page, x, vertical: true) >= 500).ToList();
        var rows = Enumerable.Range(0, page.Height).Where(y => LongestRun(page, y, vertical: false) >= 800).ToList();

        Assert.Contains(columns, x => columns.Any(other => Math.Abs(other - x - 856) <= 10));
        Assert.Contains(rows, y => rows.Any(other => Math.Abs(other - y - 540) <= 10));

        // Two columns and five rows, all inside the paper with a margin to hold.
        Assert.InRange(columns.Min(), 100, 300);
        Assert.InRange(page.Width - columns.Max(), 100, 300);
        Assert.InRange(rows.Min(), 100, 200);
        Assert.InRange(page.Height - rows.Max(), 100, 200);
    }

    [Fact]
    public void The_card_says_who_the_student_is_and_a_student_with_no_photo_gets_an_empty_box()
    {
        var sheet = Sheet(0) with { Cards = [Face(7, photo: false)] };
        var text = PdfText.Read(new IdCardA4(sheet).GeneratePdf());

        foreach (var word in new[] { "Vidya Public School", "स्कूल", "Krishna Kshetrapal 7", "कृष्ण क्षेत्रपाल", "Class 8 A", "Adm. no. 1007", "Parent: Sunita Kshetrapal", "Phone: 9876543210", "Session 2026-27", "Photo" })
        {
            Assert.True(string.Concat(text.Where(c => !char.IsWhiteSpace(c))).Contains(string.Concat(word.Where(c => !char.IsWhiteSpace(c))), StringComparison.Ordinal), $"{word} in {text}");
        }

        Assert.DoesNotContain("PRACTICE", text, StringComparison.Ordinal);
        Assert.DoesNotContain("कृष्ण", PdfText.Read(new IdCardA4(sheet with { Hindi = false }).GeneratePdf()), StringComparison.Ordinal);
        Assert.Contains("PRACTICE", PdfText.Read(new IdCardA4(sheet, practice: true).GeneratePdf()), StringComparison.Ordinal);
    }

    // The longest names in two scripts, with no photo and with one, on a full page.
    [Fact]
    public void Long_names_in_two_scripts_stay_inside_their_cards()
    {
        var english = string.Concat(Enumerable.Repeat("Venkatanarasimharajuvaripeta ", 4)).Trim();
        var hindi = string.Concat(Enumerable.Repeat("श्रीमान चंद्रशेखर वेंकटरमन ", 6)).Trim();
        var sheet = Sheet(0) with
        {
            Cards = [.. Enumerable.Range(1, 10).Select(number => Face(number, photo: number % 2 == 0, name: english, hindi: hindi))],
        };

        Assert.Single(PdfText.Pages(new IdCardA4(sheet with { Logo = Picture }).GeneratePdf()));
    }

    // BUG-438 and BUG-440: a long school name with a Hindi name, and a long class, keep 10 cards on one page, with the number.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_long_school_name_with_a_hindi_name_and_a_long_class_stay_on_one_page(bool logo)
    {
        var school = School with
        {
            Name = "Shri Guru Nanak Dev Senior Secondary Public School and Junior College",
            NameHindi = "श्री गुरु नानक देव वरिष्ठ माध्यमिक पब्लिक स्कूल एवं जूनियर कॉलेज",
            Phone = "0141-000000, 0141-111111, 0141-222222, 0141-333333",
        };
        var student = new IdCardStudent(1, "Krishna Kshetrapal", "कृष्ण क्षेत्रपाल", "2026/12", "Class 12 Science with Computers A", "Sunita Kshetrapal", "9876543210", true);
        var sheet = new IdCardSheet(school, logo ? Picture : null, "2026-27", true, [.. Enumerable.Range(1, 10).Select(_ => new IdCardFace(student, Picture))]);
        var pdf = new IdCardA4(sheet).GeneratePdf();

        Assert.Single(PdfText.Pages(pdf));
        Assert.Contains("Adm.no.2026/12", string.Concat(PdfText.Read(pdf).Where(c => !char.IsWhiteSpace(c))), StringComparison.Ordinal);
    }

    private static int LongestRun(Png page, int at, bool vertical)
    {
        int best = 0, run = 0;

        for (var i = 0; i < (vertical ? page.Height : page.Width); i++)
        {
            var dark = (vertical ? page.Shade(at, i) : page.Shade(i, at)) < 128;
            run = dark ? run + 1 : 0;
            best = Math.Max(best, run);
        }

        return best;
    }

    private static Png[] Pictures(IDocument document) =>
        document.GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = Dpi })
            .Select(Png.Read)
            .ToArray();
}
