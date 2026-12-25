using System.Numerics;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;
using Xunit;

namespace SchoolManager.Domain.Tests;

public sealed class PaymentSplitterTests
{
    private const SplitMode A = SplitMode.PriorityOrder;
    private const SplitMode B = SplitMode.Proportional;
    private const SplitMode C = SplitMode.SchoolPercentages;

    private static readonly DateOnly November = new(2026, 11, 10);
    private static readonly DateOnly December = new(2026, 12, 10);

    // TEST-075: the worked examples of RULE-22. -1 means the student does not have the head.
    // The heads are Tuition, Transport, Exam and Computer, and Mode C is 50, 25, 15 and Others 10.
    [Theory]
    [InlineData(A, new[] { 2500, 1200, 600, 400 }, 4000, new[] { 2500, 1200, 300, 0 })]
    [InlineData(B, new[] { 2500, 1200, 600, 400 }, 4000, new[] { 2128, 1021, 511, 340 })]
    [InlineData(C, new[] { 2500, 1200, 600, 400 }, 4000, new[] { 2000, 1000, 600, 400 })]
    [InlineData(A, new[] { 2200, -1, 500, 300 }, 2000, new[] { 2000, -1, 0, 0 })]
    [InlineData(B, new[] { 2200, -1, 500, 300 }, 2000, new[] { 1467, -1, 333, 200 })]
    [InlineData(C, new[] { 2200, -1, 500, 300 }, 2000, new[] { 1333, -1, 400, 267 })]
    [InlineData(A, new[] { 1500, 900, 333, 250 }, 1000, new[] { 1000, 0, 0, 0 })]
    [InlineData(B, new[] { 1500, 900, 333, 250 }, 1000, new[] { 503, 302, 111, 84 })]
    [InlineData(C, new[] { 1500, 900, 333, 250 }, 1000, new[] { 500, 250, 150, 100 })]
    [InlineData(A, new[] { 100, 100, 100, 100 }, 50, new[] { 50, 0, 0, 0 })]
    [InlineData(B, new[] { 100, 100, 100, 100 }, 50, new[] { 12, 12, 13, 13 })]
    [InlineData(C, new[] { 100, 100, 100, 100 }, 50, new[] { 25, 12, 8, 5 })]
    public void The_worked_examples(SplitMode mode, int[] owed, int amount, int[] expected)
    {
        int?[] percents = [50, 25, 15, null];
        var heads = owed
            .Select((rupees, i) => (rupees, i))
            .Where(head => head.rupees >= 0)
            .Select(head => Line(head.i + 1, head.rupees, head.i + 1, percents[head.i]))
            .ToArray();

        var paid = PaymentSplitter.Split([new(December, heads)], Rupees(amount), mode, othersPercent: 10);

        Assert.Equal(expected.Where(rupees => rupees >= 0).Select(rupees => (long)rupees), InRupees(paid));
    }

    // BUG-048: the heads are given in the opposite order, so the order given cannot decide a tie.
    [Theory]
    [InlineData(B)]
    [InlineData(C)]
    public void A_tie_goes_to_the_head_later_in_priority_order(SplitMode mode)
    {
        FeeLine[] heads = [Line(1, 100, 4, 25), Line(2, 100, 3, 25), Line(3, 100, 2, 25), Line(4, 100, 1, 25)];

        var paid = PaymentSplitter.Split([new(December, heads)], Rupees(50), mode);

        Assert.Equal([13, 13, 12, 12], InRupees(paid));
    }

    // TEST-077: without Transport, its 25% moves to the others by 50, 15 and 10.
    [Fact]
    public void A_missing_head_leaves_its_share_to_the_others()
    {
        FeeLine[] heads = [Line(1, 3000, 1, 50), Line(3, 1000, 3, 15), Line(4, 1000, 4)];

        var paid = PaymentSplitter.Split([new(December, heads)], Rupees(1500), C, othersPercent: 10);

        Assert.Equal([1000, 300, 200], InRupees(paid));
    }

    // TEST-078: the older month and its fine are cleared before the newer month gets anything.
    [Theory]
    [InlineData(A, 900, new long[] { 900, 0, 0, 0, 0, 0 })]
    [InlineData(A, 1520, new long[] { 1000, 500, 20, 0, 0, 0 })]
    [InlineData(A, 1600, new long[] { 1000, 500, 50, 50, 0, 0 })]
    [InlineData(B, 900, new long[] { 600, 300, 0, 0, 0, 0 })]
    [InlineData(B, 1520, new long[] { 1000, 500, 20, 0, 0, 0 })]
    [InlineData(B, 1700, new long[] { 1000, 500, 50, 100, 50, 0 })]
    public void The_older_month_and_its_fine_come_first(SplitMode mode, int amount, long[] expected)
    {
        var paid = PaymentSplitter.Split(TwoMonths(), Rupees(amount), mode);

        Assert.Equal(expected, InRupees(paid));
    }

    [Fact]
    public void Every_line_is_answered_in_the_order_given_whatever_its_priority()
    {
        FeeLine[] heads = [Line(7, 100, 2), Line(8, 100, 1)];

        var paid = PaymentSplitter.Split([new(December, heads)], Rupees(150), A);

        Assert.Equal([new PaidLine(7, Rupees(50)), new PaidLine(8, Rupees(100))], paid);
    }

    [Theory]
    [InlineData(A)]
    [InlineData(B)]
    [InlineData(C)]
    public void Nothing_and_everything(SplitMode mode)
    {
        Assert.All(InRupees(PaymentSplitter.Split(TwoMonths(), Money.Zero, mode)), part => Assert.Equal(0, part));
        Assert.Equal(
            [1000, 500, 50, 1000, 500, 60],
            InRupees(PaymentSplitter.Split(TwoMonths(), Rupees(3110), mode)));
    }

    [Theory]
    [InlineData(A, 40)]
    [InlineData(B, 40)]
    [InlineData(C, 40)]
    public void One_head_only_takes_all(SplitMode mode, int amount) =>
        Assert.Equal(
            [40],
            InRupees(PaymentSplitter.Split([new(December, [Line(1, 100, 1, 25)])], Rupees(amount), mode)));

    [Fact]
    public void When_every_percentage_is_zero_the_amounts_owed_are_the_weights()
    {
        FeeLine[] heads = [Line(1, 300, 1, 0), Line(2, 100, 2, 0), Line(3, 100, 3)];

        var paid = PaymentSplitter.Split([new(December, heads)], Rupees(250), C, othersPercent: 0);

        Assert.Equal([150, 50, 50], InRupees(paid));
    }

    [Fact]
    public void A_head_at_zero_percent_gets_money_only_after_the_others_are_full()
    {
        FeeLine[] heads = [Line(1, 100, 1, 100), Line(2, 300, 2, 0), Line(3, 100, 3, 0)];

        var paid = PaymentSplitter.Split([new(December, heads)], Rupees(300), C);

        Assert.Equal([100, 150, 50], InRupees(paid));
    }

    [Fact]
    public void Many_heads_share_Others_by_what_they_owe()
    {
        var heads = Enumerable.Range(1, 40).Select(i => Line(i, 100, i)).ToArray();

        var paid = InRupees(PaymentSplitter.Split([new(December, heads)], Rupees(1010), C, othersPercent: 10));

        // 25 rupees and a quarter each: the 10 left over go to the last 10 heads.
        Assert.Equal(Enumerable.Repeat(25L, 30).Concat(Enumerable.Repeat(26L, 10)), paid);
    }

    [Theory]
    [InlineData(A)]
    [InlineData(B)]
    [InlineData(C)]
    public void A_very_large_amount_stays_exact(SplitMode mode)
    {
        const long Huge = 30_000_000_000_000_000;
        FeeLine[] heads =
        [
            new(1, Money.FromRupees(Huge), 1, 50),
            new(2, Money.FromRupees(Huge), 2),
            new(3, Money.FromRupees(Huge), 3),
        ];

        var paid = PaymentSplitter.Split([new(December, heads)], Money.FromRupees(Huge + 1), mode, 50);

        Assert.Equal(Huge + 1, InRupees(paid).Sum());
    }

    [Fact]
    public void Wrong_input_is_refused()
    {
        DueDateFees[] one = [new(December, [Line(1, 100)])];

        Assert.ThrowsAny<ArgumentException>(() => PaymentSplitter.Split(one, Rupees(101), A));
        Assert.ThrowsAny<ArgumentException>(() => PaymentSplitter.Split(one, Rupees(-1), A));
        Assert.ThrowsAny<ArgumentException>(() => PaymentSplitter.Split(one, new Money(50), A));
        Assert.ThrowsAny<ArgumentException>(() => PaymentSplitter.Split(one, Money.Zero, (SplitMode)3));
        Assert.ThrowsAny<ArgumentException>(() => PaymentSplitter.Split(one, Money.Zero, C, 101));
        Assert.ThrowsAny<ArgumentException>(
            () => PaymentSplitter.Split([new(December, [new(1, new Money(150))])], Money.Zero, A));
        Assert.ThrowsAny<ArgumentException>(
            () => PaymentSplitter.Split([new(December, [Line(1, 100, 1, 101)])], Money.Zero, C));
        Assert.ThrowsAny<ArgumentException>(
            () => PaymentSplitter.Split([new(December, [Line(1, 100), Line(1, 100)])], Money.Zero, A));
        Assert.ThrowsAny<ArgumentException>(
            () => PaymentSplitter.Split(
                [new(December, [Line(1, 100)]), new(November, [Line(2, 100)])], Money.Zero, A));
    }

    // ₹2,150 pays November in full (1,550) and 600 of December, all of it to the first head.
    [Fact]
    public void The_principal_can_move_money_inside_the_part_paid_month()
    {
        var paid = Override(2150, (4, 100), (5, 500));

        Assert.Equal([1000, 500, 50, 100, 500, 0], InRupees(paid));
    }

    // TEST-079. ₹2,000 gives December 450 and 0. ₹2,750 gives it 1,000 and 200.
    [Theory]
    [InlineData(2000, 1, 900, 4, 550)] // takes money from the older month: skips it
    [InlineData(2000, 3, 0, 4, 500)] // takes money from the older fine
    [InlineData(2000, 6, 40, 4, 410)] // fills the newer fine early
    [InlineData(2750, 4, 1001, 5, 199)] // more than the head owes
    [InlineData(2000, 4, 460, 5, -10)] // below zero
    [InlineData(2000, 4, 301, 5, 150)] // the total goes up
    [InlineData(2000, 4, 299, 5, 150)] // the total goes down
    [InlineData(2000, 99, 0, 4, 450)] // no such line
    public void An_override_outside_the_limits_is_refused(
        int amount, long firstId, int first, long secondId, int second) =>
        Assert.Throws<ArgumentException>(() => Override(amount, (firstId, first), (secondId, second)));

    [Fact]
    public void An_override_in_paise_is_refused() =>
        Assert.Throws<ArgumentException>(() => PaymentSplitter.ApplyOverride(
            TwoMonths(), Rupees(2000), A, 0,
            new Dictionary<long, Money> { [4] = new(449_50), [5] = new(50) }));

    [Theory]
    [InlineData(0)]
    [InlineData(1550)] // ends exactly on a month, so no month is part paid
    [InlineData(1520)] // only the fine is part paid
    public void With_no_part_paid_month_nothing_can_move(int amount)
    {
        Assert.Throws<ArgumentException>(() => Override(amount, (4, 10)));
        Assert.Equal(PaymentSplitter.Split(TwoMonths(), Rupees(amount), A), Override(amount));
    }

    // TEST-076: the answer is compared with the exact shares, worked out here a different way.
    [Theory]
    [InlineData(A)]
    [InlineData(B)]
    [InlineData(C)]
    public void One_hundred_thousand_random_payments(SplitMode mode)
    {
        var random = new Random(28 + (int)mode);

        for (var run = 0; run < 100_000; run++)
        {
            var others = random.Next(101);
            var id = 0;
            var dues = Enumerable.Range(0, random.Next(1, 4))
                .Select(month => new DueDateFees(
                    November.AddMonths(month),
                    [.. Enumerable.Range(0, random.Next(1, 7)).Select(_ => Line(
                        ++id,
                        random.Next(10) == 0 ? 0 : random.Next(1, run % 2 == 0 ? 20 : 100_000),
                        random.Next(100),
                        random.Next(3) == 0 ? null : random.Next(4) == 0 ? 0 : random.Next(101)))],
                    random.Next(3) == 0 ? Line(++id, random.Next(201)) : null))
                .ToList();
            var all = dues.Sum(due => InRupees(due.Heads).Sum() + (due.LateFine?.Owed.Paise ?? 0) / 100);
            var amount = random.NextInt64(all + 1);

            var paid = PaymentSplitter.Split(dues, Rupees(amount), mode, others);
            var got = paid.ToDictionary(line => line.LineId, line => line.Amount.Paise / 100);

            Assert.True(paid.Count == id && got.Values.Sum() == amount, $"run {run}: total");
            Assert.True(paid.All(line => line.Amount.Paise % 100 == 0), $"run {run}: paise");

            var left = amount;
            foreach (var due in dues)
            {
                var owed = InRupees(due.Heads).ToArray();
                var parts = due.Heads.Select(head => got[head.Id]).ToArray();
                var share = Math.Min(left, owed.Sum());

                // Order is kept: a date takes all it can before any later line gets money.
                Assert.True(parts.Sum() == share, $"run {run}: order");
                Assert.True(parts.Zip(owed).All(p => p.First >= 0 && p.First <= p.Second), $"run {run}: owed");
                Assert.True(IsWithinARupee(due.Heads, owed, parts, share, mode, others), $"run {run}: rounding");
                left -= share;

                if (due.LateFine is { } fine)
                {
                    var part = Math.Min(left, fine.Owed.Paise / 100);
                    Assert.True(got[fine.Id] == part, $"run {run}: fine");
                    left -= part;
                }
            }
        }
    }

    // Mode A is checked exactly. For B and C, the heads are filled in the order they become full:
    // the smallest owed/weight first. Each part must be less than ₹1 from the exact share.
    private static bool IsWithinARupee(
        IReadOnlyList<FeeLine> heads, long[] owed, long[] parts, long amount, SplitMode mode, int others)
    {
        var order = Enumerable.Range(0, owed.Length).OrderBy(i => heads[i].Priority).ToList();

        if (mode == A)
        {
            var rest = amount;
            return order.All(i =>
            {
                var part = Math.Min(rest, owed[i]);
                rest -= part;
                return parts[i] == part;
            });
        }

        BigInteger unnamed = Math.Max(1, owed.Where((_, i) => heads[i].SplitPercent is null).Sum());
        var weights = owed
            .Select((o, i) => mode == B ? o : heads[i].SplitPercent is { } p ? p * unnamed : others * (BigInteger)o)
            .ToArray();

        var open = order.Where(i => owed[i] > 0).ToList();
        BigInteger left = amount;

        while (open.Count > 0)
        {
            var use = open.Any(i => weights[i] > 0) ? weights : [.. owed.Select(o => (BigInteger)o)];
            var total = open.Aggregate(BigInteger.Zero, (sum, i) => sum + use[i]);
            var next = open.Where(i => use[i] > 0)
                .Aggregate((best, i) => owed[i] * use[best] < owed[best] * use[i] ? i : best);

            if (left * use[next] < owed[next] * total)
            {
                return open.All(i => BigInteger.Abs((parts[i] * total) - (left * use[i])) < total);
            }

            if (parts[next] != owed[next])
            {
                return false;
            }

            left -= owed[next];
            open.Remove(next);
        }

        return true;
    }

    // Lines 1 to 3 are November: 1,000, 500 and a ₹50 fine. Lines 4 to 6 are December, with a ₹60 fine.
    private static DueDateFees[] TwoMonths() =>
    [
        new(November, [Line(1, 1000, 1), Line(2, 500, 2)], Line(3, 50)),
        new(December, [Line(4, 1000, 1), Line(5, 500, 2)], Line(6, 60)),
    ];

    private static IReadOnlyList<PaidLine> Override(int amount, params (long Id, int Rupees)[] changes) =>
        PaymentSplitter.ApplyOverride(
            TwoMonths(), Rupees(amount), A, 0,
            changes.ToDictionary(change => change.Id, change => Rupees(change.Rupees)));

    private static FeeLine Line(long id, long rupees, int priority = 0, int? percent = null) =>
        new(id, Rupees(rupees), priority, percent);

    private static Money Rupees(long rupees) => Money.FromRupees(rupees);

    private static IEnumerable<long> InRupees(IEnumerable<PaidLine> paid) =>
        paid.Select(line => line.Amount.Paise / 100);

    private static IEnumerable<long> InRupees(IEnumerable<FeeLine> lines) =>
        lines.Select(line => line.Owed.Paise / 100);
}
