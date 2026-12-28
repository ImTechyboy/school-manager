using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI37_Staff;

/// <summary>
/// The Advances tab of UI-37 (TASK-074): the advances of one staff member, what is left of each, and the form to give a new one. The
/// principal gives and cancels, and the accountant views. A cash advance goes into the daily book. A person who has left keeps the list and
/// what is still owed, but no new advance can be given.
/// </summary>
public sealed class AdvancesTab : UserControl
{
    private readonly IUnitOfWorkFactory _work;
    private readonly IClock _clock;
    private readonly CurrentUser _user;
    private readonly PagedRows<object> _rows = new([]);
    private readonly ListTable _table;
    private readonly TextBlock _owed = FormParts.Text(string.Empty, "Label", 8);
    private readonly TextBlock _detail = FormParts.Text(string.Empty, "Label", 8);
    private readonly MessageBar _done = new() { Kind = MessageKind.Success, Margin = new Thickness(0, 0, 0, 8) };
    private readonly MessageBar _problem = new() { Kind = MessageKind.Problem, Margin = new Thickness(0, 0, 0, 8) };
    private readonly Button _again = new() { Content = "Try again", Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 8) };
    private readonly DatePicker _on = FormParts.Date();
    private readonly MoneyBox _amount = new MoneyBox { MaxLength = 12 }.With("AmountBox");
    private readonly MoneyBox _monthly = new MoneyBox { MaxLength = 12 }.With("AmountBox");
    private readonly ComboBox _mode;
    private readonly TextBox _note = FormParts.Box(null, 200);
    private readonly TextBox _reason = FormParts.Box(null, 200);
    private readonly FieldLabel _onField;
    private readonly FieldLabel _amountField;
    private readonly FieldLabel _monthlyField;
    private readonly FieldLabel _reasonField;
    private readonly StackPanel _form = new();
    private readonly Button _give = new() { Content = "Give advance", Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _cancel = new() { Content = "Cancel advance" };
    private IReadOnlyList<StaffAdvance> _advances = [];
    private long _staffId;
    private bool _mayChange;
    private bool _busy;
    private bool _filling;

    public AdvancesTab(IUnitOfWorkFactory work, IClock clock, CurrentUser user)
    {
        _work = work;
        _clock = clock;
        _user = user;
        Focusable = false;
        _give.SetResourceReference(StyleProperty, "MainButton");
        _cancel.SetResourceReference(StyleProperty, "SecondButton");
        _again.SetResourceReference(StyleProperty, "SecondButton");
        _give.Name = "GiveAdvance";
        _cancel.Name = "CancelAdvance";
        _on.Name = "AdvanceOn";
        _amount.Name = "AdvanceAmount";
        _monthly.Name = "AdvanceMonthly";
        _note.Name = "AdvanceNote";
        _reason.Name = "AdvanceCancelReason";
        _mode = FormParts.List([.. AdvanceRules.Modes.Select(mode => (object)new Pick<PaymentMode>(mode, mode == PaymentMode.Upi ? "UPI" : mode.ToString()))]);
        _mode.Name = "AdvancePaidBy";
        _mode.SelectedIndex = 0;
        _table = SmallTable.Make(
            _rows, 200, ("Day", nameof(AdvanceLine.Day), 2.1), ("Amount", nameof(AdvanceLine.Amount), 1.9), ("Left", nameof(AdvanceLine.Left), 1.9));
        _table.Name = "StaffAdvances";
        _done.KeepInView();
        _problem.KeepInView();

        _onField = new FieldLabel { Label = "Given on", Content = _on, Margin = new Thickness(0, 8, 0, 8) };
        _amountField = new FieldLabel { Label = "Amount (rupees)", Content = _amount, Margin = new Thickness(0, 0, 0, 8) };
        _monthlyField = new FieldLabel { Label = "Taken back each month (rupees)", Content = _monthly, Margin = new Thickness(0, 0, 0, 8) };
        _reasonField = new FieldLabel { Label = "Reason for cancelling", Content = _reason, Margin = new Thickness(0, 0, 0, 8) };
        _form.Children.Add(FormParts.Text(
            "It is taken back from the salary, the older advance first. No interest. A cash advance goes into the daily book.", "Label", 8));
        _form.Children.Add(_onField);
        _form.Children.Add(_amountField);
        _form.Children.Add(_monthlyField);
        _form.Children.Add(new FieldLabel { Label = "Paid by", Content = _mode, Margin = new Thickness(0, 0, 0, 8) });
        _form.Children.Add(new FieldLabel { Label = "Note", IsOptional = true, Content = _note, Margin = new Thickness(0, 0, 0, 8) });
        _form.Children.Add(_reasonField);
        _form.Children.Add(FormParts.Row(_give, _cancel));

        var panel = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        panel.Children.Add(FormParts.Text("Advances", "SectionTitle", 8));
        panel.Children.Add(_done);
        panel.Children.Add(_problem);
        panel.Children.Add(_again);
        panel.Children.Add(_owed);
        panel.Children.Add(_table);
        panel.Children.Add(_detail);
        panel.Children.Add(_form);
        Content = panel;

        _table.SelectionChanged += (_, _) => _detail.Text = _table.SelectedItem is AdvanceLine line ? line.Detail : string.Empty;
        _give.Click += async (_, _) => await GiveAsync();
        _cancel.Click += async (_, _) => await CancelAsync();
        _again.Click += async (_, _) => await ShowAsync(_staffId);
        _on.SelectedDateChanged += (_, _) => Typed();
        _amount.TextChanged += (_, _) => Typed();
        _monthly.TextChanged += (_, _) => Typed();
        _note.TextChanged += (_, _) => Typed();
        _reason.TextChanged += (_, _) => Typed();
        _mode.SelectionChanged += (_, _) => Typed();
        MayView = RolePermissions.For(user.Role, ReadStaffAdvancesAction.Permission) == Grant.Yes;
    }

    /// <summary>Raised when something is typed in the form.</summary>
    public event EventHandler? Changed;

    /// <summary>False for a role that may not see salaries. The tab is then never shown.</summary>
    public bool MayView { get; }

    /// <summary>What is typed, so that the drawer can tell that something is not saved.</summary>
    public bool HasChanges => _mayChange && (_amount.Text.Length > 0 || _monthly.Text.Length > 0 || _note.Text.Length > 0 || _reason.Text.Length > 0);

    // The parts a check needs to reach.
    public Button GiveButton => _give;

    public Button CancelButton => _cancel;

    public MessageBar Done => _done;

    public MessageBar Problem => _problem;

    public ListTable Table => _table;

    public MoneyBox AmountBox => _amount;

    public MoneyBox MonthlyBox => _monthly;

    public DatePicker OnBox => _on;

    public ComboBox ModeBox => _mode;

    public TextBox ReasonBox => _reason;

    public TextBlock Owed => _owed;

    public FieldLabel AmountField => _amountField;

    public FieldLabel MonthlyField => _monthlyField;

    public bool FormShown => _form.Visibility == Visibility.Visible;

    /// <summary>Asks "Cancel this advance?" and gives true for Cancel. Replaced only by checks.</summary>
    public Func<bool>? AskToCancel { get; set; }

    public async Task ShowAsync(long staffId)
    {
        _staffId = staffId;

        // Nothing of the person before can be given or cancelled while this one is read (BUG-583).
        _mayChange = false;
        _form.Visibility = Visibility.Collapsed;
        _rows.Replace([]);
        _done.Text = _problem.Text = _detail.Text = _owed.Text = string.Empty;
        _again.Visibility = Visibility.Collapsed;
        ResetForm();
        var read = await new ReadStaffAdvancesAction(_work).RunAsync(_user, staffId);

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

        // The principal and the accountant give an advance, only the principal cancels it (DEC-136).
        _mayChange = read.Value.MayGive;
        _form.Visibility = _mayChange ? Visibility.Visible : Visibility.Collapsed;
        _give.Visibility = read.Value.HasLeft ? Visibility.Collapsed : Visibility.Visible;
        _cancel.Visibility = _reasonField.Visibility = read.Value.MayCancel ? Visibility.Visible : Visibility.Collapsed;
        Show(read.Value);
    }

    private void Show(AdvancesPage page)
    {
        _advances = page.Advances;
        _rows.Replace(_advances.Select(one => new AdvanceLine(one)));
        _owed.Text = page.Advances.Count == 0
            ? "No advance has been given to this person."
            : page.OwedPaise == 0
                ? "Nothing is owed."
                : $"Still owed: {IndianFormat.Rupees(new Money(page.OwedPaise))}"
                    + (page.HasLeft ? ". This person has left. Settle it by hand, or from the last payslip." : ".");
    }

    private void ResetForm()
    {
        _filling = true;
        _on.SelectedDate = _clock.Today.ToDateTime(TimeOnly.MinValue);
        _amount.Text = _monthly.Text = _note.Text = _reason.Text = string.Empty;
        _mode.SelectedIndex = 0;
        _onField.Error = _amountField.Error = _monthlyField.Error = _reasonField.Error = string.Empty;
        _filling = false;
    }

    private void Typed()
    {
        if (!_filling)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task GiveAsync()
    {
        if (_busy)
        {
            return;
        }

        _done.Text = _problem.Text = string.Empty;
        _onField.Error = _amountField.Error = _monthlyField.Error = string.Empty;

        if (!_amount.Check() || _amount.Amount is null)
        {
            _amountField.Error = _amount.InputError.Length > 0 ? _amount.InputError : AdvanceRules.WrongAmount;
            _amount.Focus();
            return;
        }

        if (!_monthly.Check() || _monthly.Amount is null)
        {
            _monthlyField.Error = _monthly.InputError.Length > 0 ? _monthly.InputError : AdvanceRules.NoRecovery;
            _monthly.Focus();
            return;
        }

        var staffId = _staffId;
        var day = _on.SelectedDate is { } picked ? DateOnly.FromDateTime(picked) : (DateOnly?)null;
        var mode = (_mode.SelectedItem as Pick<PaymentMode>)?.Value ?? PaymentMode.Cash;
        Control next = _amount;
        Begin();

        try
        {
            var saved = await new AddStaffAdvanceAction(_work, _clock).RunAsync(
                _user, staffId, day, _amount.Amount.Value.Paise, _monthly.Amount.Value.Paise, mode, _note.Text);

            if (staffId != _staffId)
            {
                return;
            }

            if (!saved.IsSuccess)
            {
                next = Refused(saved.Error!.Message);
                return;
            }

            ResetForm();
            _done.Text = mode == PaymentMode.Cash
                ? (day == _clock.Today ? "The advance was saved. It is in today's daily book." : "The advance was saved. It is in the daily book of its day.")
                : "The advance was saved.";
            await ReloadAsync();
            Changed?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            End(next);
        }
    }

    // The form is off while it saves, so that nothing typed then is emptied afterwards (BUG-585).
    private void Begin()
    {
        _busy = true;
        _form.IsEnabled = false;
    }

    private void End(Control next, Control? was = null)
    {
        _busy = false;
        _form.IsEnabled = true;
        KeyboardPlace.Return(was ?? _give, next);
    }

    private async Task CancelAsync()
    {
        if (_busy)
        {
            return;
        }

        _done.Text = _problem.Text = string.Empty;
        _reasonField.Error = string.Empty;

        if (_table.SelectedItem is not AdvanceLine line)
        {
            _problem.Text = "Choose the advance to cancel.";
            return;
        }

        if (string.IsNullOrWhiteSpace(_reason.Text))
        {
            _reasonField.Error = AdvanceRules.NoReason;
            _reason.Focus();
            return;
        }

        var sure = (AskToCancel ?? (() => ConfirmBox.Ask(
            Window.GetWindow(this), "Cancel this advance?",
            $"{line.Day}, {line.Amount}. It stays in the records, marked cancelled. A cash advance goes back into today's cash.",
            "Cancel advance", "Keep it")))();

        if (!sure)
        {
            return;
        }

        var staffId = _staffId;
        Control next = _table;
        Begin();

        try
        {
            var result = await new CancelStaffAdvanceAction(_work, _clock).RunAsync(_user, line.Advance.Id, _reason.Text);

            if (staffId != _staffId)
            {
                return;
            }

            if (!result.IsSuccess)
            {
                _problem.Text = result.Error!.Message;
                next = _reason;
                return;
            }

            ResetForm();
            _done.Text = "The advance was cancelled.";
            await ReloadAsync();
            Changed?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            // The reason is cleared and its keyboard goes to the list; after a refusal it stays in the box that was asked about.
            End(next, next == _table ? _reason : null);
        }
    }

    private async Task ReloadAsync()
    {
        var staffId = _staffId;
        var read = await new ReadStaffAdvancesAction(_work).RunAsync(_user, staffId);

        if (read.IsSuccess && staffId == _staffId)
        {
            Show(read.Value);
        }
    }

    // A mistake in a box stands under the box, and the keyboard goes there (UI_GUIDE section 6). Gives the box.
    private Control Refused(string message)
    {
        switch (message)
        {
            case AdvanceRules.NoDate or AdvanceRules.WrongDate or AdvanceRules.FutureDate or AdvanceRules.CountClosed or AdvanceRules.BeforeJoining:
            case { } when message.StartsWith("That date is too long ago", StringComparison.Ordinal):
                _onField.Error = message;
                return _on;
            case AdvanceRules.WrongAmount:
                _amountField.Error = message;
                return _amount;
            case AdvanceRules.NoRecovery or AdvanceRules.RecoveryTooBig:
                _monthlyField.Error = message;
                return _monthly;
            default:
                _problem.Text = message ?? string.Empty;
                return _amount;
        }
    }

    private sealed record AdvanceLine(StaffAdvance Advance)
    {
        public string Day => IndianFormat.Date(Advance.Date);

        public string Amount => IndianFormat.Rupees(new Money(Advance.AmountPaise));

        public string Left => Advance.Cancelled ? "Cancelled" : IndianFormat.Rupees(new Money(Advance.LeftPaise));

        public string Detail =>
            $"{Day}: {Amount} by {(Advance.Mode == PaymentMode.Upi ? "UPI" : Advance.Mode.ToString())}, "
            + $"{IndianFormat.Rupees(new Money(Advance.MonthlyRecoveryPaise))} taken back each month. "
            + (Advance.Cancelled ? $"Cancelled: {Advance.CancelReason}. " : $"Taken back so far: {IndianFormat.Rupees(new Money(Advance.RecoveredPaise))}. ")
            + (string.IsNullOrEmpty(Advance.Note) ? string.Empty : $"Note: {Advance.Note}");
    }
}
