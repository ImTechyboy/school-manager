using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Students;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI10_Students;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI11_Profile;

/// <summary>Change section, or class. A new class has its own optional subjects and fees.</summary>
public sealed class SectionForm : StudentForm
{
    private readonly StudentParts _parts;
    private readonly CurrentUser _user;
    private readonly StudentProfile _student;
    private readonly IReadOnlyList<SectionChoice> _sections;
    private readonly ComboBox _class;
    private readonly ComboBox _section = FormParts.List([]);
    private readonly StackPanel _subjects = new();
    private readonly TextBlock _note = FormParts.Text(string.Empty, "Label");
    private readonly FieldLabel _sectionField;

    public SectionForm(StudentParts parts, CurrentUser user, StudentProfile student, IReadOnlyList<SectionChoice> sections)
        : base("Change section", "Save")
    {
        ArgumentNullException.ThrowIfNull(student);
        _parts = parts;
        _user = user;
        _student = student;
        // The student's own class is offered even if the school has hidden it since.
        _sections = sections.Where(section => section.InUse || IsOwn(section)).ToList();
        var groups = _sections.Select(section => section.GroupName).Distinct().ToList();
        _class = FormParts.List(groups, _sections.FirstOrDefault(section => section.Id == student.Place?.SectionId)?.GroupName);
        _class.Name = "NewClass";
        _section.Name = "NewSection";

        Fields.Children.Add(FormParts.Text($"Now in {student.Place?.ClassName}.", below: 12));
        Add("Class", _class);
        _sectionField = Add("Section", _section, () => _section.SelectedItem is null ? ChangeSectionAction.NoSection : null);
        Fields.Children.Add(_subjects);
        Fields.Children.Add(_note);
        ShowClass();
        _class.SelectionChanged += (_, _) => ShowClass();
        Opened();
    }

    public override string DoneText => "The class or section was changed.";

    private bool IsOtherClass => _sections.FirstOrDefault(section => section.GroupName == _class.SelectedItem as string) is { } one && !IsOwn(one);

    private IEnumerable<CheckBox> Ticks => _subjects.Children.OfType<CheckBox>();

    public override Task<Result> SaveAsync() => new ChangeSectionAction(_parts.Moves).RunAsync(
        _user,
        new SectionChange(
            _student.Id, _student.RowVersion, (_section.SelectedItem as Pick<long>)?.Value,
            Ticks.Where(tick => tick.IsChecked == true).Select(tick => (long)tick.Tag).ToList()));

    protected override string Snapshot() =>
        $"{_class.SelectedItem}|{_section.SelectedItem}|{string.Join(',', Ticks.Select(tick => tick.IsChecked))}";

    protected override FieldLabel? FieldFor(string message) =>
        message is ChangeSectionAction.NoSection or ChangeSectionAction.SameSection ? _sectionField : null;

    private bool IsOwn(SectionChoice section) =>
        section.ClassId == _student.Place?.ClassId && section.StreamId == _student.Place.StreamId;

    private void ShowClass()
    {
        var group = _sections.Where(section => section.GroupName == _class.SelectedItem as string).ToList();
        _section.ItemsSource = group
            .Where(section => section.Id != _student.Place?.SectionId)
            .Select(section => new Pick<long>(section.Id, section.Name))
            .ToList();
        _section.SelectedIndex = _section.Items.Count == 1 ? 0 : -1;
        _section.IsEnabled = _section.Items.Count > 0;
        _subjects.Children.Clear();

        if (IsOtherClass && group is [{ OptionalSubjects: { Count: > 0 } subjects }, ..])
        {
            _subjects.Children.Add(FormParts.Text("Optional subjects", "Label", 4));

            foreach (var subject in subjects)
            {
                var tick = FormParts.Tick(subject.Name);
                tick.Tag = subject.Id;
                _subjects.Children.Add(tick);
            }
        }

        _note.Text = _section.Items.Count == 0 ? "This class has no other section."
            : IsOtherClass ? "The roll number is emptied. Fees not billed yet change to those of the new class, and fees already billed stay as they are."
            : "The roll number is emptied. The fees stay the same.";
    }
}

/// <summary>Mark as left: the day, the reason, and what happens to the unpaid fees (RULE-24).</summary>
public sealed class LeaveForm : StudentForm
{
    private readonly StudentParts _parts;
    private readonly CurrentUser _user;
    private readonly StudentProfile _student;
    private readonly DatePicker _day;
    private readonly TextBox _reason = FormParts.Box(longest: 200);
    private readonly StackPanel _unpaid = new();
    private readonly FieldLabel _dayField;
    private readonly FieldLabel _reasonField;

    public LeaveForm(StudentParts parts, CurrentUser user, StudentProfile student)
        : base("Mark as left", "Mark as left")
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(student);
        _parts = parts;
        _user = user;
        _student = student;
        _day = FormParts.Date(parts.Clock.Today);
        _day.Name = "LeavingDate";
        _reason.Name = "LeavingReason";

        // What is still owed comes first, so that it is seen before the student is gone.
        Fields.Children.Add(_unpaid);
        _dayField = Add("Leaving date", _day, WrongDay);
        _reasonField = Add("Reason", _reason, () => Missing(_reason.Text, MarkLeftAction.NoReason));
        Fields.Children.Add(FormParts.Text("The student's records are kept.", "Label"));
        ShowUnpaid();
        _day.SelectedDateChanged += (_, _) => ShowUnpaid();
        Opened();
    }

    public override string DoneText => "The student was marked as left.";

    public override Task<Result> SaveAsync() => new MarkLeftAction(_parts.Moves, _parts.Clock).RunAsync(
        _user, new Leaving(_student.Id, _student.RowVersion, DayOf(_day), _reason.Text));

    protected override string Snapshot() => $"{_day.SelectedDate}|{_reason.Text}";

    protected override FieldLabel? FieldFor(string message) => message switch
    {
        MarkLeftAction.NoDate or MarkLeftAction.Future or MarkLeftAction.TooEarly => _dayField,
        MarkLeftAction.NoReason => _reasonField,
        _ => null,
    };

    private string? WrongDay() => DayOf(_day) is not { } day ? MarkLeftAction.NoDate
        : day > _parts.Clock.Today ? MarkLeftAction.Future
        : day < _student.Place?.JoinedOn ? MarkLeftAction.TooEarly
        : null;

    private void ShowUnpaid()
    {
        _unpaid.Children.Clear();

        // The role may not see amounts, so only the rule is told.
        if (_student.Money is not { } money)
        {
            _unpaid.Children.Add(FormParts.Text(
                "Unpaid fees due after the leaving date are cancelled. Fees for the months or terms before it stay owed.", below: 12));
            return;
        }

        var day = DayOf(_day) ?? _parts.Clock.Today;
        var unpaid = money.Fees.Where(fee => fee.Unpaid > Money.Zero).ToList();
        var stay = unpaid.Where(fee => !fee.IsCancelledByLeaving(day)).ToList();
        _unpaid.Children.Add(FormParts.Text("Unpaid fees", "SectionTitle", 4));

        if (unpaid.Count == 0)
        {
            _unpaid.Children.Add(FormParts.Text("Nothing is unpaid.", below: 12));
            return;
        }

        Lines("Stay owed", stay);
        Lines("Will be cancelled", unpaid.Except(stay).ToList());
    }

    private void Lines(string heading, List<StudentFeeLine> fees)
    {
        if (fees.Count == 0)
        {
            return;
        }

        _unpaid.Children.Add(Line(heading, fees.Aggregate(Money.Zero, (sum, fee) => sum + fee.Unpaid), isHeading: true));

        foreach (var fee in fees)
        {
            _unpaid.Children.Add(Line($"{fee.FeeType}, {fee.Period}", fee.Unpaid, isHeading: false));
        }

        _unpaid.Children.Add(new Border { Height = 10 });
    }

    private static DockPanel Line(string text, Money amount, bool isHeading)
    {
        var number = FormParts.Text(IndianFormat.Rupees(amount), "Number");
        DockPanel.SetDock(number, Dock.Right);
        var words = FormParts.Text(text);
        words.TextWrapping = TextWrapping.NoWrap;
        words.TextTrimming = TextTrimming.CharacterEllipsis;
        words.FontWeight = number.FontWeight = isHeading ? FontWeights.SemiBold : FontWeights.Normal;
        var line = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
        line.Children.Add(number);
        line.Children.Add(words);
        return line;
    }
}

/// <summary>A student who left is in school again.</summary>
public sealed class BackForm : StudentForm
{
    private readonly StudentParts _parts;
    private readonly CurrentUser _user;
    private readonly StudentProfile _student;
    private readonly DatePicker _day;
    private readonly FieldLabel _dayField;

    public BackForm(StudentParts parts, CurrentUser user, StudentProfile student)
        : base("Take back", "Take back")
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(student);
        _parts = parts;
        _user = user;
        _student = student;
        _day = FormParts.Date(parts.Clock.Today);
        _day.Name = "BackDate";

        if (student.LeftOn is { } left)
        {
            Fields.Children.Add(FormParts.Text($"Left on {IndianFormat.Date(left)}: {student.LeftReason}", below: 12));
        }

        _dayField = Add("Back in school on", _day, () => DayOf(_day) is not { } day ? TakeBackAction.NoDate
            : day > _parts.Clock.Today ? TakeBackAction.Future
            : day <= _student.LeftOn ? TakeBackAction.TooEarly
            : null);
        Fields.Children.Add(FormParts.Text(
            $"The student goes back to {student.Place?.ClassName}. The fees are owed again from the month or term of this day. "
            + "If the student never left, enter the day after the leaving date. Then every cancelled fee comes back as it was.",
            "Label"));
        Opened();
    }

    public override string DoneText => "The student was taken back.";

    public override Task<Result> SaveAsync() => new TakeBackAction(_parts.Moves, _parts.Clock).RunAsync(
        _user, new Returning(_student.Id, _student.RowVersion, DayOf(_day)));

    protected override string Snapshot() => $"{_day.SelectedDate}";

    protected override FieldLabel? FieldFor(string message) =>
        message is TakeBackAction.NoDate or TakeBackAction.Future or TakeBackAction.TooEarly ? _dayField : null;
}

/// <summary>A fee this student does not pay this year. For the principal only (DEC-61).</summary>
public sealed class OptOutForm : StudentForm
{
    private const string NoFee = "Choose the fee.";

    private readonly StudentParts _parts;
    private readonly CurrentUser _user;
    private readonly StudentProfile _student;
    private readonly ComboBox _fee;
    private readonly TextBox _reason = FormParts.Box(longest: 200);
    private readonly FieldLabel _reasonField;

    public OptOutForm(StudentParts parts, CurrentUser user, StudentProfile student)
        : base("Opt out of a fee", "Opt out")
    {
        ArgumentNullException.ThrowIfNull(student);
        _parts = parts;
        _user = user;
        _student = student;
        _fee = FormParts.List(student.Money!.CanOptOut.Select(fee => new Pick<long>(fee.Id, fee.Name)));
        _fee.Name = "FeeType";
        _reason.Name = "OptOutReason";
        Add("Fee", _fee, () => _fee.SelectedItem is null ? NoFee : null);
        _reasonField = Add("Reason", _reason, () => Missing(_reason.Text, OptOutAction.NoReason));
        Fields.Children.Add(FormParts.Text(
            "The student stops paying this fee for this year. Fees not billed yet are cancelled, and fees already billed stay owed.",
            "Label"));
        Opened();
    }

    public override string DoneText => $"The student no longer pays {_fee.SelectedItem}.";

    public override Task<Result> SaveAsync() => new OptOutAction(_parts.Charges).RunAsync(
        _user, _student.Id, ((Pick<long>)_fee.SelectedItem).Value, _reason.Text);

    protected override string Snapshot() => $"{_fee.SelectedItem}|{_reason.Text}";

    protected override FieldLabel? FieldFor(string message) => message == OptOutAction.NoReason ? _reasonField : null;
}
