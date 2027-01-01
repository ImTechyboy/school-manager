using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Screens.UI42_Settings;

/// <summary>
/// "Teachers of a section" under Classes (TASK-053): choose the class teacher, and add or remove subject teachers.
/// A new class teacher is saved only by its own Save button, never at each step of an arrow key (DEC-114). Adding and
/// removing a subject teacher are buttons already, and are saved at once, each with its own history row.
/// </summary>
public sealed class TeachersPanel : StackPanel
{
    public const string NoStaff = "Add staff first (Staff records), then choose their classes here.";
    public const string WholeClass = "Whole section";
    public const string NoClassTeacher = "Nobody";
    public const string Saved = "Saved.";

    private readonly CurrentUser _user;
    private readonly IClassTeacherStore _store;
    private readonly ComboBox _section = FormParts.List([]);
    private readonly ComboBox _classTeacher = FormParts.List([]);
    private readonly ComboBox _staff = FormParts.List([]);
    private readonly ComboBox _subject = FormParts.List([]);
    private readonly StackPanel _lines = new();
    private readonly TextBlock _problem = FormParts.Text(string.Empty, "Label");
    private readonly Button _add;
    private readonly Button _save;
    private readonly Dictionary<long, long?> _pending = [];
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
        _save = FormParts.Button("Save class teacher", "SecondButton", async () => await SaveClassTeacherAsync());
        _save.HorizontalAlignment = HorizontalAlignment.Left;
        _save.Margin = new Thickness(0, 0, 0, 8);
        Children.Add(Labelled("Class teacher", _classTeacher));
        Children.Add(_save);
        Children.Add(_lines);
        Children.Add(Labelled("Teacher", _staff));
        Children.Add(Labelled("Subject", _subject));
        _add = FormParts.Button("Add subject teacher", "SecondButton", async () => await AddAsync());
        _add.HorizontalAlignment = HorizontalAlignment.Left;
        Children.Add(_add);
        (_section.Name, _classTeacher.Name, _staff.Name, _subject.Name, _add.Name) =
            ("TeacherSection", "ClassTeacher", "TeacherStaff", "TeacherSubject", "AddTeacher");
        _save.Name = "SaveClassTeacher";
        Children.Add(_problem);
        _section.SelectionChanged += (_, _) => ShowSection();
        _classTeacher.SelectionChanged += (_, _) => Remember();
        Loaded += async (_, _) => await LoadAsync();
    }

    /// <summary>The words shown when something could not be done, or empty.</summary>
    public string Problem => _problem.Text;

    /// <summary>A class teacher was chosen and not saved.</summary>
    public bool HasUnsavedWork => _pending.Count > 0;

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
        _staff.ItemsSource = _setup.Staff.Where(one => !one.Left).Select(one => new Pick<long>(one.Id, one.Name)).ToList();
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
        var shown = _pending.TryGetValue(section.SectionId, out var chosen) ? chosen : section.ClassTeacherId;
        var staff = new List<Pick<long?>> { new(null, NoClassTeacher) };
        staff.AddRange(_setup.Staff
            .Where(one => !one.Left || one.Id == section.ClassTeacherId)
            .Select(one => new Pick<long?>(one.Id, one.Left ? $"{one.Name} (left)" : one.Name)));
        _classTeacher.ItemsSource = staff;

        // The class teacher is always in the list, also one that is not known any more (BUG-256).
        _classTeacher.SelectedItem = staff.FirstOrDefault(one => one.Value == shown) ?? staff[0];
        var subjects = new List<object> { new Pick<long?>(null, WholeClass) };
        subjects.AddRange(section.Subjects.Select(one => new Pick<long?>(one.Id, one.Name)));
        _subject.ItemsSource = subjects;
        _subject.SelectedIndex = 0;
        _lines.Children.Clear();

        foreach (var row in section.Teachers)
        {

            // The words wrap and the button stays on the right, so a long name never pushes it out of the window (Issue 253).
            var remove = FormParts.Button("Remove", "QuietButton", async () => await RemoveAsync(row.Id));
            var words = FormParts.Text($"{row.Name}: {row.Subject ?? WholeClass}", "Body");
            words.VerticalAlignment = VerticalAlignment.Center;
            words.TextWrapping = TextWrapping.Wrap;
            DockPanel.SetDock(remove, Dock.Right);
            var line = new DockPanel { Margin = new Thickness(0, 0, 0, 4), HorizontalAlignment = HorizontalAlignment.Left };
            line.Children.Add(remove);
            line.Children.Add(words);
            _lines.Children.Add(line);
        }

        _filling = false;
    }

    // Only remembers the choice. Nothing is saved until Save class teacher (DEC-114).
    private void Remember()
    {
        if (_filling || Current is not { } section || _classTeacher.SelectedItem is not Pick<long?> chosen)
        {
            return;
        }

        if (chosen.Value == section.ClassTeacherId)
        {
            _pending.Remove(section.SectionId);
        }
        else
        {
            _pending[section.SectionId] = chosen.Value;
        }

        _problem.Text = string.Empty;
    }

    private async Task SaveClassTeacherAsync()
    {
        if (Current is not { } section || !_pending.TryGetValue(section.SectionId, out var staffId))
        {
            return;
        }

        var saved = await Run(
            _classTeacher, section.SectionId, () => new SetClassTeacherAction(_store).RunAsync(_user, section.SectionId, section.Version, staffId));

        if (saved)
        {
            _pending.Remove(section.SectionId);
            _problem.Text = Saved;
        }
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
    private async Task<bool> Run(Control back, long? section, Func<Task<Result>> save)
    {
        if (_busy)
        {
            return false;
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

            return saved.IsSuccess;
        }
        finally
        {
            IsEnabled = true;
            _busy = false;
            back.Focus();
        }
    }
}
