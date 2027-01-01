using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using SchoolManager.Application.Common;
using SchoolManager.Application.DailyBook;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI16_Receipts;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI24_CountCash;

/// <summary>
/// UI-24: the drawer that counts the cash of a day and closes it, or reopens a counted day. The notes can be
/// counted one kind at a time, or the total typed. Each ends with a line for the page, which reads the day again.
/// </summary>
public sealed class CountCashDrawer : Grid
{
    public const string Loading = "Loading...";
    public const string NoNumber = "Enter a number, like 12.";
    public const string NoGap = "The count is right.";

    private readonly IDailyBookStore _store;
    private readonly CurrentUser _user;
    private readonly IClock _clock;
    private readonly Drawer _side = new() { Name = "CountSide" };
    private readonly MessageBar _state = new() { Name = "CountState", Margin = new Thickness(0, 0, 0, 12) };
    private readonly List<(int Rupees, TextBox Box, FieldLabel Field)> _notes;
    private readonly MoneyBox _coins = new MoneyBox { Name = "CountCoins", MaxLength = 12 }.With("InputBox");
    private readonly MoneyBox _total = new MoneyBox { Name = "CountTotal", MaxLength = 12 }.With("InputBox");
    private readonly TextBox _note = FormParts.Box(longest: DailyBookRules.LongestNote);
    private readonly TextBox _reason = FormParts.Box(longest: DailyBookRules.LongestNote);
    private readonly FieldLabel _coinsField;
    private readonly FieldLabel _totalField;
    private readonly FieldLabel _noteField;
    private readonly FieldLabel _reasonField;
    private readonly TextBlock _gap = FormParts.Text(string.Empty, "SectionTitle", 12);
    private readonly Button _save;
    private DateOnly _date;
    private Money _expected;
    private bool _busy;
    private bool _filling;
    private bool _isReopen;

    public CountCashDrawer(IDailyBookStore store, CurrentUser user, IClock clock)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(clock);
        _store = store;
        _user = user;
        _clock = clock;
        _note.Name = "CountNote";
        _reason.Name = "ReopenReason";
        _gap.Name = "CountGap";
        AutomationProperties.SetName(_coins, "Coins");
        AutomationProperties.SetName(_total, "Total counted");
        _notes = [.. CountCashRules.Notes.Select(rupees =>
        {
            var box = FormParts.Box(longest: 6);
            box.Name = string.Create(CultureInfo.InvariantCulture, $"Count{rupees}");
            var label = string.Create(CultureInfo.InvariantCulture, $"Notes of ₹{rupees}");
            AutomationProperties.SetName(box, label);
            return (rupees, box, new FieldLabel { Label = label, IsOptional = true, Content = box });
        })];
        _coinsField = new FieldLabel { Label = "Coins, in rupees", IsOptional = true, Content = _coins };
        _totalField = new FieldLabel { Label = "Total counted", Content = _total };
        _noteField = new FieldLabel { Label = "Note", IsOptional = true, Content = _note };
        _reasonField = new FieldLabel { Label = "Reason", Content = _reason };
        _save = FormParts.Button("Close the day", "MainButton", async () => await SaveAsync());
        _save.Name = "SaveCount";

        foreach (var (_, box, _) in _notes)
        {
            box.TextChanged += (_, _) => AddUp();
        }

        _coins.TextChanged += (_, _) => AddUp();
        _total.TextChanged += (_, _) => TotalTyped();
        _note.TextChanged += (_, _) =>
        {
            _side.HasChanges = true;
            _noteField.Error = _state.Text = string.Empty;
        };
        _reason.TextChanged += (_, _) =>
        {
            _side.HasChanges = true;
            _reasonField.Error = _state.Text = string.Empty;
        };
        Children.Add(_side);
    }

    /// <summary>The day was closed or reopened, and the drawer is closed. The words say what was done.</summary>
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

    /// <summary>Closes the drawer as the user would. False when they chose to keep editing.</summary>
    public bool RequestClose() => !_busy && _side.RequestClose();

    public async Task OpenCountAsync(DateOnly date)
    {
        if (!RequestClose())
        {
            return;
        }

        _date = date;
        _isReopen = false;
        _state.Text = string.Empty;
        _side.Title = $"Count cash, {IndianFormat.Date(date)}";
        _side.Content = FormParts.Text(Loading);
        _side.Buttons = null;
        _side.IsOpen = true;
        var read = await new ReadDailyBookAction(_store).RunAsync(_user, date);

        if (!_side.IsOpen || _date != date)
        {
            return;
        }

        if (!read.IsSuccess || read.Value.Count is not null)
        {
            Problem(read.IsSuccess ? CountCashRules.AlreadyClosed : read.Error!.Message);
            _side.Content = DrawerParts.Holding(_state);
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, _side.FocusClose);
            return;
        }

        _expected = read.Value.Expected;
        _filling = true;

        foreach (var (_, box, field) in _notes)
        {
            box.Text = field.Error = string.Empty;
        }

        _coins.Amount = _total.Amount = null;
        _coins.Text = _total.Text = _note.Text = string.Empty;
        _filling = false;
        ClearErrors();
        ShowGap();

        var page = DrawerParts.Holding(_state);
        page.Children.Add(DrawerParts.Pair("Expected cash", _expected, "SectionTitle"));
        page.Children.Add(FormParts.Text("Count the notes and coins, or type the total.", "Label", 12));
        var boxes = new Grid();
        boxes.ColumnDefinitions.Add(new ColumnDefinition());
        boxes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        boxes.ColumnDefinitions.Add(new ColumnDefinition());
        var fields = _notes.Select(note => note.Field).Append(_coinsField).ToList();

        for (var at = 0; at < fields.Count; at++)
        {
            if (at % 2 == 0)
            {
                boxes.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }

            Detach(fields[at]);
            fields[at].Margin = new Thickness(0, 0, 0, 12);
            Grid.SetRow(fields[at], at / 2);
            Grid.SetColumn(fields[at], at % 2 == 0 ? 0 : 2);
            boxes.Children.Add(fields[at]);
        }

        page.Children.Add(boxes);
        Add(page, _totalField);
        Detach(_gap);
        page.Children.Add(_gap);
        Add(page, _noteField);
        _save.Content = "Close the day";
        _side.Content = page;
        _side.Buttons = DrawerParts.Buttons(_save);
        _side.HasChanges = false;
        Focus(_notes[0].Box);
    }

    public void OpenReopen(DateOnly date)
    {
        if (!RequestClose())
        {
            return;
        }

        _date = date;
        _isReopen = true;
        _state.Text = string.Empty;
        _side.Title = $"Reopen {IndianFormat.Date(date)}";
        _reason.Text = string.Empty;
        ClearErrors();
        var page = DrawerParts.Holding(_state);
        page.Children.Add(FormParts.Text(
            "Cash can be added to this day again, and it has to be counted again. The history keeps the old count.", "Label", 12));
        Add(page, _reasonField);
        _save.Content = "Reopen the day";
        _side.Content = page;
        _side.Buttons = DrawerParts.Buttons(_save);
        _side.HasChanges = false;
        _side.IsOpen = true;
        Focus(_reason);
    }

    // The boxes are made once. Each leaves the form it was in.
    private static void Detach(FrameworkElement part) => (part.Parent as Panel)?.Children.Remove(part);

    private static void Add(Panel page, FieldLabel field)
    {
        Detach(field);
        field.Margin = new Thickness(0, 0, 0, 12);
        page.Children.Add(field);
    }

    private static void Focus(Control next)
    {
        next.UpdateLayout();
        next.Focus();
    }

    // Null while the box is empty. False when it cannot be read.
    private static bool Read(TextBox box, out int number)
    {
        number = 0;
        var text = box.Text.Trim();
        return text.Length == 0 || int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out number);
    }

    // The total of the notes and coins. Nothing while none is filled, or one cannot be read.
    private void AddUp()
    {
        if (_filling)
        {
            return;
        }

        _side.HasChanges = true;
        _state.Text = string.Empty;
        var total = _coins.Amount ?? Money.Zero;
        var filled = _coins.Text.Length > 0;
        var readable = _coins.Text.Length == 0 || _coins.Amount is not null;

        foreach (var (rupees, box, field) in _notes)
        {
            var read = Read(box, out var number);
            field.Error = read ? string.Empty : NoNumber;
            readable &= read;
            filled |= box.Text.Trim().Length > 0;
            total += new Money((long)number * rupees * Money.PaisePerRupee);
        }

        _filling = true;
        _total.Amount = filled && readable ? total : null;
        _total.Text = filled && readable ? IndianFormat.Rupees(total) : string.Empty;
        _filling = false;
        _totalField.Error = string.Empty;
        ShowGap();
    }

    // A typed total stands for itself, so the notes no longer do.
    private void TotalTyped()
    {
        if (_filling)
        {
            return;
        }

        _side.HasChanges = true;
        _state.Text = _totalField.Error = string.Empty;
        _filling = true;

        foreach (var (_, box, field) in _notes)
        {
            box.Text = field.Error = string.Empty;
        }

        _coins.Amount = null;
        _coins.Text = string.Empty;
        _filling = false;
        ShowGap();
    }

    private void ShowGap()
    {
        var gap = _total.Amount is { } counted ? CashBook.Gap(_expected, counted) : (Money?)null;
        _gap.Text = gap is not { } by ? string.Empty
            : by == Money.Zero ? NoGap
            : $"Gap: {CountCashRules.Gap(by)}";
        _gap.Visibility = gap is null ? Visibility.Collapsed : Visibility.Visible;
        _noteField.IsOptional = gap is null || gap == Money.Zero;
    }

    private void ClearErrors() => _totalField.Error = _noteField.Error = _reasonField.Error = string.Empty;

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

        _coins.Check();
        _total.Check();
        _state.Text = string.Empty;

        // What has the keyboard gets it back, because switching it off takes it away (DEC-48).
        var was = Keyboard.FocusedElement is FrameworkElement focused && KeyboardPlace.IsOn(focused) ? focused : _save;
        Work(true);
        var (said, problem) = _isReopen ? await ReopenAsync() : await CloseAsync();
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

    private async Task<(string? Said, string? Problem)> CloseAsync()
    {
        if (_total.Amount is not { } counted)
        {
            return (null, CountCashRules.NoCount);
        }

        var saved = await new CloseDayAction(_store, _clock).RunAsync(_user, new NewCount(_date, counted, _note.Text));

        if (!saved.IsSuccess)
        {
            return (null, saved.Error!.Message);
        }

        var gap = saved.Value.Gap == Money.Zero ? NoGap : $"{CountCashRules.Gap(saved.Value.Gap)}.";
        return ($"The day is closed. Counted {IndianFormat.Rupees(saved.Value.Counted)}. {gap}", null);
    }

    private async Task<(string? Said, string? Problem)> ReopenAsync()
    {
        var reopened = await new ReopenDayAction(_store).RunAsync(_user, _date, _reason.Text);

        return reopened.IsSuccess
            ? ($"{IndianFormat.Date(_date)} is open again. Count it once more when you are done.", null)
            : (null, reopened.Error!.Message);
    }

    // What belongs to one box goes under it. The rest is a problem of the whole entry.
    /// <returns>True if the keyboard is on the box that is wrong.</returns>
    private bool Say(string message)
    {
        var field = message switch
        {
            CountCashRules.NoCount => _totalField,
            DailyBookRules.NoReason => _reasonField,
            DailyBookRules.TooLong => _isReopen ? _reasonField : _noteField,
            _ when message.StartsWith("The count is ", StringComparison.Ordinal) => _noteField,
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
