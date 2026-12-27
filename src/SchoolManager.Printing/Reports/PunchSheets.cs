using System.Globalization;
using ClosedXML.Excel;
using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;

namespace SchoolManager.Printing.Reports;

/// <summary>
/// Reads an Excel file of punches from an attendance machine into cells (TASK-059). It is as careful as the student sheet: the file
/// is looked at before it is opened, nothing in it is run, a formula is never worked out, and only values are read. Days and times
/// are written the same way for every file (2026-12-27, 08:05:03), so that nothing depends on the language of the computer.
/// </summary>
public sealed class PunchSheets : IPunchSheets
{
    public const int MostRows = 300_000;
    public const int MostColumns = 60;
    public const string TooManyRows = "This file has too many rows. Export one month at a time.";

    public Result<IReadOnlyList<string[]>> Read(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);

        if (StudentTemplate.Unsafe(content) is { } unsafeFile)
        {
            return Refuse(unsafeFile);
        }

        try
        {
            using var book = new XLWorkbook(new MemoryStream(content));
            var sheet = book.Worksheets.FirstOrDefault(one => one.Visibility == XLWorksheetVisibility.Visible && one.LastRowUsed(XLCellsUsedOptions.Contents) is not null);

            if (sheet is null)
            {
                return Refuse(PunchFileReader.NoRows);
            }

            var lastRow = sheet.LastRowUsed(XLCellsUsedOptions.Contents)!.RowNumber();
            var lastColumn = Math.Min(sheet.LastColumnUsed(XLCellsUsedOptions.Contents)?.ColumnNumber() ?? 1, MostColumns);

            if (lastRow > MostRows)
            {
                return Refuse(TooManyRows);
            }

            var rows = new List<string[]>(lastRow);

            foreach (var row in sheet.RowsUsed(XLCellsUsedOptions.Contents))
            {
                var cells = new string[lastColumn];

                for (var column = 1; column <= lastColumn; column++)
                {
                    cells[column - 1] = Text(row.Cell(column));
                }

                rows.Add(cells);
            }

            return Result.Success<IReadOnlyList<string[]>>(rows);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // A damaged file, or one made by another program, can fail in many ways.
            return Refuse(StudentTemplate.NotReadable);
        }
    }

    private static string Text(IXLCell cell)
    {
        var value = cell.HasFormula ? cell.CachedValue : cell.Value;

        if (value.IsBlank || value.IsError)
        {
            return string.Empty;
        }

        if (value.IsDateTime)
        {
            var moment = value.GetDateTime();

            return moment.Year < 1901 ? moment.ToString("HH:mm:ss", CultureInfo.InvariantCulture)
                : moment.TimeOfDay == TimeSpan.Zero ? moment.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : moment.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        }

        if (value.IsTimeSpan)
        {
            return value.GetTimeSpan().ToString("c", CultureInfo.InvariantCulture);
        }

        if (value.IsNumber)
        {
            var number = value.GetNumber();

            return number == Math.Floor(number) && Math.Abs(number) < 1e15
                ? number.ToString("0", CultureInfo.InvariantCulture)
                : number.ToString("R", CultureInfo.InvariantCulture);
        }

        return value.ToString(CultureInfo.InvariantCulture).Trim();
    }

    private static Result<IReadOnlyList<string[]>> Refuse(string message) =>
        Result.Failure<IReadOnlyList<string[]>>(new AppError(AppErrorKind.Input, message));
}
