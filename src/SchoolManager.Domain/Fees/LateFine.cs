using SchoolManager.Domain.Amounts;

namespace SchoolManager.Domain.Fees;

public enum FineType
{
    None,
    Fixed,
    Daily,
}

/// <summary>The school's choice for late fines (RULE-25).</summary>
/// <param name="Amount">The whole fine, or the fine for each day.</param>
/// <param name="Maximum">For each due date. Zero means no maximum.</param>
public sealed record LateFineSettings(FineType Type, Money Amount, int GraceDays, Money Maximum);

/// <summary>Money that went to one fee, on the date of its receipt.</summary>
public sealed record FeePayment(DateOnly On, Money Amount);

/// <summary>
/// One regular fee of a student. Previous dues and bounce charges are never given here, because they
/// never earn a fine.
/// </summary>
/// <param name="ToPay">What the student has to pay, after discounts and with GST.</param>
/// <param name="Payments">Those that count. A cancelled or bounced receipt does not.</param>
public sealed record FinedFee(DateOnly DueOn, Money ToPay, IReadOnlyList<FeePayment> Payments);

/// <summary>A fine that a receipt or a removal has already saved.</summary>
/// <param name="AsOf">The day it was worked out for.</param>
public sealed record SavedFine(DateOnly DueOn, Money Amount, DateOnly AsOf, Money Paid, Money Removed);

/// <summary>The one late fine of a due date.</summary>
/// <param name="Amount">The whole fine, before what was paid or removed.</param>
/// <param name="AsOf">
/// Today, or the day the last regular fee of the due date was paid. For a receipt with an earlier date, never
/// before a payment that is already saved.
/// </param>
public sealed record FineDue(DateOnly DueOn, Money Amount, DateOnly AsOf, Money Paid, Money Removed)
{
    public Money Owed => Amount - Paid - Removed;
}

/// <summary>RULE-25: the late fine of each due date, worked out for one day.</summary>
public static class LateFine
{
    /// <summary>
    /// Oldest due date first. A due date without a fine is left out, unless its fine was saved before:
    /// then the new amount, even zero, takes the place of the saved one.
    /// </summary>
    public static IReadOnlyList<FineDue> For(
        IEnumerable<FinedFee> fees, IEnumerable<SavedFine> saved, LateFineSettings settings, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(fees);
        ArgumentNullException.ThrowIfNull(saved);
        ArgumentNullException.ThrowIfNull(settings);

        // A fee that costs nothing, for example after a full discount, cannot be late.
        var byDate = fees.Where(fee => fee.ToPay > Money.Zero).ToLookup(fee => fee.DueOn);
        var old = saved.ToDictionary(fine => fine.DueOn);

        return byDate.Select(date => date.Key).Union(old.Keys).Order()
            .Select(dueOn => One(dueOn, [.. byDate[dueOn]], old.GetValueOrDefault(dueOn), settings, today))
            .Where(fine => fine.Amount > Money.Zero || old.ContainsKey(fine.DueOn))
            .ToList();
    }

    /// <summary>What the fine is on one day, if a regular fee of the due date is still unpaid on it.</summary>
    public static Money Amount(DateOnly dueOn, DateOnly day, LateFineSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var daysLate = (long)day.DayNumber - dueOn.DayNumber - settings.GraceDays;

        if (daysLate <= 0 || settings.Type == FineType.None)
        {
            return Money.Zero;
        }

        var fine = settings.Type == FineType.Daily ? settings.Amount * daysLate : settings.Amount;

        return settings.Maximum > Money.Zero && fine > settings.Maximum ? settings.Maximum : fine;
    }

    private static FineDue One(
        DateOnly dueOn, IReadOnlyList<FinedFee> fees, SavedFine? saved, LateFineSettings settings, DateOnly today)
    {
        var paidOn = fees.Select(PaidOn).ToList();
        var allPaidOn = paidOn.Count > 0 && !paidOn.Contains(null) ? paidOn.Max() : null;

        // A receipt can have an earlier date than one already saved (DEC-70). If it pays the last fee, the fine
        // is fixed on the day of the last payment, so it is never worked out for a day before that (BUG-118).
        var lastPayment = fees.SelectMany(fee => fee.Payments).Where(payment => payment.Amount > Money.Zero)
            .Select(payment => payment.On).DefaultIfEmpty(today).Max();
        var asOf = allPaidOn ?? (lastPayment > today ? lastPayment : today);

        // A receipt saves every fine above zero. So if the fees are paid and nothing is saved, there was no
        // fine on that day, and new settings must not make one (BUG-112).
        var amount = fees.Count == 0 || (allPaidOn is not null && saved is null)
            ? Money.Zero
            // Once the fees are paid, the saved fine stays as it is, even if the settings change.
            : allPaidOn is not null && saved?.AsOf == asOf
                ? saved.Amount
                : Amount(dueOn, asOf, settings);
        var paid = saved?.Paid ?? Money.Zero;
        var removed = saved?.Removed ?? Money.Zero;
        var used = paid + removed;

        return new FineDue(dueOn, amount < used ? used : amount, asOf, paid, removed);
    }

    // The day the last rupee of a fee was paid. Null while something is unpaid.
    private static DateOnly? PaidOn(FinedFee fee)
    {
        var left = fee.ToPay;

        foreach (var payment in fee.Payments.OrderBy(payment => payment.On))
        {
            left -= payment.Amount;

            if (left <= Money.Zero)
            {
                return payment.On;
            }
        }

        return null;
    }
}
