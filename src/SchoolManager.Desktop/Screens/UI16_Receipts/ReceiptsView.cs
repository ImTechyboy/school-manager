using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Reports;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI14_CollectFee;
using SchoolManager.Desktop.Screens.UI18_Refund;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI16_Receipts;

/// <summary>Where UI-16 reads, saves and prints.</summary>
public sealed record ReceiptParts(
    IReceiptRecords Records, IRefundStore Refunds, IReceiptStore Receipts, IPcSettings Pc, IReceiptPaper Paper, IClock Clock,
    Action<Exception> Log)
{
    /// <summary>For Excel and Print of the list.</summary>
    public ReportParts? Reports { get; init; }
}

/// <summary>The words and colours of a receipt's status.</summary>
public static class ReceiptWords
{
    public static string Of(ReceiptStatus status) => status.ToString();

    public static StatusKind KindOf(ReceiptStatus status) => status switch
    {
        ReceiptStatus.Valid => StatusKind.Success,
        ReceiptStatus.Pending => StatusKind.Warning,
        ReceiptStatus.Bounced => StatusKind.Danger,
        _ => StatusKind.Neutral,
    };
}

/// <summary>One line of the table.</summary>
public sealed record ReceiptListLine(ReceiptRow Row)
{
    public string Number => Row.Number;

    public string Date => IndianFormat.Date(Row.Date);

    public string Student => Row.Student;

    public string Class => Row.Class;

    public string Amount => IndianFormat.Rupees(Row.Total);

    public string PaidBy => CollectFeeView.NameOf(Row.PaidBy);

    public string Status => ReceiptWords.Of(Row.Status);

    public StatusKind Kind => ReceiptWords.KindOf(Row.Status);

    public string CollectedBy => Row.CollectedBy;

    /// <summary>Only money that counts is in the total.</summary>
    public bool Counts => Row.Status is ReceiptStatus.Valid or ReceiptStatus.Pending;
}

/// <summary>UI-16: the receipts of today, or of any other filter, and a drawer with one of them. A refund takes their place (UI-18).</summary>
public sealed class ReceiptsView : UserControl, IPageFooter, IFitsNarrow
{
    public const string TotalNote = "Cancelled and bounced receipts are not in the total.";

    private static readonly TimeSpan WaitWhileTyping = TimeSpan.FromMilliseconds(250);

    private readonly ReceiptParts _parts;
    private readonly Grid _page = new();
    private readonly ReadReceiptsAction _read;
    private readonly CurrentUser _user;
    private readonly ListPage _list = new() { EmptyText = "No receipts yet", LoadingText = "Loading receipts..." };
    private readonly ListTable _table = new();
    private readonly DatePicker _from;
    private readonly DatePicker _to;
    private readonly FieldLabel _toField;
    private readonly ComboBox _paidBy;
    private readonly ComboBox _status;
    private readonly TextBox _text = FormParts.Box();
    private readonly DispatcherTimer _typing = new() { Interval = WaitWhileTyping };
    private readonly PagedRows<ReceiptListLine> _rows = new PagedRows<ReceiptListLine>([])
        .SortBy(nameof(ReceiptListLine.Number), line => ReceiptNumber.Order(line.Number))
        .SortBy(nameof(ReceiptListLine.Date), line => (line.Row.Date, line.Row.Id))
        .SortBy(nameof(ReceiptListLine.Student), line => line.Student)
        .SortBy(nameof(ReceiptListLine.Class), line => (line.Row.ClassOrder, line.Class))
        .SortBy(nameof(ReceiptListLine.Amount), line => line.Row.Total.Paise)
        .SortBy(nameof(ReceiptListLine.PaidBy), line => line.PaidBy)
        .SortBy(nameof(ReceiptListLine.Status), line => line.Status)
        .SortBy(nameof(ReceiptListLine.CollectedBy), line => line.CollectedBy)
        .TotalOf(nameof(ReceiptListLine.Amount), line => line.Counts ? line.Row.Total : Money.Zero);

    private readonly ListExport? _export;

    private bool _filling;
    private ReceiptFilter _filter = new(null, null);
    private string _note = string.Empty;
    private int _asked;
    private Task _latest = Task.CompletedTask;
    private ReceiptRow? _toOpen;

    public ReceiptsView(ReceiptParts parts, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(user);
        _parts = parts;
        _read = new ReadReceiptsAction(parts.Records);
        _user = user;
        Focusable = false;
        _from = FormParts.Date(parts.Clock.Today);
        _to = FormParts.Date(parts.Clock.Today);
        _toField = new FieldLabel { Label = "To", Content = _to };
        _paidBy = FormParts.List(
            [new Pick<PaymentMode?>(null, "All"), .. Enum.GetValues<PaymentMode>().Select(mode => new Pick<PaymentMode?>(mode, CollectFeeView.NameOf(mode)))]);
        _status = FormParts.List(
            [new Pick<ReceiptStatus?>(null, "All"), .. Enum.GetValues<ReceiptStatus>().Select(status => new Pick<ReceiptStatus?>(status, ReceiptWords.Of(status)))]);
        _paidBy.SelectedIndex = _status.SelectedIndex = 0;
        _from.Name = "From";
        _to.Name = "To";
        _paidBy.Name = "PaidByFilter";
        _status.Name = "StatusFilter";
        _text.Name = "NumberOrName";

        _table.Columns.Add(FormParts.Column("Number", nameof(ReceiptListLine.Number), 136, isShare: false));
        _table.Columns.Add(FormParts.Column("Date", nameof(ReceiptListLine.Date), 120, isShare: false));
        var student = FormParts.Column("Student", nameof(ReceiptListLine.Student), 3, wraps: true);
        student.MinWidth = 120;
        var classColumn = FormParts.Column("Class", nameof(ReceiptListLine.Class), 2, wraps: true);
        _table.Columns.Add(student);
        _table.Columns.Add(classColumn);
        _table.Columns.Add(FormParts.Column("Amount", nameof(ReceiptListLine.Amount), 104, isShare: false, isNumber: true));
        var paidBy = FormParts.Column("Paid by", nameof(ReceiptListLine.PaidBy), 84, isShare: false);
        _table.Columns.Add(paidBy);
        _table.Columns.Add(FormParts.PillColumn("Status", nameof(ReceiptListLine.Status), nameof(ReceiptListLine.Kind), 124));
        var collectedBy = FormParts.Column("Collected by", nameof(ReceiptListLine.CollectedBy), 2);
        _table.Columns.Add(collectedBy);

        // When a side panel narrows the table, these go first, so the amounts and headings stay whole.
        _table.Spare.Add(collectedBy);
        _table.Spare.Add(classColumn);
        _table.Spare.Add(paidBy);
        _table.Spare.Add(_table.Columns[1]);

        // At 540 wide the receipt number goes last of all (Issue 253): the name, the amount and the status stay whole, and the number stands in the panel.
        _table.Spare.Add(_table.Columns[0]);
        _table.Source = _rows;
        _table.RowOpened += async (_, row) =>
        {
            await Side!.OpenAsync(((ReceiptListLine)row).Row);

            // A panel with a half-typed reason stays open when another row is pressed: the list marks the receipt of the panel (BUG-735).
            if (Side.ShownId is { } shown && _rows.All.FirstOrDefault(line => line.Row.Id == shown) is { } open)
            {
                _table.SelectedItem = open;
            }
        };

        var collect = FormParts.Button("Collect fee", "MainButton", () => CollectAsked?.Invoke(this, EventArgs.Empty));
        collect.Name = "FirstReceipt";
        _list.EmptyActions = collect;
        var filters = Filters();
        _list.Table = _table;
        _list.Source = _rows;
        _list.RetryClicked += (_, _) => Search();
        _list.ClearFiltersClicked += (_, _) => Clear();
        Side = new ReceiptDrawer(parts, user);
        Side.Cancelled += (_, _) => Search(_rows.Page);
        Side.RefundAsked += (_, id) => OpenRefund(id);
        Side.Panel.Beside = _table;
        _page.Children.Add(_list);
        _page.Children.Add(Side);

        if (parts.Reports is { } reports && RolePermissions.For(user.Role, FeeReportsAction.Permission) == Grant.Yes)
        {
            _export = new ListExport(_list, reports, user, Side.Panel, async () =>
            {
                await LatestAsync();
                return await reports.Maker.Fees.ReceiptsAsync(_user, _filter, [.. _rows.All.Select(line => line.Row.Id)]);
            });
            _export.Drawer.Beside = _table;
            _page.Children.Add(_export.Drawer);
        }

        var above = _export?.Under(filters) ?? (UIElement)filters;
        _list.Filters = above;

        // The boxes above the list stay clear of an open panel, as the list does (Issue 253).
        Side.Panel.KeepClear((FrameworkElement)above);
        _export?.Drawer.KeepClear((FrameworkElement)above);

        Content = _page;
        PageRoom.Fill(this);

        _from.SelectedDateChanged += (_, _) => Chosen();
        _to.SelectedDateChanged += (_, _) => Chosen();
        _paidBy.SelectionChanged += (_, _) => Chosen();
        _status.SelectionChanged += (_, _) => Chosen();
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

    /// <summary>The button of a school without any receipt.</summary>
    public event EventHandler? CollectAsked;

    public ReceiptDrawer Side { get; }

    /// <summary>Null while no refund is shown.</summary>
    public RefundView? Refund => Content as RefundView;

    /// <summary>
    /// Issue 253 (DEC-155): the list fits a narrow window (the boxes wrap, the spare columns are hidden, the open panel leaves the boxes clear).
    /// The refund form takes the place of the list and fits too (Issue 253): its table leaves out what was paid and its boxes wrap.
    /// </summary>
    public bool FitsNarrow => Refund?.FitsNarrow ?? true;

    /// <summary>The list has no main button: receipts are made on Collect fee.</summary>
    public Button? MainButton => Refund?.MainButton;

    /// <summary>Prints and saves the list. Null for a role that may not.</summary>
    public ListExport? Export => _export;

    /// <summary>Of the refund or the receipt that is open, or else of the list.</summary>
    public Button? PrintButton =>
        Refund is { } refund ? refund.PrintButton : Side.IsOpen || _export is null ? Side.PrintButton : _export.PrintButton;

    public string Status => Refund is null ? _note : Refund.Status;

    /// <summary>What the filters ask for is on the screen.</summary>
    public bool IsReady => !_typing.IsEnabled && _latest.IsCompleted && Side.IsReady && Refund is not { IsReady: false } && _export is not { IsReady: false };

    /// <summary>Shows this receipt alone in the list, with its drawer open. Called before the page is shown.</summary>
    public void Find(ReceiptRow receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        _filling = true;
        _from.SelectedDate = _to.SelectedDate = null;
        _text.Text = receipt.Number;
        _filling = false;
        _toOpen = receipt;
    }

    private void OnFirstLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnFirstLoaded;
        Search();

        if (_toOpen is { } receipt)
        {
            _latest = OpenAsync(_latest, receipt);
        }
    }

    private async Task OpenAsync(Task searched, ReceiptRow receipt)
    {
        await searched;
        await Side.OpenAsync(receipt);
    }

    private void OpenRefund(long receiptId)
    {
        var refund = new RefundView(_parts, _user, receiptId);
        refund.MainButtonChanged += (_, _) => MainButtonChanged?.Invoke(this, EventArgs.Empty);
        refund.BackAsked += async (_, _) =>
        {
            Content = _page;
            MainButtonChanged?.Invoke(this, EventArgs.Empty);
            Search(_rows.Page);
            await Side.ReopenAsync();
        };
        Content = refund;
        MainButtonChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Chosen()
    {
        if (!_filling)
        {
            Search();
        }
    }

    // A button pressed right after typing is for the list with that text.
    private Task LatestAsync()
    {
        if (_typing.IsEnabled)
        {
            Search();
        }

        return _latest;
    }

    private void Search(int page = 1) => _latest = SearchAsync(page);

    private async Task SearchAsync(int page)
    {
        _typing.Stop();

        // Only the answer to the last question is shown.
        var asked = ++_asked;
        DateOnly? from = Day(_from), to = Day(_to);
        _toField.Error = from > to ? ReadReceiptsAction.WrongDates : string.Empty;

        if (from > to)
        {
            Show([], page, ListState.NoMatch);
            return;
        }

        var filter = new ReceiptFilter(
            from, to, (_paidBy.SelectedItem as Pick<PaymentMode?>)?.Value, (_status.SelectedItem as Pick<ReceiptStatus?>)?.Value,
            _text.Text);
        var reading = _read.RunAsync(_user, filter);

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

        if (!read.IsSuccess)
        {
            Show([], page, ListState.Error);
            return;
        }

        _filter = filter;
        Show(
            read.Value.Rows, page,
            read.Value.Rows.Count > 0 ? ListState.Rows : read.Value.Any ? ListState.NoMatch : ListState.Empty);
    }

    private void Show(IReadOnlyList<ReceiptRow> rows, int page, ListState state)
    {
        _rows.Replace(rows.Select(row => new ReceiptListLine(row)));
        _rows.Page = page;
        _list.State = state;
        _note = _rows.Count > 0 && rows.Any(row => !new ReceiptListLine(row).Counts) ? TotalNote : string.Empty;
        MainButtonChanged?.Invoke(this, EventArgs.Empty);
    }

    // The dates too: on a quiet morning that is how all receipts are seen.
    private void Clear()
    {
        _filling = true;
        _from.SelectedDate = _to.SelectedDate = null;
        _paidBy.SelectedIndex = _status.SelectedIndex = 0;
        _text.Text = string.Empty;
        _filling = false;
        Search();
        _text.Focus();
    }

    private static DateOnly? Day(DatePicker box) => box.SelectedDate is { } day ? DateOnly.FromDateTime(day) : null;

    private FilterRow Filters()
    {
        var row = new FilterRow();

        void Add(FieldLabel field, double width, bool isShare = false)
        {
            field.Margin = new Thickness(0, 0, 12, 0);

            if (isShare)
            {
                FilterRow.SetShare(field, true);
            }
            else
            {
                field.Width = width;
            }

            row.Children.Add(field);
        }

        Add(new FieldLabel { Label = "From", Content = _from }, 160);
        Add(_toField, 160);
        Add(new FieldLabel { Label = "Paid by", Content = _paidBy }, 130);
        Add(new FieldLabel { Label = "Status", Content = _status }, 150);
        Add(new FieldLabel { Label = "Receipt number or name", Content = _text }, 1, isShare: true);
        return row;
    }
}
