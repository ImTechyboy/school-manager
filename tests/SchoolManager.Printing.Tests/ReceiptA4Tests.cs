using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using SchoolManager.Printing.Common;
using SchoolManager.Printing.Receipts;
using Xunit;

namespace SchoolManager.Printing.Tests;

public sealed class ReceiptA4Tests
{
    // At 100 dpi one wrong digit could change fewer dots than the limit (BUG-024).
    private const int PictureDpi = 200;

    // TEST-015. The approved picture changes only when the receipt is meant to change.
    [Fact]
    public void The_page_matches_the_approved_picture()
    {
        var made = Assert.Single(Pictures(new SampleReceiptA4()));

        var different = Different(made, Approved());

        Assert.True(different <= 20, $"{different} dots differ from Approved/receipt-a4.png");
    }

    [Fact]
    public void The_comparison_notices_a_changed_amount()
    {
        var changed = new SampleReceiptA4(
        [
            ("ट्यूशन शुल्क / Tuition", "9,999"),
            ("परिवहन / Transport", "1,200"),
            ("परीक्षा शुल्क / Exam", "300"),
        ]);

        Assert.True(Different(Assert.Single(Pictures(changed)), Approved()) > 20);
    }

    [Fact]
    public void The_comparison_notices_one_changed_digit()
    {
        var changed = new SampleReceiptA4(
        [
            ("ट्यूशन शुल्क / Tuition", "2,500"),
            ("परिवहन / Transport", "1,200"),
            ("परीक्षा शुल्क / Exam", "800"),
        ]);

        Assert.True(Different(Assert.Single(Pictures(changed)), Approved()) > 20);
    }

    // TEST-016. The joined letters क्ष, ट्यू, कृष्ण and द्य are inside these words.
    [Theory]
    [InlineData("क्षेत्रपाल")]
    [InlineData("ट्यूशन")]
    [InlineData("कृष्ण")]
    [InlineData("द्या")] // of विद्या. Its ि is not in the PDF's table of letters.
    [InlineData("सुनीता")]
    [InlineData("₹2,500")]
    public void The_words_can_be_read_back_from_the_PDF(string word)
    {
        var text = PdfText.Read(new SampleReceiptA4().GeneratePdf());

        Assert.True(text.Contains(word, StringComparison.Ordinal), $"{word} is not in: {text}");
    }

    [Fact]
    public void Every_letter_of_the_sample_is_in_the_bundled_fonts()
    {
        var sample = new SampleReceiptA4();
        QuestPDF.Settings.ThrowOnMissingTextGlyphs = true;

        try
        {
            Assert.NotEmpty(sample.GeneratePdf());
        }
        finally
        {
            QuestPDF.Settings.ThrowOnMissingTextGlyphs = false;
        }
    }

    [Fact]
    public void The_dotted_cut_line_is_at_the_middle_of_the_page()
    {
        var page = Pictures(new SampleReceiptA4()).Single();

        // Rows that are dark in many places but not solid are the dotted line.
        var dotted = Enumerable.Range(0, page.Height)
            .Where(y =>
            {
                var dark = Enumerable.Range(0, page.Width).Count(x => page.Shade(x, y) < 128);
                var changes = Enumerable.Range(1, page.Width - 1).Count(x => page.Shade(x, y) < 128 != page.Shade(x - 1, y) < 128);
                return dark > page.Width / 5 && changes > 200;
            })
            .ToArray();

        Assert.NotEmpty(dotted);
        Assert.All(dotted, y => Assert.InRange(y, (page.Height / 2) - 3, (page.Height / 2) + 3));
    }

    [Theory]
    [InlineData(SampleReceiptA4.MostLinesInHalfAPage, 1)]
    [InlineData(SampleReceiptA4.MostLinesInHalfAPage + 1, 2)]
    public void Twelve_lines_share_one_page_and_more_give_each_copy_its_own(int lines, int pages)
    {
        var sample = new SampleReceiptA4(Enumerable.Repeat(("ट्यूशन शुल्क / Tuition", "2,500"), lines).ToArray());

        Assert.Equal(pages, Pictures(sample).Length);
    }

    // For the check in two PDF viewers: set SCHOOLMANAGER_SAVE_PDF to a file name and run the tests.
    [Fact]
    public void Save_the_sample_PDF_to_a_chosen_file()
    {
        var file = Environment.GetEnvironmentVariable("SCHOOLMANAGER_SAVE_PDF");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(file), "No file was chosen.");

        new SampleReceiptA4().GeneratePdf(file!);

        Assert.True(File.Exists(file));
    }

    private static Png[] Pictures(IDocument document) =>
        document.GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = PictureDpi })
            .Select(Png.Read)
            .ToArray();

    private static Png Approved() => Png.Read(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Approved", "receipt-a4.png")));

    // Dots that are clearly different. Small edge smoothing differences between PCs are ignored.
    private static int Different(Png first, Png second)
    {
        Assert.Equal((second.Width, second.Height), (first.Width, first.Height));

        return Enumerable.Range(0, first.Height)
            .Sum(y => Enumerable.Range(0, first.Width).Count(x => Math.Abs(first.Shade(x, y) - second.Shade(x, y)) > 96));
    }
}
