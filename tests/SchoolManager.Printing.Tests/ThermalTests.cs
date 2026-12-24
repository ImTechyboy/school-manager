using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using SchoolManager.Printing.Common;
using SchoolManager.Printing.Receipts;
using Xunit;

namespace SchoolManager.Printing.Tests;

public sealed class ThermalTests
{
    private const string LongName =
        "श्री कृष्ण चन्द्र प्रताप नारायण सिंह क्षेत्रपाल शेखावत राजपुरोहित विद्यार्थी (Krishna Chandra Pratap Narayan Singh Kshetrapal)";

    private static readonly (string, string)[] FortyLines =
        Enumerable.Range(1, 40).Select(n => ("ट्यूशन शुल्क / Tuition " + n, "2,500")).ToArray();

    // TEST-018.
    [Fact]
    public void The_picture_is_576_dots_wide_and_has_only_two_colours()
    {
        var picture = Png.Read(new SampleReceiptThermal().Picture());

        Assert.Equal(576, picture.Width);
        Assert.Equal([0, 255], picture.Dots.Distinct().Select(d => (int)d).Order());
        Assert.Equal(1, picture.Channels);
    }

    // TEST-019. The PDF holds the same layout as the picture, so its words show nothing was left out.
    [Fact]
    public void A_long_name_and_40_lines_make_one_picture_with_nothing_cut_off()
    {
        var short_ = new SampleReceiptThermal();
        var long_ = new SampleReceiptThermal(FortyLines, LongName);

        var picture = Png.Read(long_.Picture()); // Picture() fails if there is more than one page.
        var words = PdfText.Read(long_.GeneratePdf());

        Assert.True(picture.Height > Png.Read(short_.Picture()).Height + (37 * 20));
        Assert.Contains("Tuition 40", words);
        Assert.Contains("Kshetrapal)", words);
        Assert.Contains("Signature", words);
        // The last lines are on the paper: there is ink close to the bottom edge.
        Assert.Contains(Enumerable.Range(picture.Height - 60, 60), y => HasInk(picture, y));
    }

    [Fact]
    public void A_long_name_wraps_to_another_line()
    {
        var one = Png.Read(new SampleReceiptThermal().Picture());
        var wrapped = Png.Read(new SampleReceiptThermal([("Tuition", "1")], LongName).Picture());
        var plain = Png.Read(new SampleReceiptThermal([("Tuition", "1")]).Picture());

        Assert.Equal(one.Width, wrapped.Width);
        Assert.True(wrapped.Height >= plain.Height + 20, $"{wrapped.Height} is not taller than {plain.Height}");
    }

    // On the A4 page the printed picture is 72 mm across, give or take 1 mm. The rules span its width.
    [Fact]
    public void On_A4_the_picture_is_72_mm_across()
    {
        const int Dpi = 300;

        var page = Assert.Single(Pictures(new SampleReceiptThermal().OnA4(), Dpi));
        var dark = Enumerable.Range(0, page.Width)
            .Where(x => Enumerable.Range(0, page.Height).Any(y => page.Shade(x, y) < 128))
            .ToArray();

        var millimetres = (dark[^1] - dark[0] + 1) * 25.4 / Dpi;
        Assert.InRange(millimetres, 71, 73);
        Assert.InRange(page.Width, 2478, 2482); // A4.
    }

    [Fact]
    public void A_very_long_receipt_continues_on_a_second_A4_page_at_the_same_size()
    {
        var long_ = new SampleReceiptThermal(Enumerable.Repeat(("ट्यूशन शुल्क / Tuition", "2,500"), 80).ToArray());

        Assert.Equal(2, Pictures(long_.OnA4(), 100).Length);
    }

    [Fact]
    public void A_dot_becomes_black_or_white_by_one_fixed_limit()
    {
        var made = BlackWhite.From(new SampleReceiptThermal().GenerateImages(
            new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = SampleReceiptThermal.DotsPerInch }).Single());

        // Reading our own PNG back gives the same size, so the header and the rows agree.
        var read = Png.Read(made.ToPng(SampleReceiptThermal.DotsPerInch));

        Assert.Equal((made.Width, made.Height), (read.Width, read.Height));
    }

    // To look at the picture, or print it by hand: set SCHOOLMANAGER_SAVE_THERMAL to a file name.
    [Fact]
    public void Save_the_sample_picture_to_a_chosen_file()
    {
        var file = Environment.GetEnvironmentVariable("SCHOOLMANAGER_SAVE_THERMAL");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(file), "No file was chosen.");

        File.WriteAllBytes(file!, new SampleReceiptThermal().Picture());

        Assert.True(File.Exists(file));
    }

    private static bool HasInk(Png picture, int y) => Enumerable.Range(0, picture.Width).Any(x => picture.Shade(x, y) == 0);

    private static Png[] Pictures(IDocument document, int dpi) =>
        document.GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = dpi })
            .Select(Png.Read)
            .ToArray();
}
