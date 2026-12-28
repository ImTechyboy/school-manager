using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.IdCards;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Printing.Common;
using SchoolManager.Printing.IdCards;
using Xunit;

namespace SchoolManager.Printing.Tests;

/// <summary>TASK-068 and TASK-088: upright student ID cards in three styles, 9 on an A4 page (REQ-57, UI-35, DEC-125, TEST-170).</summary>
public sealed class IdCardA4Tests
{
    // 10 dots to the millimetre, so that a card is 540 dots wide and 856 high.
    private const int Dpi = 254;

    private static readonly byte[] Picture = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/q842iQAAAABJRU5ErkJggg==");

    // A small portrait, 60 x 80 dots: a head and shoulders on a pale ground, for the pictures that are looked at.
    private static readonly byte[] Portrait = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAADwAAABQCAIAAADKqIEEAAABZ0lEQVR4nO3O2U0CYRiGUcqxEquzCIvwn43Zr5BFoInv2hKchPDlUeMCDMyEeZNTwJm9LMwFiCCGBFLIYA45FFBCBTU00MJMaaWVVnpK6VdzASKIIYEUMphDDgWUUEENDbSgtNJKKz18+n3x/Lv+0ktzASKIIYH06M/up/rSOiVUUEMDLfSQPmns7yHTZ4wPBkufPf7yvl36wjHfN0r3Mva30j+kexwfnJ5emQsQQQzJ6grplbkaGmhBaaWVVnpS6bW5ABHEkKyvkF6bq6GBFiaT7vddYqz0t3Rf72580/Tl78P41un0grePB0if9y4wPiu9MRcgghgSSI9OG2+sU0IFNTTQQj/pTvaP+qE7rrSbQw5KK630XaXfzAWIIIYEUshgDjkUUEIFNTTQgtJDpR8en8ZJaaXvO701F7YjTm/NKa200kpPKr0zF3YjTu/MKa200kpPKr03F/YjTu/NKa200kpPKP0BTKLiB0c8vNQAAAAASUVORK5CYII=");

    private static readonly SchoolSnapshot School = new(
        "Vidya Public School", "विद्या पब्लिक स्कूल", "12 Station Road, Jaipur", null, "0141-000000", null, null, null, "Principal");

    private static IdCardFace Face(
        int number, bool photo = true, string? name = null, string? hindi = "कृष्ण क्षेत्रपाल", string? house = null, HouseColour? colour = null,
        string? address = "12 Main Road, Jaipur", string? parent = "Sunita Kshetrapal", string className = "Class 8 A") => new(
        new IdCardStudent(
            number, name ?? $"Krishna Kshetrapal {number}", hindi, $"{1000 + number}", className, parent, "9876543210", photo, house, colour, address),
        photo ? Portrait : null);

    private static IdCardSheet Sheet(int cards, bool hindi = true, byte[]? logo = null, IdCardLook? look = null) =>
        new(School, logo, "2026-27", hindi, [.. Enumerable.Range(1, cards).Select(number => Face(number))], look);

    // The hyphen of Inter is not read back from the PDF as a plain one, so only letters, digits and a few marks are compared (the hyphen is on the card: look at the pictures).
    private static string Words(byte[] pdf) => Squash(PdfText.Read(pdf));

    private static string Squash(string text) => string.Concat(text.Where(c =>
        char.IsLetterOrDigit(c) || c is '.' or ',' or '/'
        || char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.SpacingCombiningMark));

    // TEST-170: 9 cards fill one page and 10 need two.
    [Theory]
    [InlineData(1, 1)]
    [InlineData(9, 1)]
    [InlineData(10, 2)]
    [InlineData(18, 2)]
    [InlineData(19, 3)]
    public void Nine_cards_fill_a_page(int cards, int pages)
    {
        Assert.Equal(pages, PdfText.Pages(new IdCardA4(Sheet(cards)).GeneratePdf()).Count);
        Assert.Equal(pages, IdCardRules.Pages(cards));
    }

    // TEST-170: three columns and three rows of cards, 58 x 89.6 mm each with the bleed, inside the paper, in each of the styles.
    [Theory]
    [InlineData(IdCardStyle.Band)]
    [InlineData(IdCardStyle.Round)]
    [InlineData(IdCardStyle.Stripe)]
    public void A_page_holds_three_by_three_cards_of_58_by_89_point_6_millimetres_with_their_bleed(IdCardStyle style)
    {
        var sheet = Sheet(9, logo: Picture, look: new IdCardLook(style));
        var page = Pictures(new IdCardA4(sheet)).Single();

        // Only when a person asks for the picture, to be looked at (as with the certificates).
        if (Environment.GetEnvironmentVariable("SCHOOLMANAGER_SAVE_RECEIPTS") is { Length: > 0 } folder)
        {
            File.WriteAllBytes(
                Path.Combine(folder, $"id-cards-a4-{style}.png"),
                new IdCardA4(sheet).GenerateImages(new() { ImageFormat = ImageFormat.Png, RasterDpi = 100 }).Single());
        }

        // The top left cell starts 18 mm in and 14.1 mm down. The strip at the bottom of every card is coloured (dark) at its foot,
        // and the paper outside the nine cells is white.
        Assert.True(page.Shade(10, 10) > 250, "the corner of the paper is white");

        for (var row = 0; row < 3; row++)
        {
            for (var column = 0; column < 3; column++)
            {
                var x = 180 + (column * 580) + 290;
                var y = 141 + (row * 896) + 880;

                Assert.True(page.Shade(x, y) < 140, $"the foot of card {row},{column} is coloured: {page.Shade(x, y)}");
            }
        }

        // Nothing is outside the paper margins: the last card ends 18 mm from the right edge.
        Assert.True(page.Shade(page.Width - 100, page.Height / 2) > 250);
    }

    // TEST-170: the style, the colour and the house colour change the print. Black on white still reads: the words are always there.
    [Fact]
    public void Style_colour_and_house_change_the_card_and_the_house_is_in_words()
    {
        var cards = new[]
        {
            new IdCardLook(IdCardStyle.Band, 1), new IdCardLook(IdCardStyle.Round, 1), new IdCardLook(IdCardStyle.Stripe, 1),
            new IdCardLook(IdCardStyle.Band, 4), new IdCardLook(IdCardStyle.Band, 1, true),
        };
        var student = Face(1, house: "Ashoka", colour: HouseColour.Red);
        var pictures = cards
            .Select(look => new IdCardPreviewPage(Sheet(0, look: look) with { Cards = [student] }).GenerateImages(new() { ImageFormat = ImageFormat.Png, RasterDpi = 50 }).Single())
            .Select(Convert.ToBase64String)
            .ToList();

        Assert.Equal(cards.Length, pictures.Distinct().Count());

        foreach (var style in Enum.GetValues<IdCardStyle>())
        {
            var on = Sheet(0, look: new IdCardLook(style, 2, true)) with { Cards = [student] };
            var off = Sheet(0, look: new IdCardLook(style, 2, false)) with { Cards = [student] };

            Assert.Contains("ASHOKAHOUSE", Words(new IdCardA4(on).GeneratePdf()), StringComparison.Ordinal);
            Assert.DoesNotContain("ASHOKA", Words(new IdCardA4(off).GeneratePdf()), StringComparison.Ordinal);
        }

        // A student with no house, with houses on, takes the school colour and prints no house.
        var none = Sheet(0, look: new IdCardLook(IdCardStyle.Band, 1, true)) with { Cards = [Face(2)] };

        Assert.DoesNotContain("HOUSE", Words(new IdCardA4(none).GeneratePdf()), StringComparison.Ordinal);
    }

    // TEST-170: each of the six house colours and the ten school colours prints, yellow and orange with dark text.
    [Fact]
    public void Every_house_colour_and_school_colour_prints_on_every_style()
    {
        foreach (var style in Enum.GetValues<IdCardStyle>())
        {
            foreach (var house in Enum.GetValues<HouseColour>())
            {
                var sheet = Sheet(0, look: new IdCardLook(style, 1, true)) with { Cards = [Face(1, house: house.ToString(), colour: house)] };

                Assert.Single(PdfText.Pages(new IdCardA4(sheet).GeneratePdf()));
                Assert.Contains(Squash($"{house}House").ToUpperInvariant(), Words(new IdCardA4(sheet).GeneratePdf()).ToUpperInvariant(), StringComparison.Ordinal);
            }

            for (var colour = 1; colour <= 10; colour++)
            {
                Assert.Single(PdfText.Pages(new IdCardA4(Sheet(9, look: new IdCardLook(style, colour))).GeneratePdf()));
            }
        }

        Assert.True(PrintTheme.IdCards.House[(int)HouseColour.Yellow].DarkText);
        Assert.True(PrintTheme.IdCards.House[(int)HouseColour.Orange].DarkText);
        Assert.False(PrintTheme.IdCards.House[(int)HouseColour.Red].DarkText);
    }

    [Theory]
    [InlineData(IdCardStyle.Band)]
    [InlineData(IdCardStyle.Round)]
    [InlineData(IdCardStyle.Stripe)]
    public void The_card_says_who_the_student_is_and_a_student_with_no_photo_gets_an_empty_box(IdCardStyle style)
    {
        var sheet = Sheet(0, look: new IdCardLook(style)) with { Cards = [Face(7, photo: false)] };
        var text = Words(new IdCardA4(sheet).GeneratePdf());

        foreach (var word in new[]
        {
            "Vidya Public School", "Krishna Kshetrapal 7", "कृष्ण क्षेत्रपाल", "Class 8 A", "1007", "Sunita Kshetrapal", "9876543210",
            "12 Main Road, Jaipur", "2026-27", "Photo",
        })
        {
            Assert.True(text.Contains(Squash(word), StringComparison.Ordinal), $"{word} in {text}");
        }

        // The school's own address is not on the card (DEC-125).
        Assert.DoesNotContain("StationRoad", text, StringComparison.Ordinal);
        Assert.DoesNotContain("PRACTICE", text, StringComparison.Ordinal);
        Assert.DoesNotContain("कृष्ण", Words(new IdCardA4(sheet with { Hindi = false }).GeneratePdf()), StringComparison.Ordinal);
        Assert.Contains("PRACTICE", Words(new IdCardA4(sheet, practice: true).GeneratePdf()), StringComparison.Ordinal);
    }

    // TEST-170: with all normal, the photo is 25 mm (style 1), a round 21.6 mm (style 2) and 26.5 mm (style 3) or about that;
    // a long name, class or parent takes it down, never below 20.5 mm (19 mm round).
    [Fact]
    public void A_long_name_class_or_parent_makes_the_photo_smaller_but_not_too_small()
    {
        var normal = Face(1, name: "Aarav Sharma", className: "Class 8 B", address: "12 Main Road").Student;
        var longest = Face(
            1, name: "Priyadarshini Venkataraman-Subramaniam", className: "Class 10 Science A", parent: "Rameshwar Prasad Venkataraman Subramaniam").Student;

        foreach (var (style, full, least) in new[] { (IdCardStyle.Band, 25f, 20.5f), (IdCardStyle.Round, 21.6f, 19f), (IdCardStyle.Stripe, 26.5f, 20.5f) })
        {
            var design = new IdCardDesign(Sheet(0, look: new IdCardLook(style)), practice: false);

            Assert.InRange(design.PhotoHeight(normal), full - 3f, full);
            Assert.InRange(design.PhotoHeight(longest), least, design.PhotoHeight(normal));
        }
    }

    // The longest names in two scripts, with no photo and with one, on a full page, in each style.
    [Theory]
    [InlineData(IdCardStyle.Band)]
    [InlineData(IdCardStyle.Round)]
    [InlineData(IdCardStyle.Stripe)]
    public void Long_names_in_two_scripts_stay_inside_their_cards(IdCardStyle style)
    {
        var english = string.Concat(Enumerable.Repeat("Venkatanarasimharajuvaripeta ", 4)).Trim();
        var hindi = string.Concat(Enumerable.Repeat("श्रीमान चंद्रशेखर वेंकटरमन ", 6)).Trim();
        var sheet = Sheet(0, look: new IdCardLook(style)) with
        {
            Cards = [.. Enumerable.Range(1, 9).Select(number => Face(number, photo: number % 2 == 0, name: english, hindi: hindi))],
        };

        Assert.Single(PdfText.Pages(new IdCardA4(sheet with { Logo = Picture }).GeneratePdf()));
    }

    // BUG-438 and BUG-440: a long school name with a Hindi name, and a long class, keep 9 cards on one page, with the number.
    [Theory]
    [InlineData(false, IdCardStyle.Band)]
    [InlineData(true, IdCardStyle.Stripe)]
    [InlineData(true, IdCardStyle.Round)]
    public void A_long_school_name_with_a_hindi_name_and_a_long_class_stay_on_one_page(bool logo, IdCardStyle style)
    {
        var school = School with
        {
            Name = "Shri Guru Nanak Dev Senior Secondary Public School and Junior College",
            NameHindi = "श्री गुरु नानक देव वरिष्ठ माध्यमिक पब्लिक स्कूल एवं जूनियर कॉलेज",
            Phone = "0141-000000, 0141-111111, 0141-222222, 0141-333333",
        };
        var student = new IdCardStudent(1, "Krishna Kshetrapal", "कृष्ण क्षेत्रपाल", "2026/12", "Class 12 Science with Computers A", "Sunita Kshetrapal", "9876543210", true);
        var sheet = new IdCardSheet(
            school, logo ? Picture : null, "2026-27", true, [.. Enumerable.Range(1, 9).Select(_ => new IdCardFace(student, Picture))], new IdCardLook(style));
        var pdf = new IdCardA4(sheet).GeneratePdf();

        Assert.Single(PdfText.Pages(pdf));
        Assert.Contains("2026/12", Words(pdf), StringComparison.Ordinal);
    }

    // DEC-125: the preview is the same drawing as the print, a picture of one card with its bleed.
    // TEST-170 (BUG-562, BUG-564): a long text is never cut without a word of it left on the card, or it is named by the check.
    [Theory]
    [InlineData(IdCardStyle.Band)]
    [InlineData(IdCardStyle.Round)]
    [InlineData(IdCardStyle.Stripe)]
    public void A_long_house_name_a_long_name_and_a_long_admission_number_are_whole_on_the_card_or_the_student_is_named(IdCardStyle style)
    {
        var look = new IdCardLook(style, 1, true);

        // BUG-582: M and W are the widest capitals, wider than the other capitals.
        Assert.True(IdCardMeasure.WidthMm("MWMW", 8) > IdCardMeasure.WidthMm("ABAB", 8));
        Assert.True(IdCardMeasure.WidthMm("mwmw", 8, bold: true) > IdCardMeasure.WidthMm("abab", 8, bold: true));
        var long59 = "Venkatanarasimharajuvaripeta Subrahmanyam Chandrasekhara Rao";
        var normal = Face(1, house: "Subhash Chandra Bose", colour: HouseColour.Red, name: long59);
        var fitting = new IdCardFace(normal.Student with { AdmissionNo = "ADM/2026/0123" }, Portrait);
        var sheet = new IdCardSheet(School, null, "2026-27", true, [fitting], look);

        if (Environment.GetEnvironmentVariable("SCHOOLMANAGER_SAVE_RECEIPTS") is { Length: > 0 } folder)
        {
            File.WriteAllBytes(
                Path.Combine(folder, $"id-cards-long-{style}.png"),
                new IdCardA4(sheet, true).GenerateImages(new() { ImageFormat = ImageFormat.Png, RasterDpi = 200 }).Single());
        }

        foreach (var practice in new[] { false, true })
        {
            var text = Words(new IdCardA4(sheet, practice).GeneratePdf());

            Assert.Contains("SUBHASHCHANDRABOSEHOUSE", text.ToUpperInvariant(), StringComparison.Ordinal);
            Assert.Contains("ADM/2026/0123", text, StringComparison.Ordinal);

            foreach (var word in long59.Split(' '))
            {
                Assert.Contains(word, text, StringComparison.Ordinal);
            }

            if (practice)
            {
                Assert.Contains("PRACTICE", text.ToUpperInvariant(), StringComparison.Ordinal);
            }
        }

        // The students who have a line that cannot fit even at 6 pt are named for the check before printing.
        var printer = new IdCardPrinter(new NoPrinter());
        var wide = fitting.Student with { Id = 2, Address = new string('W', 28), AdmissionNo = new string('M', 30) };

        Assert.DoesNotContain(1L, printer.DoNotFit([fitting.Student], look, false));
        Assert.Contains(2L, printer.DoNotFit([wide], look, false));
    }

    // TEST-170 (BUG-566): a school name takes the fewest lines, two on the first two styles and three on the third at most.
    [Theory]
    [InlineData(IdCardStyle.Band)]
    [InlineData(IdCardStyle.Round)]
    [InlineData(IdCardStyle.Stripe)]
    public void A_long_school_name_keeps_to_its_lines(IdCardStyle style)
    {
        var school = School with { Name = "Harbourview Heights Senior Secondary School" };
        var sheet = new IdCardSheet(school, null, "2026-27", false, [Face(1)], new IdCardLook(style));
        var text = Words(new IdCardA4(sheet).GeneratePdf());

        Assert.Contains("HarbourviewHeightsSeniorSecondarySchool", text, StringComparison.Ordinal);

        // BUG-578: a name of 68 letters loses no word, with a logo beside it (three lines at 6 pt are the last step).
        var longest = School with { Name = "Shri Guru Nanak Dev Senior Secondary Public School and Junior College" };
        var withLogo = new IdCardSheet(longest, Picture, "2026-27", false, [Face(1)], new IdCardLook(style));
        var all = Words(new IdCardA4(withLogo).GeneratePdf());

        if (Environment.GetEnvironmentVariable("SCHOOLMANAGER_SAVE_RECEIPTS") is { Length: > 0 } folder)
        {
            File.WriteAllBytes(
                Path.Combine(folder, $"id-cards-school-{style}.png"),
                new IdCardA4(withLogo).GenerateImages(new() { ImageFormat = ImageFormat.Png, RasterDpi = 200 }).Single());
        }

        foreach (var word in longest.Name.Split(' '))
        {
            Assert.Contains(word, all, StringComparison.Ordinal);
        }
    }

    // TEST-170 (BUG-562, BUG-564): PRACTICE stays on a practice card with the longest house name, and a long Hindi name is named by the check.
    [Theory]
    [InlineData(IdCardStyle.Band)]
    [InlineData(IdCardStyle.Round)]
    [InlineData(IdCardStyle.Stripe)]
    public void Practice_stays_with_the_longest_house_and_a_long_hindi_name_is_named(IdCardStyle style)
    {
        var look = new IdCardLook(style, 1, true);
        var face = Face(1, house: "Netaji Subhash Chandra Bose II", colour: HouseColour.Blue);
        var sheet = new IdCardSheet(School, null, "2026-27", true, [face], look);
        var text = Words(new IdCardA4(sheet, practice: true).GeneratePdf()).ToUpperInvariant();

        Assert.Contains("PRACTICE", text, StringComparison.Ordinal);
        Assert.Contains("NETAJISUBHASHCHANDRABOSEIIHOUSE", text, StringComparison.Ordinal);

        var printer = new IdCardPrinter(new NoPrinter());
        var hindi = face.Student with { Id = 7, NameHindi = string.Concat(Enumerable.Repeat("कृष्णक्षेत्रपाल", 9)) };

        Assert.DoesNotContain(1L, printer.DoNotFit([face.Student], look, false));
        Assert.Contains(7L, printer.DoNotFit([hindi], look, true));
        Assert.DoesNotContain(7L, printer.DoNotFit([hindi], look, false));
    }

    // BUG-547 (TEST-170): a name that needs two lines, with Hindi on, shrinks until the address ends above the strip, in all three styles.
    [Theory]
    [InlineData(IdCardStyle.Band, "Krishna Kshetrapal Singh")]
    [InlineData(IdCardStyle.Band, "Mohammed Abdul Rahman Khan")]
    [InlineData(IdCardStyle.Round, "Krishna Kshetrapal Singh")]
    [InlineData(IdCardStyle.Round, "Mohammed Abdul Rahman Khan")]
    [InlineData(IdCardStyle.Stripe, "Krishna Kshetrapal Singh")]
    [InlineData(IdCardStyle.Stripe, "Mohammed Abdul Rahman Khan")]
    public void A_two_line_name_with_hindi_leaves_the_address_above_the_strip(IdCardStyle style, string name)
    {
        var look = new IdCardLook(style, 1, true);
        var student = Face(1, name: name, house: "Subhash Chandra Bose", colour: HouseColour.Red).Student;

        // The check "Does not fit" is true only when a line would be lost or would run into the strip.
        Assert.DoesNotContain(1L, new IdCardPrinter(new NoPrinter()).DoNotFit([student], look, true));
    }

    private sealed class NoPrinter : IPrinterService
    {
        public IReadOnlyList<string> Printers() => [];

        public PrintResult Print(IDocument document, string printer) => new(false, "No printer.", []);

        public PrintResult PrintStrip(BlackWhite picture, string printer) => new(false, "No printer.", []);
    }

    [Fact]
    public void The_preview_draws_the_first_card_of_the_sheet()
    {
        var sheet = Sheet(3, logo: Picture, look: new IdCardLook(IdCardStyle.Round, 3));
        var picture = new IdCardPrinter(null!).Picture(sheet, 100);
        var png = Png.Read(picture);

        // 58 x 89.6 mm at 100 dots to the inch.
        Assert.InRange(png.Width, 220, 235);
        Assert.InRange(png.Height, 345, 360);
    }

    // TEST-170 (TASK-089): the files for an outside printer. Page type 1, A4 sheets of 9 with cut marks in the margin and no line round the cards.
    [Fact]
    public void A_class_of_eleven_is_saved_as_two_A4_sheets_with_cut_marks_outside_the_cards()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;

        try
        {
            var path = Path.Combine(folder, "Class 8 A - ID cards.pdf");
            var sheet = Sheet(11, logo: Picture, look: new IdCardLook(IdCardStyle.Band));

            Assert.True(new IdCardPdfWriter().Save(sheet, IdCardPageType.Sheet, path).IsSuccess);

            var pdf = File.ReadAllBytes(path);
            Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
            Assert.Equal(2, PdfText.Pages(pdf).Count);
            Assert.Equal((595, 842), PageSize(pdf));
            Assert.Contains("1001", Words(pdf), StringComparison.Ordinal);

            var page = Pictures(new IdCardPrinterSheets(sheet, false)).First();

            // Ten dots to the millimetre. The left cut of the first card is 20 mm in, and its mark is 4 mm long, 3 mm above the cut (above the colour that runs past it).
            Assert.True(Enumerable.Range(198, 5).Min(x => page.Shade(x, 111)) < 170, "the mark above the first card is drawn");

            // The colour runs 2 mm past the cut at the foot of the first card, and nothing is drawn round the card itself.
            Assert.True(page.Shade(180 + 290, 141 + 886) < 140, "the colour runs past the cut");
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    // TEST-170 (TASK-089): every mark is outside the 3 x 3 cells (so outside the bleed too), 4 mm long, and each cut has one at both ends.
    [Theory]
    [InlineData(9, 24)]
    [InlineData(4, 20)]
    [InlineData(1, 8)]
    public void The_cut_marks_are_four_millimetres_long_and_never_touch_a_card(int cards, int marks)
    {
        var svg = IdCardPrinterSheets.Marks(cards);
        var lines = System.Text.RegularExpressions.Regex.Matches(svg, "<line x1=\"([-\\d.]+)\" y1=\"([-\\d.]+)\" x2=\"([-\\d.]+)\" y2=\"([-\\d.]+)\"")
            .Select(one => one.Groups.Cast<System.Text.RegularExpressions.Group>().Skip(1).Select(group => float.Parse(group.Value, System.Globalization.CultureInfo.InvariantCulture)).ToArray())
            .ToList();
        var rows = (cards + 2) / 3;
        var columns = Math.Min(cards, 3);
        var (left, top) = (IdCardPrinterSheets.Left, IdCardPrinterSheets.Top);
        var (right, bottom) = (left + columns * IdCardDesign.CellWidth, top + rows * IdCardDesign.CellHeight);

        Assert.Equal(marks, lines.Count);
        Assert.All(lines, line =>
        {
            Assert.Equal(4f, Math.Abs(line[2] - line[0]) + Math.Abs(line[3] - line[1]), 0.01);

            foreach (var (x, y) in new[] { (line[0], line[1]), (line[2], line[3]) })
            {
                Assert.False(x > left - 0.01 && x < right + 0.01 && y > top - 0.01 && y < bottom + 0.01, $"the mark at {x}, {y} is on a card");
            }
        });
    }

    // TEST-170 (TASK-089): page type 2, one card on each page at the card size with 2 mm of bleed (58 x 89.6 mm), nothing drawn round the card.
    [Fact]
    public void A_class_of_eleven_is_saved_as_eleven_pages_of_one_card_with_bleed()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;

        try
        {
            var path = Path.Combine(folder, "Class 8 A - ID cards (single cards).pdf");
            var sheet = Sheet(11, logo: Picture, look: new IdCardLook(IdCardStyle.Stripe, 2));

            Assert.True(new IdCardPdfWriter().Save(sheet, IdCardPageType.Card, path).IsSuccess);

            var pdf = File.ReadAllBytes(path);
            Assert.Equal(11, PdfText.Pages(pdf).Count);
            Assert.Equal((164, 254), PageSize(pdf));

            var page = Pictures(new IdCardBleedPages(sheet, false)).First();

            // Ten dots to the millimetre: 580 x 896. The stripe down the left runs to the edge of the page, past the cut.
            Assert.Equal((580, 896), (page.Width, page.Height));
            Assert.True(page.Shade(5, 400) < 140, "the colour runs to the edge of the page");
            Assert.Contains("1001", Words(pdf), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    // TEST-170 (TASK-089): a folder that cannot be written to says so, and a class with no card still makes a file that opens.
    [Fact]
    public void A_folder_that_cannot_be_written_to_is_refused_and_an_empty_class_still_makes_a_file()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;

        try
        {
            var refused = new IdCardPdfWriter().Save(Sheet(3), IdCardPageType.Sheet, Path.Combine(folder, "nothing here", "Class 1 - ID cards.pdf"));

            Assert.False(refused.IsSuccess);
            Assert.Equal("This folder was not found. Choose a folder that exists.", refused.Error!.Message);

            // A path that is a folder cannot be written to, and the message says so (BUG-549).
            var asked = new IdCardPdfWriter().Save(Sheet(3), IdCardPageType.Sheet, folder);
            Assert.Equal("This folder cannot be written to. Choose another folder.", asked.Error!.Message);
            Assert.False(new IdCardPdfWriter().Exists(Path.Combine(folder, "nothing.pdf")));

            foreach (var type in new[] { IdCardPageType.Sheet, IdCardPageType.Card })
            {
                var path = Path.Combine(folder, $"{type}.pdf");

                Assert.True(new IdCardPdfWriter().Save(Sheet(0), type, path).IsSuccess);
                Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(path), 0, 4));
            }
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    // The size of the first page in points, rounded: A4 is 595 x 842 and 58 x 89.6 mm is 164 x 254.
    private static (int Width, int Height) PageSize(byte[] pdf)
    {
        var box = System.Text.RegularExpressions.Regex.Match(
            System.Text.Encoding.Latin1.GetString(pdf), @"/MediaBox\s*\[\s*0\s+0\s+([\d.]+)\s+([\d.]+)\s*\]");

        Assert.True(box.Success, "the page has a size");

        return (
            (int)Math.Round(double.Parse(box.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)),
            (int)Math.Round(double.Parse(box.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture)));
    }

    private static Png[] Pictures(IDocument document) =>
        document.GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = Dpi })
            .Select(Png.Read)
            .ToArray();
}
