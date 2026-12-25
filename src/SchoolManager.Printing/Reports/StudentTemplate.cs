using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using ClosedXML.Excel;
using SchoolManager.Application.Common;
using SchoolManager.Application.Students;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Students;

namespace SchoolManager.Printing.Reports;

/// <summary>
/// The Excel sheet for bringing in students (UI-13). Every cell is set to text, so that Excel keeps a phone
/// number, a date or 0001 exactly as it is typed. A file that comes back is treated as unsafe: its size is
/// limited, nothing in it is run, and only values are read (ARCHITECTURE.md section 7).
/// </summary>
public sealed class StudentTemplate : IStudentSheets
{
    public const int MostRows = 10_000;
    public const string NotReadable =
        "The app cannot read this file. In Excel, save it as an Excel Workbook (.xlsx) without a password, then choose it again.";
    public const string HasMacros =
        "This file has macros, so it was not opened. In Excel, save it as an Excel Workbook (.xlsx), then choose that one.";
    public const string IsEmpty = "This file has no students in it. Fill in the sheet, save it, then choose it again.";
    public const string IsLocked = "This file cannot be opened. Close it in Excel, then try again.";
    public const string CannotSave = "The file could not be saved. If it is open in Excel, close it there, then try again.";

    private const long LargestFile = 20 * 1024 * 1024;
    private const long LargestUnpacked = 300 * 1024 * 1024;
    private const int MostColumns = 100;
    private const string SheetName = "Students";
    private const string ListName = "Lists";
    private const string TimeForm = "c";
    private const string TextFormat = "@";

    public Result Write(string path, SheetChoices choices, IReadOnlyList<ProblemRow> rows)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(choices);
        ArgumentNullException.ThrowIfNull(rows);

        using var book = new XLWorkbook();
        var sheet = book.AddWorksheet(SheetName);
        var columns = rows.Count > 0 ? StudentColumns.All.Prepend(StudentColumns.WhatToFix).ToList() : [.. StudentColumns.All];
        var last = Math.Max(MostRows, rows.Count) + 1;

        for (var i = 0; i < columns.Count; i++)
        {
            var info = columns[i];
            var column = sheet.Column(i + 1);
            column.Style.NumberFormat.Format = TextFormat;
            column.Width = Width(info.Column);
            var heading = sheet.Cell(1, i + 1);
            heading.Value = info.MustFill ? $"{info.Heading} *" : info.Heading;
            heading.Style.Font.Bold = true;
            heading.Style.Fill.BackgroundColor = XLColor.LightGray;
            var note = heading.CreateDataValidation();
            note.IgnoreBlanks = true;
            note.TextLength.LessThan(256);
            note.InputTitle = info.Heading;
            note.InputMessage = Help(info, choices.FeesStart);
        }

        AddLists(book, sheet, columns, choices, last);
        sheet.SheetView.FreezeRows(1);

        if (rows.Count == 0)
        {
            var example = columns.ToDictionary(info => info.Column, info => new SheetCell(info.Example));
            var (group, sections) = choices.Classes.Count > 0 ? choices.Classes[0] : ("", []);
            example[StudentColumn.Class] = new SheetCell(group);
            example[StudentColumn.Section] = new SheetCell(sections.Count > 0 ? sections[0] : "");
            Fill(sheet, 2, columns, example);
            sheet.Range(2, 1, 2, columns.Count).Style.Font.Italic = true;
        }

        for (var i = 0; i < rows.Count; i++)
        {
            var cells = rows[i].Row.Cells.ToDictionary(cell => cell.Key, cell => cell.Value);
            cells[StudentColumn.WhatToFix] = new SheetCell(string.Join(" ", rows[i].Reasons));
            Fill(sheet, i + 2, columns, cells);
            sheet.Cell(i + 2, 1).Style.Alignment.WrapText = true;
        }

        AddNotes(book, choices.FeesStart);

        try
        {
            // Made in memory first, so that a file already there is not spoilt if something goes wrong.
            using var made = new MemoryStream();
            book.SaveAs(made);
            File.WriteAllBytes(path, made.ToArray());
            return Result.Success();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return Result.Failure(new AppError(AppErrorKind.Outside, CannotSave));
        }
    }

    public Result<StudentFile> Read(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        byte[] content;

        try
        {
            // Shared, because Excel may still have the file open. Then the last saved version is read.
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

            if (file.Length > LargestFile)
            {
                return Refuse("This file is too large. Use the app's own sheet, and at most 10,000 students in one file.");
            }

            content = new byte[file.Length];
            file.ReadExactly(content);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return Refuse(IsLocked);
        }

        if (content.Length == 0)
        {
            return Refuse(IsEmpty);
        }

        if (Unsafe(content) is { } unsafeFile)
        {
            return Refuse(unsafeFile);
        }

        try
        {
            using var book = new XLWorkbook(new MemoryStream(content));
            return ReadBook(book, Path.GetFileName(path), Convert.ToHexStringLower(SHA256.HashData(content)));
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // A damaged file, or one made by another program, can fail in many ways.
            return Refuse(NotReadable);
        }
    }

    private static Result<StudentFile> ReadBook(XLWorkbook book, string name, string hash)
    {
        var sheet = book.Worksheets.FirstOrDefault(one => one.Name == SheetName)
            ?? book.Worksheets.First(one => one.Visibility == XLWorksheetVisibility.Visible);
        var lastColumn = Math.Min(sheet.LastColumnUsed(XLCellsUsedOptions.Contents)?.ColumnNumber() ?? 0, MostColumns);
        var lastRow = sheet.LastRowUsed(XLCellsUsedOptions.Contents)?.RowNumber() ?? 0;

        if (lastRow == 0)
        {
            return Refuse(IsEmpty);
        }

        var known = StudentColumns.All.Prepend(StudentColumns.WhatToFix)
            .ToDictionary(info => NameMatcher.NameKey(info.Heading), info => info.Column);
        var columns = new Dictionary<StudentColumn, int>();
        var notUsed = new List<string>();

        for (var i = 1; i <= lastColumn; i++)
        {
            var heading = TextCleaner.Clean(Cell(sheet.Cell(1, i))?.Text).TrimEnd('*').TrimEnd();

            if (heading.Length == 0)
            {
                continue;
            }

            if (!known.TryGetValue(NameMatcher.NameKey(heading), out var column))
            {
                notUsed.Add(heading);
            }
            else if (!columns.TryAdd(column, i))
            {
                return Refuse($"The heading \"{heading}\" is in the first row twice. Keep only one of them.");
            }
        }

        var missing = StudentColumns.All.Where(info => !columns.ContainsKey(info.Column)).Select(info => info.Heading).ToList();

        if (missing.Count > 0)
        {
            return Refuse(
                missing.Count > StudentColumns.All.Count / 2
                    ? "This is not the app's sheet. Download the sheet in step 1, and copy the students into it."
                    : $"These headings are missing from the first row: {string.Join(", ", missing)}. Use the sheet from step 1.");
        }

        columns.Remove(StudentColumn.WhatToFix);
        var rows = new List<SheetRow>();

        foreach (var row in sheet.RowsUsed(XLCellsUsedOptions.Contents).Where(row => row.RowNumber() > 1))
        {
            var cells = new Dictionary<StudentColumn, SheetCell>();

            foreach (var (column, at) in columns)
            {
                if (Cell(row.Cell(at)) is { } cell && TextCleaner.Clean(cell.Text).Length > 0)
                {
                    cells[column] = cell;
                }
            }

            var isExample = cells.TryGetValue(StudentColumn.AdmissionNo, out var number)
                && NameMatcher.SameName(number.Text, StudentColumns.ExampleNumber);

            if (cells.Count == 0 || isExample)
            {
                continue;
            }

            if (rows.Count == MostRows)
            {
                return Refuse($"This file has more than {IndianFormat.Count(MostRows)} students. Split it into two files.");
            }

            rows.Add(new SheetRow(row.RowNumber(), cells));
        }

        return rows.Count == 0
            ? Refuse(IsEmpty)
            : Result.Success(new StudentFile(name, hash, rows, notUsed));
    }

    // The value that Excel saved. A formula is never worked out here, and never kept.
    private static SheetCell? Cell(IXLCell cell)
    {
        var value = cell.HasFormula ? cell.CachedValue : cell.Value;

        if (value.IsBlank)
        {
            // Excel always saves what a formula gave. Another program may not, and then it is not an empty cell.
            return cell.HasFormula ? new SheetCell("no value", CellKind.Failed) : null;
        }

        if (value.IsError)
        {
            return new SheetCell(value.ToString(CultureInfo.InvariantCulture), CellKind.Failed);
        }

        if (value.IsDateTime)
        {
            return new SheetCell(value.GetDateTime().ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture), CellKind.Date);
        }

        if (value.IsTimeSpan)
        {
            return new SheetCell(value.GetTimeSpan().ToString(TimeForm, CultureInfo.InvariantCulture), CellKind.Date);
        }

        return new SheetCell(value.IsNumber ? Number(cell, value.GetNumber()) : value.ToString(CultureInfo.InvariantCulture));
    }

    // 1.23457E+11 comes back from a CSV file as 123457000000. Its last digits are lost, so it is told in the
    // short form. A whole phone number that Excel only shows that way still has all its digits.
    // Excel keeps 15 digits, so a longer number has lost some too and is told in the same way.
    private static string Number(IXLCell cell, double number)
    {
        var format = cell.Style.NumberFormat;
        var isShort = format.NumberFormatId is 11 or 48 || format.Format.Contains("E+", StringComparison.OrdinalIgnoreCase);

        return Math.Abs(number) >= 1e15 || (isShort && number != 0 && number % 1000 == 0)
            ? number.ToString("0.##############E+00", CultureInfo.InvariantCulture)
            : number == Math.Floor(number)
                ? number.ToString("0", CultureInfo.InvariantCulture)
                : number.ToString("R", CultureInfo.InvariantCulture);
    }

    // Looked at before anything in the file is opened. Returns why it is refused, or null.
    private static string? Unsafe(byte[] content)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(content), ZipArchiveMode.Read);
            var room = LargestUnpacked;
            var buffer = new byte[81920];

            foreach (var part in zip.Entries)
            {
                if (part.Name.Equals("vbaProject.bin", StringComparison.OrdinalIgnoreCase)
                    || part.FullName.Contains("macrosheets/", StringComparison.OrdinalIgnoreCase))
                {
                    return HasMacros;
                }

                // Counted while unpacking, because the size that is written in the file can be false.
                using var unpacked = part.Open();

                for (int read; (read = unpacked.Read(buffer)) > 0;)
                {
                    room -= read;

                    if (room < 0)
                    {
                        return NotReadable;
                    }
                }
            }

            return zip.GetEntry("[Content_Types].xml") is null ? NotReadable : null;
        }
        catch (Exception error) when (error is InvalidDataException or IOException or NotSupportedException)
        {
            // An old .xls file and one with a password are not zip files.
            return NotReadable;
        }
    }

    private static void Fill(
        IXLWorksheet sheet, int row, List<StudentColumnInfo> columns, Dictionary<StudentColumn, SheetCell> cells)
    {
        for (var i = 0; i < columns.Count; i++)
        {
            if (!cells.TryGetValue(columns[i].Column, out var value) || value.Text.Length == 0)
            {
                continue;
            }

            var cell = sheet.Cell(row, i + 1);

            // What Excel spoilt stays so, never as plain text. It is then told again when the file comes back.
            if (value.Kind == CellKind.Date
                && DateTime.TryParseExact(value.Text, "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
                && day.Year >= 1900)
            {
                cell.Value = day;
                cell.Style.NumberFormat.Format = "dd/mm/yyyy";
                continue;
            }

            if (value.Kind == CellKind.Date
                && TimeSpan.TryParseExact(value.Text, TimeForm, CultureInfo.InvariantCulture, out var time))
            {
                cell.Value = time;
                cell.Style.NumberFormat.Format = "hh:mm:ss";
                continue;
            }

            if (value.Kind != CellKind.Text)
            {
                cell.Value = XLError.NoValueAvailable;
                continue;
            }

            // Text is never a formula, also if it starts with =, +, - or @ (RULE-20).
            cell.SetValue(Writable(value.Text));
            cell.Style.IncludeQuotePrefix = value.Text[0] is '=' or '+' or '-' or '@';
        }
    }

    // Without the signs that a file cannot hold. A letter of two parts, such as an emoji, is kept: what is
    // wrong with a name must still be there when the file comes back.
    private static string Writable(string text) => string.Concat(text.EnumerateRunes()
        .Where(rune => rune != Rune.ReplacementChar && (!rune.IsBmp || XmlConvert.IsXmlChar((char)rune.Value))));

    private static void AddLists(
        XLWorkbook book, IXLWorksheet sheet, List<StudentColumnInfo> columns, SheetChoices choices, int last)
    {
        var lists = book.AddWorksheet(ListName);
        lists.Visibility = XLWorksheetVisibility.Hidden;
        Offer(StudentColumn.Class, choices.Classes.Select(one => one.Class));
        Offer(StudentColumn.Gender, Enum.GetNames<Gender>());
        Offer(
            StudentColumn.Section,
            choices.Classes.SelectMany(one => one.Sections).Distinct().Order(StringComparer.OrdinalIgnoreCase));

        void Offer(StudentColumn column, IEnumerable<string> values)
        {
            var words = values.ToList();

            if (words.Count == 0)
            {
                return;
            }

            var at = (int)column;
            lists.Column(at).Style.NumberFormat.Format = TextFormat;

            for (var i = 0; i < words.Count; i++)
            {
                lists.Cell(i + 1, at).SetValue(words[i]);
            }

            var index = columns.FindIndex(info => info.Column == column) + 1;
            var rule = sheet.Range(2, index, last, index).CreateDataValidation();
            rule.List(lists.Range(1, at, words.Count, at), true);
            rule.ErrorTitle = StudentColumns.Info(column).Heading;
            rule.ErrorMessage = "Choose one from the list.";
        }
    }

    // The same words that are shown at the headings, on a page to read or print.
    private static void AddNotes(XLWorkbook book, DateOnly? feesStart)
    {
        var notes = book.AddWorksheet("How to fill it in");
        notes.Column(1).Width = 24;
        notes.Column(2).Width = 100;
        notes.Column(2).Style.Alignment.WrapText = true;
        var at = 1;
        Say("One row for each student", "Columns with * must be filled in, and one parent or guardian with a phone number. The rest may be left empty.");
        Say("The example row", $"The row with the admission number {StudentColumns.ExampleNumber} is never imported. You can delete it.");
        Say("Headings", "Do not change the headings in the first row. The columns may be in another order.");

        foreach (var info in StudentColumns.All)
        {
            Say(info.MustFill ? $"{info.Heading} *" : info.Heading, Help(info, feesStart));
        }

        void Say(string what, string how)
        {
            notes.Cell(at, 1).SetValue(what).Style.Font.Bold = true;
            notes.Cell(at, 2).SetValue(how);
            at++;
        }
    }

    private static string Help(StudentColumnInfo info, DateOnly? feesStart)
    {
        if (info.Column != StudentColumn.PreviousDues)
        {
            return info.Help;
        }

        // RULE-26 and DEC-32.
        var month = feesStart is { } start
            ? $"{start.ToString("MMMM yyyy", CultureInfo.InvariantCulture)}, the \"Fees start from\" month"
            : "the \"Fees start from\" month";
        return $"Everything the student had not paid before {month}, in one amount. Fees from that month on are added by the app. {info.Help}";
    }

    private static double Width(StudentColumn column) => column switch
    {
        StudentColumn.WhatToFix => 60,
        StudentColumn.Address => 36,
        StudentColumn.FullName or StudentColumn.NameHindi or StudentColumn.FatherName or StudentColumn.MotherName
            or StudentColumn.GuardianName or StudentColumn.Class or StudentColumn.PreviousSchool => 24,
        _ => 17,
    };

    private static Result<StudentFile> Refuse(string message) =>
        Result.Failure<StudentFile>(new AppError(AppErrorKind.Input, message));
}
