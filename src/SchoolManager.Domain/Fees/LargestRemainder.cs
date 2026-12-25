namespace SchoolManager.Domain.Fees;

/// <summary>
/// The last step of Modes B and C (RULE-22): shares whole rupees by weight, in whole numbers only.
/// </summary>
public static class LargestRemainder
{
    /// <summary>
    /// Every share is rounded down to a whole rupee. The rupees left over go ₹1 each to the largest
    /// fractions, and a tie goes to the later one in the list. So no share moves by a whole rupee.
    /// The weights are zero or more and at least one is above zero.
    /// </summary>
    public static long[] Share(long rupees, IReadOnlyList<Int128> weights)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(rupees);

        Int128 total = 0;
        foreach (var weight in weights)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(weight, (Int128)0, nameof(weights));
            total = checked(total + weight);
        }

        ArgumentOutOfRangeException.ThrowIfEqual(total, (Int128)0, nameof(weights));

        var shares = new long[weights.Count];
        var fractions = new Int128[weights.Count];
        var left = rupees;

        for (var i = 0; i < shares.Length; i++)
        {
            // The exact share is rupees x weight / total. The remainder is its fraction, over total.
            var exact = checked((Int128)rupees * weights[i]);
            shares[i] = (long)(exact / total);
            fractions[i] = exact % total;
            left -= shares[i];
        }

        foreach (var i in Enumerable.Range(0, shares.Length)
            .OrderByDescending(i => fractions[i])
            .ThenByDescending(i => i)
            .Take((int)left))
        {
            shares[i]++;
        }

        return shares;
    }
}
