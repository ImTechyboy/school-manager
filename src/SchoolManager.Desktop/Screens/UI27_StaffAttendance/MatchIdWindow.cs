using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Screens.UI27_StaffAttendance;

/// <summary>
/// The picker of the Review list: matches an ID of a machine, that has punched but is not matched, to a staff member (UI-27, UI-28).
/// It asks, and runs <see cref="MatchMachineUserAction"/> itself, so the rules are the ones of the Machines tab.
/// </summary>
public sealed class MatchIdWindow : Window
{
    private readonly ComboBox _staff = FormParts.List([]);
    private readonly TextBlock _problem = FormParts.Text(string.Empty, "Body", 8);
    private readonly IUnitOfWorkFactory _work;
    private readonly IClock _clock;
    private readonly CurrentUser _user;
    private readonly UnmatchedLine _id;

    public MatchIdWindow(IUnitOfWorkFactory work, IClock clock, CurrentUser user, UnmatchedLine id, IReadOnlyList<StaffRow> staff)
    {
        _work = work;
        _clock = clock;
        _user = user;
        _id = id;
        Title = "Match this ID";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this.SetResourceReference(BackgroundProperty, "Surface");
        _staff.ItemsSource = staff.Select(one => new Pick<long>(one.Id, $"{one.FullName} ({one.StaffNo})")).ToList();

        var page = new StackPanel { Margin = new Thickness(16) };
        page.Children.Add(FormParts.Text($"ID {id.MachineUserId} on {id.Machine} has {id.Punches} punches and is not matched to anyone.", "Body", 12));
        page.Children.Add(new FieldLabel { Label = "Staff member", Content = _staff, Margin = new Thickness(0, 0, 0, 8) });
        page.Children.Add(_problem);
        var match = FormParts.Button("Match", "MainButton", async () => await MatchAsync());
        match.Margin = new Thickness(0, 0, 8, 0);
        match.IsDefault = true;
        page.Children.Add(FormParts.Row(match, FormParts.Button("Cancel", "SecondButton", Close)));
        Content = page;
        Loaded += (_, _) => _staff.Focus();
        // Esc closes the window only when nothing inside took it: an open list or calendar takes the first one (BUG-850).
        StaffAttendancePage.CloseOnEscape(this);
    }

    public ComboBox StaffBox => _staff;

    public TextBlock Problem => _problem;

    /// <summary>True once the ID was matched.</summary>
    public bool Matched { get; private set; }

    private async Task MatchAsync()
    {
        if (_staff.SelectedItem is not Pick<long> staff)
        {
            _problem.Text = AttendanceRules.NoStaff;
            return;
        }

        var done = await new MatchMachineUserAction(_work, _clock).RunAsync(_user, _id.MachineId, _id.MachineUserId, staff.Value);

        if (!done.IsSuccess)
        {
            _problem.Text = done.Error!.Message;
            return;
        }

        Matched = true;
        DialogResult = true;
    }
}
