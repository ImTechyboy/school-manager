using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI07_HomeTeacher;

/// <summary>
/// UI-07: the teacher's own classes as cards. There is no fee and no salary on it. Each card opens the attendance of the class, or the marks of the class.
/// </summary>
public sealed class TeacherHomeView : HomeView
{
    public const string NoClasses = "You have no classes yet. Ask the principal to give you one.";

    public const string NotMarked = "Attendance not marked today";
    public const string Marked = "Attendance marked today";

    private readonly Func<Task<Result<IReadOnlyList<TeacherClass>>>> _read;
    private readonly Func<Task<Result<AttendanceToday>>>? _today;

    public TeacherHomeView(
        string name, IClock clock, Func<Task<Result<IReadOnlyList<TeacherClass>>>> read,
        Func<Task<Result<AttendanceToday>>>? today = null)
        : base(name, clock)
    {
        ArgumentNullException.ThrowIfNull(read);
        (_read, _today) = (read, today);
        AddButton("My students", HomeAsk.OpenStudents, isMain: true);
        AddButton("Search students (Ctrl+K)", HomeAsk.Search);
    }

    /// <summary>The words under a class card's name, such as "42 students, class teacher".</summary>
    public static string Describe(TeacherClass one)
    {
        ArgumentNullException.ThrowIfNull(one);
        var students = one.Students == 1 ? "1 student" : $"{IndianFormat.Count(one.Students)} students";
        var parts = new List<string> { students };

        if (one.IsClassTeacher)
        {
            parts.Add("class teacher");
        }

        if (one.Subjects.Count > 0)
        {
            parts.Add(string.Join(", ", one.Subjects));
        }

        return string.Join(", ", parts);
    }

    protected override async Task<string?> ShowNumbersAsync(Panel into)
    {
        ArgumentNullException.ThrowIfNull(into);
        var read = await _read();

        if (!read.IsSuccess)
        {
            return read.Error!.Message;
        }

        if (read.Value.Count == 0)
        {
            into.Children.Add(FormParts.Text(NoClasses));
            return null;
        }

        var today = _today is null ? null : await _today();
        var cards = new WrapPanel();

        foreach (var one in read.Value)
        {
            var inside = new StackPanel();
            inside.Children.Add(FormParts.Text(Describe(one), "Body", 8));

            // On a day off nobody marks, so nothing is said.
            if (today is { IsSuccess: true, Value: { Closed: null } now })
            {
                inside.Children.Add(FormParts.Text(now.NotMarked.Contains(one.SectionId) ? NotMarked : Marked, "Label", 8));
            }

            var open = FormParts.Button("Open students", "SecondButton", () => Ask(HomeAsk.OpenStudents, one.SectionId));
            var mark = FormParts.Button("Mark attendance", "MainButton", () => Ask(HomeAsk.MarkAttendance, one.SectionId));
            var marks = FormParts.Button("Enter marks", "SecondButton", () => Ask(HomeAsk.EnterMarks, one.SectionId));
            marks.Name = $"EnterMarks{one.SectionId}";

            // The three buttons wrap in a window of half a screen (DEC-155).
            marks.Margin = new Thickness(8, 0, 0, 8);
            open.Margin = new Thickness(8, 0, 0, 8);
            mark.Margin = new Thickness(0, 0, 0, 8);
            var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Left };
            buttons.Children.Add(mark);
            buttons.Children.Add(marks);
            buttons.Children.Add(open);
            inside.Children.Add(buttons);
            var card = FormParts.Card(one.Name, inside);
            card.Name = $"TeacherClass{one.SectionId}";
            card.Margin = new Thickness(0, 0, 12, 12);
            cards.Children.Add(card);
        }

        into.Children.Add(cards);
        return null;
    }
}
