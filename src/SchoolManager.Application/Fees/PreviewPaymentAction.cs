using System.Globalization;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;

namespace SchoolManager.Application.Fees;

/// <summary>What the user typed on the Collect fee page.</summary>
/// <param name="Amount">Zero shows the dues before an amount is typed.</param>
/// <param name="On">The date of the receipt.</param>
/// <param name="Ahead">The due dates of the future months that are ticked.</param>
/// <param name="NewAmounts">The principal's own split, by charge. Fees left out keep the automatic amount.</param>
public sealed record Payment(
    long StudentId, Money Amount, DateOnly On, IReadOnlyList<DateOnly>? Ahead = null,
    IReadOnlyDictionary<long, Money>? NewAmounts = null);

/// <summary>One unpaid fee, and what this payment gives it.</summary>
/// <param name="ChargeId">Null for a late fine, which may not be saved yet.</param>
public sealed record PaymentLine(
    long? ChargeId, DateOnly DueOn, string Fee, string? FeeHindi, string Period, Money Owed, Money Amount)
{
    public bool IsLateFine => ChargeId is null;
}

/// <summary>A future due date with unpaid fees. It can only be paid in full.</summary>
public sealed record MonthAhead(DateOnly DueOn, Money Owed);

/// <param name="Due">Everything due up to the receipt date and still unpaid, with late fines.</param>
/// <param name="Balance">What is still due after this payment. Later months are not in it (DEC-70).</param>
/// <param name="Lines">Every line that is due or ticked, also those that get nothing.</param>
/// <param name="Ahead">All future months, oldest first, ticked or not.</param>
/// <param name="Changed">True if the split differs from the automatic one.</param>
public sealed record PaymentPreview(
    Money Due, Money Balance, SplitMode Mode, IReadOnlyList<PaymentLine> Lines, IReadOnlyList<MonthAhead> Ahead, bool Changed)
{
    /// <summary>The PC's date is before the last saved record, so nothing can be saved yet (RULE-23).</summary>
    public bool ClockWrong { get; init; }

    /// <summary>The charges whose amounts the principal can change (RULE-22). Empty when no money can move.</summary>
    public IReadOnlyList<long> Movable { get; init; } = [];

    /// <summary>What the school's own rule gives each of the <see cref="Movable"/> charges.</summary>
    public IReadOnlyDictionary<long, Money> Automatic { get; init; } = new Dictionary<long, Money>();
}

/// <summary>One unpaid fee as the database has it.</summary>
/// <param name="ChargeId">Null for a late fine.</param>
public sealed record UnpaidFee(
    long? ChargeId, string Fee, string? FeeHindi, string Period, Money Owed, int Priority = 0, int? SplitPercent = null);

/// <summary>The unpaid fees of one due date, in priority order, with the late fine last.</summary>
public sealed record UnpaidDate(DateOnly DueOn, IReadOnlyList<UnpaidFee> Fees);

/// <summary>What the split needs. The dates are oldest first, with previous dues before everything.</summary>
public sealed record UnpaidFees(IReadOnlyList<UnpaidDate> Dates, SplitMode Mode, int OthersPercent);

public interface IReceiptStore
{
    Result<PaymentPreview> Preview(Payment payment);

    /// <summary>Saves the receipt completely, or not at all (RULE-27).</summary>
    Result<SavedReceipt> Save(CollectFee fee, CurrentUser user);

    /// <summary>The picture that a receipt names as its logo. Null if there is none.</summary>
    Result<byte[]?> Logo(long id);
}

/// <summary>Shows how an amount would be split. It saves nothing.</summary>
public sealed class PreviewPaymentAction(IReceiptStore store) : IAction
{
    public static Permission Permission => new(Area.FeeCollection, Verb.Create);

    public Task<Result<PaymentPreview>> RunAsync(CurrentUser user, Payment payment)
    {
        ArgumentNullException.ThrowIfNull(payment);

        return FeeSetupAccess.IfAllowedAsync(user, Permission, () =>
            payment.Amount < Money.Zero || payment.Amount.Paise % Money.PaisePerRupee != 0
                ? FeeSetupAccess.Wrong<PaymentPreview>(CollectFeeAction.WrongAmount)
                : store.Preview(payment));
    }
}

/// <summary>RULE-01 and RULE-22 for one payment. The page and the save both use this.</summary>
public static class PaymentPlan
{
    public const string WrongSplit = "The changed split is not allowed. Move money only between the fees of the part-paid month.";

    /// <summary>The lines this payment can reach, before any money is given to them.</summary>
    public static IReadOnlyList<PaymentLine> Lines(UnpaidFees fees, Payment payment)
    {
        ArgumentNullException.ThrowIfNull(fees);
        ArgumentNullException.ThrowIfNull(payment);

        return [.. Reached(fees, payment).SelectMany(date => date.Fees.Select(fee => new PaymentLine(
            fee.ChargeId, date.DueOn, fee.Fee, fee.FeeHindi, fee.Period, fee.Owed, Money.Zero)))];
    }

    public static Result<PaymentPreview> WorkOut(UnpaidFees fees, Payment payment)
    {
        ArgumentNullException.ThrowIfNull(fees);
        ArgumentNullException.ThrowIfNull(payment);

        var ahead = fees.Dates.Where(date => date.DueOn > payment.On)
            .Select(date => new MonthAhead(date.DueOn, Sum(date.Fees.Select(fee => fee.Owed)))).ToList();
        var ticked = (payment.Ahead ?? []).Order().ToList();
        var due = Sum(fees.Dates.Where(date => date.DueOn <= payment.On).SelectMany(date => date.Fees).Select(fee => fee.Owed));
        var most = due + Sum(ahead.Take(ticked.Count).Select(month => month.Owed));

        // The ticked months are the next ones, and the amount pays everything due and all of them.
        if (ticked.Count > 0
            && (!ticked.SequenceEqual(ahead.Take(ticked.Count).Select(month => month.DueOn)) || payment.Amount < most))
        {
            var month = ticked[0].ToString("MMMM", CultureInfo.InvariantCulture);
            return Refuse($"{month} can only be paid in full, after everything due.");
        }

        if (payment.Amount > most)
        {
            return Refuse($"{payment.Amount} is more than the {most} that can be paid now.");
        }

        var reached = Reached(fees, payment);
        var dates = reached.Select(date => new DueDateFees(
            date.DueOn,
            [.. date.Fees.Where(fee => fee.ChargeId is not null)
                .Select(fee => new FeeLine(fee.ChargeId!.Value, fee.Owed, fee.Priority, fee.SplitPercent))],
            date.Fees.SingleOrDefault(fee => fee.ChargeId is null) is { } fine
                ? new FeeLine(FineId(date.DueOn), fine.Owed)
                : null)).ToList();
        var automatic = PaymentSplitter.Split(dates, payment.Amount, fees.Mode, fees.OthersPercent);
        var split = automatic;

        if (payment.NewAmounts is { Count: > 0 } changes)
        {
            try
            {
                split = PaymentSplitter.ApplyOverride(dates, payment.Amount, fees.Mode, fees.OthersPercent, changes);
            }
            catch (ArgumentException)
            {
                return Refuse(WrongSplit);
            }
        }

        var amounts = split.ToDictionary(line => line.LineId, line => line.Amount);
        var movable = PaymentSplitter.Movable(dates, automatic);
        var balance = payment.Amount >= due ? Money.Zero : due - payment.Amount;

        return Result.Success(new PaymentPreview(
            due, balance, fees.Mode,
            [.. Lines(fees, payment).Select(line => line with { Amount = amounts[line.ChargeId ?? FineId(line.DueOn)] })],
            ahead,
            !split.SequenceEqual(automatic))
        {
            Movable = movable,
            Automatic = automatic.Where(line => movable.Contains(line.LineId)).ToDictionary(line => line.LineId, line => line.Amount),
        });
    }

    private static List<UnpaidDate> Reached(UnpaidFees fees, Payment payment) =>
        [.. fees.Dates.Where(date => date.DueOn <= payment.On || (payment.Ahead?.Contains(date.DueOn) ?? false))];

    // A due date has one late fine at most. Charges have ids above zero, so these never meet them.
    private static long FineId(DateOnly dueOn) => -1L - dueOn.DayNumber;

    private static Money Sum(IEnumerable<Money> amounts) =>
        amounts.Aggregate(Money.Zero, (sum, amount) => sum + amount);

    private static Result<PaymentPreview> Refuse(string message) =>
        Result.Failure<PaymentPreview>(new AppError(AppErrorKind.Rule, message));
}
