using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Reports;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;
using SchoolManager.Printing.Common;
using SchoolManager.Printing.Receipts;
using SchoolManager.Printing.Reports;
using Xunit;

namespace SchoolManager.Printing.Tests;

/// <summary>
/// BUG-225, for TEST-128: each class that prints passes the PRACTICE mark on, and only in Practice mode.
/// </summary>
public sealed class PracticeMarkTests : IDisposable
{
    private static readonly SchoolSnapshot School =
        new("Vidya Public School", null, "12 Station Road", null, "020 1234567", null, null, null, "Accountant");

    private static readonly StudentSnapshot Student = new("Asha Rao", null, "1042", "Class 8 A", "Mohan");

    private readonly string _folder = Directory.CreateTempSubdirectory("practice-test-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Receipts_and_refund_vouchers(bool practice)
    {
        var receipt = new ReceiptSnapshot(
            "2026-27/0148", new DateOnly(2026, 12, 24), "2026-27", "2026-27", School, Student,
            [new("Tuition", null, "December", 250_000, 0)], 250_000, 0, PaymentMode.Cash, null, "Anita");
        var refund = new RefundSnapshot(
            "2026-27/R-0007", new DateOnly(2026, 12, 24), "2026-27", "2026-27/0148", new DateOnly(2026, 12, 24),
            School, Student, [new("Exam", null, "December", 5_000, RefundEffect.DueAgain)], 5_000, PaymentMode.Cash,
            null, "Left the bus", "Head of School");
        var printer = new Printer();
        var paper = new ReceiptPrinter(printer, practice);

        paper.Print(new ReceiptPrint(receipt, null, false), ReceiptLayout.A4, "Office");
        paper.PrintRefund(new RefundPrint(refund, null, false), ReceiptLayout.A4, "Office");

        Marked(practice, printer);
    }

    // The 80mm paper is a picture, so it is compared with the same print outside Practice mode.
    [Fact]
    public void Receipts_and_test_pages_on_80mm_paper()
    {
        var receipt = new ReceiptSnapshot(
            "2026-27/0148", new DateOnly(2026, 12, 24), "2026-27", "2026-27", School, Student,
            [new("Tuition", null, "December", 250_000, 0)], 250_000, 0, PaymentMode.Cash, null, "Anita");
        var plain = new Printer();
        var practice = new Printer();

        foreach (var (printer, on) in new[] { (plain, false), (practice, true) })
        {
            new ReceiptPrinter(printer, on).Print(new ReceiptPrint(receipt, null, false), ReceiptLayout.Thermal, "Counter");
            new TestPagePrinter(printer, on).PrintTestPage(ReceiptLayout.Thermal, "Counter");
        }

        Assert.All(practice.Strips.Zip(plain.Strips), pair => Assert.True(pair.First.Height > pair.Second.Height));
        Assert.Equal(2, practice.Strips.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_test_page_on_A4(bool practice)
    {
        var printer = new Printer();

        new TestPagePrinter(printer, practice).PrintTestPage(ReceiptLayout.A4, "Office");

        Marked(practice, printer);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Reminder_slips_printed_and_saved(bool practice)
    {
        var student = new UnpaidStudent(
            1, "1042", "Asha", null, "Class 8 A", 1, "Class 8", 0, false, "Mohan", "9876500000", new(2026, 12, 10), 14,
            Money.FromRupees(4500));
        var choice = new UnpaidChoice(new UnpaidList(new(2026, 12, 24), School, false, [student]), [student]);
        var printer = new Printer();
        var paper = new ReminderSlipsPrinter(printer, practice);
        var path = Path.Combine(_folder, "slips.pdf");

        paper.Print(choice, "Office");
        Assert.True(paper.SavePdf(choice, path).IsSuccess);

        Marked(practice, printer, path);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Reports_printed_and_saved(bool practice)
    {
        var table = new ReportTable(
            "Receipts", "All classes", new ReportHead("Vidya Public School", new(2026, 12, 24)),
            [new("Student", 40)], [new(["Asha"])], new Permission(Area.FeesOwedAndReceipts, Verb.Export));
        var printer = new Printer();
        var files = new ReportFiles(printer, practice);
        var path = Path.Combine(_folder, "report.pdf");

        files.Print(table, "Office");
        Assert.True(files.SavePdf(table, path).IsSuccess);

        Marked(practice, printer, path);
    }

    private static void Marked(bool practice, Printer printer, string? file = null)
    {
        var texts = printer.Documents.Select(document => PdfText.Read(document.GeneratePdf())).ToList();

        if (file is not null)
        {
            texts.Add(PdfText.Read(File.ReadAllBytes(file)));
        }

        Assert.NotEmpty(texts);
        Assert.All(texts, text => Assert.Equal(practice, text.Contains("PRACTICE", StringComparison.Ordinal)));
    }

    private sealed class Printer : IPrinterService
    {
        public List<IDocument> Documents { get; } = [];

        public List<BlackWhite> Strips { get; } = [];

        public IReadOnlyList<string> Printers() => ["Office"];

        public PrintResult Print(IDocument document, string printer)
        {
            Documents.Add(document);
            return new(true, "Sent to the printer.", []);
        }

        public PrintResult PrintStrip(BlackWhite picture, string printer)
        {
            Strips.Add(picture);
            return new(true, "Sent to the printer.", []);
        }
    }
}
