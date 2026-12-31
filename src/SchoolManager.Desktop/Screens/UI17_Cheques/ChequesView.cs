using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Threading;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI17_Cheques;

/// <summary>The words and colours of a cheque.</summary>
public static class ChequeWords
{
    public const string NoNumber = "No number";

    public static StatusKind KindOf(ChequeStatus status) => status switch
    {
        ChequeStatus.Pending => StatusKind.Warning,
        ChequeStatus.Cleared => StatusKind.Success,
        ChequeStatus.Bounced => StatusKind.Danger,
        _ => StatusKind.Neutral,
    };

    /// <summary>The cheque in a sentence. One without a number is named by its receipt.</summary>
    public static string NameOf(ChequeRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.ChequeNumber is { } number ? $"Cheque {number}" : $"The cheque of receipt {row.ReceiptNumber}";
    }
}

/// <summary>One line of the table.</summary>
public sealed record ChequeLine(ChequeRow Row, CurrentUser User)
{
    public string Number => Row.ChequeNumber ?? ChequeWords.NoNumber;

    public string ReceivedOn => IndianFormat.Date(Row.ReceivedOn);

    public string Student => Row.Student;

    public string Amount => IndianFormat.Rupees(Row.Amount);

    public string Waiting => Row.DaysWaiting?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;

    public string Status => Row.Status.ToString();

    public StatusKind Kind => ChequeWords.KindOf(Row.Status);

    public Visibility ClearShown => ChequeRules.ClearRefusal(User, Row.Status) is null ? Visibility.Visible : Visibility.Collapsed;

    // A receipt that was paid back is refused with its reason in the drawer.
    public Visibility BounceShown => ChequeRules.BounceRefusal(User, Row.Status, isRefunded: false) is null ? Visibility.Visible : Visibility.Collapsed;

    public string ClearHelp => $"{ChequeWords.NameOf(Row)}: Cleared";

    public string BounceHelp => $"{ChequeWords.NameOf(Row)}: Bounced";
}

/// <summary>UI-17: the cheques, the pending ones first, each with Cleared and Bounced in its row.</summary>
public sealed class ChequesView : UserControl, IPageFooter, IFitsNarrow
{
    private static readonly TimeSpan WaitWhileTyping = TimeSpan.FromMilliseconds(250);

    private readonly ReadChequesAction _read;
    private readonly CurrentUser _user;
    private readonly ListPage _list = new() { EmptyText = "No cheques yet", LoadingText = "Loading cheques..." };
    private readonly ListTable _table = new();
    private readonly ComboBox _status;
    private readonly TextBox _text = FormParts.Box();
    private readonly DispatcherTimer _typing = new() { Interval = WaitWhileTyping };
    private readonly PagedRows<ChequeLine> _rows = new PagedRows<ChequeLine>([])
        .SortBy(nameof(ChequeLine.Number), line => line.Number)
        .SortBy(nameof(ChequeLine.ReceivedOn), line => (line.Row.ReceivedOn, line.Row.ReceiptId))
        .SortBy(nameof(ChequeLine.Student), line => line.Student)
        .SortBy(nameof(ChequeLine.Amount), line => line.Row.Amount.Paise)
        .SortBy(nameof(ChequeLine.Waiting), line => line.Row.DaysWaiting ?? -1)
        .SortBy(nameof(ChequeLine.Status), line => line.Row.Status);

    private bool _filling;
    private int _asked;
    private Task _latest = Task.CompletedTask;

    public ChequesView(IChequeRecords records, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(user);
        _read = new ReadChequesAction(records);
        _user = user;
        Focusable = false;
        _status = FormParts.List(
            [new Pick<ChequeStatus?>(null, "All"), .. Enum.GetValues<ChequeStatus>().Select(status => new Pick<ChequeStatus?>(status, status.ToString()))]);
        _status.SelectedIndex = 0;
        _status.Name = "ChequeStatusFilter";
        _text.Name = "ChequeSearch";

        var number = FormParts.Column("Cheque number", nameof(ChequeLine.Number), 2, wraps: true);
        var received = FormParts.Column("Received on", nameof(ChequeLine.ReceivedOn), 120, isShare: false);
        var student = FormParts.Column("Student", nameof(ChequeLine.Student), 3, wraps: true);
        var waiting = FormParts.Column("Days waiting", nameof(ChequeLine.Waiting), 124, isShare: false, isNumber: true);
        var status = FormParts.PillColumn("Status", nameof(ChequeLine.Status), nameof(ChequeLine.Kind), 124);
        student.MinWidth = 120;
        _table.Columns.Add(number);
        _table.Columns.Add(received);
        _table.Columns.Add(student);
        _table.Columns.Add(FormParts.Column("Amount", nameof(ChequeLine.Amount), 110, isShare: false, isNumber: true));
        _table.Columns.Add(waiting);
        _table.Columns.Add(status);
        _table.Columns.Add(Buttons());

        // A narrow window hides these first, in this order (DEC-152). Name, amount and the buttons stay; what is hidden is in the drawer.
        _table.Spare.Add(waiting);
        _table.Spare.Add(received);
        _table.Spare.Add(number);
        _table.Spare.Add(status);
        _table.Source = _rows;
        _table.RowOpened += async (_, row) =>
        {
            await Side!.OpenAsync(((ChequeLine)row).Row);

            // A panel that stays open keeps its own cheque marked in the list (BUG-735).
            if (Side.ShownId is { } shown && _rows.All.FirstOrDefault(line => line.Row.ReceiptId == shown) is { } open)
            {
                _table.SelectedItem = open;
            }
        };
        _table.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnRowButton));

        var filters = Filters();
        _list.Filters = filters;
        _list.Table = _table;
        _list.Source = _rows;
        _list.RetryClicked += (_, _) => Search();
        _list.ClearFiltersClicked += (_, _) => Clear();
        Side = new ChequeDrawer(records, user);
        Side.Changed += async (_, said) => await ShowChangeAsync(said);
        Side.Panel.Beside = _table;
        Side.Panel.KeepClear(filters);

        var page = new Grid();
        page.Children.Add(_list);
        page.Children.Add(Side);
        Content = page;
        PageRoom.Fill(this);

        _status.SelectionChanged += (_, _) =>
        {
            if (!_filling)
            {
                Search();
            }
        };
        _text.TextChanged += (_, _) =>
        {
            if (!_filling)
            {
                _typing.Stop();
                _typing.Start();
            }
        };
        _typing.Tick += (_, _) => Search();
        Loaded += OnFirstLoaded;
        Unloaded += (_, _) => _typing.Stop();
    }

    public event EventHandler? MainButtonChanged;

    /// <summary>The page fits a window of half a screen: the boxes wrap and the spare columns hide (Issue 253).</summary>
    public bool FitsNarrow => true;

    public ChequeDrawer Side { get; }

    /// <summary>The page has no main button: its buttons are in the rows.</summary>
    public Button? MainButton => null;

    public string Status { get; private set; } = string.Empty;

    /// <summary>What the filters ask for is on the screen.</summary>
    public bool IsReady => !_typing.IsEnabled && _latest.IsCompleted && Side.IsReady;

    /// <summary>How many of the cheques shown still wait, and their money. It is not received yet (REQ-42).</summary>
    public static string WaitingNote(IReadOnlyCollection<ChequeRow> rows)
    {
        var waiting = rows.Where(row => row.Status == ChequeStatus.Pending).ToList();
        var money = IndianFormat.Rupees(waiting.Aggregate(Money.Zero, (sum, row) => sum + row.Amount));

        return waiting.Count switch
        {
            0 => string.Empty,
            1 => $"1 cheque is waiting: {money}",
            _ => $"{IndianFormat.Count(waiting.Count)} cheques are waiting: {money}",
        };
    }

    /// <summary>Only the cheques that still wait, as Home counts them. Called before the page is shown.</summary>
    public void ShowWaiting()
    {
        _filling = true;
        _status.SelectedIndex = 1 + (int)ChequeStatus.Pending;
        _filling = false;
    }

    private void OnFirstLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnFirstLoaded;
        Search();
    }

    private async void OnRowButton(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is Button { DataContext: ChequeLine line, Tag: ChequeStatus asked })
        {
            e.Handled = true;
            _table.SelectedItem = line;
            await Side.OpenAsync(line.Row, asked);
        }
    }

    // The box is ready for the next cheque number. What was done stays in the footer until the next search.
    private async Task ShowChangeAsync(string said)
    {
        Search(_rows.Page);
        await _latest;
        Status = said;
        MainButtonChanged?.Invoke(this, EventArgs.Empty);
        _text.Focus();
        _text.SelectAll();
    }

    private void Search(int page = 1) => _latest = SearchAsync(page);

    private async Task SearchAsync(int page)
    {
        _typing.Stop();

        // Only the answer to the last question is shown.
        var asked = ++_asked;
        var reading = _read.RunAsync(_user, new ChequeFilter((_status.SelectedItem as Pick<ChequeStatus?>)?.Value, _text.Text));

        // The old rows stay for a short wait, so the table does not blink at every letter.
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

        var rows = read.IsSuccess ? read.Value.Rows : [];
        _rows.Replace(rows.Select(row => new ChequeLine(row, _user)));
        _rows.Page = page;
        _list.State = !read.IsSuccess ? ListState.Error
            : rows.Count > 0 ? ListState.Rows
            : read.Value.Any ? ListState.NoMatch : ListState.Empty;
        Status = WaitingNote(rows);
        MainButtonChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Clear()
    {
        _filling = true;
        _status.SelectedIndex = 0;
        _text.Text = string.Empty;
        _filling = false;
        Search();
        _text.Focus();
    }

    private FilterRow Filters()
    {
        var row = new FilterRow();
        var status = new FieldLabel { Label = "Status", Content = _status, Width = 150, Margin = new Thickness(0, 0, 12, 0) };
        var text = new FieldLabel { Label = "Cheque number, receipt number or name", Content = _text };
        FilterRow.SetShare(text, true);
        row.Children.Add(status);
        row.Children.Add(text);
        return row;
    }

    private static DataGridTemplateColumn Buttons()
    {
        var row = new FrameworkElementFactory(typeof(StackPanel));
        row.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        row.AppendChild(RowButton("Cleared", ChequeStatus.Cleared, nameof(ChequeLine.ClearShown), nameof(ChequeLine.ClearHelp)));
        row.AppendChild(RowButton("Bounced", ChequeStatus.Bounced, nameof(ChequeLine.BounceShown), nameof(ChequeLine.BounceHelp)));

        return new DataGridTemplateColumn
        {
            CanUserSort = false,
            HeaderStyle = (Style)System.Windows.Application.Current.FindResource("ColumnHeading"),
            CellTemplate = new DataTemplate { VisualTree = row },
            Width = new DataGridLength(188),
        };
    }

    private static FrameworkElementFactory RowButton(string text, ChequeStatus asks, string shown, string help)
    {
        var button = new FrameworkElementFactory(typeof(Button));
        button.SetResourceReference(StyleProperty, "SecondButton");
        button.SetValue(ContentProperty, text);
        button.SetValue(TagProperty, asks);
        button.SetValue(HeightProperty, 32.0);
        button.SetValue(PaddingProperty, new Thickness(8, 0, 8, 0));
        button.SetValue(MarginProperty, new Thickness(0, 0, 8, 0));
        button.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        button.SetBinding(VisibilityProperty, new Binding(shown) { Mode = BindingMode.OneWay });
        button.SetBinding(AutomationProperties.NameProperty, new Binding(help) { Mode = BindingMode.OneWay });
        return button;
    }
}
