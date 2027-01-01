using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using SchoolManager.Application.Fees;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI18_Refund;

/// <summary>The lines of the receipt, each with a refund box and what happens to the fee.</summary>
public sealed class RefundTable : Border
{
    private const double Gap = 10;

    private static readonly (string Heading, double Width)[] Columns =
        [("Fee", 0), ("Paid", 112), ("Can be paid back", 130), ("Refund", 120), ("The fee is then", 170)];

    // In a narrow window the columns are narrower, the headings wrap, and the column of what was paid goes and the box of what happens to the fee moves under the line: the amount that can be paid back
    // and the refund box are what the principal works with (Issue 253, DEC-155).
    private static readonly double[] NarrowWidths = [0, 0, 110, 120, 0];

    private readonly Grid _rows = new();
    private readonly List<Row> _lines = [];
    private readonly List<FrameworkElement> _paidParts = [];
    private readonly List<(ComboBox Effect, int Row)> _effects = [];
    private FrameworkElement? _effectHeading;
    private bool _narrow;

    public RefundTable()
    {
        Name = "RefundTable";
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

    /// <summary>A window of half a screen: the column of what was paid is left out and the other columns are narrower.</summary>
    public bool Narrow
    {
        get => _narrow;
        set
        {
            if (_narrow == value)
            {
                return;
            }

            _narrow = value;

            ApplyNarrow();
        }
    }

    /// <summary>An amount or an effect is different now.</summary>
    public event EventHandler? Changed;

    /// <summary>The boxes that can be typed in, from the top.</summary>
    public IReadOnlyList<MoneyBox> Boxes => [.. _lines.Where(line => line.Box.IsEnabled).Select(line => line.Box)];

    /// <summary>What is given back. A box that is empty, zero or cannot be read is left out.</summary>
    public IReadOnlyList<RefundLine> Given =>
    [
        .. _lines.Where(line => line.Box.Amount > Money.Zero)
            .Select(line => new RefundLine(line.Of.ReceiptLineId, line.Box.Amount!.Value, line.Effect)),
    ];

    /// <summary>A fee is set to be owed again.</summary>
    public bool HasDueAgain => _lines.Any(line => line.Effect == RefundEffect.DueAgain);

    public bool HasText => _lines.Any(line => line.Box.Text.Length > 0);

    /// <summary>The first thing wrong in the boxes, or empty.</summary>
    public string Problem => _lines.Select(line => line.Problem).FirstOrDefault(problem => problem.Length > 0) ?? string.Empty;

    public void Show(IReadOnlyList<RefundableLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        _rows.Children.Clear();
        _rows.RowDefinitions.Clear();
        _lines.Clear();
        _paidParts.Clear();
        _effects.Clear();
        AddBack(isHeading: true);

        for (var i = 0; i < Columns.Length; i++)
        {
            var heading = FormParts.Text(Columns[i].Heading, "TableHeading");
            Put(heading, i, isNumber: i is > 0 and < 4);

            // A heading wraps in a narrow column instead of being cut.
            heading.TextWrapping = TextWrapping.Wrap;

            if (i == 1)
            {
                _paidParts.Add(heading);
            }
            else if (i == 4)
            {
                _effectHeading = heading;
            }
        }

        string? period = null;

        foreach (var line in lines)
        {
            if (line.Period != period)
            {
                period = line.Period;
                AddBack();
                var name = FormParts.Text(period);
                name.FontWeight = FontWeights.SemiBold;
                Put(name, 0);
                Grid.SetColumnSpan(name, Columns.Length);
            }

            Add(line);
        }

        ApplyNarrow();
        ShowErrors();
    }

    /// <summary>Somebody else gave money back meanwhile. What was typed stays.</summary>
    public void Update(IReadOnlyList<RefundableLine> lines)
    {
        foreach (var row in _lines)
        {
            if (lines.FirstOrDefault(line => line.ReceiptLineId == row.Of.ReceiptLineId) is { } now)
            {
                row.Of = now;
                row.Left.Text = IndianFormat.Rupees(now.Left);
            }
        }

        ShowErrors();
    }

    private void Add(RefundableLine line)
    {
        AddBack();
        Grid.SetRowSpan((UIElement)_rows.Children[^1], 2);
        var name = FormParts.Text(line.Fee);
        name.Margin = new Thickness(Gap + 12, 0, 8, 0);
        var left = FormParts.Text(IndianFormat.Rupees(line.Left), "Number");
        var box = new MoneyBox { Name = "RefundBox", MaxLength = 12, HorizontalContentAlignment = HorizontalAlignment.Right }.With("InputBox");
        var effect = FormParts.List(
            [new Pick<RefundEffect>(RefundEffect.FeeCancelled, "Fee cancelled"), new Pick<RefundEffect>(RefundEffect.DueAgain, "Due again")]);
        effect.Name = "Effect";
        effect.SelectedIndex = 0;
        box.IsEnabled = effect.IsEnabled = line.Left > Money.Zero;
        AutomationProperties.SetName(box, $"Refund of {line.Fee}, {line.Period}. Up to {IndianFormat.Rupees(line.Left)}.");
        AutomationProperties.SetName(effect, $"{line.Fee}, {line.Period} is then");
        var row = new Row(line, left, box, effect);
        _lines.Add(row);
        var typed = string.Empty;
        box.TextChanged += (_, _) =>
        {
            // The box also writes the same amount with and without commas. That is no change.
            var now = box.Amount is { } amount ? IndianFormat.Rupees(amount) : box.Text;

            if (now != typed)
            {
                typed = now;
                OnChanged();
            }
        };
        box.InputErrorChanged += (_, _) => OnChanged();
        effect.SelectionChanged += (_, _) => OnChanged();
        Put(name, 0);
        var paid = FormParts.Text(IndianFormat.Rupees(line.Paid), "Number");
        Put(paid, 1, isNumber: true);
        _paidParts.Add(paid);
        Put(left, 2, isNumber: true);
        Put(box, 3);
        Put(effect, 4);
        _rows.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _effects.Add((effect, _rows.RowDefinitions.Count - 2));
    }

    private void ApplyNarrow()
    {
        for (var i = 1; i < Columns.Length; i++)
        {
            _rows.ColumnDefinitions[i].Width = new GridLength(_narrow ? NarrowWidths[i] : Columns[i].Width);
        }

        foreach (var part in _paidParts)
        {
            part.Visibility = _narrow ? Visibility.Collapsed : Visibility.Visible;
        }

        if (_effectHeading is not null)
        {
            _effectHeading.Visibility = _narrow ? Visibility.Collapsed : Visibility.Visible;
        }

        // Narrow: the box of what happens to the fee is on a row of its own under the line, as wide as the amounts above it.
        foreach (var (effect, row) in _effects)
        {
            Grid.SetRow(effect, _narrow ? row + 1 : row);
            Grid.SetColumn(effect, _narrow ? 2 : 4);
            Grid.SetColumnSpan(effect, _narrow ? 2 : 1);
        }
    }

    private void OnChanged()
    {
        ShowErrors();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void ShowErrors()
    {
        foreach (var row in _lines)
        {
            FieldLabel.SetHasError(row.Box, row.Problem.Length > 0);
            AutomationProperties.SetHelpText(row.Box, row.Problem);
        }
    }

    private void AddBack(bool isHeading = false)
    {
        _rows.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var back = new Border { BorderThickness = new Thickness(0, isHeading ? 0 : 1, 0, 0), MinHeight = 31 };
        back.SetResourceReference(BorderBrushProperty, "Line");

        if (isHeading)
        {
            back.CornerRadius = new CornerRadius(7, 7, 0, 0);
            back.SetResourceReference(BackgroundProperty, "SurfaceAlt");
        }

        Grid.SetRow(back, _rows.RowDefinitions.Count - 1);
        Grid.SetColumnSpan(back, Columns.Length);
        _rows.Children.Add(back);
    }

    private void Put(FrameworkElement part, int column, bool isNumber = false)
    {
        if (part.Margin == default)
        {
            part.Margin = new Thickness(Gap, part is TextBlock ? 0 : 4, 8, part is TextBlock ? 0 : 4);
        }

        if (part is TextBlock text && isNumber)
        {
            text.TextAlignment = TextAlignment.Right;
            text.TextWrapping = TextWrapping.NoWrap;
        }

        part.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetRow(part, _rows.RowDefinitions.Count - 1);
        Grid.SetColumn(part, column);
        _rows.Children.Add(part);
    }

    private sealed class Row(RefundableLine of, TextBlock left, MoneyBox box, ComboBox effect)
    {
        public RefundableLine Of { get; set; } = of;

        public TextBlock Left => left;

        public MoneyBox Box => box;

        public RefundEffect Effect => ((Pick<RefundEffect>)effect.SelectedItem).Value;

        public string Problem => box.Amount > Of.Left ? RefundRules.TooMuch(Of) : box.InputError;
    }
}
