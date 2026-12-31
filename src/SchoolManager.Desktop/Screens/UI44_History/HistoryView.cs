using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI44_History;

/// <summary>One line of the table.</summary>
public sealed record HistoryListLine(HistoryLine Line)
{
    public string When => FormParts.Moment(Line.At);

    public string User => Line.User;

    public string What => Line.What;

    public string About => Line.About ?? string.Empty;
}

/// <summary>
/// The rows of one page. A school can have half a million, so only the page on show is ever read, and
/// another page is asked for instead of being cut from a list.
/// </summary>
internal sealed class HistoryRows : IPagedRows
{
    private int _page = 1;

    public event EventHandler? Changed;

    /// <summary>Another page is wanted. The old one stays until <see cref="Show"/>.</summary>
    public event EventHandler<int>? PageAsked;

    /// <summary>The other order is wanted. True for the oldest first.</summary>
    public event EventHandler<bool>? OrderAsked;

    public IReadOnlyList<object> Rows { get; private set; } = [];

    public int Page
    {
        get => _page;
        set
        {
            var page = Math.Clamp(value, 1, PageCount);

            if (page != _page)
            {
                PageAsked?.Invoke(this, page);
            }
        }
    }

    public int PageCount => Math.Max(1, (Count + PageSize - 1) / PageSize);

    public int PageSize => PagedRows<HistoryListLine>.StandardPageSize;

    public int Count { get; private set; }

    public IReadOnlyDictionary<string, Money> Totals { get; } = new Dictionary<string, Money>();

    // Only the time can be sorted. The user and the type have filters.
    public void Sort(string column, bool descending) => OrderAsked?.Invoke(this, !descending);

    public void Show(HistoryPage page)
    {
        Rows = page.Lines.Select(line => new HistoryListLine(line)).ToArray<object>();
        Count = page.Count;
        _page = page.Page;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>UI-44: who did what and when. A row opens the old and new values. Nothing here changes anything.</summary>
public sealed class HistoryView : UserControl, IFitsNarrow
{
    private readonly ReadHistoryAction _read;
    private readonly CurrentUser _user;
    private readonly ListPage _list = new() { EmptyText = "No history yet", LoadingText = "Loading the history..." };
    private readonly HistoryRows _rows = new();
    private readonly DatePicker _from = FormParts.Date();
    private readonly DatePicker _to = FormParts.Date();
    private readonly FieldLabel _toField;
    private readonly ComboBox _who = FormParts.List([new Pick<long?>(null, "Everyone")]);
    private readonly ComboBox _kind;

    private bool _filling;
    private bool _oldestFirst;
    private int _asked;
    private FrameworkElement? _had;
    private Task _latest = Task.CompletedTask;
    private Task _users = Task.CompletedTask;

    public HistoryView(IHistoryRecords records, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(user);
        _read = new ReadHistoryAction(records);
        _user = user;
        Focusable = false;
        _toField = new FieldLabel { Label = "To", Content = _to };
        _kind = FormParts.List(
            [new Pick<HistoryKind?>(null, "All"), .. Enum.GetValues<HistoryKind>().Select(kind => new Pick<HistoryKind?>(kind, NameOf(kind)))]);
        _who.SelectedIndex = _kind.SelectedIndex = 0;
        _from.Name = "From";
        _to.Name = "To";
        _who.Name = "UserFilter";
        _kind.Name = "TypeFilter";

        var table = new ListTable();
        table.Columns.Add(FormParts.Column("When", nameof(HistoryListLine.When), 190, isShare: false));
        var userColumn = FormParts.Column("User", nameof(HistoryListLine.User), 2, canSort: false, wraps: true);
        var what = FormParts.Column("What was done", nameof(HistoryListLine.What), 3, canSort: false, wraps: true);
        var about = FormParts.Column("About", nameof(HistoryListLine.About), 3, canSort: false, wraps: true);
        what.MinWidth = 120;
        table.Columns.Add(userColumn);
        table.Columns.Add(what);
        table.Columns.Add(about);

        // In a half-width window or beside the side panel the About and User columns go first (Issue 253, DEC-152). The side panel has them.
        table.Spare.Add(about);
        table.Spare.Add(userColumn);
        table.Source = _rows;
        table.RowOpened += (_, row) => Side!.Open(((HistoryListLine)row).Line);

        var filters = Filters();
        _list.Filters = filters;
        _list.Table = table;
        _list.Source = _rows;
        _list.RetryClicked += (_, _) => Start();
        _list.ClearFiltersClicked += (_, _) => Clear();
        _rows.PageAsked += (_, page) => Search(page);
        _rows.OrderAsked += (_, oldestFirst) =>
        {
            _oldestFirst = oldestFirst;
            Search();
        };
        Side = new HistoryDrawer();
        Side.Panel.Beside = table;
        Side.Panel.KeepClear(filters);

        var page = new Grid();
        page.Children.Add(_list);
        page.Children.Add(Side);
        Content = page;
        PageRoom.Fill(this);

        _from.SelectedDateChanged += (_, _) => Chosen();
        _to.SelectedDateChanged += (_, _) => Chosen();
        _who.SelectionChanged += (_, _) => Chosen();
        _kind.SelectionChanged += (_, _) => Chosen();
        Loaded += OnFirstLoaded;
    }

    public HistoryDrawer Side { get; }

    /// <summary>Issue 253 (DEC-155): the boxes wrap, the spare columns are hidden, the open panel leaves the boxes clear.</summary>
    public bool FitsNarrow => true;

    /// <summary>What the filters ask for is on the screen.</summary>
    public bool IsReady => _latest.IsCompleted && _users.IsCompleted;

    private static string NameOf(HistoryKind kind) => kind switch
    {
        HistoryKind.Students => "Students",
        HistoryKind.Fees => "Fees and receipts",
        HistoryKind.School => "School and settings",
        HistoryKind.Users => "Logins and users",
        _ => "Backups and checks",
    };

    private void OnFirstLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnFirstLoaded;
        Start();
    }

    private void Start()
    {
        if (_who.Items.Count == 1 && _users.IsCompleted)
        {
            _users = ReadUsersAsync();
        }

        Search();
    }

    // If it fails, the list says so too, and Try again reads both.
    private async Task ReadUsersAsync()
    {
        var users = await _read.UsersAsync(_user);

        if (users.IsSuccess)
        {
            _filling = true;
            _who.ItemsSource = new List<Pick<long?>>(
                [new(null, "Everyone"), .. users.Value.Select(one => new Pick<long?>(one.Id, one.Name))]);
            _who.SelectedIndex = 0;
            _filling = false;
        }
    }

    private void Chosen()
    {
        if (!_filling)
        {
            Search();
        }
    }

    private void Search(int page = 1) => _latest = SearchAsync(page);

    private async Task SearchAsync(int page)
    {
        // Only the answer to the last question is shown.
        var asked = ++_asked;
        _had = Focused() ?? _had;
        DateOnly? from = Day(_from), to = Day(_to);
        _toField.Error = from > to ? ReadHistoryAction.WrongDates : string.Empty;

        if (from > to)
        {
            Show(new HistoryPage([], 0, 1, true), ListState.NoMatch);
            return;
        }

        var reading = _read.RunAsync(
            _user,
            new HistoryFilter(
                from, to, (_who.SelectedItem as Pick<long?>)?.Value, (_kind.SelectedItem as Pick<HistoryKind?>)?.Value, _oldestFirst),
            page);

        // The old rows stay for a short wait, so the table does not blink at every page.
        if (_list.State != ListState.Rows || await Task.WhenAny(reading, Task.Delay(ListPage.WaitBeforeLoadingText)) != reading)
        {
            if (asked != _asked)
            {
                return;
            }

            _list.State = ListState.Loading;
        }

        var read = await reading;

        if (asked != _asked)
        {
            return;
        }

        if (!read.IsSuccess)
        {
            Show(new HistoryPage([], 0, 1, true), ListState.Error);
            return;
        }

        Show(read.Value, read.Value.Count > 0 ? ListState.Rows : read.Value.Any ? ListState.NoMatch : ListState.Empty);
    }

    private void Show(HistoryPage page, ListState state)
    {
        _rows.Show(page);
        _list.State = state;

        // "Loading" hides the table and its buttons, and the last page switches Next off. The keyboard goes back
        // to where it was, or else to the first filter (DEC-48).
        var had = _had;
        _had = null;
        UpdateLayout();

        if (had is not null && (Focused() != had || !IsUsable(had)))
        {
            KeyboardPlace.Return(had, IsUsable(had) ? had : _from);
        }
    }

    private static bool IsUsable(FrameworkElement control) => control is { IsVisible: true, IsEnabled: true };

    // What has the keyboard in the list and its filters.
    private FrameworkElement? Focused() =>
        Window.GetWindow(this) is { } window && FocusManager.GetFocusedElement(window) is FrameworkElement control
        && control is Visual && _list.IsAncestorOf(control) ? control : null;

    private void Clear()
    {
        _filling = true;
        _from.SelectedDate = _to.SelectedDate = null;
        _who.SelectedIndex = _kind.SelectedIndex = 0;
        _filling = false;
        Search();
        _from.Focus();
    }

    private static DateOnly? Day(DatePicker box) => box.SelectedDate is { } day ? DateOnly.FromDateTime(day) : null;

    private FilterRow Filters()
    {
        FieldLabel Field(string label, UIElement box, double width) =>
            new() { Label = label, Content = box, Width = width, Margin = new Thickness(0, 0, 12, 0) };

        _toField.Width = 160;
        _toField.Margin = new Thickness(0, 0, 12, 0);
        var row = new FilterRow();
        row.Children.Add(Field("From", _from, 160));
        row.Children.Add(_toField);
        row.Children.Add(Field("User", _who, 220));
        row.Children.Add(Field("Type", _kind, 200));
        return row;
    }
}
