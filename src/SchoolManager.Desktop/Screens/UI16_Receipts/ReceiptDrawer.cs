using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI14_CollectFee;
using SchoolManager.Desktop.Screens.UI18_Refund;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI16_Receipts;

/// <summary>
/// One receipt: its exact lines, what happened to it, its refund vouchers, Print again, Refund, and Cancel
/// receipt, which asks for a reason in the same place.
/// </summary>
public sealed class ReceiptDrawer : Grid
{
    public const string Loading = "Loading the receipt...";
    public const string NotPrinted = "It did not print.";

    private readonly ReceiptParts _parts;
    private readonly CurrentUser _user;
    private readonly Drawer _side = new() { Name = "Side" };
    private readonly MessageBar _state = new() { Name = "ReceiptState", Margin = new Thickness(0, 0, 0, 12) };
    private readonly TextBox _reason = FormParts.Box(longest: 200);
    private readonly FieldLabel _reasonField;
    private readonly Button _print;
    private readonly Button _ask;
    private readonly Button _refund;
    private readonly Button _keep;
    private readonly Button _cancel;
    private readonly List<Button> _vouchers = [];
    private ReceiptDetails? _receipt;
    private long _shown;

    /// <summary>The receipt the panel is about, while it is open.</summary>
    public long? ShownId => _side.IsOpen ? _shown : null;
    private bool _busy;

    public ReceiptDrawer(ReceiptParts parts, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(user);
        _parts = parts;
        _user = user;
        _reason.Name = "CancelReason";
        _reasonField = new FieldLabel { Label = "Reason", Content = _reason };
        _print = FormParts.Button("Print again", "MainButton", async () => await PrintAsync(
            _print!, "Printing the receipt...", CollectFeeView.Printed, () =>
                new PrintReceiptAction(_parts.Receipts, _parts.Pc, _parts.Paper).RunAsync(
                    _user, _receipt!.Saved, duplicate: true, status: _receipt.Row.Status)));
        _print.Name = "PrintAgain";
        _ask = FormParts.Button("Cancel receipt", "SecondButton", AskReason);
        _ask.Name = "AskCancel";
        _keep = FormParts.Button("Keep receipt", "SecondButton", KeepReceipt);
        _keep.Name = "KeepReceipt";
        _cancel = FormParts.Button("Cancel receipt", "DangerButton", async () => await CancelAsync());
        _cancel.Name = "CancelReceipt";
        _refund = FormParts.Button("Refund", "SecondButton", () => RefundAsked?.Invoke(this, _shown));
        _refund.Name = "AskRefund";
        _refund.Margin = _ask.Margin = _keep.Margin = new Thickness(0, 0, 8, 0);
        _reason.TextChanged += (_, _) =>
        {
            _reasonField.Error = string.Empty;
            _side.HasChanges = _reason.Text.Length > 0;
        };
        Children.Add(_side);
    }

    /// <summary>A receipt was cancelled, so the list has to be read again.</summary>
    public event EventHandler? Cancelled;

    /// <summary>The principal wants to give money of this receipt back.</summary>
    public event EventHandler<long>? RefundAsked;

    public bool IsOpen => _side.IsOpen;

    /// <summary>Closes the panel, unless the person keeps working in it. False then.</summary>
    public bool RequestClose() => _side.RequestClose();

    internal Drawer Panel => _side;

    public Button PrintButton => _print;

    /// <summary>Nothing is being read, printed or saved.</summary>
    public bool IsReady => !_busy && (!IsOpen || _receipt is not null || _state.Text.Length > 0);

    /// <summary>Asks "Leave without saving?". Replaced only by checks.</summary>
    public Func<Window?, bool> AskToLeave
    {
        get => _side.AskToLeave;
        set => _side.AskToLeave = value;
    }

    /// <summary>Reads the receipt that is shown again, after a refund.</summary>
    public Task ReopenAsync() => _receipt is { } receipt ? OpenAsync(receipt.Row) : Task.CompletedTask;

    public async Task OpenAsync(ReceiptRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        // A reason that is half typed belongs to the receipt it was typed for.
        if (_busy || !_side.RequestClose())
        {
            return;
        }

        _shown = row.Id;
        _receipt = null;
        _state.Text = string.Empty;
        _side.Title = $"Receipt {row.Number}";
        _side.Content = FormParts.Text(Loading);
        _side.Buttons = null;
        _side.IsOpen = true;

        // The drawer gives the keyboard to its first button when it opens. Without this wait that can be a
        // voucher further down, and then the top of the receipt is out of view.
        await Dispatcher.Yield(DispatcherPriority.Background);
        var read = await new ReadReceiptAction(_parts.Records).RunAsync(_user, row.Id);

        // Another row may have been pressed meanwhile.
        if (_shown != row.Id || !_side.IsOpen)
        {
            return;
        }

        if (!read.IsSuccess)
        {
            Say(MessageKind.Problem, read.Error!.Message);
            _side.Content = DrawerParts.Holding(_state);
            return;
        }

        _receipt = read.Value;
        ShowReceipt();
        _print.UpdateLayout();
        _print.Focus();
    }

    private void Say(MessageKind kind, string text)
    {
        _state.Kind = kind;
        _state.Text = text;
    }

    // ---- The receipt ----

    private void ShowReceipt()
    {
        var receipt = _receipt!;
        _vouchers.Clear();
        var page = DrawerParts.Holding(_state);
        page.Children.Add(new StatusPill
        {
            Content = ReceiptWords.Of(receipt.Row.Status),
            Kind = ReceiptWords.KindOf(receipt.Row.Status),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 12),
        });
        var saved = receipt.Saved;
        FormParts.Facts(
            page,
            ("Student", string.Join(", ", new[] { saved.Student.Name, saved.Student.Class }.Where(part => !string.IsNullOrEmpty(part)))),
            ("Admission number", saved.Student.AdmissionNo),
            ("Date", IndianFormat.Date(saved.Date)),
            ("Paid by", string.Join(", ", new[] { CollectFeeView.NameOf(saved.PaidBy), saved.Reference }.Where(part => !string.IsNullOrEmpty(part)))),
            ("Collected by", saved.CollectedBy));
        page.Children.Add(FormParts.Text("What it paid", "SectionTitle", 4));
        string? month = null;

        foreach (var line in saved.Lines)
        {
            if (line.Period != month)
            {
                month = line.Period;
                page.Children.Add(FormParts.Text(month, "TableHeading"));
            }

            page.Children.Add(DrawerParts.Pair(line.Fee, new Money(line.AmountPaise), "Body"));
        }

        var total = DrawerParts.Pair("Total", new Money(saved.TotalPaise), "SectionTitle");
        total.Margin = new Thickness(0, 8, 0, 0);
        page.Children.Add(total);

        if (receipt.Row.Refunded > Money.Zero)
        {
            page.Children.Add(DrawerParts.Pair("Paid back", receipt.Row.Refunded, "Body"));
        }

        page.Children.Add(DrawerParts.Pair("Balance on that day", new Money(saved.BalancePaise), "Label"));
        ShowVouchers(page, receipt.Refunds ?? []);
        page.Children.Add(new Border { Height = 12 });
        page.Children.Add(FormParts.Text("What happened", "SectionTitle", 4));

        DrawerParts.History(page, receipt.History);

        var mayAsk = receipt.Row.Status is ReceiptStatus.Valid or ReceiptStatus.Pending;
        _ask.IsEnabled = receipt.CancelRefusal is null;

        // Nobody but the principal sees Refund (DEC-83).
        var mayRefund = mayAsk && RolePermissions.For(_user.Role, RefundAction.Permission) == Grant.Yes;
        _refund.IsEnabled = receipt.RefundRefusal is null;

        // Why a button is off is said beside it, not only when it is pressed.
        void Why(Button button, string name, string? refusal)
        {
            AutomationProperties.SetHelpText(button, refusal ?? string.Empty);

            if (refusal is not null)
            {
                var why = FormParts.Text(refusal, "Label");
                why.Name = name;
                page.Children.Add(why);
            }
        }

        if (mayAsk)
        {
            Why(_ask, "WhyNot", receipt.CancelRefusal);
        }

        if (mayRefund)
        {
            Why(_refund, "WhyNoRefund", receipt.RefundRefusal);
        }

        _side.Content = page;
        _side.Buttons = null;
        _side.Buttons = DrawerParts.Buttons(mayRefund ? [_refund, _ask, _print] : mayAsk ? [_ask, _print] : [_print]);
    }

    private void ShowVouchers(StackPanel page, IReadOnlyList<SavedRefund> refunds)
    {
        if (refunds.Count == 0)
        {
            return;
        }

        page.Children.Add(new Border { Height = 12 });
        page.Children.Add(FormParts.Text("Refund vouchers", "SectionTitle", 4));

        foreach (var refund in refunds)
        {
            page.Children.Add(DrawerParts.Pair(
                $"{refund.Number}, {IndianFormat.Date(refund.Print.Date)}", new Money(refund.Print.TotalPaise), "Body"));
            Button again = null!;
            again = FormParts.Button("Print voucher again", "QuietButton", async () => await PrintAsync(
                again, "Printing the voucher...", RefundView.Printed, () =>
                    new PrintRefundAction(_parts.Receipts, _parts.Pc, _parts.Paper).RunAsync(_user, refund.Print, duplicate: true)));
            again.Name = "PrintVoucher";
            again.HorizontalAlignment = HorizontalAlignment.Left;
            AutomationProperties.SetName(again, $"Print voucher {refund.Number} again");
            _vouchers.Add(again);
            page.Children.Add(again);
        }
    }

    // ---- Print again ----

    private async Task PrintAsync(Button from, string printing, string done, Func<Task<Result<TestPrint>>> print)
    {
        if (_busy || _receipt is null)
        {
            return;
        }

        Work(true);
        Say(MessageKind.Success, printing);
        string? problem;

        try
        {
            var printed = await print();
            problem = printed.IsSuccess ? printed.Value.Printed ? null : printed.Value.Message : printed.Error!.Message;
        }
        catch (Exception error)
        {
            _parts.Log(error);
            problem = string.Empty;
        }

        Work(false);
        Say(
            problem is null ? MessageKind.Success : MessageKind.Problem,
            problem is null ? done : $"{NotPrinted} {problem}".TrimEnd());
        _state.BringIntoView();
        KeyboardPlace.Return(from, from);
    }

    private void Work(bool on)
    {
        _busy = on;
        _print.IsEnabled = _keep.IsEnabled = _cancel.IsEnabled = _reason.IsEnabled = !on;
        _ask.IsEnabled = !on && _receipt?.CancelRefusal is null;
        _refund.IsEnabled = !on && _receipt?.RefundRefusal is null;
        _vouchers.ForEach(voucher => voucher.IsEnabled = !on);
    }

    // ---- Cancel receipt ----

    private void AskReason()
    {
        if (_busy || _receipt is not { } receipt)
        {
            return;
        }

        _state.Text = string.Empty;
        _reason.Text = string.Empty;
        _reasonField.Error = string.Empty;
        var page = DrawerParts.Holding(_state);
        page.Children.Add(FormParts.Text("Cancel this receipt?", "SectionTitle", 8));
        page.Children.Add(FormParts.Text(
            CancelReceiptAction.Warning(receipt.Row.Total, receipt.AfterLeaving), below: 12));
        ((Panel?)_reasonField.Parent)?.Children.Remove(_reasonField);
        page.Children.Add(_reasonField);
        _side.Content = page;
        ((Panel?)_keep.Parent)?.Children.Clear();
        _side.Buttons = FormParts.Row(_keep, _cancel);
        _reason.UpdateLayout();
        _reason.Focus();
    }

    private void KeepReceipt()
    {
        if (_busy)
        {
            return;
        }

        _state.Text = string.Empty;
        Back(_ask);
    }

    private void Back(Button next)
    {
        _reason.Text = string.Empty;
        ShowReceipt();
        next.UpdateLayout();
        next.Focus();
    }

    private async Task CancelAsync()
    {
        if (_busy || _receipt is not { } receipt)
        {
            return;
        }

        Work(true);
        var cancelled = await new CancelReceiptAction(_parts.Records).RunAsync(_user, receipt.Row.Id, _reason.Text);

        if (!cancelled.IsSuccess)
        {
            Work(false);

            if (cancelled.Error!.Message == CancelReceiptAction.NoReason)
            {
                _reasonField.Error = CancelReceiptAction.NoReason;
            }
            else
            {
                Say(MessageKind.Problem, cancelled.Error.Message);
            }

            KeyboardPlace.Return(_cancel, _reason);
            return;
        }

        var read = await new ReadReceiptAction(_parts.Records).RunAsync(_user, receipt.Row.Id);
        _receipt = read.IsSuccess
            ? read.Value
            : receipt with { Row = cancelled.Value, CancelRefusal = CancelReceiptAction.AlreadyCancelled };
        Work(false);
        Say(MessageKind.Success, CancelReceiptAction.Done(receipt.Row.Total, receipt.AfterLeaving));
        Back(_print);
        Cancelled?.Invoke(this, EventArgs.Empty);
    }
}
