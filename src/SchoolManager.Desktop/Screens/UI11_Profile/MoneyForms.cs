using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI10_Students;
using SchoolManager.Domain.Amounts;
using System.Windows;
using System.Windows.Controls;

namespace SchoolManager.Desktop.Screens.UI11_Profile;

/// <summary>The principal enters or corrects the previous dues (RULE-26, DEC-102).</summary>
public sealed class PreviousDuesForm : StudentForm
{
    private readonly StudentParts _parts;
    private readonly CurrentUser _user;
    private readonly long _studentId;
    private readonly Money _shown;
    private readonly MoneyBox _amount = AmountBox("PreviousAmount");

    public PreviousDuesForm(StudentParts parts, CurrentUser user, StudentProfile student)
        : base("Previous dues", "Save")
    {
        ArgumentNullException.ThrowIfNull(student);
        _parts = parts;
        _user = user;
        _studentId = student.Id;
        _shown = student.Money!.Previous.Amount;
        _amount.Amount = _shown == Money.Zero ? null : _shown;
        Fields.Children.Add(FormParts.Text(
            "Everything still owed from before the school's fees started, as one amount. Enter 0 to remove it.", below: 12));
        Add("Amount", _amount, () => _amount.Check() && _amount.Amount is not null ? null : IndianFormat.WholeRupeesMessage);
        Opened();
    }

    public override string DoneText => "The previous dues were saved.";

    public override Task<Result> SaveAsync() =>
        new PreviousDuesAction(_parts.Charges).RunAsync(_user, _studentId, _amount.Amount!.Value, _shown);

    public override bool MeansOld(string message) =>
        message == PreviousDuesAction.AlreadyPaid || base.MeansOld(message);

    protected override string Snapshot() => _amount.Amount?.Paise.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? _amount.Text;

    internal static MoneyBox AmountBox(string name)
    {
        var box = new MoneyBox { Name = name, MaxLength = 15 };
        box.SetResourceReference(FrameworkElement.StyleProperty, "InputBox");
        return box;
    }
}

/// <summary>Takes off all or part of the late fine of one due date (RULE-03, DEC-102).</summary>
public sealed class RemoveFineForm : StudentForm
{
    private readonly StudentParts _parts;
    private readonly CurrentUser _user;
    private readonly long _studentId;
    private readonly StudentFeeLine _fine;
    private readonly Func<Approval?> _askPrincipal;
    private readonly MoneyBox _amount = PreviousDuesForm.AmountBox("FineAmount");
    private readonly TextBox _reason = FormParts.Box(longest: 200);
    private readonly FieldLabel _amountField;
    private readonly FieldLabel _reasonField;

    public const string StillGrows = "The fee is still unpaid, so the fine starts to grow again tomorrow.";

    /// <param name="askPrincipal">Shows the principal's approval box, for a fine above the limit.</param>
    public RemoveFineForm(
        StudentParts parts, CurrentUser user, StudentProfile student, StudentFeeLine fine, Func<Approval?> askPrincipal)
        : base("Remove late fine", "Remove fine")
    {
        ArgumentNullException.ThrowIfNull(student);
        ArgumentNullException.ThrowIfNull(fine);
        _parts = parts;
        _user = user;
        _studentId = student.Id;
        _fine = fine;
        _askPrincipal = askPrincipal;
        _reason.Name = "FineReason";
        Fields.Children.Add(FormParts.Text(
            $"Late fine due on {IndianFormat.Date(fine.DueOn)}: {IndianFormat.Rupees(fine.Unpaid)} unpaid.", below: 12));

        // RULE-25: removing it does not stop it, and the principal would think the app is wrong (BUG-230).
        if (fine.GrowsTomorrow)
        {
            Fields.Children.Add(FormParts.Text(StillGrows, "Label", 12));
        }
        _amountField = Add(
            "Amount to remove", _amount,
            () => _amount.Check() && _amount.Amount > Money.Zero ? null : RemoveFineAction.NoAmount);
        _reasonField = Add("Reason", _reason, () => Missing(_reason.Text, RemoveFineAction.NoReason));
        Opened();
    }

    public override string DoneText => $"{IndianFormat.Rupees(_amount.Amount ?? Money.Zero)} of the late fine was removed.";

    public override async Task<Result> SaveAsync()
    {
        var action = new RemoveFineAction(_parts.Fines);
        var amount = _amount.Amount!.Value;
        var removed = await action.RunAsync(_user, _studentId, _fine.DueOn, amount, _reason.Text);

        if (removed.Error?.Message == LimitUse.NeedsPrincipal && _askPrincipal() is { } approval)
        {
            removed = await action.RunAsync(_user, _studentId, _fine.DueOn, amount, _reason.Text, approval);
        }

        return removed;
    }

    public override bool MeansOld(string message) =>
        message is RemoveFineAction.NoFine or RemoveFineAction.TooMuch || base.MeansOld(message);

    protected override string Snapshot() => $"{_amount.Text}|{_reason.Text}";

    protected override FieldLabel? FieldFor(string message) => message switch
    {
        RemoveFineAction.NoAmount or RemoveFineAction.TooMuch => _amountField,
        RemoveFineAction.NoReason => _reasonField,
        _ => null,
    };
}
