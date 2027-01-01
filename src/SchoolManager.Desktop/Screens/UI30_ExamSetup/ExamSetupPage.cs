using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.Exams;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Screens.UI30_ExamSetup;

/// <summary>
/// UI-30: the exams of the school year on the left. On the right, for the class chosen: its share, its main subjects, and
/// the maximum and pass marks and date of each (TASK-061). Under it, what the shares of each class add up to: results can be
/// finalised only at exactly 100. Each change is saved by its own button, one at a time. The rules are in the actions.
/// </summary>
public sealed class ExamSetupPage : UserControl, IUnsavedWork, IFitsNarrow
{
    public const string NoYear = "The school year is not set up yet.";
    public const string NoExams = "No exams yet. Add the first one, such as Half-yearly.";
    public const string NoClasses = "No class has main subjects yet. Add them under Settings, Subjects.";
    public const string BadNumber = "Type the marks as a number such as 80 or 33.5.";
    public const string Saved = "Saved.";

    private readonly IExamStore _store;
    private readonly CurrentUser _user;
    private readonly ListBox _exams = new ListBox { Name = "ExamList", MinHeight = 120, MaxHeight = 260 }.With("ChoiceList");
    private readonly TextBox _name = FormParts.Box(longest: 60);
    private readonly ComboBox _class = FormParts.List([]);
    private readonly TextBox _share = FormParts.Box(longest: 3);
    private readonly StackPanel _subjects = new();
    private readonly StackPanel _totals = new() { Name = "ShareTotals" };
    private readonly MessageBar _message = new MessageBar { Kind = MessageKind.Problem, Margin = new Thickness(0, 0, 0, 8) }.KeepInView();
    private readonly Button _retry = new() { Content = "Try again", Name = "RetryExams", Visibility = Visibility.Collapsed };
    private readonly Button _reload = new() { Content = "Reload", Name = "ReloadExams", Visibility = Visibility.Collapsed };
    private readonly WrapPanel _body = new();
    private Pick<long>? _shownExam;
    private object? _shownClass;
    private bool _programmatic;
    private readonly StackPanel _right = new() { Margin = new Thickness(0, 0, 0, 0) };
    private readonly Button _saveClass = new() { Content = "Save this class", Name = "SaveExamClass" };
    private readonly Button _removeClass = new() { Content = "Take this class out", Name = "RemoveExamClass" };
    private readonly Dictionary<long, (CheckBox On, TextBox Max, TextBox Pass, DatePicker Date)> _lines = [];
    private ExamSetup? _setup;
    private string _kept = string.Empty;
    private bool _filling;
    private bool _busy;

    public ExamSetupPage(IExamStore store, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(user);
        (_store, _user) = (store, user);
        Focusable = false;
        (_name.Name, _class.Name, _share.Name) = ("ExamName", "ExamClass", "ExamShare");
        AutomationProperties.SetName(_exams, "Exams");
        AutomationProperties.SetName(_name, "Name of the exam");
        AutomationProperties.SetName(_class, "Class");
        AutomationProperties.SetName(_share, "Share of the class in this exam, percent");
        _saveClass.SetResourceReference(StyleProperty, "MainButton");
        _removeClass.SetResourceReference(StyleProperty, "QuietButton");
        _retry.SetResourceReference(StyleProperty, "SecondButton");
        _reload.SetResourceReference(StyleProperty, "SecondButton");
        _retry.Margin = _reload.Margin = new Thickness(0, 0, 8, 8);

        var add = FormParts.Button("Add exam", "SecondButton", async () => await AddAsync());
        var rename = FormParts.Button("Rename", "SecondButton", async () => await RenameAsync());
        var remove = FormParts.Button("Remove exam", "QuietButton", async () => await RemoveExamAsync());
        (add.Name, rename.Name, remove.Name) = ("AddExam", "RenameExam", "RemoveExam");
        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };

        foreach (var button in new[] { add, rename, remove })
        {
            button.Margin = new Thickness(0, 0, 8, 8);
            buttons.Children.Add(button);
        }

        var left = new StackPanel { Width = 260, Margin = new Thickness(0, 0, 24, 12) };
        left.Children.Add(FormParts.Text("Exams", "SectionTitle", 8));
        left.Children.Add(_exams);
        left.Children.Add(FormParts.Text("Name", "Label", 2));
        left.Children.Add(_name);
        left.Children.Add(buttons);

        _right.Children.Add(FormParts.Text("Class, share and subjects", "SectionTitle", 8));
        _right.Children.Add(FormParts.Text("Class", "Label", 2));
        _class.Margin = new Thickness(0, 0, 0, 8);
        _class.Width = 260;
        _class.HorizontalAlignment = HorizontalAlignment.Left;
        _right.Children.Add(_class);
        _right.Children.Add(FormParts.Text("Share of this exam in the class result (%)", "Label", 2));
        _share.Width = 80;
        _share.HorizontalAlignment = HorizontalAlignment.Left;
        _share.Margin = new Thickness(0, 0, 0, 8);
        _right.Children.Add(_share);
        _right.Children.Add(_subjects);
        var classButtons = FormParts.Row(_saveClass, _removeClass);
        _saveClass.Margin = new Thickness(0, 8, 8, 8);
        _removeClass.Margin = new Thickness(0, 8, 0, 8);
        _right.Children.Add(classButtons);

        _body.Children.Add(left);
        _body.Children.Add(_right);
        var page = new StackPanel();
        page.Children.Add(_message);
        page.Children.Add(FormParts.Row(_retry, _reload));
        page.Children.Add(_body);
        page.Children.Add(FormParts.Text("Shares of each class", "SectionTitle", 8));
        page.Children.Add(_totals);
        ((StackPanel)_totals).Margin = new Thickness(0, 0, 0, 12);
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = page };

        _exams.SelectionChanged += (_, _) => ExamChosen();
        _class.SelectionChanged += (_, _) => ClassChosen();
        _retry.Click += async (_, _) =>
        {
            await LoadAsync(Exam?.Id, null, false, focusFirst: true);

            if (_setup is not null)
            {
                Say(string.Empty);
            }
        };
        _reload.Click += async (_, _) => await ReloadAsync();
        _saveClass.Click += async (_, _) => await SaveClassAsync();
        _removeClass.Click += async (_, _) => await RemoveClassAsync();
        _share.TextChanged += (_, _) =>
        {
            if (!_programmatic)
            {
                Say(string.Empty);
            }
        };
        Loaded += async (_, _) => await LoadAsync();
    }

    /// <summary>The boxes and buttons wrap, so the page fits half a screen (Issue 253, DEC-155).</summary>
    public bool FitsNarrow => true;

    /// <summary>The words on the page when something is wrong or done, or empty.</summary>
    public string Problem => _message.Text;

    /// <summary>True once the exams are on the screen.</summary>
    public bool IsReady => _setup is not null;

    /// <summary>The share, subjects and marks of the class on the screen were typed and not saved.</summary>
    public bool HasUnsavedWork => ClassWork || (_setup is not null && _name.Text.Trim() != (Exam?.Name ?? string.Empty));

    /// <summary>Asks before typed work is dropped. False if the user stays. Set by the checks.</summary>
    public Func<bool>? AskToLeave { get; set; }

    /// <summary>Answers a question that must be confirmed, by its heading. Set by the checks.</summary>
    public Func<string, bool>? Confirmer { get; set; }

    private bool Confirm(string heading, string message, string act) =>
        Confirmer?.Invoke(heading) ?? ConfirmBox.Ask(Window.GetWindow(this), heading, message, act, "Keep it");

    private bool ClassWork => _setup is not null && Snapshot() != _kept;

    private bool Leave(bool any) => !(any ? HasUnsavedWork : ClassWork) || (AskToLeave ?? (() => ConfirmBox.LeaveWithoutSaving(Window.GetWindow(this))))();

    public async Task LoadAsync(long? keepExam = null, string? keepClass = null, bool newest = false, bool focusFirst = false)
    {
        var read = await new ReadExamSetupAction(_store).RunAsync(_user);
        _retry.Visibility = Visibility.Collapsed;

        if (!read.IsSuccess)
        {
            _body.IsEnabled = false;
            _retry.Visibility = Visibility.Visible;
            Say(read.Error!.Message);
            return;
        }

        _body.IsEnabled = true;
        _setup = read.Value;
        _filling = true;
        _exams.ItemsSource = _setup.Exams.Select(one => new Pick<long>(one.Id, one.Name)).ToList();
        var picks = (IEnumerable<Pick<long>>)_exams.ItemsSource;
        _exams.SelectedItem = (newest ? picks.LastOrDefault() : picks.FirstOrDefault(one => one.Value == keepExam)) ?? picks.FirstOrDefault();
        _shownExam = _exams.SelectedItem as Pick<long>;
        _filling = false;
        ShowTotals();
        ShowExam(keepClass);

        if (_setup.Year is null)
        {
            Say(NoYear);
        }
        else if (_setup.Exams.Count == 0 && _message.Text.Length == 0)
        {
            Say(NoExams, MessageKind.Success);
        }

        if (focusFirst)
        {
            _exams.Focus();
        }
    }

    // An old message is not about what is on the screen now (BUG-386).
    private void ClearNote()
    {
        if (_programmatic || _filling)
        {
            return;
        }

        _reload.Visibility = Visibility.Collapsed;
        Say(string.Empty);
    }

    // Another exam or class over typed work asks first, and goes back if the user stays (BUG-344).
    private void ExamChosen()
    {
        if (_filling)
        {
            return;
        }

        if (!Leave(any: true))
        {
            _filling = true;
            _exams.SelectedItem = _shownExam;
            _filling = false;
            _exams.Focus();
            (_exams.ItemContainerGenerator.ContainerFromItem(_shownExam) as ListBoxItem)?.Focus();
            return;
        }

        _shownExam = _exams.SelectedItem as Pick<long>;
        ClearNote();
        ShowExam();
    }

    private void ClassChosen()
    {
        if (_filling)
        {
            return;
        }

        if (!Leave(any: false))
        {
            _filling = true;
            _class.SelectedItem = _shownClass;
            _filling = false;
            return;
        }

        _shownClass = _class.SelectedItem;
        ClearNote();
        ShowClass();
    }

    private async Task ReloadAsync()
    {
        if (!Leave(any: true))
        {
            return;
        }

        _reload.Visibility = Visibility.Collapsed;
        await LoadAsync(Exam?.Id, (_class.SelectedItem as Pick<(long, long?)>)?.Name);
        Say(string.Empty);
        _exams.Focus();
    }

    private ExamRow? Exam => _exams.SelectedItem is Pick<long> chosen ? _setup?.Exams.FirstOrDefault(one => one.Id == chosen.Value) : null;

    private ExamClassChoice? Choice => _class.SelectedItem is Pick<(long, long?)> chosen
        ? _setup?.Classes.FirstOrDefault(one => (one.ClassLevelId, one.StreamId) == chosen.Value)
        : null;

    private ExamClassRow? Row => Exam is { } exam && Choice is { } choice
        ? exam.Classes.FirstOrDefault(one => one.ClassLevelId == choice.ClassLevelId && one.StreamId == choice.StreamId)
        : null;

    private void ShowExam(string? keepClass = null)
    {
        if (_filling)
        {
            return;
        }

        _right.IsEnabled = Exam is not null && _setup is { Classes.Count: > 0 };
        _name.Text = Exam?.Name ?? string.Empty;
        _filling = true;
        var keep = keepClass ?? (_class.SelectedItem as Pick<(long, long?)>)?.Name;
        var picks = (_setup?.Classes ?? []).Select(one => new Pick<(long, long?)>(
            (one.ClassLevelId, one.StreamId), Exam?.Classes.Any(row => row.ClassLevelId == one.ClassLevelId && row.StreamId == one.StreamId) == true ? $"{one.Name} (set)" : one.Name)).ToList();
        _class.ItemsSource = picks;
        _class.SelectedItem = picks.FirstOrDefault(one => one.Name == keep || one.Name == $"{keep} (set)") ?? picks.FirstOrDefault();
        _shownClass = _class.SelectedItem;
        _filling = false;
        ShowClass();

        if (_setup is { Year: not null, Classes.Count: 0 })
        {
            Say(NoClasses);
        }
    }

    private void ShowClass()
    {
        if (_filling)
        {
            return;
        }

        _subjects.Children.Clear();
        _lines.Clear();
        var row = Row;
        _programmatic = true;
        _share.Text = row is null ? string.Empty : row.Share.ToString(CultureInfo.InvariantCulture);
        _programmatic = false;
        _removeClass.IsEnabled = row is not null;

        foreach (var subject in Choice?.Subjects ?? [])
        {
            var saved = row?.Subjects.FirstOrDefault(one => one.ClassSubjectId == subject.ClassSubjectId);
            var on = new CheckBox
            {
                Content = new TextBlock { Text = subject.Name, TextWrapping = TextWrapping.Wrap, MaxWidth = 170 },
                IsChecked = row is null || saved is not null, Width = 210, VerticalAlignment = VerticalAlignment.Center,
            };
            AutomationProperties.SetName(on, subject.Name);
            on.SetResourceReference(StyleProperty, "Tick");
            var max = FormParts.Box(Marks(saved?.MaxX100 ?? 10000), 7);
            var pass = FormParts.Box(Marks(saved?.PassX100 ?? 3300), 7);
            var date = FormParts.Date(saved?.Date);
            (on.Name, max.Name, pass.Name, date.Name) =
                ($"Subject{subject.ClassSubjectId}", $"Max{subject.ClassSubjectId}", $"Pass{subject.ClassSubjectId}", $"Date{subject.ClassSubjectId}");
            AutomationProperties.SetName(max, $"{subject.Name}, maximum marks");
            AutomationProperties.SetName(pass, $"{subject.Name}, pass marks");
            AutomationProperties.SetName(date, $"{subject.Name}, date");
            (max.Width, pass.Width) = (80, 80);
            max.Margin = pass.Margin = date.Margin = new Thickness(0, 0, 8, 4);
            _subjects.Children.Add(SubjectRow(on, ("Maximum", max), ("Pass", pass), ("Date", date)));
            _lines[subject.ClassSubjectId] = (on, max, pass, date);

            // A subject that is not ticked cannot be given marks or a date. A new maximum moves the pass marks along if they
            // were the usual third of the old maximum (BUG-356).
            void Tick() => (max.IsEnabled, pass.IsEnabled, date.IsEnabled) = (on.IsChecked == true, on.IsChecked == true, on.IsChecked == true);
            on.Checked += (_, _) =>
            {
                Tick();
                ClearNote();
            };
            on.Unchecked += (_, _) =>
            {
                Tick();
                ClearNote();
            };
            max.TextChanged += (_, _) => ClearNote();
            pass.TextChanged += (_, _) => ClearNote();
            date.SelectedDateChanged += (_, _) => ClearNote();
            Tick();
            var lastMax = max.Text;
            max.LostFocus += (_, _) =>
            {
                if (X100(lastMax) is { } old && X100(max.Text) is { } now && X100(pass.Text) == old * 33 / 100 && now != old)
                {
                    pass.Text = Marks(now * 33 / 100);
                }

                lastMax = max.Text;
            };
        }

        _kept = Snapshot();
        _programmatic = false;
    }

    // A label stays with its box; a subject's boxes go under the tick when the room is short.
    private static WrapPanel SubjectRow(CheckBox on, params (string Label, FrameworkElement Box)[] boxes)
    {
        var row = new WrapPanel();
        row.Children.Add(on);

        foreach (var (label, box) in boxes)
        {
            row.Children.Add(FormParts.Row(FormParts.Text(label, "Label"), box));
        }

        return row;
    }

    private void ShowTotals()
    {
        _totals.Children.Clear();

        foreach (var share in _setup?.Shares ?? [])
        {
            _totals.Children.Add(FormParts.Text(
                share.Total == 100 ? $"{share.ClassName} shares total 100%." : CheckSharesAction.Message(share), "Body", 4));
        }
    }

    private string Snapshot() =>
        $"{_share.Text}|{string.Join(";", _lines.OrderBy(one => one.Key).Select(one => $"{one.Key}:{one.Value.On.IsChecked}:{one.Value.Max.Text}:{one.Value.Pass.Text}:{one.Value.Date.SelectedDate}"))}";

    private async Task AddAsync()
    {
        if (!Leave(any: false))
        {
            return;
        }

        await Run(_name, null, () => new AddExamAction(_store).RunAsync(_user, _name.Text), newest: true);
    }

    private async Task RenameAsync()
    {
        if (Exam is { } exam && Leave(any: false))
        {
            await Run(_name, exam.Id, () => new RenameExamAction(_store).RunAsync(_user, exam.Id, exam.Version, _name.Text));
        }
    }

    private async Task RemoveExamAsync()
    {
        if (Exam is { } exam && Confirm($"Remove {exam.Name}?", "The exam and the shares and subjects set for it are removed. This cannot be undone.", "Remove exam"))
        {
            await Run(_name, null, () => new RemoveExamAction(_store).RunAsync(_user, exam.Id, exam.Version));
        }
    }

    private async Task SaveClassAsync()
    {
        if (Exam is not { } exam || Choice is not { } choice)
        {
            return;
        }

        if (!int.TryParse(_share.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var share))
        {
            Say(SaveExamClassAction.BadShare);
            _share.Focus();
            return;
        }

        var subjects = new List<ExamSubjectRow>();

        foreach (var subject in choice.Subjects.Where(one => _lines[one.ClassSubjectId].On.IsChecked == true))
        {
            var line = _lines[subject.ClassSubjectId];

            if (X100(line.Max.Text) is not { } max || X100(line.Pass.Text) is not { } pass)
            {
                Say(BadNumber);
                (X100(line.Max.Text) is null ? line.Max : line.Pass).Focus();
                return;
            }

            subjects.Add(new ExamSubjectRow(
                subject.ClassSubjectId, subject.Name, max, pass, line.Date.SelectedDate is { } date ? DateOnly.FromDateTime(date) : null));
        }

        var row = Row;
        await Run(
            _share, exam.Id,
            () => new SaveExamClassAction(_store).RunAsync(_user, new SaveExamClass(exam.Id, choice.ClassLevelId, choice.StreamId, share, row?.Version ?? 0, subjects)),
            choice.Name);
    }

    private async Task RemoveClassAsync()
    {
        if (Row is { } row && Exam is { } exam
            && Confirm($"Take {row.ClassName} out of {exam.Name}?", "Its share and the subjects, marks and dates set for this class in the exam are removed. This cannot be undone.", "Take it out"))
        {
            await Run(_class, exam.Id, () => new RemoveExamClassAction(_store).RunAsync(_user, row.Id, row.Version));
        }
    }

    private static string Marks(int x100) => (x100 / 100m).ToString("0.##", CultureInfo.InvariantCulture);

    private static int? X100(string text) =>
        decimal.TryParse(text.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) && number >= 0 && decimal.Round(number, 2) == number && number < 100000
            ? (int)(number * 100)
            : null;

    private void Say(string text, MessageKind kind = MessageKind.Problem)
    {
        _message.Kind = kind;
        _message.Text = text;
        _message.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    // One change at a time: a second press while it saves does nothing, and nothing can be typed meanwhile. The keyboard
    // comes back to the box that was used (DEC-48).
    private async Task<bool> Run(Control back, long? keepExam, Func<Task<Result>> save, string? keepClass = null, bool newest = false)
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

            // A refused save keeps what was typed, so it can be corrected. Only "Someone else changed this" offers Reload (BUG-342).
            if (saved.IsSuccess)
            {
                await LoadAsync(keepExam, keepClass, newest);
            }

            _reload.Visibility = !saved.IsSuccess && saved.Error!.Message == SchoolManager.Application.SchoolSettings.ConcurrentChange.Message
                ? Visibility.Visible
                : Visibility.Collapsed;
            Say(saved.IsSuccess ? Saved : saved.Error!.Message, saved.IsSuccess ? MessageKind.Success : MessageKind.Problem);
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
