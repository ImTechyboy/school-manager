using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Application.Common;
using SchoolManager.Application.DailyBook;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI14_CollectFee;
using SchoolManager.Desktop.Screens.UI16_Receipts;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI22_DailyBook;

/// <summary>
/// UI-23: the drawer that adds an expense, adds cash to or from the box, or cancels one of them. Each
/// ends with a line for the footer, and the page reads the day again.
/// </summary>
public sealed class BookDrawer : Grid
{
    public const string Loading = "Loading...";

    private readonly IDailyBookStore _store;
    private readonly CurrentUser _user;
    private readonly IClock _clock;
    private readonly Drawer _side = new() { Name = "BookSide" };
    private readonly MessageBar _state = new() { Name = "BookState", Margin = new Thickness(0, 0, 0, 12) };
    private readonly DatePicker _date;
    private readonly ComboBox _category = FormParts.List([]);
    private readonly TextBox _paidTo = FormParts.Box(longest: DailyBookRules.LongestName);
    private readonly MoneyBox _amount = new MoneyBox { Name = "BookAmount", MaxLength = 12 }.With("InputBox");
    private readonly ComboBox _mode;
    private readonly TextBox _reference = FormParts.Box(longest: DailyBookRules.LongestName);
    private readonly TextBox _note = FormParts.Box(longest: DailyBookRules.LongestNote);
    private readonly ComboBox _kind;
    private readonly TextBox _reason = FormParts.Box(longest: 200);
    private readonly FieldLabel _dateField;
    private readonly FieldLabel _categoryField;
    private readonly FieldLabel _paidToField;
    private readonly FieldLabel _amountField;
    private readonly FieldLabel _referenceField;
    private readonly FieldLabel _noteField;
    private readonly FieldLabel _reasonField;
    private readonly FieldLabel _modeField;
    private readonly FieldLabel _kindField;
    private readonly Button _save;
    private BookEntry? _cancelling;
    private bool _busy;
    private bool _isExpense;
    private bool _isCancel;

    public BookDrawer(IDailyBookStore store, CurrentUser user, IClock clock)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(clock);
        _store = store;
        _user = user;
        _clock = clock;
        _date = FormParts.Date(clock.Today);
        _date.Name = "ExpenseDate";
        _category.Name = "ExpenseCategory";
        _paidTo.Name = "ExpensePaidTo";
        _reference.Name = "ExpenseReference";
        _note.Name = "BookNote";
        _reason.Name = "CancelReason";
        _mode = FormParts.List([.. DailyBookRules.ExpenseModes.Select(mode => (object)new Pick<PaymentMode>(mode, CollectFeeView.NameOf(mode)))]);
        _mode.Name = "ExpensePaidBy";
        _mode.SelectedIndex = 0;
        _kind = FormParts.List([.. Enum.GetValues<MovementKind>().Select(kind => (object)new Pick<MovementKind>(kind, DailyBookRules.Name(kind)))]);
        _kind.Name = "CashKind";
        _kind.SelectedIndex = 0;
        AutomationProperties.SetName(_amount, "Amount");
        _dateField = new FieldLabel { Label = "Date", Content = _date };
        _categoryField = new FieldLabel { Label = "Category", Content = _category };
        _paidToField = new FieldLabel { Label = "Paid to", Content = _paidTo };
        _amountField = new FieldLabel { Label = "Amount", Content = _amount };
        _referenceField = new FieldLabel { Label = "Reference", IsOptional = true, Content = _reference };
        _noteField = new FieldLabel { Label = "Note", IsOptional = true, Content = _note };
        _reasonField = new FieldLabel { Label = "Reason", Content = _reason };
        _modeField = new FieldLabel { Label = "Paid by", Content = _mode };
        _kindField = new FieldLabel { Label = "What happened", Content = _kind };
        _save = FormParts.Button("Save", "MainButton", async () => await SaveAsync());
        _save.Name = "SaveBookEntry";

        void Edited(object? sender, EventArgs e)
        {
            _side.HasChanges = true;
            _state.Text = string.Empty;
            _categoryField.Error = _paidToField.Error = _amountField.Error = _reasonField.Error = string.Empty;
        }

        _paidTo.TextChanged += Edited;
        _amount.TextChanged += Edited;
        _reference.TextChanged += Edited;
        _note.TextChanged += Edited;
        _reason.TextChanged += Edited;
        _category.SelectionChanged += Edited;
        _date.SelectedDateChanged += (_, _) => _dateField.Error = string.Empty;
        _kind.SelectionChanged += Edited;
        _mode.SelectionChanged += (sender, e) =>
        {
            _referenceField.IsEnabled = Mode != PaymentMode.Cash;
            Edited(sender, e);
        };
        Children.Add(_side);
    }

    /// <summary>An entry was saved or cancelled, and the drawer is closed. The words say what was done.</summary>
    public event EventHandler<string>? Changed;

    /// <summary>The panel, so the page can keep clear of it while it is open (Issue 253).</summary>
    internal Drawer Panel => _side;

    public bool IsOpen => _side.IsOpen;

    /// <summary>Nothing is being read or saved.</summary>
    public bool IsReady => !_busy && (!IsOpen || _side.Buttons is not null || _state.Text.Length > 0);

    /// <summary>Asks "Leave without saving?". Replaced only by checks.</summary>
    public Func<Window?, bool> AskToLeave
    {
        get => _side.AskToLeave;
        set => _side.AskToLeave = value;
    }

    private PaymentMode Mode => (_mode.SelectedItem as Pick<PaymentMode>)?.Value ?? PaymentMode.Cash;

    /// <summary>Closes the drawer as the user would. False when they chose to keep editing.</summary>
    public bool RequestClose() => !_busy && _side.RequestClose();

    public async Task OpenExpenseAsync()
    {
        if (_busy || !_side.RequestClose())
        {
            return;
        }

        _isExpense = true;
        _isCancel = false;
        _state.Text = string.Empty;
        _side.Title = "Add expense";
        _side.Content = FormParts.Text(Loading);
        _side.Buttons = null;
        _side.IsOpen = true;
        var read = await new ReadExpenseCategoriesAction(_store).RunAsync(_user);

        if (!_side.IsOpen)
        {
            return;
        }

        if (!read.IsSuccess)
        {
            Problem(read.Error!.Message);
            _side.Content = DrawerParts.Holding(_state);
            return;
        }

        _category.ItemsSource = read.Value.Select(category => new Pick<long>(category.Id, category.Name)).ToList();

        _date.SelectedDate = _clock.Today.ToDateTime(TimeOnly.MinValue);
        _date.DisplayDateStart = DailyBookRules.Earliest(_clock.Today).ToDateTime(TimeOnly.MinValue);
        _date.DisplayDateEnd = _clock.Today.ToDateTime(TimeOnly.MinValue);
        _category.SelectedIndex = -1;
        _paidTo.Text = _reference.Text = _note.Text = string.Empty;
        _amount.Amount = null;
        _amount.Text = string.Empty;
        _mode.SelectedIndex = 0;
        _referenceField.IsEnabled = false;
        ClearErrors();
        var page = DrawerParts.Holding(_state);
        Move(page, _dateField);
        Move(page, _categoryField);
        Move(page, _paidToField);
        Move(page, _amountField);
        Move(page, _modeField);
        Move(page, _referenceField);
        Move(page, _noteField);
        Spread(page);
        _save.Content = "Save expense";
        _side.Content = page;
        _side.Buttons = DrawerParts.Buttons(_save);
        _side.HasChanges = false;
        Focus(_category);
    }

    public void OpenMovement()
    {
        if (_busy || !_side.RequestClose())
        {
            return;
        }

        _isExpense = false;
        _isCancel = false;
        _state.Text = string.Empty;
        _side.Title = "Cash to bank";
        _kind.SelectedIndex = 0;
        _amount.Amount = null;
        _amount.Text = string.Empty;
        _note.Text = string.Empty;
        ClearErrors();
        var page = DrawerParts.Holding(_state);
        page.Children.Add(FormParts.Text("This is cash in the box, so it changes the cash that should be there. It is dated today.", "Label", 12));
        Move(page, _kindField);
        Move(page, _amountField);
        Move(page, _noteField);
        Spread(page);
        _save.Content = "Save";
        _side.Content = page;
        _side.Buttons = DrawerParts.Buttons(_save);
        _side.HasChanges = false;
        _side.IsOpen = true;
        Focus(_kind);
    }

    /// <summary>Asks for the reason to cancel an expense or a cash movement.</summary>
    public void OpenCancel(BookEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        if (_busy || !_side.RequestClose())
        {
            return;
        }

        _cancelling = entry;
        _isCancel = true;
        _isExpense = entry.Source == BookSource.Expense;
        _state.Text = string.Empty;
        _side.Title = _isExpense ? $"Cancel expense {entry.Number}" : $"Cancel {entry.About}";
        _reason.Text = string.Empty;
        ClearErrors();
        var page = DrawerParts.Holding(_state);
        page.Children.Add(FormParts.Text(
            $"{entry.About}, {IndianFormat.Rupees(entry.Amount)}", "SectionTitle", 8));
        page.Children.Add(FormParts.Text(WhatCancellingDoes(entry), "Label", 12));
        Move(page, _reasonField);
        _save.Content = "Cancel it";
        _side.Content = page;
        _side.Buttons = DrawerParts.Buttons(_save);
        _side.HasChanges = false;
        _side.IsOpen = true;
        Focus(_reason);
    }

    // The boxes are made once, and the forms share some of them. Each leaves the form it was in.
    private static void Move(Panel page, FieldLabel field)
    {
        (field.Parent as Panel)?.Children.Remove(field);
        page.Children.Add(field);
    }

    // Only cash comes back to the box, or leaves it again.
    private static string WhatCancellingDoes(BookEntry entry) =>
        !entry.InCash ? "It stays on record. It never touched the cash box, so the cash does not change."
        : entry.IsIn ? "It stays on record. Its money is taken out of the cash box again today, and the book of the day it was made on does not change."
        : "It stays on record. Its money comes back into the cash box today, and the book of the day it was made on does not change.";

    private static void Spread(Panel page)
    {
        foreach (var field in page.Children.OfType<FieldLabel>())
        {
            field.Margin = new Thickness(0, 0, 0, 12);
        }
    }

    private static void Focus(Control next)
    {
        next.UpdateLayout();
        next.Focus();
    }

    private void ClearErrors() =>
        _dateField.Error = _categoryField.Error = _paidToField.Error = _amountField.Error = _referenceField.Error =
            _noteField.Error = _reasonField.Error = string.Empty;

    private void Problem(string text)
    {
        _state.Kind = MessageKind.Problem;
        _state.Text = text;
    }

    // The boxes are off while it saves (DEC-52).
    private void Work(bool on)
    {
        _busy = on;
        _save.IsEnabled = !on;

        if (_side.Content is UIElement form)
        {
            form.IsEnabled = !on;
        }
    }

    private async Task SaveAsync()
    {
        if (_busy)
        {
            return;
        }

        _amount.Check();
        _state.Text = string.Empty;

        // What has the keyboard gets it back, because switching it off takes it away (DEC-48).
        var was = Keyboard.FocusedElement is FrameworkElement focused && KeyboardPlace.IsOn(focused) ? focused : _save;
        Work(true);
        var (said, problem) = _isCancel ? await CancelAsync()
            : _isExpense ? await AddExpenseAsync()
            : await AddMovementAsync();
        Work(false);

        if (said is not null)
        {
            _side.HasChanges = false;
            _side.IsOpen = false;
            Changed?.Invoke(this, said);
            return;
        }

        if (!Say(problem!))
        {
            KeyboardPlace.Return(was, was);
        }
    }

    private async Task<(string? Said, string? Problem)> AddExpenseAsync()
    {
        var expense = new NewExpense(
            _date.SelectedDate is { } date ? DateOnly.FromDateTime(date) : default,
            (_category.SelectedItem as Pick<long>)?.Value ?? 0,
            _paidTo.Text,
            _amount.Amount ?? Money.Zero,
            Mode,
            _reference.Text,
            _note.Text);
        var saved = await new AddExpenseAction(_store, _clock).RunAsync(_user, expense);

        if (saved.IsSuccess)
        {
            return ($"Expense {saved.Value.Voucher} saved: {IndianFormat.Rupees(expense.Amount)}.", null);
        }

        return (null, saved.Error!.Message);
    }

    private async Task<(string? Said, string? Problem)> AddMovementAsync()
    {
        var kind = (_kind.SelectedItem as Pick<MovementKind>)?.Value ?? MovementKind.ToBank;
        var movement = new NewCashMovement(kind, _amount.Amount ?? Money.Zero, _note.Text);
        var saved = await new AddCashMovementAction(_store).RunAsync(_user, movement);

        if (saved.IsSuccess)
        {
            return ($"{DailyBookRules.Name(kind)} saved: {IndianFormat.Rupees(movement.Amount)}.", null);
        }

        return (null, saved.Error!.Message);
    }

    private async Task<(string? Said, string? Problem)> CancelAsync()
    {
        var entry = _cancelling!;
        var cancelled = entry.Source == BookSource.Expense
            ? await new CancelExpenseAction(_store).RunAsync(_user, entry.Id, _reason.Text)
            : await new CancelCashMovementAction(_store).RunAsync(_user, entry.Id, _reason.Text);

        if (cancelled.IsSuccess)
        {
            return ($"{(entry.Source == BookSource.Expense ? $"Expense {entry.Number}" : entry.About)} is cancelled.", null);
        }

        return (null, cancelled.Error!.Message);
    }

    // What belongs to one box goes under it. The rest is a problem of the whole entry.
    /// <returns>True if the keyboard is on the box that is wrong.</returns>
    private bool Say(string message)
    {
        var field = message switch
        {
            DailyBookRules.NoCategory => _categoryField,
            DailyBookRules.NoPaidTo or DailyBookRules.TooLong => _paidToField,
            DailyBookRules.NoAmount => _amountField,
            DailyBookRules.FutureDate or DailyBookRules.NoDate => _dateField,
            _ when message.StartsWith(DailyBookRules.TooOld, StringComparison.Ordinal) => _dateField,
            DailyBookRules.NoReason => _reasonField,
            _ => null,
        };

        if (field is null)
        {
            Problem(message);
            _state.BringIntoView();
            return false;
        }

        field.Error = message;
        return (field.Content as Control)?.Focus() == true;
    }
}
