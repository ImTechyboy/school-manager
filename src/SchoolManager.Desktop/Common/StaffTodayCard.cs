using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Attendance;

namespace SchoolManager.Desktop.Common;

/// <summary>
/// The "Staff today" card (TASK-085, UI-06 and the Today tab of UI-27): the date and time, a line about the machine, five counts that
/// filter the list, and a table of name with shift, In, Out and a status with an icon and a word. It is read again every minute while
/// it is shown, and when <see cref="RefreshAsync"/> is called. It only reads.
/// </summary>
public sealed class StaffTodayCard : UserControl
{
    public const string Unread = "Staff today could not be read.";
    public const string NoStaff = "No staff are listed for today.";

    private static readonly (TodayStatus Status, string Label)[] Boxes =
    [
        (TodayStatus.Present, "Present"), (TodayStatus.Late, "Late"), (TodayStatus.OnLeave, "On leave"),
        (TodayStatus.NotArrivedYet, "Not arrived yet"), (TodayStatus.Absent, "Absent"),
    ];

    private readonly Func<Task<Result<StaffToday>>> _read;
    private readonly int? _limit;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMinutes(1) };
    private readonly TextBlock _when = FormParts.Text(string.Empty, "Label");
    private readonly TextBlock _machine = FormParts.Text(string.Empty, "Body", 8);
    private readonly TextBlock _problem = FormParts.Text(string.Empty, "Body", 8);
    private readonly Dictionary<TodayStatus, (Button Button, TextBlock Number)> _boxes = [];
    private readonly StackPanel _list = new();
    private readonly TextBlock _showing = FormParts.Text(string.Empty, "Label");
    private readonly Button _seeAll = FormParts.Button("See all staff", "SecondButton", () => { });
    private StaffToday? _today;
    private bool _reading;

    /// <param name="limit">How many rows show, with "See all staff" for the rest. Null shows them all.</param>
    public StaffTodayCard(Func<Task<Result<StaffToday>>> read, int? limit)
    {
        ArgumentNullException.ThrowIfNull(read);
        _read = read;
        _limit = limit;
        Focusable = false;
        Name = "StaffTodayCard";
        _when.HorizontalAlignment = HorizontalAlignment.Right;
        _when.Name = "StaffTodayWhen";
        _machine.Name = "StaffTodayMachine";
        _problem.Name = "StaffTodayProblem";
        _showing.Name = "StaffTodayShowing";
        _seeAll.Name = "StaffTodaySeeAll";
        _seeAll.HorizontalAlignment = HorizontalAlignment.Right;
        _seeAll.Click += (_, _) => SeeAll?.Invoke(this, Filter);

        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(_when, Dock.Right);
        head.Children.Add(_when);
        head.Children.Add(FormParts.Text("Staff today", "SectionTitle"));

        var boxes = new UniformGrid { Rows = 1, Margin = new Thickness(0, 0, 0, 12) };

        foreach (var (status, label) in Boxes)
        {
            var number = FormParts.Text("-", "PageTitle");
            var words = new StackPanel { Margin = new Thickness(8) };
            words.Children.Add(FormParts.Text(label, "Label"));
            words.Children.Add(number);
            var button = FormParts.Button(string.Empty, "SecondButton", () => Choose(status));
            button.Content = words;
            button.Height = double.NaN;
            button.Margin = new Thickness(0, 0, 8, 0);
            button.HorizontalContentAlignment = HorizontalAlignment.Left;
            button.Name = $"TodayFilter{status}";
            _boxes[status] = (button, number);
            boxes.Children.Add(button);
        }

        // Issue 253 (DEC-155): a count box is never narrower than its word. In a narrow window the five boxes stand in two rows of three and two
        // (the room of a box is what its longest word needs); in a wide window they stand in one row as before.
        boxes.SizeChanged += (_, e) =>
        {
            // Two rows below 5 boxes' room, and one again from a little more (so that the bar of a long page cannot make it jump back and forth).
            var rows = e.NewSize.Width >= (boxes.Rows == 1 ? 5 * BoxLeast : 5 * BoxLeast + 24) ? 1 : 2;

            if (rows == boxes.Rows)
            {
                return;
            }

            boxes.Rows = rows;
            boxes.Columns = rows == 1 ? 0 : 3;

            foreach (var box in boxes.Children.OfType<Button>())
            {
                box.Margin = new Thickness(0, 0, 8, rows == 1 ? 0 : 8);
            }
        };

        var foot = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(_seeAll, Dock.Right);

        if (limit is not null)
        {
            foot.Children.Add(_seeAll);
        }

        foot.Children.Add(_showing);

        var inside = new StackPanel();
        inside.Children.Add(head);
        inside.Children.Add(_machine);
        inside.Children.Add(_problem);
        inside.Children.Add(boxes);
        inside.Children.Add(_list);
        inside.Children.Add(foot);
        var card = new Border { Padding = new Thickness(16), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Child = inside };
        card.SetResourceReference(Border.BackgroundProperty, "Surface");
        card.SetResourceReference(Border.BorderBrushProperty, "Line");
        Content = card;

        _timer.Tick += async (_, _) => await RefreshAsync();
        Loaded += async (_, _) =>
        {
            _timer.Start();
            await RefreshAsync();
        };
        Unloaded += (_, _) => _timer.Stop();
    }

    // The room one count box needs for its longest word ("Present", "Absent") with the space around it.
    private const double BoxLeast = 104;

    /// <summary>"See all staff" was pressed. The filter is the one that is chosen, or null.</summary>
    public event EventHandler<TodayStatus?>? SeeAll;

    /// <summary>The one status that the list is limited to, or null for everybody.</summary>
    public TodayStatus? Filter { get; private set; }

    public bool IsReady { get; private set; }

    /// <summary>The five count boxes are only shown for a status that is counted.</summary>
    public IReadOnlyList<StaffTodayRow> Shown { get; private set; } = [];

    /// <summary>Chooses a status for the list, or null for everybody. Choosing the same one again shows everybody.</summary>
    public void Choose(TodayStatus? status)
    {
        Filter = status == Filter ? null : status;
        Fill();
    }

    /// <summary>Sets the filter without toggling it, for a page that opens with one.</summary>
    public void Start(TodayStatus? status)
    {
        Filter = status;
        Fill();
    }

    public async Task RefreshAsync()
    {
        if (_reading)
        {
            return;
        }

        _reading = true;

        try
        {
            var read = await _read();

            if (read.IsSuccess)
            {
                _today = read.Value;
                _problem.Text = string.Empty;
            }
            else
            {
                _problem.Text = Unread;
            }

            Fill();
        }
        finally
        {
            _reading = false;
            IsReady = true;
        }
    }

    private void Fill()
    {
        _problem.Visibility = _problem.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

        if (_today is not { } today)
        {
            return;
        }

        _when.Text = $"{today.Now.DayOfWeek}, {IndianFormat.Date(DateOnly.FromDateTime(today.Now))} · {IndianFormat.Time(TimeOnly.FromDateTime(today.Now))}";
        var (machine, ok) = MachineWords(today);
        _machine.Text = machine;
        _machine.Visibility = machine.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        _machine.SetResourceReference(TextBlock.ForegroundProperty, ok ? "Success" : "Warning");

        foreach (var (status, label) in Boxes)
        {
            int? count = status switch
            {
                TodayStatus.Present => today.Present,
                TodayStatus.Late => today.Late,
                TodayStatus.OnLeave => today.OnLeave,
                TodayStatus.NotArrivedYet => today.NotArrived,
                _ => today.Absent,
            };
            var text = count is { } number ? IndianFormat.Count(number) : "-";
            _boxes[status].Number.Text = text;
            var (button, _) = _boxes[status];
            button.BorderThickness = new Thickness(Filter == status ? 3 : 1);
            AutomationProperties.SetName(button, Filter == status ? $"{label}: {text}, chosen" : $"{label}: {text}");
        }

        var rows = today.Filter(Filter);
        Shown = _limit is { } limit ? [.. rows.Take(limit)] : rows;
        _list.Children.Clear();

        if (today.Rows.Count == 0)
        {
            _list.Children.Add(FormParts.Text(NoStaff));
        }
        else if (rows.Count == 0)
        {
            // While the machine is not read, an empty Absent or Not arrived list says nothing.
            _list.Children.Add(FormParts.Text(
                Filter is TodayStatus.Absent or TodayStatus.NotArrivedYet && today.Absent is null
                    ? "Not known until the machine is read again."
                    : $"Nobody is {Words(Filter!.Value).ToLowerInvariant()} now."));
        }
        else
        {
            _list.Children.Add(Table(Shown));
        }

        _showing.Text = $"Showing {IndianFormat.Count(Shown.Count)} of {IndianFormat.Count(rows.Count)}";
        _seeAll.Visibility = _limit is null ? Visibility.Collapsed : Visibility.Visible;
    }

    // The words and whether they are good news. A school with no machine on the link has no line.
    private static (string Words, bool Ok) MachineWords(StaffToday today)
    {
        var machine = today.Machine;

        if (!machine.HasMachine)
        {
            return (string.Empty, true);
        }

        if (machine.Fresh)
        {
            return ($"✓ Machine connected. Last read {ReadAt(machine.LastRead!.Value, today.Now)}", true);
        }

        return machine.LastRead is { } at
            ? ($"! Machine last read {ReadAt(at, today.Now)}. Absent numbers are not shown until it is read again.", false)
            : ("! The machine has not been read yet. Absent numbers are not shown until it is read.", false);
    }

    // The date is added when the read was not today, so that "4:55 PM" on a Monday morning is not taken for this morning.
    private static string ReadAt(DateTime at, DateTime now) => at.Date == now.Date
        ? IndianFormat.Time(TimeOnly.FromDateTime(at))
        : $"{IndianFormat.Date(DateOnly.FromDateTime(at))}, {IndianFormat.Time(TimeOnly.FromDateTime(at))}";

    private static string Words(TodayStatus status) => status switch
    {
        TodayStatus.NotArrivedYet => "Not arrived yet",
        TodayStatus.OnLeave => "On leave",
        TodayStatus.OffToday => "Off today",
        TodayStatus.NotKnown => "Not known",
        _ => status.ToString(),
    };

    private static StatusKind Kind(TodayStatus status) => status switch
    {
        TodayStatus.Present => StatusKind.Success,
        TodayStatus.Late => StatusKind.Warning,
        TodayStatus.OnLeave => StatusKind.Info,
        TodayStatus.Absent => StatusKind.Danger,
        _ => StatusKind.Neutral,
    };

    private static Grid Table(IReadOnlyList<StaffTodayRow> rows)
    {
        var table = new Grid { Name = "StaffTodayTable" };
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 80 });
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 80 });
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star), MinWidth = 150 });
        Line(table, ["Name", "In", "Out", "Status"], null);

        foreach (var row in rows)
        {
            Line(table, [row.Name, row.In is { } at ? IndianFormat.Time(at) : "—", row.Out is { } to ? IndianFormat.Time(to) : "—", string.Empty], row);
        }

        return table;
    }

    private static void Line(Grid table, string[] cells, StaffTodayRow? row)
    {
        var at = table.RowDefinitions.Count;
        table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        for (var column = 0; column < cells.Length; column++)
        {
            UIElement part;

            if (row is null)
            {
                part = FormParts.Text(cells[column], "Label");
            }
            else if (column == 0)
            {
                var name = new StackPanel();
                name.Children.Add(FormParts.Text(cells[0], "Body"));
                name.Children.Add(FormParts.Text(row.Shift ?? "No shift", "Label"));
                part = name;
            }
            else if (column == 3)
            {
                var status = new StackPanel { Orientation = Orientation.Vertical, HorizontalAlignment = HorizontalAlignment.Left };
                status.Children.Add(new StatusPill { Kind = Kind(row.Status), Content = Words(row.Status), HorizontalAlignment = HorizontalAlignment.Left });

                if (row.Note is { } note)
                {
                    status.Children.Add(FormParts.Text(note, "Label"));
                }

                part = status;
            }
            else
            {
                part = FormParts.Text(cells[column], "Body");
            }

            ((FrameworkElement)part).Margin = new Thickness(0, 4, 12, 4);
            Grid.SetRow((FrameworkElement)part, at);
            Grid.SetColumn((FrameworkElement)part, column);
            table.Children.Add(part);
        }
    }
}
