using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using SchoolManager.Application.Common;
using SchoolManager.Application.Students;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI10_Students;

namespace SchoolManager.Desktop.Screens.UI11_Profile;

/// <summary>Finds a student who is a brother or sister, and links the two (DEC-75).</summary>
public sealed class LinkForm : StudentForm
{
    private const string NotLinked = "Nothing was linked.";

    private readonly StudentParts _parts;
    private readonly CurrentUser _user;
    private readonly StudentProfile _student;
    private readonly Func<string, string, string, string, bool> _ask;
    private readonly TextBox _find = FormParts.Box();
    private readonly StackPanel _choices = new() { Name = "Choices" };
    private readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private SiblingChoice? _chosen;
    private int _search;

    /// <param name="ask">Asks before two groups become one.</param>
    public LinkForm(
        StudentParts parts, CurrentUser user, StudentProfile student, Func<string, string, string, string, bool> ask)
        : base("Link a brother or sister", "Link")
    {
        ArgumentNullException.ThrowIfNull(student);
        _parts = parts;
        _user = user;
        _student = student;
        _ask = ask;
        _find.Name = "FindSibling";
        Fields.Children.Add(FormParts.Text(
            $"Choose a brother or sister of {student.Student.FullName}. The sibling discount then changes in fees that are not billed yet.",
            below: 12));
        Add("Name, admission no. or phone", _find, onSave: () => _chosen is null ? "Choose a student from the list." : null);
        Fields.Children.Add(_choices);
        _find.TextChanged += (_, _) =>
        {
            _typing.Stop();
            _typing.Start();
        };
        _typing.Tick += async (_, _) => await FindAsync();
        Loaded += async (_, _) =>
        {
            _find.Focus();
            await FindAsync();
        };
        Unloaded += (_, _) => _typing.Stop();
        Opened();
    }

    public override string DoneText => $"{_chosen?.Student.Name} was linked.";

    public override async Task<Result> SaveAsync()
    {
        var other = _chosen!.Student.Id;
        var link = new LinkSiblingAction(_parts.Siblings);
        var linked = await link.RunAsync(_user, _student.Id, other);

        // Asked again if somebody was added to one of the groups while the question was open.
        while (linked is { IsSuccess: true, Value: { Saved: false } both })
        {
            var names = string.Join("\n", both.Everyone.Select(one => $"{one.Name}, {one.ClassName}, admission no. {one.AdmissionNo}"));

            if (!_ask(
                "Make these one group?",
                $"Both students already have brothers and sisters. All of these become brothers and sisters:\n\n{names}",
                "Link all",
                "Do not link"))
            {
                return Result.Failure(new AppError(AppErrorKind.Input, NotLinked));
            }

            linked = await link.RunAsync(_user, _student.Id, other, both.Everyone.Select(one => one.Id).ToList());
        }

        return linked;
    }

    protected override string Snapshot() => $"{_chosen?.Student.Id}";

    // Anything else that is refused means that the list is old.
    public override bool MeansOld(string message) => message != NotLinked;

    private async Task FindAsync()
    {
        _typing.Stop();
        var search = ++_search;
        var found = await new LinkSiblingAction(_parts.Siblings).FindAsync(_user, _student.Id, _find.Text);

        // An answer that comes late is not for the words that are in the box now.
        if (search != _search)
        {
            return;
        }

        _choices.Children.Clear();

        if (!found.IsSuccess)
        {
            Refuse(found.Error!.Message);
            return;
        }

        var students = found.Value;
        _chosen = students.FirstOrDefault(one => one.Student.Id == _chosen?.Student.Id);
        Say(students, samePhone: true, "Same parent phone");
        Say(students, samePhone: false, "Other students");

        if (students.Count == 0)
        {
            _choices.Children.Add(FormParts.Text(
                string.IsNullOrWhiteSpace(_find.Text)
                    ? "No other student has the same parent phone. Type a name, an admission number or a phone."
                    : "No student fits these words.",
                "Label"));
        }

        Typed();
    }

    private void Say(IReadOnlyList<SiblingChoice> students, bool samePhone, string heading)
    {
        var some = students.Where(one => one.SamePhone == samePhone).ToList();

        if (some.Count == 0)
        {
            return;
        }

        _choices.Children.Add(FormParts.Text(heading, "SectionTitle", 8));

        foreach (var one in some)
        {
            var words = new StackPanel();
            words.Children.Add(FormParts.Text(one.Student.Name));
            words.Children.Add(FormParts.Text($"{one.Student.ClassName}  ·  Admission no. {one.Student.AdmissionNo}", "Label"));
            var choice = new RadioButton
            {
                Content = words, GroupName = "Sibling", IsChecked = one == _chosen, Margin = new Thickness(0, 0, 0, 10),
            }.With("Dot");
            System.Windows.Automation.AutomationProperties.SetName(
                choice, $"{one.Student.Name}, {one.Student.ClassName}, admission no. {one.Student.AdmissionNo}");
            choice.Checked += (_, _) =>
            {
                _chosen = one;
                Typed();
            };
            _choices.Children.Add(choice);
        }
    }
}
