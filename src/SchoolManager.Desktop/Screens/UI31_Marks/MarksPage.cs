using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SchoolManager.Application.Common;
using SchoolManager.Application.Exams;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Screens.UI31_Marks;

/// <summary>
/// UI-31: choose the exam, the class and the subject, then a grid of roll number, name and marks. Enter moves down, and each
/// line is saved as it is left, with "Saved 10:42 AM" in the footer. The same grid takes activity grades and remarks. The
/// rules (own subjects, the maximum, medical, retest and grace) are in the actions: this page only shows what they say.
/// </summary>
public sealed class MarksPage : UserControl, IUnsavedWork, IPageFooter, IFitsNarrow
{
    public const string NoExamForClass = "No exam is set up for this class yet. Another class is shown.";

    public const string NoChoices = "No exam is set up for you yet. Ask the principal.";
    public const string NoStudents = "There are no students to enter here.";
    public const string BadNumber = "Type the marks as a number such as 80 or 79.25.";
    public const string Remarks = "Remarks";
    public const string NotEntered = "Not entered";

    private static readonly string[] StatusNames = ["Marks", "Absent", "Medical", "Retest"];

    private readonly IMarksStore _store;
    private readonly IClock _clock;
    private readonly CurrentUser _user;
    private readonly bool _principal;
    private readonly ComboBox _exam = FormParts.List([]);
    private readonly ComboBox _section = FormParts.List([]);
    private readonly ComboBox _what = FormParts.List([]);
    private readonly MessageBar _message = new MessageBar { Kind = MessageKind.Problem, Margin = new Thickness(0, 0, 0, 8) }.KeepInView();
    private readonly Button _retry = new() { Content = "Try again", Name = "RetryMarks", Visibility = Visibility.Collapsed };
    private readonly Button _reload = new() { Content = "Reload", Name = "ReloadMarks", Visibility = Visibility.Collapsed };
    private readonly StackPanel _rows = new() { Name = "MarkRows" };
    private readonly List<Line> _lines = [];
    private readonly List<Task> _saving = [];
    private MarkChoices? _choices;
    private object? _shownExam;
    private object? _shownSection;
    private object? _shownWhat;
    private Kind _kind;
    private long _id;
    private long _examId;
    private long _sectionId;
    private int _maxX100;
    private int _load;
    private bool _filling;
    private bool _loading;
    private string _status = string.Empty;

    public MarksPage(IMarksStore store, IClock clock, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(user);
        (_store, _clock, _user) = (store, clock, user);
        _principal = RolePermissions.Check(user, new Permission(Area.FinalResults, Verb.Approve)).IsSuccess;
        Focusable = false;
        (_exam.Name, _section.Name, _what.Name) = ("MarksExam", "MarksClass", "MarksSubject");
        AutomationProperties.SetName(_exam, "Exam");
        AutomationProperties.SetName(_section, "Class");
        AutomationProperties.SetName(_what, "Subject");
        _retry.SetResourceReference(StyleProperty, "SecondButton");
        _reload.SetResourceReference(StyleProperty, "SecondButton");
        _retry.Margin = _reload.Margin = new Thickness(0, 0, 8, 8);

        var top = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        top.Children.Add(Labelled("Exam", _exam));
        top.Children.Add(Labelled("Class", _section));
        top.Children.Add(Labelled("Subject", _what));
        var page = new StackPanel();
        page.Children.Add(FormParts.Text("Enter marks", "SectionTitle", 8));
        page.Children.Add(top);
        page.Children.Add(_message);
        page.Children.Add(new WrapPanel { Children = { _retry, _reload } });
        page.Children.Add(_rows);
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = page };

        _exam.SelectionChanged += async (_, _) => await ChosenAsync(1);
        _section.SelectionChanged += async (_, _) => await ChosenAsync(2);
        _what.SelectionChanged += async (_, _) => await ChosenAsync(3);
        _retry.Click += async (_, _) => await LoadAsync(focusFirst: true);
        _reload.Click += async (_, _) => await ReloadAsync();
        Loaded += async (_, _) => await LoadAsync();
    }

    public event EventHandler? MainButtonChanged;

    public Button? MainButton => null;

    /// <summary>The page fits a window down to 540 wide: the boxes of a line go onto a second row when the window is narrow (Issue 253).</summary>
    public bool FitsNarrow => true;

    public string Status => _status;

    /// <summary>The words on the page when something is wrong, or empty.</summary>
    public string Problem => _message.Text;

    /// <summary>True once the choices and the first grid are on the screen, or the reason there are none.</summary>
    public bool IsReady { get; private set; }

    /// <summary>A line that was typed and not saved yet, or one that is being saved.</summary>
    public bool HasUnsavedWork => _lines.Any(line => line.Dirty || line.Busy);

    /// <summary>Asks before typed work that could not be saved is dropped. False if the user stays. Set by the checks.</summary>
    public Func<bool>? AskToLeave { get; set; }

    private enum Kind
    {
        Marks,
        Activity,
        Remarks,
    }

    private sealed record What(Kind Kind, long Id, int MaxX100);

    /// <summary>The class to show first, when a class card of the teacher's Home asked for it.</summary>
    public long? WantedSection { get; init; }

    public async Task LoadAsync(bool focusFirst = false)
    {
        var read = await new ReadMarkChoicesAction(_store).RunAsync(_user);
        _retry.Visibility = Visibility.Collapsed;

        if (!read.IsSuccess)
        {
            Fail(read.Error!.Message, retry: true);
            return;
        }

        _choices = read.Value;

        if (_choices.Exams.Count == 0)
        {
            Fail(NoChoices, retry: false);
            return;
        }

        _filling = true;
        var oldExam = (_exam.SelectedItem as Pick<MarkExam>)?.Value.ExamId;
        _exam.ItemsSource = _choices.Exams.Select(one => new Pick<MarkExam>(one, one.Name)).ToList();
        var exams = _exam.Items.Cast<Pick<MarkExam>>().ToList();
        _exam.SelectedItem = exams.FirstOrDefault(one => one.Value.ExamId == oldExam)
            ?? exams.FirstOrDefault(one => WantedSection is { } wanted && one.Value.Sections.Any(section => section.SectionId == wanted))
            ?? exams.First();
        FillSections(oldExam is null ? WantedSection : null);
        _shownExam = _exam.SelectedItem;
        _filling = false;
        await ShowAsync(focusFirst: true);

        // The class on the card has no exam yet: say so, and do not leave the teacher in another class unawares (BUG-449).
        if (oldExam is null && WantedSection is { } wanted && !exams.Any(one => one.Value.Sections.Any(section => section.SectionId == wanted)))
        {
            Say(NoExamForClass);
        }
    }

    private void FillSections(long? wanted = null)
    {
        var exam = ((Pick<MarkExam>)_exam.SelectedItem).Value;
        var keep = wanted ?? (_section.SelectedItem as Pick<MarkSection>)?.Value.SectionId;
        _section.ItemsSource = exam.Sections.Select(one => new Pick<MarkSection>(one, one.Name)).ToList();
        _section.SelectedItem = _section.Items.Cast<Pick<MarkSection>>().FirstOrDefault(one => one.Value.SectionId == keep) ?? _section.Items.Cast<Pick<MarkSection>>().First();
        FillWhat();
        _shownSection = _section.SelectedItem;
    }

    private void FillWhat()
    {
        var section = ((Pick<MarkSection>)_section.SelectedItem).Value;
        var keep = (_what.SelectedItem as Pick<What>)?.Name;
        var picks = new List<Pick<What>>();
        picks.AddRange(section.Papers.Select(one => new Pick<What>(new What(Kind.Marks, one.ExamSubjectId, one.MaxX100), one.Subject)));
        picks.AddRange(section.Activities.Select(one => new Pick<What>(new What(Kind.Activity, one.ClassSubjectId, 0), $"{one.Subject} (activity)")));

        if (section.CanRemark)
        {
            picks.Add(new Pick<What>(new What(Kind.Remarks, 0, 0), Remarks));
        }

        _what.ItemsSource = picks;
        _what.SelectedItem = picks.FirstOrDefault(one => one.Name == keep) ?? picks.FirstOrDefault();
        _shownWhat = _what.SelectedItem;
    }

    // A choice over typed work that could not be saved asks first, and goes back if the user stays. A save in flight is
    // awaited, so a line is never dropped in the middle (BUG-288, BUG-344 of the earlier pages).
    private async Task ChosenAsync(int level)
    {
        if (_filling)
        {
            return;
        }

        await Task.WhenAll(_saving.ToArray());

        if (_lines.Any(line => line.Dirty) && !(AskToLeave ?? (() => ConfirmBox.LeaveWithoutSaving(Window.GetWindow(this))))())
        {
            _filling = true;
            _exam.SelectedItem = _shownExam;
            _section.SelectedItem = _shownSection;
            _what.SelectedItem = _shownWhat;
            _filling = false;
            return;
        }

        _filling = true;

        if (level == 1)
        {
            FillSections();
        }
        else if (level == 2)
        {
            FillWhat();
        }

        (_shownExam, _shownSection, _shownWhat) = (_exam.SelectedItem, _section.SelectedItem, _what.SelectedItem);
        _filling = false;
        await ShowAsync();
    }

    private async Task ReloadAsync()
    {
        await Task.WhenAll(_saving.ToArray());

        if (_lines.Any(line => line.Dirty) && !(AskToLeave ?? (() => ConfirmBox.LeaveWithoutSaving(Window.GetWindow(this))))())
        {
            return;
        }

        _reload.Visibility = Visibility.Collapsed;
        await ShowAsync(focusFirst: true);
        Say(string.Empty);
    }

    private void Fail(string text, bool retry)
    {
        Clear();
        Say(text, MessageKind.Problem);
        _retry.Visibility = retry ? Visibility.Visible : Visibility.Collapsed;
        _exam.IsEnabled = _section.IsEnabled = _what.IsEnabled = !retry && _choices is { Exams.Count: > 0 };
        IsReady = true;
        Changed();
    }

    private async Task ShowAsync(bool focusFirst = false)
    {
        if (_exam.SelectedItem is not Pick<MarkExam> exam || _section.SelectedItem is not Pick<MarkSection> section)
        {
            return;
        }

        _reload.Visibility = Visibility.Collapsed;
        _retry.Visibility = Visibility.Collapsed;
        var mine = ++_load;
        _loading = true;
        _rows.IsEnabled = false;
        (_examId, _sectionId) = (exam.Value.ExamId, section.Value.SectionId);

        if (_what.SelectedItem is not Pick<What> what)
        {
            _loading = false;
            Clear();
            Say("There is nothing to enter in this class.", MessageKind.Problem);
            _rows.IsEnabled = true;
            IsReady = true;
            return;
        }

        (_kind, _id, _maxX100) = (what.Value.Kind, what.Value.Id, what.Value.MaxX100);
        IReadOnlyList<Func<Line>>? builders = null;
        string? locked = null;
        AppError? error = null;

        if (_kind == Kind.Marks)
        {
            var marks = await new ReadMarkSheetAction(_store).RunAsync(_user, _id, _sectionId);
            error = marks.Error;
            locked = marks.IsSuccess && marks.Value.Locked ? Locked : null;
            builders = marks.IsSuccess ? marks.Value.Rows.Select(row => (Func<Line>)(() => MarkLine(row))).ToList() : null;
        }
        else if (_kind == Kind.Activity)
        {
            var grades = await new ReadActivityGradesAction(_store).RunAsync(_user, _examId, _id, _sectionId);
            error = grades.Error;
            locked = grades.IsSuccess && grades.Value.Locked ? Locked : null;
            builders = grades.IsSuccess ? grades.Value.Rows.Select(row => (Func<Line>)(() => ActivityLine(row))).ToList() : null;
        }
        else
        {
            var remarks = await new ReadRemarksAction(_store).RunAsync(_user, _examId, _sectionId);
            error = remarks.Error;
            locked = remarks.IsSuccess && remarks.Value.Locked ? Locked : null;
            builders = remarks.IsSuccess ? remarks.Value.Rows.Select(row => (Func<Line>)(() => RemarkLine(row))).ToList() : null;
        }

        // Only the answer to the last question is shown (BUG-286 of the attendance page).
        if (mine != _load)
        {
            return;
        }

        _loading = false;
        Clear();

        if (error is not null)
        {
            Fail(error.Message, retry: error.Kind != AppErrorKind.Rule);
            _rows.IsEnabled = true;
            return;
        }

        foreach (var build in builders!)
        {
            var line = build();
            _lines.Add(line);
            _rows.Children.Add(line.Row);
        }

        if (_lines.Count == 0)
        {
            _rows.Children.Add(FormParts.Text(NoStudents));
        }

        Say(locked ?? string.Empty, MessageKind.Problem);
        _rows.IsEnabled = locked is null;
        _exam.IsEnabled = _section.IsEnabled = _what.IsEnabled = true;
        IsReady = true;
        Changed();

        if (focusFirst && locked is null && _lines.Count > 0)
        {
            _lines[0].First.Focus();
        }
    }

    private const string Locked = "The results of this class are finalised. They must be unlocked first.";

    private void Clear()
    {
        _rows.Children.Clear();
        _lines.Clear();
    }

    // ---- the lines -------------------------------------------------------------------------------------------------

    private sealed class Line
    {
        public required long Enrolment { get; init; }

        public required Panel Row { get; init; }

        public required Control First { get; init; }

        public required Func<string> Key { get; init; }

        public required Func<Task<Result<long>>> Save { get; init; }

        public long Version { get; set; }

        public string Saved { get; set; } = string.Empty;

        public bool Busy { get; set; }

        public bool Dirty => Key() != Saved;

        public Action? AfterSave { get; set; }
    }

    private Line MarkLine(MarkRow row)
    {
        var marks = FormParts.Box(row.MarksX100 is { } now ? SaveMarkAction.Format(now) : string.Empty, 8);
        var status = FormParts.List(_principal ? StatusNames : StatusNames[..2]);
        var grace = FormParts.Box(row.GraceX100 > 0 ? SaveMarkAction.Format(row.GraceX100) : string.Empty, 8);
        var reason = FormParts.Box(row.GraceReason, 200);
        var hint = FormParts.Text(NotEntered, "Label");
        (marks.Name, status.Name, grace.Name, reason.Name) = ($"Marks{row.EnrolmentId}", $"Status{row.EnrolmentId}", $"Grace{row.EnrolmentId}", $"GraceReason{row.EnrolmentId}");
        AutomationProperties.SetName(marks, $"{row.Name}, marks");
        AutomationProperties.SetName(status, $"{row.Name}, status");
        AutomationProperties.SetName(grace, $"{row.Name}, grace marks");
        AutomationProperties.SetName(reason, $"{row.Name}, reason for grace marks");
        var mine = row.Status is MarkStatus.Absent ? 1 : row.Status is MarkStatus.Medical ? 2 : row.Status is MarkStatus.Retest ? 3 : 0;
        var setByPrincipal = !_principal && (row.Status is MarkStatus.Medical or MarkStatus.Retest || row.GraceX100 > 0);
        status.ItemsSource = _principal ? StatusNames : setByPrincipal ? StatusNames : StatusNames[..2];
        status.SelectedIndex = mine;
        (marks.Width, grace.Width, reason.Width, status.Width) = (90, 70, 220, 130);
        status.Margin = marks.Margin = grace.Margin = reason.Margin = new Thickness(0, 0, 8, 0);
        hint.Width = 90;
        hint.Visibility = row.Status == MarkStatus.NotEntered ? Visibility.Visible : Visibility.Collapsed;

        var panel = Frame(row.RollNo, row.Name, setByPrincipal ? 1 : 0);
        panel.Children.Add(marks);
        panel.Children.Add(status);

        if (_principal)
        {
            // The word and its box stay together when the line wraps (BUG-820).
            var word = FormParts.Text("Grace", "Label");
            (word.Margin, word.VerticalAlignment) = (new Thickness(0, 0, 8, 0), VerticalAlignment.Center);
            panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { word, grace } });
            panel.Children.Add(reason);
        }

        panel.Children.Add(hint);

        if (setByPrincipal)
        {
            foreach (var box in new Control[] { marks, status })
            {
                box.IsEnabled = false;
            }
        }

        string Key() => $"{status.SelectedIndex}|{marks.Text.Trim()}|{grace.Text.Trim()}|{reason.Text.Trim()}";

        var line = new Line
        {
            Enrolment = row.EnrolmentId, Row = panel, First = marks, Key = Key, Version = row.Version,
            Saved = Key(),
            Save = () =>
            {
                if (X100(marks.Text) is null && marks.Text.Trim().Length > 0 || X100(grace.Text) is null && grace.Text.Trim().Length > 0)
                {
                    return Task.FromResult(Result.Failure<long>(new AppError(AppErrorKind.Rule, BadNumber)));
                }

                var typed = marks.Text.Trim().Length == 0 ? (int?)null : X100(marks.Text);
                var entry = status.SelectedIndex switch
                {
                    1 => new MarkEntry(MarkStatus.Absent, null),
                    2 => new MarkEntry(MarkStatus.Medical, null),
                    3 => new MarkEntry(MarkStatus.Retest, typed, X100(grace.Text) ?? 0, reason.Text),
                    _ => new MarkEntry(typed is null ? MarkStatus.NotEntered : MarkStatus.Scored, typed, X100(grace.Text) ?? 0, reason.Text),
                };

                return new SaveMarkAction(_store).RunAsync(_user, _id, _sectionId, row.EnrolmentId, _lineVersion(row.EnrolmentId), entry);
            },
        };
        UpdateHint();

        // Typing marks into an Absent or Medical line makes it a marks line again. Absent and Medical have no marks.
        marks.TextChanged += (_, _) =>
        {
            if (marks.Text.Length > 0 && status.SelectedIndex is 1 or 2)
            {
                status.SelectedIndex = 0;
            }

            UpdateHint();
        };
        // Stepping through the list changes nothing but the choice: the line is saved when the keyboard leaves it, and then the boxes
        // of an Absent or Medical line are emptied (BUG-353).
        status.SelectionChanged += (_, _) => UpdateHint();
        line.AfterSave = () =>
        {
            if (status.SelectedIndex is 1 or 2)
            {
                (marks.Text, grace.Text, reason.Text) = (string.Empty, string.Empty, string.Empty);
            }
        };
        Wire(line, panel, marks, [marks, grace, reason]);
        return line;

        void UpdateHint() => hint.Visibility = marks.Text.Trim().Length == 0 && status.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private Func<long, long> _lineVersion => enrolment => _lines.First(one => one.Enrolment == enrolment).Version;

    private Line ActivityLine(ActivityRow row)
    {
        var grades = new List<string> { string.Empty };
        grades.AddRange(_choices?.Grades ?? []);
        var grade = FormParts.List(grades);
        grade.Name = $"Grade{row.EnrolmentId}";
        grade.Width = 130;
        AutomationProperties.SetName(grade, $"{row.Name}, grade");
        grade.SelectedItem = grades.FirstOrDefault(one => string.Equals(one, row.Grade, StringComparison.OrdinalIgnoreCase)) ?? string.Empty;
        var panel = Frame(row.RollNo, row.Name, 0);
        panel.Children.Add(grade);
        var line = new Line
        {
            Enrolment = row.EnrolmentId, Row = panel, First = grade, Version = row.Version,
            Key = () => (string)(grade.SelectedItem ?? string.Empty),
            Saved = (string)grade.SelectedItem!,
            Save = () => new ActivityGradeAction(_store).RunAsync(
                _user, _examId, _id, _sectionId, row.EnrolmentId, _lineVersion(row.EnrolmentId), (string?)grade.SelectedItem),
        };
        Wire(line, panel, grade, [grade]);
        return line;
    }

    private Line RemarkLine(RemarkRow row)
    {
        var remark = FormParts.Box(row.Remark, 300);
        remark.Name = $"Remark{row.EnrolmentId}";
        remark.HorizontalAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetName(remark, $"{row.Name}, remark");

        // The box takes the room that is left, up to 520, so it never runs past the edge (Issue 253).
        var panel = GridFrame(row.RollNo, row.Name);
        Grid.SetColumn(remark, 2);
        panel.Children.Add(remark);
        var line = new Line
        {
            Enrolment = row.EnrolmentId, Row = panel, First = remark, Version = row.Version,
            Key = () => remark.Text.Trim(),
            Saved = row.Remark ?? string.Empty,
            Save = () => new RemarkAction(_store).RunAsync(_user, _examId, _sectionId, row.EnrolmentId, _lineVersion(row.EnrolmentId), remark.Text),
        };
        Wire(line, panel, remark, [remark]);
        return line;
    }

    private static (TextBlock Number, TextBlock Name) Head(int? roll, string name)
    {
        var number = FormParts.Text(roll?.ToString(CultureInfo.InvariantCulture) ?? string.Empty, "Label");
        number.Width = 40;
        var text = FormParts.Text(name);
        text.Width = 220;
        text.Margin = new Thickness(0, 0, 8, 0);
        return (number, text);
    }

    private static WrapPanel Frame(int? roll, string name, int note)
    {
        var panel = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };

        // When the line is on two rows the gap to the next student is larger, so one student does not run into the next (BUG-822).
        panel.LayoutUpdated += (_, _) =>
        {
            // A new row begins where a part starts at the same place as the one before it, or further left. The heights are not used:
            // the roll number and the name are centred, so they begin lower than the boxes of the same row (BUG-824).
            var starts = panel.Children.OfType<FrameworkElement>().Where(one => one.IsVisible)
                .Select(one => one.TranslatePoint(default, panel).X).ToList();
            var gap = starts.Zip(starts.Skip(1)).Any(two => two.Second <= two.First) ? 14.0 : 4.0;

            if (panel.Margin.Bottom != gap)
            {
                panel.Margin = new Thickness(0, 0, 0, gap);
            }
        };
        var (number, text) = Head(roll, name);
        panel.Children.Add(number);
        panel.Children.Add(text);

        if (note > 0)
        {
            panel.ToolTip = "Set by the principal.";
        }

        return panel;
    }

    private static Grid GridFrame(int? roll, string name)
    {
        var panel = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 520, MinWidth = 120 });
        var (number, text) = Head(roll, name);
        Grid.SetColumn(text, 1);
        panel.Children.Add(number);
        panel.Children.Add(text);
        return panel;
    }

    // The keyboard is still in the line when it is in one of the line's lists: an open list shows its choices in a pop-up, which
    // is not a visual child of the line (BUG-353).
    private static bool Inside(Panel panel, DependencyObject now)
    {
        if (panel.IsAncestorOf(now) || Equals(now, panel) || panel.IsKeyboardFocusWithin
            || panel.Children.OfType<ComboBox>().Any(list => list.IsDropDownOpen))
        {
            return true;
        }

        for (DependencyObject? at = now; at is not null; at = VisualTreeHelper.GetParent(at) ?? LogicalTreeHelper.GetParent(at))
        {
            if (ItemsControl.ItemsControlFromItemContainer(at) is { } owner)
            {
                return panel.IsAncestorOf(owner);
            }
        }

        return false;
    }

    // A line is saved when the keyboard leaves it, and Enter in a box saves it and goes to the next line (UI-31).
    private void Wire(Line line, Panel panel, Control first, IReadOnlyList<Control> boxes)
    {
        panel.LostKeyboardFocus += (_, e) =>
        {
            if (e.NewFocus is DependencyObject now && !Inside(panel, now))
            {
                _ = SaveAsync(line, first);
            }
        };

        foreach (var box in boxes)
        {
            box.PreviewKeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter || box is ComboBox { IsDropDownOpen: true })
                {
                    return;
                }

                e.Handled = true;
                var at = _lines.IndexOf(line);
                _ = SaveAsync(line, first);

                // To the next line that can be typed in: a line the principal set is off.
                var next = _lines.Skip(at + 1).FirstOrDefault(one => one.First.IsEnabled);

                if (next is not null)
                {
                    next.First.Focus();
                    (next.First as TextBox)?.SelectAll();
                }
            };
        }
    }

    // One line at a time: a second save of the same line while it saves does nothing. A refusal keeps what was typed and puts
    // the keyboard back on the box (DEC-48).
    private Task SaveAsync(Line line, Control back)
    {
        if (line.Busy || !line.Dirty || _loading)
        {
            return Task.CompletedTask;
        }

        line.Busy = true;
        var task = RunSave(line, back);
        _saving.Add(task);
        return task;
    }

    private async Task RunSave(Line line, Control back)
    {
        var key = line.Key();

        try
        {
            var saved = await line.Save();

            if (!saved.IsSuccess)
            {
                _reload.Visibility = saved.Error!.Message == SchoolManager.Application.SchoolSettings.ConcurrentChange.Message ? Visibility.Visible : Visibility.Collapsed;
                Say($"{NameOf(line)}: {saved.Error.Message}", MessageKind.Problem);
                back.Focus();
                (back as TextBox)?.SelectAll();
                return;
            }

            line.Version = saved.Value;

            // Typed again while it saved: that stays unsaved, and is saved again below (BUG-363).
            if (line.Key() == key)
            {
                line.AfterSave?.Invoke();
                line.Saved = line.Key();
            }
            else
            {
                line.Saved = key;
            }

            _status = $"Saved {_clock.UtcNow.ToLocalTime().ToString("h:mm tt", CultureInfo.InvariantCulture)}";
            Say(string.Empty);
            Changed();
        }
        finally
        {
            line.Busy = false;
            _saving.RemoveAll(task => task.IsCompleted);
        }

        if (line.Dirty && !line.Row.IsKeyboardFocusWithin && !_loading)
        {
            await SaveAsync(line, back);
        }
    }

    private string NameOf(Line line) => ((TextBlock)line.Row.Children[1]).Text;

    private void Say(string text, MessageKind kind = MessageKind.Problem)
    {
        _message.Kind = kind;
        _message.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        _message.Text = text;

        if (text.Length > 0)
        {
            // After the layout, and after the keyboard went back to its box, so the message is what stays in sight.
            Dispatcher.BeginInvoke(
                () =>
                {
                    UpdateLayout();
                    _message.BringIntoView();
                },
                System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    private void Changed() => MainButtonChanged?.Invoke(this, EventArgs.Empty);

    private static int? X100(string text) =>
        decimal.TryParse(text.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) && number >= 0 && decimal.Round(number, 2) == number && number < 100000
            ? (int)(number * 100)
            : null;

    private static StackPanel Labelled(string label, FrameworkElement box)
    {
        var part = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
        part.Children.Add(FormParts.Text(label, "Label", 2));
        box.MinWidth = 180;
        part.Children.Add(box);
        return part;
    }
}
