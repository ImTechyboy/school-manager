using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI37_Staff;

/// <summary>
/// The Salary tab of UI-37 (TASK-073): the salaries of one staff member, each from a day, and the form for a new one. The principal changes
/// salaries and the accountant views them. A change applies from its day, and the old ones stay in the list. The rules are in the actions.
/// </summary>
public sealed class SalaryTab : UserControl
{
    private readonly IUnitOfWorkFactory _work;
    private readonly IClock _clock;
    private readonly CurrentUser _user;
    private readonly PagedRows<object> _rows = new([]);
    private readonly ListTable _table;
    private readonly TextBlock _detail = FormParts.Text(string.Empty, "Label", 8);
    private readonly TextBlock _warning = FormParts.Text(string.Empty, "Label", 8);
    private readonly MessageBar _done = new() { Kind = MessageKind.Success, Margin = new Thickness(0, 0, 0, 8) };
    private readonly MessageBar _problem = new() { Kind = MessageKind.Problem, Margin = new Thickness(0, 0, 0, 8) };
    private readonly Button _again = new() { Content = "Try again", Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 8) };
    private readonly DatePicker _from = FormParts.Date();
    private readonly FieldLabel _fromField;
    private readonly StackPanel _form = new();
    private readonly StackPanel _lines = new();
    private readonly Button _save = new() { Content = "Save salary" };
    private readonly Button _new = new() { Content = "New salary", Margin = new Thickness(0, 0, 8, 0) };
    private readonly List<(SalaryPart Part, TextBox Box, FieldLabel Field)> _boxes = [];
    private IReadOnlyList<SalaryPart> _parts = [];
    private IReadOnlyList<StaffSalary> _salaries = [];
    private long _staffId;
    private bool _mayChange;
    private bool _mayAsked;
    private bool _choosing;
    private bool _busy;
    private bool _filling;
    private string _baseline = string.Empty;

    public SalaryTab(IUnitOfWorkFactory work, IClock clock, CurrentUser user)
    {
        _work = work;
        _clock = clock;
        _user = user;
        Focusable = false;
        _save.SetResourceReference(StyleProperty, "MainButton");
        _new.SetResourceReference(StyleProperty, "SecondButton");
        _again.SetResourceReference(StyleProperty, "SecondButton");
        _save.Name = "SaveSalary";
        _new.Name = "NewSalary";
        _from.Name = "SalaryFrom";
        _table = SmallTable.Make(
            _rows, 200, ("From", nameof(SalaryLine_.Day), 2.2), ("Earnings", nameof(SalaryLine_.Earnings), 2), ("Deductions", nameof(SalaryLine_.Deductions), 2));
        _table.Name = "StaffSalaries";
        _done.KeepInView();
        _problem.KeepInView();
        _fromField = new FieldLabel { Label = "Starts on", Content = _from, Margin = new Thickness(0, 8, 0, 8) };
        _form.Children.Add(FormParts.Text("A change in the middle of a month counts from the next month. A new person's first salary counts from their first day. Old salaries stay in the list above, and payslips already made do not change.", "Label", 8));
        _form.Children.Add(_fromField);
        _form.Children.Add(_lines);
        _form.Children.Add(FormParts.Row(_new, _save));

        var panel = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        panel.Children.Add(FormParts.Text("Salary", "SectionTitle", 8));
        panel.Children.Add(_done);
        panel.Children.Add(_problem);
        panel.Children.Add(_again);
        panel.Children.Add(_table);
        panel.Children.Add(_detail);
        panel.Children.Add(_warning);
        panel.Children.Add(_form);
        Content = panel;

        _table.SelectionChanged += (_, _) => Chosen();
        _save.Click += async (_, _) => await SaveAsync();
        _new.Click += (_, _) => NewSalary();
        _from.SelectedDateChanged += (_, _) => Typed();
        _again.Click += async (_, _) =>
        {
            await ShowAsync(_staffId, _mayAsked);

            // The form is drawn again before a box can take the keyboard (BUG-592).
            await Dispatcher.InvokeAsync(
                () => (_mayChange ? _boxes.FirstOrDefault().Box ?? (UIElement)_table : _table).Focus(),
                System.Windows.Threading.DispatcherPriority.Input);
        };
        MayView = RolePermissions.For(user.Role, ReadStaffSalariesAction.Permission) == Grant.Yes;
    }

    /// <summary>Raised when something is typed in the form.</summary>
    public event EventHandler? Changed;

    /// <summary>False for a role that may not see salaries. The tab is then never shown.</summary>
    public bool MayView { get; }

    /// <summary>What is typed, so that the drawer can tell that something is not saved.</summary>
    public bool HasChanges => _mayChange && Snapshot != _baseline;

    public string Snapshot => _mayChange ? string.Join('|', _from.SelectedDate, string.Join(',', _boxes.Select(one => one.Box.Text))) : string.Empty;

    // The parts a check needs to reach.
    public Button SaveButton => _save;

    public Button NewButton => _new;

    public MessageBar Done => _done;

    public MessageBar Problem => _problem;

    public ListTable Table => _table;

    public DatePicker FromBox => _from;

    public TextBlock Warning => _warning;

    public IReadOnlyList<TextBox> Boxes => [.. _boxes.Select(one => one.Box)];

    /// <summary>Asks "Leave without saving?" and gives true for Leave. Replaced only by checks.</summary>
    public Func<Window?, bool> AskToLeave { get; set; } = ConfirmBox.LeaveWithoutSaving;

    /// <summary>Asks before a salary that starts on the same day is replaced. Gives true for Replace. Replaced only by checks.</summary>
    public Func<Window?, bool> AskToReplace { get; set; } = window => ConfirmBox.Ask(
        window, "Replace this salary?", "A salary already starts on this day. Saving replaces its amounts. The old amounts stay in the history.", "Replace", "Keep it");

    /// <summary>Shows the salaries of this staff member. A staff member who left has no form, because nothing new can be saved for them.</summary>
    public async Task ShowAsync(long staffId, bool mayChange)
    {
        _staffId = staffId;
        _mayAsked = mayChange;

        // Nothing of the person before can be saved while this one is read (BUG-596).
        _mayChange = false;
        _form.Visibility = Visibility.Collapsed;
        _rows.Replace([]);
        _done.Text = _problem.Text = _detail.Text = _warning.Text = string.Empty;
        _again.Visibility = Visibility.Collapsed;
        var read = await new ReadStaffSalariesAction(_work).RunAsync(_user, staffId);

        if (staffId != _staffId)
        {
            return;
        }

        if (!read.IsSuccess)
        {
            _problem.Text = read.Error!.Message;
            _again.Visibility = Visibility.Visible;
            _form.Visibility = Visibility.Collapsed;
            _mayChange = false;
            return;
        }

        _parts = read.Value.Parts;
        _salaries = read.Value.Salaries;
        _mayChange = mayChange && read.Value.MayChange;
        _form.Visibility = _mayChange ? Visibility.Visible : Visibility.Collapsed;
        _choosing = true;
        _rows.Replace(_salaries.Select(one => new SalaryLine_(one, _parts)));
        _choosing = false;
        _detail.Text = _salaries.Count == 0 ? "No salary has been set for this person yet." : string.Empty;
        NewSalary(ask: false);
    }

    private SalaryLine_? _shownLine;

    private void Chosen()
    {
        if (_choosing || _table.SelectedItem is not SalaryLine_ line)
        {
            return;
        }

        // Typed amounts are not thrown away without a question (BUG-594). If they stay, so does the old choice.
        if (_mayChange && !MayDrop())
        {
            _choosing = true;
            _table.SelectedItem = _shownLine;
            _choosing = false;
            return;
        }

        _shownLine = line;
        _detail.Text = line.Detail;

        if (_mayChange)
        {
            Fill(line.Salary.From, line.Salary.Lines);
        }
    }

    private bool MayDrop() => !HasChanges || AskToLeave(Window.GetWindow(this));

    // The latest salary is the starting point of a new one. A first salary starts with every box at 0 (DEC-30).
    private void NewSalary(bool ask = true)
    {
        if (ask && _mayChange && !MayDrop())
        {
            return;
        }

        _shownLine = null;
        _done.Text = _warning.Text = string.Empty;
        Fill(_clock.Today, _salaries.FirstOrDefault()?.Lines ?? []);
    }

    private void Fill(DateOnly from, IReadOnlyList<SalaryLine> lines)
    {
        _filling = true;
        _fromField.Error = string.Empty;
        _from.SelectedDate = from.ToDateTime(TimeOnly.MinValue);
        _lines.Children.Clear();
        _boxes.Clear();

        foreach (var part in _parts.Where(one => one.Active))
        {
            var line = lines.FirstOrDefault(one => one.PartId == part.Id);
            var box = part.PercentOfBasic
                ? FormParts.Box(line?.PercentBp is { } bp ? SalaryRules.ShowPercent(bp) : "0", 6)
                : new MoneyBox { Amount = new Money(line?.AmountPaise ?? 0), MaxLength = 12 }.With("AmountBox");
            box.Name = "Salary_" + part.Id;
            box.TextChanged += (_, _) => Typed();
            var label = $"{part.Name} ({(part.Kind == SalaryKind.Earning ? "earning" : "deduction")}, {(part.PercentOfBasic ? "% of Basic" : "rupees")})";
            var field = new FieldLabel { Label = label, Content = box, Margin = new Thickness(0, 0, 0, 8) };
            _boxes.Add((part, box, field));
            _lines.Children.Add(field);
        }

        _filling = false;
        _baseline = Snapshot;

        // Nothing is typed now, so the drawer must not say that something is not saved (BUG-594).
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Typed()
    {
        if (!_filling)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task SaveAsync()
    {
        if (_busy)
        {
            return;
        }

        _done.Text = _problem.Text = _warning.Text = string.Empty;
        _fromField.Error = string.Empty;
        var lines = new List<SalaryLine>();

        foreach (var (part, box, field) in _boxes)
        {
            field.Error = string.Empty;

            if (part.PercentOfBasic)
            {
                if (!SalaryRules.TryReadPercent(box.Text, out var bp))
                {
                    field.Error = SalaryRules.WrongPercent;
                    box.Focus();
                    return;
                }

                lines.Add(new SalaryLine(part.Id, null, bp));
                continue;
            }

            var money = (MoneyBox)box;

            if (!money.Check() || money.Amount is null)
            {
                field.Error = money.InputError.Length > 0 ? money.InputError : SalaryRules.WrongAmount;
                box.Focus();
                return;
            }

            lines.Add(new SalaryLine(part.Id, money.Amount.Value.Paise, null));
        }

        var day = _from.SelectedDate is { } picked ? DateOnly.FromDateTime(picked) : (DateOnly?)null;

        // A salary that starts on this day is replaced, so that is asked first.
        if (day is { } chosen && _salaries.Any(one => one.From == chosen) && !AskToReplace(Window.GetWindow(this)))
        {
            return;
        }

        // What is typed while it saves is not saved, so the drawer keeps saying so.
        var asSaved = Snapshot;

        // The person of this save: if another one is opened while it works, nothing of it is shown in their drawer (BUG-693).
        var who = _staffId;
        _busy = true;
        _save.IsEnabled = false;

        try
        {
            var saved = await new SaveStaffSalaryAction(_work, _clock).RunAsync(_user, who, day, lines);

            if (who != _staffId)
            {
                return;
            }

            if (!saved.IsSuccess)
            {
                var message = saved.Error!.Message;

                if (message is SalaryRules.NoDate or SalaryRules.WrongDate)
                {
                    _fromField.Error = message;
                    _from.Focus();
                }
                else
                {
                    _problem.Text = message;
                }

                return;
            }

            _detail.Text = string.Empty;
            _warning.Text = string.Join(' ', saved.Value.Warnings);
            var again = await new ReadStaffSalariesAction(_work).RunAsync(_user, who);

            if (who != _staffId)
            {
                return;
            }

            if (again.IsSuccess)
            {
                _salaries = again.Value.Salaries;
                _rows.Replace(_salaries.Select(one => new SalaryLine_(one, _parts)));
            }

            _baseline = asSaved;
            Changed?.Invoke(this, EventArgs.Empty);

            // The words come last: when they show, the list is read again and the drawer no longer says that something is not saved.
            // Before, a check (and a quick reader) could see the words while the list and the "not saved" were still the old ones.
            _done.Text = "The salary was saved.";
        }
        finally
        {
            _busy = false;
            _save.IsEnabled = true;

            // A mistake in the day keeps the keyboard in the day box (BUG-606).
            if (who != _staffId)
            {
                // Another person was opened meanwhile: the keyboard is theirs.
            }
            else if (_fromField.Error.Length > 0)
            {
                _from.Focus();
            }
            else
            {
                _save.Focus();
            }
        }
    }

    // The salary as the table shows it. The name has an underscore so that it does not mix with the SalaryLine of the Application.
    private sealed record SalaryLine_(StaffSalary Salary, IReadOnlyList<SalaryPart> Parts)
    {
        private (long Earnings, long Deductions) Totals => SalaryRules.Totals(Parts, Salary.Lines);

        public string Day => IndianFormat.Date(Salary.From);

        public string Earnings => IndianFormat.Rupees(new Money(Totals.Earnings));

        public string Deductions => IndianFormat.Rupees(new Money(Totals.Deductions));

        public string Detail
        {
            get
            {
                var basic = Parts.FirstOrDefault(part => part.IsBasic) is { } main
                    ? Salary.Lines.FirstOrDefault(line => line.PartId == main.Id)?.AmountPaise ?? 0
                    : 0;
                var words = Salary.Lines.Select(line => (Part: Parts.FirstOrDefault(part => part.Id == line.PartId), Line: line))
                    .Where(one => one.Part is not null)
                    .Select(one => $"{one.Part!.Name} {(one.Line.PercentBp is { } bp ? SalaryRules.ShowPercent(bp) + "% = " : string.Empty)}"
                        + IndianFormat.Rupees(new Money(SalaryRules.Paise(one.Line, basic))));

                return $"From {Day}: {string.Join(", ", words)}.";
            }
        }
    }
}
