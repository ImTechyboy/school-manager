using SchoolManager.Domain.Amounts;

namespace SchoolManager.Domain.Fees;

/// <summary>A discount someone gave: a percentage or a rupee amount, for each fee it covers.</summary>
/// <param name="Id">The standing discount (TBL-31).</param>
public sealed record ManualDiscount(long Id, int? BasisPoints, Money? Amount);

/// <param name="Manual">What each manual discount takes off, in the order they were given.</param>
public sealed record DiscountedFee(Money Sibling, IReadOnlyList<Money> Manual, Money Gst, Money ToPay);

/// <summary>One child of a family in one school year.</summary>
public sealed record FamilyChild(
    long EnrolmentId, DateOnly BornOn, string AdmissionNo, DateOnly JoinedOn, DateOnly? LeftOn);

/// <summary>RULE-02: discounts on one fee, and who counts as a brother or sister.</summary>
public static class Discounts
{
    private const int Whole = PercentText.Whole;

    /// <summary>Steps 2 to 4, each rounded once.</summary>
    /// <param name="sibling">What the sibling discount takes off. See <see cref="Rounding.Percent"/>.</param>
    /// <param name="atLeast">What was already paid. The fee never goes below it.</param>
    public static DiscountedFee Work(
        Money gross, Money sibling, IReadOnlyList<ManualDiscount> manual, int gstBasisPoints, Money atLeast = default)
    {
        ArgumentNullException.ThrowIfNull(manual);

        var left = gross - Smaller(sibling, gross);
        sibling = gross - left;
        var lowest = Lowest(left, gstBasisPoints, atLeast);
        var taken = new List<Money>();

        foreach (var discount in manual)
        {
            var wanted = discount.BasisPoints is { } part
                ? Rounding.Percent(left, part)
                : discount.Amount ?? Money.Zero;
            var off = Smaller(wanted, left - lowest);
            taken.Add(off);
            left -= off;
        }

        var gst = Rounding.Percent(left, gstBasisPoints);
        return new DiscountedFee(sibling, taken, gst, left + gst);
    }

    /// <summary>The place of a child in the family for a fee due on this day. The first pays in full.</summary>
    /// <param name="keepWhenOlderLeaves">The school's choice (Q-37). False stops from the next month.</param>
    public static int PlaceOf(
        FamilyChild child, IEnumerable<FamilyChild> family, DateOnly dueOn, bool keepWhenOlderLeaves)
    {
        ArgumentNullException.ThrowIfNull(child);
        ArgumentNullException.ThrowIfNull(family);

        return 1 + family.Count(other => other.EnrolmentId != child.EnrolmentId
            && IsOlder(other, child)
            && StillCounts(other, child, dueOn, keepWhenOlderLeaves));
    }

    private static bool IsOlder(FamilyChild one, FamilyChild other) =>
        one.BornOn != other.BornOn
            ? one.BornOn < other.BornOn
            : string.CompareOrdinal(one.AdmissionNo, other.AdmissionNo) < 0;

    private static bool StillCounts(FamilyChild older, FamilyChild child, DateOnly dueOn, bool keep)
    {
        if (older.LeftOn is not { } left)
        {
            return true;
        }

        // Someone who had left before this child joined never gave a discount that could be kept.
        return left >= child.JoinedOn
            && (keep || dueOn < new DateOnly(left.Year, left.Month, 1).AddMonths(1));
    }

    // The smallest amount before GST that still covers what was paid, in whole rupees.
    private static Money Lowest(Money left, int gstBasisPoints, Money atLeast)
    {
        if (atLeast <= Money.Zero)
        {
            return Money.Zero;
        }

        var (low, high) = (0L, left.Paise / Money.PaisePerRupee);

        while (low < high)
        {
            var middle = Money.FromRupees((low + high) / 2);

            if (middle + Rounding.Percent(middle, gstBasisPoints) >= atLeast)
            {
                high = middle.Paise / Money.PaisePerRupee;
            }
            else
            {
                low = (middle.Paise / Money.PaisePerRupee) + 1;
            }
        }

        return Money.FromRupees(low);
    }

    /// <summary>
    /// The GST rate a billed fee was made with. Today's rate may be another one, and it never changes a
    /// billed fee (RULE-24).
    /// </summary>
    public static int GstRateOf(Money afterDiscounts, Money gst, int rateToday)
    {
        if (afterDiscounts <= Money.Zero || Rounding.Percent(afterDiscounts, rateToday) == gst)
        {
            return rateToday;
        }

        return (int)Math.Min(Whole, ((gst.Paise * Whole) + (afterDiscounts.Paise / 2)) / afterDiscounts.Paise);
    }

    private static Money Smaller(Money one, Money other) => one < other ? one : other;
}
