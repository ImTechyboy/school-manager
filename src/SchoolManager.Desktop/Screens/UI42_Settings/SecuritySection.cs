using System.Globalization;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;

namespace SchoolManager.Desktop.Screens.UI42_Settings;

/// <summary>"Security" on UI-42.</summary>
public sealed class SecuritySection : SettingsSection
{
    private readonly IUnitOfWorkFactory _work;
    private readonly CurrentUser _user;
    private readonly System.Windows.Controls.TextBox _minutes = Box(3);
    private readonly System.Windows.Controls.TextBox _days = Box(4);
    private readonly System.Windows.Controls.CheckBox _teachers = Tick("Teachers can log in");

    public SecuritySection(IUnitOfWorkFactory work, CurrentUser user)
    {
        _work = work;
        _user = user;
        _minutes.Name = "Minutes";
        _days.Name = "Days";
        Fields.Children.Add(Row(
            Field("Lock the screen after (minutes, 1 to 60)", _minutes),
            Field("Days a teacher can change attendance", _days)));
        Fields.Children.Add(_teachers);
    }

    protected override async Task<Result> ReadAsync()
    {
        var read = await new ReadSecurityAction(_work).RunAsync(_user);

        if (read.IsSuccess)
        {
            _minutes.Text = read.Value.AutoLockMinutes.ToString(CultureInfo.InvariantCulture);
            _days.Text = read.Value.AttendanceEditDays.ToString(CultureInfo.InvariantCulture);
            _teachers.IsChecked = read.Value.TeacherLogins;
        }

        return read;
    }

    protected override async Task<Result?> WriteAsync()
    {
        // Anything that is not a plain number becomes one that is refused with the range.
        var values = new SecuritySettings(Number(_minutes.Text), _teachers.IsChecked == true, Number(_days.Text));

        return await new SaveSecurityAction(_work).RunAsync(_user, values);
    }

    protected override string Snapshot() => $"{_minutes.Text}|{_days.Text}|{_teachers.IsChecked}";

    private static int Number(string text) =>
        int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : -1;
}
