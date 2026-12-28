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
        (LeaveBy.AllOffice, "All office staff"),
    ];

    private readonly Button _save = new() { Content = "Save" };

    private readonly IUnitOfWorkFactory _work;
    private readonly IClock _clock;
    private readonly CurrentUser _user;
    private readonly ComboBox _by = FormParts.List(Choices.Select(choice => (object)choice.Text));
    private readonly ComboBox _staff = FormParts.List([]);
    private readonly TextBox _cutoff = FormParts.Box(longest: 3);
    private readonly Button _saveCutoff = new() { Content = "Save" };
    private string _savedCutoff = string.Empty;
    private readonly MessageBar _problem = new MessageBar { Kind = MessageKind.Problem, Margin = new Thickness(0, 0, 0, 8) }.KeepInView();
    private readonly Button _again = new() { Content = "Try again", Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 8), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly LeaveTab _leave;
    private IReadOnlyList<long> _staffIds = [];
    private readonly MessageBar _done = new MessageBar { Kind = MessageKind.Success, Margin = new Thickness(0, 0, 0, 8) }.KeepInView();
    private int _savedChoice = -1;
    private string? _typed;
    private bool _loading = true;
    private bool _undoing;
    private int _shownIndex = -1;

    public LeaveSetupTab(IUnitOfWorkFactory work, IClock clock, CurrentUser user)
    {
        _work = work;
        _clock = clock;
        _user = user;
        Focusable = false;
        _leave = new LeaveTab(work, clock, user);
        _by.IsEnabled = _save.IsEnabled = _cutoff.IsEnabled = _saveCutoff.IsEnabled = user.Role == Role.Principal;
        _saveCutoff.SetResourceReference(StyleProperty, "MainButton");
        _saveCutoff.HorizontalAlignment = HorizontalAlignment.Left;
        _save.SetResourceReference(StyleProperty, "MainButton");
        _save.HorizontalAlignment = HorizontalAlignment.Left;

        var panel = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        panel.Children.Add(_done);
        panel.Children.Add(_problem);
        _again.SetResourceReference(StyleProperty, "SecondButton");
        panel.Children.Add(_again);
        panel.Children.Add(new FieldLabel { Label = "Who records staff leave", Content = _by, Margin = new Thickness(0, 0, 0, 8) });
        panel.Children.Add(_save);
        _save.Margin = new Thickness(0, 0, 0, 16);
        panel.Children.Add(new FieldLabel
        {
            Label = "A first punch later than this many minutes after the shift starts needs the Principal (empty = off)",
            Content = _cutoff,
            Margin = new Thickness(0, 0, 0, 8),
        });
        panel.Children.Add(_saveCutoff);
        _saveCutoff.Margin = new Thickness(0, 0, 0, 16);
        panel.Children.Add(new FieldLabel { Label = "Staff member", Content = _staff, Margin = new Thickness(0, 0, 0, 4) });
        panel.Children.Add(_leave);
        Content = panel;

        _save.Click += async (_, _) => await SaveChoiceAsync();
        _saveCutoff.Click += async (_, _) => await SaveCutoffAsync();
        _staff.SelectionChanged += async (_, _) => await StaffChosenAsync();
        _again.Click += async (_, _) => await LoadAsync();
        Loaded += async (_, _) => await LoadAsync();
        Unloaded += (_, _) => _done.Text = string.Empty;
    }

    /// <summary>Asks "Leave without saving?" and gives true for Leave. Set by the section.</summary>
    public Func<bool>? AskToLeave { get; set; }

    /// <summary>The choice box, for a check.</summary>
    public ComboBox ByBox => _by;

    /// <summary>The late first punch box and its Save button, for a check (TASK-086).</summary>
    public TextBox CutoffBox => _cutoff;

    public Button SaveCutoffButton => _saveCutoff;

    /// <summary>The Save button of the choice, for a check.</summary>
    public Button SaveButton => _save;

    /// <summary>The staff box, for a check.</summary>
    public ComboBox StaffBox => _staff;

    /// <summary>The leave part under the staff box, for a check.</summary>
    public LeaveTab Leave => _leave;

    /// <summary>The message line, for a check.</summary>
    public MessageBar Problem => _problem;

    /// <summary>The choice is changed and not saved, or a leave is typed and not saved.</summary>
    public bool HasUnsavedWork => !_loading && (_by.SelectedIndex != _savedChoice || _cutoff.Text.Trim() != _savedCutoff || (_typed is not null && _leave.Snapshot != _typed));

    private bool MayRecord { get; set; }

    private async Task LoadAsync()
    {
        var rights = await new ReadLeaveRightsAction(_work).RunAsync(_user);
        var shifts = await new ReadShiftsAction(_work).RunAsync(_user);
        var cutoff = await new SaveFirstPunchCutoffAction(_work, _clock).ReadAsync(_user);

        if (!rights.IsSuccess || !shifts.IsSuccess || !cutoff.IsSuccess)
        {
            _problem.Text = (rights.Error ?? shifts.Error ?? cutoff.Error)!.Message;
            _again.Visibility = Visibility.Visible;
            return;
        }

        if (_again.Visibility == Visibility.Visible)
        {
            _again.Visibility = Visibility.Collapsed;
            _problem.Text = string.Empty;
            _staff.Focus();
        }

        _loading = true;
        MayRecord = rights.Value.MayRecord;
        _cutoff.Text = _savedCutoff = cutoff.Value?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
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

        // The person and the leave typed below stay as they are (BUG-246).
        if (saved.IsSuccess)
        {
            _savedChoice = _by.SelectedIndex;
            var rights = await new ReadLeaveRightsAction(_work).RunAsync(_user);
            MayRecord = rights.IsSuccess ? rights.Value.MayRecord : MayRecord;
        }
    }

    private async Task SaveCutoffAsync()
    {
        var text = _cutoff.Text.Trim();
        int? minutes = null;

        if (text.Length > 0)
        {
            if (!int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var typed))
            {
                _done.Text = string.Empty;
                _problem.Text = LatePunchRules.NoCutoff;
                return;
            }

            minutes = typed;
        }

        var saved = await new SaveFirstPunchCutoffAction(_work, _clock).RunAsync(_user, minutes);
        _done.Text = saved.IsSuccess ? "Saved." : string.Empty;
        _problem.Text = saved.IsSuccess ? string.Empty : saved.Error!.Message;

        if (saved.IsSuccess)
        {
            _savedCutoff = text;
        }
    }

    // Another person is chosen while a leave is typed: ask first, and stay on the person if the user says so (BUG-246).
    private async Task StaffChosenAsync()
    {
        if (_undoing)
        {
            return;
        }

        if (!_loading && _typed is not null && _leave.Snapshot != _typed
            && !(AskToLeave ?? (() => ConfirmBox.LeaveWithoutSaving(Window.GetWindow(this))))())
        {
            _undoing = true;
            _staff.SelectedIndex = _shownIndex;
            _undoing = false;
            return;
        }

        await ShowLeaveAsync();
    }

    private async Task ShowLeaveAsync()
    {
        if (!_loading && _staff.SelectedIndex >= 0 && _staff.SelectedIndex < _staffIds.Count)
        {
            _shownIndex = _staff.SelectedIndex;
            await _leave.ShowAsync(_staffIds[_staff.SelectedIndex], MayRecord, MayRecord);
            _typed = _leave.Snapshot;
        }
    }
}
