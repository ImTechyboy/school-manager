using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SchoolManager.Printing.Common;

namespace SchoolManager.Printing.Receipts;

/// <summary>
/// The Stage 0 A4 receipt with made-up data (UI_GUIDE.md section 10): two copies on one page with a
/// dotted cut line at the middle. Nothing here comes from the database, and nothing is calculated.
/// </summary>
public sealed class SampleReceiptA4 : IDocument
{
    /// <summary>More lines than this do not fit in half a page, so each copy gets its own page.</summary>
    public const int MostLinesInHalfAPage = 12;

    private const int Margin = 10;
    private const int CutHeight = 3;
    private const int PageHeight = 297;
    private const int HalfHeight = (PageHeight - (2 * Margin) - CutHeight) / 2;

    private static readonly (string Head, string Amount)[] SampleLines =
    [
        ("ट्यूशन शुल्क / Tuition", "2,500"),
        ("परिवहन / Transport", "1,200"),
        ("परीक्षा शुल्क / Exam", "300"),
    ];

    private readonly (string Head, string Amount)[] _lines;

    public SampleReceiptA4()
        : this(SampleLines)
    {
    }

    internal SampleReceiptA4((string Head, string Amount)[] lines)
    {
        // Before the document can be drawn, because QuestPDF checks its settings first.
        PrintFonts.Register();
        _lines = lines;
    }

    /// <summary>True in Practice mode (RULE-43).</summary>
    public bool Practice { get; init; }

    public DocumentMetadata GetMetadata() => new()
    {
        Title = "Fee receipt (sample)",
        // A fixed date, so the same sample always makes the same file.
        CreationDate = new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero),
        ModifiedDate = new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero),
    };

    public DocumentSettings GetSettings() => DocumentSettings.Default;

    public void Compose(IDocumentContainer document)
    {
        if (_lines.Length <= MostLinesInHalfAPage)
        {
            Page(document, page =>
            {
                page.Item().Height(HalfHeight, Unit.Millimetre).Element(c => Copy(c, "School copy"));
                page.Item().Height(CutHeight, Unit.Millimetre).AlignMiddle()
                    .LineHorizontal(1).LineColor(PrintTheme.Ink).LineDashPattern([2, 3]);
                page.Item().Height(HalfHeight, Unit.Millimetre).Element(c => Copy(c, "Parent copy"));
            });
        }
        else
        {
            Page(document, page => page.Item().Element(c => Copy(c, "School copy")));
            Page(document, page => page.Item().Element(c => Copy(c, "Parent copy")));
        }
    }

    private static void Page(IDocumentContainer document, Action<ColumnDescriptor> content) =>
        document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(Margin, Unit.Millimetre);
            page.PageColor(PrintTheme.Paper);
            page.DefaultTextStyle(t => t.FontFamily(PrintFonts.Latin, PrintFonts.Hindi).FontSize(9).FontColor(PrintTheme.Ink));
            page.Content().Column(content);
        });

    private void Copy(IContainer container, string whose) => container.PaddingVertical(1, Unit.Millimetre).Column(receipt =>
    {
        // The copy's name shares the line of the school's name, to leave room for 12 fee lines.
        receipt.Item().Layers(top =>
        {
            top.PrimaryLayer().AlignCenter().Text("Vidya Public School").FontSize(14).Bold();
            top.Layer().AlignRight().Text(Practice ? $"{PrintTheme.Practice}, {whose}" : whose).Bold();
        });
        receipt.Item().AlignCenter().Text("विद्या पब्लिक स्कूल").FontSize(12);
        receipt.Item().AlignCenter().Text("12 Station Road, Jaipur • Phone 0141-000000");
        receipt.Item().AlignCenter().Text("Registration no. SAMPLE-123 • GSTIN 00AAAAA0000A0Z0");
        Rule(receipt);

        Pair(receipt, "Receipt no. 2026-27/0148", "Date 24 Dec 2026");
        Pair(receipt, "Academic year 2026-27", "");
        Pair(receipt, "Student: कृष्ण क्षेत्रपाल (Krishna)", "Class 8 A");
        Pair(receipt, "Admission no. 1042", "Parent: सुनीता क्षेत्रपाल");
        Rule(receipt);

        receipt.Item().Text("December 2026").Bold();

        foreach (var (head, amount) in _lines)
        {
            Pair(receipt, head, "₹" + amount);
        }

        Rule(receipt);
        Pair(receipt, "Total received", "₹4,000", bold: true);
        receipt.Item().Text("Rupees Four Thousand Only");
        Pair(receipt, "Paid by: UPI", "Reference SAMPLE-0001");
        Pair(receipt, "Balance still due", "₹800", bold: true);
        receipt.Item().PaddingTop(4, Unit.Millimetre).Row(row =>
        {
            row.RelativeItem().Text("Collected by: Anita");
            row.RelativeItem().AlignRight().Text("Signature ______________");
        });
    });

    private static void Rule(ColumnDescriptor receipt) =>
        receipt.Item().PaddingVertical(1.5f).LineHorizontal(0.75f).LineColor(PrintTheme.Ink);

    private static void Pair(ColumnDescriptor receipt, string left, string right, bool bold = false) =>
        receipt.Item().Row(row =>
        {
            var first = row.RelativeItem().Text(left);
            var second = row.AutoItem().Text(right);

            if (bold)
            {
                first.Bold();
                second.Bold();
            }
        });
}
