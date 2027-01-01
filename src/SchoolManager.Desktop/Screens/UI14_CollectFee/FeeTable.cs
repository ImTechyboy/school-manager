using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using SchoolManager.Application.Fees;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI14_CollectFee;

/// <summary>
/// The fee table of UI-14: a row for each due date with its fees under it. It is as high as its rows, and
/// the page scrolls. The keyboard stops here only while the principal changes a split.
/// </summary>
public sealed class FeeTable : Border
{
    private const double RowHeight = 31;
    private const double BoxRowHeight = 46;

    private static readonly (string Heading, double Width)[] Columns =
        [("Fee", 0), ("Due", 95), ("Auto-allocated", 125), ("Remaining", 100), ("Status", 140)];

    private readonly Grid _rows = new();

    // The pills of the last column, which a narrow page hides (Issue 253).
    private readonly List<FrameworkElement> _statusParts = [];
    private bool _statusShown = true;
    private readonly List<(MoneyBox Box, PaymentLine Line)> _boxes = [];

    // Writes new amounts into the rows that are there, so a box keeps the cursor while its amount is typed.
    private readonly List<Action<IReadOnlyList<PaymentLine>, DateOnly>> _writers = [];
    private List<(long? Charge, DateOnly DueOn, string Fee, string Period, bool HasBox)> _built = [];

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

    /// <summary>
    /// The Status column. A window of half a screen hides it first: the fee, the due date and the amounts are what the clerk works with, and the
    /// status is in the fee list of the student (Issue 253).
    /// </summary>
    public bool StatusShown
    {
        get => _statusShown;
        set
        {
            if (_statusShown == value)
            {
                return;
            }

            _statusShown = value;
            _rows.ColumnDefinitions[^1].Width = value ? new GridLength(Columns[^1].Width) : new GridLength(0);

            foreach (var part in _statusParts)
            {
                part.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            }
        }
    }

    /// <summary>Something else was typed in one of the boxes.</summary>
    public event EventHandler? Typed;

    public IReadOnlyList<MoneyBox> Boxes => [.. _boxes.Select(row => row.Box)];

    /// <summary>What is in the boxes, by charge. Null for a box that cannot be read.</summary>
    public IReadOnlyDictionary<long, Money?> Amounts => _boxes.ToDictionary(row => row.Line.ChargeId!.Value, row => row.Box.Amount);

    /// <param name="boxes">The charges whose amount is a box. A new box starts with the amount of its line.</param>
    public void Show(IReadOnlyList<PaymentLine> lines, DateOnly on, IReadOnlyList<long>? boxes = null)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var shape = lines.Select(line => (line.ChargeId, line.DueOn, line.Fee, line.Period, IsBox(line, boxes))).ToList();

        if (_rows.Children.Count == 0 || !shape.SequenceEqual(_built))
        {
            Build(lines, boxes);
            _built = shape;
        }

        foreach (var write in _writers)
        {
            write(lines, on);
        }
    }

    private static bool IsBox(PaymentLine line, IReadOnlyList<long>? boxes) =>
        line.ChargeId is { } charge && boxes?.Contains(charge) == true;

    private void Build(IReadOnlyList<PaymentLine> lines, IReadOnlyList<long>? boxes)
    {
        _rows.Children.Clear();
        _rows.RowDefinitions.Clear();
        _statusParts.Clear();
        _writers.Clear();
        _boxes.Clear();
        Add(isHead: true, [.. Columns.Select(column => column.Heading)], null, null);

        // The lines of one due date stand together.
        foreach (var date in lines.Select((line, at) => (Line: line, At: at)).GroupBy(row => row.Line.DueOn))
        {
            Row(NameOf([.. date.Select(row => row.Line)]), [.. date.Select(row => row.At)], isHead: true, null);

            foreach (var (line, at) in date)
            {
                Row("    " + line.Fee, [at], isHead: false, IsBox(line, boxes) ? BoxFor(line) : null);
            }
        }
    }

    private MoneyBox BoxFor(PaymentLine line)
    {
        var box = new MoneyBox
        {
            Name = "SplitBox",
            MaxLength = 12,
            Amount = line.Amount,
            HorizontalContentAlignment = HorizontalAlignment.Right,
        }.With("InputBox");
        AutomationProperties.SetName(box, $"{line.Fee}, {line.Period}. Owed {IndianFormat.Rupees(line.Owed)}.");
        var typed = box.Text;
        box.GotKeyboardFocus += (_, _) => box.SelectAll();
        box.TextChanged += (_, _) =>
        {
            // The box also writes the same amount with and without commas. That is no change.
            var now = box.Amount is { } amount ? IndianFormat.Rupees(amount) : box.Text;

            if (now != typed)
            {
                typed = now;
                Typed?.Invoke(this, EventArgs.Empty);
            }
        };
        _boxes.Add((box, line));
        return box;
    }

    // Such as "December 2026". The fine has a period of its own, which says the same day again.
    private static string NameOf(List<PaymentLine> date)
    {
        var periods = date.Where(line => !line.IsLateFine).Select(line => line.Period).Distinct().ToList();

        return periods.Count > 0 ? string.Join(", ", periods) : date[0].Period;
    }

    /// <summary>The pill of a row, in the same words as on the student's Fees tab.</summary>
    public static (string Words, StatusKind Kind) Status(Money left, Money amount, DateOnly dueOn, DateOnly today) =>
        left <= Money.Zero ? ("Paid", StatusKind.Success)
        : amount > Money.Zero ? ("Part paid", StatusKind.Warning)
        : dueOn < today ? ("Overdue", StatusKind.Danger)
        : dueOn == today ? ("Due today", StatusKind.Info)
        : ("Not due yet", StatusKind.Info);

    /// <param name="at">The places of this row's lines in what is shown.</param>
    private void Row(string name, int[] at, bool isHead, MoneyBox? box)
    {
        var pill = new StatusPill { VerticalAlignment = VerticalAlignment.Center };
        var cells = Add(isHead, [name, string.Empty, string.Empty, string.Empty], pill, box);
        _writers.Add((lines, on) =>
        {
            var owed = Sum(at.Select(i => lines[i].Owed));
            var amount = Sum(at.Select(i => lines[i].Amount));
            var left = owed - amount;

            (pill.Content, pill.Kind) = Status(left, amount, lines[at[0]].DueOn, on);
            cells[1].Text = IndianFormat.Rupees(owed);
            cells[2].Text = IndianFormat.Rupees(amount);
            cells[3].Text = left < Money.Zero ? "-" : IndianFormat.Rupees(left);

            if (box is not null)
            {
                FieldLabel.SetHasError(box, box.Amount is null || left < Money.Zero);
            }
        });
    }

    private List<TextBlock> Add(bool isHead, string[] words, StatusPill? pill, MoneyBox? box)
    {
        var at = _rows.RowDefinitions.Count;
        var isHeading = at == 0;
        // The least height is the old height, and a long fee name wraps and makes its row higher.
        _rows.RowDefinitions.Add(new RowDefinition { MinHeight = box is null ? RowHeight : BoxRowHeight });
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

        var cells = new List<TextBlock>();

        for (var i = 0; i < words.Length; i++)
        {
            var isNumber = i is > 0 and < 4;
            var text = FormParts.Text(words[i], isHeading ? "TableHeading" : isNumber ? "Number" : "Body");
            text.TextWrapping = i == 0 ? TextWrapping.Wrap : TextWrapping.NoWrap;
            text.TextTrimming = i == 0 ? TextTrimming.None : TextTrimming.CharacterEllipsis;
            text.TextAlignment = isNumber ? TextAlignment.Right : TextAlignment.Left;
            text.ToolTip = i == 0 && !isHeading ? words[i].Trim() : null;

            if (isHead && !isHeading)
            {
                text.FontWeight = FontWeights.SemiBold;
            }

            text.VerticalAlignment = VerticalAlignment.Center;
            cells.Add(text);

            if (i != 2 || box is null)
            {
                Put(text, at, i);
            }
        }

        if (box is not null)
        {
            Put(box, at, 2);
            box.Margin = new Thickness(10, 0, 0, 0);
            box.VerticalAlignment = VerticalAlignment.Center;
        }

        if (pill is not null)
        {
            Put(pill, at, Columns.Length - 1);
        }

        return cells;
    }

    private void Put(FrameworkElement part, int row, int column)
    {
        part.Margin = new Thickness(column == Columns.Length - 1 ? 16 : 10, 0, 8, 0);
        Grid.SetRow(part, row);
        Grid.SetColumn(part, column);
        _rows.Children.Add(part);

        if (column == Columns.Length - 1)
        {
            _statusParts.Add(part);
            part.Visibility = _statusShown ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private static Money Sum(IEnumerable<Money> amounts) => amounts.Aggregate(Money.Zero, (sum, amount) => sum + amount);
}
