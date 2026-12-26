using System.Text.RegularExpressions;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using SchoolManager.Application.Fees;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Printing.Common;
using SchoolManager.Printing.Receipts;
using Xunit;

namespace SchoolManager.Printing.Tests;

/// <summary>TASK-036: the refund voucher on both papers (RULE-06, DEC-83).</summary>
public sealed class RefundVoucherTests
{
    private static readonly RefundSnapshot Saved = new(
        "2026-27/R-0007", new DateOnly(2027, 1, 5), "2026-27", "2026-27/0148", new DateOnly(2026, 12, 24),
        new SchoolSnapshot("Vidya Public School", "विद्या पब्लिक स्कूल", "12 Station Road, Jaipur", null, "0141-000000", "SAMPLE-123", "00AAAAA0000A0Z0", null, "Authorised signature"),
        new StudentSnapshot("Krishna Kshetrapal", "कृष्ण क्षेत्रपाल", "1042", "Class 8 A", "Sunita Kshetrapal"),
        [
            new("Transport", "परिवहन", "December", 120_000, RefundEffect.FeeCancelled),
            new("Exam", "परीक्षा शुल्क", "December", 5_000, RefundEffect.DueAgain),
        ],
        125_000, PaymentMode.Bank, "UTR 55", "Left the bus in November", "Head of School");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Both_papers_say_all_of_it(bool duplicate)
    {
        var voucher = new RefundVoucher(RefundSnapshot.Read(Saved.Write()), Duplicate: duplicate);
        string[] texts = [PdfText.Read(new ReceiptA4(voucher).GeneratePdf()), PdfText.Read(new ReceiptThermal(voucher).GeneratePdf())];
        Save(voucher, duplicate);

        Assert.All(texts, text =>
        {
            foreach (var words in new[]
            {
                "Vidya Public School", "REFUND VOUCHER", "Voucher no. 2026-27/R-0007", "Date 5 Jan 2027",
                "For receipt no. 2026-27/0148 of 24 Dec 2026", "Krishna Kshetrapal", "1042", "Class 8 A", "December",
                "Transport (fee cancelled)", "Exam (due again)", "₹1,200", "₹50", "Total paid back", "₹1,250",
                "Rupees One Thousand Two Hundred Fifty Only", "Paid back by: Bank", "Reference UTR 55",
                "Reason: Left the bus in November", "Approved by: Head of School", "Received by", "Authorised signature",
            })
            {
                Assert.Contains(Joined(words), Joined(text), StringComparison.Ordinal);
            }

            // Nothing that only a receipt says.
            foreach (var words in new[] { "Receipt no.", "Total received", "Collected by", "Balance still due", "Academic year" })
            {
                Assert.DoesNotContain(words, text, StringComparison.Ordinal);
            }

            Assert.Equal(duplicate, text.Contains("DUPLICATE", StringComparison.Ordinal));
        });
        Assert.Equal(2, Regex.Count(texts[0], "REFUND VOUCHER"));
        Assert.Contains("School copy", texts[0], StringComparison.Ordinal);
        Assert.Contains("Parent copy", texts[0], StringComparison.Ordinal);
    }

    // The longest reason that can be typed, and every line of a full receipt.
    [Theory]
    [InlineData(2, 1)]
    [InlineData(13, 2)]
    public void It_fits_like_a_receipt(int lines, int pages)
    {
        var voucher = new RefundVoucher(Saved with
        {
            Lines = [.. Enumerable.Range(1, lines).Select(at => new RefundSnapshotLine($"Fee {at:000}", null, "December", 100, RefundEffect.DueAgain))],
            Reason = string.Concat(Enumerable.Repeat("0123456789 reason ", 11)),
        });

        Assert.Equal(pages, PdfText.Pages(new ReceiptA4(voucher).GeneratePdf()).Count);
        Assert.True(new ReceiptThermal(voucher).Draw().Height > 0);
    }

    [Fact]
    public void It_goes_to_the_printer_in_the_chosen_layout()
    {
        var printing = new Printing();
        var paper = new ReceiptPrinter(printing);
        var logo = ReceiptTests.Logo(colour: false);

        Assert.True(paper.PrintRefund(new(Saved, logo, Duplicate: true), ReceiptLayout.A4, "Office").Printed);
        Assert.True(paper.PrintRefund(new(Saved, logo, Duplicate: true), ReceiptLayout.Thermal, "Counter").Printed);

        Assert.Contains("DUPLICATE", PdfText.Read(Assert.Single(printing.Documents).GeneratePdf()), StringComparison.Ordinal);
        Assert.Equal(
            new ReceiptThermal(new RefundVoucher(Saved, logo, Duplicate: true)).Draw().ToPng(203), Assert.Single(printing.Strips).ToPng(203));
        Assert.NotEqual(new ReceiptThermal(new RefundVoucher(Saved, Duplicate: true)).Draw().ToPng(203), printing.Strips[0].ToPng(203));
    }

    [Fact]
    public void Hindi_names_print_as_on_receipts() => Assert.Equal(
        "परिवहन / Transport (fee cancelled)", new RefundVoucher(Saved with { Hindi = true }).Periods()[0].Lines[0].Fee);

    // As in ReceiptTests: only when a person asks for the pictures.
    private static void Save(RefundVoucher voucher, bool duplicate)
    {
        if (Environment.GetEnvironmentVariable("SCHOOLMANAGER_SAVE_RECEIPTS") is not { Length: > 0 } folder)
        {
            return;
        }

        var name = Path.Combine(folder, $"refund-{(duplicate ? "duplicate" : "first")}");
        File.WriteAllBytes($"{name}-a4.png", new ReceiptA4(voucher).GenerateImages(new() { ImageFormat = ImageFormat.Png, RasterDpi = 100 }).Single());
        File.WriteAllBytes($"{name}-80mm.png", new ReceiptThermal(voucher).Draw().ToPng(203));
    }

    private static string Joined(string text) => text.Replace(" ", "", StringComparison.Ordinal);

    private sealed class Printing : IPrinterService
    {
        public List<IDocument> Documents { get; } = [];

        public List<BlackWhite> Strips { get; } = [];

        public IReadOnlyList<string> Printers() => throw new NotSupportedException();

        public PrintResult Print(IDocument document, string printer)
        {
            Documents.Add(document);
            return new(true, "Sent", []);
        }

        public PrintResult PrintStrip(BlackWhite picture, string printer)
        {
            Strips.Add(picture);
            return new(true, "Sent", []);
        }
    }
}
