using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Screens.UI37_Staff;

/// <summary>The Leave tab of UI-37 (TASK-056): approved leave of one staff member. The rules are in the actions.</summary>
public sealed class LeaveTab : UserControl
{
    private readonly IUnitOfWorkFactory _work;
    private readonly IClock _clock;
    private readonly CurrentUser _user;
    private readonly DataGrid _table = new() { AutoGenerateColumns = false, IsReadOnly = true, SelectionMode = DataGridSelectionMode.Single, MaxHeight = 200 };
    private readonly DatePicker _from = FormParts.Date();
    private readonly DatePicker _to = FormParts.Date();
    private readonly CheckBox _paid = FormParts.Tick("Paid leave", true);
    private readonly TextBox _reason = FormParts.Box(longest: 200);
    private readonly MessageBar _problem = new() { Kind = MessageKind.Problem, Margin = new Thickness(0, 0, 0, 8) };
    private readonly Button _add = new() { Content = "Add leave", Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _cancel = new() { Content = "Cancel selected leave" };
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

        foreach (var (heading, property, share) in new[]
        {
            ("From", nameof(LeaveLine.From), 1.0), ("To", nameof(LeaveLine.To), 1.0), ("Kind", nameof(LeaveLine.Kind), 1.0),
            ("Reason", nameof(LeaveLine.Reason), 2.0), ("Approved by", nameof(LeaveLine.ApprovedBy), 1.5), ("Status", nameof(LeaveLine.Status), 1.0),
        })
        {
            _table.Columns.Add(new DataGridTextColumn
            {
                Header = heading,
                Binding = new Binding(property) { Mode = BindingMode.OneWay },
                Width = new DataGridLength(share, DataGridLengthUnitType.Star),
            });
        }

        var panel = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        panel.Children.Add(FormParts.Text("Leave", "SectionTitle", 8));
        panel.Children.Add(_problem);
        panel.Children.Add(_table);
        panel.Children.Add(new FieldLabel { Label = "First day", Content = _from, Margin = new Thickness(0, 8, 0, 8) });
        panel.Children.Add(new FieldLabel { Label = "Last day", Content = _to, Margin = new Thickness(0, 0, 0, 8) });
        panel.Children.Add(_paid);
        panel.Children.Add(new FieldLabel { Label = "Reason", IsOptional = true, Content = _reason, Margin = new Thickness(0, 0, 0, 8) });
        panel.Children.Add(FormParts.Row(_add, _cancel));
        Content = panel;

        _add.Click += async (_, _) => await AddAsync();
        _cancel.Click += async (_, _) => await CancelAsync();
        var maySee = RolePermissions.For(user.Role, ReadLeaveAction.Permission) != Grant.No;
        _add.IsEnabled = RolePermissions.For(user.Role, AddLeaveAction.Permission) == Grant.Yes;
        _cancel.IsEnabled = RolePermissions.For(user.Role, CancelLeaveAction.Permission) == Grant.Yes;
        MayView = maySee;
    }

    /// <summary>False for a role that may not see leave. The tab is then never shown.</summary>
    public bool MayView { get; }

    /// <summary>Shows the leave of this staff member.</summary>
    public async Task ShowAsync(long staffId, bool mayChange)
    {
        _staffId = staffId;
        _from.SelectedDate = _to.SelectedDate = _clock.Today.ToDateTime(TimeOnly.MinValue);
        _reason.Text = string.Empty;
        var rights = await new ReadLeaveRightsAction(_work).RunAsync(_user);
        mayChange = mayChange && rights.IsSuccess && rights.Value.MayRecord;
        _add.Visibility = _cancel.Visibility = mayChange ? Visibility.Visible : Visibility.Collapsed;
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        var read = await new ReadLeaveAction(_work).RunAsync(_user, _staffId);
        _table.ItemsSource = read.IsSuccess ? read.Value.Select(row => new LeaveLine(row)).ToList() : null;
        _problem.Text = read.IsSuccess ? string.Empty : read.Error!.Message;
    }

    private async Task AddAsync()
    {
        await RunAsync(async () => await new AddLeaveAction(_work, _clock).RunAsync(
            _user, _staffId, Day(_from), Day(_to), _paid.IsChecked == true, _reason.Text));
    }

    private async Task CancelAsync()
    {
        if (_table.SelectedItem is LeaveLine line)
        {
            await RunAsync(() => new CancelLeaveAction(_work, _clock).RunAsync(_user, _staffId, line.Row.Id));
        }
    }

    private async Task RunAsync(Func<Task<Result>> work)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        _problem.Text = string.Empty;

        try
        {
            var result = await work();
            _problem.Text = result.IsSuccess ? string.Empty : result.Error!.Message;
            await LoadAsync();
        }
        finally
        {
            _busy = false;
        }
    }

    private static DateOnly? Day(DatePicker box) => box.SelectedDate is { } day ? DateOnly.FromDateTime(day) : null;

    private sealed record LeaveLine(LeaveRow Row)
    {
        public string From => Row.From.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);

        public string To => Row.To.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);

        public string Kind => Row.IsPaid ? "Paid" : "Unpaid";

        public string Reason => Row.Reason;

        public string ApprovedBy => Row.ApprovedBy;

        public string Status => Row.IsCancelled ? "Cancelled" : "Approved";
    }
}
