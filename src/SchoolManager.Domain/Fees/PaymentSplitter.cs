using SchoolManager.Domain.Amounts;

namespace SchoolManager.Domain.Fees;

/// <summary>The school's auto-fill mode (RULE-22).</summary>
public enum SplitMode
{
    /// <summary>Mode A.</summary>
    PriorityOrder,

    /// <summary>Mode B.</summary>
    Proportional,

    /// <summary>Mode C.</summary>
    SchoolPercentages,
}

/// <summary>
/// One unpaid fee line.
/// </summary>
/// <param name="Id">Tells the lines apart. No two lines of one payment have the same one.</param>
/// <param name="Owed">Still unpaid, in whole rupees.</param>
/// <param name="Priority">The head's place in the school's order. The smallest is filled first.</param>
/// <param name="SplitPercent">The head's Mode C percentage. Empty means it shares "Others".</param>
public sealed record FeeLine(long Id, Money Owed, int Priority = 0, int? SplitPercent = null);

/// <summary>What is unpaid for one due date: the regular heads, and the late fine if there is one.</summary>
public sealed record DueDateFees(DateOnly DueOn, IReadOnlyList<FeeLine> Heads, FeeLine? LateFine = null);

/// <summary>The part of a payment that goes to one line. It can be zero.</summary>
public sealed record PaidLine(long LineId, Money Amount);

/// <summary>
/// Shares one payment across the unpaid lines (RULE-01 and RULE-22).
/// The due dates are given oldest first, with previous dues before everything. The answer has one
/// entry for every line, in the order given: each date's heads, then its late fine.
/// </summary>
public static class PaymentSplitter
{
    public static IReadOnlyList<PaidLine> Split(
        IReadOnlyList<DueDateFees> dueDates, Money amount, SplitMode mode, int othersPercent = 0)
    {
        Check(dueDates, amount, mode, othersPercent);

        var paid = new List<PaidLine>();
        var left = Rupees(amount);

        foreach (var due in dueDates)
        {
            var heads = ShareDueDate(due.Heads, left, mode, othersPercent);

            for (var i = 0; i < heads.Length; i++)
            {
                paid.Add(new PaidLine(due.Heads[i].Id, Money.FromRupees(heads[i])));
                left -= heads[i];
            }

            if (due.LateFine is { } fine)
            {
                var part = Math.Min(left, Rupees(fine.Owed));
                paid.Add(new PaidLine(fine.Id, Money.FromRupees(part)));
                left -= part;
            }
        }

        return paid;
    }

    /// <summary>
    /// The principal's override (RULE-22): moves money between the regular heads of the part-paid
    /// due date. The new amounts are by line, and lines left out keep their automatic amount.
    /// Who may do this, the reason and the history entry are checked by the caller.
    /// </summary>
    /// <exception cref="ArgumentException">The change breaks one of the limits.</exception>
    public static IReadOnlyList<PaidLine> ApplyOverride(
        IReadOnlyList<DueDateFees> dueDates,
        Money amount,
        SplitMode mode,
        int othersPercent,
        IReadOnlyDictionary<long, Money> newAmounts)
    {
        var automatic = Split(dueDates, amount, mode, othersPercent);
        var result = automatic
            .Select(line => newAmounts.TryGetValue(line.LineId, out var changed)
                ? line with { Amount = changed }
                : line)
            .ToList();

        if (newAmounts.Keys.Except(automatic.Select(line => line.LineId)).Any())
        {
            throw Refused("It names a line that is not part of this payment.");
        }

        var before = automatic.ToDictionary(line => line.LineId, line => line.Amount);
        var after = result.ToDictionary(line => line.LineId, line => line.Amount);

        var partPaid = PartPaid(dueDates, before);
        var movable = partPaid?.Heads.ToDictionary(head => head.Id) ?? [];

        foreach (var line in result.Where(line => line.Amount != before[line.LineId]))
        {
            if (!movable.TryGetValue(line.LineId, out var head))
            {
                throw Refused("Only the regular heads of the part-paid due date can change.");
            }

            if (line.Amount < Money.Zero || line.Amount > head.Owed || !IsWholeRupees(line.Amount))
            {
                throw Refused("A head takes whole rupees, from zero up to what it owes.");
            }
        }

        if (partPaid is not null
            && Sum(partPaid.Heads.Select(head => after[head.Id]))
                != Sum(partPaid.Heads.Select(head => before[head.Id])))
        {
            throw Refused("The total for the due date must stay the same.");
        }

        return result;
    }

    /// <summary>
    /// The lines an override can change: the regular heads of the part-paid due date. Empty if there is
    /// no such date, or if it has only one head, because then no money can move.
    /// </summary>
    /// <param name="automatic">The answer of <see cref="Split"/>.</param>
    public static IReadOnlyList<long> Movable(IReadOnlyList<DueDateFees> dueDates, IReadOnlyList<PaidLine> automatic)
    {
        var heads = PartPaid(dueDates, automatic.ToDictionary(line => line.LineId, line => line.Amount))?.Heads
            .Where(head => head.Owed > Money.Zero).Select(head => head.Id).ToList() ?? [];

        return heads.Count > 1 ? heads : [];
    }

    // The part-paid date got some money for its regular heads, but not all they owe.
    private static DueDateFees? PartPaid(IReadOnlyList<DueDateFees> dueDates, Dictionary<long, Money> paid) =>
        dueDates.FirstOrDefault(due =>
        {
            var got = Sum(due.Heads.Select(head => paid[head.Id]));
            return got > Money.Zero && got < Sum(due.Heads.Select(head => head.Owed));
        });

    // What each head of one due date gets from the money still left, in the order the heads are given.
    private static long[] ShareDueDate(
        IReadOnlyList<FeeLine> heads, long left, SplitMode mode, int othersPercent)
    {
        var owed = heads.Select(head => Rupees(head.Owed)).ToArray();

        if (left >= owed.Sum())
        {
            return owed;
        }

        // OrderBy keeps heads of equal priority in the order given.
        var order = Enumerable.Range(0, heads.Count).OrderBy(i => heads[i].Priority).ToArray();

        return mode switch
        {
            SplitMode.PriorityOrder => InOrder(owed, order, left),
            SplitMode.Proportional => ByWeight(owed, order, [.. owed.Select(o => (Int128)o)], left),
            _ => ByWeight(owed, order, PercentWeights(heads, owed, othersPercent), left),
        };
    }

    private static long[] InOrder(long[] owed, int[] order, long left)
    {
        var shares = new long[owed.Length];

        foreach (var i in order)
        {
            shares[i] = Math.Min(left, owed[i]);
            left -= shares[i];
        }

        return shares;
    }

    // Steps 4 to 6 of RULE-22, then the Largest Remainder Method. Here left is less than all owed.
    private static long[] ByWeight(long[] owed, int[] order, Int128[] weights, long left)
    {
        var shares = new long[owed.Length];
        var open = order.Where(i => owed[i] > 0).ToList();

        while (left > 0)
        {
            var use = open.Select(i => weights[i]).ToArray();

            if (use.All(weight => weight == 0))
            {
                use = [.. open.Select(i => (Int128)owed[i])];
            }

            var total = use.Aggregate((Int128)0, (sum, weight) => checked(sum + weight));

            // A head is full when left x weight / total is at least what it owes.
            var full = open
                .Where((i, place) => checked(left * use[place]) >= checked(owed[i] * total))
                .ToHashSet();

            if (full.Count == 0)
            {
                var last = LargestRemainder.Share(left, use);

                for (var place = 0; place < last.Length; place++)
                {
                    shares[open[place]] = last[place];
                }

                break;
            }

            foreach (var i in full)
            {
                shares[i] = owed[i];
                left -= owed[i];
            }

            open.RemoveAll(full.Contains);
        }

        return shares;
    }

    // A head with a percentage weighs that. The heads without one share "Others" by what they owe:
    // others x owed / theirTotal. Every weight is multiplied by theirTotal to stay a whole number.
    private static Int128[] PercentWeights(IReadOnlyList<FeeLine> heads, long[] owed, int othersPercent)
    {
        var theirTotal = heads.Select((head, i) => head.SplitPercent is null ? owed[i] : 0).Sum();
        var scale = Math.Max(theirTotal, 1);

        return [.. heads.Select((head, i) => head.SplitPercent is { } percent
            ? (Int128)percent * scale
            : (Int128)othersPercent * owed[i])];
    }

    private static void Check(
        IReadOnlyList<DueDateFees> dueDates, Money amount, SplitMode mode, int othersPercent)
    {
        if (!Enum.IsDefined(mode))
        {
            throw new ArgumentOutOfRangeException(nameof(mode));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(othersPercent);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(othersPercent, 100);

        var lines = dueDates
            .SelectMany(due => due.LateFine is { } fine ? due.Heads.Append(fine) : due.Heads)
            .ToList();

        if (lines.Any(line => line.Owed < Money.Zero || !IsWholeRupees(line.Owed)
            || line.SplitPercent is < 0 or > 100))
        {
            throw new ArgumentException(
                "A line owes whole rupees, zero or more, and a percentage is 0 to 100.", nameof(dueDates));
        }

        if (lines.Select(line => line.Id).Distinct().Count() != lines.Count)
        {
            throw new ArgumentException("Two lines have the same id.", nameof(dueDates));
        }

        if (dueDates.Zip(dueDates.Skip(1)).Any(pair => pair.Second.DueOn < pair.First.DueOn))
        {
            throw new ArgumentException("The due dates must be oldest first.", nameof(dueDates));
        }

        // Sum throws if the total does not fit, so the amounts above cannot overflow later.
        if (amount < Money.Zero || !IsWholeRupees(amount) || amount > Sum(lines.Select(line => line.Owed)))
        {
            throw new ArgumentOutOfRangeException(
                nameof(amount), "The amount is whole rupees, from zero up to all that is owed.");
        }
    }

    private static Money Sum(IEnumerable<Money> amounts) =>
        amounts.Aggregate(Money.Zero, (sum, amount) => sum + amount);

    private static bool IsWholeRupees(Money amount) => amount.Paise % Money.PaisePerRupee == 0;

    private static long Rupees(Money amount) => amount.Paise / Money.PaisePerRupee;

    private static ArgumentException Refused(string why) => new(why, "newAmounts");
}
