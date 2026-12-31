using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;
using SchoolManager.Application.Reports;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI08_HomeOffice;

/// <summary>
/// UI-08: the admission clerk's admissions, or the receptionist's search. Certificates, attendance and absent
/// students come in Stage 2.
/// </summary>
public sealed class OfficeHomeView : HomeView
{
    public const string NoAbsent = "Nobody is marked absent today.";
    public const string AbsentUnread = "Today's absent students could not be read.";
    public const string NoAdmissions = "No students have been admitted yet.";

    private readonly Func<Task<Result<IReadOnlyList<StudentMove>>>>? _read;
    private readonly Func<Task<Result<IReadOnlyList<AbsentStudent>>>>? _absent;
    private readonly Func<Task<Result<StaffToday>>>? _staffToday;

    /// <param name="read">Null for a receptionist, who admits nobody.</param>
    public OfficeHomeView(string name, IClock clock, Func<Task<Result<IReadOnlyList<StudentMove>>>>? read,
        Func<Task<Result<IReadOnlyList<AbsentStudent>>>>? absent = null, Func<Task<Result<StaffToday>>>? staffToday = null)
        : base(name, clock)
    {
        _staffToday = staffToday;
        _read = read;
        _absent = absent;

        if (read is null)
        {
            AddButton("Search students (Ctrl+K)", HomeAsk.Search, isMain: true);
            AddButton("Staff attendance", HomeAsk.StaffAttendance);
            return;
        }

        AddButton("New admission", HomeAsk.NewAdmission, isMain: true);
        AddButton("Import students", HomeAsk.ImportStudents);
    }

    protected override async Task<string?> ShowNumbersAsync(Panel into)
    {
        ArgumentNullException.ThrowIfNull(into);

        // The receptionist sees who is in today, as the Principal does (TASK-085).
        if (_staffToday is not null)
        {
            var staff = new StaffTodayCard(_staffToday, limit: 3) { Margin = new Thickness(0, 0, 0, 12) };
            staff.SeeAll += (_, filter) => AskToday(filter);
            into.Children.Add(staff);
        }

        string? unread = null;

        if (_absent is not null)
        {
            var absent = await _absent();

            if (!absent.IsSuccess)
            {
                unread = AbsentUnread;
                into.Children.Add(FormParts.Card("Absent today", FormParts.Text(unread)));
            }
            else
            {
                var absentList = absent.Value.Count == 0
                    ? (System.Windows.UIElement)FormParts.Text(NoAbsent)
                    : Spare(
                        Wrapping(
                            Table(
                                ["Student", "Class", "Parent", "Phone"],
                                absent.Value.Select(row => (IReadOnlyList<string>)[row.Name, row.ClassName, row.Parent ?? string.Empty, row.Phone ?? string.Empty])),
                            0, 1, 2),
                        2);
                into.Children.Add(FormParts.Card("Absent today", absentList));
            }
        }

        if (_read is null)
        {
            return null;
        }

        var read = await _read();

        if (!read.IsSuccess)
        {
            return read.Error!.Message;
        }

        var list = read.Value.Count == 0
            ? (System.Windows.UIElement)FormParts.Text(NoAdmissions)
            : Spare(Wrapping(
                Table(
                    ["Admitted", "Admission no.", "Student", "Class", "Parent", "Phone"],
                    read.Value.Select(row => (IReadOnlyList<string>)
                    [
                        IndianFormat.Date(row.On), row.AdmissionNo, row.Name, row.ClassName, row.Parent ?? string.Empty,
                        row.Phone ?? string.Empty,
                    ])),
                2, 3, 4), 1, 4);
        into.Children.Add(FormParts.Card("Last admissions", list));
        return null;
    }
}
