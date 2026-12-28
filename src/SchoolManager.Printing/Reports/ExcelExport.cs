using System.Text;
using System.Xml;
using ClosedXML.Excel;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Reports;
using SchoolManager.Domain.Amounts;
using SchoolManager.Printing.Common;

namespace SchoolManager.Printing.Reports;

/// <summary>One column of an Excel file.</summary>
/// <param name="Value">A string, a whole number, a date or <see cref="Money"/>. Null leaves the cell empty.</param>
public sealed record ExcelColumn<T>(string Heading, double Width, Func<T, object?> Value);

/// <summary>
/// Saves any list as an Excel file. Text stays text, also if it starts with =, +, - or @, so Excel never runs
/// it as a formula (RULE-20). Dates and amounts are real ones, so that they can be sorted and added up.
/// </summary>
public static class ExcelExport
{
    public const string CannotSave = "The file could not be saved. If it is open in Excel, close it there, then try again.";

    internal const string TextFormat = "@";
    private const string DateFormat = "dd mmm yyyy";

    // Commas as in ₹12,34,567. Excel allows two conditions, and a smaller or negative amount takes the last part.
    private const string RupeeFormat = "[>=10000000]\"₹\"##\\,##\\,##\\,##0{0};[>=100000]\"₹\"##\\,##\\,##0{0};\"₹\"#,##0{0}";

    public static Result Save<T>(string path, string sheet, IReadOnlyList<ExcelColumn<T>> columns, IEnumerable<T> rows,
        bool practice = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(rows);
        using var book = new XLWorkbook();
        var page = book.AddWorksheet(sheet);

        for (var i = 0; i < columns.Count; i++)
        {
            page.Column(i + 1).Width = columns[i].Width;
            Heading(page.Cell(1, i + 1), columns[i].Heading);
        }

        var at = 2;

        foreach (var row in rows)
        {
            for (var i = 0; i < columns.Count; i++)
            {
                Put(page.Cell(at, i + 1), columns[i].Value(row));
            }

            at++;
        }

        Finish(page, 1, at - 1, columns.Count);
        Mark(page, practice);
        return Save(book, path);
    }

    /// <summary>
    /// A report, with the same rows and totals as on paper. What it is stands above the headings, and the sums
    /// and notes stand under the table.
    /// </summary>
    public static Result Save(string path, ReportTable table, bool practice = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(table);
        const int Headings = 5;
        using var book = new XLWorkbook();
        var page = book.AddWorksheet(table.Title);
        Put(page.Cell(1, 1), practice ? $"{PrintTheme.Practice}: {table.Head.School}" : table.Head.School);
        Mark(page, practice);
        Put(page.Cell(2, 1), $"{table.Title}, {table.About}");
        Put(page.Cell(3, 1), $"Made on {IndianFormat.Date(table.Head.Today)}");
        page.Range(1, 1, 2, 1).Style.Font.Bold = true;

        for (var i = 0; i < table.Columns.Count; i++)
        {
            // A share of the page, as about so many letters.
            page.Column(i + 1).Width = table.Columns[i].Tight ? 4 + table.Columns[i].Width : Math.Max(12, table.Columns[i].Width + 6);
            Heading(page.Cell(Headings, i + 1), table.Columns[i].Heading);
        }

        var at = Headings;

        foreach (var row in table.Rows)
        {
            at++;
            Row(page, at, row.Cells);
        }

        Finish(page, Headings, at, table.Columns.Count);

        if (table.Rows.Count == 0)
        {
            Put(page.Cell(++at, 1), ReportTable.NoRows);
        }

        if (table.Totals.Count > 0)
        {
            Row(page, ++at, table.Totals);
            page.Range(at, 1, at, table.Columns.Count).Style.Font.Bold = true;
        }

        at++;

        foreach (var sum in table.Sums)
        {
            Row(page, ++at, [sum.Label, sum.Amount]);
        }

        foreach (var note in table.Notes)
        {
            Put(page.Cell(++at, 1), note);
        }

        return Save(book, path);
    }

    private static void Row(IXLWorksheet page, int at, IReadOnlyList<object?> cells)
    {
        for (var i = 0; i < cells.Count; i++)
        {
            Put(page.Cell(at, i + 1), cells[i]);
        }
    }

    private static void Heading(IXLCell cell, string text)
    {
        cell.SetValue(text);
        cell.Style.Font.Bold = true;
        cell.Style.Fill.BackgroundColor = XLColor.LightGray;
    }

    // On every printed page of the sheet (RULE-43).
    private static void Mark(IXLWorksheet page, bool practice)
    {
        if (practice)
        {
            page.PageSetup.Header.Center.AddText(PrintTheme.Practice);
        }
    }

    private static void Finish(IXLWorksheet page, int headings, int last, int columns)
    {
        page.SheetView.FreezeRows(headings);
        page.Range(headings, 1, last, columns).SetAutoFilter();
        page.PageSetup.PaperSize = XLPaperSize.A4Paper;
        page.PageSetup.PageOrientation = columns > TableReport.MostUpright ? XLPageOrientation.Landscape : XLPageOrientation.Portrait;
        page.PageSetup.FitToPages(1, 0);
        page.PageSetup.SetRowsToRepeatAtTop(headings, headings);
    }

    /// <summary>Made in memory first, so that a file already there is not spoilt if something goes wrong.</summary>
    internal static Result Save(XLWorkbook book, string path)
    {
        try
        {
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

    internal static void Put(IXLCell cell, string text)
    {
        if (text.Length == 0)
        {
            return;
        }

        cell.Style.NumberFormat.Format = TextFormat;
        cell.SetValue(Writable(text));
        cell.Style.IncludeQuotePrefix = text[0] is '=' or '+' or '-' or '@';
    }

    private static void Put(IXLCell cell, object? value)
    {
        switch (value)
        {
            case null:
                break;

            case string text:
                Put(cell, text);
                break;

            case int or long:
                cell.Value = Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture);
                break;

            case DateOnly day:
                cell.Value = day.ToDateTime(TimeOnly.MinValue);
                cell.Style.NumberFormat.Format = DateFormat;
                break;

            case Money amount:
                cell.Value = amount.Paise / 100m;
                cell.Style.NumberFormat.Format = string.Format(
                    System.Globalization.CultureInfo.InvariantCulture, RupeeFormat, amount.Paise % Money.PaisePerRupee == 0 ? "" : ".00");
                break;

            default:
                throw new ArgumentException($"A cell cannot hold a {value.GetType().Name}.", nameof(value));
        }
    }

    // Without the signs that a file cannot hold. A letter of two parts, such as an emoji, is kept: what is
    // wrong with a name must still be there when the file comes back.
    private static string Writable(string text) => string.Concat(text.EnumerateRunes()
        .Where(rune => rune != Rune.ReplacementChar && (!rune.IsBmp || XmlConvert.IsXmlChar((char)rune.Value))));
}

/// <summary>The phone list of UI-15 for WhatsApp or SMS tools (RULE-15).</summary>
public sealed class PhoneListFile(bool practice = false) : IPhoneListFile
{
    private static readonly ExcelColumn<UnpaidStudent>[] Columns =
    [
        new("Student", 28, student => student.Name),
        new("Name in Hindi", 24, student => student.NameHindi),
        new("Class", 22, student => student.ClassName),
        new("Admission no.", 15, student => student.AdmissionNo),
        new("Parent", 28, student => student.Parent),
        new("Phone", 15, student => student.Phone),
        new("Oldest due date", 16, student => student.OldestDue),
        new("Days late", 11, student => student.DaysLate),
        new("Total due", 14, student => student.Total),
        new("Left school on", 16, student => student.LeftOn),
    ];

    public Result Save(UnpaidChoice students, string path)
    {
        ArgumentNullException.ThrowIfNull(students);

        return ExcelExport.Save(path, "Unpaid fees", Columns, students.Rows, practice);
    }
}
