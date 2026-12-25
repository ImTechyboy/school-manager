using System.IO.Compression;
using ClosedXML.Excel;
using SchoolManager.Application.Students;
using SchoolManager.Printing.Reports;
using Xunit;

namespace SchoolManager.Printing.Tests;

/// <summary>TASK-042: the Excel sheet itself, and files that did not come from it.</summary>
public sealed class StudentTemplateTests : IDisposable
{
    private static readonly SheetChoices Choices = new(
        [("Class 1", ["A", "B"]), ("Class 11 Science", ["A"])], new DateOnly(2026, 12, 1));

    private readonly string _folder = Directory.CreateTempSubdirectory("sheet-test-").FullName;
    private readonly StudentTemplate _sheets = new();

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void The_empty_sheet_has_headings_an_example_lists_and_the_meaning_of_previous_dues()
    {
        using var book = new XLWorkbook(Empty());
        var sheet = book.Worksheet(1);

        Assert.Equal(
            StudentColumns.All.Select(info => info.MustFill ? $"{info.Heading} *" : info.Heading),
            sheet.Row(1).CellsUsed().Select(cell => cell.GetString()));
        Assert.Equal("Class 1", Under(sheet, "Class *").GetString());
        Assert.Equal("आशा राव", Under(sheet, "Name in Hindi").GetString());
        Assert.Equal(XLAllowedValues.List, Under(sheet, "Class *").GetDataValidation().AllowedValues);
        Assert.Equal(XLAllowedValues.List, Under(sheet, "Gender *").GetDataValidation().AllowedValues);
        Assert.Equal(["Class 1", "Class 11 Science"], book.Worksheet("Lists").Column((int)StudentColumn.Class).CellsUsed().Select(cell => cell.GetString()));
        Assert.Equal(["Male", "Female", "Other"], book.Worksheet("Lists").Column((int)StudentColumn.Gender).CellsUsed().Select(cell => cell.GetString()));
        Assert.Equal(XLWorksheetVisibility.Hidden, book.Worksheet("Lists").Visibility);

        var dues = Heading(sheet, "Previous dues").GetDataValidation().InputMessage;
        Assert.StartsWith("Everything the student had not paid before December 2026, the \"Fees start from\" month", dues, StringComparison.Ordinal);
        Assert.Contains(dues, book.Worksheet("How to fill it in").CellsUsed().Select(cell => cell.GetString()));

        // Excel refuses a file with a longer one.
        Assert.All(sheet.Row(1).CellsUsed(), cell => Assert.InRange(cell.GetDataValidation().InputMessage.Length, 1, 255));
        Assert.All(sheet.Row(1).CellsUsed(), cell => Assert.InRange(cell.GetDataValidation().InputTitle.Length, 1, 32));
    }

    [Fact]
    public void The_example_alone_is_an_empty_file()
    {
        Assert.Equal(StudentTemplate.IsEmpty, _sheets.Read(Empty()).Error?.Message);
        File.WriteAllBytes(File_("zero.xlsx"), []);
        Assert.Equal(StudentTemplate.IsEmpty, _sheets.Read(File_("zero.xlsx")).Error?.Message);
        using var blank = new XLWorkbook();
        blank.AddWorksheet("Students");
        blank.SaveAs(File_("blank.xlsx"));
        Assert.Equal(StudentTemplate.IsEmpty, _sheets.Read(File_("blank.xlsx")).Error?.Message);
    }

    [Fact]
    public void Cells_are_read_as_they_stand()
    {
        var path = Change(sheet =>
        {
            Heading(sheet, "Address").Value = "Caste";
            sheet.Column(StudentColumns.All.Count + 1).Cell(1).Value = "Address";
            Put(sheet, "Admission no. *", "0007");
            Put(sheet, "Full name *", " Asha   Rao ");
            Put(sheet, "Name in Hindi", "क़मर ज़ैदी");
            Put(sheet, "Date of birth *", new DateTime(2016, 3, 5));
            Put(sheet, "Father's phone", 9876543210);
            Put(sheet, "Mother's phone", 9800000000, "0.00E+00");
            Put(sheet, "Guardian's phone", 9876543210, "0.00E+00");
            Put(sheet, "Section *", new DateTime(2026, 12, 1));
            Put(sheet, "Previous dues", 3000.5);
            var formula = sheet.Cell(3, Heading(sheet, "Category").Address.ColumnNumber);
            formula.Style.NumberFormat.Format = "General";
            formula.FormulaA1 = "\"OB\"&\"C\"";
        });

        var file = _sheets.Read(path).Value;
        var row = Assert.Single(file.Rows);

        Assert.Equal(3, row.Number);
        Assert.Equal(["Caste"], file.NotUsed);
        Assert.Equal("changed.xlsx", file.Name);
        Assert.Equal(64, file.Sha256.Length);
        Assert.Equal(new SheetCell("0007"), row.Cells[StudentColumn.AdmissionNo]);
        Assert.Equal("क़मर ज़ैदी", row.Cells[StudentColumn.NameHindi].Text);
        Assert.Equal(new SheetCell("05/03/2016", CellKind.Date), row.Cells[StudentColumn.BirthDate]);
        Assert.Equal(new SheetCell("9876543210"), row.Cells[StudentColumn.FatherPhone]);
        Assert.Equal(new SheetCell("9.8E+09"), row.Cells[StudentColumn.MotherPhone]);
        Assert.Equal(new SheetCell("9876543210"), row.Cells[StudentColumn.GuardianPhone]);
        Assert.Equal(CellKind.Date, row.Cells[StudentColumn.Section].Kind);
        Assert.Equal("3000.5", row.Cells[StudentColumn.PreviousDues].Text);
        Assert.Equal(new SheetCell("OBC"), row.Cells[StudentColumn.Category]);
        Assert.False(row.Cells.ContainsKey(StudentColumn.Address));
    }

    [Fact]
    public void A_formula_without_a_saved_value_is_not_taken_for_an_empty_cell()
    {
        var path = Change(sheet => sheet.Cell(3, Heading(sheet, "Previous dues").Address.ColumnNumber).FormulaA1 = "1500*2", workOut: false);

        Assert.Equal(CellKind.Failed, Assert.Single(_sheets.Read(path).Value.Rows).Cells[StudentColumn.PreviousDues].Kind);
        Assert.Equal(
            StudentTemplate.CannotSave,
            _sheets.Write(Path.Combine(_folder, "no folder", "sheet.xlsx"), Choices, []).Error?.Message);
    }

    [Fact]
    public void Problem_rows_come_back_exactly_with_their_reasons()
    {
        var cells = new Dictionary<StudentColumn, SheetCell>
        {
            [StudentColumn.AdmissionNo] = new("0007"),
            [StudentColumn.FullName] = new("=HYPERLINK(\"http://example.com\")"),
            [StudentColumn.NameHindi] = new("आशा"),
            [StudentColumn.BirthDate] = new("5/3/2016"),
            [StudentColumn.Section] = new("01/12/2026", CellKind.Date),
            [StudentColumn.FatherPhone] = new("+91 98765 43210"),
            [StudentColumn.MotherPhone] = new("9.8E+09"),
            [StudentColumn.Address] = new("-12, @home 😀\u0001"),
        };
        var path = File_("problems.xlsx");

        Assert.True(_sheets.Write(path, Choices, [new ProblemRow(new SheetRow(40, cells), ["First reason.", "Second reason."])]).IsSuccess);

        using (var book = new XLWorkbook(path))
        {
            var sheet = book.Worksheet(1);
            Assert.Equal("What to fix", sheet.Cell(1, 1).GetString());
            Assert.Equal("First reason. Second reason.", sheet.Cell(2, 1).GetString());
            Assert.All(sheet.CellsUsed(), cell => Assert.False(cell.HasFormula));
        }

        var row = Assert.Single(_sheets.Read(path).Value.Rows);
        cells[StudentColumn.Address] = new("-12, @home 😀");
        Assert.Equal(cells.OrderBy(cell => cell.Key), row.Cells.OrderBy(cell => cell.Key));
    }

    // BUG-122: a cell that is missed among many must not become an accepted value.
    [Fact]
    public void What_Excel_spoilt_is_still_spoilt_after_the_problem_rows_are_saved()
    {
        var path = Change(sheet =>
        {
            Put(sheet, "Admission no. *", new TimeSpan(12, 30, 0), "hh:mm");
            Put(sheet, "Full name *", XLError.NoValueAvailable);
            Put(sheet, "Address", XLError.CellReference);
            Put(sheet, "Category", new TimeSpan(36, 15, 0), "[h]:mm");
            Put(sheet, "Section *", new DateTime(2026, 12, 1));
        });

        var first = Assert.Single(_sheets.Read(path).Value.Rows);
        Assert.Equal(new SheetCell("12:30:00", CellKind.Date), first.Cells[StudentColumn.AdmissionNo]);
        Assert.Equal(new SheetCell("#REF!", CellKind.Failed), first.Cells[StudentColumn.Address]);

        var saved = File_("again.xlsx");
        Assert.True(_sheets.Write(saved, Choices, [new ProblemRow(first, ["Correct it."])]).IsSuccess);
        var again = Assert.Single(_sheets.Read(saved).Value.Rows);

        Assert.Equal(first.Cells.Keys.Order(), again.Cells.Keys.Order());
        Assert.All(again.Cells.Values, cell => Assert.NotEqual(CellKind.Text, cell.Kind));
        Assert.Equal(first.Cells[StudentColumn.AdmissionNo], again.Cells[StudentColumn.AdmissionNo]);
        Assert.Equal(first.Cells[StudentColumn.Section], again.Cells[StudentColumn.Section]);
    }

    // BUG-124: also when the short form had more digits than two, or the number was too long for Excel.
    [Theory]
    [InlineData(123457000000, "0.00E+00", "1.23457E+11")]
    [InlineData(123457000000, "##0.0E+0", "1.23457E+11")]
    [InlineData(9877000000, "0.00E+00", "9.877E+09")]
    [InlineData(5000, "0.00E+00", "5E+03")]
    [InlineData(123456789012, "0.00E+00", "123456789012")]
    [InlineData(123457000000, "0", "123457000000")]
    [InlineData(123456789012345, "0", "123456789012345")]
    [InlineData(1234567890123456, "0", "1.23456789012346E+15")]
    [InlineData(12345678901234567, "0", "1.23456789012346E+16")]
    [InlineData(1234567890123456789, "0", "1.23456789012346E+18")]
    public void A_number_that_lost_its_last_digits_is_told_in_the_short_form(double number, string format, string told)
    {
        var path = Change(sheet => Put(sheet, "SRN or APAAR ID", number, format));

        Assert.Equal(new SheetCell(told), Assert.Single(_sheets.Read(path).Value.Rows).Cells[StudentColumn.SrnApaarId]);
    }

    [Fact]
    public void A_file_with_macros_is_not_opened()
    {
        var path = Change(sheet => Put(sheet, "Full name *", "Asha Rao"));

        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            using var macro = zip.CreateEntry("xl/vbaProject.bin").Open();
            macro.WriteByte(1);
        }

        Assert.Equal(StudentTemplate.HasMacros, _sheets.Read(path).Error?.Message);
    }

    [Fact]
    public void Files_that_are_not_the_sheet_are_told_in_plain_words()
    {
        File.WriteAllText(File_("words.xlsx"), "Name,Phone");
        Assert.Equal(StudentTemplate.NotReadable, _sheets.Read(File_("words.xlsx")).Error?.Message);
        File.WriteAllBytes(File_("old.xls"), [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, .. new byte[600]]);
        Assert.Equal(StudentTemplate.NotReadable, _sheets.Read(File_("old.xls")).Error?.Message);
        ZipFile.Open(File_("zip.xlsx"), ZipArchiveMode.Create).Dispose();
        Assert.Equal(StudentTemplate.NotReadable, _sheets.Read(File_("zip.xlsx")).Error?.Message);

        var damaged = File.ReadAllBytes(Empty());
        File.WriteAllBytes(File_("half.xlsx"), damaged[..(damaged.Length / 2)]);
        Assert.Equal(StudentTemplate.NotReadable, _sheets.Read(File_("half.xlsx")).Error?.Message);

        using var other = new XLWorkbook();
        other.AddWorksheet("Marks").Cell(1, 1).Value = "Name";
        other.SaveAs(File_("other.xlsx"));
        Assert.StartsWith("This is not the app's sheet.", _sheets.Read(File_("other.xlsx")).Error?.Message, StringComparison.Ordinal);
        Assert.Equal(StudentTemplate.IsLocked, _sheets.Read(File_("missing.xlsx")).Error?.Message);
    }

    [Fact]
    public void A_changed_heading_is_named_and_not_left_out_quietly()
    {
        var missing = Change(sheet => Heading(sheet, "Previous dues").Value = "Old dues");
        Assert.Equal(
            "These headings are missing from the first row: Previous dues. Use the sheet from step 1.", _sheets.Read(missing).Error?.Message);
        var twice = Change(sheet => sheet.Cell(1, 30).Value = "full NAME");
        Assert.Contains("is in the first row twice", _sheets.Read(twice).Error?.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_file_that_unpacks_to_far_more_is_refused()
    {
        var path = File_("bomb.xlsx");

        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            using var part = zip.CreateEntry("[Content_Types].xml", CompressionLevel.Fastest).Open();
            var zeros = new byte[1024 * 1024];

            for (var i = 0; i < 301; i++)
            {
                part.Write(zeros);
            }
        }

        Assert.Equal(StudentTemplate.NotReadable, _sheets.Read(path).Error?.Message);
    }

    [Fact]
    public void A_file_open_elsewhere_is_read_if_Windows_allows_it_and_never_half_written()
    {
        var path = Change(sheet => Put(sheet, "Full name *", "Asha Rao"));

        // Excel lets others read the file it has open, but not write to it.
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
        {
            Assert.True(_sheets.Read(path).IsSuccess);

            // Only Windows keeps others from writing.
            if (OperatingSystem.IsWindows())
            {
                Assert.Equal(StudentTemplate.CannotSave, _sheets.Write(path, Choices, []).Error?.Message);
            }
        }

        Assert.True(_sheets.Read(path).IsSuccess);

        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal(StudentTemplate.IsLocked, _sheets.Read(path).Error?.Message);
        }
    }

    private string File_(string name) => Path.Combine(_folder, name);

    private string Empty()
    {
        var path = File_("empty.xlsx");
        Assert.True(_sheets.Write(path, Choices, []).IsSuccess);
        return path;
    }

    // The empty sheet, filled in as Excel would.
    private string Change(Action<IXLWorksheet> change, bool workOut = true)
    {
        var path = File_("changed.xlsx");
        using var book = new XLWorkbook(Empty());
        change(book.Worksheet(1));
        book.SaveAs(path, new SaveOptions { EvaluateFormulasBeforeSaving = workOut });
        return path;
    }

    private static IXLCell Heading(IXLWorksheet sheet, string heading) => sheet.Row(1).CellsUsed().Single(cell => cell.GetString() == heading);

    private static IXLCell Under(IXLWorksheet sheet, string heading) => Heading(sheet, heading).CellBelow();

    // Row 3, below the example.
    private static void Put(IXLWorksheet sheet, string heading, XLCellValue value, string? format = null)
    {
        var cell = sheet.Cell(3, Heading(sheet, heading).Address.ColumnNumber);
        cell.Style.NumberFormat.Format = format ?? (value.IsText ? "@" : value.IsDateTime ? "dd/mm/yyyy" : "General");
        cell.Value = value;
    }
}
