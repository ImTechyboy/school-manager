using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using SchoolManager.Application.Common;
using SchoolManager.Application.Exams;
using SchoolManager.Application.Fees;
using SchoolManager.Application.IdCards;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Printing.IdCards;
using SchoolManager.Printing.ReportCards;
using Xunit;

namespace SchoolManager.Printing.Tests;

/// <summary>
/// A student's photo fills its frame on the ID cards and the report card, cut from the centre and never stretched (TEST-170, TEST-163).
/// The pictures are made up here: a grid of nine plain colours, so that the colour at a place tells which part of the picture is there.
/// </summary>
public sealed class PhotoFitTests
{
    private const int Dpi = 254;

    private static readonly SchoolSnapshot School = new(
        "Vidya Public School", "विद्या पब्लिक स्कूल", "12 Station Road, Jaipur", null, "0141-000000", null, null, null, "Principal");

    public static TheoryData<IdCardStyle, string> Cases()
    {
        var data = new TheoryData<IdCardStyle, string>();

        foreach (var style in Enum.GetValues<IdCardStyle>())
        {
            foreach (var shape in new[] { "wide", "square", "tall" })
            {
                data.Add(style, shape);
            }
        }

        return data;
    }

    private static byte[] Picture(string shape, bool clearLeft = false) => shape switch
    {
        "wide" => TestPicture.Grid(160, 90, clearLeft),
        "tall" => TestPicture.Grid(90, 160, clearLeft),
        _ => TestPicture.Grid(60, 60, clearLeft),
    };

    private static Png CardPage(IdCardStyle style, byte[] photo, byte[]? logo = null)
    {
        var student = new IdCardStudent(1, "Krishna Kshetrapal", null, "1001", "Class 8 A", "Sunita Kshetrapal", "9876543210", true, null, null, "12 Main Road, Jaipur");
        var sheet = new IdCardSheet(School, logo, "2026-27", false, [new IdCardFace(student, photo)], new IdCardLook(style, 1));

        return Png.Read(new IdCardA4(sheet).GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = Dpi }).Single());
    }

    // The photo fills the frame (3:4 on style 1 and 3, round on style 2), and what is seen is the middle of the picture, whatever its shape.
    [Theory]
    [MemberData(nameof(Cases))]
    public void A_photo_of_any_shape_fills_the_frame_from_its_centre(IdCardStyle style, string shape)
    {
        var page = CardPage(style, Picture(shape));
        var (left, top, right, bottom, dots) = TestPicture.Find(page);
        double width = right - left + 1, height = bottom - top + 1;

        if (style == IdCardStyle.Round)
        {
            Assert.True(width / height is > 0.97 and < 1.03, $"round: {width} x {height}");
            Assert.True(dots / (width * height) > 0.70, $"a full circle is 0.785 of its box: {dots / (width * height):0.00}");
        }
        else
        {
            Assert.True(width / height is > 0.72 and < 0.78, $"3:4: {width} x {height}");
            Assert.True(White(page, left, top, right, bottom) < 0.01, $"no white in the frame: {White(page, left, top, right, bottom):0.000} of it is white");
        }

        int middle = (left + right) / 2, centre = (top + bottom) / 2;

        Assert.Equal(4, TestPicture.CellAt(page, middle, centre));
        Assert.Equal(1, TestPicture.CellAt(page, middle, top + 6));
        Assert.Equal(7, TestPicture.CellAt(page, middle, bottom - 6));

        // A wide picture has lost its sides, so only the square and the tall one show the left and right thirds in full.
        if (shape != "wide")
        {
            Assert.Equal(3, TestPicture.CellAt(page, left + 6, centre));
            Assert.Equal(5, TestPicture.CellAt(page, right - 6, centre));
        }
    }

    // The share of the dots in the box that are white paper.
    private static double White(Png page, int left, int top, int right, int bottom)
    {
        var white = 0;

        for (var y = top; y <= bottom; y++)
        {
            for (var x = left; x <= right; x++)
            {
                var at = ((y * page.Width) + x) * page.Channels;
                white += page.Dots[at] > 245 && page.Dots[at + 1] > 245 && page.Dots[at + 2] > 245 ? 1 : 0;
            }
        }

        return white / (double)((right - left + 1) * (bottom - top + 1));
    }

    // A picture with nothing in part of it (a cut-out on no background) shows the colour of the card there, not bare paper.
    [Theory]
    [InlineData(IdCardStyle.Band)]
    [InlineData(IdCardStyle.Round)]
    [InlineData(IdCardStyle.Stripe)]
    public void A_clear_part_of_a_photo_shows_the_card_colour_and_not_white(IdCardStyle style)
    {
        var (left, top, right, bottom, _) = TestPicture.Find(CardPage(style, Picture("square")));
        var page = CardPage(style, Picture("square", clearLeft: true));
        int middle = (left + right) / 2, centre = (top + bottom) / 2;

        Assert.Equal(4, TestPicture.CellAt(page, middle, centre));

        var at = ((centre * page.Width) + left + 14) * page.Channels;

        Assert.Equal(-1, TestPicture.CellAt(page, left + 14, centre));
        Assert.True(page.Dots[at] < 245 || page.Dots[at + 1] < 245 || page.Dots[at + 2] < 245, "not the white of the paper");
    }

    // The report card's frame is 24 x 30 mm.
    [Theory]
    [InlineData("wide")]
    [InlineData("square")]
    [InlineData("tall")]
    public void The_report_card_photo_fills_its_frame_from_its_centre(string shape)
    {
        var card = new ReportCardData(
            School, null, "2026-27", "Class 8 A", ResultStyle.Both, false, "Final", ["Final"], "Asha Verma", null, "1001", 1, "Rakesh Verma", "Sunita Verma", Picture(shape),
            [new CardSubject("English", [new CardCell("72 / 100", "B1")], "72.00%", "B1")], "72.00%", "B1", "Pass", "Promoted to the next class", [], null, "91%");
        var page = Png.Read(new ReportCard([card]).GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = Dpi }).First());
        var (left, top, right, bottom, _) = TestPicture.Find(page);
        double width = right - left + 1, height = bottom - top + 1;

        Assert.True(width / height is > 0.78 and < 0.81, $"24:30: {width} x {height}");
        Assert.True(White(page, left, top, right, bottom) < 0.01, $"no white in the frame: {White(page, left, top, right, bottom):0.000} of it is white");

        int middle = (left + right) / 2, centre = (top + bottom) / 2;

        Assert.Equal(4, TestPicture.CellAt(page, middle, centre));
        Assert.Equal(1, TestPicture.CellAt(page, middle, top + 6));
        Assert.Equal(7, TestPicture.CellAt(page, middle, bottom - 6));
    }

    // The thin line to cut along is drawn on the edge of the card, over the white and over the colour that runs past it.
    [Fact]
    public void The_cut_line_shows_on_the_white_and_on_the_colour()
    {
        var page = CardPage(IdCardStyle.Band, Picture("tall"));

        // The card starts 18 + 2 mm in and 14.1 + 2 mm down (10 dots to the millimetre). In the header the colour is dark on both sides of the line.
        var header = 141 + 20 + 100;
        var dark = Enumerable.Range(188, 8).Min(x => page.Shade(x, header));
        var lightest = Enumerable.Range(194, 12).Max(x => page.Shade(x, header));

        Assert.True(dark < 60, $"the colour: {dark}");
        Assert.True(lightest > dark + 60, $"the line on the colour: {lightest}");

        var body = 141 + 20 + 428;

        Assert.True(Enumerable.Range(194, 12).Min(x => page.Shade(x, body)) < 235, "the line on the white");
    }

    // With no logo the school's name is in the middle of the band, as the cards are.
    [Theory]
    [InlineData(IdCardStyle.Band)]
    [InlineData(IdCardStyle.Round)]
    public void With_no_logo_the_school_name_is_centred_in_the_header(IdCardStyle style)
    {
        var page = CardPage(style, Picture("square"));
        int left = int.MaxValue, right = -1;

        for (var y = 141 + 30; y < 141 + 245; y++)
        {
            for (var x = 200; x < 740; x++)
            {
                var at = ((y * page.Width) + x) * page.Channels;

                if (page.Dots[at] > 200 && page.Dots[at + 1] > 200 && page.Dots[at + 2] > 200)
                {
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                }
            }
        }

        Assert.True(right > left, "the name is in the header");
        Assert.True((left + right) / 2 is > 450 and < 490, $"the name runs from {left} to {right}, and the card's middle is 470");
    }

    // A photo as the app keeps it: a JPEG of 400 x 500 dots (made up: a head and shoulders drawn on noise). Each copy has a note of its own in
    // the file, so that the PDF cannot keep one copy only and the test shows what a class of different photos costs.
    private static byte[] Jpeg(int number)
    {
        var photo = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Pictures", "made-up-photo.jpg"));
        var note = System.Text.Encoding.ASCII.GetBytes($"made up {number}");
        var comment = new byte[] { 0xFF, 0xFE, 0, (byte)(note.Length + 2) };

        return [.. photo[..2], .. comment, .. note, .. photo[2..]];
    }

    // A class of 45 photos in a file for an outside printer stays small: the photo is kept in its packed form, not as a picture of each dot.
    [Theory]
    [InlineData(IdCardStyle.Band)]
    [InlineData(IdCardStyle.Round)]
    [InlineData(IdCardStyle.Stripe)]
    public void A_file_of_45_photos_stays_small(IdCardStyle style)
    {
        var students = Enumerable.Range(1, 45)
            .Select(number => new IdCardFace(
                new IdCardStudent(number, $"Krishna Kshetrapal {number}", null, $"{1000 + number}", "Class 8 A", "Sunita Kshetrapal", "9876543210", true, null, null, "12 Main Road, Jaipur"),
                Jpeg(number)))
            .ToList();
        var sheet = new IdCardSheet(School, null, "2026-27", false, students, new IdCardLook(style, 1));
        var sheets = new IdCardPrinterSheets(sheet, false).GeneratePdf();
        var cards = new IdCardBleedPages(sheet, false).GeneratePdf();

        var limit = (45 * Jpeg(1).Length) + 500_000;

        Assert.True(sheets.Length < limit, $"A4 sheets: {sheets.Length:N0} bytes, the most is {limit:N0}");
        Assert.True(cards.Length < limit, $"single cards: {cards.Length:N0} bytes, the most is {limit:N0}");
    }

    // A photo that cannot be read (a damaged file) leaves an empty frame, and the other cards still print.
    [Theory]
    [InlineData(IdCardStyle.Band)]
    [InlineData(IdCardStyle.Round)]
    [InlineData(IdCardStyle.Stripe)]
    public void A_damaged_photo_leaves_an_empty_frame_and_the_other_cards_print(IdCardStyle style)
    {
        var good = Jpeg(1);
        var damaged = new List<byte[]>
        {
            good[..3].Concat(new byte[200]).ToArray(),
            good[..3000],
            new byte[] { 0x89, 0x50, 0x4E, 0x47 }.Concat(new byte[100]).ToArray(),
            TestPicture.Grid(60, 60)[..60],
        };
        var faces = new[] { good }.Concat(damaged)
            .Select((photo, index) => new IdCardFace(
                new IdCardStudent(index + 1, $"Krishna Kshetrapal {index + 1}", null, $"{1000 + index}", "Class 8 A", "Sunita Kshetrapal", "9876543210", true, null, null, "12 Main Road, Jaipur"),
                photo))
            .ToList();
        var sheet = new IdCardSheet(School, null, "2026-27", false, faces, new IdCardLook(style, 1));

        foreach (var pdf in new[] { new IdCardA4(sheet).GeneratePdf(), new IdCardPrinterSheets(sheet, false).GeneratePdf(), new IdCardBleedPages(sheet, false).GeneratePdf() })
        {
            Assert.NotEmpty(pdf);
        }

        Assert.Contains("KrishnaKshetrapal5", string.Concat(PdfText.Read(new IdCardA4(sheet).GeneratePdf()).Where(c => !char.IsWhiteSpace(c))), StringComparison.Ordinal);
    }

    // The line round the photo is as thick as the line round the empty frame (0.4 pt on the report card, 0.3 pt on the ID cards).
    [Fact]
    public void The_line_round_a_photo_is_as_thick_as_the_line_round_an_empty_frame()
    {
        ReportCardData Card(byte[]? photo) => new(
            School, null, "2026-27", "Class 8 A", ResultStyle.Both, false, "Final", ["Final"], "Asha Verma", null, "1001", 1, "Rakesh Verma", "Sunita Verma", photo,
            [new CardSubject("English", [new CardCell("72 / 100", "B1")], "72.00%", "B1")], "72.00%", "B1", "Pass", "Promoted to the next class", [], null, "91%");

        Png Page(byte[]? photo) => Png.Read(new ReportCard([Card(photo)]).GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = 508 }).First());

        var withPhoto = Page(TestPicture.Grid(60, 60));
        var empty = Page(null);
        var (left, top, _, bottom, _) = TestPicture.Find(withPhoto);
        var row = (top + bottom) / 2;

        // Dark dots across the left edge of the frame (20 dots to the millimetre): all three colours of a dot are dark only on the line.
        int Dark(Png page) => Enumerable.Range(left - 40, 80).Count(x =>
        {
            var at = ((row * page.Width) + x) * page.Channels;
            return page.Dots[at] < 70 && page.Dots[at + 1] < 70 && page.Dots[at + 2] < 70;
        });

        var onPhoto = Dark(withPhoto);
        var onEmpty = Dark(empty);

        Assert.InRange(onEmpty, 2, 5);
        Assert.True(Math.Abs(onPhoto - onEmpty) <= 1, $"the line is {onPhoto} dots thick on a photo and {onEmpty} on an empty frame");
    }
}
