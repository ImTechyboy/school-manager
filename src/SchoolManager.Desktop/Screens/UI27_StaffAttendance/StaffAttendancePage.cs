using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;
using SchoolManager.Application.Reports;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Attendance;
using SchoolManager.Desktop.Screens.UI28_ImportPunches;
using SchoolManager.Desktop.Screens.UI37_Staff;

namespace SchoolManager.Desktop.Screens.UI27_StaffAttendance;

/// <summary>
/// UI-27 Staff attendance (TASK-058): one day at a time with "Needs review" at the top, each row fixed by a hand mark, and
/// "Finalise day". A school with no machine marks everyone present in one step and fixes the few who were not (REQ-47).
/// A second tab shows the month for each staff member. The rules are in the actions.
/// </summary>
public sealed class StaffAttendancePage : UserControl, IPageFooter, IFitsNarrow
{
    private static readonly DayStatus[] Markable = [DayStatus.Present, DayStatus.Late, DayStatus.HalfDay, DayStatus.Absent];

    private readonly IUnitOfWorkFactory _work;
    private readonly IClock _clock;
    private readonly CurrentUser _user;
    private readonly IPunchSheets _sheets;
    private readonly bool _mayEdit;
    private readonly PagedRows<object> _review = new([], 500);
    private readonly PagedRows<object> _everyone = new([], 500);
    private readonly PagedRows<object> _month = new([], 500);
    private readonly ListTable _reviewTable;
    private readonly ListTable _everyoneTable;
    private readonly ListTable _monthTable;
    private readonly TextBlock _reviewTitle = FormParts.Text("Needs review", "SectionTitle", 4);
    private readonly TextBlock _everyoneTitle = FormParts.Text("Everyone", "SectionTitle", 4);
    private readonly TextBlock _selected = FormParts.Text("Choose a row to mark it.", "Label", 8);
    private readonly DatePicker _day = FormParts.Date();
    private readonly ComboBox _status = FormParts.List(Markable.Select(MarkRules.Words));
    private readonly TextBox _reason = FormParts.Box(longest: 200);
    private readonly FieldLabel _reasonField;
    private readonly ComboBox _monthName = FormParts.List(CultureInfo.InvariantCulture.DateTimeFormat.MonthNames.Where(name => name.Length > 0));
    private readonly ComboBox _year = FormParts.List([]);
    private readonly TabControl _tabs = new();
    private readonly MessageBar _done = new() { Kind = MessageKind.Success, Margin = new Thickness(0, 0, 0, 8) };
    private readonly MessageBar _problem = new() { Kind = MessageKind.Problem, Margin = new Thickness(0, 0, 0, 8) };
    private readonly Button _markOne = new() { Content = "Mark selected" };
    private readonly Button _markAll = new() { Content = "Mark everyone present", Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _finalise = new() { Content = "Finalise day" };
    private readonly Button _leave = new() { Content = "Leave for selected" };
    private readonly Button _late = new() { Content = "Decide late punch", Margin = new Thickness(8, 0, 0, 0) };
    private readonly Button _import = new() { Content = "Import punches" };
    private readonly Button _get = new() { Content = "Get from machine", Margin = new Thickness(8, 0, 0, 0) };
    private readonly Button _matchId = new() { Content = "Match this ID" };
    private readonly MessageBar _banner = new() { Kind = MessageKind.Problem, Margin = new Thickness(0, 0, 0, 8) };
    private readonly PagedRows<object> _badRows = new([], 500);
    private readonly PagedRows<object> _unmatchedRows = new([], 500);
    private readonly ListTable _badTable;
    private readonly ListTable _unmatchedTable;
    private readonly TextBlock _badTitle = FormParts.Text("Bad dates", "SectionTitle", 4);
    private readonly TextBlock _unmatchedTitle = FormParts.Text("IDs not matched to anyone", "SectionTitle", 4);
    private readonly MachineLinkServices? _link;
    private readonly StaffTodayCard _todayCard;
    private readonly System.Windows.Threading.DispatcherTimer _bannerTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    private PunchReview? _punchReview;
    private readonly Button _previous = new() { Content = "Previous day", Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _next = new() { Content = "Next day", Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _today = new() { Content = "Today" };
    private StaffDayPage? _page;
    private StaffDayLine? _chosen;
    private bool _busy;
    private bool _loading;
    private bool _again;
    private bool _mayRecordLeave = true;
    private bool _leaveRead;

    public StaffAttendancePage(IUnitOfWorkFactory work, IClock clock, CurrentUser user, IPunchSheets sheets, MachineLinkServices? link = null)
    {
        _link = link;
        _todayCard = new StaffTodayCard(() => new ReadStaffTodayAction(work, clock).RunAsync(user), limit: null);
        _sheets = sheets;
        _work = work;
        _clock = clock;
        _user = user;
        Focusable = false;
        _mayEdit = RolePermissions.For(user.Role, MarkStaffDayAction.Permission) == Grant.Yes;

        // One main button, in the footer: Mark selected, so Ctrl+S saves the mark (BUG-347). Finalise day stands beside it.
        _markOne.SetResourceReference(StyleProperty, "MainButton");

        foreach (var second in new[] { _finalise, _markAll, _leave, _late, _previous, _next, _today, _import, _get, _matchId })
        {
            second.SetResourceReference(StyleProperty, "SecondButton");
        }

        _reviewTable = SmallTable.Make(
            _review, 220, ("Staff", nameof(Row.Name), 3), ("Reason", nameof(Row.Reason), 3), ("First in", nameof(Row.FirstIn), 1.4));
        _everyoneTable = SmallTable.Make(
            _everyone, 420, ("Staff", nameof(Row.Name), 3), ("First in", nameof(Row.FirstIn), 1.4), ("Last out", nameof(Row.LastOut), 1.4),
            ("Hours", nameof(Row.Hours), 1.2), ("Status", nameof(Row.Status), 2), ("Source", nameof(Row.Source), 1.6));
        _monthTable = SmallTable.Make(
            _month, 480, ("Staff", nameof(MonthRow.Name), 2.9), ("Present", nameof(MonthRow.Present), 1.2), ("Late", nameof(MonthRow.Late), 1),
            ("Half day", nameof(MonthRow.HalfDay), 1.2), ("Absent", nameof(MonthRow.Absent), 1.2), ("Paid leave", nameof(MonthRow.PaidLeave), 1.3),
            ("Unpaid leave", nameof(MonthRow.UnpaidLeave), 1.6), ("Holidays", nameof(MonthRow.Holidays), 1.3),
            ("Days off", nameof(MonthRow.DaysOff), 1.2), ("Hours", nameof(MonthRow.Hours), 1.2), ("To review", nameof(MonthRow.ToReview), 1.3));

        _badTable = SmallTable.Make(
            _badRows, 200, ("Time", nameof(BadRow.Time), 2), ("Machine", nameof(BadRow.Machine), 2), ("Machine User ID", nameof(BadRow.MachineUserId), 1.6),
            ("Staff", nameof(BadRow.Staff), 3));
        _unmatchedTable = SmallTable.Make(
            _unmatchedRows, 200, ("Machine", nameof(UnmatchedRow.Machine), 2), ("Machine User ID", nameof(UnmatchedRow.MachineUserId), 1.6), ("Punches", nameof(UnmatchedRow.Punches), 1));

        // Issue 253 (DEC-155): a heading or a name is never cut. In a narrow window the columns that only add detail go one by one, the first
        // of the list first, and the rest stay whole: Everyone keeps the staff, the times and the status; Month keeps the staff, the days
        // present, late and absent, and the days to review.
        Least(_everyoneTable, [110, 80, 80, 65, 80, 80], 5, 3);
        Least(_monthTable, [105, 72, 50, 76, 64, 82, 100, 80, 74, 56, 82], 9, 8, 7, 6, 5, 3);
        Least(_badTable, [100, 80, 135, 100], 1);
        Least(_unmatchedTable, [90, 135, 75]);
        _banner.KeepInView();
        _done.KeepInView();
        _problem.KeepInView();
        _reasonField = new FieldLabel { Label = "Reason for changing a final day", Content = _reason, Margin = new Thickness(0, 0, 0, 8), Visibility = Visibility.Collapsed };
        Content = BuildPage();

        var today = clock.Today;
        _day.SelectedDate = today.ToDateTime(TimeOnly.MinValue);
        _status.SelectedIndex = 0;
        _monthName.SelectedIndex = today.Month - 1;

        _year.ItemsSource = Enumerable.Range(today.Year - 1, 3).Select(year => year.ToString(CultureInfo.InvariantCulture)).ToList();

        _year.SelectedItem = today.Year.ToString(CultureInfo.InvariantCulture);
        _day.SelectedDateChanged += async (_, _) => await LoadDayAsync();
        _previous.Click += (_, _) => Step(-1);
        _next.Click += (_, _) => Step(1);
        _today.Click += (_, _) => _day.SelectedDate = _clock.Today.ToDateTime(TimeOnly.MinValue);
        _reviewTable.SelectionChanged += (_, _) => Chosen(_reviewTable, _everyoneTable);
        _everyoneTable.SelectionChanged += (_, _) => Chosen(_everyoneTable, _reviewTable);
        _markOne.Click += async (_, _) => await MarkOneAsync();
        _markAll.Click += async (_, _) => await MarkAllAsync();
        _finalise.Click += async (_, _) => await FinaliseAsync();
        _leave.Click += (_, _) => OpenLeave();
        _late.Click += async (_, _) => await DecideLateAsync();
        _import.Click += async (_, _) => await OpenImportAsync();
        _get.Click += async (_, _) => await GetFromMachineAsync();
        _matchId.Click += async (_, _) => await MatchIdAsync();
        _monthName.SelectionChanged += async (_, _) => await LoadMonthAsync();
        _year.SelectionChanged += async (_, _) => await LoadMonthAsync();
        _tabs.SelectionChanged += async (_, e) =>
        {
            if (e.OriginalSource != _tabs)
            {
                return;
            }

            MainButtonChanged?.Invoke(this, EventArgs.Empty);

            if (_tabs.SelectedIndex == 1)
            {
                await LoadMonthAsync();
            }

            if (_tabs.SelectedIndex == 2)
            {
                await ReadReviewAsync();
            }

            if (_tabs.SelectedIndex == TodayTab)
            {
                await _todayCard.RefreshAsync();
            }
        };
        PageRoom.Fill(this);
        Loaded += async (_, _) =>
        {
            await LoadDayAsync();
            await ReadBannerAsync();
            _bannerTimer.Start();
        };
        Unloaded += (_, _) => _bannerTimer.Stop();
        _bannerTimer.Tick += async (_, _) => await ReadBannerAsync();
    }

    /// <summary>The least width of each column of a table, and the columns it can do without, the first to go first (Issue 253).</summary>
    private static void Least(ListTable table, double[] least, params int[] goFirst)
    {
        table.KeepMinimums = goFirst.Length > 0;

        for (var at = 0; at < least.Length; at++)
        {
            table.Columns[at].MinWidth = least[at];
        }

        foreach (var at in goFirst)
        {
            table.Spare.Add(table.Columns[at]);
        }
    }

    /// <summary>The Staff tab fits a window down to 540 wide: the rows of buttons wrap and the tables hide their spare columns (Issue 253).</summary>
    public bool FitsNarrow => true;

    /// <summary>The day to open on, when the Principal comes from "Late punches to approve" on Home (TASK-086).</summary>
    public DateOnly? StartDay
    {
        init
        {
            if (value is { } day)
            {
                _day.SelectedDate = day.ToDateTime(TimeOnly.MinValue);
            }
        }
    }

    /// <summary>Opens on the Today tab, when the Principal or the receptionist comes from "See all staff" on Home (TASK-085).</summary>
    public bool StartToday
    {
        init
        {
            if (value)
            {
                _tabs.SelectedIndex = TodayTab;
            }
        }
    }

    /// <summary>The status that the Today tab starts with, the one chosen on the Home card.</summary>
    public TodayStatus? StartFilter
    {
        init => _todayCard.Start(value);
    }

    /// <summary>The parts a check needs to reach, as this page is made in code.</summary>
    public DatePicker DayBox => _day;

    public ListTable ReviewTable => _reviewTable;

    public ListTable EveryoneTable => _everyoneTable;

    public ListTable MonthTable => _monthTable;

    public ComboBox StatusBox => _status;

    public TextBox ReasonBox => _reason;

    public event EventHandler? MainButtonChanged;

    /// <summary>The main button of the footer. A person who may not mark has none.</summary>
    public Button? MainButton => _mayEdit && DayShown ? _markOne : null;

    /// <summary>Finalise day stands left of the main button.</summary>
    public Button? SecondButton => _mayEdit && DayShown ? _finalise : null;

    // The two buttons are for the day on the screen, so the Month tab has none (BUG-407).
    private bool DayShown => _tabs.SelectedIndex <= 0;

    public Button MarkButton => _markOne;

    public Button MarkAllButton => _markAll;

    public Button FinaliseButton => _finalise;

    public Button LeaveButton => _leave;

    public Button LateButton => _late;

    public Button ImportButton => _import;

    public Button GetButton => _get;

    public Button MatchIdButton => _matchId;

    public MessageBar Banner => _banner;

    public ListTable BadTable => _badTable;

    public ListTable UnmatchedTable => _unmatchedTable;

    public MessageBar Done => _done;

    public MessageBar Problem => _problem;

    public TabControl Tabs => _tabs;

    /// <summary>The card of the Today tab (TASK-085).</summary>
    public StaffTodayCard TodayCard => _todayCard;

    /// <summary>The index of the Today tab.</summary>
    public const int TodayTab = 3;

    public TextBlock ReviewTitle => _reviewTitle;

    /// <summary>Asks before a day is made final. Replaced only by checks.</summary>
    public Func<string, string, bool>? Ask { get; set; }

    /// <summary>Whether the day page is loaded, for a check.</summary>
    public Task Loading { get; private set; } = Task.CompletedTask;

    private UIElement BuildPage()
    {
        var dayTab = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };

        // The buttons wrap onto a second row in a narrow window, with 4 between the rows; the space after the row is 4, so 8 in all as before.
        _day.Margin = new Thickness(0, 0, 8, 0);
        _today.Margin = new Thickness(0, 0, 24, 0);
        dayTab.Children.Add(Wrapped(_previous, _day, _next, _today, _import, _get));
        dayTab.Children.Add(new FrameworkElement { Height = 4 });
        dayTab.Children.Add(_done);
        dayTab.Children.Add(_problem);
        dayTab.Children.Add(_reviewTitle);
        dayTab.Children.Add(_reviewTable);
        dayTab.Children.Add(new FrameworkElement { Height = 12 });
        dayTab.Children.Add(_everyoneTitle);
        dayTab.Children.Add(_everyoneTable);
        dayTab.Children.Add(new FrameworkElement { Height = 12 });
        dayTab.Children.Add(_selected);
        dayTab.Children.Add(new FieldLabel { Label = "Mark as", Content = _status, Margin = new Thickness(0, 0, 0, 8) });
        dayTab.Children.Add(_reasonField);
        var marks = Wrapped(_markAll, _leave, _late);
        marks.Margin = new Thickness(0, 0, 0, -4);
        dayTab.Children.Add(marks);

        var monthTab = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        _monthName.Margin = new Thickness(0, 0, 8, 0);
        monthTab.Children.Add(Wrapped(_monthName, _year));
        monthTab.Children.Add(new FrameworkElement { Height = 4 });
        monthTab.Children.Add(_monthTable);

        _tabs.Items.Add(new TabItem { Header = "Day", Content = dayTab });
        _tabs.Items.Add(new TabItem { Header = "Month", Content = monthTab });

        // Punches that could not count, and IDs of a machine that nobody owns yet (TASK-078).
        var reviewTab = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        reviewTab.Children.Add(_badTitle);
        reviewTab.Children.Add(_badTable);
        reviewTab.Children.Add(new FrameworkElement { Height = 12 });
        reviewTab.Children.Add(_unmatchedTitle);
        reviewTab.Children.Add(_unmatchedTable);
        reviewTab.Children.Add(new FrameworkElement { Height = 8 });
        reviewTab.Children.Add(_matchId);
        _tabs.Items.Add(new TabItem { Header = "Review punches", Content = reviewTab });

        // Who is in, late, on leave, not here yet or absent now, with the same filter as the card on Home (TASK-085).
        var todayTab = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        todayTab.Children.Add(_todayCard);
        _tabs.Items.Add(new TabItem { Header = "Today", Content = todayTab });
        var page = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
        page.Children.Add(FormParts.Text("Staff attendance", "SectionTitle", 8));
        page.Children.Add(_banner);
        page.Children.Add(_tabs);

        return new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    // A row of parts that wraps onto a second row when the window is narrow, with 4 between the rows (Issue 253).
    private static WrapPanel Wrapped(params FrameworkElement[] parts)
    {
        var row = new WrapPanel();

        foreach (var part in parts)
        {
            part.Margin = new Thickness(part.Margin.Left, part.Margin.Top, part.Margin.Right, part.Margin.Bottom + 4);
            row.Children.Add(part);
        }

        return row;
    }

    private DateOnly? Day => _day.SelectedDate is { } day ? DateOnly.FromDateTime(day) : null;

    private void Step(int by)
    {
        if (Day is { } day)
        {
            _day.SelectedDate = day.AddDays(by).ToDateTime(TimeOnly.MinValue);
        }
    }

    private Task LoadDayAsync()
    {
        // What was said about another day is not left on the page (BUG-345).
        _done.Text = _problem.Text = string.Empty;
        return Loading = ReadDayAsync();
    }

    private async Task ReadDayAsync()
    {
        // A day asked for while another is loading is loaded when that one is done, so the list is always of the day in the box.
        if (_loading)
        {
            _again = true;
            return;
        }

        _loading = true;

        try
        {
            do
            {
                _again = false;

                if (Day is not { } day)
                {
                    return;
                }

                var read = await new ReadStaffDayAction(_work, _clock).RunAsync(_user, day);

                // Leave for selected is shown only to those who may add leave (BUG-349).
                if (!_leaveRead)
                {
                    _leaveRead = true;
                    var rights = await new ReadLeaveRightsAction(_work).RunAsync(_user);
                    _mayRecordLeave = !rights.IsSuccess || rights.Value.MayRecord;
                }

                if (_again)
                {
                    continue;
                }

                if (!read.IsSuccess)
                {
                    _problem.Text = read.Error!.Message;
                    _page = null;
                    _review.Replace([]);
                    _everyone.Replace([]);
                    _reviewTitle.Text = "Needs review";
                    _chosen = null;
                    Buttons();
                    return;
                }

                _page = read.Value;
                _review.Replace(_page.NeedsReview.Select(line => new Row(line)));
                _everyone.Replace(_page.Others.Select(line => new Row(line)));
                _reviewTitle.Text = _page.NeedsReview.Count == 0 ? "Needs review: nothing" : $"Needs review ({_page.NeedsReview.Count})";
                _chosen = null;
                _selected.Text = "Choose a row to mark it.";
                _reasonField.Visibility = Visibility.Collapsed;
                Buttons();
            }
            while (_again);
        }
        finally
        {
            _loading = false;
        }
    }

    private void Buttons()
    {
        var past = Day is { } day && day <= _clock.Today;
        var final = _chosen is { IsFinal: true };
        var mayChange = _chosen is not null && (!final || _user.Role == Role.Principal);
        _markOne.Visibility = _status.Visibility = _mayEdit ? Visibility.Visible : Visibility.Collapsed;
        _markAll.Visibility = _mayEdit ? Visibility.Visible : Visibility.Collapsed;
        _finalise.Visibility = _mayEdit ? Visibility.Visible : Visibility.Collapsed;
        _markOne.IsEnabled = _mayEdit && past && mayChange && _page is { PayrollFinal: false };
        _markAll.IsEnabled = _mayEdit && past && _page is { PayrollFinal: false };
        _finalise.IsEnabled = _mayEdit && _page is { CanFinalise: true };
        _reasonField.Visibility = final && _user.Role == Role.Principal ? Visibility.Visible : Visibility.Collapsed;
        _leave.Visibility = _chosen is null || !_mayRecordLeave ? Visibility.Collapsed : Visibility.Visible;
        MainButtonChanged?.Invoke(this, EventArgs.Empty);

        // Only the Principal decides a late first punch, and only for a row that waits for it (TASK-086).
        _late.Visibility = _user.Role == Role.Principal && _chosen is { NeedsReview: true, ReviewReason: { } reason }
            && reason.StartsWith(PunchDay.LatePunch, StringComparison.Ordinal) ? Visibility.Visible : Visibility.Collapsed;
        _import.Visibility = RolePermissions.For(_user.Role, PunchImportRules.Permission) == Grant.Yes ? Visibility.Visible : Visibility.Collapsed;
        _get.Visibility = _link is not null && RolePermissions.For(_user.Role, GetFromMachinesAction.Permission) == Grant.Yes ? Visibility.Visible : Visibility.Collapsed;
        _matchId.Visibility = RolePermissions.For(_user.Role, MatchMachineUserAction.Permission) == Grant.Yes ? Visibility.Visible : Visibility.Collapsed;
    }

    // The banner of a machine that has been silent for 3 reads in a row (TASK-078).
    private async Task ReadBannerAsync()
    {
        var alerts = await new ReadLinkAlertsAction(_work).RunAsync(_user);
        _banner.Text = alerts.IsSuccess ? string.Join(" ", alerts.Value) : string.Empty;
    }

    // "Get from machine": reads every machine that is read over the network, then the day and the lists are read again.
    private async Task GetFromMachineAsync()
    {
        if (_busy || _link is null)
        {
            return;
        }

        _busy = true;
        _done.Text = _problem.Text = string.Empty;

        // A big log or a machine that is off takes many seconds, so the page says that it is reading.
        _done.Text = "Reading the machine...";
        var keepFocus = KeyboardPlace.IsOn(_get);
        _get.IsEnabled = false;

        try
        {
            var read = await new GetFromMachinesAction(_work, new GetFromMachineAction(_work, _link.Link, _link.Gate, _clock)).RunAsync(_user);

            _done.Text = string.Empty;

            if (!read.IsSuccess)
            {
                _problem.Text = read.Error!.Message;
            }
            else
            {
                var (done, problem) = read.Value.Words();
                _done.Text = done;
                _problem.Text = problem;
            }
        }
        finally
        {
            _busy = false;
            _get.IsEnabled = true;

            // WPF takes the keyboard from a switched-off button and does not give it back (DEC-48).
            if (keepFocus)
            {
                KeyboardPlace.Return(_get, _get);
            }
        }

        await ReadDayAsync();
        await ReadBannerAsync();

        if (_tabs.SelectedIndex == 2)
        {
            await ReadReviewAsync();
        }

        // The Today tab shows what the read brought, at once (TASK-085).
        if (_tabs.SelectedIndex == TodayTab)
        {
            await _todayCard.RefreshAsync();
        }
    }

    private async Task ReadReviewAsync()
    {
        var read = await new ReadPunchReviewAction(_work, _clock).RunAsync(_user);

        if (!read.IsSuccess)
        {
            _problem.Text = read.Error!.Message;
            return;
        }

        _punchReview = read.Value;
        _badRows.Replace(read.Value.BadDates.Select(bad => new BadRow(bad)));
        _unmatchedRows.Replace(read.Value.Unmatched.Select(one => new UnmatchedRow(one)));
        _badTitle.Text = read.Value.BadDates.Count == 0 ? "Bad dates: none"
            : read.Value.MoreBadDates ? $"Bad dates (the newest {read.Value.BadDates.Count})" : $"Bad dates ({read.Value.BadDates.Count})";
        _unmatchedTitle.Text = read.Value.Unmatched.Count == 0 ? "IDs not matched to anyone: none" : $"IDs not matched to anyone ({read.Value.Unmatched.Count})";
    }

    private async Task MatchIdAsync()
    {
        if (_unmatchedTable.SelectedItem is not UnmatchedRow row || _punchReview is not { } review)
        {
            _problem.Text = "Choose the ID to match.";
            return;
        }

        var window = new MatchIdWindow(_work, _clock, _user, row.Line, review.Staff) { Owner = Window.GetWindow(this) };
        window.ShowDialog();

        if (window.Matched)
        {
            _done.Text = "Matched.";
            await ReadReviewAsync();
            await ReadDayAsync();
        }
    }

    // UI-28 opens over this page. When it is closed, the day is read again, as the new punches may have changed it.
    private async Task OpenImportAsync()
    {
        var page = new ImportPunchesPage(_work, _clock, _user, _sheets);
        var window = new Window
        {
            Title = "Import punches",
            Content = new Border { Child = page, Margin = new Thickness(16) },
            Width = ImportSize(SystemParameters.WorkArea.Width, SystemParameters.WorkArea.Height).Width,
            Height = ImportSize(SystemParameters.WorkArea.Width, SystemParameters.WorkArea.Height).Height,
            Owner = Window.GetWindow(this),
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        window.SetResourceReference(Control.BackgroundProperty, "Surface");
        CloseOnEscape(window);
        window.ShowDialog();
        await ReadDayAsync();
    }

    /// <summary>
    /// Esc closes a window of this page, but only when nothing inside took it: an open list takes the first Esc to close itself (BUG-811). This is
    /// why it listens to the key after the controls, not before them.
    /// </summary>
    public static void CloseOnEscape(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        var gate = new EscapeGate();
        window.PreviewKeyDown += (_, e) => gate.Before(window, e);
        window.KeyDown += (_, e) =>
        {
            if (gate.IsForWindow(e))
            {
                e.Handled = true;
                window.Close();
            }
        };
    }

    /// <summary>The size of the window of UI-28: 760 x 720, and not larger than the free part of the screen, so that its last button is in reach (BUG-803).</summary>
    public static Size ImportSize(double freeWidth, double freeHeight) => new(Math.Min(760, freeWidth), Math.Min(720, freeHeight));

    private void Chosen(ListTable from, ListTable other)
    {
        if (from.SelectedItem is not Row row)
        {
            return;
        }

        other.SelectedItem = null;
        _chosen = row.Line;
        _selected.Text = row.Line.IsFinal
            ? _user.Role == Role.Principal
                ? $"{row.Name} is final for this day. Give the reason to change it."
                : $"{row.Name} is final for this day. Only the Principal can change it."
            : $"{row.Name}: {row.Status}.";
        _reason.Text = string.Empty;
        Buttons();
    }

    private async Task MarkOneAsync()
    {
        if (_chosen is not { } line || _page is not { } page || _status.SelectedIndex < 0)
        {
            _problem.Text = "Choose the staff member to mark.";
            return;
        }

        await RunAsync(
            () => new MarkStaffDayAction(_work, _clock).RunAsync(_user, line.StaffId, page.Day, Markable[_status.SelectedIndex], _reason.Text),
            () => $"{line.Name} was marked {MarkRules.Words(Markable[_status.SelectedIndex]).ToLowerInvariant()} on {IndianFormat.Date(page.Day)}.");
    }

    private async Task MarkAllAsync()
    {
        if (Day is not { } day)
        {
            return;
        }

        var marked = 0;
        await RunAsync(async () =>
        {
            var done = await new MarkEveryonePresentAction(_work, _clock).RunAsync(_user, day);
            marked = done.IsSuccess ? done.Value : 0;

            return done.IsSuccess
                ? Result.Success(true)
                : Result.Failure<bool>(done.Error!);
        }, () => marked == 0
            ? "Nobody needed marking. Rows that need review, days off and holidays are left as they are."
            : $"{marked} marked present. Rows that need review are left as they are.");
    }

    private async Task FinaliseAsync()
    {
        if (Day is not { } day)
        {
            return;
        }

        var sure = (Ask ?? ((heading, message) => ConfirmBox.Ask(Window.GetWindow(this), heading, message, "Finalise day", "Not yet")))(
            "Finalise this day?", $"{IndianFormat.Date(day)} will be used by payroll. Only the Principal can change it after that.");

        if (sure)
        {
            await RunAsync(async () =>
            {
                var done = await new FinaliseDateAction(_work, _clock).RunAsync(_user, day);

                return done.IsSuccess ? Result.Success(true) : Result.Failure<bool>(done.Error!);
            }, () => _page?.All.Count(one => !one.IsFinal) is > 0 and var left
                ? $"Made final. {left} still not final, as they have no result yet."
                : "The day is final.");
        }
    }

    private async Task RunAsync(Func<Task<Result>> work, Func<string> saved)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        _done.Text = _problem.Text = string.Empty;

        try
        {
            var result = await work();

            if (!result.IsSuccess)
            {
                _problem.Text = result.Error!.Message;
                return;
            }

            await ReadDayAsync();
            _done.Text = saved();
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task DecideLateAsync()
    {
        if (_chosen is not { } line || _page is not { } page)
        {
            return;
        }

        var window = new LatePunchWindow($"{line.Name} on {IndianFormat.Date(page.Day)}", line.ReviewReason ?? string.Empty)
        {
            Owner = Window.GetWindow(this),
        };

        if (window.ShowDialog() != true || window.Chosen is not { } choice)
        {
            return;
        }

        await RunAsync(
            () => new DecideLatePunchAction(_work, _clock).RunAsync(_user, line.StaffId, page.Day, choice, window.Reason),
            () => $"{line.Name} was decided for {IndianFormat.Date(page.Day)}.");
    }

    // A person who may add leave (the school's choice, DEC-112) reaches it from here. A Receptionist cannot open UI-37.
    private async void OpenLeave()
    {
        if (_chosen is not { } line)
        {
            return;
        }

        var rights = await new ReadLeaveRightsAction(_work).RunAsync(_user);

        if (!rights.IsSuccess || !rights.Value.MayRecord)
        {
            _problem.Text = rights.IsSuccess ? AttendanceRules.LeaveNotYours : rights.Error!.Message;
            return;
        }

        var tab = new LeaveTab(_work, _clock, _user);
        await tab.ShowAsync(line.StaffId, true, true);
        var window = new Window
        {
            Title = $"Leave: {line.Name}",
            Content = new ScrollViewer { Content = tab, Margin = new Thickness(16) },
            Width = 520,
            Height = 560,
            Owner = Window.GetWindow(this),
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        window.SetResourceReference(Control.BackgroundProperty, "Surface");
        CloseOnEscape(window);
        window.ShowDialog();
        await ReadDayAsync();
    }

    private async Task LoadMonthAsync()
    {
        if (_monthName.SelectedIndex < 0 || _year.SelectedItem is not string year)
        {
            return;
        }

        var read = await new ReadStaffMonthAction(_work).RunAsync(_user, int.Parse(year, CultureInfo.InvariantCulture), _monthName.SelectedIndex + 1);

        if (!read.IsSuccess)
        {
            _problem.Text = read.Error!.Message;
            return;
        }

        _month.Replace(read.Value.Select(line => new MonthRow(line)));
    }

    private sealed record BadRow(BadPunch Line)
    {
        public string Time => Line.At.ToString("dd MMM yyyy, HH:mm:ss", CultureInfo.InvariantCulture);

        public string Machine => Line.Machine;

        public string MachineUserId => Line.MachineUserId;

        public string Staff => Line.Staff ?? "Not matched";
    }

    private sealed record UnmatchedRow(UnmatchedLine Line)
    {
        public string Machine => Line.Machine;

        public string MachineUserId => Line.MachineUserId;

        public string Punches => Line.Punches.ToString(CultureInfo.InvariantCulture);
    }

    private sealed record Row(StaffDayLine Line)
    {
        public string Name => $"{Line.Name} ({Line.StaffNo})";

        public string Reason => Line.ReviewReason ?? string.Empty;

        public string FirstIn => Line.FirstIn is { } time ? time.ToString("h:mm tt", CultureInfo.InvariantCulture) : "-";

        public string LastOut => Line.LastOut is { } time ? time.ToString("h:mm tt", CultureInfo.InvariantCulture) : "-";

        public string Hours => Line.WorkedMinutes is { } minutes ? $"{minutes / 60}:{minutes % 60:00}" : "-";

        public string Status => (Line.Status is { } status ? MarkRules.Words(status) : "Not marked") + (Line.IsFinal ? " (final)" : string.Empty);

        public string Source => Line.Source switch
        {
            DaySource.Machine => "Machine",
            DaySource.Manual => "By hand",
            DaySource.Calendar => "Calendar",
            _ => "-",
        };
    }

    private sealed record MonthRow(StaffMonthLine Line)
    {
        public string Name => $"{Line.Name} ({Line.StaffNo})";

        public int Present => Line.Present;

        public int Late => Line.Late;

        public int HalfDay => Line.HalfDay;

        public int Absent => Line.Absent;

        public int PaidLeave => Line.PaidLeave;

        public int UnpaidLeave => Line.UnpaidLeave;

        public int Holidays => Line.Holidays;

        public int DaysOff => Line.WeeklyOff;

        public string Hours => $"{Line.WorkedMinutes / 60}:{Line.WorkedMinutes % 60:00}";

        public int ToReview => Line.NeedsReview;
    }
}
