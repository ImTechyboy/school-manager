using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;

namespace SchoolManager.Desktop.Screens.UI14_CollectFee;

/// <summary>
/// UI-14: takes one payment and prints its receipt. Every change is worked out again by
/// <see cref="PreviewPaymentAction"/>, away from the screen's thread, and only the newest answer counts.
/// </summary>
public sealed class CollectFeeView : UserControl, IPageFooter, IUnsavedWork, IFitsNarrow
{
    public const string NotPrinted = "Receipt saved, but it did not print.";
    public const string Printed = "The receipt was sent to the printer.";
    public const string NoDate = "Choose the date of the receipt.";
    public const string NoStudent = "Choose the student first.";
    public const string NothingToMove = "Only a month that is part paid, with two fees or more, can be split another way.";
    public const string SplitTakenBack = "The changed split was taken back.";
    public const string DateOpen = "Press Use this date or Cancel first.";

    private const double LabelWidth = 100;
    private const double RowGap = 8;

    // Issue 253: under this width the receipt stands under the form, the date under the amount, and the reference under the months. The room
    // the wide arrangement needs is the form's 620, the gap of 16 and the receipt's 316.
    private const double StackBelow = 960;

    // The fee table needs about 580 for all its columns. Under this width of the page the Status column is left out.
    private const double StatusBelow = 640;

    private readonly CollectFeeParts _parts;
    private readonly CurrentUser _user;
    private readonly StudentPicker _student;
    private readonly TextBlock _due = FormParts.Text(string.Empty, "SectionTitle");
    private readonly MoneyBox _amount = new MoneyBox { Name = "AmountReceived", MaxLength = 12 }.With("AmountBox");
    private readonly Button _fill;
    private readonly SegmentedChoice _paidBy = new() { Name = "PaidBy" };
    private readonly TextBlock _referenceLabel = FormParts.Text("Reference", "Label");
    private readonly TextBox _reference = FormParts.Box(longest: 50);
    private readonly WrapPanel _months = new() { Name = "Months", VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _day = FormParts.Text(string.Empty, "Label");
    private readonly Button _change;
    private readonly StackPanel _datePanel = new() { Name = "DatePanel", Visibility = Visibility.Collapsed };
    private readonly DatePicker _newDate = FormParts.Date();
    private readonly TextBox _dateReason = FormParts.Box(longest: 200);
    private readonly Button _useDate;
    private readonly TextBlock _message = FormParts.Text(string.Empty);
    private readonly Button _clockRight;
    private readonly TextBlock _none = FormParts.Text(string.Empty, "SectionTitle", 8);
    private readonly FeeTable _table = new();
    private readonly TextBlock _note = FormParts.Text(string.Empty, "Label");
    private readonly OverridePanel _override = new(LabelWidth);
    private readonly ReceiptPreview _receipt = new();
    private readonly Border _card;
    private readonly Grid _form = new();
    private readonly StackPanel _stack = new();

    // What the scroller holds and never changes: the form (or the card of a saved payment) in the slot, and under it the receipt when the page is narrow.
    // So saving a payment changes the slot only, and the receipt stays on the page (BUG-767).
    private readonly StackPanel _leftBody = new();
    private readonly ContentControl _slot = new() { IsTabStop = false };
    private readonly Grid _page = new();
    private readonly ColumnDefinition _dateRoom = new() { Width = new GridLength(210) };
    private readonly Grid _lastRow = new();
    private FrameworkElement? _dayRow;
    private bool _stacked;
    private readonly ScrollViewer _left = new()
    {
        Focusable = false,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
    };

    // The scrolling part, with the reason for a changed split right above the footer.
    private readonly Grid _column = new();

    private readonly Button _save;
    private readonly Button _split;
    private readonly Button _printAgain;
    private readonly Button _next;
    private readonly MessageBar _printState = new() { Name = "PrintState", Margin = new Thickness(0, 0, 0, 12) };

    private readonly long? _opensWith;
    private Payer? _payer;

    // The dues at the chosen date before anything is typed, and the split of what is typed now.
    private PaymentPreview? _base;
    private DateOnly _baseOn;
    private PaymentPreview? _shown;
    private Payment? _payment;

    // The school's own split of what is typed, which a change starts from.
    private PaymentPreview? _automatic;

    private int _ticked;
    private DateOnly? _earlier;
    private Approval? _dateApproval;
    private bool _yearClosed;
    private bool _clockWrong;

    private Guid _request = Guid.NewGuid();
    private Task _latest = Task.CompletedTask;
    private int _asked;
    private string _typed = string.Empty;
    private string _refusal = string.Empty;
    private string _notice = string.Empty;
    private bool _filling;
    private bool _busy;
    private bool _printing;
    private bool _wasPrinted;
    private SavedReceipt? _saved;

    /// <param name="studentId">The student whose Collect fee was pressed. Null starts with an empty page.</param>
    public CollectFeeView(CollectFeeParts parts, CurrentUser user, long? studentId = null)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(user);
        _parts = parts;
        _user = user;
        _opensWith = studentId;
        Focusable = false;
        AskPrincipal = () => ApprovalBox.Ask(Window.GetWindow(this), _parts.Approval);

        _student = new StudentPicker(parts.Queries, user);
        _student.Taken += (_, payer) => Choose(payer);
        _student.NextAsked += (_, _) => _amount.Focus();
        _student.Edited += (_, _) =>
        {
            ShowButtons();
            ShowMessage();
        };
        _fill = FormParts.Button("Fill", "SecondButton", () => _amount.Amount = Most());
        _fill.Name = "Fill";
        _reference.Name = "Reference";
        _change = FormParts.Button("Change date", "QuietButton", OpenDate);
        _change.Name = "ChangeDate";
        _newDate.Name = "NewDate";
        _dateReason.Name = "DateReason";
        _useDate = FormParts.Button("Use this date", "SecondButton", UseDate);
        _useDate.Name = "UseDate";
        _clockRight = FormParts.Button(ClockIsRight, "SecondButton", async () => await ConfirmClockAsync());
        _clockRight.Name = "DateIsRight";
        _save = FormParts.Button("Save and print", "MainButton", async () => await SaveAsync());
        _save.Name = "SaveAndPrint";
        _split = MayApprove ? FormParts.Button(ChangeSplit, "SecondButton", OnSplitPressed) : LockedSplit();
        _split.Name = "ChangeSplit";
        ToolTipService.SetShowOnDisabled(_split, true);
        _printAgain = FormParts.Button("Print again", "SecondButton", async () => await PrintAsync(_printAgain!));
        _printAgain.Name = "PrintAgain";
        _next = FormParts.Button("Next student", "MainButton", NextStudent);
        _next.Name = "NextStudent";

        // A key held down must not save.
        _save.PreviewKeyDown += (_, e) => e.Handled |= e is { Key: Key.Enter, IsRepeat: true };
        _card = Card();
        BuildForm();
        var page = _page;
        page.ColumnDefinitions.Add(new ColumnDefinition());
        page.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        page.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(316) });
        Grid.SetColumn(_receipt, 2);
        _column.RowDefinitions.Add(new RowDefinition());
        _column.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(_override, 1);
        _column.Children.Add(_left);
        _column.Children.Add(_override);
        page.Children.Add(_column);
        page.Children.Add(_receipt);
        Content = page;
        PageRoom.Fill(this);

        _amount.TextChanged += (_, _) =>
        {
            // The box also writes the same amount with and without commas. That is no change.
            var typed = _amount.Amount is { } amount ? IndianFormat.Rupees(amount) : _amount.Text;

            if (typed != _typed)
            {
                _typed = typed;
                CloseSplit();
                Changed();
            }
        };
        _amount.InputErrorChanged += (_, _) => ShowMessage();
        _reference.TextChanged += (_, _) => Changed();
        _table.Typed += (_, _) => SplitTyped();
        _override.Reason.TextChanged += (_, _) => SplitTyped();
        _newDate.SelectedDateChanged += (_, _) => ForgetNotice();
        _dateReason.TextChanged += (_, _) => ForgetNotice();
        _paidBy.SelectionChanged += (_, _) =>
        {
            ShowReference();
            Changed();
        };
        PreviewKeyDown += OnKey;
        Loaded += OnFirstLoaded;
        SizeChanged += (_, e) => Arrange(e.NewSize.Width);
        ShowAll();
    }

    public event EventHandler? MainButtonChanged;

    /// <summary>The page fits a window of half a screen: the receipt stands under the form, and the fee table leaves out its status (Issue 253).</summary>
    public bool FitsNarrow => true;

    /// <summary>Null once the receipt is saved, so the same money cannot be sent twice.</summary>
    public Button? MainButton => _saved is null ? _save : null;

    /// <summary>Changes the split or takes the change back. Locked for everyone but the principal (RULE-22).</summary>
    public Button? SecondButton => _saved is null ? _split : null;

    /// <summary>Shown only after a payment is saved.</summary>
    public Button? PrintButton => _printAgain;

    public string Status
    {
        get
        {
            if (_saved is not null || _payment is not { } payment || (_shown is null && !_override.IsOpen))
            {
                return string.Empty;
            }

            var given = Sum(Lines().Select(line => line.Amount));
            var words = $"{IndianFormat.Rupees(given)} / {IndianFormat.Rupees(payment.Amount)}";
            return given == payment.Amount ? $"Balanced: {words} ✓" : $"Not balanced: {words}";
        }
    }

    public bool HasUnsavedWork => _busy || (_saved is null && _amount.Text.Length > 0);

    /// <summary>Everything that belongs to what was typed is on the screen, and nothing is being saved or printed.</summary>
    public bool IsReady => !_busy && !_printing && _latest.IsCompleted && _student.IsReady;

    /// <summary>The receipt on the screen, once it is saved.</summary>
    public SavedReceipt? Saved => _saved;

    /// <summary>Asks for a principal's name, password and reason. Replaced only by checks.</summary>
    public Func<Approval?> AskPrincipal { get; set; }

    private const string ChangeSplit = "Change split";
    private const string UndoSplit = "Undo change";
    private const string ClockIsRight = "The date is right";

    private DateOnly On => _earlier ?? _parts.Clock.Today;

    private PaymentMode Mode => (PaymentMode)_paidBy.SelectedIndex;

    private string? ReferenceText => Mode == PaymentMode.Cash ? null : _reference.Text;

    /// <summary>What was begun on the page and would not be on the receipt. Nothing is saved before it is finished.</summary>
    private string Unfinished => !_student.IsSettled ? NoStudent
        : _datePanel.Visibility == Visibility.Visible ? DateOpen
        : !_override.IsOpen || _automatic is null ? string.Empty
        : OverridePanel.Problem(_automatic, _table.Amounts) is { Length: > 0 } problem ? problem
        : string.IsNullOrWhiteSpace(_override.Reason.Text) ? CollectFeeAction.NoSplitReason
        : string.Empty;

    private bool MayApprove => RolePermissions.For(_user.Role, CollectFeeAction.Special) == Grant.Yes;

    internal static string NameOf(PaymentMode mode) => mode == PaymentMode.Upi ? "UPI" : mode.ToString();

    // ---- The page ----

    private Border Card()
    {
        foreach (var mode in Enum.GetValues<PaymentMode>())
        {
            _paidBy.Items.Add(NameOf(mode));
        }

        _paidBy.SelectedIndex = 0;
        AutomationProperties.SetName(_amount, "Amount received");
        AutomationProperties.SetName(_paidBy, "Paid by");
        AutomationProperties.SetName(_newDate, "Receipt date");
        AutomationProperties.SetName(_dateReason, "Reason for the earlier date");

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(LabelWidth) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());

        void Row(int at, UIElement? label, FrameworkElement content)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            if (label is not null)
            {
                Grid.SetRow(label, at);
                grid.Children.Add(label);
            }

            content.Margin = new Thickness(0, at == 0 ? 0 : RowGap, 0, 0);
            Grid.SetRow(content, at);
            Grid.SetColumn(content, label is null ? 0 : 1);
            Grid.SetColumnSpan(content, label is null ? 2 : 1);
            grid.Children.Add(content);
        }

        _due.Margin = new Thickness(16, 0, 0, 0);
        _due.TextWrapping = TextWrapping.NoWrap;
        Row(0, FormParts.Text("Student", "Label"), Across(_student.Box, _due));

        // The room at the right is for the date.
        _fill.Margin = new Thickness(8, 0, 0, 0);
        var money = new Grid();
        money.ColumnDefinitions.Add(new ColumnDefinition { MaxWidth = 220 });
        money.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        money.ColumnDefinitions.Add(_dateRoom);
        Grid.SetColumn(_fill, 1);
        money.Children.Add(_amount);
        money.Children.Add(_fill);
        Row(1, Label("Amount received", RowGap), money);
        Row(2, Label("Paid by", RowGap), _paidBy);

        // In the tree the reference comes first, because Tab reaches it before the months.
        _referenceLabel.Margin = new Thickness(16, 0, 8, 0);
        _reference.Width = 200;
        var last = _lastRow;
        last.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        last.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        last.ColumnDefinitions.Add(new ColumnDefinition());
        last.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        last.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_referenceLabel, 1);
        Grid.SetColumn(_reference, 2);
        last.Children.Add(_referenceLabel);
        last.Children.Add(_reference);
        last.Children.Add(_months);
        Row(3, null, last);

        // The date stands beside the amount, but Tab reaches it after all that is needed more often.
        _change.Padding = new Thickness(8, 0, 8, 0);
        var day = FormParts.Row(_day, _change);
        day.HorizontalAlignment = HorizontalAlignment.Right;
        day.VerticalAlignment = VerticalAlignment.Center;
        day.Margin = new Thickness(0, RowGap, 0, 0);
        Grid.SetRow(day, 1);
        Grid.SetColumn(day, 1);
        grid.Children.Add(day);
        _dayRow = day;
        BuildDatePanel();

        // Row 4 is empty, and holds the date of a page that is too narrow to have it beside the amount.
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Row(5, null, _datePanel);

        var card = new Border { Padding = new Thickness(12), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Child = grid };
        card.SetResourceReference(Border.BackgroundProperty, "Surface");
        card.SetResourceReference(Border.BorderBrushProperty, "Line");
        return card;
    }

    private void BuildDatePanel()
    {
        var cancel = FormParts.Button("Cancel", "QuietButton", () => CloseDate(_change));
        cancel.Name = "CancelDate";
        _newDate.Width = 160;
        _useDate.Margin = new Thickness(8, 0, 0, 0);
        var date = FormParts.Text("Receipt date", "Label");
        date.Width = LabelWidth;

        // Somebody else gives the reason in the principal's approval box.
        if (MayApprove)
        {
            var reason = FormParts.Text("Reason", "Label");
            reason.Width = LabelWidth;
            var words = new DockPanel { Margin = new Thickness(0, 0, 0, RowGap) };
            words.Children.Add(reason);
            words.Children.Add(_dateReason);
            _datePanel.Children.Add(FormParts.Row(date, _newDate));
            ((FrameworkElement)_datePanel.Children[0]).Margin = new Thickness(0, 0, 0, RowGap);
            _datePanel.Children.Add(words);
            _datePanel.Children.Add(FormParts.Row(_useDate, cancel));
            _useDate.Margin = new Thickness(LabelWidth, 0, 0, 0);
        }
        else
        {
            var wrap = new WrapPanel();

            foreach (var part in new UIElement[] { date, _newDate, _useDate, cancel })
            {
                wrap.Children.Add(part);
            }

            _datePanel.Children.Add(wrap);
        }
    }

    private void BuildForm()
    {
        _message.Name = "Message";
        _message.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
        AutomationProperties.SetLiveSetting(_message, AutomationLiveSetting.Assertive);

        // The line is always there, so the table does not jump while an amount is typed.
        var line = new Grid { MinHeight = 23, Margin = new Thickness(0, 4, 0, 4) };
        line.ColumnDefinitions.Add(new ColumnDefinition());
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _clockRight.Margin = new Thickness(12, 0, 0, 0);
        Grid.SetColumn(_clockRight, 1);
        line.Children.Add(_message);
        line.Children.Add(_clockRight);
        _none.Name = "NothingOwed";
        _note.Margin = new Thickness(0, 4, 0, 0);

        var parts = _stack;

        foreach (var part in new UIElement[] { _card, line, _none, _table, _note })
        {
            parts.Children.Add(part);
        }

        // Right under the student box, over what is below it.
        _student.List.Margin = new Thickness(12 + 1 + LabelWidth, 12 + 1 + 42, 13, 0);
        _form.Children.Add(parts);
        _form.Children.Add(_student.List);
        _slot.Content = _form;
        _leftBody.Children.Add(_slot);
        _left.Content = _leftBody;
    }

    // A page under StackBelow wide: the receipt goes under the form and the date under the amount (Issue 253). Wider, it is as it always was.
    private void Arrange(double width)
    {
        if (width <= 0)
        {
            return;
        }

        var stacked = width < StackBelow;
        _table.StatusShown = !(stacked && width < StatusBelow);

        if (stacked == _stacked)
        {
            return;
        }

        _stacked = stacked;
        _dateRoom.Width = stacked ? new GridLength(0) : new GridLength(210);
        _page.ColumnDefinitions[1].Width = stacked ? new GridLength(0) : new GridLength(16);
        _page.ColumnDefinitions[2].Width = stacked ? new GridLength(0) : new GridLength(316);

        if (_dayRow is not null)
        {
            Grid.SetRow(_dayRow, stacked ? 4 : 1);
            _dayRow.HorizontalAlignment = stacked ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        }

        Grid.SetColumnSpan(_months, stacked ? 3 : 1);
        Grid.SetRow(_referenceLabel, stacked ? 1 : 0);
        Grid.SetRow(_reference, stacked ? 1 : 0);

        if (stacked)
        {
            _page.Children.Remove(_receipt);
            Grid.SetColumn(_receipt, 0);
            _receipt.Margin = new Thickness(0, 12, 0, 0);
            _leftBody.Children.Add(_receipt);
        }
        else
        {
            _leftBody.Children.Remove(_receipt);
            _receipt.Margin = default;
            Grid.SetColumn(_receipt, 2);
            _page.Children.Add(_receipt);
        }
    }

    private static TextBlock Label(string text, double above)
    {
        var label = FormParts.Text(text, "Label");
        label.Margin = new Thickness(0, above, 8, 0);
        return label;
    }

    private static Grid Across(UIElement wide, UIElement narrow)
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(narrow, 1);
        row.Children.Add(wide);
        row.Children.Add(narrow);
        return row;
    }

    private static Button LockedSplit()
    {
        var icon = new System.Windows.Shapes.Path
        {
            Width = 18,
            Height = 18,
            StrokeThickness = 1.8,
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        icon.SetResourceReference(System.Windows.Shapes.Path.DataProperty, "IconLock");
        icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "TextMuted");
        var words = new TextBlock { Text = "Change split (principal only)", VerticalAlignment = VerticalAlignment.Center };
        var button = new Button { Content = FormParts.Row(icon, words), IsEnabled = false }.With("SecondButton");
        AutomationProperties.SetName(button, words.Text);
        return button;
    }

    private async void OnFirstLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnFirstLoaded;

        if (_opensWith is not { } id)
        {
            _student.Box.Focus();
            return;
        }

        var read = await new ReadProfileAction(_parts.Queries).RunAsync(_user, id, quick: true);

        // The user may have been faster, or be typing another name.
        if (_payer is not null || !_student.IsSettled)
        {
            return;
        }

        if (!read.IsSuccess)
        {
            _notice = read.Error!.Message;
            ShowMessage();
            _student.Box.Focus();
            return;
        }

        var student = read.Value;
        Choose(new Payer(student.Id, student.Student.FullName, student.AdmissionNo, student.Place?.ClassName ?? string.Empty));
    }

    // ---- What the user changes ----

    private void Choose(Payer payer)
    {
        var isSame = payer == _payer;
        _payer = payer;
        _student.Show(payer);

        // Money typed for one student is never taken for another one.
        if (!isSame)
        {
            _filling = true;
            _amount.Text = string.Empty;
            _reference.Text = string.Empty;
            _filling = false;
            _ticked = 0;
            _base = null;
            CloseDate(null);
            CloseSplit();
        }

        Changed();
        _amount.Focus();
    }

    // DEC-76: anything new on the page is a new payment, and gets an id of its own.
    private void Changed()
    {
        if (_filling)
        {
            return;
        }

        _request = Guid.NewGuid();
        _shown = null;
        _refusal = _notice = string.Empty;
        _latest = RefreshAsync(++_asked);
        ShowButtons();
        ShowMessage();
    }

    private async Task RefreshAsync(int asked)
    {
        if (_payer is not { } payer)
        {
            _automatic = null;
            ShowAll();
            return;
        }

        var preview = new PreviewPaymentAction(_parts.Receipts);
        var on = On;

        if (_base is null || _baseOn != on)
        {
            _base = null;
            var dues = await preview.RunAsync(_user, new Payment(payer.Id, Money.Zero, on));

            if (asked != _asked)
            {
                return;
            }

            if (!dues.IsSuccess)
            {
                _automatic = null;
                _refusal = dues.Error!.Message;
                ShowAll();
                return;
            }

            _base = dues.Value;
            _baseOn = on;
            _clockWrong = dues.Value.ClockWrong;
            _ticked = Math.Min(_ticked, dues.Value.Ahead.Count);
            FillMonths(dues.Value.Ahead);
            ShowAll();
        }

        var amount = _amount.Amount ?? Money.Zero;

        if (amount == Money.Zero && _ticked == 0)
        {
            _automatic = null;
            _refusal = _amount.Amount is null ? string.Empty : CollectFeeAction.WrongAmount;
            ShowAll();
            return;
        }

        var payment = new Payment(payer.Id, amount, on, [.. _base.Ahead.Take(_ticked).Select(month => month.DueOn)]);
        var split = await preview.RunAsync(_user, payment);

        if (asked != _asked)
        {
            return;
        }

        _automatic = split.IsSuccess ? split.Value : null;
        _payment = payment;

        // The part-paid month can be another one by now, such as after midnight.
        if (_automatic is not null && _override.IsOpen && !_table.Amounts.Keys.ToHashSet().SetEquals(_automatic.Movable))
        {
            CloseSplit();
            _notice = SplitTakenBack;
        }

        if (_automatic is not null && _override.IsOpen)
        {
            var typed = _table.Amounts;

            if (OverridePanel.Problem(_automatic, typed).Length > 0)
            {
                ShowAll();
                return;
            }

            payment = payment with { NewAmounts = typed.ToDictionary(box => box.Key, box => box.Value!.Value) };
            split = await preview.RunAsync(_user, payment);

            if (asked != _asked)
            {
                return;
            }
        }

        if (split.IsSuccess)
        {
            _shown = split.Value;
            _payment = payment;
        }
        else
        {
            _refusal = split.Error!.Message;
        }

        ShowAll();
    }

    // Only the next month can be ticked. Ticking it offers the one after it, so they stay in order.
    private void FillMonths(IReadOnlyList<MonthAhead> ahead)
    {
        _months.Children.Clear();

        for (var i = 0; i < ahead.Count; i++)
        {
            var at = i;
            var tick = FormParts.Tick($"Also pay {ahead[i].DueOn.ToString("MMMM", CultureInfo.InvariantCulture)}");
            tick.Margin = new Thickness(0, 0, 16, 0);
            tick.Click += (_, _) =>
            {
                _ticked = tick.IsChecked == true ? at + 1 : at;
                ShowMonths();
                CloseSplit();
                Changed();
            };
            _months.Children.Add(tick);
        }

        ShowMonths();
    }

    private void ShowMonths()
    {
        for (var i = 0; i < _months.Children.Count; i++)
        {
            var tick = (CheckBox)_months.Children[i];
            tick.IsChecked = i < _ticked;
            tick.Visibility = i <= _ticked ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private Money Most() => _base is null ? Money.Zero : _base.Due + Sum(_base.Ahead.Take(_ticked).Select(month => month.Owed));

    // ---- What the page shows ----

    // With the boxes open, what is in them. A box that cannot be read counts as nothing.
    private IReadOnlyList<PaymentLine> Lines()
    {
        if (!_override.IsOpen || _automatic is null)
        {
            return _shown?.Lines ?? _base?.Lines ?? [];
        }

        var typed = _table.Amounts;
        return [.. _automatic.Lines.Select(line => line.ChargeId is { } charge && typed.TryGetValue(charge, out var amount)
            ? line with { Amount = amount ?? Money.Zero }
            : line)];
    }

    private void ShowAll()
    {
        var lines = Lines();
        var split = _override.IsOpen ? _automatic : _shown;
        var total = split is null ? Money.Zero : _payment!.Amount;
        _due.Text = _base is null ? string.Empty : $"Due {IndianFormat.Rupees(_base.Due)}";
        _fill.Content = _base is null ? "Fill" : $"Fill {IndianFormat.Rupees(Most())}";
        _none.Text = _base is { } dues && dues.Due == Money.Zero && _payer is not null
            ? $"{_payer.Name} has no unpaid fees" + (dues.Ahead.Count > 0 ? ". Future months can be paid above." : string.Empty)
            : string.Empty;
        _none.Visibility = _none.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _table.Visibility = _note.Visibility = lines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _table.Show(lines, On, _override.IsOpen ? _automatic?.Movable : null);
        _note.Text = _shown is { Changed: true } ? "How it was split: Changed by the principal." : _base?.Mode switch
        {
            SplitMode.Proportional => "How it was split: Proportional. Late fine last.",
            SplitMode.SchoolPercentages => "How it was split: School percentages. Late fine last.",
            _ => "How it was split: Priority order. Late fine last.",
        };
        _receipt.Show(_parts.School, null, On, _payer, lines, total, split?.Balance, Mode, ReferenceText);
        ShowReference();
        ShowButtons();
        ShowMessage();
    }

    private void ShowReference()
    {
        _reference.IsEnabled = Mode != PaymentMode.Cash;
        _referenceLabel.Text = Mode switch
        {
            PaymentMode.Upi => "UPI reference",
            PaymentMode.Cheque => "Cheque number",
            PaymentMode.Card => "Card reference",
            PaymentMode.Bank => "UTR number",
            _ => "Reference",
        };
        AutomationProperties.SetName(_reference, $"{_referenceLabel.Text} (optional)");
    }

    private void ShowButtons()
    {
        _day.Text = IndianFormat.Date(On);
        _amount.IsEnabled = _paidBy.IsEnabled = _change.IsEnabled = _payer is not null;
        _fill.IsEnabled = Most() > Money.Zero;
        ShowSplitButton();
        _save.IsEnabled = !_busy && _payer is not null && !_clockWrong && _refusal.Length == 0 && Unfinished.Length == 0
            && _amount.Amount is { } amount && amount > Money.Zero;
        MainButtonChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ShowSplitButton()
    {
        if (!MayApprove)
        {
            return;
        }

        var canMove = _automatic is { Movable.Count: > 0 };
        _split.Content = _override.IsOpen ? UndoSplit : ChangeSplit;
        _split.IsEnabled = !_busy && (_override.IsOpen || (canMove && !_clockWrong && _refusal.Length == 0 && Unfinished.Length == 0));
        _split.ToolTip = canMove || _override.IsOpen ? null : NothingToMove;
    }

    private void ShowMessage()
    {
        _message.Text = _clockWrong ? (_notice.Length > 0 ? _notice : StartupCheck.ClockWrong)
            : _refusal.Length > 0 ? _refusal
            : _amount.InputError.Length > 0 ? _amount.InputError
            : _notice.Length > 0 ? _notice
            : _payer is not null && _amount.Text.Length > 0 ? Unfinished
            : string.Empty;
        _clockRight.Visibility = _clockWrong ? Visibility.Visible : Visibility.Collapsed;
        FieldLabel.SetHasError(_amount, !_clockWrong && (_refusal.Length > 0 || _amount.InputError.Length > 0));
        AutomationProperties.SetHelpText(_amount, _message.Text);

        // In a narrow window the clerk may have scrolled down to the receipt: a refusal must be in sight (BUG-769).
        if (_refusal.Length > 0)
        {
            _message.BringIntoView();
        }
    }

    // ---- The principal's own split ----

    private void OnSplitPressed()
    {
        if (_busy || _saved is not null)
        {
            return;
        }

        if (_override.IsOpen)
        {
            CloseSplit();
            Changed();
            return;
        }

        // Not while a newer amount is still being split.
        if (_shown is null || _automatic is not { Movable.Count: > 0 })
        {
            return;
        }

        _override.Open();
        _notice = string.Empty;
        ShowAll();
        _column.UpdateLayout();
        _table.Boxes[0].Focus();
    }

    // It is for one receipt, and only for the money it was made for.
    private void CloseSplit()
    {
        if (_override.IsOpen)
        {
            _override.Close();
        }
    }

    private void SplitTyped()
    {
        if (_override.IsOpen)
        {
            Changed();
        }
    }

    // ---- The date ----

    private void OpenDate()
    {
        _newDate.SelectedDate = On.ToDateTime(TimeOnly.MinValue);
        _newDate.DisplayDateEnd = _parts.Clock.Today.ToDateTime(TimeOnly.MinValue);
        _dateReason.Text = _dateApproval?.Reason ?? string.Empty;
        _datePanel.Visibility = Visibility.Visible;
        ShowButtons();
        ShowMessage();
        _datePanel.UpdateLayout();
        _newDate.Focus();
    }

    private void ForgetNotice()
    {
        _notice = string.Empty;
        ShowMessage();
    }

    private void CloseDate(FrameworkElement? next)
    {
        if (next is null)
        {
            _earlier = null;
            _dateApproval = null;
            _yearClosed = false;
        }

        _datePanel.Visibility = Visibility.Collapsed;
        ShowButtons();
        ForgetNotice();
        next?.Focus();
    }

    private void UseDate()
    {
        var chosen = _newDate.SelectedDate is { } day ? DateOnly.FromDateTime(day) : (DateOnly?)null;
        var today = _parts.Clock.Today;

        if (chosen is null || chosen > today || chosen < CollectFeeAction.FirstDate)
        {
            _notice = chosen is null ? NoDate : chosen > today ? CollectFeeAction.DateAhead : CollectFeeAction.TooEarly;
            ShowMessage();
            _newDate.Focus();
            return;
        }

        // Today needs nobody's approval, unless its financial year is closed.
        if (chosen == today && !_yearClosed)
        {
            CloseDate(null);
            CloseSplit();
            Changed();
            _amount.Focus();
            return;
        }

        var given = MayApprove ? new Approval(_user, _dateReason.Text) : AskPrincipal();

        if (given is null)
        {
            _useDate.Focus();
            return;
        }

        var approved = CollectFeeAction.Approved(
            _user, given, _yearClosed ? CollectFeeAction.ClosedYearReason : CollectFeeAction.NoDateReason);

        if (!approved.IsSuccess)
        {
            _notice = approved.Error!.Message;
            ShowMessage();
            (MayApprove ? _dateReason : (FrameworkElement)_useDate).Focus();
            return;
        }

        CloseDate(_amount);
        _earlier = chosen;
        _dateApproval = approved.Value;
        CloseSplit();
        Changed();
    }

    private async Task ConfirmClockAsync()
    {
        if (_busy || AskPrincipal() is not { } approval)
        {
            return;
        }

        _clockRight.IsEnabled = false;
        var done = await new ConfirmClockAction(_parts.ClockStore).RunAsync(approval.By);
        _clockRight.IsEnabled = true;

        if (done.IsSuccess)
        {
            _base = null;
            _clockWrong = false;
            Changed();
            await NewestAsync();
        }
        else
        {
            _notice = done.Error!.Message;
            ShowMessage();
        }

        KeyboardPlace.Return(_clockRight, _clockRight.IsVisible ? _clockRight : _amount);
    }

    // ---- Saving and printing ----

    // Every change starts a new one, so the last of them is waited for.
    private async Task NewestAsync()
    {
        Task waited;

        do
        {
            waited = _latest;
            await waited;
        }
        while (waited != _latest);
    }

    private async Task SaveAsync()
    {
        if (_busy || _saved is not null || _payer is not { } payer)
        {
            return;
        }

        if (Unfinished.Length > 0)
        {
            ShowMessage();
            return;
        }

        if (!_amount.Check() || _amount.Amount is null)
        {
            ShowMessage();
            _amount.Focus();
            return;
        }

        // The boxes are off while the app saves (DEC-52). A second press does nothing. The list of
        // students is closed too, so nobody else can be taken meanwhile.
        _busy = true;
        _student.Show(payer);
        var was = Window.GetWindow(this) is { } window && FocusManager.GetFocusedElement(window) is FrameworkElement focused
            && (focused == _save || _column.IsAncestorOf(focused))
                ? focused
                : null;
        _column.IsEnabled = false;
        ShowButtons();
        SavedReceipt? saved = null;
        IReadOnlyList<PaymentLine> lines = [];
        var isChanged = _override.IsOpen;

        try
        {
            // Midnight may have passed since the page was opened.
            if (_baseOn != On)
            {
                Changed();
            }

            await NewestAsync();

            if (_shown is { } shown && _payment is { } payment && !_clockWrong && _override.IsOpen == isChanged)
            {
                var result = await new CollectFeeAction(_parts.Receipts).RunAsync(_user, new CollectFee(
                    _request, payment, shown.Lines, Mode, ReferenceText,
                    _override.IsOpen ? new Approval(_user, _override.Reason.Text) : null, _dateApproval));

                if (result.IsSuccess)
                {
                    saved = result.Value;
                    lines = shown.Lines;
                }
                else
                {
                    await RefusedAsync(result.Error!.Message);
                }
            }
        }
        finally
        {
            _busy = false;
            _column.IsEnabled = true;
            ShowButtons();
        }

        if (saved is not null)
        {
            Finish(saved, payer, lines);
            await PrintAsync(was ?? _save);
        }
        else if (_datePanel.IsVisible)
        {
            KeyboardPlace.Return(_save, MayApprove ? _dateReason : _useDate);
        }
        else if (was is not null)
        {
            KeyboardPlace.Return(was, was.IsEnabled && was.IsVisible ? was : _amount);
        }
    }

    private async Task RefusedAsync(string message)
    {
        if (message == StartupCheck.ClockWrong)
        {
            _clockWrong = true;
        }
        else if (message == CollectFeeAction.FeesChanged)
        {
            // The amounts were chosen for the old dues.
            message = _override.IsOpen ? $"{message} {SplitTakenBack}" : message;
            CloseSplit();
            _base = null;
            Changed();
            await NewestAsync();
        }
        else if (message == CollectFeeAction.UsedRequest)
        {
            _request = Guid.NewGuid();
        }
        else if (message is CollectFeeAction.ClosedYearReason or CollectFeeAction.NoDateReason)
        {
            _yearClosed = message == CollectFeeAction.ClosedYearReason;
            OpenDate();
        }

        _notice = message;
        ShowMessage();

        // The refusal of a save may come while the clerk has scrolled down to the receipt of a narrow window (BUG-769).
        _message.BringIntoView();
    }

    private void Finish(SavedReceipt saved, Payer payer, IReadOnlyList<PaymentLine> lines)
    {
        _saved = saved;
        _wasPrinted = false;
        CloseSplit();
        var print = saved.Print;
        var total = new Money(print.TotalPaise);
        var words = new StackPanel();
        words.Children.Add(FormParts.Text($"Receipt {saved.Number}", "BigNumber", 4));
        words.Children.Add(FormParts.Text($"{IndianFormat.Rupees(total)} from {payer}, paid by {NameOf(print.PaidBy)}.", below: 4));
        words.Children.Add(FormParts.Text($"Balance still due: {IndianFormat.Rupees(new Money(print.BalancePaise))}", below: 12));
        words.Children.Add(_printState);
        _printAgain.Margin = new Thickness(8, 0, 0, 0);

        // The buttons are used again for the next receipt.
        (_next.Parent as Panel)?.Children.Clear();
        words.Children.Add(FormParts.Row(_next, _printAgain));
        var card = FormParts.Card("The payment is saved", words);
        card.VerticalAlignment = VerticalAlignment.Top;
        _slot.Content = card;
        _left.ScrollToTop();
        _receipt.Show(
            print.School.Name, saved.Number, print.Date, payer, lines, total, new Money(print.BalancePaise), print.PaidBy, print.Reference);
        MainButtonChanged?.Invoke(this, EventArgs.Empty);
    }

    // The receipt is saved by now, whatever happens here (RULE-27).
    /// <param name="was">What had the keyboard before.</param>
    private async Task PrintAsync(FrameworkElement was)
    {
        if (_printing || _saved is not { } saved)
        {
            return;
        }

        _printing = true;
        _printAgain.IsEnabled = _next.IsEnabled = false;
        _printState.Kind = MessageKind.Success;
        _printState.Text = "Printing the receipt...";
        string? problem;

        try
        {
            // A first print that failed gave no paper, so the next one is not a duplicate.
            var result = await new PrintReceiptAction(_parts.Receipts, _parts.Pc, _parts.Paper).RunAsync(_user, saved.Print, _wasPrinted);
            problem = result.IsSuccess ? result.Value.Printed ? null : result.Value.Message : result.Error!.Message;
        }
        catch (Exception error)
        {
            _parts.Log(error);
            problem = string.Empty;
        }

        _printing = false;
        _wasPrinted |= problem is null;
        _printAgain.IsEnabled = _next.IsEnabled = true;
        _printState.Kind = problem is null ? MessageKind.Success : MessageKind.Problem;
        _printState.Text = problem is null ? Printed : $"{NotPrinted} {problem}".TrimEnd();
        KeyboardPlace.Return(was, problem is null ? _next : _printAgain);
    }

    private void NextStudent()
    {
        if (_printing)
        {
            return;
        }

        _saved = null;
        _payer = null;
        _base = _shown = _automatic = null;
        _payment = null;
        _clockWrong = false;
        _ticked = 0;
        _filling = true;
        _amount.Text = _reference.Text = string.Empty;
        _paidBy.SelectedIndex = 0;
        _filling = false;
        _months.Children.Clear();
        CloseDate(null);
        CloseSplit();
        _student.Show(null);
        ((Panel)_printState.Parent).Children.Remove(_printState);
        _slot.Content = _form;
        Changed();
        _form.UpdateLayout();
        _student.Box.Focus();
    }

    // ---- The keyboard ----

    // Enter goes to the next box, and presses a button only when the button has the cursor. Fill is
    // passed over, because it would change the amount that was typed.
    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.OriginalSource is not FrameworkElement at || Following(at) is not { } next)
        {
            return;
        }

        e.Handled = true;

        if (!e.IsRepeat)
        {
            next.Focus();
        }
    }

    private FrameworkElement? Following(FrameworkElement at)
    {
        if (at == _amount)
        {
            return (FrameworkElement)_paidBy.ItemContainerGenerator.ContainerFromIndex(_paidBy.SelectedIndex);
        }

        if (at == _dateReason || (_newDate.IsAncestorOf(at) && !MayApprove))
        {
            return _useDate;
        }

        if (_newDate.IsAncestorOf(at))
        {
            return _dateReason;
        }

        var ticks = _months.Children.OfType<CheckBox>().Where(tick => tick.Visibility == Visibility.Visible).ToList();
        List<FrameworkElement> split = _override.IsOpen ? [.. _table.Boxes, _override.Reason] : [];
        IEnumerable<FrameworkElement> rest = at is ListBoxItem && _paidBy.IsAncestorOf(at) ? [_reference, .. ticks, .. split, _save]
            : at == _reference ? [.. ticks, .. split, _save]
            : at is CheckBox tick && ticks.Contains(tick) ? [.. ticks.SkipWhile(one => one != tick).Skip(1), .. split, _save]
            : split.Contains(at) ? [.. split.SkipWhile(one => one != at).Skip(1), _save]
            : [];

        // With Save off, the keyboard goes back to the amount, or to the split, which is what is missing or wrong.
        return rest.FirstOrDefault(part => part.IsEnabled) ?? (rest.Any() ? split.FirstOrDefault() ?? _amount : null);
    }

    private static Money Sum(IEnumerable<Money> amounts) => amounts.Aggregate(Money.Zero, (sum, amount) => sum + amount);
}
