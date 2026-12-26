using System.Text.RegularExpressions;
using ClosedXML.Excel;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;
using SchoolManager.Printing.Reports;
using Xunit;

namespace SchoolManager.Printing.Tests;

/// <summary>TEST-105 and the reminder slips of TASK-037. All names are made up.</summary>
public sealed class UnpaidFeesTests : IDisposable
{
    private static readonly CurrentUser Accountant = new(2, "Ravi", Role.Accountant);
    private static readonly SchoolSnapshot School =
        new("Vidya Public School", "विद्या पब्लिक स्कूल", "12 Station Road, Pune", null, "020 1234567", null, null, null, "Accountant");

    private readonly string _folder = Directory.CreateTempSubdirectory("unpaid-test-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // TEST-105
    [Theory]
    [InlineData("=HYPERLINK(\"http://example.com\")")]
    [InlineData("+91 98")]
    [InlineData("-Asha")]
    [InlineData("@SUM(A1)")]
    public async Task A_name_that_looks_like_a_formula_stays_text(string name)
    {
        var cell = (await Sheet(Student(1) with { Name = name })).Cell(2, 1);

        Assert.False(cell.HasFormula);
        Assert.Equal((XLDataType.Text, name), (cell.DataType, cell.GetString()));
        Assert.True(cell.Style.IncludeQuotePrefix);
    }

    [Fact]
    public async Task The_phone_list_keeps_hindi_zeros_dates_and_amounts()
    {
        var sheet = await Sheet(
            Student(1) with { NameHindi = "आशा राव", AdmissionNo = "0007", Total = new Money(1_234_567_50) },
            Student(2) with { Phone = null, Parent = null });

        Assert.Equal(
            ["Student", "Name in Hindi", "Class", "Admission no.", "Parent", "Phone", "Oldest due date", "Days late", "Total due", "Left school on"],
            sheet.Row(1).CellsUsed().Select(cell => cell.GetString()));
        Assert.Equal(["Asha 1", "आशा राव", "Class 1 A", "0007", "Mohan", "9876500000"], Enumerable.Range(1, 6).Select(at => sheet.Cell(2, at).GetString()));
        Assert.Equal(XLDataType.Text, sheet.Cell(2, 6).DataType);
        Assert.Equal(new DateTime(2026, 12, 10), sheet.Cell(2, 7).GetDateTime());
        Assert.Equal((14, 1234567.5), (sheet.Cell(2, 8).GetDouble(), sheet.Cell(2, 9).GetDouble()));
        Assert.Equal("₹12,34,567.50", sheet.Cell(2, 9).GetFormattedString());
        Assert.Equal("₹4,500", sheet.Cell(3, 9).GetFormattedString());
        Assert.True(sheet.Cell(3, 5).IsEmpty() && sheet.Cell(3, 6).IsEmpty());
    }

    // DEC-82: the file says it, and the slip does not.
    [Fact]
    public async Task A_student_who_left_has_the_leaving_date_in_the_file_only()
    {
        var left = Student(2) with { HasLeft = true, LeftOn = new DateOnly(2026, 12, 5) };
        var sheet = await Sheet(Student(1), left);

        Assert.True(sheet.Cell(2, 10).IsEmpty());
        Assert.Equal(new DateTime(2026, 12, 5), sheet.Cell(3, 10).GetDateTime());
        Assert.Equal(Words(Choice(Student(2))), Words(Choice(left)));
    }

    [Fact]
    public async Task A_file_that_is_open_elsewhere_is_said_in_plain_words()
    {
        var saved = await new SavePhoneListAction(new PhoneListFile()).RunAsync(Accountant, Choice(Student(1)), _folder);

        Assert.Equal(ExcelExport.CannotSave, saved.Error?.Message);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 1)]
    [InlineData(4, 2)]
    [InlineData(7, 3)]
    public void Three_slips_share_a_page(int students, int pages)
    {
        var made = PdfText.Pages(new ReminderSlips(Choice([.. Enumerable.Range(1, students).Select(Student)])).GeneratePdf());

        Assert.Equal(pages, made.Count);
        Assert.Equal(students, made.Sum(page => page.Split("reminder").Length - 1));
        Assert.All(made.SkipLast(1), page => Assert.Equal(3, page.Split("reminder").Length - 1));
    }

    [Fact]
    public void A_slip_says_who_owes_how_much_and_since_when()
    {
        var words = Words(Choice(Student(1)));

        foreach (var part in new[]
        {
            "Vidya Public School", "12 Station Road, Pune • Phone 020 1234567", "Date 24 Dec 2026", "Student: Asha 1",
            "Class 1 A", "Parent: Mohan", "Admission no. 1", "₹4,500", "Due since 10 Dec 2026 (14 days late).", "Accountant ______",
        })
        {
            Assert.Contains(part.Replace(" ", "", StringComparison.Ordinal), words, StringComparison.Ordinal);
        }

        Assert.Contains("ClassNurseryA", Words(Choice(Student(1) with { ClassName = "Nursery A" })), StringComparison.Ordinal);
        Assert.Contains("Duetoday.", Words(Choice(Student(1) with { DaysLate = 0 })), StringComparison.Ordinal);
        Assert.DoesNotContain("Parent", Words(Choice(Student(1) with { Parent = null, Phone = null })), StringComparison.Ordinal);
    }

    // The longest that can be typed, in Hindi too.
    [Fact]
    public void Very_long_names_still_leave_three_slips_on_a_page()
    {
        var name = string.Join(' ', Enumerable.Repeat("Venkatanarasimha", 6))[..100];
        var hindi = string.Join(' ', Enumerable.Repeat("वेंकटनरसिंह", 9))[..100];
        var choice = Choice([.. Enumerable.Range(1, 3).Select(id => Student(id) with { Name = name, NameHindi = hindi, Parent = name, ClassName = name })]);
        choice = choice with
        {
            List = choice.List with
            {
                Hindi = true,
                School = School with { Name = name, NameHindi = hindi, Address = string.Join(' ', Enumerable.Repeat("Station Road", 25)) },
            },
        };

        Assert.Single(new ReminderSlips(choice).GenerateImages(new ImageGenerationSettings { RasterDpi = 40 }));
    }

    [Fact]
    public async Task Too_many_slips_or_none_are_refused_before_the_printer_is_asked()
    {
        var paper = new Paper();
        var slips = new ReminderSlipsAction(paper, new Pc("Office", ReceiptLayout.A4));
        var many = Choice([.. Enumerable.Range(1, ReminderSlipsAction.MostSlips + 1).Select(Student)]);

        Assert.Equal(ReminderSlipsAction.TooMany, (await slips.PrintAsync(Accountant, many, "Office")).Error?.Message);
        Assert.Equal(ReminderSlipsAction.NoStudents, (await slips.PrintAsync(Accountant, Choice(), "Office")).Error?.Message);
        Assert.Equal(ReminderSlipsAction.NoPrinter, (await slips.PrintAsync(Accountant, Choice(Student(1)), null)).Error?.Message);
        Assert.Equal(ReminderSlipsAction.TooMany, (await slips.SavePdfAsync(Accountant, many, "x")).Error?.Message);
        Assert.Equal(0, paper.Asked);
        Assert.True((await slips.PrintAsync(Accountant, Choice(Student(1)), "Office")).Value.Printed);
    }

    // A slip never fits on the 80mm paper of a receipt printer.
    [Theory]
    [InlineData("Office", ReceiptLayout.A4, "Office")]
    [InlineData("Counter", ReceiptLayout.Thermal, "Office")]
    [InlineData("Gone", ReceiptLayout.A4, "Counter")]
    [InlineData(null, ReceiptLayout.A4, "Counter")]
    public async Task The_printer_offered_first_prints_on_a4(string? here, ReceiptLayout layout, string first)
    {
        var printers = (await new ReminderSlipsAction(new Paper(), new Pc(here, layout)).PrintersAsync(Accountant)).Value;

        Assert.Equal(["Counter", "Office"], printers.All);
        Assert.Equal(first, printers.First);
    }

    [Theory]
    [InlineData(Role.Principal, true)]
    [InlineData(Role.Accountant, true)]
    [InlineData(Role.Admin, false)]
    [InlineData(Role.AdmissionClerk, false)]
    [InlineData(Role.Receptionist, false)]
    [InlineData(Role.Teacher, false)]
    public async Task Only_those_who_may_export_fees_get_slips_and_the_phone_list(Role role, bool allowed)
    {
        var user = new CurrentUser(1, "Test", role);
        var slips = new ReminderSlipsAction(new Paper(), new Pc("Office", ReceiptLayout.A4));

        Assert.Equal(allowed, (await slips.PrintersAsync(user)).IsSuccess);
        Assert.Equal(allowed, (await slips.PrintAsync(user, Choice(Student(1)), "Office")).IsSuccess);
        Assert.Equal(allowed, (await slips.SavePdfAsync(user, Choice(Student(1)), "x")).IsSuccess);
        Assert.Equal(allowed, (await new SavePhoneListAction(new PhoneListFile()).RunAsync(user, Choice(Student(1)), Excel)).IsSuccess);
        Assert.Equal(allowed, File.Exists(Excel));
    }

    [Fact]
    public void The_filters_work_together()
    {
        var student = Student(1);

        Assert.True(new UnpaidFilter().Fits(student));
        Assert.True(new UnpaidFilter(1, 14, Money.FromRupees(4500)).Fits(student));
        Assert.False(new UnpaidFilter(2, 14, Money.FromRupees(4500)).Fits(student));
        Assert.False(new UnpaidFilter(1, 15, Money.FromRupees(4500)).Fits(student));
        Assert.False(new UnpaidFilter(1, 14, Money.FromRupees(4501)).Fits(student));
    }

    private string Excel => Path.Combine(_folder, "phones.xlsx");

    private static UnpaidStudent Student(int id) => new(
        id, $"{id}", $"Asha {id}", null, "Class 1 A", 1, "Class 1", 0, false, "Mohan", "9876500000", new(2026, 12, 10), 14,
        Money.FromRupees(4500));

    // TEST-128: slips are cut apart, so each one says it.
    [Fact]
    public void In_Practice_mode_every_reminder_slip_says_PRACTICE()
    {
        var choice = Choice(Student(1), Student(2), Student(3), Student(4));

        var text = PdfText.Read(new ReminderSlips(choice, practice: true).GeneratePdf());

        Assert.Equal(4, Regex.Count(text, "PRACTICE"));
        Assert.DoesNotContain("PRACTICE", PdfText.Read(new ReminderSlips(choice).GeneratePdf()), StringComparison.Ordinal);
    }

    private static UnpaidChoice Choice(params UnpaidStudent[] students) =>
        new(new UnpaidList(new(2026, 12, 24), School, false, students), students);

    private static string Words(UnpaidChoice choice) =>
        string.Concat(PdfText.Read(new ReminderSlips(choice).GeneratePdf()).Where(letter => !char.IsWhiteSpace(letter)));

    private async Task<IXLWorksheet> Sheet(params UnpaidStudent[] students)
    {
        var saved = await new SavePhoneListAction(new PhoneListFile()).RunAsync(Accountant, Choice(students), Excel);
        Assert.True(saved.IsSuccess, saved.Error?.Message);
        return new XLWorkbook(Excel).Worksheet(1);
    }

    private sealed class Paper : IReminderPaper
    {
        public int Asked { get; private set; }

        public IReadOnlyList<string> Printers() => ["Counter", "Office"];

        public TestPrint Print(UnpaidChoice students, string printer)
        {
            Asked++;
            return new(true, "Sent to the printer.");
        }

        public Result SavePdf(UnpaidChoice students, string path)
        {
            Asked++;
            return Result.Success();
        }
    }

    private sealed class Pc(string? printer, ReceiptLayout layout) : IPcSettings
    {
        public PcSettings Read() => new(printer, layout);

        public Result Save(PcSettings settings) => Result.Success();
    }
}
