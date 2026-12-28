using System.Globalization;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Application.Reports;

/// <summary>One column of a report or a printed list.</summary>
/// <param name="Width">Its share of the page.</param>
/// <param name="IsNumber">Numbers and money stand at the right.</param>
/// <param name="Adds">The sum of the column stands under it.</param>
public sealed record ReportColumn(string Heading, double Width, bool IsNumber = false, bool Adds = false, bool Tight = false);

/// <param name="Cells">One for each column: text, a whole number, a date, <see cref="Money"/>, or null for nothing.</param>
/// <param name="Counts">False for a row that is not in the totals, such as a cancelled receipt.</param>
public sealed record ReportRow(IReadOnlyList<object?> Cells, bool Counts = true);

/// <summary>One more line under the table, such as the money received in cash.</summary>
public sealed record ReportSum(string Label, Money Amount);

/// <summary>What stands above every report.</summary>
public sealed record ReportHead(string School, DateOnly Today);

/// <summary>
/// A finished report. The screen, the paper, the PDF and the Excel file are all made from this one table, so
/// they always have the same rows and totals.
/// </summary>
/// <param name="About">What was asked for, such as the period or the class.</param>
/// <param name="Needed">Checked again when it is printed or saved.</param>
public sealed record ReportTable(
    string Title, string About, ReportHead Head, IReadOnlyList<ReportColumn> Columns, IReadOnlyList<ReportRow> Rows,
    Permission Needed)
{
    public const string NoRows = "Nothing to show.";

    private IReadOnlyList<object?>? _totals;

    public IReadOnlyList<ReportSum> Sums { get; init; } = [];

    /// <summary>Short sentences at the end.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    /// <summary>One for each column, or empty if the report adds up nothing.</summary>
    public IReadOnlyList<object?> Totals => _totals ??= Rows.Count > 0 && Columns.Any(column => column.Adds)
        ? [.. Columns.Select((column, at) => Total(column, at))]
        : [];

    // The word "Total" stands in the first column of words that adds nothing. A number column is too narrow for it (the Roll column of
    // the register of one section), and is used only when there is no other.
    private int WordAt => Columns.Select((column, at) => (column, at)).Where(pair => !pair.column.Adds && !pair.column.IsNumber)
        .Select(pair => (int?)pair.at).FirstOrDefault() ?? 0;

    /// <summary>What a person reads in a cell. The Excel file has real dates and amounts instead.</summary>
    public static string Words(object? cell) => cell switch
    {
        null => string.Empty,
        Money amount => IndianFormat.Rupees(amount),
        DateOnly day => IndianFormat.Date(day),
        int or long => IndianFormat.Count(Convert.ToInt64(cell, CultureInfo.InvariantCulture)),
        _ => (string)cell,
    };

    private object? Total(ReportColumn column, int at)
    {
        if (!column.Adds)
        {
            return at == WordAt ? "Total" : null;
        }

        var cells = Rows.Where(row => row.Counts).Select(row => row.Cells[at]).Where(cell => cell is not null).ToList();

        // A column with nothing in any row has no total: a "0" would not say whether it means money.
        if (Rows.All(row => row.Cells[at] is null))
        {
            return null;
        }

        // A column holds either money or whole numbers. The rows that do not count still tell which.
        return Rows.Any(row => row.Cells[at] is Money)
            ? cells.Aggregate(Money.Zero, (sum, cell) => sum + (Money)cell!)
            : cells.Sum(cell => Convert.ToInt64(cell, CultureInfo.InvariantCulture));
    }
}
