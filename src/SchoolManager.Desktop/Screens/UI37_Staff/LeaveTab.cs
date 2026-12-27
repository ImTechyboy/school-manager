using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI37_Staff;

/// <summary>The Leave tab of UI-37 (TASK-056): approved leave of one staff member. The rules are in the actions.</summary>
public sealed class LeaveTab : UserControl
{
    private readonly IUnitOfWorkFactory _work;
    private readonly IClock _clock;
    private readonly CurrentUser _user;
    private readonly PagedRows<object> _rows = new([]);
    private readonly ListTable _table;
    private readonly TextBlock _detail = FormParts.Text(string.Empty, "Label", 8);
    private readonly DatePicker _from = FormParts.Date();
    private readonly DatePicker _to = FormParts.Date();
    private readonly CheckBox _paid = FormParts.Tick("Paid leave", true);
    private readonly TextBox _reason = FormParts.Box(longest: 200);
    private readonly FieldLabel _fromField;
    private readonly FieldLabel _toField;
    private readonly MessageBar _done = new() { Kind = MessageKind.Success, Margin = new Thickness(0, 0, 0, 8) };
    private readonly MessageBar _problem = new() { Kind = MessageKind.Problem, Margin = new Thickness(0, 0, 0, 8) };
    private readonly Button _add = new() { Content = "Add leave", Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _cancel = new() { Content = "Cancel selected leave" };
    private readonly Button _again = new() { Content = "Try again", Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 8) };
    private long _staffId;
    private bool _busy;

    public LeaveTab(IUnitOfWorkFactory work, IClock clock, CurrentUser user)
    {
        _work = work;
        _clock = clock;
        _user = user;
        Focusable = false;
        _add.SetResourceReference(StyleProperty, "MainButton");
        _cancel.SetResourceReference(StyleProperty, "SecondButton");
        _again.SetResourceReference(StyleProperty, "SecondButton");

        // Few columns, so that nothing is cut off in a drawer. The reason and who approved it are under the table.
        _table = SmallTable.Make(
            _rows, 200, ("Days", nameof(LeaveLine.Days), 3.0), ("Kind", nameof(LeaveLine.Kind), 1.2), ("Status", nameof(LeaveLine.Status), 1.5));
        _table.SelectionChanged += (_, _) => _detail.Text = _table.SelectedItem is LeaveLine line ? line.Detail : string.Empty;

        _fromField = new FieldLabel { Label = "First day", Content = _from, Margin = new Thickness(0, 8, 0, 8) };
        _toField = new FieldLabel { Label = "Last day", Content = _to, Margin = new Thickness(0, 0, 0, 8) };
        var panel = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        panel.Children.Add(FormParts.Text("Leave", "SectionTitle", 8));
        panel.Children.Add(_done);
        panel.Children.Add(_problem);
        panel.Children.Add(_again);
        panel.Children.Add(_table);
        panel.Children.Add(_detail);
        panel.Children.Add(_fromField);
        panel.Children.Add(_toField);
        panel.Children.Add(_paid);
        panel.Children.Add(new FieldLabel { Label = "Reason", IsOptional = true, Content = _reason, Margin = new Thickness(0, 0, 0, 8) });
        panel.Children.Add(FormParts.Row(_add, _cancel));
        Content = panel;

        _add.Click += async (_, _) => await AddAsync();
        _cancel.Click += async (_, _) => await CancelAsync();
        _again.Click += async (_, _) => await LoadAsync();
        _from.SelectedDateChanged += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
        _to.SelectedDateChanged += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
        _paid.Click += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
        _reason.TextChanged += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
        MayView = RolePermissions.For(user.Role, ReadLeaveAction.Permission) != Grant.No;
    }

    /// <summary>Raised when something is typed or chosen in the leave form.</summary>
    public event EventHandler? Changed;

    /// <summary>False for a role that may not see leave. The tab is then never shown.</summary>
    public bool MayView { get; }

    /// <summary>What is typed, so that the drawer can tell that something is not saved.</summary>
    public string Snapshot => string.Join('|', _from.SelectedDate, _to.SelectedDate, _paid.IsChecked, _reason.Text);

    /// <summary>The two buttons and the messages, for a check.</summary>
    public Button AddButton => _add;

    public Button CancelButton => _cancel;

    public MessageBar Problem => _problem;

    public MessageBar Done => _done;

    public DatePicker FromBox => _from;

    public DatePicker ToBox => _to;

    public ListTable Table => _table;

    /// <summary>Asks "Cancel this leave?" and gives true for Cancel. Replaced only by checks.</summary>
    public Func<bool>? AskToCancel { get; set; }

    /// <summary>Shows the leave of this staff member. Who may add is the school's choice (DEC-112); anyone who may change leave may cancel it, also for a person who has left.</summary>
    public async Task ShowAsync(long staffId, bool mayAdd, bool mayCancel)
    {
        _staffId = staffId;
        _from.SelectedDate = _to.SelectedDate = _clock.Today.ToDateTime(TimeOnly.MinValue);
        _reason.Text = string.Empty;
        _paid.IsChecked = true;
        _done.Text = _problem.Text = _detail.Text = string.Empty;
        _fromField.Error = _toField.Error = string.Empty;
        var rights = await new ReadLeaveRightsAction(_work).RunAsync(_user);
        var may = rights.IsSuccess && rights.Value.MayRecord;
        _add.Visibility = (mayAdd && may) ? Visibility.Visible : Visibility.Collapsed;
        _cancel.Visibility = (mayCancel && may) ? Visibility.Visible : Visibility.Collapsed;
        var form = _add.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
        _fromField.Visibility = _toField.Visibility = _paid.Visibility = form;
        await LoadAsync();
    }

    // The message bar is touched only when the list cannot be read. A message about a save stays (BUG-242).
    private async Task LoadAsync()
    {
        var read = await new ReadLeaveAction(_work).RunAsync(_user, _staffId);

        if (read.IsSuccess)
        {
            _rows.Replace(read.Value.Select(row => new LeaveLine(row)));
            _again.Visibility = Visibility.Collapsed;
            return;
        }

        _problem.Text = read.Error!.Message;
        _again.Visibility = Visibility.Visible;
    }

    private async Task AddAsync()
    {
        await RunAsync(
            async () => await new AddLeaveAction(_work, _clock).RunAsync(
                _user, _staffId, Day(_from), Day(_to), _paid.IsChecked == true, _reason.Text),
            "The leave was recorded.");
    }

    private async Task CancelAsync()
    {
        if (_table.SelectedItem is not LeaveLine line)
        {
            _done.Text = string.Empty;
            _problem.Text = "Choose the leave to cancel.";
            return;
        }

        var sure = (AskToCancel ?? (() => ConfirmBox.Ask(
            Window.GetWindow(this), "Cancel this leave?",
            $"{line.Days}. It stays in the records, marked cancelled. This cannot be undone.", "Cancel leave", "Keep it")))();

        if (sure)
        {
            await RunAsync(() => new CancelLeaveAction(_work, _clock).RunAsync(_user, _staffId, line.Row.Id), "The leave was cancelled.");
        }
    }

    private async Task RunAsync(Func<Task<Result>> work, string saved)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        _done.Text = _problem.Text = string.Empty;
        _fromField.Error = _toField.Error = string.Empty;

        try
        {
            var result = await work();

            if (result.IsSuccess)
            {
                _done.Text = saved;
                _reason.Text = string.Empty;
                await LoadAsync();
                return;
            }

            Refused(result.Error!.Message);
        }
        finally
        {
            _busy = false;
        }
    }

    // A mistake in a box stands under the box, and the cursor goes there (UI_GUIDE section 6).
    private void Refused(string message)
    {
        var (field, box) = message switch
        {
            AttendanceRules.LeaveBackwards or AttendanceRules.LeaveTooLong => (_toField, (UIElement)_to),
            AttendanceRules.NoDay or AttendanceRules.FarDay or AttendanceRules.BeforeJoining or AttendanceRules.StaffLeft => (_fromField, _from),
            _ when message.StartsWith("This staff member already has leave", StringComparison.Ordinal) => (_fromField, _from),
            _ => (null, null),
        };

        if (field is null)
        {
            _problem.Text = message;
            return;
        }

        field.Error = message;
        box!.Focus();
    }

    private static DateOnly? Day(DatePicker box) => box.SelectedDate is { } day ? DateOnly.FromDateTime(day) : null;

    private sealed record LeaveLine(LeaveRow Row)
    {
        public string Days => Row.From == Row.To ? IndianFormat.Date(Row.From) : $"{IndianFormat.Date(Row.From)} to {IndianFormat.Date(Row.To)}";

        public string Kind => Row.IsPaid ? "Paid" : "Unpaid";

        public string Status => Row.IsCancelled ? "Cancelled" : "Approved";

        public string Detail => $"Approved by {Row.ApprovedBy}." + (Row.Reason.Length == 0 ? string.Empty : $" Reason: {Row.Reason}");
    }
}
