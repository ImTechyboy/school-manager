using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI14_CollectFee;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI16_Receipts;

/// <summary>
/// One receipt: its exact lines, what happened to it, Print again, and Cancel receipt, which asks for a
/// reason in the same place.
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
    private readonly Button _keep;
    private readonly Button _cancel;
    private ReceiptDetails? _receipt;
    private long _shown;
    private bool _busy;

    public ReceiptDrawer(ReceiptParts parts, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(user);
        _parts = parts;
        _user = user;
        _reason.Name = "CancelReason";
        _reasonField = new FieldLabel { Label = "Reason", Content = _reason };
        _print = FormParts.Button("Print again", "MainButton", async () => await PrintAsync());
        _print.Name = "PrintAgain";
        _ask = FormParts.Button("Cancel receipt", "SecondButton", AskReason);
        _ask.Name = "AskCancel";
        _keep = FormParts.Button("Keep receipt", "SecondButton", KeepReceipt);
        _keep.Name = "KeepReceipt";
        _cancel = FormParts.Button("Cancel receipt", "DangerButton", async () => await CancelAsync());
        _cancel.Name = "CancelReceipt";
        _ask.Margin = _keep.Margin = new Thickness(0, 0, 8, 0);
        _reason.TextChanged += (_, _) =>
        {
            _reasonField.Error = string.Empty;
            _side.HasChanges = _reason.Text.Length > 0;
        };
        Children.Add(_side);
    }

    /// <summary>A receipt was cancelled, so the list has to be read again.</summary>
    public event EventHandler? Cancelled;

    public bool IsOpen => _side.IsOpen;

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
        page.Children.Add(new Border { Height = 12 });
        page.Children.Add(FormParts.Text("What happened", "SectionTitle", 4));

        DrawerParts.History(page, receipt.History);

        var mayAsk = receipt.Row.Status is ReceiptStatus.Valid or ReceiptStatus.Pending;
        _ask.IsEnabled = receipt.CancelRefusal is null;

        // Why the button is off is said beside it, not only when it is pressed.
        if (mayAsk && receipt.CancelRefusal is { } refusal)
        {
            var why = FormParts.Text(refusal, "Label");
            why.Name = "WhyNot";
            page.Children.Add(why);
            AutomationProperties.SetHelpText(_ask, refusal);
        }

        _side.Content = page;
        _side.Buttons = null;
        ((Panel?)_ask.Parent)?.Children.Clear();
        ((Panel?)_print.Parent)?.Children.Clear();
        _side.Buttons = mayAsk ? FormParts.Row(_ask, _print) : FormParts.Row(_print);
    }

    // ---- Print again ----

    private async Task PrintAsync()
    {
        if (_busy || _receipt is not { } receipt)
        {
            return;
        }

        Work(true);
        Say(MessageKind.Success, "Printing the receipt...");
        string? problem;

        try
        {
            var printed = await new PrintReceiptAction(_parts.Receipts, _parts.Pc, _parts.Paper).RunAsync(
                _user, receipt.Saved, duplicate: true, status: receipt.Row.Status);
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
            problem is null ? CollectFeeView.Printed : $"{NotPrinted} {problem}".TrimEnd());
        _state.BringIntoView();
        KeyboardPlace.Return(_print, _print);
    }

    private void Work(bool on)
    {
        _busy = on;
        _print.IsEnabled = _keep.IsEnabled = _cancel.IsEnabled = _reason.IsEnabled = !on;
        _ask.IsEnabled = !on && _receipt?.CancelRefusal is null;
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
