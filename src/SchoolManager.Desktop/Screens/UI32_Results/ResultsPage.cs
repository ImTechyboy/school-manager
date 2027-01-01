using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.Exams;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Exams;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI32_Results;

/// <summary>
/// UI-32: the results of a class, what is not ready, the principal's decisions and the button that finalises. A decision is saved
/// only by its Save button (DEC-114), and a choice that would drop an unsaved one asks first. An admin can look but not change.
/// The rules are in the actions: this page only shows what they say.
/// </summary>
public sealed class ResultsPage : UserControl, IUnsavedWork, IPageFooter, IFitsNarrow
{
    public const string NoClasses = "No exam is set up for any class yet.";
    public const string NotDecided = "Suggestion";

    private static readonly string[] Choices = [NotDecided, "Promote", "Repeat"];

    private readonly IResultsStore _store;
    private readonly CurrentUser _user;
    private readonly bool _principal;
    private readonly ComboBox _class = new() { Name = "ResultsClass", MinWidth = 220, Margin = new Thickness(0, 0, 0, 8), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly MessageBar _message = new MessageBar { Kind = MessageKind.Problem, Margin = new Thickness(0, 0, 0, 8) }.KeepInView();
    private readonly Button _retry = new() { Content = "Try again", Name = "RetryResults", Visibility = Visibility.Collapsed };
    private readonly Button _finalise = new() { Name = "FinaliseResults", IsEnabled = false };
    private readonly StackPanel _rows = new() { Name = "ResultRows" };
    private readonly StackPanel _notReady = new() { Name = "NotReady", Margin = new Thickness(0, 8, 0, 0) };
    private readonly StackPanel _unlock = new() { Name = "UnlockPanel", Visibility = Visibility.Collapsed, Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBox _unlockReason = FormParts.Box(longest: 200);
    private readonly Button _unlockButton = new() { Content = "Unlock results", Name = "UnlockResults" };
    private readonly List<Line> _lines = [];
    private readonly List<(Grid Grid, List<(UIElement El, int Col)> Parts)> _shapes = [];
    private readonly ScrollViewer _scroll;
    private Grid? _header;
    private bool _narrow;
    private ResultsSheet? _sheet;
    private object? _shown;
    private long _sectionId;
    private int _load;
    private bool _filling;
    private bool _busy;
    private string _status = string.Empty;

    public ResultsPage(IResultsStore store, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(user);
        (_store, _user) = (store, user);
        _principal = RolePermissions.Check(user, new Permission(Area.FinalResults, Verb.Approve)).IsSuccess;
        Focusable = false;
        _class.SetResourceReference(StyleProperty, "DropDown");
        _class.DisplayMemberPath = nameof(ResultClass.Name);
        _finalise.SetResourceReference(StyleProperty, "MainButton");
        _retry.SetResourceReference(StyleProperty, "SecondButton");
        _unlockButton.SetResourceReference(StyleProperty, "SecondButton");
        _retry.Margin = new Thickness(0, 0, 8, 8);
        AutomationProperties.SetName(_class, "Class");
        (_unlockReason.Name, _unlockReason.MinWidth) = ("UnlockReason", 280);
        AutomationProperties.SetName(_unlockReason, "Reason to unlock");

        _unlock.Children.Add(FormParts.Text("These results are finalised. Marks cannot be changed until they are unlocked.", "Body", 6));
        _unlockReason.Margin = new Thickness(0, 0, 8, 8);
        _unlockButton.Margin = new Thickness(0, 0, 0, 8);
        var unlockRow = new WrapPanel();
        unlockRow.Children.Add(_unlockReason);
        unlockRow.Children.Add(_unlockButton);
        _unlock.Children.Add(unlockRow);

        var page = new StackPanel();
        page.Children.Add(FormParts.Text("Results and moving up", "SectionTitle", 8));
        page.Children.Add(_class);
        page.Children.Add(_message);
        page.Children.Add(_retry);
        page.Children.Add(_rows);
        page.Children.Add(_notReady);
        page.Children.Add(_unlock);

        // Room for the whole table: one line for each student. Less room: the name and the result on the first line, the rest under it (Issue 253).
        _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = page };
        Content = _scroll;
        _scroll.ScrollChanged += (_, _) =>
        {
            var narrow = _scroll.ViewportWidth < Widths.Sum() + 8;

            if (narrow != _narrow)
            {
                _narrow = narrow;
                Reshape();
            }
        };

        _class.SelectionChanged += async (_, _) => await ChosenAsync();
        _retry.Click += async (_, _) => await LoadAsync();
        _finalise.Click += async (_, _) => await FinaliseAsync();
        _unlockButton.Click += async (_, _) => await UnlockAsync();
        Loaded += async (_, _) => await LoadAsync();
    }

    public event EventHandler? MainButtonChanged;

    /// <summary>The rows wrap under the name when the room is short, so the page fits half a screen (Issue 253, DEC-155).</summary>
    public bool FitsNarrow => true;

    public Button? MainButton => _principal ? _finalise : null;

    public string Status => _status;

    public string Problem => _message.Text;

    public bool IsReady { get; private set; }

    public bool HasUnsavedWork => _lines.Any(line => line.Dirty);

    /// <summary>Asks before an unsaved decision is dropped. False if the user stays. Set by the checks.</summary>
    public Func<bool>? AskToLeave { get; set; }

    /// <summary>Asks before the results are finalised. Set by the checks.</summary>
    public Func<string, bool>? Confirmer { get; set; }

    public async Task LoadAsync()
    {
        IsReady = false;
        _retry.Visibility = Visibility.Collapsed;
        var read = await new ReadResultClassesAction(_store).RunAsync(_user);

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
        var keep = read.Value.FirstOrDefault(one => one.SectionId == _sectionId) ?? read.Value[0];
        _class.ItemsSource = read.Value;
        _class.SelectedItem = keep;
        _shown = keep;
        _filling = false;
        await ShowAsync(keep.SectionId);
    }

    private async Task ChosenAsync()
    {
        if (_filling || _class.SelectedItem is not ResultClass chosen || ReferenceEquals(chosen, _shown))
        {
            return;
        }

        if (HasUnsavedWork && !(AskToLeave ?? (() => ConfirmBox.LeaveWithoutSaving(Window.GetWindow(this))))())
        {
            _filling = true;
            _class.SelectedItem = _shown;
            _filling = false;
            return;
        }

        _shown = chosen;
        await ShowAsync(chosen.SectionId);
    }

    private async Task ShowAsync(long sectionId, string? keepStatus = null, IReadOnlyList<Line>? keep = null)
    {
        var load = ++_load;
        _sectionId = sectionId;
        IsReady = false;
        _retry.Visibility = Visibility.Collapsed;
        Busy(true);
        var read = await new ReadResultsAction(_store).RunAsync(_user, sectionId);

        if (load != _load)
        {
            return;
        }

        Busy(false);

        if (!read.IsSuccess)
        {
            _rows.Children.Clear();
            _lines.Clear();
            Fail(read.Error!.Message, retry: true);
            return;
        }

        _sheet = read.Value;
        Say(_sheet.SharesProblem ?? string.Empty, MessageKind.Problem);
        _status = keepStatus ?? string.Empty;
        Draw(_sheet);

        // Decisions changed on other lines and not saved yet stay as they were typed (BUG-393).
        foreach (var kept in keep ?? [])
        {
            if (_lines.FirstOrDefault(one => one.Source.EnrolmentId == kept.Source.EnrolmentId) is { } now && now.Decision.IsEnabled)
            {
                now.Decision.SelectedItem = kept.Decision.SelectedItem;
                now.Reason.Text = kept.Reason.Text;
                Touched(now);
            }
        }

        UpdateFinalise();
        IsReady = true;
        Changed();
    }

    private void Draw(ResultsSheet sheet)
    {
        _rows.Children.Clear();
        _lines.Clear();
        _shapes.Clear();
        _notReady.Children.Clear();
        var edit = _principal && !sheet.Finalised;
        _header = Header(edit);
        _rows.Children.Add(_header);
        Keep(_header);

        foreach (var line in sheet.Lines)
        {
            var own = new Line(line);
            _lines.Add(own);
            var row = Row(own, edit);
            _rows.Children.Add(row);
            Keep(row);
        }

        if (sheet.NotReady.Count > 0 && !sheet.Finalised)
        {
            _notReady.Children.Add(FormParts.Text("Not ready to finalise:", "Label", 4));

            foreach (var item in sheet.NotReady)
            {
                _notReady.Children.Add(FormParts.Text(FinaliseResultsAction.Sentence(item), "Body", 2));
            }
        }

        _unlock.Visibility = _principal && sheet.Finalised ? Visibility.Visible : Visibility.Collapsed;
        _unlockReason.Text = string.Empty;
        _finalise.Content = $"Finalise {ClassName()}";
        UpdateFinalise();
        Changed();
    }

    private static readonly string[] Labels = ["Roll", "Name", "Overall", "Grade", "Result", "Suggestion", "Decision", "Reason", string.Empty, "Unpaid fees"];

    private void Keep(Grid grid)
    {
        _shapes.Add((grid, [.. grid.Children.Cast<UIElement>().Select(one => (one, Grid.GetColumn(one)))]));
        Shape(grid, _shapes[^1].Parts);
        grid.Margin = _narrow ? new Thickness(0, 2, 0, 10) : new Thickness(0, 2, 0, 2);
    }

    private void Reshape()
    {
        foreach (var (grid, parts) in _shapes)
        {
            Shape(grid, parts);
            grid.Margin = _narrow && grid != _header ? new Thickness(0, 2, 0, 10) : new Thickness(0, 2, 0, 2);
        }
    }

    // One line for each student when the room allows; else the roll, name, overall, grade and result, with the rest in a wrapping line under them.
    private void Shape(Grid grid, List<(UIElement El, int Col)> parts)
    {
        foreach (var (element, _) in parts)
        {
            if ((element as FrameworkElement)?.Parent is Panel owner)
            {
                owner.Children.Remove(element);
            }
        }

        grid.Children.Clear();
        grid.ColumnDefinitions.Clear();
        grid.RowDefinitions.Clear();

        if (grid == _header)
        {
            grid.Visibility = _narrow ? Visibility.Collapsed : Visibility.Visible;
        }

        if (!_narrow)
        {
            foreach (var width in Widths)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) });
            }

            foreach (var (element, column) in parts)
            {
                Sized(element, wide: true);
                Grid.SetRow(element, 0);
                Grid.SetColumn(element, column);
                grid.Children.Add(element);
            }

            return;
        }

        foreach (var width in new[] { 44d, 0, 80, 56, 90 })
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(width) });
        }

        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var rest = new WrapPanel();
        Grid.SetRow(rest, 1);
        Grid.SetColumnSpan(rest, 5);

        foreach (var (element, column) in parts)
        {
            Sized(element, wide: false);

            if (column <= 4)
            {
                Grid.SetRow(element, 0);
                Grid.SetColumn(element, column);
                grid.Children.Add(element);
                continue;
            }

            var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 16, 4) };

            if (Labels[column].Length > 0)
            {
                var label = FormParts.Text(Labels[column], "Label");
                label.VerticalAlignment = VerticalAlignment.Center;
                label.Margin = new Thickness(0, 0, 6, 0);
                item.Children.Add(label);
            }

            item.Children.Add(element);
            rest.Children.Add(item);
        }

        grid.Children.Add(rest);
    }

    // In a column the box fills it; in a wrapping line it has a width of its own.
    private static void Sized(UIElement element, bool wide)
    {
        switch (element)
        {
            case ComboBox choice:
                choice.Width = wide ? double.NaN : 120;
                break;
            case TextBox box:
                box.Width = wide ? double.NaN : 200;
                break;
        }
    }

    private static readonly double[] Widths = [44, 190, 80, 56, 84, 120, 120, 170, 90, 100];

    private static Grid Columns()
    {
        var grid = new Grid { Margin = new Thickness(0, 2, 0, 2) };

        foreach (var width in Widths)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) });
        }

        return grid;
    }

    private static Grid Header(bool edit)
    {
        var grid = Columns();
        var names = new[] { "Roll", "Name", "Overall", "Grade", "Result", "Suggestion", "Decision", edit ? "Reason" : string.Empty, string.Empty, "Unpaid fees" };

        for (var column = 0; column < names.Length; column++)
        {
            var text = FormParts.Text(names[column], "TableHeading");
            Grid.SetColumn(text, column);
            grid.Children.Add(text);
        }

        return grid;
    }

    private Grid Row(Line own, bool edit)
    {
        var line = own.Source;
        var grid = Columns();
        grid.Name = $"Result{line.EnrolmentId}";
        var output = line.Result;
        var cells = new[]
        {
            line.RollNo?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
            line.Name,
            output.PercentX100 is { } percent ? $"{WorkOutResultsAction.Percent(percent)}%" : "-",
            output.Grade ?? "-",
            output.Missing.Count > 0 ? "Not ready" : output.Outcome switch { ResultOutcome.Pass => "Pass", ResultOutcome.Fail => "Fail", _ => "No result" },
            output.Missing.Count > 0 ? "-" : output.Suggestion switch { ResultSuggestion.Promote => "Promote", ResultSuggestion.Repeat => "Repeat", _ => "Principal decides" },
        };

        for (var column = 0; column < cells.Length; column++)
        {
            var text = FormParts.Text(cells[column], column == 1 ? "Label" : "Body");
            text.Margin = new Thickness(0, 4, 8, 4);
            Grid.SetColumn(text, column);
            grid.Children.Add(text);
        }

        if (edit)
        {
            own.Decision.ItemsSource = Choices;
            own.Decision.SelectedItem = Word(line.Decision) ?? NotDecided;
            own.Decision.Name = $"Decision{line.EnrolmentId}";
            own.Reason.Text = line.DecisionReason ?? string.Empty;
            own.Reason.Name = $"Reason{line.EnrolmentId}";
            own.Save.Name = $"SaveDecision{line.EnrolmentId}";
            own.Save.IsEnabled = false;
            AutomationProperties.SetName(own.Decision, $"Decision for {line.Name}");
            AutomationProperties.SetName(own.Reason, $"Reason for {line.Name}");
            own.Decision.SelectionChanged += (_, _) => Touched(own);
            own.Reason.TextChanged += (_, _) => Touched(own);
            own.Save.Click += async (_, _) => await DecideAsync(own);
            Place(grid, own.Decision, 6);
            Place(grid, own.Reason, 7);
            Place(grid, own.Save, 8);
        }
        else
        {
            var text = FormParts.Text(Word(line.Decision) ?? "-", "Body");
            text.Margin = new Thickness(0, 4, 8, 4);
            Place(grid, text, 6);
        }

        var unpaid = FormParts.Text(line.UnpaidPaise > 0 ? new Money(line.UnpaidPaise).ToString() : "None", "Body");
        unpaid.Margin = new Thickness(0, 4, 0, 4);
        Place(grid, unpaid, 9);
        return grid;
    }

    private static void Place(Grid grid, UIElement part, int column)
    {
        Grid.SetColumn(part, column);
        grid.Children.Add(part);
    }

    private static string? Word(string? decision) => decision switch { "PROMOTE" => "Promote", "REPEAT" => "Repeat", _ => null };

    private static string? Code(object? chosen) => (chosen as string) switch { "Promote" => "PROMOTE", "Repeat" => "REPEAT", _ => null };

    private void Touched(Line own)
    {
        if (_filling)
        {
            return;
        }

        own.Dirty = Code(own.Decision.SelectedItem) != own.Source.Decision || (own.Reason.Text.Trim() != (own.Source.DecisionReason ?? string.Empty) && Code(own.Decision.SelectedItem) is not null);
        own.Save.IsEnabled = own.Dirty && !_busy;
        UpdateFinalise();
        Changed();
    }

    private async Task DecideAsync(Line own)
    {
        var load = _load;
        Busy(true);
        var done = await new DecideResultAction(_store).RunAsync(
            _user, _sectionId, own.Source.EnrolmentId, Code(own.Decision.SelectedItem), own.Reason.Text);

        if (load != _load)
        {
            return;
        }

        if (!done.IsSuccess)
        {
            // What was typed stays, and the keyboard goes back to the line.
            Busy(false);
            Say($"{own.Source.Name}: {done.Error!.Message}");
            own.Decision.Focus();
            return;
        }

        Say(string.Empty);
        await ShowAsync(_sectionId, $"Saved {DateTime.Now:h:mm tt}", [.. _lines.Where(one => one.Dirty && !ReferenceEquals(one, own))]);

        // The keyboard stays with that student (DEC-48, BUG-816).
        _lines.FirstOrDefault(one => one.Source.EnrolmentId == own.Source.EnrolmentId)?.Decision.Focus();
    }

    /// <summary>What the question before finalising says. It warns once, when students have no remark: remarks lock with the results.</summary>
    public string FinaliseQuestion
    {
        get
        {
            var question = $"Finalise {ClassName()}? Marks cannot be changed until you unlock them.";

            return _sheet is { NoRemark: > 0 and var none }
                ? $"{question} {none} {(none == 1 ? "student has" : "students have")} no remark for the report card, and remarks lock with the results. "
                    + "Choose Keep open to add them first, or Finalise to go on without."
                : question;
        }
    }

    private async Task FinaliseAsync()
    {
        if (_sheet is null || _busy)
        {
            return;
        }

        if (HasUnsavedWork)
        {
            Say("Save or take back the changed decisions before finalising.");
            return;
        }

        var question = FinaliseQuestion;
        var sure = Confirmer?.Invoke(question)
            ?? ConfirmBox.Ask(Window.GetWindow(this), "Finalise results", question, "Finalise", "Keep open");

        if (!sure)
        {
            return;
        }

        Busy(true);
        var done = await new FinaliseResultsAction(_store).RunAsync(_user, _sectionId);

        if (!done.IsSuccess)
        {
            Busy(false);
            Say(done.Error!.Message);
            return;
        }

        Say(string.Empty);
        await ShowAsync(_sectionId, "Finalised");
    }

    private async Task UnlockAsync()
    {
        if (_busy)
        {
            return;
        }

        Busy(true);
        var done = await new UnlockResultsAction(_store).RunAsync(_user, _sectionId, _unlockReason.Text);

        if (!done.IsSuccess)
        {
            Busy(false);
            Say(done.Error!.Message);
            _unlockReason.Focus();
            return;
        }

        Say(string.Empty);
        await ShowAsync(_sectionId, "Unlocked");
    }

    private string ClassName() => (_class.SelectedItem as ResultClass)?.Name ?? string.Empty;

    private void Busy(bool on)
    {
        _busy = on;
        _class.IsEnabled = !on;
        _unlockButton.IsEnabled = !on;
        UpdateFinalise();

        foreach (var line in _lines)
        {
            line.Save.IsEnabled = !on && line.Dirty;
        }
    }

    // The class cannot be finalised while a decision on the page is not saved (BUG-393).
    private void UpdateFinalise() =>
        _finalise.IsEnabled = _principal && !_busy && !HasUnsavedWork && _sheet is { Finalised: false, NotReady.Count: 0, SharesProblem: null };

    private void Fail(string text, bool retry)
    {
        IsReady = true;
        Say(text);
        _retry.Visibility = retry ? Visibility.Visible : Visibility.Collapsed;
        _finalise.IsEnabled = false;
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

    private sealed class Line(StudentResult source)
    {
        public StudentResult Source { get; } = source;

        public ComboBox Decision { get; } = FormParts.List([]);

        public TextBox Reason { get; } = FormParts.Box(longest: 200);

        public Button Save { get; } = new Button { Content = "Save" }.With("SecondButton");

        public bool Dirty { get; set; }
    }
}
