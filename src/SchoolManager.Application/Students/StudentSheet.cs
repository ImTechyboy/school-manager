using SchoolManager.Application.Common;

namespace SchoolManager.Application.Students;

/// <summary>The columns of the Excel sheet for importing students (UI-13).</summary>
public enum StudentColumn
{
    WhatToFix,
    AdmissionNo,
    FullName,
    NameHindi,
    BirthDate,
    Gender,
    Class,
    Section,
    AdmissionDate,
    FatherName,
    FatherPhone,
    MotherName,
    MotherPhone,
    GuardianName,
    GuardianPhone,
    PreviousDues,
    Category,
    BloodGroup,
    SrnApaarId,
    Address,
    PreviousSchool,
    House,
    IdCardAddress,
}

/// <param name="Longest">As many letters as the same box takes on the New admission page.</param>
/// <param name="Help">Shown in the sheet when the heading is chosen, and on its page of notes.</param>
/// <param name="Later">
/// A column added after the first sheets were given out. A sheet without it is still read (TASK-087).
/// </param>
public sealed record StudentColumnInfo(
    StudentColumn Column, string Heading, int Longest, bool MustFill, string Example, string Help, bool Later = false);

public static class StudentColumns
{
    /// <summary>The admission number of the example row, which is never imported.</summary>
    public const string ExampleNumber = "EXAMPLE";

    /// <summary>Only in a sheet of problem rows. It is not read back.</summary>
    public static StudentColumnInfo WhatToFix { get; } =
        new(StudentColumn.WhatToFix, "What to fix", int.MaxValue, false, "", "Correct the row, then choose this file in the app.");

    /// <summary>In the order of the sheet. A sheet that is read may have another order, but must have them all.</summary>
    public static IReadOnlyList<StudentColumnInfo> All { get; } =
    [
        new(StudentColumn.AdmissionNo, "Admission no.", 30, true, ExampleNumber, "The school's own number. It is kept as it is."),
        new(StudentColumn.FullName, "Full name", 100, true, "Asha Rao", "The student's name in English."),
        new(StudentColumn.NameHindi, "Name in Hindi", 100, false, "आशा राव", "May be left empty."),
        new(StudentColumn.BirthDate, "Date of birth", 30, true, "24/12/2016", "Day/month/year, such as 24/12/2016."),
        new(StudentColumn.Gender, "Gender", 10, true, "Female", "Choose from the list."),
        new(StudentColumn.Class, "Class", 100, true, "", "Choose from the list. These are the classes in the app."),
        new(StudentColumn.Section, "Section", 50, true, "", "A section of this class in the app, such as A."),
        new(StudentColumn.AdmissionDate, "Admission date", 30, true, "01/04/2024",
            "The day the student first joined the school, also if it was years ago. Day/month/year."),
        new(StudentColumn.FatherName, "Father's name", 100, false, "Mohan Rao",
            "At least one parent or guardian needs a name and a phone number."),
        new(StudentColumn.FatherPhone, "Father's phone", 20, false, "9876543210",
            "10 digits. Fee reminders use the first phone number of the row."),
        new(StudentColumn.MotherName, "Mother's name", 100, false, "Lata Rao", "May be left empty."),
        new(StudentColumn.MotherPhone, "Mother's phone", 20, false, "", "10 digits. May be left empty."),
        new(StudentColumn.GuardianName, "Guardian's name", 100, false, "", "May be left empty."),
        new(StudentColumn.GuardianPhone, "Guardian's phone", 20, false, "", "10 digits. May be left empty."),
        new(StudentColumn.PreviousDues, "Previous dues", 20, false, "3000",
            "In whole rupees. Leave it empty if nothing is owed."),
        new(StudentColumn.Category, "Category", 50, false, "", "May be left empty."),
        new(StudentColumn.BloodGroup, "Blood group", 10, false, "B+", "May be left empty."),
        new(StudentColumn.SrnApaarId, "SRN or APAAR ID", 30, false, "", "May be left empty. Two students can never have the same one."),
        new(StudentColumn.Address, "Address", 300, false, "12 Station Road", "May be left empty."),
        new(StudentColumn.PreviousSchool, "Previous school", 100, false, "", "May be left empty."),
        new(StudentColumn.House, "House", IdCardAddress.Longest + 2, false, "",
            "The name of a house of the school, as in Settings. May be left empty.", Later: true),
        new(StudentColumn.IdCardAddress, "ID card address", IdCardAddress.Longest, false, "12 Station Road",
            "Short, 28 letters at most, for the ID card. If it is left empty, the address above is cut to fit and the student is marked to check.",
            Later: true),
    ];

    public static StudentColumnInfo Info(StudentColumn column) =>
        column == StudentColumn.WhatToFix ? WhatToFix : All.First(one => one.Column == column);
}

public enum CellKind
{
    Text,

    /// <summary>A real date in Excel, with the text day/month/year, or a time.</summary>
    Date,

    /// <summary>A formula that failed, such as #N/A.</summary>
    Failed,
}

/// <summary>One cell as it stands in the file. Nothing in it is corrected.</summary>
public readonly record struct SheetCell(string Text, CellKind Kind = CellKind.Text);

/// <param name="Number">The row number that Excel shows.</param>
/// <param name="Cells">The cells that are not empty.</param>
public sealed record SheetRow(int Number, IReadOnlyDictionary<StudentColumn, SheetCell> Cells);

/// <param name="Name">Without its folder.</param>
/// <param name="NotUsed">Headings that the app does not know. What is under them is not imported.</param>
public sealed record StudentFile(string Name, string Sha256, IReadOnlyList<SheetRow> Rows, IReadOnlyList<string> NotUsed);

/// <summary>What the school's own sheet offers and explains.</summary>
/// <param name="Classes">Each with its sections, such as "Class 11 Science" with A and B.</param>
/// <param name="FeesStart">Previous dues are everything unpaid before this day (RULE-26). Null before setup is finished.</param>
public sealed record SheetChoices(IReadOnlyList<(string Class, IReadOnlyList<string> Sections)> Classes, DateOnly? FeesStart);

/// <summary>A row with what is wrong with it.</summary>
public sealed record ProblemRow(SheetRow Row, IReadOnlyList<string> Reasons);

/// <summary>Reads and writes the Excel sheet.</summary>
public interface IStudentSheets
{
    /// <summary>An empty sheet with an example, or without the example if there are rows to correct.</summary>
    Result Write(string path, SheetChoices choices, IReadOnlyList<ProblemRow> rows);

    Result<StudentFile> Read(string path);
}
