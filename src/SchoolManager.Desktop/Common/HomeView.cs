using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using SchoolManager.Application.Common;
using SchoolManager.Application.DailyBook;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Common;

/// <summary>What a button or a number on Home opens.</summary>
public enum HomeAsk
{
    CollectFee,
    UnpaidFees,
    AddExpense,
    Receipts,
    ChequesWaiting,
    CollectedToday,
    CollectedMonth,
    Backup,
    NewAdmission,
    ImportStudents,
    OpenStudents,
    OpenStaff,
    OpenCertificates,
    OpenExams,
    OpenSettings,
    MarkAttendance,
    EnterMarks,
    StaffAttendance,
    StaffToday,
    Search,
    CountCash,
    CashInHand,
    CashDay,
    Practice,
}

/// <summary>
/// What the three home screens share: the greeting, the buttons, and the numbers, which are read in the
/// background and put under them when they come.
/// </summary>
public abstract class HomeView : UserControl, IFitsNarrow
{
    private const int DaysListed = 3;

    private readonly StackPanel _numbers = new() { Name = "HomeNumbers" };

    protected HomeView(string name, IClock clock)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(clock);
        Focusable = false;
        var hour = clock.UtcNow.ToLocalTime().Hour;
        var time = hour < 12 ? "morning" : hour < 17 ? "afternoon" : "evening";
        Page.Children.Add(FormParts.Text($"Good {time}, {name}", "SectionTitle", 12));
        Page.Children.Add(Buttons);
        Page.Children.Add(_numbers);
        Content = Page;
        Loaded += OnFirstLoaded;
    }

    public event EventHandler<HomeAsk>? Asked;

    /// <summary>The numbers, or why there are none, are on the screen.</summary>
    public bool IsReady { get; private set; }

    /// <summary>
    /// Issue 253 (DEC-155): a home page fits a window as narrow as 540. Its buttons and cards wrap, and its small tables
    /// hide their spare columns (<see cref="Spare"/>).
    /// </summary>
    public bool FitsNarrow => true;

    /// <summary>The day of the last <see cref="HomeAsk.CashDay"/>.</summary>
    public DateOnly AskedDay { get; private set; }

    /// <summary>The status that was chosen on the "Staff today" card when it asked for <see cref="HomeAsk.StaffToday"/>, or null.</summary>
    public SchoolManager.Domain.Attendance.TodayStatus? AskedTodayFilter { get; private set; }

    /// <summary>The section of the last <see cref="HomeAsk.MarkAttendance"/>, <see cref="HomeAsk.EnterMarks"/> or <see cref="HomeAsk.OpenStudents"/>, if a class card asked.</summary>
    public long? AskedSection { get; private set; }

    protected StackPanel Page { get; } = new();

    protected WrapPanel Buttons { get; } = new() { Margin = new Thickness(0, 0, 0, 12) };

    /// <summary>Puts the numbers into <paramref name="into"/>. Gives the reason if they could not be read.</summary>
    protected abstract Task<string?> ShowNumbersAsync(Panel into);

    /// <summary>"Try Practice mode" under the numbers. It is not offered in Practice mode itself.</summary>
    public void OfferPractice()
    {
        var button = FormParts.Button("Try Practice mode", "QuietButton", () => Ask(HomeAsk.Practice));
        button.Name = $"Home{HomeAsk.Practice}";
        button.HorizontalAlignment = HorizontalAlignment.Left;
        button.Margin = new Thickness(0, 12, 0, 0);
        Page.Children.Add(button);
    }

    protected void Ask(HomeAsk what)
    {
        AskedSection = null;
        Asked?.Invoke(this, what);
    }

    /// <summary>Opens the page of a day, such as the staff attendance of a day with a late first punch.</summary>
    protected void Ask(HomeAsk what, DateOnly day)
    {
        AskedDay = day;
        Ask(what);
    }

    /// <summary>Opens the Today tab of staff attendance, with the status that the card has chosen.</summary>
    protected void AskToday(SchoolManager.Domain.Attendance.TodayStatus? filter)
    {
        AskedTodayFilter = filter;
        Ask(HomeAsk.StaffToday);
    }

    protected void Ask(HomeAsk what, long section)
    {
        AskedSection = section;
        Asked?.Invoke(this, what);
    }

    /// <summary>
    /// The newest three of these days, each with a button that opens it in the daily book, and how many more.
    /// </summary>
    protected void AddCashDays(Panel into, IReadOnlyList<CashDayFlag> days, Func<CashDayFlag, string> words)
    {
        ArgumentNullException.ThrowIfNull(into);
        ArgumentNullException.ThrowIfNull(days);
        ArgumentNullException.ThrowIfNull(words);

        foreach (var flag in days.Take(DaysListed))
        {
            var open = FormParts.Button("Open daily book", "SecondButton", () =>
            {
                AskedDay = flag.Day;
                Ask(HomeAsk.CashDay);
            });
            open.Name = $"CashDay{flag.Day:yyyyMMdd}";
            open.HorizontalAlignment = HorizontalAlignment.Left;
            open.Margin = new Thickness(0, 0, 0, 12);
            AutomationProperties.SetName(open, $"Open daily book, {IndianFormat.Date(flag.Day)}");
            into.Children.Add(FormParts.Text(words(flag), below: 4));
            into.Children.Add(open);
        }

        if (days.Count - DaysListed is var more and > 0)
        {
            into.Children.Add(FormParts.Text(more == 1 ? "And 1 more day before these." : $"And {more} more days before these.", below: 8));
        }
    }

    protected static string NotCounted(CashDayFlag flag)
    {
        ArgumentNullException.ThrowIfNull(flag);
        return $"The cash of {IndianFormat.Date(flag.Day)} was not counted.";
    }

    protected void AddButton(string text, HomeAsk what, bool isMain = false)
    {
        var button = FormParts.Button(text, isMain ? "MainButton" : "SecondButton", () => Ask(what));
        button.Name = $"Home{what}";
        button.Margin = new Thickness(0, 0, 8, 8);
        Buttons.Children.Add(button);
    }

    /// <summary>A number that opens the list it comes from.</summary>
    protected Button Number(string label, string value, HomeAsk what)
    {
        var words = new StackPanel { Margin = new Thickness(8) };
        words.Children.Add(FormParts.Text(label, "Label"));
        words.Children.Add(FormParts.Text(value, "PageTitle"));
        var button = FormParts.Button(string.Empty, "SecondButton", () => Ask(what));
        button.Name = $"Number{what}";
        button.Content = words;
        button.Height = double.NaN;
        button.MinWidth = 200;
        button.Margin = new Thickness(0, 0, 12, 12);
        button.HorizontalContentAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetName(button, $"{label}: {value}");
        return button;
    }

    /// <summary>A small table that is only read. The last columns named in <paramref name="numbers"/> stand right.</summary>
    public static Grid Table(IReadOnlyList<string> headings, IEnumerable<IReadOnlyList<string>> rows, params int[] numbers)
    {
        ArgumentNullException.ThrowIfNull(headings);
        ArgumentNullException.ThrowIfNull(rows);
        var table = new FitGrid();

        foreach (var _ in headings)
        {
            table.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }

        Line(headings, "Label");

        foreach (var row in rows)
        {
            Line(row, "Body");
        }

        return table;

        void Line(IReadOnlyList<string> cells, string style)
        {
            var at = table.RowDefinitions.Count;
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            for (var column = 0; column < cells.Count; column++)
            {
                var cell = FormParts.Text(cells[column], style);
                cell.Margin = new Thickness(0, 0, 24, 6);
                cell.MaxWidth = 280;
                cell.HorizontalAlignment = numbers.Contains(column) ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                Grid.SetRow(cell, at);
                Grid.SetColumn(cell, column);
                table.Children.Add(cell);
            }
        }
    }

    /// <summary>
    /// The columns of a <see cref="Table"/> that are hidden when the room is too small, the first of them first (DEC-155).
    /// What is hidden stays in the list the card comes from. The columns that are not named here are always shown.
    /// </summary>
    public static Grid Spare(Grid table, params int[] columns)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(columns);

        if (table is FitGrid fit)
        {
            fit.SpareColumns = columns;
        }

        return table;
    }

    /// <summary>A table whose spare columns go away one by one when the room is smaller than the table needs.</summary>
    private sealed class FitGrid : Grid
    {
        private const double WrapsAt = 144;

        private double[]? _natural;
        private GridLength[] _widths = [];
        private int[] _hidden = [];

        public IReadOnlyList<int> SpareColumns { get; set; } = [];

        protected override Size MeasureOverride(Size constraint)
        {
            // What each column asks for is read once, while all of them are shown. The cells do not change afterwards.
            if (_natural is null && SpareColumns.Count > 0)
            {
                _natural = new double[ColumnDefinitions.Count];
                _widths = [.. ColumnDefinitions.Select(column => column.Width)];

                foreach (UIElement child in Children)
                {
                    var column = GetColumn(child);
                    child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    // A column that wraps (see Wrapping) needs no more than a few words wide: a long name wraps instead of hiding the others.
                    var most = double.IsInfinity(ColumnDefinitions[column].MaxWidth) ? double.PositiveInfinity : WrapsAt;
                    _natural[column] = Math.Max(_natural[column], Math.Min(child.DesiredSize.Width, most));
                }
            }

            if (_natural is not null && !double.IsInfinity(constraint.Width))
            {
                var hidden = new List<int>();

                foreach (var column in SpareColumns)
                {
                    if (_natural.Where((_, at) => !hidden.Contains(at)).Sum() <= constraint.Width)
                    {
                        break;
                    }

                    hidden.Add(column);
                }

                if (!hidden.OrderBy(one => one).SequenceEqual(_hidden.OrderBy(one => one)))
                {
                    _hidden = [.. hidden];
                    Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Apply);
                }
            }

            return base.MeasureOverride(constraint);
        }

        // A hidden column has no width at all, whether it was a star column or not.
        private void Apply()
        {
            for (var column = 0; column < ColumnDefinitions.Count; column++)
            {
                ColumnDefinitions[column].Width = _hidden.Contains(column) ? new GridLength(0) : _widths[column];
            }

            foreach (UIElement child in Children)
            {
                child.Visibility = _hidden.Contains(GetColumn(child)) ? Visibility.Collapsed : Visibility.Visible;
            }
        }
    }

    /// <summary>
    /// Lets these columns of a <see cref="Table"/> give up room, so that their words wrap instead of pushing
    /// the last columns off a narrow window.
    /// </summary>
    public static Grid Wrapping(Grid table, params int[] columns)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(columns);

        foreach (var column in columns)
        {
            table.ColumnDefinitions[column].Width = new GridLength(1, GridUnitType.Star);
            table.ColumnDefinitions[column].MaxWidth = 304;
        }

        return table;
    }

    private async void OnFirstLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnFirstLoaded;
        await ReadAsync();
    }

    private async Task ReadAsync()
    {
        IsReady = false;
        // "Try again" goes away when it is pressed, so the keyboard is given on afterwards (DEC-48).
        var hadKeyboard = _numbers.IsKeyboardFocusWithin;
        _numbers.Children.Clear();
        _numbers.Children.Add(FormParts.Text("Loading..."));
        var found = new StackPanel();
        var wrong = await ShowNumbersAsync(found);
        _numbers.Children.Clear();

        if (wrong is null)
        {
            _numbers.Children.Add(found);
        }
        else
        {
            _numbers.Children.Add(FormParts.Text(wrong, below: 8));
            var again = FormParts.Button("Try again", "SecondButton", async () => await ReadAsync());
            again.Name = "TryAgain";
            again.HorizontalAlignment = HorizontalAlignment.Left;
            _numbers.Children.Add(again);
        }

        _numbers.UpdateLayout();

        // Not if the user has moved on to something else while it was reading, such as the search.
        if (hadKeyboard
            && !(Window.GetWindow(this) is { } window && FocusManager.GetFocusedElement(window) is UIElement { IsVisible: true }))
        {
            _numbers.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }

        IsReady = true;
    }
}
