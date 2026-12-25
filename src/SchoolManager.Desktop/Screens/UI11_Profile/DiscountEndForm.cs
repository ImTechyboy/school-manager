using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI10_Students;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;

namespace SchoolManager.Desktop.Screens.UI11_Profile;

/// <summary>
/// End discount, or Cancel discount for one given by mistake (DEC-67). It shows what the student will
/// owe before anything is saved.
/// </summary>
public sealed class DiscountEndForm : StudentForm
{
    private readonly StudentParts _parts;
    private readonly CurrentUser _user;
    private readonly GivenDiscount _discount;
    private readonly bool _cancel;
    private readonly StackPanel _owes = new() { Margin = new Thickness(0, 0, 0, 12) };
    private readonly TextBox _reason = FormParts.Box(longest: 200);
    private readonly FieldLabel _reasonField;
    private string _done = string.Empty;

    public DiscountEndForm(StudentParts parts, CurrentUser user, GivenDiscount discount, bool cancel)
        : base(cancel ? "Cancel discount" : "End discount", cancel ? "Cancel discount" : "End discount")
    {
        ArgumentNullException.ThrowIfNull(discount);
        _parts = parts;
        _user = user;
        _discount = discount;
        _cancel = cancel;
        _reason.Name = "EndReason";
        Fields.Children.Add(FormParts.Text(Describe(discount), below: 8));
        Fields.Children.Add(FormParts.Text(
            cancel
                ? "For a discount given by mistake. It is taken off every fee that is not fully paid, also those already billed. Fully paid fees stay as they are."
                : "It stops for fees not billed yet. Fees already billed keep the discount.",
            "Label", 12));
        Fields.Children.Add(_owes);
        _reasonField = Add("Reason", _reason, () => Missing(_reason.Text, AddDiscountAction.NoReason));
        Opened();
        Loaded += OnLoaded;
    }

    public override string DoneText => _done;

    /// <summary>"Tuition: 10% off each fee, April 2026 to March 2027"</summary>
    public static string Describe(GivenDiscount discount)
    {
        ArgumentNullException.ThrowIfNull(discount);
        var off = discount.BasisPoints is { } points ? $"{PercentText.Write(points)}%" : IndianFormat.Rupees(discount.Amount ?? Money.Zero);

        if (discount.IsPreviousDues)
        {
            return $"{discount.FeeType}: {off} off";
        }

        var (from, to) = (Month(discount.From), Month(discount.To));
        return $"{discount.FeeType}: {off} off each fee, {(from == to ? from : $"{from} to {to}")}";
    }

    public override async Task<Result> SaveAsync()
    {
        var ended = _cancel
            ? await new CancelDiscountAction(_parts.Discounts).RunAsync(_user, _discount.Id, _reason.Text)
            : await new EndDiscountAction(_parts.Discounts).RunAsync(_user, _discount.Id, _reason.Text);

        if (ended.IsSuccess)
        {
            _done = $"The discount was {(_cancel ? "cancelled" : "ended")}. The student now owes {IndianFormat.Rupees(ended.Value.OwesAfter)}.";
        }

        return ended;
    }

    // Any other refusal means that somebody else ended it, or the fees were paid, since the page was read.
    public override bool MeansOld(string message) => message != AddDiscountAction.NoReason;

    protected override string Snapshot() => _reason.Text;

    protected override FieldLabel? FieldFor(string message) => message == AddDiscountAction.NoReason ? _reasonField : null;

    private static string Month(DateOnly day) => day.ToString("MMMM yyyy", CultureInfo.InvariantCulture);

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        var worked = _cancel
            ? await new CancelDiscountAction(_parts.Discounts).PreviewAsync(_user, _discount.Id)
            : await new EndDiscountAction(_parts.Discounts).PreviewAsync(_user, _discount.Id);

        if (!worked.IsSuccess)
        {
            Refuse(worked.Error!.Message);
            IsOld = MeansOld(worked.Error.Message);
            return;
        }

        var end = worked.Value;
        _owes.Children.Add(FormParts.Text($"Owes now: {IndianFormat.Rupees(end.OwesBefore)}"));
        _owes.Children.Add(FormParts.Text($"Will owe: {IndianFormat.Rupees(end.OwesAfter)}", "SectionTitle", 4));
        _owes.Children.Add(FormParts.Text(
            end.Fees.Count == 0 ? "No fee changes. Only later fees no longer get the discount."
            : $"{IndianFormat.Count(end.Fees.Count)} {(end.Fees.Count == 1 ? "fee changes" : "fees change")}. Fees of later months are counted too.",
            "Label"));
    }
}
