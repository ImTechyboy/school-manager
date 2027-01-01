using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI16_Receipts;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI17_Cheques;

/// <summary>
/// One cheque: what happened to it, and the questions of Cleared and Bounced. Bounced first shows what
/// becomes unpaid again, and the bounce charge.
/// </summary>
public sealed class ChequeDrawer : Grid
{
    public const string Loading = "Loading the cheque...";
    public const string FinesNote = "Late fines are worked out as if this payment was never made.";
    public const string NoWayBack = "A bounced cheque cannot be changed again.";

    private readonly IChequeRecords _records;
    private readonly CurrentUser _user;
    private readonly Drawer _side = new() { Name = "Side" };
    private readonly MessageBar _state = new() { Name = "ChequeState", Margin = new Thickness(0, 0, 0, 12) };
    private readonly TextBox _reason = FormParts.Box(longest: 200);
    private readonly FieldLabel _reasonField;
    private readonly Button _askClear;
    private readonly Button _askBounce;
    private readonly Button _back;
    private readonly Button _clear;
    private readonly Button _bounce;
    private ChequeDetails? _cheque;
    private long _shown;

    /// <summary>The receipt of the cheque the panel is about, while it is open.</summary>
    public long? ShownId => _side.IsOpen ? _shown : null;
    private bool _busy;

    public ChequeDrawer(IChequeRecords records, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(user);
        _records = records;
        _user = user;
        _reason.Name = "BounceReason";
        _reasonField = new FieldLabel { Content = _reason };
        _askClear = Named("AskClear", "Cleared", "SecondButton", () => Ask(ChequeStatus.Cleared));
        _askBounce = Named("AskBounce", "Bounced", "SecondButton", () => Ask(ChequeStatus.Bounced));
        _back = Named("GoBack", "Go back", "SecondButton", GoBack);
        _clear = Named("ClearCheque", "Mark as cleared", "MainButton", async () => await SaveAsync(ChequeStatus.Cleared));
        _bounce = Named("BounceCheque", "Mark as bounced", "DangerButton", async () => await SaveAsync(ChequeStatus.Bounced));
        _askClear.Margin = _back.Margin = new Thickness(0, 0, 8, 0);
        _reason.TextChanged += (_, _) =>
        {
            _reasonField.Error = string.Empty;
            _side.HasChanges = _reason.Text.Length > 0;
        };
        Children.Add(_side);
    }

    internal Drawer Panel => _side;

    /// <summary>A cheque was marked, and the drawer is closed. The words say what was done.</summary>
    public event EventHandler<string>? Changed;

    public bool IsOpen => _side.IsOpen;

    /// <summary>Nothing is being read or saved.</summary>
    public bool IsReady => !_busy && (!IsOpen || _cheque is not null || _state.Text.Length > 0);

    /// <summary>Asks "Leave without saving?". Replaced only by checks.</summary>
    public Func<Window?, bool> AskToLeave
    {
        get => _side.AskToLeave;
        set => _side.AskToLeave = value;
    }

    /// <param name="ask">The button that was pressed in the row, or null for the row itself.</param>
    public async Task OpenAsync(ChequeRow row, ChequeStatus? ask = null)
    {
        ArgumentNullException.ThrowIfNull(row);

        // A reason that is half typed belongs to the cheque it was typed for.
        if (_busy || !_side.RequestClose())
        {
            return;
        }

        _shown = row.ReceiptId;
        _cheque = null;
        _state.Text = string.Empty;
        _reason.Text = string.Empty;
        _side.Title = ChequeWords.NameOf(row);
        _side.Content = FormParts.Text(Loading);
        _side.Buttons = null;
        _side.IsOpen = true;
        var read = await new ReadChequeAction(_records).RunAsync(_user, row.ReceiptId);

        // Another row may have been pressed meanwhile.
        if (_shown != row.ReceiptId || !_side.IsOpen)
        {
            return;
        }

        if (!read.IsSuccess)
        {
            Problem(read.Error!.Message);
            _side.Content = DrawerParts.Holding(_state);
            return;
        }

        _cheque = read.Value;

        // Somebody else may have changed it since the list was read. Then the cheque itself says so.
        if (ask is { } status && Refusal(status) is null)
        {
            Ask(status);
            return;
        }

        ShowCheque();

        if (ask is { } refused)
        {
            Problem(Refusal(refused)!);
        }

        Focus(_askClear.IsVisible && _askClear.IsEnabled ? _askClear : _askBounce);
    }

    private static Button Named(string name, string text, string style, Action click)
    {
        var button = FormParts.Button(text, style, click);
        button.Name = name;
        return button;
    }

    private static void Focus(Control next)
    {
        next.UpdateLayout();
        next.Focus();
    }

    private void Problem(string text)
    {
        _state.Kind = MessageKind.Problem;
        _state.Text = text;
    }

    private string? Refusal(ChequeStatus status) =>
        status == ChequeStatus.Cleared ? _cheque!.ClearRefusal : _cheque!.BounceRefusal;

    // ---- The cheque ----

    private void ShowCheque()
    {
        var cheque = _cheque!;
        var page = DrawerParts.Holding(_state);
        page.Children.Add(new StatusPill
        {
            Content = cheque.Row.Status.ToString(),
            Kind = ChequeWords.KindOf(cheque.Row.Status),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 12),
        });
        FormParts.Facts(
            page,
            ("Student", cheque.Row.Student),
            ("Amount", IndianFormat.Rupees(cheque.Row.Amount)),
            ("Receipt", cheque.Row.ReceiptNumber),
            ("Received on", IndianFormat.Date(cheque.Row.ReceivedOn)),
            ("Days waiting", cheque.Row.DaysWaiting?.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        page.Children.Add(FormParts.Text("What happened", "SectionTitle", 4));
        DrawerParts.History(page, cheque.History);
        var open = cheque.Row.Status is ChequeStatus.Pending or ChequeStatus.Cleared;

        // Why a button is missing is said, unless the pill says it already.
        if (open && cheque.BounceRefusal is { } refusal)
        {
            var why = FormParts.Text(refusal, "Label");
            why.Name = "WhyNot";
            page.Children.Add(why);
        }

        _side.Content = page;
        _side.Buttons = DrawerParts.Buttons(
            [.. new[] { (_askClear, cheque.ClearRefusal), (_askBounce, cheque.BounceRefusal) }
                .Where(button => button.Item2 is null).Select(button => button.Item1)]);
    }

    // ---- The two questions ----

    private void Ask(ChequeStatus status)
    {
        if (_busy || _cheque is not { } cheque)
        {
            return;
        }

        _state.Text = string.Empty;
        _reason.Text = string.Empty;
        _reasonField.Error = string.Empty;
        var page = DrawerParts.Holding(_state);
        _side.Content = page;

        if (status == ChequeStatus.Cleared)
        {
            page.Children.Add(FormParts.Text("Did the bank pay this cheque?", "SectionTitle", 8));
            Facts(page, cheque);
            page.Children.Add(FormParts.Text(
                "After this, only the principal can mark it as bounced.", "Label"));
            _side.Buttons = DrawerParts.Buttons(_back, _clear);
            Focus(_clear);
            return;
        }

        page.Children.Add(FormParts.Text("Did the bank return this cheque?", "SectionTitle", 8));
        Facts(page, cheque);
        _reasonField.Label = cheque.Row.Status == ChequeStatus.Cleared ? "Reason" : "Reason (optional)";
        ((Panel?)_reasonField.Parent)?.Children.Remove(_reasonField);
        page.Children.Add(_reasonField);
        page.Children.Add(new Border { Height = 12 });

        // Below the reason: the box with the keyboard is always in view, and a long list must not be scrolled away.
        Reopening(page, cheque);
        _side.Buttons = DrawerParts.Buttons(_back, _bounce);
        Focus(_reason);
    }

    // The number of the cheque comes first: it is what the bank's paper shows, and two cheques of one student can be of the same amount (BUG-780).
    private static void Facts(Panel page, ChequeDetails cheque) => page.Children.Add(FormParts.Text(
        $"{ChequeWords.NameOf(cheque.Row)}, {IndianFormat.Rupees(cheque.Row.Amount)} from {cheque.Row.Student}, receipt {cheque.Row.ReceiptNumber}", below: 12));

    private static void Reopening(Panel page, ChequeDetails cheque)
    {
        void List(string heading, IEnumerable<ReopenedFee> fees)
        {
            var any = false;

            foreach (var fee in fees)
            {
                if (!any)
                {
                    page.Children.Add(FormParts.Text(heading, "SectionTitle", 4));
                    any = true;
                }

                // The name of a late fine's period is its due date already.
                page.Children.Add(DrawerParts.Pair(
                    fee.IsFine ? $"{fee.Fee}, {fee.Period}" : $"{fee.Fee}, {fee.Period}, due {IndianFormat.Date(fee.DueOn)}",
                    fee.Amount, "Body"));
            }

            if (any)
            {
                page.Children.Add(new Border { Height = 12 });
            }
        }

        List("Unpaid again", cheque.Fees.Where(fee => !fee.EndsWithLeaving));
        List("Not owed, because the student left", cheque.Fees.Where(fee => fee.EndsWithLeaving));

        if (cheque.BounceCharge > Money.Zero)
        {
            page.Children.Add(FormParts.Text("Added today", "SectionTitle", 4));
            page.Children.Add(DrawerParts.Pair("Bounce charge", cheque.BounceCharge, "Body"));
            page.Children.Add(new Border { Height = 12 });
        }

        page.Children.Add(FormParts.Text($"{FinesNote} {NoWayBack}", "Label"));
    }

    private void GoBack()
    {
        if (_busy)
        {
            return;
        }

        var was = _bounce.IsVisible ? _askBounce : _askClear;
        _state.Text = string.Empty;
        _reason.Text = string.Empty;
        ShowCheque();
        Focus(was);
    }

    private void Work(bool on)
    {
        _busy = on;
        _back.IsEnabled = _clear.IsEnabled = _bounce.IsEnabled = _reason.IsEnabled = !on;
    }

    private async Task SaveAsync(ChequeStatus status)
    {
        if (_busy || _cheque is not { } cheque)
        {
            return;
        }

        Work(true);
        _state.Text = string.Empty;
        var id = cheque.Row.ReceiptId;
        var saved = status == ChequeStatus.Cleared
            ? await new ClearChequeAction(_records).RunAsync(_user, id)
            : await new BounceChequeAction(_records).RunAsync(_user, id, _reason.Text);
        Work(false);

        if (saved.IsSuccess)
        {
            _side.HasChanges = false;
            _side.IsOpen = false;
            Changed?.Invoke(this, Done(cheque, status));
            return;
        }

        if (saved.Error!.Message == ChequeRules.NoReason)
        {
            _reasonField.Error = ChequeRules.NoReason;
        }
        else
        {
            Problem(saved.Error.Message);
            _state.BringIntoView();
        }

        KeyboardPlace.Return(
            status == ChequeStatus.Cleared ? _clear : _bounce, status == ChequeStatus.Cleared ? _clear : _reason);
    }

    private static string Done(ChequeDetails cheque, ChequeStatus status)
    {
        if (status == ChequeStatus.Cleared)
        {
            return $"{ChequeWords.NameOf(cheque.Row)} is cleared.";
        }

        var again = cheque.Fees.Where(fee => !fee.EndsWithLeaving).Aggregate(Money.Zero, (sum, fee) => sum + fee.Amount);
        return again == Money.Zero
            ? $"{ChequeWords.NameOf(cheque.Row)} bounced."
            : $"{ChequeWords.NameOf(cheque.Row)} bounced. {IndianFormat.Rupees(again)} is unpaid again.";
    }
}
