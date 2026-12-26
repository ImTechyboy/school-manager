using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Screens.UI42_Settings;

/// <summary>
/// "Teachers of a section" under Classes (TASK-053): choose the class teacher, and add or remove subject teachers.
/// Each change is saved as soon as it is made, with its own history row, so there is nothing to save at the end.
/// </summary>
public sealed class TeachersPanel : StackPanel
{
    public const string NoStaff = "Add staff first (Staff records), then choose their classes here.";
    public const string WholeClass = "Whole section";
    public const string NoClassTeacher = "Nobody";

    private readonly CurrentUser _user;
    private readonly IClassTeacherStore _store;
    private readonly ComboBox _section = FormParts.List([]);
    private readonly ComboBox _classTeacher = FormParts.List([]);
    private readonly ComboBox _staff = FormParts.List([]);
    private readonly ComboBox _subject = FormParts.List([]);
    private readonly StackPanel _lines = new();
    private readonly TextBlock _problem = FormParts.Text(string.Empty, "Label");
    private readonly Button _add;
    private TeacherSetup? _setup;
    private bool _filling;
    private bool _busy;

    public TeachersPanel(IClassTeacherStore store, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(user);
        _store = store;
        _user = user;
        Name = "Teachers";
        Children.Add(FormParts.Text("Teachers of a section", "SectionTitle", 8));
        Children.Add(FormParts.Text(
            "A teacher sees only the sections chosen here. Teacher logins are made under Users, and switched on or off under Security.",
            "Label",
            8));
        Children.Add(Labelled("Section", _section));
        Children.Add(Labelled("Class teacher", _classTeacher));
        Children.Add(_lines);
        Children.Add(Labelled("Teacher", _staff));
        Children.Add(Labelled("Subject", _subject));
        _add = FormParts.Button("Add subject teacher", "SecondButton", async () => await AddAsync());
        Children.Add(_add);
        (_section.Name, _classTeacher.Name, _staff.Name, _subject.Name, _add.Name) =
            ("TeacherSection", "ClassTeacher", "TeacherStaff", "TeacherSubject", "AddTeacher");
        Children.Add(_problem);
        _section.SelectionChanged += (_, _) => ShowSection();
        _classTeacher.SelectionChanged += async (_, _) => await ChangeClassTeacherAsync();
        Loaded += async (_, _) => await LoadAsync();
    }

    /// <summary>The words shown when something could not be done, or empty.</summary>
    public string Problem => _problem.Text;

    public async Task LoadAsync(long? keepSection = null)
    {
        var read = await new ReadTeacherSetupAction(_store).RunAsync(_user);

        if (!read.IsSuccess)
        {
            _problem.Text = read.Error!.Message;
            return;
        }

        _setup = read.Value;
        _problem.Text = _setup.Staff.Count == 0 ? NoStaff : string.Empty;
        _filling = true;
        _section.ItemsSource = _setup.Sections.Select(one => new Pick<long>(one.SectionId, one.Name)).ToList();
        _staff.ItemsSource = _setup.Staff.Select(one => new Pick<long>(one.Id, one.Name)).ToList();
        _section.SelectedItem = ((IEnumerable<Pick<long>>)_section.ItemsSource)
            .FirstOrDefault(one => one.Value == keepSection) ?? ((IEnumerable<Pick<long>>)_section.ItemsSource).FirstOrDefault();
        _filling = false;
        ShowSection();
    }

    private static FrameworkElement Labelled(string label, FrameworkElement box)
    {
        var field = new StackPanel { Margin = new Thickness(0, 0, 0, 8), Width = 280, HorizontalAlignment = HorizontalAlignment.Left };
        field.Children.Add(FormParts.Text(label, "Label"));
        field.Children.Add(box);
        return field;
    }

    private SectionTeachers? Current =>
        _section.SelectedItem is Pick<long> chosen ? _setup?.Sections.FirstOrDefault(one => one.SectionId == chosen.Value) : null;

    private void ShowSection()
    {
        if (_filling || Current is not { } section || _setup is null)
        {
            return;
        }

        _filling = true;
        var staff = new List<object> { new Pick<long?>(null, NoClassTeacher) };
        staff.AddRange(_setup.Staff.Select(one => new Pick<long?>(one.Id, one.Name)));
        _classTeacher.ItemsSource = staff;
        _classTeacher.SelectedItem = staff.Cast<Pick<long?>>().First(one => one.Value == section.ClassTeacherId);
        var subjects = new List<object> { new Pick<long?>(null, WholeClass) };
        subjects.AddRange(section.Subjects.Select(one => new Pick<long?>(one.Id, one.Name)));
        _subject.ItemsSource = subjects;
        _subject.SelectedIndex = 0;
        _lines.Children.Clear();

        foreach (var row in section.Teachers)
        {
            var line = FormParts.Row(
                FormParts.Text($"{row.Name}: {row.Subject ?? WholeClass}", "Body"),
                FormParts.Button("Remove", "QuietButton", async () => await RemoveAsync(row.Id)));
            line.Margin = new Thickness(0, 0, 0, 4);
            _lines.Children.Add(line);
        }

        _filling = false;
    }

    private async Task ChangeClassTeacherAsync()
    {
        if (_filling || Current is not { } section || _classTeacher.SelectedItem is not Pick<long?> chosen)
        {
            return;
        }

        await Run(_classTeacher, section.SectionId, () => new SetClassTeacherAction(_store).RunAsync(_user, section.SectionId, section.Version, chosen.Value));
    }

    private async Task AddAsync()
    {
        if (Current is not { } section)
        {
            return;
        }

        if (_staff.SelectedItem is not Pick<long> teacher)
        {
            _problem.Text = "Choose the teacher.";
            return;
        }

        var subject = (_subject.SelectedItem as Pick<long?>)?.Value;
        await Run(_staff, section.SectionId, () => new AddSectionTeacherAction(_store).RunAsync(_user, section.SectionId, teacher.Value, subject));
    }

    private async Task RemoveAsync(long id)
    {
        // The line is gone with the reload, so the keyboard goes to the box for the next teacher.
        await Run(_staff, Current?.SectionId, () => new RemoveSectionTeacherAction(_store).RunAsync(_user, id));
    }

    // One change at a time: a second press while the first is saving does nothing, and nothing can be typed meanwhile.
    // The keyboard comes back to <paramref name="back"/>, as after Save elsewhere (DEC-48).
    private async Task Run(Control back, long? section, Func<Task<Result>> save)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        IsEnabled = false;

        try
        {
            var saved = await save();
            await LoadAsync(section);

            // After the reload, which clears the line, so the refusal stays on the screen.
            if (!saved.IsSuccess)
            {
                _problem.Text = saved.Error!.Message;
            }
        }
        finally
        {
            IsEnabled = true;
            _busy = false;
            back.Focus();
        }
    }
}
