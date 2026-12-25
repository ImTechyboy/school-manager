using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.Fees;

public enum FeeKind
{
    Regular,
    Transport,
    PreviousDues,
    LateFine,
    BounceCharge,
}

/// <summary>One fee type (TBL-25).</summary>
/// <param name="Id">Null for one that is not saved yet.</param>
/// <param name="GstBasisPoints">100 are 1 percent.</param>
/// <param name="Used">False if the school has hidden it.</param>
public sealed record FeeType(
    long? Id, string Name, string? HindiName, FeeKind Kind, int GstBasisPoints, bool SiblingDiscount, bool Used,
    long Version = 0)
{
    /// <summary>The app's own three fee types keep their place and their name.</summary>
    public bool CanChange => Kind is FeeKind.Regular or FeeKind.Transport;
}

/// <summary>What a class, or one stream of it, pays for one fee type in the current school year.</summary>
public readonly record struct FeePlanKey(long ClassId, long? StreamId, long FeeTypeId);

/// <param name="Amount">For each due date.</param>
/// <param name="Version">0 for a plan that is not saved yet.</param>
public sealed record FeePlan(FeePlanKey Key, FeeTiming Timing, bool NewStudentsOnly, Money Amount, long Version = 0);

/// <summary>One row of the grid: a class, or one stream of a class.</summary>
public sealed record FeeClass(long ClassId, long? StreamId, string Name);

/// <summary>The "Class amounts" grid of UI-20.</summary>
public sealed record FeeAmounts(
    string Year, IReadOnlyList<FeeClass> Classes, IReadOnlyList<FeeType> Types, IReadOnlyList<FeePlan> Plans);

/// <summary>Everything the grid holds when Save is pressed. A plan that is left out is removed.</summary>
/// <param name="Read">The plans as the page read them. If one has changed since, nothing is saved (DEC-47).</param>
public sealed record FeeAmountChanges(IReadOnlyList<FeePlan> Plans, IReadOnlyList<FeePlan> Read);

/// <param name="SecondChild">Basis points off for the 2nd child.</param>
/// <param name="LaterChildren">Basis points off for the 3rd child and every later one.</param>
/// <param name="Versions">The version of each saved row, by the child's position.</param>
public sealed record SiblingDiscount(
    int SecondChild, int LaterChildren, SiblingLeaves OlderChildLeaves, IReadOnlyDictionary<int, long> Versions);

/// <param name="Maximum">Zero means no maximum.</param>
public sealed record LateFineSettings(FineType Type, Money Amount, int GraceDays, Money Maximum);

/// <summary>"Other rules" on UI-20 (DEC-53).</summary>
/// <param name="AccountantLimit">For each student in each school year (RULE-03).</param>
/// <param name="BounceCharge">Zero means none (RULE-04).</param>
public sealed record OtherFeeRules(MidYearJoiner MidYearJoiner, Money AccountantLimit, Money BounceCharge);

/// <summary>What Save did.</summary>
/// <param name="Saved">False when the user has to agree first: nothing has been saved yet.</param>
/// <param name="Unbilled">How many fees the change affects that are not billed yet (RULE-24).</param>
/// <param name="Made">How many new fees it makes for students already in the class (DEC-61).</param>
public sealed record FeeSave(bool Saved, long Unbilled, long Made = 0)
{
    /// <summary>What the user agrees to. Above zero, the user is asked.</summary>
    public long Affected => Unbilled + Made;

    public string Question => (Unbilled, Made) switch
    {
        (0, > 0) => $"This makes {Fees(Made, "new")}.",
        (_, 0) => $"This changes {Fees(Unbilled, "unbilled")}. Billed fees stay the same.",
        _ => $"This changes {Fees(Unbilled, "unbilled")}. Billed fees stay the same. It also makes {Fees(Made, "new")}.",
    };

    private static string Fees(long count, string kind) =>
        $"{IndianFormat.Count(count)} {kind} {(count == 1 ? "fee" : "fees")}";
}

public interface IFeeSetupStore
{
    /// <summary>In priority order, with the hidden ones.</summary>
    Result<IReadOnlyList<FeeType>> ReadTypes();

    /// <param name="types">Those the school can change, in their new order.</param>
    /// <param name="agreedTo">The <see cref="FeeSave.Affected"/> that the user has agreed to, or null.</param>
    Result<FeeSave> SaveTypes(IReadOnlyList<FeeType> types, long? agreedTo, CurrentUser user);

    Result<FeeAmounts> ReadAmounts();

    /// <summary>The plans of the school year before the current one. Empty if there is none.</summary>
    Result<IReadOnlyList<FeePlan>> ReadLastYear();

    Result<FeeSave> SaveAmounts(FeeAmountChanges changes, long? agreedTo, CurrentUser user);

    Result<SiblingDiscount> ReadSiblingDiscount();

    Result<FeeSave> SaveSiblingDiscount(SiblingDiscount discount, long? agreedTo, CurrentUser user);
}

/// <summary>The principal changes fee setup, and the accountant only sees it (ARCHITECTURE.md section 8).</summary>
internal static class FeeSetupAccess
{
    public static readonly Permission View = new(Area.FeeSetup, Verb.View);
    public static readonly Permission Edit = new(Area.FeeSetup, Verb.Edit);

    public static async Task<Result<T>> IfAllowedAsync<T>(CurrentUser user, Permission permission, Func<Result<T>> work)
    {
        var allowed = RolePermissions.Check(user, permission);

        return allowed.IsSuccess ? await Task.Run(work) : Result.Failure<T>(allowed.Error!);
    }

    public static Result<bool> Done(Result saved) =>
        saved.IsSuccess ? Result.Success(true) : Result.Failure<bool>(saved.Error!);

    public static Result<T> Wrong<T>(string message) => Result.Failure<T>(new AppError(AppErrorKind.Input, message));
}

public sealed class ReadFeeTypesAction(IFeeSetupStore store) : IAction
{
    public static Permission Permission => FeeSetupAccess.View;

    public Task<Result<IReadOnlyList<FeeType>>> RunAsync(CurrentUser user) =>
        FeeSetupAccess.IfAllowedAsync(user, Permission, store.ReadTypes);
}

public sealed class SaveFeeTypesAction(IFeeSetupStore store) : IAction
{
    public const string WrongPercent = "Enter a percentage from 0 to 100, like 18 or 12.5.";

    public static Permission Permission => FeeSetupAccess.Edit;

    public Task<Result<FeeSave>> RunAsync(CurrentUser user, IReadOnlyList<FeeType> types, long? agreedTo = null)
    {
        ArgumentNullException.ThrowIfNull(types);

        return FeeSetupAccess.IfAllowedAsync(user, Permission, () =>
        {
            // Spaces, invisible characters and Hindi forms, as RULE-44 asks.
            var clean = types.Select(type => type with
            {
                Name = TextCleaner.Clean(type.Name),
                HindiName = TextCleaner.Clean(type.HindiName ?? string.Empty) is { Length: > 0 } hindi ? hindi : null,
            }).ToList();

            if (clean.Any(type => type.Name.Length == 0))
            {
                return FeeSetupAccess.Wrong<FeeSave>("Enter the fee type's name.");
            }

            return clean.Any(type => type.GstBasisPoints is < 0 or > PercentText.Whole)
                ? FeeSetupAccess.Wrong<FeeSave>(WrongPercent)
                : store.SaveTypes(clean, agreedTo, user);
        });
    }
}

public sealed class ReadFeeAmountsAction(IFeeSetupStore store) : IAction
{
    public static Permission Permission => FeeSetupAccess.View;

    public Task<Result<FeeAmounts>> RunAsync(CurrentUser user) =>
        FeeSetupAccess.IfAllowedAsync(user, Permission, store.ReadAmounts);
}

/// <summary>For "Copy from last year". It only reads: the copy is saved with Save.</summary>
public sealed class ReadLastYearAmountsAction(IFeeSetupStore store) : IAction
{
    public const string Nothing = "There are no amounts from last year to copy.";

    public static Permission Permission => FeeSetupAccess.View;

    public Task<Result<IReadOnlyList<FeePlan>>> RunAsync(CurrentUser user) =>
        FeeSetupAccess.IfAllowedAsync(user, Permission, () =>
        {
            var read = store.ReadLastYear();

            return read is { IsSuccess: true, Value.Count: 0 }
                ? Result.Failure<IReadOnlyList<FeePlan>>(new AppError(AppErrorKind.Rule, Nothing))
                : read;
        });
}

public sealed class SaveFeeAmountsAction(IFeeSetupStore store) : IAction
{
    public const string WrongAmount = "Enter whole rupees above zero, or leave the box empty.";
    public const string WrongDay = "The due day must be from 1 to 31.";
    public const string OneTiming = "Each fee type has one due day, and one choice of how often and who pays, for all classes.";

    public static Permission Permission => FeeSetupAccess.Edit;

    public Task<Result<FeeSave>> RunAsync(CurrentUser user, FeeAmountChanges changes, long? agreedTo = null)
    {
        ArgumentNullException.ThrowIfNull(changes);

        return FeeSetupAccess.IfAllowedAsync(user, Permission, () =>
        {
            if (changes.Plans.Any(plan => plan.Amount <= Money.Zero || plan.Amount.Paise % Money.PaisePerRupee != 0))
            {
                return FeeSetupAccess.Wrong<FeeSave>(WrongAmount);
            }

            if (changes.Plans.Any(plan => plan.Timing.DueDay is < 1 or > FeeSchedule.LastDueDay))
            {
                return FeeSetupAccess.Wrong<FeeSave>(WrongDay);
            }

            // Only the amount differs by class (DEC-53).
            return changes.Plans.GroupBy(plan => plan.Key.FeeTypeId)
                    .Any(plans => plans.DistinctBy(plan => (plan.Timing, plan.NewStudentsOnly)).Count() > 1)
                ? FeeSetupAccess.Wrong<FeeSave>(OneTiming)
                : store.SaveAmounts(changes, agreedTo, user);
        });
    }
}

public sealed class ReadSiblingDiscountAction(IFeeSetupStore store) : IAction
{
    public static Permission Permission => FeeSetupAccess.View;

    public Task<Result<SiblingDiscount>> RunAsync(CurrentUser user) =>
        FeeSetupAccess.IfAllowedAsync(user, Permission, store.ReadSiblingDiscount);
}

public sealed class SaveSiblingDiscountAction(IFeeSetupStore store) : IAction
{
    public static Permission Permission => FeeSetupAccess.Edit;

    public Task<Result<FeeSave>> RunAsync(CurrentUser user, SiblingDiscount discount, long? agreedTo = null)
    {
        ArgumentNullException.ThrowIfNull(discount);

        return FeeSetupAccess.IfAllowedAsync(user, Permission, () =>
            discount.SecondChild is < 0 or > PercentText.Whole || discount.LaterChildren is < 0 or > PercentText.Whole
                ? FeeSetupAccess.Wrong<FeeSave>(SaveFeeTypesAction.WrongPercent)
                : store.SaveSiblingDiscount(discount, agreedTo, user));
    }
}

public sealed class ReadLateFineAction(IUnitOfWorkFactory work) : IAction
{
    public static Permission Permission => FeeSetupAccess.View;

    public Task<Result<LateFineSettings>> RunAsync(CurrentUser user) =>
        FeeSetupAccess.IfAllowedAsync(user, Permission, () => work.Run(unit => Result.Success(new LateFineSettings(
            unit.Settings.Get(Settings.FineType),
            new Money(unit.Settings.Get(Settings.FineAmountPaise)),
            unit.Settings.Get(Settings.FineGraceDays),
            new Money(unit.Settings.Get(Settings.FineMaxPaise))))));
}

public sealed class SaveLateFineAction(IUnitOfWorkFactory work) : IAction
{
    public const string NoAmount = "Enter the fine, in whole rupees above zero.";

    public static Permission Permission => FeeSetupAccess.Edit;

    public async Task<Result> RunAsync(CurrentUser user, LateFineSettings fine)
    {
        ArgumentNullException.ThrowIfNull(fine);

        return await FeeSetupAccess.IfAllowedAsync(user, Permission, () =>
        {
            if (fine.Type != FineType.None && fine.Amount <= Money.Zero)
            {
                return FeeSetupAccess.Wrong<bool>(NoAmount);
            }

            return FeeSetupAccess.Done(SettingChange.Run(work, change =>
            {
                change.Change(Settings.FineType, fine.Type, "Choose the kind of late fine.");
                change.Change(Settings.FineAmountPaise, fine.Amount.Paise, IndianFormat.WholeRupeesMessage);
                change.Change(Settings.FineGraceDays, fine.GraceDays, "The days of grace cannot be below 0.");
                change.Change(Settings.FineMaxPaise, fine.Maximum.Paise, IndianFormat.WholeRupeesMessage);
            }, user));
        });
    }
}

public sealed class ReadOtherFeeRulesAction(IUnitOfWorkFactory work) : IAction
{
    public static Permission Permission => FeeSetupAccess.View;

    public Task<Result<OtherFeeRules>> RunAsync(CurrentUser user) =>
        FeeSetupAccess.IfAllowedAsync(user, Permission, () => work.Run(unit => Result.Success(new OtherFeeRules(
            unit.Settings.Get(Settings.MidYearJoiner),
            new Money(unit.Settings.Get(Settings.AccountantLimitPaise)),
            new Money(unit.Settings.Get(Settings.BounceChargePaise))))));
}

public sealed class SaveOtherFeeRulesAction(IUnitOfWorkFactory work) : IAction
{
    public static Permission Permission => FeeSetupAccess.Edit;

    public async Task<Result> RunAsync(CurrentUser user, OtherFeeRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);

        return await FeeSetupAccess.IfAllowedAsync(user, Permission, () => FeeSetupAccess.Done(SettingChange.Run(work, change =>
        {
            change.Change(Settings.MidYearJoiner, rules.MidYearJoiner, "Choose what a student who joins mid-year pays.");
            change.Change(Settings.AccountantLimitPaise, rules.AccountantLimit.Paise, IndianFormat.WholeRupeesMessage);
            change.Change(Settings.BounceChargePaise, rules.BounceCharge.Paise, IndianFormat.WholeRupeesMessage);
        }, user)));
    }
}
