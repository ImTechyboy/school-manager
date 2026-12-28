using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Amounts;
using static SchoolManager.Desktop.Common.FormParts;

namespace SchoolManager.Desktop.Screens.UI45_NewYear;

/// <summary>What UI-45 needs from the app. The questions to the user can be answered by checks.</summary>
public sealed record NewYearParts(INewYearStore Store, IBackups Backups)
{
    /// <summary>The folder for the backup that is made before the last step. Null if the user gives none.</summary>
    public Func<Task<string?>> BackupFolder { get; init; } = () => Task.FromResult<string?>(null);

    /// <summary>Runs the last step while no other backup is running.</summary>
    public Func<Func<Task<Result<NewYearStarted>>>, Task<Result<NewYearStarted>>> Alone { get; init; } = work => work();

    /// <summary>Asks whether to start the year. Gets the new year's name.</summary>
    public Func<System.Windows.Window?, string, bool> AskToStart { get; init; } = (owner, label) => ConfirmBox.Ask(
        owner, $"Start the school year {label}?",
        "A backup is made first. Then every student moves up or stays, the new fees are made, and the school works in the new year. This cannot be undone.",
        "Start the new year", "Not yet");
}

/// <summary>
/// UI-45, "New school year" on Settings: the steps to move the school to a new year. Each step is saved in the new year as soon as it is
/// done, so the page can be left and continued later. The new year becomes the current one only at the last step, which is one piece
/// of work for the whole school (RULE-35). The rules are in the actions: this page shows what they say.
/// </summary>
public sealed class NewYearSection : UserControl, IPageFooter
{
    public const string NotReady = "Finish the steps above first.";

    private readonly NewYearParts _parts;
    private readonly CurrentUser _user;
    private readonly MessageBar _done = new MessageBar { Kind = MessageKind.Success, Margin = new Thickness(0, 0, 0, 8) }.KeepInView();
    private readonly MessageBar _refused = new MessageBar { Kind = MessageKind.Problem, Margin = new Thickness(0, 0, 0, 8) }.KeepInView();
    private readonly TextBlock _now = Text(string.Empty, "Body", 8);
    private readonly TextBox _label = Box(longest: 20);
    private readonly DatePicker _from = Date();
    private readonly DatePicker _to = Date();
    private readonly Button _saveDates = new() { Content = "Save the dates", Name = "SaveYearDates" };
    private readonly TextBlock _datesState = Text(string.Empty, "Label", 4);
    private readonly TextBlock _classesState = Text(string.Empty, "Body", 8);
    private readonly TextBlock _sections = Text(string.Empty, "Label", 8);
    private readonly Button _copyClasses = new() { Content = "Copy classes and sections", Name = "CopyYearClasses" };
    private readonly ComboBox _classBox = new ComboBox { Name = "YearClass", MinWidth = 200, Margin = new Thickness(0, 0, 12, 0) }.With("DropDown");
    private readonly TextBox _sectionName = Box(longest: 20);
    private readonly Button _addSection = new() { Content = "Add section", Name = "AddYearSection" };
    private readonly TextBlock _feesState = Text(string.Empty, "Body", 8);
    private readonly Button _copyFees = new() { Content = "Copy fee amounts", Name = "CopyYearFees" };
    private readonly StackPanel _moves = new() { Name = "YearMoves" };
    private readonly StackPanel _problems = new() { Name = "YearProblems" };
    private readonly Button _start = new() { Content = "Start the new school year", Name = "StartYear", IsEnabled = false };
    private NewYearState? _state;
    private bool _busy;
    private int _load;
    private string _status = string.Empty;

    public NewYearSection(NewYearParts parts, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(user);
        _parts = parts;
        _user = user;
        _label.Name = "YearLabel";
        _from.Name = "YearFrom";
        _to.Name = "YearTo";
        _sectionName.Name = "YearSectionName";
        _saveDates.SetResourceReference(StyleProperty, "MainButton");
        _copyClasses.SetResourceReference(StyleProperty, "SecondButton");
        _addSection.SetResourceReference(StyleProperty, "SecondButton");
        _copyFees.SetResourceReference(StyleProperty, "SecondButton");
        _start.SetResourceReference(StyleProperty, "MainButton");
        _saveDates.HorizontalAlignment = HorizontalAlignment.Left;
        _copyClasses.HorizontalAlignment = HorizontalAlignment.Left;
        _copyFees.HorizontalAlignment = HorizontalAlignment.Left;
        _saveDates.Click += async (_, _) => await DoAsync(_saveDates, SaveDatesAsync);
        _copyClasses.Click += async (_, _) => await DoAsync(_copyClasses, CopyClassesAsync);
        _addSection.Click += async (_, _) => await DoAsync(_addSection, AddSectionAsync);
        _copyFees.Click += async (_, _) => await DoAsync(_copyFees, CopyFeesAsync);
        _start.Click += async (_, _) => await DoAsync(_start, StartAsync);

        var page = new StackPanel { Name = "NewYearPage" };
        page.Children.Add(_done);
        page.Children.Add(_refused);
        page.Children.Add(_now);

        var dates = new StackPanel();
        dates.Children.Add(Text("A school year starts on the first day of a month.", "Label", 8));
        dates.Children.Add(Row(Field("Name of the year", _label, 140), Field("First day", _from, 180), Field("Last day", _to, 180)));
        dates.Children.Add(_datesState);
        dates.Children.Add(_saveDates);
        page.Children.Add(Step("1. Dates of the new year", dates));

        var classes = new StackPanel();
        classes.Children.Add(_classesState);
        classes.Children.Add(_copyClasses);
        classes.Children.Add(_sections);
        classes.Children.Add(Text("A class that grew needs a section of its own. Add it here.", "Label", 4));
        classes.Children.Add(Row(Field("Class", _classBox, 200), Field("Section", _sectionName, 100), new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Children = { _addSection } }));
        page.Children.Add(Step("2. Classes and sections", classes));

        var fees = new StackPanel();
        fees.Children.Add(_feesState);
        fees.Children.Add(_copyFees);
        page.Children.Add(Step("3. Fee amounts", fees));

        var moving = new StackPanel();
        moving.Children.Add(Text("Who moves up, who stays and who passes out. The principal decides on the Results page.", "Label", 8));
        moving.Children.Add(_moves);
        page.Children.Add(Step("4. Moving up", moving));

        var check = new StackPanel();
        check.Children.Add(_problems);
        page.Children.Add(Step("5. Check", check));

        page.Children.Add(Step(
            "6. Start",
            Text("A backup is made first. Then the whole school moves in one go: if anything goes wrong, nothing is changed. The old year's receipts, report cards and unpaid fees stay as they are.", "Body")));

        Content = page;
        Loaded += async (_, _) => await LoadAsync();
    }

    public Button? MainButton => _start;

    public string Status => _status;

    public event EventHandler? MainButtonChanged;

    /// <summary>True once the steps are on the screen.</summary>
    public bool IsReady => _state is not null;

    public string Problem => _refused.Text;

    public string Message => _done.Text;

    private static Border Step(string heading, UIElement content)
    {
        var card = Card(heading, content);
        card.Margin = new Thickness(0, 0, 0, 12);
        return card;
    }

    private static FrameworkElement Field(string label, FrameworkElement box, double width = 0)
    {
        if (width > 0)
        {
            box.Width = width;
        }

        var field = new FieldLabel { Label = label, Content = box, Margin = new Thickness(0, 0, 12, 8) };
        return field;
    }

    private async Task LoadAsync()
    {
        var mine = ++_load;
        var read = await Task.Run(() => new ReadNewYearAction(_parts.Store).RunAsync(_user));

        // A newer load, or one that came after the page was left, wins.
        if (mine != _load)
        {
            return;
        }

        if (!read.IsSuccess)
        {
            _refused.Text = read.Error!.Message;
            return;
        }

        Show(read.Value);
    }

    private void Show(NewYearState state)
    {
        _state = state;
        _now.Text = $"The school works in {state.Current.Label} now ({IndianFormat.Date(state.Current.From)} to {IndianFormat.Date(state.Current.To)}).";

        if (!_busy && state.Next is { } next)
        {
            _label.Text = next.Label;
            _from.SelectedDate = next.From.ToDateTime(TimeOnly.MinValue);
            _to.SelectedDate = next.To.ToDateTime(TimeOnly.MinValue);
        }
        else if (!_busy && _label.Text.Length == 0)
        {
            var from = state.Current.To.AddDays(1);
            _label.Text = Label(from.Year);
            _from.SelectedDate = from.ToDateTime(TimeOnly.MinValue);
            _to.SelectedDate = from.AddYears(1).AddDays(-1).ToDateTime(TimeOnly.MinValue);
        }

        _datesState.Text = state.Next is null ? "Not saved yet." : "✓ Saved. The dates can still be changed until the year starts.";
        _classesState.Text = state.SectionsToCopy == 0 && state.SubjectsToCopy == 0 && state.Next is not null
            ? "✓ The classes, sections, teachers and subjects of this year are in the new year."
            : $"{state.SectionsToCopy} sections and {state.SubjectsToCopy} subjects of this year are not in the new year yet.";
        _sections.Text = state.NextSections.Count == 0 ? string.Empty : "In the new year: " + string.Join(", ", state.NextSections);
        _classBox.ItemsSource = state.Classes.Select(one => one.Name).ToList();
        _feesState.Text = state.Next is not null && state.FeePlansToCopy == 0
            ? "✓ The fee amounts of this year are in the new year, with their due dates a year later."
            : $"{state.FeePlansToCopy} fee amounts of this year are not in the new year yet.";

        _moves.Children.Clear();

        foreach (var move in state.Moves)
        {
            _moves.Children.Add(Text(
                $"{move.Class}: {move.Promote} move up, {move.Repeat} stay, {move.PassedOut} pass out"
                + (move.NoDecision > 0 ? $", {move.NoDecision} with no decision" : string.Empty), below: 2));
        }

        if (state.Moves.Count == 0)
        {
            _moves.Children.Add(Text("No students to move.", "Label"));
        }

        _problems.Children.Clear();

        foreach (var problem in state.Problems)
        {
            _problems.Children.Add(Text("• " + problem, below: 4));
        }

        if (state.Problems.Count == 0)
        {
            _problems.Children.Add(Text("✓ Nothing stops the new year.", "Body"));
        }

        _status = state.Problems.Count == 0 ? "Ready to start." : NotReady;
        Enable();
    }

    private void Enable()
    {
        var ready = _state is { Problems.Count: 0, Next: not null, SectionsToCopy: 0, FeePlansToCopy: 0 };

        foreach (var button in new[] { _saveDates, _addSection })
        {
            button.IsEnabled = !_busy && _state is not null;
        }

        _copyClasses.IsEnabled = !_busy && _state is { Next: not null, SectionsToCopy: > 0 } or { Next: not null, SubjectsToCopy: > 0 };
        _copyFees.IsEnabled = !_busy && _state is { Next: not null, FeePlansToCopy: > 0 };
        _start.IsEnabled = !_busy && ready;
        MainButtonChanged?.Invoke(this, EventArgs.Empty);
    }

    // One step at a time. The keyboard goes back to the button that was pressed (DEC-48).
    private async Task DoAsync(Button button, Func<Task<Result>> work)
    {
        if (_busy)
        {
            return;
        }

        _done.Text = string.Empty;
        _refused.Text = string.Empty;
        var had = KeyboardPlace.IsOn(button);
        _busy = true;
        Enable();
        var result = await work();
        _busy = false;

        if (!result.IsSuccess)
        {
            _refused.Text = result.Error!.Message;
        }

        await LoadAsync();

        if (had)
        {
            KeyboardPlace.Return(button, button);
        }
    }

    private async Task<Result> SaveDatesAsync()
    {
        if (_from.SelectedDate is not { } from || _to.SelectedDate is not { } to)
        {
            return Result.Failure(new AppError(AppErrorKind.Input, "Choose the first and the last day of the year."));
        }

        var dates = new NewYearDates(_label.Text, DateOnly.FromDateTime(from), DateOnly.FromDateTime(to));
        var saved = await Task.Run(() => new SaveNewYearDatesAction(_parts.Store).RunAsync(_user, dates));

        if (saved.IsSuccess)
        {
            _done.Text = "Saved.";
        }

        return saved;
    }

    private async Task<Result> CopyClassesAsync()
    {
        var copied = await Task.Run(() => new CopyNewYearClassesAction(_parts.Store).RunAsync(_user));

        if (copied.IsSuccess)
        {
            _done.Text = copied.Value == 0 ? "Copied." : $"Copied {copied.Value} sections.";
        }

        return copied.IsSuccess ? Result.Success() : Result.Failure(copied.Error!);
    }

    private async Task<Result> AddSectionAsync()
    {
        var chosen = _state?.Classes.FirstOrDefault(one => one.Name == _classBox.SelectedItem as string);

        if (chosen is null)
        {
            return Result.Failure(new AppError(AppErrorKind.Input, "Choose the class for the new section."));
        }

        var name = _sectionName.Text;
        var added = await Task.Run(() => new AddNewYearSectionAction(_parts.Store).RunAsync(_user, chosen.ClassId, chosen.StreamId, name));

        if (added.IsSuccess)
        {
            _done.Text = $"Added {chosen.Name} {name.Trim()}.";
            _sectionName.Clear();
        }

        return added;
    }

    private async Task<Result> CopyFeesAsync()
    {
        var copied = await Task.Run(() => new CopyNewYearFeesAction(_parts.Store).RunAsync(_user));

        if (copied.IsSuccess)
        {
            _done.Text = copied.Value == 0 ? "Copied." : $"Copied {copied.Value} fee amounts.";
        }

        return copied.IsSuccess ? Result.Success() : Result.Failure(copied.Error!);
    }

    private async Task<Result> StartAsync()
    {
        if (_state?.Next is not { } next)
        {
            return Result.Failure(new AppError(AppErrorKind.Rule, NewYearSection.NotReady));
        }

        if (!_parts.AskToStart(System.Windows.Window.GetWindow(this), next.Label))
        {
            return Result.Success();
        }

        if (await _parts.BackupFolder() is not { } folder)
        {
            return Result.Failure(new AppError(AppErrorKind.Rule, "The year did not start. Choose a folder for the backups first."));
        }

        var started = await _parts.Alone(() => new StartNewYearAction(_parts.Store, _parts.Backups).RunAsync(_user, folder));

        if (started.IsSuccess)
        {
            var one = started.Value;
            _done.Text = $"The school year {next.Label} has started. {one.Promoted} students moved up, {one.Repeated} stay in their class, "
                + $"{one.PassedOut} passed out. {one.FeesMade} fees were made.";
        }

        return started.IsSuccess ? Result.Success() : Result.Failure(started.Error!);
    }

    private static string Label(int year) => $"{year}-{(year + 1) % 100:00}";
}
