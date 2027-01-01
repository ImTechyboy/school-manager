using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI14_CollectFee;
using SchoolManager.Desktop.Screens.UI16_Receipts;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI18_Refund;

/// <summary>UI-18: gives money of one receipt back and prints its voucher. Only the principal gets here (DEC-83).</summary>
public sealed class RefundView : UserControl, IPageFooter, IUnsavedWork, IFitsNarrow
{
    // Under this width the table leaves out what was paid (Issue 253). A window of 683 gives the form about 560.
    private const double NarrowBelow = 700;

    public const string Loading = "Loading the receipt...";
    public const string Printed = "The voucher was sent to the printer.";
    public const string NotPrinted = "Refund saved, but the voucher did not print.";
    public const string Effects = "Fee cancelled: the student no longer owes it. Due again: the student has to pay it again.";
    public const string CanGetFine = "This fee will be unpaid from its old due date, so a late fine can be added.";
    public const string NoUndo = "A refund cannot be undone.";

    private readonly ReceiptParts _parts;
    private readonly CurrentUser _user;
    private readonly long _receiptId;
    private readonly TextBlock _title = FormParts.Text("Refund", "SectionTitle");
    private readonly Button _back;
    private readonly MessageBar _state = new() { Name = "RefundState", Margin = new Thickness(0, 0, 0, 12) };
    private readonly ScrollViewer _body = new()
    {
        Focusable = false,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
    };

    private readonly RefundTable _table = new();
    private readonly TextBlock _problem = FormParts.Text(string.Empty);
    private readonly SegmentedChoice _paidBy = new() { Name = "RefundBy", HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBox _reference = FormParts.Box(longest: 50);
    private readonly TextBlock _fine = FormParts.Text(CanGetFine);
    private readonly FieldLabel _referenceField;
    private readonly TextBox _reason = FormParts.Box(longest: 200);
    private readonly FieldLabel _reasonField;
    private readonly Button _save;
    private readonly Button _printAgain;
    private readonly Button _done;
    private readonly MessageBar _printState = new() { Name = "PrintState", Focusable = true, IsTabStop = false, Margin = new Thickness(0, 0, 0, 12) };

    private RefundDetails? _details;
    private SavedRefund? _saved;
    private Guid _request = Guid.NewGuid();
    private bool _isRead;
    private bool _busy;
    private bool _printing;
    private bool _wasPrinted;

    public RefundView(ReceiptParts parts, CurrentUser user, long receiptId)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(user);
        _parts = parts;
        _user = user;
        _receiptId = receiptId;
        Focusable = false;
        AskToLeave = () => ConfirmBox.LeaveWithoutSaving(Window.GetWindow(this));
        AskToRefund = (question, act) => ConfirmBox.Ask(Window.GetWindow(this), question, NoUndo, act, "Go back");
        _back = FormParts.Button("Back to receipts", "QuietButton", GoBack);
        _back.Name = "ToReceipts";
        _save = FormParts.Button("Refund and print", "MainButton", async () => await SaveAsync());
        _save.Name = "RefundAndPrint";
        _printAgain = FormParts.Button("Print again", "SecondButton", async () => await PrintAsync());
        _printAgain.Name = "PrintVoucherAgain";
        _printAgain.Margin = new Thickness(8, 0, 0, 0);
        _done = FormParts.Button("Back to the receipt", "MainButton", GoBack);
        _done.Name = "ToReceipt";
        _problem.Name = "RefundProblem";
        _problem.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
        AutomationProperties.SetLiveSetting(_problem, AutomationLiveSetting.Assertive);
        _reference.Name = "RefundReference";
        _referenceField = new FieldLabel { Label = "Reference", IsOptional = true, Content = _reference, MaxWidth = 420, HorizontalAlignment = HorizontalAlignment.Left, Width = 420 };
        _reason.Name = "RefundReason";
        _reasonField = new FieldLabel { Label = "Reason", Content = _reason };

        foreach (var mode in RefundRules.Modes)
        {
            _paidBy.Items.Add(CollectFeeView.NameOf(mode));
        }

        AutomationProperties.SetName(_paidBy, "Pay back by");

        // A key held down must not save.
        _save.PreviewKeyDown += (_, e) => e.Handled |= e is { Key: Key.Enter, IsRepeat: true };
        _save.IsEnabled = false;

        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(_back, Dock.Right);
        _title.VerticalAlignment = VerticalAlignment.Center;
        _title.TextWrapping = TextWrapping.Wrap;
        head.Children.Add(_back);
        head.Children.Add(_title);
        var page = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(_state, Dock.Top);
        page.Children.Add(head);
        page.Children.Add(_state);
        page.Children.Add(_body);
        Content = page;

        _table.Changed += (_, _) => Changed();
        _paidBy.SelectionChanged += (_, _) => Changed();
        _reference.TextChanged += (_, _) => Changed();
        _reason.TextChanged += (_, _) =>
        {
            _reasonField.Error = string.Empty;
            Changed();
        };
        PreviewKeyDown += OnKey;
        Loaded += OnFirstLoaded;
        SizeChanged += (_, e) =>
        {
            _table.Narrow = e.NewSize.Width is > 0 and < NarrowBelow;

            // The reference box is 420 wide, or as wide as the card has room for.
            _referenceField.Width = e.NewSize.Width > 0 ? Math.Clamp(e.NewSize.Width - 96, 160, 420) : 420;
        };
    }

    public event EventHandler? MainButtonChanged;

    /// <summary>The form fits a window down to 540: the table leaves out what was paid, the title wraps, the boxes have the room there is (Issue 253, DEC-155).</summary>
    public bool FitsNarrow => true;

    /// <summary>The user goes back to the receipt.</summary>
    public event EventHandler? BackAsked;

    /// <summary>Null once the refund is saved, so the same money cannot be sent twice.</summary>
    public Button? MainButton => _saved is null ? _save : null;

    /// <summary>Shown only after the refund is saved.</summary>
    public Button? PrintButton => _printAgain;

    /// <summary>The receipt as it was read last, or null.</summary>
    public ReceiptRow? Receipt => _details?.Receipt;

    /// <summary>The voucher on the screen, once it is saved.</summary>
    public SavedRefund? Saved => _saved;

    /// <summary>What is wrong with the amounts, for the footer beside the button, so it is read in a small window where the message under the table is out of sight (BUG-832).</summary>
    public string Status => _saved is null ? _table.Problem : string.Empty;

    public bool HasUnsavedWork => _busy
        || (_saved is null && (_table.HasText || _reference.Text.Length > 0 || _reason.Text.Length > 0));

    /// <summary>Nothing is being read, saved or printed.</summary>
    public bool IsReady => _isRead && !_busy && !_printing;

    /// <summary>Asks "Leave without saving?" and gives true for Leave. Replaced only by checks.</summary>
    public Func<bool> AskToLeave { get; set; }

    /// <summary>Asks once before the money is given back: the question, and the words of the button. Replaced only by checks.</summary>
    public Func<string, string, bool> AskToRefund { get; set; }

    private PaymentMode Mode => RefundRules.Modes[Math.Max(_paidBy.SelectedIndex, 0)];

    private Money Total => _table.Given.Aggregate(Money.Zero, (sum, line) => sum + line.Amount);

    private async void OnFirstLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnFirstLoaded;
        _body.Content = FormParts.Text(Loading);
        var read = await new ReadRefundAction(_parts.Refunds).RunAsync(_user, _receiptId);
        _isRead = true;

        if (!read.IsSuccess)
        {
            _body.Content = null;
            Say(read.Error!.Message);
            _back.Focus();
            return;
        }

        _details = read.Value;
        var receipt = _details.Receipt;
        _title.Text = $"Refund receipt {receipt.Number}";
        _table.Show(_details.Lines);
        _paidBy.SelectedIndex = RefundRules.Modes.ToList().IndexOf(RefundRules.StartsOn(receipt.PaidBy));
        _body.Content = Form(receipt);
        ShowRefusal();
        ShowButtons();
        _body.UpdateLayout();
        (_table.Boxes.FirstOrDefault(_ => _details.Refusal is null) ?? (FrameworkElement)_back).Focus();
    }

    private StackPanel Form(ReceiptRow receipt)
    {
        var who = string.Join(", ", new[] { receipt.Student, receipt.Class }.Where(part => part.Length > 0));
        var lines = new StackPanel();
        lines.Children.Add(FormParts.Text(
            $"{who}. {IndianFormat.Rupees(receipt.Total)} paid by {CollectFeeView.NameOf(receipt.PaidBy)} on {IndianFormat.Date(receipt.Date)}.", below: 8));
        lines.Children.Add(_table);
        _problem.Margin = new Thickness(0, 4, 0, 0);
        _problem.MinHeight = 20;
        lines.Children.Add(_problem);
        lines.Children.Add(FormParts.Text(Effects, "Label"));
        _fine.Name = "FineWarning";
        _fine.Margin = new Thickness(0, 4, 0, 0);
        AutomationProperties.SetLiveSetting(_fine, AutomationLiveSetting.Polite);
        lines.Children.Add(_fine);

        var how = new StackPanel();
        how.Children.Add(FormParts.Text("Pay back by", "Label", 4));
        how.Children.Add(_paidBy);
        _referenceField.Margin = _reasonField.Margin = new Thickness(0, 8, 0, 0);
        how.Children.Add(_referenceField);
        how.Children.Add(_reasonField);

        var form = new StackPanel();
        var second = FormParts.Card("How it is paid back", how);
        second.Margin = new Thickness(0, 12, 0, 0);
        form.Children.Add(FormParts.Card("What to pay back", lines));
        form.Children.Add(second);
        return form;
    }

    private void Say(string problem)
    {
        _state.Kind = MessageKind.Problem;
        _state.Text = problem;
    }

    // Such as a receipt that was cancelled while this page was open.
    private void ShowRefusal()
    {
        if (_details?.Refusal is { } refusal)
        {
            Say(refusal);
            _body.IsEnabled = false;
        }
    }

    // Anything new on the page is a new refund, and gets an id of its own (DEC-76).
    private void Changed()
    {
        _request = Guid.NewGuid();
        _state.Text = string.Empty;
        ShowButtons();
    }

    private void ShowButtons()
    {
        var total = Total;
        _problem.Text = _table.Problem;
        _fine.Visibility = _details is { HasLateFine: true } && _table.HasDueAgain ? Visibility.Visible : Visibility.Collapsed;
        _reference.IsEnabled = Mode != PaymentMode.Cash;
        _referenceField.Label = Mode switch
        {
            PaymentMode.Upi => "UPI reference",
            PaymentMode.Bank => "UTR number",
            _ => "Reference",
        };
        _save.Content = total > Money.Zero && _table.Problem.Length == 0
            ? $"Refund {IndianFormat.Rupees(total)} and print"
            : "Refund and print";
        _save.IsEnabled = !_busy && _details is { Refusal: null } && total > Money.Zero && _table.Problem.Length == 0;
        MainButtonChanged?.Invoke(this, EventArgs.Empty);
    }

    // ---- Saving and printing ----

    private async Task SaveAsync()
    {
        if (_busy || _saved is not null || _details is not { Refusal: null } details)
        {
            return;
        }

        // Ctrl+S comes here with the cursor still in a box.
        if (_table.Boxes.FirstOrDefault(box => !box.Check()) is { } wrong)
        {
            wrong.Focus();
            return;
        }

        if (string.IsNullOrWhiteSpace(_reason.Text))
        {
            _reasonField.Error = RefundAction.NoReason;
            _reason.BringIntoView();
            _reason.Focus();
            return;
        }

        var amount = IndianFormat.Rupees(Total);

        if (!AskToRefund($"Pay back {amount} to {details.Receipt.Student}?", $"Refund {amount}"))
        {
            _save.Focus();
            return;
        }

        // The boxes are off while the app saves (DEC-52). A second press does nothing.
        _busy = true;
        _body.IsEnabled = _back.IsEnabled = false;
        ShowButtons();
        SavedRefund? saved = null;

        try
        {
            var result = await new RefundAction(_parts.Refunds).RunAsync(_user, new RefundMoney(
                _request, _receiptId, _table.Given, Mode, _reason.Text, Mode == PaymentMode.Cash ? null : _reference.Text));

            if (result.IsSuccess)
            {
                saved = result.Value;
            }
            else
            {
                await RefusedAsync(result.Error!.Message);
            }
        }
        finally
        {
            _busy = false;
            _back.IsEnabled = true;
            _body.IsEnabled = saved is not null || _details.Refusal is null;
            ShowButtons();
        }

        if (saved is not null)
        {
            Finish(saved, details.Receipt);
            await PrintAsync();
        }
        else
        {
            KeyboardPlace.Return(_save, _save.IsEnabled ? _save : _table.Boxes.FirstOrDefault(box => box.IsVisible && box.IsEnabled) ?? (FrameworkElement)_back);
        }
    }

    // What can be paid back may be different now, so it is read again. What was typed stays.
    private async Task RefusedAsync(string message)
    {
        if (message == RefundAction.UsedRequest)
        {
            _request = Guid.NewGuid();
        }

        var read = await new ReadRefundAction(_parts.Refunds).RunAsync(_user, _receiptId);

        if (read.IsSuccess)
        {
            _details = read.Value;
            _table.Update(_details.Lines);
        }

        Say(message);
    }

    private void Finish(SavedRefund saved, ReceiptRow receipt)
    {
        _saved = saved;
        _state.Text = string.Empty;
        _title.Text = $"Receipt {receipt.Number}";
        var words = new StackPanel();
        words.Children.Add(FormParts.Text($"Voucher {saved.Number}", "BigNumber", 4));
        words.Children.Add(FormParts.Text(
            $"{IndianFormat.Rupees(new Money(saved.Print.TotalPaise))} back to {saved.Print.Student.Name}, by {CollectFeeView.NameOf(saved.Print.PaidBy)}.",
            below: 12));
        words.Children.Add(_printState);
        words.Children.Add(FormParts.Row(_done, _printAgain));
        var card = FormParts.Card("The refund is saved", words);
        card.VerticalAlignment = VerticalAlignment.Top;
        _back.Visibility = Visibility.Collapsed;
        _body.Content = card;
        _body.ScrollToTop();
        MainButtonChanged?.Invoke(this, EventArgs.Empty);
    }

    // The refund is saved by now, whatever happens here.
    private async Task PrintAsync()
    {
        if (_printing || _saved is not { } saved)
        {
            return;
        }

        _printing = true;
        _printAgain.IsEnabled = _done.IsEnabled = false;
        _printState.Kind = MessageKind.Success;
        _printState.Text = "Printing the voucher...";

        // The button that was pressed is off, or gone from the footer, so the keyboard waits here.
        _printState.UpdateLayout();
        _printState.Focus();
        string? problem;

        try
        {
            // A first print that failed gave no paper, so the next one is not a duplicate.
            var result = await new PrintRefundAction(_parts.Receipts, _parts.Pc, _parts.Paper).RunAsync(_user, saved.Print, _wasPrinted);
            problem = result.IsSuccess ? result.Value.Printed ? null : result.Value.Message : result.Error!.Message;
        }
        catch (Exception error)
        {
            _parts.Log(error);
            problem = string.Empty;
        }

        _printing = false;
        _wasPrinted |= problem is null;
        _printAgain.IsEnabled = _done.IsEnabled = true;
        _printState.Kind = problem is null ? MessageKind.Success : MessageKind.Problem;
        _printState.Text = problem is null ? Printed : $"{NotPrinted} {problem}".TrimEnd();
        KeyboardPlace.Return(_printState, problem is null ? _done : _printAgain);
    }

    private void GoBack()
    {
        if (!_busy && !_printing && (!HasUnsavedWork || AskToLeave()))
        {
            BackAsked?.Invoke(this, EventArgs.Empty);
        }
    }

    // ---- The keyboard ----

    // Enter goes to the next box, and presses a button only when the button has the cursor. What
    // happens to a fee is passed over, because it starts on the usual answer.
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
        var mode = (FrameworkElement?)_paidBy.ItemContainerGenerator.ContainerFromIndex(_paidBy.SelectedIndex);
        var boxes = _table.Boxes;

        return at is MoneyBox box ? boxes.SkipWhile(one => one != box).Skip(1).FirstOrDefault() ?? mode
            : at is ListBoxItem && _paidBy.IsAncestorOf(at) ? _reference.IsEnabled ? _reference : _reason
            : at == _reference ? _reason
            : at == _reason ? _save.IsEnabled ? _save : boxes.FirstOrDefault()
            : null;
    }
}
