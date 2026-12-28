using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Payroll;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Payroll;
using SchoolManager.Printing.Payslips;
using Xunit;

namespace SchoolManager.Printing.Tests;

/// <summary>TEST-184 and the page rules of the payslip (UI_GUIDE.md section 10, RULE-39).</summary>
public sealed class PayslipTests
{
    private const int PictureDpi = 200;

    private static readonly SchoolSnapshot School = new(
        "Sunrise Public School", "सनराइज पब्लिक स्कूल", "12 Station Road, Jaipur", null, "0141 2345678", null, null, null, "Principal");

    private static PayslipPrint Slip(string number = "2026-27/P-0001", string name = "सुनीता Verma", long basic = 2_800_000, params PayslipLine[] more)
    {
        PayslipLine[] lines =
        [
            new(0, "Basic", PartKind.Earning, new Money(basic), false, false),
            new(0, "House rent", PartKind.Earning, new Money(560_000), false, false),
            new(0, "Provident fund", PartKind.Deduction, new Money(336_000), false, false),
            new(0, "Advance recovery", PartKind.Deduction, new Money(400_000), true, false),
            .. more,
        ];
        var earnings = lines.Where(line => line.Kind == PartKind.Earning).Aggregate(Money.Zero, (sum, line) => sum + line.Amount);
        var deductions = lines.Where(line => line.Kind == PartKind.Deduction).Aggregate(Money.Zero, (sum, line) => sum + line.Amount);

        return new(
            new PayslipSnapshot(
                number, 2027, 2, new DateOnly(2027, 3, 5), School, "S0001", name, "Teacher", 28, 54, lines, earnings, deductions,
                earnings - deductions),
            null);
    }

    // TEST-184. The approved picture changes only when the payslip is meant to change.
    [Fact]
    public void The_page_matches_the_approved_picture()
    {
        var made = Assert.Single(Pictures(new Payslip([Slip(), Slip("2026-27/P-0002", "Rohit Bhatt")])));

        var different = Different(made, Approved());

        Assert.True(different <= 20, $"{different} dots differ from Approved/payslip-a4.png");
    }

    [Fact]
    public void The_comparison_notices_a_changed_amount()
    {
        var made = Assert.Single(Pictures(new Payslip([Slip(basic: 2_900_000), Slip("2026-27/P-0002", "Rohit Bhatt")])));

        Assert.True(Different(made, Approved()) > 20);
    }

    [Fact]
    public void Two_payslips_share_a_page_and_a_third_goes_to_the_next()
    {
        Assert.Single(Pictures(new Payslip([Slip(), Slip("2026-27/P-0002")])));
        Assert.Equal(2, Pictures(new Payslip([Slip(), Slip("2026-27/P-0002"), Slip("2026-27/P-0003")])).Length);
    }

    [Fact]
    public void Many_lines_make_the_letters_smaller_and_never_a_third_page()
    {
        var lines = Enumerable.Range(1, 30)
            .Select(one => new PayslipLine(0, $"Allowance {one}", PartKind.Earning, new Money(100_00), false, false))
            .ToArray();

        Assert.Single(Pictures(new Payslip([Slip(more: lines), Slip("2026-27/P-0002")])));
    }

    [Theory]
    [InlineData("सुनीता")]
    [InlineData("Sunrise Public School")]
    [InlineData("2026-27/P-0001")]
    [InlineData("₹26,240")]
    public void The_words_can_be_read_back_from_the_PDF(string word)
    {
        var text = PdfText.Read(new Payslip([Slip()]).GeneratePdf());

        Assert.True(text.Contains(word, StringComparison.Ordinal), $"{word} is not in: {text}");
    }

    [Fact]
    public void Every_letter_of_a_payslip_is_in_the_bundled_fonts()
    {
        QuestPDF.Settings.ThrowOnMissingTextGlyphs = true;

        try
        {
            Assert.NotEmpty(new Payslip([Slip()]).GeneratePdf());
        }
        finally
        {
            QuestPDF.Settings.ThrowOnMissingTextGlyphs = false;
        }
    }

    private static Png[] Pictures(IDocument document) =>
        document.GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = PictureDpi })
            .Select(Png.Read)
            .ToArray();

    private static Png Approved() => Png.Read(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Approved", "payslip-a4.png")));

    // Dots that are clearly different. Small edge smoothing differences between PCs are ignored.
    private static int Different(Png first, Png second)
    {
        Assert.Equal((second.Width, second.Height), (first.Width, first.Height));

        return Enumerable.Range(0, first.Height)
            .Sum(y => Enumerable.Range(0, first.Width).Count(x => Math.Abs(first.Shade(x, y) - second.Shade(x, y)) > 96));
    }
}
