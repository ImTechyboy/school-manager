using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI37_Staff;

namespace SchoolManager.Desktop.Screens.UI29_Machines;

/// <summary>
/// The Leave tab of UI-29 (Issue 107, DEC-112): the school chooses who records staff leave (only the
/// Principal changes it), and whoever may record leave reaches the leave of any staff member from here.
/// </summary>
public sealed class LeaveSetupTab : UserControl, IUnsavedWork
{
    private static readonly (LeaveBy Value, string Text)[] Choices =
    [
        (LeaveBy.Principal, "Principal only"),
        (LeaveBy.PrincipalAdmin, "Principal and Admin"),
    ];

    // "All office staff" (LeaveBy.AllOffice) is offered with TASK-058, which gives the Receptionist a way in.
    private readonly Button _save = new() { Content = "Save" };

    private readonly IUnitOfWorkFactory _work;
    private readonly CurrentUser _user;
    private readonly ComboBox _by = FormParts.List(Choices.Select(choice => (object)choice.Text));
    private readonly ComboBox _staff = FormParts.List([]);
    private readonly MessageBar _problem = new() { Kind = MessageKind.Problem, Margin = new Thickness(0, 0, 0, 8) };
    private readonly LeaveTab _leave;
    private IReadOnlyList<long> _staffIds = [];
    private readonly MessageBar _done = new() { Kind = MessageKind.Success, Margin = new Thickness(0, 0, 0, 8) };
    private int _savedChoice = -1;
    private string? _typed;
    private bool _loading = true;

    public LeaveSetupTab(IUnitOfWorkFactory work, IClock clock, CurrentUser user)
    {
        _work = work;
        _user = user;
        Focusable = false;
        _leave = new LeaveTab(work, clock, user);
        _by.IsEnabled = _save.IsEnabled = user.Role == Role.Principal;
        _save.SetResourceReference(StyleProperty, "MainButton");
        _save.HorizontalAlignment = HorizontalAlignment.Left;

        var panel = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        panel.Children.Add(_done);
        panel.Children.Add(_problem);
        panel.Children.Add(new FieldLabel { Label = "Who records staff leave", Content = _by, Margin = new Thickness(0, 0, 0, 8) });
        panel.Children.Add(_save);
        _save.Margin = new Thickness(0, 0, 0, 16);
        panel.Children.Add(new FieldLabel { Label = "Staff member", Content = _staff, Margin = new Thickness(0, 0, 0, 4) });
        panel.Children.Add(_leave);
        Content = panel;

        _save.Click += async (_, _) => await SaveChoiceAsync();
        _staff.SelectionChanged += async (_, _) => await ShowLeaveAsync();
        Loaded += async (_, _) => await LoadAsync();
    }

    /// <summary>The choice box, for a check.</summary>
    public ComboBox ByBox => _by;

    /// <summary>The Save button of the choice, for a check.</summary>
    public Button SaveButton => _save;

    /// <summary>The staff box, for a check.</summary>
    public ComboBox StaffBox => _staff;

    /// <summary>The leave part under the staff box, for a check.</summary>
    public LeaveTab Leave => _leave;

    /// <summary>The message line, for a check.</summary>
    public MessageBar Problem => _problem;

    /// <summary>The choice is changed and not saved, or a leave is typed and not saved.</summary>
    public bool HasUnsavedWork => !_loading && (_by.SelectedIndex != _savedChoice || (_typed is not null && _leave.Snapshot != _typed));

    private bool MayRecord { get; set; }

    private async Task LoadAsync()
    {
        var rights = await new ReadLeaveRightsAction(_work).RunAsync(_user);
        var shifts = await new ReadShiftsAction(_work).RunAsync(_user);

        if (!rights.IsSuccess || !shifts.IsSuccess)
        {
            _problem.Text = (rights.Error ?? shifts.Error)!.Message;
            return;
        }

        _loading = true;
        MayRecord = rights.Value.MayRecord;
        _by.SelectedIndex = _savedChoice = Array.FindIndex(Choices, choice => choice.Value == rights.Value.Choice);

        var people = shifts.Value.Staff.Where(row => !row.HasLeft).ToList();
        _staffIds = people.Select(row => row.Id).ToList();
        _staff.ItemsSource = people.Select(row => (object)row.FullName).ToList();
        _loading = false;
        _staff.SelectedIndex = people.Count > 0 ? 0 : -1;
    }

    private async Task SaveChoiceAsync()
    {
        if (_by.SelectedIndex < 0)
        {
            return;
        }

        var saved = await new SaveLeaveByAction(_work).RunAsync(_user, Choices[_by.SelectedIndex].Value);
        _done.Text = saved.IsSuccess ? "Saved." : string.Empty;
        _problem.Text = saved.IsSuccess ? string.Empty : saved.Error!.Message;
        await LoadAsync();
    }

    private async Task ShowLeaveAsync()
    {
        if (!_loading && _staff.SelectedIndex >= 0 && _staff.SelectedIndex < _staffIds.Count)
        {
            await _leave.ShowAsync(_staffIds[_staff.SelectedIndex], MayRecord, MayRecord);
            _typed = _leave.Snapshot;
        }
    }
}
