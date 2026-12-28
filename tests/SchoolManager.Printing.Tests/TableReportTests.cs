using ClosedXML.Excel;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using SchoolManager.Application.Common;
using SchoolManager.Application.Reports;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;
using SchoolManager.Printing.Common;
using SchoolManager.Printing.Reports;
using Xunit;

namespace SchoolManager.Printing.Tests;

/// <summary>TEST-122 and the one layout of all reports (TASK-045). All names are made up.</summary>
public sealed class TableReportTests : IDisposable
{
    private static readonly CurrentUser Accountant = new(2, "Ravi", Role.Accountant);
    private static readonly Permission Fees = new(Area.FeesOwedAndReceipts, Verb.Export);

    private readonly string _folder = Directory.CreateTempSubdirectory("report-test-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // TEST-122: 3,000 rows are more than 60 pages. Every fifth row has a name that needs several lines.
    [Fact]
    public void A_long_list_repeats_its_headings_and_cuts_no_row()
    {
        const int Rows = 3000;
        var pages = PdfText.Pages(new TableReport(Table(Rows)).GeneratePdf()).Select(Joined).ToList();

        Assert.True(pages.Count >= 60, $"{pages.Count} pages");
        Assert.All(pages, (page, at) =>
        {
            Assert.Contains("ReceiptsAllclasses", page, StringComparison.Ordinal);
            Assert.Contains("Receiptno.StudentPaidonDaysAmount", page, StringComparison.Ordinal);
            Assert.Contains($"Page{at + 1}of{pages.Count}", page, StringComparison.Ordinal);
            Assert.Contains("Printed24Dec2026", page, StringComparison.Ordinal);
        });

        for (var row = 1; row <= Rows; row++)
        {
            // The number and the last word of the longest cell of a row stand on one page.
            var start = Joined($"N{row:0000}");
            var end = Joined($"E{row:0000}");
            Assert.Single(pages, page => page.Contains(start, StringComparison.Ordinal) && page.Contains(end, StringComparison.Ordinal));
        }

        Assert.Single(pages, page => page.Contains("Total", StringComparison.Ordinal));
        Assert.Contains("₹30,00,000", pages[^1], StringComparison.Ordinal);
    }

    // TEST-141: a register of 60 students and 31 days is on A4 landscape, over more than one page, with its headings on each.
    [Fact]
    public void A_register_of_60_students_and_31_days_is_landscape_and_repeats_its_headings()
    {
        List<ReportColumn> columns = [new("Roll", 3, true), new("Student", 12)];
        columns.AddRange(Enumerable.Range(1, 31).Select(day => new ReportColumn(day.ToString(System.Globalization.CultureInfo.InvariantCulture), 1.6, false, false, Tight: true)));
        columns.AddRange(new[] { "P", "A", "L", "H", "V" }.Select(letter => new ReportColumn(letter, 3.8, true, true, Tight: true)));
        columns.Add(new("%", 3.5, true, false, Tight: true));
        var table = new ReportTable(
            "Monthly register", "Class 3 A, July 2026", new ReportHead("Vidya Public School", new(2026, 12, 24)), columns,
            [
                .. Enumerable.Range(1, 60).Select(at => new ReportRow(
                [
                    at, $"Student {at:00}", .. Enumerable.Range(1, 31).Select(day => (object?)(day % 7 == 5 ? "-" : at % 9 == 0 && day == 3 ? "A" : "P")),
                    26, 1, 0, 0, 0, "96%",
                ]))
            ],
            Fees);
        var pdf = new TableReport(table).GeneratePdf();
        var pages = PdfText.Pages(pdf).Select(Joined).ToList();

        // A4 on its side is wider than tall: the page box starts "0 0 841".
        Assert.Matches(@"/MediaBox\s*\[\s*0\s+0\s+84\d", System.Text.Encoding.Latin1.GetString(pdf));
        Assert.True(pages.Count >= 2, $"{pages.Count} pages");
        Assert.All(pages, page =>
        {
            Assert.Contains("MonthlyregisterClass3A,July2026", page, StringComparison.Ordinal);
            Assert.Contains("RollStudent", page, StringComparison.Ordinal);
            Assert.Contains("%", page, StringComparison.Ordinal);
        });
        Assert.Contains("Student01", pages[0], StringComparison.Ordinal);
        Assert.Contains("Student60", pages[^1], StringComparison.Ordinal);

        // The totals: 60 students with 26 present days is 1,560.
        Assert.Single(pages, page => page.Contains("Total", StringComparison.Ordinal));
        Assert.Contains("1,560", pages[^1], StringComparison.Ordinal);

        // The total is on one line, so it is found in the words as they are, with the spaces and line ends in (BUG-403).
        Assert.Contains("1,560", PdfText.Pages(pdf)[^1], StringComparison.Ordinal);
    }

    // TEST-128: PRACTICE is on every page, and nowhere in the school's own prints.
    [Fact]
    public void In_Practice_mode_every_page_of_a_report_says_PRACTICE()
    {
        var pages = PdfText.Pages(new TableReport(Table(200), practice: true).GeneratePdf());

        Assert.True(pages.Count > 1);
        Assert.All(pages, page => Assert.Contains("PRACTICE", page, StringComparison.Ordinal));
        Assert.DoesNotContain("PRACTICE", PdfText.Read(new TableReport(Table(3)).GeneratePdf()), StringComparison.Ordinal);
    }

    // TEST-128: the Excel file says so too, also on each printed page of the sheet.
    [Fact]
    public void In_Practice_mode_an_Excel_file_says_PRACTICE()
    {
        var path = Path.Combine(_folder, "practice.xlsx");

        Assert.True(new ReportFiles(new Printer(), practice: true).SaveExcel(Table(3), path).IsSuccess);

        using var book = new XLWorkbook(path);
        var sheet = book.Worksheet(1);
        Assert.StartsWith("PRACTICE", sheet.Cell(1, 1).GetString(), StringComparison.Ordinal);
        Assert.Contains("PRACTICE", sheet.PageSetup.Header.Center.GetText(XLHFOccurrence.OddPages), StringComparison.Ordinal);
    }

    // The acceptance of TASK-045: paper, PDF and Excel come from the same table.
    [Fact]
    public async Task Excel_has_the_same_rows_totals_sums_and_notes_as_the_paper()
    {
        var table = Table(3) with { Sums = [new("Cash", Money.FromRupees(2500))], Notes = ["Two are missing."] };
        var sheet = await Sheet(table);
        var paper = Joined(PdfText.Read(new TableReport(table).GeneratePdf()));

        Assert.Equal("Receipts, All classes", sheet.Cell(2, 1).GetString());
        Assert.Equal(table.Columns.Select(column => column.Heading), sheet.Row(5).CellsUsed().Select(cell => cell.GetString()));
        Assert.Equal(["N0001", "N0002", "N0003"], Enumerable.Range(6, 3).Select(at => sheet.Cell(at, 1).GetString()));
        Assert.Equal((new DateTime(2026, 12, 10), 14.0, 1000.0), (sheet.Cell(6, 3).GetDateTime(), sheet.Cell(6, 4).GetDouble(), sheet.Cell(6, 5).GetDouble()));
        Assert.Equal(("Total", 3000.0), (sheet.Cell(9, 1).GetString(), sheet.Cell(9, 5).GetDouble()));
        Assert.Equal(("Cash", 2500.0, "Two are missing."), (sheet.Cell(11, 1).GetString(), sheet.Cell(11, 2).GetDouble(), sheet.Cell(12, 1).GetString()));
        Assert.Equal("A5:E8", sheet.AutoFilter.Range.RangeAddress.ToString());

        foreach (var row in sheet.Rows(5, 12))
        {
            foreach (var cell in row.CellsUsed().Where(cell => cell.DataType != XLDataType.DateTime))
            {
                Assert.Contains(Joined(cell.GetFormattedString()), paper, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public async Task No_rows_and_rows_that_do_not_count()
    {
        var none = Table(0);
        Assert.Empty(none.Totals);
        Assert.Contains("Nothingtoshow.", Joined(PdfText.Read(new TableReport(none).GeneratePdf())), StringComparison.Ordinal);
        Assert.Equal(ReportTable.NoRows, (await Sheet(none)).Cell(6, 1).GetString());

        var some = Table(2);
        var one = some with { Rows = [some.Rows[0], some.Rows[1] with { Counts = false }] };
        Assert.Equal(["Total", null, null, null, Money.FromRupees(1000)], one.Totals);
        Assert.Equal(Money.Zero, (some with { Rows = [one.Rows[1]] }).Totals[4]);

        // BUG-148: nothing in the column, so nothing under it, and not a bare "0".
        var empty = some with { Rows = [new(["1", "Asha", null, null, null]), new(["2", "Ravi", null, null, null])] };
        Assert.Null(empty.Totals[4]);
    }

    [Fact]
    public async Task Hindi_and_what_looks_like_a_formula_stay_as_they_are()
    {
        var table = Table(1) with { Rows = [new(["=1+1", "आशा राव", null, null, Money.FromRupees(1)])] };
        var sheet = await Sheet(table);

        Assert.False(sheet.Cell(6, 1).HasFormula);
        Assert.Equal(("=1+1", "आशा राव"), (sheet.Cell(6, 1).GetString(), sheet.Cell(6, 2).GetString()));
        Assert.True(sheet.Cell(6, 3).IsEmpty());
        Assert.NotEmpty(new TableReport(table).GeneratePdf());
    }

    // More than 7 columns lie on their side. A word without any space must not stop the page either.
    [Theory]
    [InlineData(7, false)]
    [InlineData(8, true)]
    public void Many_columns_turn_the_page_and_long_words_fit(int columns, bool isWide)
    {
        var table = new ReportTable(
            "List", "All", new ReportHead("Vidya Public School", new(2026, 12, 24)),
            [.. Enumerable.Range(1, columns).Select(at => new ReportColumn($"H{at}", 10))],
            [new([.. Enumerable.Repeat<object?>(new string('W', 100), columns)])], Fees);

        var picture = Assert.Single(new TableReport(table).GenerateImages(new ImageGenerationSettings { RasterDpi = 40, ImageFormat = ImageFormat.Png }));

        // The width and the height of a PNG stand at bytes 16 and 20.
        var width = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(picture.AsSpan(16));
        var height = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(picture.AsSpan(20));
        Assert.Equal(isWide, width > height);
    }

    [Fact]
    public async Task Printing_needs_the_permission_of_the_report_a_printer_and_not_too_many_rows()
    {
        var output = new ReportOutput(new ReportFiles(new Printer()), new Pc());
        var clerk = Accountant with { Role = Role.AdmissionClerk };
        var path = Path.Combine(_folder, "x.pdf");
        var many = Table(1) with { Rows = [.. Enumerable.Repeat(Table(1).Rows[0], ReportOutput.MostRows + 1)] };

        Assert.True((await output.PrintAsync(Accountant, Table(1), "Office")).Value.Printed);
        Assert.Equal(["Office"], (await output.PrintersAsync(Accountant, Table(1))).Value.All);
        Assert.Equal(ReportOutput.NoPrinter, (await output.PrintAsync(Accountant, Table(1), null)).Error?.Message);
        Assert.Equal(ReportOutput.TooMany, (await output.PrintAsync(Accountant, many, "Office")).Error?.Message);
        Assert.Equal(ReportOutput.TooMany, (await output.SavePdfAsync(Accountant, many, path)).Error?.Message);
        Assert.Equal(AppErrorKind.Permission, (await output.PrintAsync(clerk, Table(1), "Office")).Error?.Kind);
        Assert.Equal(AppErrorKind.Permission, (await output.PrintersAsync(clerk, Table(1))).Error?.Kind);
        Assert.Equal(AppErrorKind.Permission, (await output.SavePdfAsync(clerk, Table(1), path)).Error?.Kind);
        Assert.Equal(AppErrorKind.Permission, (await output.SaveExcelAsync(clerk, Table(1), path)).Error?.Kind);
        Assert.False(File.Exists(path));
        Assert.True((await output.SavePdfAsync(Accountant, Table(1), path)).IsSuccess);
        Assert.True(File.Exists(path));
        Assert.Equal(ReportFiles.NotSaved, (await output.SavePdfAsync(Accountant, Table(1), _folder)).Error?.Message);
    }

    private static ReportTable Table(int rows) => new(
        "Receipts", "All classes", new ReportHead("Vidya Public School", new(2026, 12, 24)),
        [new("Receipt no.", 14), new("Student", 40), new("Paid on", 14), new("Days", 8, true), new("Amount", 14, true, true)],
        [
            .. Enumerable.Range(1, rows).Select(at => new ReportRow(
            [
                $"N{at:0000}", (at % 5 == 0 ? string.Concat(Enumerable.Repeat("Venkatanarasimha ", 9)) : "Asha ") + $"E{at:0000}",
                new DateOnly(2026, 12, 10), 14, Money.FromRupees(1000),
            ])),
        ],
        Fees);

    private static string Joined(string text) => string.Concat(text.Where(letter => !char.IsWhiteSpace(letter)));

    private async Task<IXLWorksheet> Sheet(ReportTable table)
    {
        var path = Path.Combine(_folder, "report.xlsx");
        var saved = await new ReportOutput(new ReportFiles(new Printer()), new Pc()).SaveExcelAsync(Accountant, table, path);
        Assert.True(saved.IsSuccess, saved.Error?.Message);
        return new XLWorkbook(path).Worksheet(1);
    }

    private sealed class Printer : IPrinterService
    {
        public IReadOnlyList<string> Printers() => ["Office"];

        public PrintResult Print(IDocument document, string printer) => new(true, "Sent to the printer.", []);

        public PrintResult PrintStrip(BlackWhite picture, string printer) => throw new NotSupportedException();
    }

    private sealed class Pc : IPcSettings
    {
        public PcSettings Read() => new("Office", ReceiptLayout.A4);

        public Result Save(PcSettings settings) => Result.Success();
    }
}
