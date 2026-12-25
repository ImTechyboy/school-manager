using System.IO;
using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI11_Profile;
using SchoolManager.Desktop.Theme;

namespace SchoolManager.Gallery;

/// <summary>Brothers and sisters on the Details tab (DEC-75), and names that cannot be printed (DEC-77).</summary>
internal static partial class StudentsCheck
{
    private static IEnumerable<string> Siblings(ThemeService themes, string folder)
    {
        var school = new School();
        var (window, page) = Open(themes, school, Role.AdmissionClerk, 1080);
        OpenProfile(page, "Asha Rao");
        Named<Button>(page, "LinkSibling").BringIntoView();
        Settle(window);
        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "students-siblings.png"));
        var asked = new List<string>();
        var answer = false;
        page.Profile!.Ask = (heading, message, _, _) =>
        {
            asked.Add($"{heading} {message}");
            return answer;
        };
        ShellCheck.Click(Named<Button>(page, "LinkSibling"));
        Until(() => Choices(page).Count > 0);
        Settle(window);
        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "students-link.png"));

        foreach (var problem in GalleryCheck.Cut(page))
        {
            yield return $"students link: {problem}";
        }

        var words = SettingsCheck.Words(page);

        if (!words.Contains("Same parent phone") || !words.Contains("Ravi Kumar") || words.Contains("Other students")
            || !IsOn(window, Named<TextBox>(page, "FindSibling")) || Side(page).HasChanges)
        {
            yield return $"Link does not start with the students who have the same phone: {string.Join(" / ", words)}";
        }

        ShellCheck.Click(Named<Button>(page, "SaveForm"));
        Settle(window);

        if (!SettingsCheck.Words(page).Contains("Choose a student from the list.") || asked.Count > 0)
        {
            yield return "Link with nobody chosen does not say what to do";
        }

        // Both have brothers and sisters: staff are asked, with every name. No links nobody.
        Named<TextBox>(page, "FindSibling").Text = "old";
        Until(() => SettingsCheck.Words(page).Contains("Old Student"));
        Choices(page).Single().IsChecked = true;
        ShellCheck.Click(Named<Button>(page, "SaveForm"));
        Until(() => page.Profile.Form?.Problem.Length > 0);

        if (asked is not [var question] || !question.Contains("Binu Rao", StringComparison.Ordinal)
            || !question.Contains("Old Student", StringComparison.Ordinal) || page.Profile.Form?.Problem != "Nothing was linked."
            || school.Family.Count != 1)
        {
            yield return $"Two groups are made one without a question that names all: {string.Join(" / ", asked)}";
        }

        answer = true;
        ShellCheck.Click(Named<Button>(page, "SaveForm"));
        Until(() => !Side(page).IsOpen);
        Settle(window);
        words = SettingsCheck.Words(page);

        if (school.Family.Count != 2 || !words.Contains("Old Student was linked.") || !words.Contains("Old Student"))
        {
            yield return $"A linked brother or sister is not shown: {string.Join(" / ", words)}";
        }

        // Remove asks first.
        answer = false;
        asked.Clear();
        ShellCheck.Click(Named<Button>(page, "RemoveSibling"));
        Settle(window);

        if (asked.Count != 1 || school.Family.Count != 2)
        {
            yield return "Remove does not ask first";
        }

        answer = true;
        ShellCheck.Click(Named<Button>(page, "RemoveSibling"));
        Until(() => SettingsCheck.Words(page).Contains("Binu Rao was removed from the brothers and sisters."));

        if (school.Family.Count != 1 || !SettingsCheck.Words(page).Contains("Binu Rao was removed from the brothers and sisters."))
        {
            yield return "A brother or sister cannot be removed";
        }

        // TEST-252, the part on the screen.
        ShellCheck.Click(page.MainButton!);
        Settle(window);
        Named<TextBox>(page, "FullName").Text = "আশা";
        ShellCheck.Click(Named<Button>(page, "SaveForm"));
        Settle(window);

        if (!SettingsCheck.Words(page).Contains(StudentMessages.WrongLetters) || !IsOn(window, Named<TextBox>(page, "FullName")))
        {
            yield return "A name in letters that cannot be printed is not refused at its box";
        }

        Side(page).AskToLeave = _ => true;
        Side(page).RequestClose();
        window.Close();

        // Who may not edit sees the list without its buttons.
        (window, page) = Open(themes, new School(), Role.Accountant);
        OpenProfile(page, "Asha Rao");

        if (Below(page).OfType<Button>().Any(button => button.Name is "LinkSibling" or "RemoveSibling")
            || !SettingsCheck.Words(page).Contains("Binu Rao"))
        {
            yield return "An accountant can link brothers and sisters, or does not see them";
        }

        window.Close();
    }

    private static List<RadioButton> Choices(FrameworkElement page) => Below(page).OfType<RadioButton>().ToList();

    private sealed partial class School : ISiblingStore
    {
        public List<StudentSummary> Family { get; } = [new(2, "2026/2", "Binu Rao", new DateOnly(2014, 2, 1), "Class 3 A")];

        // Without words, one with the same phone. The student who left stands for one with a group of his own.
        public Result<IReadOnlyList<SiblingChoice>> FindToLink(long studentId, string? text) => Ready<IReadOnlyList<SiblingChoice>>(() =>
            string.IsNullOrWhiteSpace(text)
                ? [new(Short(3), true)]
                : Students.Where(one => one.Id > 2 && one.Student.FullName.Contains(text, StringComparison.OrdinalIgnoreCase))
                    .Select(one => new SiblingChoice(Short(one.Id), one.Id == 3)).ToList());

        public Result<SiblingLink> Link(long studentId, long otherId, IReadOnlyCollection<long>? agreed, CurrentUser user)
        {
            var everyone = Family.Append(Short(studentId)).Append(Short(otherId)).ToList();

            if (otherId == 4 && agreed is null)
            {
                return Result.Success(new SiblingLink(false, everyone));
            }

            Family.Add(Short(otherId));
            return Result.Success(new SiblingLink(true, everyone));
        }

        public Result Remove(long studentId, long siblingId, CurrentUser user)
        {
            Family.RemoveAll(one => one.Id == siblingId);
            return Result.Success();
        }

        private StudentSummary Short(long id)
        {
            var one = Students[(int)id - 1];
            return new StudentSummary(one.Id, one.AdmissionNo, one.Student.FullName, one.Student.DateOfBirth!.Value, one.Place!.ClassName);
        }
    }
}
