using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.DailyBook;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Reports;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI14_CollectFee;
using SchoolManager.Desktop.Screens.UI24_CountCash;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI22_DailyBook;

/// <summary>
/// UI-22: one day's money. Money in is on the left and money out on the right, with the cash that should be
/// in the box, and the money that never touches it, below. An expense or a cash movement can be cancelled
/// from its line.
/// </summary>
public sealed class DailyBookView : UserControl, IPageFooter, IFitsNarrow
{
    public const string Loading = "Loading the daily book...";
    public const string NothingIn = "No money came in on this day.";
    public const string NothingOut = "No money went out on this day.";

    private static readonly DateOnly FirstDay = new(2000, 1, 1);

    private readonly ReadDailyBookAction _read;
    private readonly CurrentUser _user;
    private readonly IClock _clock;
    private readonly BookDrawer _drawer;
    private readonly DatePicker _day;
    private readonly Button _before;
    private readonly Button _after;
    private readonly Button _addExpense;
    private readonly Button _cashToBank;
    private readonly CountCashDrawer _counting;
    private readonly Button _count;
    private readonly Button _reopen;
    private readonly ReportParts? _reports;
    private readonly Button _print;
    private readonly Panel _head;
    private bool _printing;
    private readonly MessageBar _message = new() { Name = "BookMessage", Margin = new Thickness(0, 0, 0, 8) };
    private readonly ContentControl _body = new() { Name = "BookBody", IsTabStop = false };
    private DateOnly _date;
    private int _asked;
    private bool _filling;
    private Task _latest = Task.CompletedTask;

    /// <param name="reports">What prints the day. Null where there is no printing, as in checks of other things.</param>
    public DailyBookView(IDailyBookStore store, CurrentUser user, IClock clock, ReportParts? reports = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(clock);
        _read = new ReadDailyBookAction(store);
        _user = user;
        _clock = clock;
        _date = clock.Today;
        _reports = reports;
        Focusable = false;
        _day = FormParts.Date(_date);
        _day.DisplayDateStart = FirstDay.ToDateTime(TimeOnly.MinValue);
        _day.Name = "BookDay";
        AutomationProperties.SetName(_day, "Day");
        _before = FormParts.Button("‹", "SecondButton", () => Go(-1));
        _before.Name = "DayBefore";
        AutomationProperties.SetName(_before, "Day before");
        _after = FormParts.Button("›", "SecondButton", () => Go(1));
        _after.Name = "DayAfter";
        AutomationProperties.SetName(_after, "Day after");
        _addExpense = FormParts.Button("Add expense", "MainButton", async () => await OpenExpenseAsync());
        _addExpense.Name = "AddExpense";
        _cashToBank = FormParts.Button("Cash to bank", "SecondButton", OpenMovement);
        _cashToBank.Name = "CashToBank";
        _drawer = new BookDrawer(store, user, clock);
        _drawer.Changed += async (_, said) => await ShowChangeAsync(said);
        _counting = new CountCashDrawer(store, user, clock);
        _counting.Changed += async (_, said) => await ShowChangeAsync(said);
        _count = FormParts.Button("Count cash", "SecondButton", async () => await CountAsync());
        _count.Name = "CountCash";
        _reopen = FormParts.Button("Reopen day", "SecondButton", Reopen);
        _reopen.Name = "ReopenDay";
        _count.Visibility = _reopen.Visibility = Visibility.Collapsed;
        _print = FormParts.Button("Print", "SecondButton", async () => await PrintAsync());
        _print.Name = "PrintBook";
        _print.Visibility = Visibility.Collapsed;
        _count.Margin = _reopen.Margin = _print.Margin = new Thickness(16, 0, 0, 0);
        _day.SelectedDateChanged += (_, _) =>
        {
            if (!_filling && _day.SelectedDate is { } chosen)
            {
                Show(DateOnly.FromDateTime(chosen));
            }
        };


        // The day and its buttons wrap onto a second row in a narrow window, with 4 between the rows; the space under the head is 8, so 12 in all as before.
        var head = _head = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        _before.Margin = new Thickness(0, 0, 8, 4);
        _day.Margin = new Thickness(0, 0, 8, 4);
        // The space between the parts is on the right of the one before, so a part that goes onto a second row starts at the left edge (Issue 253).
        _after.Margin = new Thickness(0, 0, 16, 4);
        _count.Margin = _reopen.Margin = new Thickness(0, 0, 16, 4);
        // The last part keeps nothing on its right, so it does not wrap onto a second row for room it does not need (BUG-848).
        _print.Margin = new Thickness(0, 0, 0, 4);
        head.Children.Add(_before);
        head.Children.Add(_day);
        head.Children.Add(_after);
        head.Children.Add(_count);
        head.Children.Add(_reopen);
        head.Children.Add(_print);

        var page = new Grid();
        var column = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(_message, Dock.Top);
        column.Children.Add(head);
        column.Children.Add(_message);
        var scroll = new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        column.Children.Add(scroll);
        page.Children.Add(column);
        page.Children.Add(_drawer);
        page.Children.Add(_counting);

        if (reports is not null)
        {
            Export = new ExportDrawer(reports.Output, user);
            Export.Said += (_, news) =>
            {
                _message.Kind = news.IsGood ? MessageKind.Success : MessageKind.Problem;
                _message.Text = news.Text;
            };
            // The day stays as it is while its drawer is open, because the drawer prints what it was opened with.
            Export.Closed += (_, _) =>
            {
                _head.IsEnabled = true;
                _print.Focus();
                MainButtonChanged?.Invoke(this, EventArgs.Empty);
            };
            page.Children.Add(Export);
            Export.Beside = scroll;
            Export.KeepClear(head);
            Export.KeepClear(_message);
        }

        // While a drawer is open the page stops where it starts, and nothing of the day or its buttons is covered (Issue 253).
        foreach (var panel in new[] { _drawer.Panel, _counting.Panel })
        {
            panel.Beside = scroll;
            panel.KeepClear(head);
            panel.KeepClear(_message);
        }

        Content = page;
        PageRoom.Fill(this);
        Loaded += OnFirstLoaded;
    }

    public event EventHandler? MainButtonChanged;

    /// <summary>The Daily book fits a window down to 540 wide: the head wraps, and the money in and out, and the totals, stand one above the other when there is no room for two columns (Issue 253).</summary>
    public bool FitsNarrow => true;

    /// <summary>Add expense. Missing for a role that may only look.</summary>
    public Button? MainButton => MayAdd ? _addExpense : null;

    public Button? SecondButton => MayAdd ? _cashToBank : null;

    public Button? NewButton => MainButton;

    public string Status { get; private set; } = string.Empty;

    public BookDrawer Side => _drawer;

    public CountCashDrawer Counting => _counting;

    /// <summary>Prints the day. Null where there is no printing.</summary>
    public ExportDrawer? Export { get; }

    /// <summary>Print of the page, or of its drawer while that is open. Ctrl+P presses it.</summary>
    public Button? PrintButton => Export is { IsOpen: true } open ? open.PrintNow
        : _print.Visibility == Visibility.Visible ? _print : null;

    /// <summary>The day on the screen.</summary>
    public DateOnly Date => _date;

    /// <summary>What was asked for is on the screen.</summary>
    public bool IsReady => _latest.IsCompleted && !_printing && _drawer.IsReady && _counting.IsReady && Export?.IsReady != false;

    private bool MayAdd => RolePermissions.For(_user.Role, DailyBookRules.Create) != Grant.No;

    /// <summary>The words that say what happened to the cash of the day, for the footer.</summary>
    public static string ExpectedNote(DailyBookDay day)
    {
        ArgumentNullException.ThrowIfNull(day);

        return day.Count is { } count
            ? count.Gap == Money.Zero
                ? $"Counted {IndianFormat.Rupees(count.Counted)}. The count is right."
                : $"Counted {IndianFormat.Rupees(count.Counted)}: {IndianFormat.Rupees(count.Gap < Money.Zero ? Money.Zero - count.Gap : count.Gap)} {(count.Gap < Money.Zero ? "short" : "extra")}."
            : $"Expected cash: {IndianFormat.Rupees(day.Expected)}";
    }

    // One drawer at a time.
    private async Task OpenExpenseAsync()
    {
        if (CloseExport() && _counting.RequestClose())
        {
            await _drawer.OpenExpenseAsync();
        }
    }

    private void OpenMovement()
    {
        if (CloseExport() && _counting.RequestClose())
        {
            _drawer.OpenMovement();
        }
    }

    private void Cancel(BookEntry entry)
    {
        if (CloseExport() && _counting.RequestClose())
        {
            _drawer.OpenCancel(entry);
        }
    }

    private async Task CountAsync()
    {
        if (CloseExport() && _drawer.RequestClose())
        {
            await _counting.OpenCountAsync(_date);
        }
    }

    private void Reopen()
    {
        if (CloseExport() && _drawer.RequestClose())
        {
            _counting.OpenReopen(_date);
        }
    }

    private bool CloseExport() => Export is not { IsOpen: true } open || open.RequestClose();

    private async Task PrintAsync()
    {
        if (_printing || Export is null || !_drawer.RequestClose() || !_counting.RequestClose())
        {
            return;
        }

        _printing = true;
        _head.IsEnabled = false;
        _message.Text = string.Empty;

        try
        {
            var made = await _reports!.Maker.MakeAsync(_user, new ReportRequest(ReportKind.DailyBook, new(_date, _date)));

            if (made.IsSuccess)
            {
                await Export.AskPrinterAsync(made.Value);
            }
            else
            {
                _message.Kind = MessageKind.Problem;
                _message.Text = made.Error!.Message;
            }
        }
        finally
        {
            _printing = false;
            _head.IsEnabled = !Export.IsOpen;
        }

        if (!Export.IsOpen)
        {
            _print.Focus();
        }

        MainButtonChanged?.Invoke(this, EventArgs.Empty);
    }

    // Count cash on a day that is open, Reopen on one that is counted, each for who may (RULE-30).
    private void ShowCountButtons(DailyBookDay? day)
    {
        var count = day is { Count: null } && day.Date >= DailyBookRules.Earliest(_clock.Today)
            && RolePermissions.For(_user.Role, CountCashRules.Close) != Grant.No;
        var reopen = day?.Count is not null && RolePermissions.For(_user.Role, CountCashRules.Reopen) != Grant.No;
        _count.Visibility = count ? Visibility.Visible : Visibility.Collapsed;
        _reopen.Visibility = reopen ? Visibility.Visible : Visibility.Collapsed;
        _print.Visibility = day is not null && _reports is not null
            && RolePermissions.For(_user.Role, MoneyReportsAction.Permission) == Grant.Yes
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    /// <summary>The day to open on, instead of today. Called before the page is shown.</summary>
    public void StartAt(DateOnly date) => _date = date;

    /// <summary>As if the user pressed "Count cash".</summary>
    public Task OpenCountAsync() => CountAsync();

    private void OnFirstLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnFirstLoaded;
        Show(_date);
    }

    private void Go(int days) => Show(_date.AddDays(days));

    private void Show(DateOnly date)
    {
        // The days after today have nothing in them yet, and there was no school book before 2000.
        _date = date > _clock.Today ? _clock.Today : date < FirstDay ? FirstDay : date;
        _filling = true;
        _day.SelectedDate = _date.ToDateTime(TimeOnly.MinValue);
        _day.DisplayDateEnd = _clock.Today.ToDateTime(TimeOnly.MinValue);
        _filling = false;
        Switch(_before, _date > FirstDay, _after);
        Switch(_after, _date < _clock.Today, _before);
        _latest = ReadAsync();
    }

    // An arrow that is switched off under the keyboard hands it to the other one (DEC-48).
    private static void Switch(Button arrow, bool on, Button other)
    {
        var had = !on && KeyboardPlace.IsOn(arrow);
        arrow.IsEnabled = on;

        if (had)
        {
            KeyboardPlace.Return(arrow, other);
        }
    }

    private async Task ReadAsync()
    {
        var asked = ++_asked;
        var date = _date;
        _body.Content = FormParts.Text(Loading);
        ShowCountButtons(null);
        var read = await _read.RunAsync(_user, date);

        // Only the answer to the last question is shown.
        if (asked != _asked)
        {
            return;
        }

        if (!read.IsSuccess)
        {
            _message.Kind = MessageKind.Problem;
            _message.Text = read.Error!.Message;
            _body.Content = TryAgain();
            return;
        }

        _message.Text = string.Empty;
        _body.Content = Page(read.Value);
        ShowCountButtons(read.Value);
        Status = ExpectedNote(read.Value);
        MainButtonChanged?.Invoke(this, EventArgs.Empty);
    }

    private Button TryAgain()
    {
        var again = FormParts.Button("Try again", "SecondButton", () =>
        {
            // The button goes away, so the keyboard moves first (DEC-48).
            (_before.IsEnabled ? _before : _after).Focus();
            Show(_date);
        });
        again.Name = "TryAgain";
        again.HorizontalAlignment = HorizontalAlignment.Left;
        return again;
    }

    // What was done stays in the message bar, until the next change.
    private async Task ShowChangeAsync(string said)
    {
        _latest = ReadAsync();
        await _latest;
        _message.Kind = MessageKind.Success;
        _message.Text = said;
        _addExpense.Focus();
    }

    // ---- The page ----

    private StackPanel Page(DailyBookDay day)
    {
        var lists = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        lists.ColumnDefinitions.Add(new ColumnDefinition());
        lists.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        lists.ColumnDefinitions.Add(new ColumnDefinition());
        var money = Lines(day.Entries.Where(entry => entry.IsIn).ToList(), NothingIn);
        var paid = Lines(day.Entries.Where(entry => !entry.IsIn).ToList(), NothingOut);
        var left = FormParts.Card("Money in", money);
        var right = FormParts.Card("Money out", paid);
        lists.Children.Add(left);
        lists.Children.Add(right);
        SideBySide(lists, left, right, 12, 340);

        var page = new StackPanel();
        page.Children.Add(lists);
        page.Children.Add(Totals(day));
        return page;
    }

    private StackPanel Lines(IReadOnlyList<BookEntry> entries, string empty)
    {
        var lines = new StackPanel();

        if (entries.Count == 0)
        {
            lines.Children.Add(FormParts.Text(empty, "Label"));
        }

        foreach (var entry in entries)
        {
            lines.Children.Add(Line(entry));
        }

        return lines;
    }

    private DockPanel Line(BookEntry entry)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };

        if (entry.CancelRefusal is null && !entry.IsReversal && entry.Tag != "Cancelled")
        {
            var cancel = FormParts.Button("Cancel", "SecondButton", () => Cancel(entry));
            cancel.Height = 32;
            cancel.Margin = new Thickness(8, 0, 0, 0);
            cancel.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(cancel, $"Cancel {DailyBookRules.Words(entry)}");
            DockPanel.SetDock(cancel, Dock.Right);
            row.Children.Add(cancel);
        }

        var amount = FormParts.Text(IndianFormat.Rupees(entry.Amount));
        amount.TextWrapping = TextWrapping.NoWrap;
        amount.VerticalAlignment = VerticalAlignment.Center;
        amount.Margin = new Thickness(12, 0, 0, 0);
        DockPanel.SetDock(amount, Dock.Right);
        row.Children.Add(amount);

        var words = new StackPanel();
        words.Children.Add(FormParts.Text(DailyBookRules.Words(entry)));
        words.Children.Add(FormParts.Text(Detail(entry), "Label"));
        row.Children.Add(words);

        if (entry.Tag.Length > 0)
        {
            var pill = new StatusPill
            {
                Content = entry.Tag,
                Kind = Kind(entry),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0),
            };
            DockPanel.SetDock(pill, Dock.Right);
            row.Children.Insert(row.Children.Count - 1, pill);
        }

        return row;
    }

    // Who, and how it was paid. Money that did not touch the box says so.
    private static string Detail(BookEntry entry) => string.Join(
        ". ",
        new[]
        {
            entry.Source == BookSource.CashMovement ? null : entry.About,
            entry.InCash ? "Cash" : $"{CollectFeeView.NameOf(entry.Mode)}, not in the cash box",
        }.Where(part => !string.IsNullOrEmpty(part)));

    private static StatusKind Kind(BookEntry entry) => entry.Tag switch
    {
        "Pending" => StatusKind.Warning,
        "Cleared" => StatusKind.Success,
        _ => StatusKind.Neutral,
    };

    private static Border Totals(DailyBookDay day)
    {
        var cash = new StackPanel();
        var others = new StackPanel();

        void Add(Panel to, string words, Money amount, string style = "Body") =>
            to.Children.Add(Pair(words, amount, style));

        Add(cash, "Opening cash", day.Opening);
        Add(cash, "Cash in", day.CashIn);
        Add(cash, "Cash out", day.CashOut);
        Add(cash, "Expected cash", day.Expected, "SectionTitle");

        if (day.Count is { } count)
        {
            Add(cash, "Counted cash", count.Counted);
            Add(cash, count.Gap < Money.Zero ? "Short" : "Extra", count.Gap < Money.Zero ? Money.Zero - count.Gap : count.Gap);

            if (!string.IsNullOrEmpty(count.Note))
            {
                cash.Children.Add(FormParts.Text(count.Note, "Label"));
            }
        }

        void Three(string words, ModeTotals totals)
        {
            Add(others, $"{words} received", totals.Received);
            Add(others, $"{words} paid out", totals.PaidOut);
            Add(others, $"{words} net", totals.Net);
        }

        Three("UPI", day.Upi);
        Three("Card", day.Card);
        Three("Bank", day.Bank);
        Add(others, "Cheques cleared", day.ClearedCheques);
        Add(others, "Cheques pending (not received yet)", day.PendingCheques);

        var grid = new Grid();
        var left = new StackPanel();
        left.Children.Add(FormParts.Text("Cash", "SectionTitle", 8));
        left.Children.Add(cash);
        var right = new StackPanel();
        right.Children.Add(FormParts.Text("Other money", "SectionTitle", 8));
        right.Children.Add(others);
        grid.Children.Add(left);
        grid.Children.Add(right);
        SideBySide(grid, left, right, 24, 270);

        return FormParts.Card("Totals", grid);
    }

    /// <summary>
    /// Two parts side by side with a gap between them, as before. When the room is less than the least width of each part twice, with the gap,
    /// the second goes under the first, with the same gap, and nothing is cut (Issue 253).
    /// </summary>
    private static void SideBySide(Grid grid, FrameworkElement left, FrameworkElement right, double gap, double least)
    {
        bool? narrow = null;

        void Arrange()
        {
            var now = grid.ActualWidth > 0 && grid.ActualWidth < (2 * least) + gap;

            if (narrow == now)
            {
                return;
            }

            narrow = now;
            grid.ColumnDefinitions.Clear();
            grid.RowDefinitions.Clear();

            if (now)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Grid.SetColumn(left, 0);
                Grid.SetRow(left, 0);
                Grid.SetColumn(right, 0);
                Grid.SetRow(right, 1);
                right.Margin = new Thickness(0, gap, 0, 0);
            }
            else
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(gap) });
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                Grid.SetColumn(left, 0);
                Grid.SetRow(left, 0);
                Grid.SetColumn(right, 2);
                Grid.SetRow(right, 0);
                right.Margin = default;
            }
        }

        Arrange();
        grid.SizeChanged += (_, _) => Arrange();
    }

    private static DockPanel Pair(string words, Money amount, string style)
    {
        var value = FormParts.Text(IndianFormat.Rupees(amount), style);
        value.TextWrapping = TextWrapping.NoWrap;
        value.Margin = new Thickness(12, 0, 0, 0);
        DockPanel.SetDock(value, Dock.Right);
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        row.Children.Add(value);
        row.Children.Add(FormParts.Text(words, style));
        return row;
    }
}
