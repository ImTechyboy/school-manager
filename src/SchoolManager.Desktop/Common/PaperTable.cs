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
    private readonly StackPanel _top = new() { Margin = new Thickness(16, 12, 16, 8) };
    private readonly Border _headings = new() { BorderThickness = new Thickness(0, 1, 0, 1), Margin = new Thickness(16, 0, 32, 0) };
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
        _headings.Child = new PaperCells { DataContext = PaperLine.Headings(table.Columns) };
        List<PaperLine> lines = [.. table.Rows.Select(row => PaperLine.Row(table.Columns, row.Cells))];

        if (table.Rows.Count == 0)
        {
            lines.Add(PaperLine.Words(ReportTable.NoRows));
        }

        if (table.Totals.Count > 0)
        {
            lines.Add(PaperLine.Row(table.Columns, table.Totals, isStrong: true));
        }

        lines.AddRange(table.Sums.Select(sum => PaperLine.Words($"{sum.Label}: {IndianFormat.Rupees(sum.Amount)}")));
        lines.AddRange(table.Notes.Select(PaperLine.Words));
        _lines.ItemsSource = lines;
    }

    internal static TextBlock Ink(TextBlock words)
    {
        words.SetResourceReference(TextBlock.ForegroundProperty, "PaperText");
        return words;
    }
}

/// <param name="Columns">Null for a line of words across the page.</param>
internal sealed record PaperLine(IReadOnlyList<ReportColumn>? Columns, IReadOnlyList<string> Cells, bool IsStrong)
{
    public static PaperLine Headings(IReadOnlyList<ReportColumn> columns) =>
        new(columns, [.. columns.Select(column => column.Heading)], true);

    public static PaperLine Row(IReadOnlyList<ReportColumn> columns, IReadOnlyList<object?> cells, bool isStrong = false) =>
        new(columns, [.. cells.Select(ReportTable.Words)], isStrong);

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
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(column?.Width ?? 1, GridUnitType.Star) });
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
