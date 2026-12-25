using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.Fees;

/// <summary>One fee of a student that still has something to pay.</summary>
/// <param name="Month">The first day of the month the fee is for.</param>
public sealed record OpenFee(DateOnly Month, string Label, Money Left);

/// <param name="IsPreviousDues">There is only one amount, so no months are chosen.</param>
public sealed record DiscountFeeType(long Id, string Name, bool IsPreviousDues, IReadOnlyList<OpenFee> Fees);

/// <summary>The accountants' limit for one student in one school year (RULE-03).</summary>
public sealed record LimitUse(Money Used, Money Limit)
{
    /// <summary>The refusal after which a screen opens the principal's approval box.</summary>
    public const string NeedsPrincipal = "This is above the accountants' limit for this student. The principal has to approve it.";
}

/// <summary>What the drawer of UI-19 needs.</summary>
public sealed record DiscountForm(string StudentName, IReadOnlyList<DiscountFeeType> Types, LimitUse Limit);

/// <param name="BasisPoints">Null for a rupee discount.</param>
/// <param name="Amount">For each fee. Null for a percentage.</param>
/// <param name="From">Any day in the first month.</param>
/// <param name="To">Any day in the last month.</param>
public sealed record NewDiscount(
    long StudentId, long FeeTypeId, int? BasisPoints, Money? Amount, DateOnly From, DateOnly To, string Reason);

/// <summary>One fee before and after the discount.</summary>
public sealed record DiscountLine(string Label, DateOnly DueOn, Money Before, Money After);

/// <summary>What a discount does.</summary>
/// <param name="Saved">False for a preview, and when a principal has to approve first.</param>
/// <param name="Given">What the discount takes off all the fees together, before GST.</param>
/// <param name="Limit">The limit as it was before this discount, in the school year of the fees.</param>
public sealed record DiscountResult(
    bool Saved, bool NeedsPrincipal, IReadOnlyList<DiscountLine> Fees, Money Given, LimitUse Limit);

public interface IDiscountStore
{
    Result<DiscountForm> Read(long studentId);

    /// <param name="save">False only works it out.</param>
    Result<DiscountResult> Give(NewDiscount discount, CurrentUser user, Approval? approval, bool save);

    /// <summary>Every manual discount of the student, the newest first.</summary>
    Result<IReadOnlyList<GivenDiscount>> List(long studentId);

    /// <param name="cancel">Also takes it off billed fees that were not paid off since.</param>
    /// <param name="save">False only works it out.</param>
    Result<DiscountEnd> End(long discountId, bool cancel, string reason, CurrentUser user, bool save);
}

/// <summary>The student's open fees and the limit, for the drawer of UI-19.</summary>
public sealed class ReadDiscountFormAction(IDiscountStore store) : IAction
{
    public static Permission Permission => new(Area.Discounts, Verb.Create);

    public Task<Result<DiscountForm>> RunAsync(CurrentUser user, long studentId) =>
        FeeSetupAccess.IfAllowedAsync(user, Permission, () => store.Read(studentId));
}

/// <summary>
/// A manual discount for one student (RULE-02, RULE-03). An accountant gives up to the school's limit.
/// Above it, nothing is saved until a principal approves.
/// </summary>
public sealed class AddDiscountAction(IDiscountStore store) : IAction
{
    public const string NoReason = "Enter the reason.";
    public const string NoFeeType = "Choose a fee type.";
    public const string WrongPercent = "Enter a percentage from 0.01 to 100, like 20 or 12.5.";
    public const string WrongMonths = "The last month cannot be before the first month.";

    public static Permission Permission => new(Area.Discounts, Verb.Create);

    /// <param name="approval">From the principal's approval box, when the limit was not enough.</param>
    public Task<Result<DiscountResult>> RunAsync(CurrentUser user, NewDiscount discount, Approval? approval = null) =>
        GiveAsync(user, discount, approval, save: true);

    /// <summary>What it would do, without saving. The reason may still be empty.</summary>
    public Task<Result<DiscountResult>> PreviewAsync(CurrentUser user, NewDiscount discount) =>
        GiveAsync(user, discount, null, save: false);

    private Task<Result<DiscountResult>> GiveAsync(CurrentUser user, NewDiscount discount, Approval? approval, bool save)
    {
        ArgumentNullException.ThrowIfNull(discount);

        var clean = discount with { Reason = TextCleaner.Clean(discount.Reason) };
        var wrong = clean.FeeTypeId <= 0 ? NoFeeType
            : (clean.BasisPoints is null) == (clean.Amount is null) || clean.BasisPoints is < 1 or > PercentText.Whole ? WrongPercent
            : clean.Amount is { } amount && (amount <= Money.Zero || amount.Paise % Money.PaisePerRupee != 0) ? IndianFormat.WholeRupeesMessage
            : clean.To < clean.From ? WrongMonths
            : save && clean.Reason.Length == 0 ? NoReason
            : approval is { By.Role: not Role.Principal } ? PrincipalApproval.NotPrincipal
            : null;

        return FeeSetupAccess.IfAllowedAsync(user, Permission, () => wrong is null
            ? store.Give(clean, user, approval, save)
            : FeeSetupAccess.Wrong<DiscountResult>(wrong));
    }
}
