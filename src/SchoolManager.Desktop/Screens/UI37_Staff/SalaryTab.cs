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
        _form.Children.Add(FormParts.Text("A change counts from its day. Old salaries stay in the list above, and payslips already made do not change.", "Label", 8));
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
        _again.Click += async (_, _) => await ShowAsync(_staffId, _mayChange);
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

    /// <summary>Shows the salaries of this staff member. A staff member who left has no form, because nothing new can be saved for them.</summary>
    public async Task ShowAsync(long staffId, bool mayChange)
    {
        _staffId = staffId;
        _done.Text = _problem.Text = _detail.Text = _warning.Text = string.Empty;
        _again.Visibility = Visibility.Collapsed;
        var read = await new ReadStaffSalariesAction(_work).RunAsync(_user, staffId);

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
        _rows.Replace(_salaries.Select(one => new SalaryLine_(one, _parts)));
        _detail.Text = _salaries.Count == 0 ? "No salary has been set for this person yet." : string.Empty;
        NewSalary();
    }

    private void Chosen()
    {
        if (_table.SelectedItem is not SalaryLine_ line)
        {
            return;
        }

        _detail.Text = line.Detail;

        if (_mayChange)
        {
            Fill(line.Salary.From, line.Salary.Lines);
        }
    }

    // The latest salary is the starting point of a new one. A first salary starts with every box at 0 (DEC-30).
    private void NewSalary()
    {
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

        _busy = true;
        _save.IsEnabled = false;

        try
        {
            var day = _from.SelectedDate is { } picked ? DateOnly.FromDateTime(picked) : (DateOnly?)null;
            var saved = await new SaveStaffSalaryAction(_work, _clock).RunAsync(_user, _staffId, day, lines);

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

            _done.Text = "The salary was saved.";
            _warning.Text = string.Join(' ', saved.Value.Warnings);
            var again = await new ReadStaffSalariesAction(_work).RunAsync(_user, _staffId);

            if (again.IsSuccess)
            {
                _salaries = again.Value.Salaries;
                _rows.Replace(_salaries.Select(one => new SalaryLine_(one, _parts)));
            }

            _baseline = Snapshot;
            Changed?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            _busy = false;
            _save.IsEnabled = true;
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
