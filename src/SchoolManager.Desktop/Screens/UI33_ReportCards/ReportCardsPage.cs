using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.Exams;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Screens.UI33_ReportCards;

/// <summary>
/// UI-33: choose the class, the exam and the students, read what each card will say, type the remark beside it, and print. A card says
/// DRAFT until the results of the class are finalised. The rules are in the actions: this page only shows what they say.
/// </summary>
public sealed class ReportCardsPage : UserControl, IUnsavedWork, IPageFooter
{
    public const string NoClasses = "No exam is set up for any class yet.";
    public const string Locked = "The results of this class are finalised, so the remarks cannot be changed.";
    public const string DraftNote = "These cards say DRAFT because the results of this class are not finalised.";

    private readonly IReportCardStore _cards;
    private readonly IResultsStore _results;
    private readonly IMarksStore _marks;
    private readonly ReadReportCardsAction _read;
    private readonly PrintReportCardsAction? _print;
    private readonly CurrentUser _user;
    private readonly bool _mayEdit;
    private readonly ComboBox _class = new() { Name = "CardClass", MinWidth = 200, Margin = new Thickness(0, 0, 12, 8) };
    private readonly ComboBox _exam = new() { Name = "CardExam", MinWidth = 160, Margin = new Thickness(0, 0, 12, 8) };
    private readonly TextBlock _style = new() { Name = "CardStyle", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 8) };
    private readonly MessageBar _message = new MessageBar { Kind = MessageKind.Problem, Margin = new Thickness(0, 0, 0, 8) }.KeepInView();
    private readonly Button _retry = new() { Content = "Try again", Name = "RetryCards", Visibility = Visibility.Collapsed };
    private readonly Button _printButton = new() { Name = "PrintCards", IsEnabled = false };
    private readonly CheckBox _all = new() { Name = "CardAll", Content = "All students", Margin = new Thickness(0, 0, 0, 6), IsChecked = true };
    private readonly StackPanel _students = new() { Name = "CardStudents" };
    private readonly StackPanel _preview = new() { Name = "CardPreview" };
    private readonly TextBox _remark = FormParts.Box(longest: 300);
    private readonly Button _saveRemark = new() { Content = "Save remark", Name = "SaveRemark", IsEnabled = false };
    private readonly TextBlock _count = new() { Name = "RemarkCount", Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _remarkPanel = new() { Name = "RemarkPanel", Margin = new Thickness(0, 8, 0, 0) };
    private readonly List<Row> _rows = [];
    private IReadOnlyList<ReportCardData> _shownCards = [];
    private RemarkSheet? _remarks;
    private object? _shownClass;
    private object? _shownExam;
    private long _shownEnrolment;
    private string? _shownName;
    private string _savedRemark = string.Empty;
    private int _load;
    private bool _filling;
    private bool _busy;
    private string _status = string.Empty;

    public ReportCardsPage(
        IReportCardStore cards, IResultsStore results, SchoolManager.Application.Reports.IAttendanceReads attendance, IMarksStore marks,
        PrintReportCardsAction? print, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(cards);
        ArgumentNullException.ThrowIfNull(results);
        ArgumentNullException.ThrowIfNull(attendance);
        ArgumentNullException.ThrowIfNull(marks);
        ArgumentNullException.ThrowIfNull(user);
        (_cards, _results, _marks, _print, _user) = (cards, results, marks, print, user);
        _read = new ReadReportCardsAction(cards, results, attendance);
        _mayEdit = RolePermissions.Check(user, RemarkAction.Permission).IsSuccess;
        Focusable = false;

        foreach (var drop in new[] { _class, _exam })
        {
            drop.SetResourceReference(StyleProperty, "DropDown");
        }

        _class.DisplayMemberPath = nameof(CardClass.Name);
        _exam.DisplayMemberPath = nameof(CardExam.Name);
        _printButton.SetResourceReference(StyleProperty, "MainButton");
        _retry.SetResourceReference(StyleProperty, "SecondButton");
        _saveRemark.SetResourceReference(StyleProperty, "SecondButton");
        _retry.Margin = new Thickness(0, 0, 8, 8);
        AutomationProperties.SetName(_class, "Class");
        AutomationProperties.SetName(_exam, "Exam");
        AutomationProperties.SetName(_all, "All students");
        AutomationProperties.SetName(_remark, "Remark");
        _remark.Name = "CardRemark";
        (_remark.AcceptsReturn, _remark.TextWrapping, _remark.MinHeight, _remark.MinWidth) = (false, TextWrapping.Wrap, 64, 320);

        _remarkPanel.Children.Add(FormParts.Text("Remark", "Label", 2));
        _remarkPanel.Children.Add(_remark);
        _remarkPanel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0), Children = { _saveRemark, _count } });

        var choice = new StackPanel { Orientation = Orientation.Horizontal };
        choice.Children.Add(_class);
        choice.Children.Add(_exam);
        choice.Children.Add(_style);

        var left = new StackPanel { Margin = new Thickness(0, 0, 16, 0), MinWidth = 220 };
        left.Children.Add(_all);
        left.Children.Add(_students);

        var right = new StackPanel { MinWidth = 380 };
        right.Children.Add(_preview);
        right.Children.Add(_remarkPanel);

        var body = new StackPanel { Orientation = Orientation.Horizontal };
        body.Children.Add(left);
        body.Children.Add(right);

        var page = new StackPanel();
        page.Children.Add(FormParts.Text("Report cards", "SectionTitle", 8));
        page.Children.Add(choice);
        page.Children.Add(_message);
        page.Children.Add(_retry);
        page.Children.Add(body);
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Content = page };

        _class.SelectionChanged += async (_, _) => await ClassChosenAsync();
        _exam.SelectionChanged += async (_, _) => await ExamChosenAsync();
        _retry.Click += async (_, _) => await LoadAsync();
        _all.Click += (_, _) => AllClicked();
        _printButton.Click += async (_, _) => await PrintAsync();
        _saveRemark.Click += async (_, _) => await SaveRemarkAsync();
        _remark.TextChanged += (_, _) => RemarkTyped();
        Loaded += async (_, _) => await LoadAsync();
        _remarkPanel.Visibility = Visibility.Collapsed;
    }

    public event EventHandler? MainButtonChanged;

    public Button? MainButton => _printButton;

    public string Status => _status;

    public string Problem => _message.Text;

    public bool IsReady { get; private set; }

    public bool HasUnsavedWork => _remarks is not null && _remark.IsEnabled && _remark.Text.Trim() != _savedRemark;

    /// <summary>Asks before an unsaved remark is dropped. False if the user stays. Set by the checks.</summary>
    public Func<bool>? AskToLeave { get; set; }

    /// <summary>The words of a card as the preview shows it, one line each.</summary>
    public static IEnumerable<string> PreviewLines(ReportCardData card)
    {
        ArgumentNullException.ThrowIfNull(card);

        if (card.Draft)
        {
            yield return "DRAFT";
        }

        yield return $"{card.Name}, {card.Section}" + (card.RollNo is { } roll ? $", roll no. {roll}" : string.Empty);
        yield return $"{card.ExamName}, {card.Year}";

        foreach (var subject in card.Subjects)
        {
            var cells = string.Join("  |  ", subject.Exams.Select(cell => Shown(card.Style, cell)));
            var total = card.Style switch
            {
                ResultStyle.Marks => subject.Percent,
                ResultStyle.Grades => subject.Grade,
                _ => subject.Percent is null ? null : $"{subject.Percent} {subject.Grade}",
            };

            yield return $"{subject.Name}: {cells}  =  {total ?? "-"}";
        }

        yield return "Overall: " + (card.Style switch
        {
            ResultStyle.Marks => card.OverallPercent,
            ResultStyle.Grades => card.OverallGrade,
            _ => card.OverallPercent is null ? null : $"{card.OverallPercent} Grade {card.OverallGrade}",
        } ?? "-") + $", result: {card.Result}" + (card.Decision is null ? string.Empty : $", {card.Decision}");

        if (card.Activities.Count > 0)
        {
            yield return "Activities: " + string.Join(", ", card.Activities.Select(one => $"{one.Subject} {one.Grade}"));
        }

        yield return $"Attendance: {card.Attendance}";
    }

    public async Task LoadAsync()
    {
        IsReady = false;
        _retry.Visibility = Visibility.Collapsed;
        var read = await new ReadReportCardClassesAction(_cards).RunAsync(_user);

        if (!read.IsSuccess)
        {
            Fail(read.Error!.Message, retry: true);
            return;
        }

        if (read.Value.Count == 0)
        {
            Fail(NoClasses, retry: false);
            return;
        }

        Say(string.Empty);
        _filling = true;
        var keep = read.Value.FirstOrDefault(one => (_class.SelectedItem as CardClass)?.SectionId == one.SectionId) ?? read.Value[0];
        _class.ItemsSource = read.Value;
        _class.SelectedItem = keep;
        _shownClass = keep;
        FillExams(keep);
        _filling = false;
        await ShowAsync();
    }

    private void FillExams(CardClass chosen)
    {
        var keep = (_exam.SelectedItem as CardExam)?.ExamId;
        _exam.ItemsSource = chosen.Exams;

        // The last exam is the one that the final remark belongs to.
        _exam.SelectedItem = chosen.Exams.FirstOrDefault(one => one.ExamId == keep) ?? chosen.Exams[^1];
        _shownExam = _exam.SelectedItem;
        _style.Text = "Shows " + chosen.Style switch
        {
            ResultStyle.Marks => "marks",
            ResultStyle.Grades => "grades",
            _ => "marks and grades",
        };
    }

    private async Task ClassChosenAsync()
    {
        if (_filling || _class.SelectedItem is not CardClass chosen || ReferenceEquals(chosen, _shownClass))
        {
            return;
        }

        if (!MayLeave())
        {
            _filling = true;
            _class.SelectedItem = _shownClass;
            _filling = false;
            return;
        }

        _shownClass = chosen;
        _filling = true;
        FillExams(chosen);
        _filling = false;
        await ShowAsync();
    }

    private async Task ExamChosenAsync()
    {
        if (_filling || _exam.SelectedItem is not CardExam chosen || ReferenceEquals(chosen, _shownExam))
        {
            return;
        }

        if (!MayLeave())
        {
            _filling = true;
            _exam.SelectedItem = _shownExam;
            _filling = false;
            return;
        }

        _shownExam = chosen;
        await ShowAsync();
    }

    private bool MayLeave() => !HasUnsavedWork || (AskToLeave ?? (() => ConfirmBox.LeaveWithoutSaving(Window.GetWindow(this))))();

    private async Task ShowAsync()
    {
        if (_class.SelectedItem is not CardClass section || _exam.SelectedItem is not CardExam exam)
        {
            return;
        }

        var load = ++_load;
        IsReady = false;
        _retry.Visibility = Visibility.Collapsed;
        Busy(true);
        var read = await _read.RunAsync(_user, section.SectionId, exam.ExamId);
        var remarks = read.IsSuccess ? await new ReadRemarksAction(_marks).RunAsync(_user, exam.ExamId, section.SectionId) : null;

        if (load != _load)
        {
            return;
        }

        Busy(false);

        if (!read.IsSuccess)
        {
            _students.Children.Clear();
            _preview.Children.Clear();
            _rows.Clear();
            _shownCards = [];
            _remarkPanel.Visibility = Visibility.Collapsed;
            Fail(read.Error!.Message, retry: true);
            return;
        }

        var ticked = _rows.Where(row => row.Pick.IsChecked == true).Select(row => row.Card.Name).ToHashSet();
        var first = _rows.Count == 0;
        _shownCards = read.Value;
        _remarks = remarks is { IsSuccess: true } ? remarks.Value : null;
        Say(string.Empty);
        _students.Children.Clear();
        _rows.Clear();

        foreach (var card in read.Value)
        {
            var row = new Row(card, new CheckBox { IsChecked = first || ticked.Contains(card.Name), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center },
                FormParts.Button(card.RollNo is { } roll ? $"{roll}  {card.Name}" : card.Name, "QuietButton", () => Choose(card)));
            row.Pick.Name = $"Card{card.AdmissionNo}";
            row.Open.Name = $"Open{card.AdmissionNo}";
            AutomationProperties.SetName(row.Pick, $"Print the card of {card.Name}");
            row.Pick.Click += (_, _) => Picked();
            _rows.Add(row);
            _students.Children.Add(FormParts.Row(row.Pick, row.Open));
        }

        var wanted = _rows.FirstOrDefault(row => row.Card.Name == _shownName)?.Card ?? read.Value[0];
        ShowCard(wanted);
        _status = read.Value[0].Draft ? DraftNote : string.Empty;
        Picked();
        IsReady = true;
        Changed();
    }

    private void Choose(ReportCardData card)
    {
        if (MayLeave())
        {
            ShowCard(card);
        }
    }

    private void ShowCard(ReportCardData card)
    {
        _shownName = card.Name;
        _preview.Children.Clear();

        foreach (var line in PreviewLines(card))
        {
            _preview.Children.Add(FormParts.Text(line, line == "DRAFT" ? "SectionTitle" : "Body", 3));
        }

        var row = _remarks?.Rows.FirstOrDefault(one => one.Name == card.Name);
        _shownEnrolment = row?.EnrolmentId ?? 0;
        _remarkPanel.Visibility = _remarks is null || row is null ? Visibility.Collapsed : Visibility.Visible;
        _filling = true;
        _savedRemark = row?.Remark ?? string.Empty;
        _remark.Text = _savedRemark;
        _filling = false;
        var open = _remarks is { Locked: false } && _mayEdit;
        _remark.IsEnabled = open;
        _saveRemark.IsEnabled = false;
        _count.Text = _remarks is { Locked: true } ? Locked : $"{_remark.Text.Length} of 300";
    }

    private void RemarkTyped()
    {
        if (_filling)
        {
            return;
        }

        _count.Text = $"{_remark.Text.Length} of 300";
        _saveRemark.IsEnabled = !_busy && _remark.IsEnabled && _remark.Text.Trim() != _savedRemark;
    }

    private async Task SaveRemarkAsync()
    {
        if (_class.SelectedItem is not CardClass section || _exam.SelectedItem is not CardExam exam || _remarks?.Rows.FirstOrDefault(one => one.EnrolmentId == _shownEnrolment) is not { } row)
        {
            return;
        }

        Busy(true);
        var saved = await new RemarkAction(_marks).RunAsync(_user, exam.ExamId, section.SectionId, row.EnrolmentId, row.Version, _remark.Text);
        Busy(false);

        if (!saved.IsSuccess)
        {
            Say(saved.Error!.Message);
            return;
        }

        _savedRemark = _remark.Text.Trim();
        await ShowAsync();
        Say($"Remark saved for {row.Name}.", MessageKind.Success);
    }

    private void AllClicked()
    {
        foreach (var row in _rows)
        {
            row.Pick.IsChecked = _all.IsChecked == true;
        }

        Picked();
    }

    private void Picked()
    {
        var count = _rows.Count(row => row.Pick.IsChecked == true);
        _filling = true;
        _all.IsChecked = count == _rows.Count && count > 0 ? true : count == 0 ? false : null;
        _filling = false;
        _printButton.Content = count == 1 ? "Print 1 card" : $"Print {count} cards";
        _printButton.IsEnabled = !_busy && count > 0 && _print is not null;
        Changed();
    }

    private async Task PrintAsync()
    {
        if (_print is null)
        {
            return;
        }

        var chosen = _rows.Where(row => row.Pick.IsChecked == true).Select(row => row.Card).ToList();
        Busy(true);
        var printed = await _print.RunAsync(_user, chosen);
        Busy(false);

        if (!printed.IsSuccess)
        {
            Say(printed.Error!.Message);
            return;
        }

        Say(printed.Value.Message, printed.Value.Printed ? MessageKind.Success : MessageKind.Problem);
    }

    private void Busy(bool on)
    {
        _busy = on;
        _class.IsEnabled = !on;
        _exam.IsEnabled = !on;
        _saveRemark.IsEnabled = !on && _remark.IsEnabled && _remark.Text.Trim() != _savedRemark;
        _printButton.IsEnabled = !on && _rows.Any(row => row.Pick.IsChecked == true) && _print is not null;
    }

    private void Fail(string text, bool retry)
    {
        IsReady = true;
        Say(text);
        _retry.Visibility = retry ? Visibility.Visible : Visibility.Collapsed;
        _printButton.IsEnabled = false;
        Changed();
    }

    private void Say(string text, MessageKind kind = MessageKind.Problem)
    {
        _message.Kind = kind;
        _message.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        _message.Text = text;

        if (text.Length > 0)
        {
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

    private static string Shown(ResultStyle style, CardCell cell) =>
        cell.Grade is null || cell.Marks is "Absent" or "Medical" or "-"
            ? cell.Marks
            : style switch
            {
                ResultStyle.Marks => cell.Marks,
                ResultStyle.Grades => cell.Grade,
                _ => $"{cell.Marks} {cell.Grade}",
            };

    private sealed record Row(ReportCardData Card, CheckBox Pick, Button Open);
}
