using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Students;
using SchoolManager.Domain.Amounts;
using Xunit;

namespace SchoolManager.Application.Tests;

/// <summary>TASK-042: what is said about each kind of wrong row. A wrong value is never guessed.</summary>
public sealed class ImportCheckTests
{
    private static readonly DateOnly Today = new(2026, 12, 24);

    private static readonly SectionChoice[] Sections =
    [
        new(1, 1, null, "Class 1", "Class 1", "A", true, []),
        new(2, 1, null, "Class 1", "Class 1", "B", true, []),
        new(3, 11, 1, "Class 11", "Class 11 Science", "A", true, []),
        new(4, 11, 2, "Class 11", "Class 11 Commerce", "A", true, []),
        new(5, 5, null, "Class 5", "Class 5", "A", false, []),
    ];

    [Theory]
    [InlineData("5/3/2016")]
    [InlineData("05/03/2016")]
    [InlineData("05-03-2016")]
    [InlineData("5.3.2016")]
    [InlineData("2016-03-05")]
    [InlineData("5 Mar 2016")]
    [InlineData("05-MAR-2016")]
    [InlineData("5 March 2016")]
    public void Dates_as_text_are_read_as_day_month_year(string text) =>
        Assert.Equal(new DateOnly(2016, 3, 5), Good((StudentColumn.BirthDate, text)).Admission.Student.DateOfBirth);

    [Theory]
    [InlineData("3/25/2016")]
    [InlineData("5/3/16")]
    [InlineData("31/02/2016")]
    [InlineData("42434")]
    [InlineData("5/3/0016")]
    [InlineData("05/03/1016")]
    [InlineData("March 2016")]
    [InlineData("०५/०३/२०१६")]
    public void A_date_that_could_be_another_day_is_refused(string text) =>
        Assert.Equal(
            $"Date of birth: \"{text}\" is not a date the app can read. Type day/month/year, such as 24/12/2016.",
            Reason((StudentColumn.BirthDate, text)));

    [Fact]
    public void What_Excel_spoilt_is_told_and_not_repaired()
    {
        Assert.Equal("Excel changed the admission number to 1.2E+11. Type it again.", Reason((StudentColumn.AdmissionNo, "1.2E+11")));
        Assert.Equal("Father's phone: Excel changed the number to 9.8E+09. Type all 10 digits again.", Reason((StudentColumn.FatherPhone, "9.8E+09")));
        Assert.Equal(
            "SRN or APAAR ID: Excel changed the number to 1.23457E+11. Type all its digits again.",
            Reason((StudentColumn.SrnApaarId, "1.23457E+11")));
        Assert.Equal(
            "Admission no.: Excel changed this to a date or a time. Type it again.",
            Reason(StudentColumn.AdmissionNo, new SheetCell("01/12/2024", CellKind.Date)));
        Assert.Equal(
            "Previous dues: the formula in this cell gives #N/A. Type the value.",
            Reason(StudentColumn.PreviousDues, new SheetCell("#N/A", CellKind.Failed)));
        Assert.Equal(
            "Father's phone: the formula in this cell gives #REF!. Type the value.",
            Reason(StudentColumn.FatherPhone, new SheetCell("#REF!", CellKind.Failed)));
    }

    [Theory]
    [InlineData(StudentColumn.FatherPhone, "00987654321", "Father's phone: Enter a 10-digit phone number.")]
    [InlineData(StudentColumn.FatherPhone, "", "Enter one parent's name and phone number.")]
    [InlineData(StudentColumn.FatherName, "", "Father's name: Enter the parent's name.")]
    [InlineData(StudentColumn.PreviousDues, "-500", "Previous dues: Enter whole rupees only, like 4000.")]
    [InlineData(StudentColumn.PreviousDues, "nil", "Previous dues: Enter whole rupees only, like 4000.")]
    [InlineData(StudentColumn.AdmissionNo, "1234567890123456", "This admission number is too long. Use 15 digits at most.")]
    [InlineData(StudentColumn.AdmissionDate, "01/04/2027", "The admission date is after the end of this school year.")]
    [InlineData(StudentColumn.AdmissionDate, "01/04/2010", "The admission date cannot be before the date of birth.")]
    [InlineData(StudentColumn.AdmissionDate, "", "Enter the admission date.")]
    [InlineData(StudentColumn.Class, "Class 11", "\"Class 11\" is not a class with a section in the app. Choose the class from the list.")]
    [InlineData(StudentColumn.Class, "Class 5", "\"Class 5\" is not a class with a section in the app. Choose the class from the list.")]
    [InlineData(StudentColumn.Class, "", "Choose the class.")]
    [InlineData(StudentColumn.House, "Zeta", "House: \"Zeta\" is not a house of the school. Add it in Settings first.")]
    [InlineData(StudentColumn.House, "old house", "House: \"old house\" is not in use any more.")]
    [InlineData(StudentColumn.IdCardAddress, "AAAAAAAAAAAAAAAAAAAAAAAAAAAAA", "ID card address: this is too long. Use 28 letters at most.")]
    [InlineData(StudentColumn.Section, "", "Enter the section.")]
    [InlineData(StudentColumn.Section, "C", "Class 1 has no section \"C\". It has A, B.")]
    [InlineData(StudentColumn.BloodGroup, "B positive blood", "Blood group: this is too long. Use 10 letters at most.")]
    public void Each_wrong_cell_has_one_plain_reason(StudentColumn column, string text, string reason) =>
        Assert.Equal(reason, Reason((column, text)));

    [Fact]
    public void A_row_says_everything_that_is_wrong_at_once()
    {
        var check = Run([Row(2, (StudentColumn.FullName, ""), (StudentColumn.Gender, "x"), (StudentColumn.FatherPhone, "12"))]);

        Assert.Equal(
            [
                StudentMessages.NoName, "\"x\" is not in the list of genders. Choose Male, Female or Other.",
                "Father's phone: Enter a 10-digit phone number.",
            ],
            Assert.Single(check.Problems).Reasons);
    }

    [Fact]
    public void Good_values_are_only_tidied()
    {
        var student = Good(
            (StudentColumn.AdmissionNo, " a/7 "), (StudentColumn.FullName, "Asha   Rao"), (StudentColumn.Class, "class  11 commerce"),
            (StudentColumn.Section, "a"), (StudentColumn.Gender, "F"), (StudentColumn.FatherPhone, "+91 98765-43210"),
            (StudentColumn.PreviousDues, "1,20,000"));

        Assert.Equal("a/7", student.AdmissionNo);
        Assert.Equal("Asha Rao", student.Admission.Student.FullName);
        Assert.Equal(4, student.Admission.ClassSectionId);
        Assert.Equal(Gender.Female, student.Admission.Student.Gender);
        Assert.Equal("9876543210", Assert.Single(student.Admission.Parents).Phone);
        Assert.True(student.Admission.Parents[0].IsMain);
        Assert.Equal(Money.FromRupees(120000), student.PreviousDues);
        Assert.Equal(Money.Zero, Good((StudentColumn.PreviousDues, "0")).PreviousDues);
    }

    [Fact]
    public void Repeated_numbers_and_IDs_are_told_in_every_row_that_has_them()
    {
        var check = Run(
        [
            Row(2, (StudentColumn.AdmissionNo, "A1"), (StudentColumn.FullName, "One")),
            Row(3, (StudentColumn.AdmissionNo, "a1"), (StudentColumn.FullName, "Two")),
            Row(4, (StudentColumn.AdmissionNo, "3"), (StudentColumn.FullName, "Three"), (StudentColumn.SrnApaarId, "S1")),
            Row(5, (StudentColumn.AdmissionNo, "4"), (StudentColumn.FullName, "Four"), (StudentColumn.SrnApaarId, "s1")),
            Row(6, (StudentColumn.AdmissionNo, "5"), (StudentColumn.FullName, "Five")),
        ]);

        Assert.Equal(
            [
                "Rows 2 and 3 have the same admission number.", "Rows 2 and 3 have the same admission number.",
                "Rows 4 and 5 have the same SRN or APAAR ID.", "Rows 4 and 5 have the same SRN or APAAR ID.",
            ],
            check.Problems.Select(one => Assert.Single(one.Reasons)));
        Assert.Equal(6, Assert.Single(check.Ready).Row);
        var many = Run(Enumerable.Range(2, 6).Select(i => Row(i, (StudentColumn.FullName, $"P{i}"))).ToList());
        Assert.Equal("Rows 2, 3, 4 and 3 more have the same admission number.", many.Problems[0].Reasons[0]);
    }

    [Fact]
    public void Possible_duplicates_wait_for_staff_as_on_the_admission_page()
    {
        var known = new KnownStudent("9", "Asha Rao", null, new DateOnly(2016, 3, 5), null, ["9876500000"]);
        var check = Run(
            [
                Row(2, (StudentColumn.AdmissionNo, "1"), (StudentColumn.FullName, "asha rao"), (StudentColumn.FatherPhone, "9000000001")),
                Row(3, (StudentColumn.AdmissionNo, "2"), (StudentColumn.FullName, "Asha Devi"), (StudentColumn.BirthDate, "1/1/2015"), (StudentColumn.FatherPhone, "9876500000")),
                Row(4, (StudentColumn.AdmissionNo, "3"), (StudentColumn.FullName, "Ravi K"), (StudentColumn.FatherPhone, "9000000003")),
                Row(5, (StudentColumn.AdmissionNo, "4"), (StudentColumn.FullName, "Ravi K"), (StudentColumn.FatherPhone, "9000000004")),
                Row(6, (StudentColumn.AdmissionNo, "5"), (StudentColumn.FullName, "Binu"), (StudentColumn.FatherPhone, "9876500000")),
            ],
            known);

        Assert.Equal(
            [
                "May be in the app already: Asha Rao, admission no. 9. Same name and date of birth.",
                "May be in the app already: Asha Rao, admission no. 9. Same phone number and first name.",
                "May be the same student as row 5. Same name and date of birth.",
                "May be the same student as row 4. Same name and date of birth.",
            ],
            check.Possible.Select(one => Assert.Single(one.Problem.Reasons)));
        Assert.Equal([6], check.Chosen(false).Select(one => one.Row));
        Assert.Equal([2, 3, 4, 5, 6], check.Chosen(true).Select(one => one.Row));
        Assert.Equal([2, 3, 4, 5], check.Left(false).Select(one => one.Row.Number));
        Assert.Empty(check.Left(true));
        Assert.Equal(("0006", "0006"), (check.NextNumber(false), check.NextNumber(true)));
    }

    [Fact]
    public void The_next_number_passes_the_numbers_that_are_taken()
    {
        var known = new KnownStudent("0002", "Asha Rao", null, new DateOnly(2010, 3, 5), null, []);

        Assert.Equal("0003", Run([Row(2, (StudentColumn.AdmissionNo, "0001"))], known).NextNumber(false));
        Assert.Equal("0001", Run([Row(2, (StudentColumn.AdmissionNo, "X-1"))], known).NextNumber(false));
        Assert.Equal("100000000", Run([Row(2, (StudentColumn.AdmissionNo, "99999999"))], known).NextNumber(false));
    }

    // TASK-087: the House column names a house of the school, and a typed ID card address is kept.
    [Fact]
    public void A_house_is_matched_by_name_and_a_card_address_is_typed_or_a_copy_to_check()
    {
        var typed = Good((StudentColumn.House, "ASHOKA"), (StudentColumn.Address, "12 Station Road, Jaipur"), (StudentColumn.IdCardAddress, "12 Station Rd"));
        Assert.Equal((7L, "12 Station Rd", true, false), (typed.Admission.Student.HouseId, typed.Admission.Student.IdCardAddress, typed.Admission.Student.IdCardAddressByHand, typed.Admission.Student.IdCardAddressCheck));

        var copy = Good((StudentColumn.Address, "12 Station Road, Jaipur"));
        Assert.Equal((null, false, true), (copy.Admission.Student.HouseId, copy.Admission.Student.IdCardAddressByHand, copy.Admission.Student.IdCardAddressCheck));
    }

    private static ImportStudent Good(params (StudentColumn, string)[] changes)
    {
        var check = Run([Row(2, changes)]);
        Assert.Empty(check.Problems.SelectMany(one => one.Reasons));
        return Assert.Single(check.Ready);
    }

    private static string Reason((StudentColumn, string) change) => Assert.Single(Assert.Single(Run([Row(2, change)]).Problems).Reasons);

    private static string Reason(StudentColumn column, SheetCell cell)
    {
        var row = Row(2);
        var cells = row.Cells.ToDictionary();
        cells[column] = cell;
        return Assert.Single(Assert.Single(Run([row with { Cells = cells }]).Problems).Reasons);
    }

    private static ImportCheck Run(IReadOnlyList<SheetRow> rows, params KnownStudent[] known) => ImportCheck.Run(
        new StudentFile("students.xlsx", "", rows, []),
        new ImportFacts(Sections, new DateOnly(2027, 3, 31), known, 1, 4) { Houses = Houses }, Today);

    private static readonly HouseChoice[] Houses =
    [
        new(7, "Ashoka", HouseColour.Red, true),
        new(8, "Old House", HouseColour.Blue, false),
    ];

    private static SheetRow Row(int number, params (StudentColumn Column, string Text)[] changes)
    {
        var cells = new Dictionary<StudentColumn, SheetCell>
        {
            [StudentColumn.AdmissionNo] = new("100"),
            [StudentColumn.FullName] = new("Kiran Patil"),
            [StudentColumn.BirthDate] = new("05/03/2016"),
            [StudentColumn.Gender] = new("Male"),
            [StudentColumn.Class] = new("Class 1"),
            [StudentColumn.Section] = new("A"),
            [StudentColumn.AdmissionDate] = new("01/04/2024"),
            [StudentColumn.FatherName] = new("Mohan"),
            [StudentColumn.FatherPhone] = new("9876543210"),
        };

        foreach (var (column, text) in changes)
        {
            cells[column] = new(text);
        }

        return new SheetRow(number, cells);
    }
}
