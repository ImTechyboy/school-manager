using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using SchoolManager.Application.Reports;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Common;

/// <summary>
/// A report on the screen, black on white in both themes as on paper. The headings stay in view, and only the
/// lines in view are drawn, so 3,000 rows are quick.
/// </summary>
public sealed class PaperTable : DockPanel
{
    private const double WidestWord = 110;
    private const int Measured = 40;

    // The margins of a cell, and a pixel for rounding.
    private const double Beside = 9;

    // A narrow column, such as a day of a register, has less space beside its words.
    internal const double Narrow = 3;

    private readonly StackPanel _top = new() { Margin = new Thickness(16, 12, 16, 8) };
    private readonly Border _headings = new() { BorderThickness = new Thickness(0, 1, 0, 1), Margin = new Thickness(16, 0, 28, 0) };
    private readonly ListBox _lines = new ListBox { Name = "PaperLines", Margin = new Thickness(13, 0, 13, 12) }.With("PaperList");

    public PaperTable()
    {
        SetDock(_top, Dock.Top);
        SetDock(_headings, Dock.Top);
        _headings.SetResourceReference(Border.BorderBrushProperty, "PaperText");
        _lines.ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(PaperCells)) };
        AutomationProperties.SetName(_lines, "Report");
        Children.Add(_top);
        Children.Add(_headings);
        Children.Add(_lines);
    }

    /// <summary>
    /// The width the report needs for every column to have its least (amounts, dates and receipt numbers in one piece), with the margins of the paper.
    /// Zero before the first report. A window with less room keeps the paper at this width and scrolls it sideways in its own frame.
    /// </summary>
    public double Needed { get; private set; }

    // The margins of the headings and of the lines, the border of the list and the bar beside it.
    private const double Chrome = 100;

    /// <summary>The report on show, or null before the first one.</summary>
    public ReportTable? Table { get; private set; }

    public void Show(ReportTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        Table = table;
        _top.Children.Clear();
        _top.Children.Add(Ink(FormParts.Text(table.Head.School, "SectionTitle")));
        _top.Children.Add(Ink(FormParts.Text($"{table.Title}, {table.About}")));
        var headings = table.Columns.Select(column => column.Heading).ToList();
        var rows = table.Rows.Select(row => row.Cells.Select(ReportTable.Words).ToList()).ToList();
        var totals = table.Totals.Select(ReportTable.Words).ToList();
        var columns = Columns(table.Columns, headings, rows, totals);
        Needed = columns.Sum(column => column.Least) + Chrome;
        _headings.Child = new PaperCells { DataContext = new PaperLine(columns, headings, true) };
        List<PaperLine> lines = [.. rows.Select(cells => new PaperLine(columns, cells, false))];

        if (table.Rows.Count == 0)
        {
            lines.Add(PaperLine.Words(ReportTable.NoRows));
        }

        if (totals.Count > 0)
        {
            lines.Add(new PaperLine(columns, totals, true));
        }

        lines.AddRange(table.Sums.Select(sum => PaperLine.Words($"{sum.Label}: {IndianFormat.Rupees(sum.Amount)}")));
        lines.AddRange(table.Notes.Select(PaperLine.Words));
        _lines.ItemsSource = lines;
    }

    // A column has room for its longest word, so that a receipt number, a phone or an amount stays in one piece.
    private static List<PaperColumn> Columns(
        IReadOnlyList<ReportColumn> columns, IReadOnlyList<string> headings, IReadOnlyList<List<string>> rows,
        IReadOnlyList<string> totals)
    {
        return [.. columns.Select((column, at) =>
        {
            // Numbers, and what is read as one, such as a receipt number or a phone. The line of totals does not
            // count: its "Total" stands under a column of dates or numbers.
            var whole = column.IsNumber
                || (rows.Count > 0 && rows.All(cells => cells[at].Length == 0 || cells[at].Any(char.IsAsciiDigit)));
            var beside = column.Tight ? Narrow : Beside;
            var head = beside + Widest([headings[at]], "TableHeading", column.IsNumber);
            // The totals are in the bolder letters of the headings.
            var word = beside + Math.Max(
                Widest(rows.Select(cells => cells[at]), whole ? "TableHeading" : "Label", column.IsNumber),
                totals.Count > 0 ? Widest([totals[at]], "TableHeading", column.IsNumber) : 0);
            return new PaperColumn(
                column.Width, Math.Max(head, whole ? word : Math.Min(WidestWord, word)), head, column.IsNumber, whole) { Tight = column.Tight };
        })];
    }

    /// <summary>
    /// The least each column gets in this much room. When there is not room for all, the widest words give way
    /// first, and numbers stay whole. If even that is too much, every column gets narrower by the same part, so
    /// that none is pushed off the page.
    /// </summary>
    internal static double[] Fit(IReadOnlyList<PaperColumn> columns, double room)
    {
        var left = room - columns.Where(column => column.IsWhole).Sum(column => column.Least);
        var words = columns.Where(column => !column.IsWhole).Select(column => column.Least).Order().ToList();
        var most = double.PositiveInfinity;

        for (var at = 0; at < words.Count; at++)
        {
            var share = Math.Max(0, left) / (words.Count - at);

            if (words[at] > share)
            {
                most = share;
                break;
            }

            left -= words[at];
        }

        var least = columns.Select(column =>
            column.IsWhole ? column.Least : Math.Min(column.Least, Math.Max(most, column.Heading))).ToArray();
        var part = Math.Min(1, room / least.Sum());
        return [.. least.Select(width => width * part)];
    }

    // Measured in the app's own font. Only the longest few words are measured, so that 3,000 rows stay quick.
    private static double Widest(IEnumerable<string> cells, string style, bool isNumber)
    {
        var longest = cells.SelectMany(cell => cell.Split(' ')).Distinct().OrderByDescending(word => word.Length).Take(Measured);

        return longest.Select(word =>
        {
            var text = FormParts.Text(word, style);
            text.TextWrapping = TextWrapping.NoWrap;

            // Measured with the digits it is drawn with: in a number column a 1 is as wide as an 8.
            if (isNumber)
            {
                Typography.SetNumeralAlignment(text, FontNumeralAlignment.Tabular);
            }

            text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return Math.Ceiling(text.DesiredSize.Width);
        }).DefaultIfEmpty(0).Max();
    }

    internal static TextBlock Ink(TextBlock words)
    {
        words.SetResourceReference(TextBlock.ForegroundProperty, "PaperText");
        return words;
    }
}

/// <param name="Share">Its part of the room.</param>
/// <param name="Least">The room for its longest word, in pixels.</param>
/// <param name="Heading">The room for its heading.</param>
/// <param name="IsWhole">Numbers, which are not broken while the others can give way.</param>
internal sealed record PaperColumn(double Share, double Least, double Heading, bool IsNumber, bool IsWhole)
{
    public bool Tight { get; init; }
}

/// <param name="Columns">Null for a line of words across the page.</param>
internal sealed record PaperLine(IReadOnlyList<PaperColumn>? Columns, IReadOnlyList<string> Cells, bool IsStrong)
{
    public static PaperLine Words(string text) => new(null, [text], false);

    // What a screen reader says for the line.
    public override string ToString() => string.Join(", ", Cells.Where(cell => cell.Length > 0));
}

/// <summary>The cells of one line, as wide as on paper. It is filled again when the list uses it for another line.</summary>
internal sealed class PaperCells : Grid
{
    public PaperCells() => DataContextChanged += (_, _) => Fill();

    // How narrow the columns may be depends on the room there is.
    protected override Size MeasureOverride(Size constraint)
    {
        if (DataContext is PaperLine { Columns: { } columns } && !double.IsInfinity(constraint.Width)
            && ColumnDefinitions.Count == columns.Count)
        {
            var least = PaperTable.Fit(columns, constraint.Width);

            for (var at = 0; at < least.Length; at++)
            {
                if (Math.Abs(ColumnDefinitions[at].MinWidth - least[at]) > 0.5)
                {
                    ColumnDefinitions[at].MinWidth = least[at];
                }
            }
        }

        return base.MeasureOverride(constraint);
    }

    private void Fill()
    {
        Children.Clear();
        ColumnDefinitions.Clear();

        if (DataContext is not PaperLine line)
        {
            return;
        }

        for (var at = 0; at < line.Cells.Count; at++)
        {
            var column = line.Columns?[at];
            ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(column?.Share ?? 1, GridUnitType.Star),
            });
            var words = PaperTable.Ink(FormParts.Text(line.Cells[at], line.IsStrong ? "TableHeading" : "Label"));
            words.Margin = column?.Tight == true ? new Thickness(1, 3, 1, 3) : new Thickness(4, 3, 4, 3);

            if (column?.Tight == true)
            {
                words.TextAlignment = TextAlignment.Center;
            }

            if (column?.IsNumber == true)
            {
                words.TextAlignment = TextAlignment.Right;
                Typography.SetNumeralAlignment(words, FontNumeralAlignment.Tabular);
            }

            SetColumn(words, at);
            Children.Add(words);
        }
    }
}
