using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;

namespace SchoolManager.Application.SchoolSettings;

/// <summary>One fee type that takes part in the split.</summary>
/// <param name="Percent">For Mode C. Null means that it shares "Others".</param>
public sealed record AutoFillType(long Id, string Name, int? Percent, long Version);

/// <summary>What UI-21 shows and saves (RULE-22).</summary>
/// <param name="Types">Those the school uses, in its priority order.</param>
public sealed record AutoFill(SplitMode Mode, int OthersPercent, IReadOnlyList<AutoFillType> Types)
{
    public const string WrongPercent = "Enter whole percentages from 0 to 100, or leave a box empty.";

    private const int Whole = 100;

    /// <summary>Why this cannot be saved, or null. Only Mode C uses the percentages.</summary>
    public string? Problem
    {
        get
        {
            if (Mode != SplitMode.SchoolPercentages)
            {
                return null;
            }

            int[] all = [.. Types.Select(type => type.Percent ?? 0), OthersPercent];

            if (all.Any(percent => percent is < 0 or > Whole))
            {
                return WrongPercent;
            }

            return all.Sum() is var total && total == Whole
                ? null
                : $"The percentages add up to {total}%. They must total 100%.";
        }
    }
}

/// <summary>The "Try it" line of UI-21: one made-up student, split by the real rules.</summary>
public static class AutoFillExample
{
    // The first four are the worked example of RULE-22.
    private static readonly long[] Rupees = [2500, 1200, 600, 400];

    public static Money Amount { get; } = Money.FromRupees(4000);

    /// <summary>What the made-up student owes for each type, in the order given.</summary>
    public static IReadOnlyList<Money> Owed(int types) =>
        Enumerable.Range(0, types).Select(i => Money.FromRupees(Rupees[Math.Min(i, Rupees.Length - 1)])).ToList();

    /// <summary>What each type gets. The amount is whole rupees, from zero up to all that is owed.</summary>
    public static IReadOnlyList<Money> Split(AutoFill settings, Money amount)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var owed = Owed(settings.Types.Count);
        var heads = settings.Types.Select((type, i) => new FeeLine(type.Id, owed[i], i, type.Percent)).ToList();

        return PaymentSplitter.Split([new DueDateFees(DateOnly.MinValue, heads)], amount, settings.Mode, settings.OthersPercent)
            .Select(paid => paid.Amount)
            .ToList();
    }
}

/// <summary>The Mode C percentages, kept with the fee types (TBL-25).</summary>
public interface IFeePercents
{
    IReadOnlyList<AutoFillType> Read(IUnitOfWork work);

    /// <summary>Saves them in the caller's transaction, which the caller commits.</summary>
    Result Save(IUnitOfWork work, IReadOnlyList<AutoFillType> types, CurrentUser user);
}

public sealed class ReadAutoFillAction(IUnitOfWorkFactory work, IFeePercents percents) : IAction
{
    public static Permission Permission => FeeSetupAccess.View;

    public Task<Result<AutoFill>> RunAsync(CurrentUser user) =>
        FeeSetupAccess.IfAllowedAsync(user, Permission, () => work.Run(unit => Result.Success(new AutoFill(
            unit.Settings.Get(Settings.SplitMode), unit.Settings.Get(Settings.SplitOthersPercent), percents.Read(unit)))));
}

/// <summary>Receipts already saved keep the split they were saved with.</summary>
public sealed class SaveAutoFillAction(IUnitOfWorkFactory work, IFeePercents percents) : IAction
{
    public static Permission Permission => FeeSetupAccess.Edit;

    /// <summary>In Modes A and B only the mode is saved, and the school's percentages wait unchanged.</summary>
    public async Task<Result> RunAsync(CurrentUser user, AutoFill settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return await FeeSetupAccess.IfAllowedAsync(user, Permission, () =>
        {
            if (settings.Problem is { } problem)
            {
                return FeeSetupAccess.Wrong<bool>(problem);
            }

            return work.Run(unit =>
            {
                var change = new SettingChange.Recorder(unit, user);
                change.Change(Settings.SplitMode, settings.Mode, "Choose how a payment is split.");

                if (settings.Mode == SplitMode.SchoolPercentages)
                {
                    change.Change(Settings.SplitOthersPercent, settings.OthersPercent, AutoFill.WrongPercent);
                }

                if (change.Refused is { } refused)
                {
                    return Result.Failure<bool>(refused);
                }

                if (settings.Mode == SplitMode.SchoolPercentages
                    && percents.Save(unit, settings.Types, user) is { IsSuccess: false } failed)
                {
                    return Result.Failure<bool>(failed.Error!);
                }

                unit.Commit();
                return Result.Success(true);
            });
        });
    }
}
