namespace SchoolManager.Domain.Amounts;

/// <summary>RULE-13: calculated amounts go to the nearest whole rupee, and 50 paise goes up.</summary>
public static class Rounding
{
    private const int BasisPointsPerWhole = 10_000;

    public static Money ToRupee(Money amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount.Paise, nameof(amount));

        return Nearest(amount.Paise, 1);
    }

    /// <summary>
    /// A percentage of an amount, rounded once. 100 basis points are 1 percent, so 1000 is 10%.
    /// </summary>
    public static Money Percent(Money amount, int basisPoints)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount.Paise, nameof(amount));
        ArgumentOutOfRangeException.ThrowIfNegative(basisPoints);

        // The exact answer is paise x basisPoints / 10,000. Rounding that directly, without first
        // cutting it to whole paise, is what "round once" means.
        return Nearest((Int128)amount.Paise * basisPoints, BasisPointsPerWhole);
    }

    /// <summary>The part of an amount that belongs to a part of a whole: amount x part / whole, rounded once.</summary>
    public static Money Share(Money amount, Money part, Money whole)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount.Paise, nameof(amount));
        ArgumentOutOfRangeException.ThrowIfNegative(part.Paise, nameof(part));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(whole.Paise, nameof(whole));

        return Nearest((Int128)amount.Paise * part.Paise, whole.Paise);
    }

    // Rounds numerator / denominator paise, which is zero or more, to whole rupees.
    private static Money Nearest(Int128 numerator, long denominator)
    {
        Int128 rupee = (Int128)Money.PaisePerRupee * denominator;
        var rupees = (numerator + (rupee / 2)) / rupee;

        return Money.FromRupees(checked((long)rupees));
    }
}
