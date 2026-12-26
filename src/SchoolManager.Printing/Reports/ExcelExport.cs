using System.Text;
using System.Xml;
using ClosedXML.Excel;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Domain.Amounts;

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

    public static Result Save<T>(string path, string sheet, IReadOnlyList<ExcelColumn<T>> columns, IEnumerable<T> rows)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(rows);
        using var book = new XLWorkbook();
        var page = book.AddWorksheet(sheet);

        for (var i = 0; i < columns.Count; i++)
        {
            page.Column(i + 1).Width = columns[i].Width;
            var heading = page.Cell(1, i + 1);
            heading.SetValue(columns[i].Heading);
            heading.Style.Font.Bold = true;
            heading.Style.Fill.BackgroundColor = XLColor.LightGray;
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

        page.SheetView.FreezeRows(1);
        page.Range(1, 1, at - 1, columns.Count).SetAutoFilter();
        page.PageSetup.PaperSize = XLPaperSize.A4Paper;
        page.PageSetup.PageOrientation = columns.Count > 7 ? XLPageOrientation.Landscape : XLPageOrientation.Portrait;
        page.PageSetup.FitToPages(1, 0);
        page.PageSetup.SetRowsToRepeatAtTop(1, 1);
        return Save(book, path);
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
public sealed class PhoneListFile : IPhoneListFile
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

        return ExcelExport.Save(path, "Unpaid fees", Columns, students.Rows);
    }
}
