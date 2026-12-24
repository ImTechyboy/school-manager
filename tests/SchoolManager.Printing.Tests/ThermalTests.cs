using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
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

    // Darker than 160 is black (BlackWhite.cs). Two greys on each side of the limit, and both ends.
    [Fact]
    public void Dots_darker_than_160_are_black_and_the_rest_white()
    {
        var made = BlackWhite.From(GreyRow(0, 159, 160, 255));

        var read = Png.Read(made.ToPng(SampleReceiptThermal.DotsPerInch));

        Assert.Equal([0, 0, 255, 255], Enumerable.Range(0, read.Width).Select(x => read.Shade(x, 0)));
    }

    // The approved picture changes only when the receipt is meant to change.
    [Fact]
    public void The_picture_matches_the_approved_picture()
    {
        var made = Png.Read(new SampleReceiptThermal().Picture());

        var different = Different(made, Approved());

        Assert.True(different <= 20, $"{different} dots differ from Approved/receipt-80mm.png");
    }

    [Theory]
    [InlineData("800")]
    [InlineData("390")]
    public void The_comparison_notices_one_changed_digit(string amount)
    {
        var changed = new SampleReceiptThermal(
        [
            ("ट्यूशन शुल्क / Tuition", "2,500"),
            ("परिवहन / Transport", "1,200"),
            ("परीक्षा शुल्क / Exam", amount),
        ]);

        Assert.True(Different(Png.Read(changed.Picture()), Approved()) > 20);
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

    private static Png Approved() => Png.Read(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Approved", "receipt-80mm.png")));

    private static int Different(Png first, Png second)
    {
        Assert.Equal((second.Width, second.Height), (first.Width, first.Height));

        return Enumerable.Range(0, first.Height)
            .Sum(y => Enumerable.Range(0, first.Width).Count(x => first.Shade(x, y) != second.Shade(x, y)));
    }

    // A colour PNG one dot high, as QuestPDF would make it. Our readers do not look at its checksums.
    private static byte[] GreyRow(params byte[] greys)
    {
        using var packed = new MemoryStream();

        using (var rows = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
        {
            rows.WriteByte(0); // No filter.

            foreach (var grey in greys)
            {
                rows.Write([grey, grey, grey]);
            }
        }

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, greys.Length);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), 1);
        header[8] = 8;
        header[9] = 2; // Red, green and blue.

        using var png = new MemoryStream();
        png.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);

        foreach (var (type, data) in new[] { ("IHDR", header), ("IDAT", packed.ToArray()) })
        {
            var length = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
            png.Write(length);
            png.Write(Encoding.ASCII.GetBytes(type));
            png.Write(data);
            png.Write(new byte[4]);
        }

        return png.ToArray();
    }

    private static bool HasInk(Png picture, int y) => Enumerable.Range(0, picture.Width).Any(x => picture.Shade(x, y) == 0);

    private static Png[] Pictures(IDocument document, int dpi) =>
        document.GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = dpi })
            .Select(Png.Read)
            .ToArray();
}
