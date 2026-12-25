using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Fees;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI14_CollectFee;

/// <summary>
/// The fee table of UI-14: a row for each due date with its fees under it. It is as high as its rows, and
/// the page scrolls. It only shows, so the keyboard does not stop here.
/// </summary>
public sealed class FeeTable : Border
{
    private const double RowHeight = 31;

    private static readonly (string Heading, double Width)[] Columns =
        [("Fee", 0), ("Due", 95), ("Auto-allocated", 125), ("Remaining", 100), ("Status", 140)];

    private readonly Grid _rows = new();

    public FeeTable()
    {
        Name = "FeeTable";
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(8);
        Child = _rows;
        SetResourceReference(BackgroundProperty, "Surface");
        SetResourceReference(BorderBrushProperty, "Line");

        foreach (var (_, width) in Columns)
        {
            _rows.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = width == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(width),
            });
        }
    }

    public void Show(IReadOnlyList<PaymentLine> lines, DateOnly on)
    {
        ArgumentNullException.ThrowIfNull(lines);
        _rows.Children.Clear();
        _rows.RowDefinitions.Clear();
        Add(isHead: true, [.. Columns.Select(column => column.Heading)], null);

        // The lines of one due date stand together.
        foreach (var date in lines.GroupBy(line => line.DueOn))
        {
            Row(NameOf(date), [.. date], on, isHead: true);

            foreach (var line in date)
            {
                Row("    " + line.Fee, [line], on, isHead: false);
            }
        }
    }

    // Such as "December 2026". The fine has a period of its own, which says the same day again.
    private static string NameOf(IGrouping<DateOnly, PaymentLine> date)
    {
        var periods = date.Where(line => !line.IsLateFine).Select(line => line.Period).Distinct().ToList();

        return periods.Count > 0 ? string.Join(", ", periods) : date.First().Period;
    }

    private void Row(string name, IReadOnlyList<PaymentLine> lines, DateOnly on, bool isHead)
    {
        var owed = Sum(lines.Select(line => line.Owed));
        var amount = Sum(lines.Select(line => line.Amount));
        var left = owed - amount;

        // The same words as on the student's Fees tab.
        var (word, kind) = left <= Money.Zero ? ("Paid", StatusKind.Success)
            : amount > Money.Zero ? ("Part paid", StatusKind.Warning)
            : lines[0].DueOn < on ? ("Overdue", StatusKind.Danger)
            : ("Not due yet", StatusKind.Info);
        Add(
            isHead,
            [name, IndianFormat.Rupees(owed), IndianFormat.Rupees(amount), IndianFormat.Rupees(left)],
            new StatusPill { Content = word, Kind = kind, VerticalAlignment = VerticalAlignment.Center });
    }

    private void Add(bool isHead, string[] words, StatusPill? pill)
    {
        var at = _rows.RowDefinitions.Count;
        var isHeading = at == 0;
        _rows.RowDefinitions.Add(new RowDefinition { Height = new GridLength(RowHeight) });
        var back = new Border { BorderThickness = new Thickness(0, isHeading ? 0 : 1, 0, 0) };
        back.SetResourceReference(BorderBrushProperty, "Line");

        if (isHeading)
        {
            back.CornerRadius = new CornerRadius(7, 7, 0, 0);
            back.SetResourceReference(BackgroundProperty, "SurfaceAlt");
        }

        Grid.SetRow(back, at);
        Grid.SetColumnSpan(back, Columns.Length);
        _rows.Children.Add(back);

        for (var i = 0; i < words.Length; i++)
        {
            var isNumber = i is > 0 and < 4;
            var text = FormParts.Text(words[i], isHeading ? "TableHeading" : isNumber ? "Number" : "Body");
            text.TextWrapping = TextWrapping.NoWrap;
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            text.TextAlignment = isNumber ? TextAlignment.Right : TextAlignment.Left;
            text.ToolTip = i == 0 && !isHeading ? words[i].Trim() : null;

            if (isHead && !isHeading)
            {
                text.FontWeight = FontWeights.SemiBold;
            }

            Put(text, at, i);
        }

        if (pill is not null)
        {
            Put(pill, at, Columns.Length - 1);
        }
    }

    private void Put(FrameworkElement part, int row, int column)
    {
        part.Margin = new Thickness(column == Columns.Length - 1 ? 16 : 10, 0, 8, 0);
        Grid.SetRow(part, row);
        Grid.SetColumn(part, column);
        _rows.Children.Add(part);
    }

    private static Money Sum(IEnumerable<Money> amounts) => amounts.Aggregate(Money.Zero, (sum, amount) => sum + amount);
}
