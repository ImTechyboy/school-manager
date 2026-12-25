using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;

namespace SchoolManager.Desktop.Screens.UI20_FeeSetup;

/// <summary>
/// "Class amounts" on UI-20: a row for each class and stream, and a column for each fee type. How
/// often, the due day and who pays are chosen once for each fee type (DEC-53).
/// </summary>
public sealed class ClassAmountsForm : FeeForm
{
    private const double RowHeight = 48;
    private const int FirstClassRow = 4;
    private const string UsualDay = "10";

    private static readonly (FeeFrequency Frequency, int Terms, string Words)[] Often =
    [
        (FeeFrequency.Monthly, 0, "Every month"),
        .. FeeSchedule.TermCounts.Select(terms => (FeeFrequency.Term, terms, $"{terms} terms")),
        (FeeFrequency.Once, 0, "Once a year"),
    ];

    private readonly IFeeSetupStore _store;
    private readonly TextBlock _note = Text(string.Empty);
    private readonly Button _lastYear = Second("Copy from last year");
    private readonly Grid _names = new() { Name = "Classes" };
    private readonly Grid _amounts = new() { Name = "Amounts" };
    private readonly List<Column> _columns = [];
    private IReadOnlyList<FeeClass> _classes = [];
    private IReadOnlyList<FeePlan> _read = [];

    public ClassAmountsForm(IFeeSetupStore store, CurrentUser user)
        : base(user)
    {
        _store = store;
        _lastYear.Name = "CopyLastYear";
        _lastYear.HorizontalAlignment = HorizontalAlignment.Left;
        _lastYear.Click += async (_, _) => await CopyLastYearAsync();
        Fields.Children.Add(_note);
        Add(_lastYear);

        // The class names stay when many fee types make the amounts scroll sideways. The scroll bar
        // stays on for the accountant, so only what is inside is switched off.
        _names.IsEnabled = CanEdit;
        _amounts.IsEnabled = CanEdit;
        var scroll = new ScrollViewer
        {
            Content = _amounts,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
        };
        scroll.PreviewMouseWheel += PassOn;
        var both = new DockPanel();
        DockPanel.SetDock(_names, Dock.Left);
        both.Children.Add(_names);
        both.Children.Add(scroll);
        Fields.Children.Add(both);
    }

    /// <summary>Which rows get a copy of a class's amounts, or null. Screen checks answer here.</summary>
    public Func<string, IReadOnlyList<int>?>? AskCopy { get; set; }

    protected override async Task<Result> ReadAsync()
    {
        var read = await new ReadFeeAmountsAction(_store).RunAsync(User);

        if (!read.IsSuccess)
        {
            _lastYear.IsEnabled = false;
            return read;
        }

        var page = read.Value;
        _classes = page.Classes;
        _read = page.Plans;
        _note.Text = page switch
        {
            { Classes.Count: 0 } => "No class has a section yet. Add sections under Classes first.",
            { Types.Count: 0 } => "There is no fee type in use. Add one under Fee types first.",
            _ => $"Amounts for the school year {page.Year}, for each due date. Leave a box empty if the class does not pay that fee.",
        };
        Draw(page.Classes.Count == 0 ? [] : page.Types);
        Fill(page.Plans);
        return read;
    }

    protected override async Task<Result?> WriteAsync()
    {
        var plans = new List<FeePlan>();

        foreach (var column in _columns.Where(column => column.HasAmounts))
        {
            if (!Reads(column.Day, out int day) || day is < 1 or > FeeSchedule.LastDueDay)
            {
                return Refused(column.Day, $"{column.Type.Name}: {SaveFeeAmountsAction.WrongDay}");
            }

            var (frequency, terms, _) = Often[column.HowOften.SelectedIndex];

            for (var row = 0; row < _classes.Count; row++)
            {
                var box = column.Boxes[row];

                if (box.Text.Trim().Length == 0)
                {
                    continue;
                }

                if (!Reads(box, out Money amount) || amount <= Money.Zero)
                {
                    return Refused(box, $"{_classes[row].Name}, {column.Type.Name}: {SaveFeeAmountsAction.WrongAmount}");
                }

                plans.Add(new FeePlan(
                    PlanKey(row, column), new FeeTiming(frequency, day, terms), column.WhoPays.SelectedIndex == 1, amount));
            }
        }

        var changes = new FeeAmountChanges(plans, _read);
        return await AskAndSaveAsync(agreed => new SaveFeeAmountsAction(_store).RunAsync(User, changes, agreed));
    }

    // The choices of a fee type that no class pays are not kept anywhere, so they do not count.
    protected override string Snapshot() => string.Join('\n', _columns.Where(column => column.HasAmounts).Select(column =>
        string.Join('\t', [
            column.Type.Id, column.HowOften.SelectedIndex, column.Day.Text.Trim(), column.WhoPays.SelectedIndex,
            .. column.Boxes.Select(Kept),
        ])));

    private void Draw(IReadOnlyList<FeeType> types)
    {
        _columns.Clear();

        foreach (var grid in new[] { _names, _amounts })
        {
            grid.Children.Clear();
            grid.RowDefinitions.Clear();
            grid.ColumnDefinitions.Clear();

            for (var row = 0; row < FirstClassRow + _classes.Count; row++)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(row == 0 ? 32 : RowHeight) });
            }
        }

        if (types.Count == 0)
        {
            return;
        }

        _names.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _names.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        foreach (var (words, row) in new[] { ("How often", 1), ("Due day", 2), ("Who pays", 3) })
        {
            Put(_names, Words(words, "Label"), row, 0);
        }

        for (var row = 0; row < _classes.Count; row++)
        {
            var from = row;
            var copy = new Button { Content = "Copy", Margin = new Thickness(0, 0, 12, 0) };
            copy.SetResourceReference(StyleProperty, "QuietButton");
            AutomationProperties.SetName(copy, $"Copy the amounts of {_classes[row].Name} to other classes");
            copy.ToolTip = "Copy to other classes";
            copy.Click += (_, _) => CopyToOthers(from);
            Put(_names, Words(_classes[row].Name, "Body"), FirstClassRow + row, 0);
            Put(_names, copy, FirstClassRow + row, 1);
        }

        foreach (var type in types)
        {
            var column = new Column(
                type,
                Choices([.. Often.Select(choice => choice.Words)]),
                Box(2),
                Choices("All students", "New students"),
                _classes.Select(_ => new MoneyBox()).ToList());
            column.Day.Text = UsualDay;
            _columns.Add(column);
            _amounts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(168) });
            AutomationProperties.SetName(column.HowOften, $"How often {type.Name} is charged");
            AutomationProperties.SetName(column.Day, $"Due day of {type.Name}");
            AutomationProperties.SetName(column.WhoPays, $"Who pays {type.Name}");
        }

        // Row by row, because Tab follows the order in which they are added.
        for (var row = 0; row < FirstClassRow + _classes.Count; row++)
        {
            for (var at = 0; at < _columns.Count; at++)
            {
                var column = _columns[at];
                Put(
                    _amounts,
                    row switch
                    {
                        0 => Heading(column.Type.Name),
                        1 => column.HowOften,
                        2 => column.Day,
                        3 => column.WhoPays,
                        _ => Cell(column, row - FirstClassRow, at),
                    },
                    row,
                    at);
            }
        }
    }

    private MoneyBox Cell(Column column, int row, int at)
    {
        var box = column.Boxes[row];
        AutomationProperties.SetName(box, $"{column.Type.Name} of {_classes[row].Name}");
        box.InputErrorChanged += (_, _) =>
        {
            FieldLabel.SetHasError(box, box.InputError.Length > 0);
            AutomationProperties.SetHelpText(box, box.InputError);
            box.ToolTip = box.InputError.Length > 0 ? box.InputError : null;
        };
        box.PreviewKeyDown += (_, e) =>
        {
            var next = e.Key switch
            {
                Key.Up => row - 1,
                Key.Down or Key.Enter => row + 1,
                _ => -1,
            };

            if (next >= 0 && next < _classes.Count)
            {
                _columns[at].Boxes[next].Focus();
                e.Handled = true;
            }
        };
        return box;
    }

    // Puts amounts into the boxes. Boxes that have none among these stay as they are.
    private void Fill(IReadOnlyList<FeePlan> plans)
    {
        foreach (var column in _columns)
        {
            var own = plans.Where(plan => plan.Key.FeeTypeId == column.Type.Id).ToDictionary(plan => plan.Key);

            if (own.Count == 0)
            {
                continue;
            }

            var first = own.Values.First();
            column.HowOften.SelectedIndex = Array.FindIndex(
                Often, choice => choice.Frequency == first.Timing.Frequency && choice.Terms == first.Timing.Terms);
            column.Day.Text = first.Timing.DueDay.ToString(CultureInfo.InvariantCulture);
            column.WhoPays.SelectedIndex = first.NewStudentsOnly ? 1 : 0;

            for (var row = 0; row < _classes.Count; row++)
            {
                if (own.TryGetValue(PlanKey(row, column), out var plan))
                {
                    column.Boxes[row].Amount = plan.Amount;
                }
            }
        }
    }

    private async Task CopyLastYearAsync()
    {
        Clear();
        var had = KeyboardPlace.IsOn(_lastYear);

        // Off meanwhile, so nothing typed is written over (DEC-52).
        Fields.IsEnabled = false;

        try
        {
            var read = await new ReadLastYearAmountsAction(_store).RunAsync(User);

            if (read.IsSuccess)
            {
                Fill(read.Value);
                Say("Last year's amounts are in the boxes. Check them, then press Save.");
            }
            else
            {
                Refuse(read.Error!.Message);
            }
        }
        finally
        {
            Fields.IsEnabled = true;

            if (had)
            {
                KeyboardPlace.Return(_lastYear, _lastYear);
            }
        }
    }

    private void CopyToOthers(int from)
    {
        Clear();
        var name = _classes[from].Name;
        var rows = AskCopy is { } ask
            ? ask(name)
            : CopyBox.Ask(Window.GetWindow(this), name, _classes.Select(c => c.Name).ToList(), from);

        foreach (var row in rows ?? [])
        {
            foreach (var column in _columns)
            {
                column.Boxes[row].Text = column.Boxes[from].Text;
                column.Boxes[row].Check();
            }
        }

        if (rows is { Count: > 0 })
        {
            Say($"The amounts of {name} were copied. Press Save to keep them.");
        }
    }

    private FeePlanKey PlanKey(int row, Column column) =>
        new(_classes[row].ClassId, _classes[row].StreamId, column.Type.Id!.Value);

    // A box that can scroll takes the mouse wheel, although only the page can scroll up and down.
    private static void PassOn(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        ((UIElement)((FrameworkElement)sender).Parent).RaiseEvent(
            new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent });
    }

    private static TextBlock Words(string words, string style)
    {
        var name = Text(words, style);
        name.VerticalAlignment = VerticalAlignment.Center;
        name.Margin = new Thickness(0, 0, 12, 0);
        return name;
    }

    // A long name is cut with "..." and shown in full under the mouse.
    private static TextBlock Heading(string words)
    {
        var heading = Words(words, "TableHeading");
        heading.TextWrapping = TextWrapping.NoWrap;
        heading.TextTrimming = TextTrimming.CharacterEllipsis;
        heading.ToolTip = words;
        return heading;
    }

    private static void Put(Grid grid, FrameworkElement part, int row, int column)
    {
        if (part is TextBox or ComboBox)
        {
            part.Margin = new Thickness(0, 4, 12, 4);
        }

        Grid.SetRow(part, row);
        Grid.SetColumn(part, column);
        grid.Children.Add(part);
    }

    private sealed record Column(FeeType Type, ComboBox HowOften, TextBox Day, ComboBox WhoPays, IReadOnlyList<MoneyBox> Boxes)
    {
        public bool HasAmounts => Boxes.Any(box => box.Text.Trim().Length > 0);
    }
}
