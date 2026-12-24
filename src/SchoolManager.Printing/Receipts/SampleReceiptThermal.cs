using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using SchoolManager.Printing.Common;

namespace SchoolManager.Printing.Receipts;

/// <summary>
/// The Stage 0 80mm receipt with made-up data (UI_GUIDE.md section 10): one column, 72 mm of
/// printed width, as long as its content. It goes to a printer as the picture from
/// <see cref="Picture"/>, so that Hindi always prints.
/// </summary>
public sealed class SampleReceiptThermal : IDocument
{
    public const int DotsPerInch = 203;

    /// <summary>72 mm at 203 dpi.</summary>
    public const int Dots = 576;

    // Half a dot more than 576, because QuestPDF drops the part of a dot when it draws.
    private const float WidthInPoints = (Dots + 0.5f) * 72 / DotsPerInch;

    // The most that fits between the 10 mm margins of an A4 page: 277 mm.
    private const int DotsOnA4 = 277 * DotsPerInch * 10 / 254;

    private static readonly (string Head, string Amount)[] SampleLines =
    [
        ("ट्यूशन शुल्क / Tuition", "2,500"),
        ("परिवहन / Transport", "1,200"),
        ("परीक्षा शुल्क / Exam", "300"),
    ];

    private readonly (string Head, string Amount)[] _lines;
    private readonly string _student;

    public SampleReceiptThermal()
        : this(SampleLines)
    {
    }

    internal SampleReceiptThermal((string Head, string Amount)[] lines, string student = "कृष्ण क्षेत्रपाल (Krishna)")
    {
        // Before the document can be drawn, because QuestPDF checks its settings first.
        PrintFonts.Register();
        _lines = lines;
        _student = student;
    }

    public DocumentMetadata GetMetadata() => new()
    {
        Title = "Fee receipt, 80mm (sample)",
        CreationDate = new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero),
        ModifiedDate = new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero),
    };

    public DocumentSettings GetSettings() => DocumentSettings.Default;

    /// <summary>The whole receipt as one black and white PNG, 576 dots wide.</summary>
    public byte[] Picture() => Draw().ToPng(DotsPerInch);

    /// <summary>
    /// The same picture at true size on A4, for use until a thermal printer is bought. Print it
    /// with <see cref="IPrinterService.Print"/>. A very long receipt continues on a second page.
    /// </summary>
    public IDocument OnA4()
    {
        var picture = Draw();
        var pieces = Pieces(picture).Select(p => (Png: picture.ToPng(DotsPerInch, p.First, p.Rows), p.Rows)).ToArray();

        return Document.Create(document =>
        {
            foreach (var (png, rows) in pieces)
            {
                document.Page(page =>
                {
                    page.Size(QuestPDF.Helpers.PageSizes.A4);
                    page.Margin(10, Unit.Millimetre);
                    page.PageColor(PrintTheme.Paper);
                    page.Content().AlignCenter()
                        .Width(Dots * 72f / DotsPerInch)
                        .Height(rows * 72f / DotsPerInch)
                        .Image(png).FitUnproportionally().UseOriginalImage();
                });
            }
        });
    }

    public void Compose(IDocumentContainer document) =>
        document.Page(page =>
        {
            page.ContinuousSize(WidthInPoints);
            page.PageColor(PrintTheme.Paper);
            page.DefaultTextStyle(t => t.FontFamily(PrintFonts.Latin, PrintFonts.Hindi).FontSize(9).FontColor(PrintTheme.Ink));
            page.Content().PaddingVertical(2, Unit.Millimetre).Column(Receipt);
        });

    private BlackWhite Draw() => BlackWhite.From(
        this.GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = DotsPerInch }).Single());

    // Rows that fit on each A4 page. A cut is made in a blank row, so no line of text is halved.
    private static IEnumerable<(int First, int Rows)> Pieces(BlackWhite picture)
    {
        for (var first = 0; first < picture.Height;)
        {
            var end = Math.Min(first + DotsOnA4, picture.Height);

            while (end < picture.Height && end > first + 1 && !picture.IsWhiteRow(end - 1))
            {
                end--;
            }

            yield return (first, end - first);
            first = end;
        }
    }

    private void Receipt(ColumnDescriptor receipt)
    {
        receipt.Item().AlignCenter().Text(t => t.Span("Vidya Public School").FontSize(13).Bold());
        Centred(receipt, "विद्या पब्लिक स्कूल");
        Centred(receipt, "12 Station Road, Jaipur • Phone 0141-000000");
        Centred(receipt, "Registration no. SAMPLE-123");
        Centred(receipt, "GSTIN 00AAAAA0000A0Z0");
        Rule(receipt);

        receipt.Item().Text("Receipt no. 2026-27/0148");
        receipt.Item().Text("Date 24 Dec 2026");
        receipt.Item().Text("Academic year 2026-27");
        receipt.Item().Text("Student: " + _student);
        receipt.Item().Text("Class 8 A");
        receipt.Item().Text("Admission no. 1042");
        receipt.Item().Text("Parent: सुनीता क्षेत्रपाल");
        Rule(receipt);

        receipt.Item().Text("December 2026").Bold();

        foreach (var (head, amount) in _lines)
        {
            Pair(receipt, head, "₹" + amount);
        }

        Rule(receipt);
        Pair(receipt, "Total received", "₹4,000", bold: true);
        receipt.Item().Text("Rupees Four Thousand Only");
        receipt.Item().Text("Paid by: UPI");
        receipt.Item().Text("Reference SAMPLE-0001");
        Pair(receipt, "Balance still due", "₹800", bold: true);
        receipt.Item().PaddingTop(3, Unit.Millimetre).Text("Collected by: Anita");
        receipt.Item().PaddingTop(6, Unit.Millimetre).Text("Signature ______________");
    }

    private static void Centred(ColumnDescriptor receipt, string text) =>
        receipt.Item().Text(t =>
        {
            t.AlignCenter();
            t.Span(text);
        });

    private static void Rule(ColumnDescriptor receipt) =>
        receipt.Item().PaddingVertical(2).LineHorizontal(1).LineColor(PrintTheme.Ink);

    private static void Pair(ColumnDescriptor receipt, string left, string right, bool bold = false) =>
        receipt.Item().Row(row =>
        {
            var first = row.RelativeItem().Text(left);
            var second = row.AutoItem().PaddingLeft(4).Text(right);

            if (bold)
            {
                first.Bold();
                second.Bold();
            }
        });
}
