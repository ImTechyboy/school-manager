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
    // The smallest window leaves this much for the columns.
    private const double SmallestRoom = 640;
    private const double WidestWord = 110;
    private const int Measured = 40;

    // The margins of a cell, and a pixel for rounding.
    private const double Beside = 9;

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
        var columns = Columns(table.Columns, headings, [.. rows, totals]);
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
        IReadOnlyList<ReportColumn> columns, IReadOnlyList<string> headings, IReadOnlyList<List<string>> lines)
    {
        // Numbers, and what is read as one, such as a receipt number or a phone.
        var whole = columns.Select((column, at) => column.IsNumber
            || lines.All(cells => cells.Count == 0 || cells[at].Length == 0 || cells[at].Any(char.IsAsciiDigit))).ToList();
        // A heading is never broken either.
        var heads = headings.Select(heading => Beside + Widest([heading], "TableHeading")).ToList();
        var least = columns.Select((_, at) =>
        {
            // The totals are in the bolder letters of the headings.
            var word = Beside + Widest(
                lines.Where(cells => cells.Count > 0).Select(cells => cells[at]), whole[at] ? "TableHeading" : "Label");
            return Math.Max(heads[at], whole[at] ? word : Math.Min(WidestWord, word));
        }).ToList();

        // When there is not room for all, the widest words give way first. Numbers never do.
        var room = SmallestRoom - least.Where((_, at) => whole[at]).Sum();
        var words = least.Where((_, at) => !whole[at]).Order().ToList();
        var most = double.PositiveInfinity;

        for (var at = 0; at < words.Count; at++)
        {
            var share = Math.Max(0, room) / (words.Count - at);

            if (words[at] > share)
            {
                most = share;
                break;
            }

            room -= words[at];
        }

        return [.. columns.Select((column, at) => new PaperColumn(
            column.Width, whole[at] ? least[at] : Math.Min(least[at], Math.Max(most, heads[at])), column.IsNumber))];
    }

    // Measured in the app's own font. Only the longest few words are measured, so that 3,000 rows stay quick.
    private static double Widest(IEnumerable<string> cells, string style)
    {
        var longest = cells.SelectMany(cell => cell.Split(' ')).Distinct().OrderByDescending(word => word.Length).Take(Measured);

        return longest.Select(word =>
        {
            var text = FormParts.Text(word, style);
            text.TextWrapping = TextWrapping.NoWrap;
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
/// <param name="Least">In pixels.</param>
internal sealed record PaperColumn(int Share, double Least, bool IsNumber);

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
                MinWidth = column?.Least ?? 0,
            });
            var words = PaperTable.Ink(FormParts.Text(line.Cells[at], line.IsStrong ? "TableHeading" : "Label"));
            words.Margin = new Thickness(4, 3, 4, 3);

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
