using System.Windows.Controls;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI25_MarkAttendance;

namespace SchoolManager.Desktop.Screens.UI27_StaffAttendance;

/// <summary>
/// The Attendance page (UI_GUIDE): students (UI-25 and UI-26) and staff (UI-27) side by side, each shown only to those who have the
/// right to it. A teacher sees only the students. With one tab only, no tabs are shown. The footer is that of the student tab.
/// </summary>
public sealed class AttendancePages : UserControl, IUnsavedWork, IPageFooter
{
    private readonly AttendancePage? _students;
    private readonly StaffAttendancePage? _staff;
    private readonly TabControl _tabs = new();

    public AttendancePages(AttendancePage? students, StaffAttendancePage? staff, bool openStaff = false)
    {
        if (students is null && staff is null)
        {
            throw new ArgumentException("There must be a page to show.");
        }

        (_students, _staff) = (students, staff);
        Focusable = false;

        if (students is not null)
        {
            _tabs.Items.Add(new TabItem { Header = "Students", Content = students });
            students.MainButtonChanged += (_, _) => MainButtonChanged?.Invoke(this, EventArgs.Empty);
        }

        if (staff is not null)
        {
            _tabs.Items.Add(new TabItem { Header = "Staff", Content = staff });
        }

        _tabs.SelectedIndex = openStaff && staff is not null ? _tabs.Items.Count - 1 : 0;
        _tabs.SelectionChanged += (_, e) =>
        {
            if (e.OriginalSource == _tabs)
            {
                MainButtonChanged?.Invoke(this, EventArgs.Empty);
            }
        };

        // One right only: the page is shown as it is, without a tab.
        Content = _tabs.Items.Count == 1 ? ((TabItem)_tabs.Items[0]!).Content : _tabs;

        if (_tabs.Items.Count == 1)
        {
            ((TabItem)_tabs.Items[0]!).Content = null;
        }
    }

    public event EventHandler? MainButtonChanged;

    public AttendancePage? Students => _students;

    public StaffAttendancePage? Staff => _staff;

    public TabControl Tabs => _tabs;

    public bool HasUnsavedWork => _students?.HasUnsavedWork == true;

    private bool StudentsShown => _students is not null && (_tabs.Items.Count == 1 || ReferenceEquals(((TabItem)_tabs.SelectedItem).Content, _students));

    public Button? MainButton => StudentsShown ? _students!.MainButton : null;

    public string Status => StudentsShown ? _students!.Status : string.Empty;
}
