using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Attendance;
using SchoolManager.Domain.Payroll;
using Xunit;

namespace SchoolManager.Domain.Tests;

/// <summary>TEST-179, TEST-180 and TEST-181: working out a payslip (TASK-075, RULE-39, RULE-13).</summary>
public sealed class PayslipCalculatorTests
{
    private static readonly Money Thirty = Money.FromRupees(30_000);

    private static SalaryPart Basic(long rupees = 30_000, bool reduces = true) =>
        new(1, "Basic", PartKind.Earning, true, Money.FromRupees(rupees), null, reduces);

    private static SalaryPart Percent(string name, int bp, PartKind kind = PartKind.Earning) =>
        new(2, name, kind, false, Money.Zero, bp, true);

    // Every day of the month, final, with the given statuses on the given days of the month and Present on the rest.
    private static PayslipInput Month(
        int year, int month, IReadOnlyList<SalaryPart> parts, Dictionary<int, DayStatus>? marks = null, int from = 1, int? to = null,
        IReadOnlyList<PayslipAdvance>? advances = null)
    {
        var last = to ?? DateTime.DaysInMonth(year, month);
        var days = Enumerable.Range(from, last - from + 1)
            .Select(d => new PayslipDay(new DateOnly(year, month, d), true, marks is not null && marks.TryGetValue(d, out var s) ? s : DayStatus.Present))
            .ToList();

        return new(year, month, [new EmployedSpan(new DateOnly(year, month, from), new DateOnly(year, month, last))], days, parts, advances ?? []);
    }

    private static Money Line(PayslipResult result, string name) => result.Lines.Single(line => line.Name == name).Amount;

    [Fact]
    public void Basic_of_30000_in_a_30_day_month_with_1_Absent_and_1_Half_day_pays_28500()
    {
        var result = PayslipCalculator.Calculate(Month(
            2027, 4, [Basic()], new() { [3] = DayStatus.Absent, [9] = DayStatus.HalfDay }));

        // 30 days - 1 Absent - half of 1 Half day = 28.5 days = 57 half days.
        Assert.Equal(57, result.PayableHalfDays);
        Assert.Equal(Money.FromRupees(28_500), Line(result, "Basic"));
        Assert.Equal(Money.FromRupees(28_500), result.Net);
    }

    [Fact]
    public void Being_late_five_times_changes_nothing()
    {
        var plain = PayslipCalculator.Calculate(Month(2027, 4, [Basic()], new() { [3] = DayStatus.Absent, [9] = DayStatus.HalfDay }));
        var late = PayslipCalculator.Calculate(Month(
            2027, 4, [Basic()],
            new() { [3] = DayStatus.Absent, [9] = DayStatus.HalfDay, [10] = DayStatus.Late, [11] = DayStatus.Late, [12] = DayStatus.Late, [13] = DayStatus.Late, [14] = DayStatus.Late }));

        Assert.Equal(plain.Net, late.Net);
        Assert.Equal(plain.PayableHalfDays, late.PayableHalfDays);
    }

    [Fact]
    public void An_advance_recovery_larger_than_net_pay_takes_only_the_net_pay_and_carries_the_rest()
    {
        var advance = new PayslipAdvance(7, new DateOnly(2027, 1, 5), Money.FromRupees(50_000), Money.FromRupees(40_000));

        var result = PayslipCalculator.Calculate(Month(2027, 4, [Basic()], advances: [advance]));

        Assert.Equal(Money.Zero, result.Net);
        Assert.Equal(Thirty, result.Advances.Single().Recovered);
        Assert.Equal(Money.FromRupees(20_000), result.Advances.Single().StillLeft);
    }

    [Theory]
    [InlineData(2027, 2, 28)]
    [InlineData(2028, 2, 29)]
    [InlineData(2027, 4, 30)]
    [InlineData(2027, 5, 31)]
    public void A_full_month_of_any_length_pays_the_whole_amount(int year, int month, int days)
    {
        var result = PayslipCalculator.Calculate(Month(year, month, [Basic()]));

        Assert.Equal(days, result.DaysInMonth);
        Assert.Equal(2 * days, result.PayableHalfDays);
        Assert.Equal(Thirty, result.Net);
    }

    [Theory]
    [InlineData(2027, 2, 28)]
    [InlineData(2028, 2, 29)]
    [InlineData(2027, 5, 31)]
    public void One_day_of_pay_is_the_amount_divided_by_the_days_of_that_month(int year, int month, int days)
    {
        var result = PayslipCalculator.Calculate(Month(year, month, [Basic(31_000)], new() { [1] = DayStatus.Absent }));

        // 31,000 x (2 x days - 2) / (2 x days), rounded once to the rupee.
        var expected = Rounding.Share(Money.FromRupees(31_000), new Money((2 * days) - 2), new Money(2 * days));
        Assert.Equal(expected, Line(result, "Basic"));
    }

    [Fact]
    public void Joining_on_the_16th_pays_only_the_days_in_between()
    {
        var result = PayslipCalculator.Calculate(Month(2027, 4, [Basic()], from: 16));

        // 15 of 30 days.
        Assert.Equal(30, result.PayableHalfDays);
        Assert.Equal(Money.FromRupees(15_000), Line(result, "Basic"));
    }

    [Fact]
    public void Leaving_on_the_10th_and_coming_back_on_the_20th_leaves_out_the_days_between()
    {
        var days = Enumerable.Range(1, 30).Where(d => d is <= 10 or >= 20)
            .Select(d => new PayslipDay(new DateOnly(2027, 4, d), true, DayStatus.Present)).ToList();
        var input = new PayslipInput(
            2027, 4, [new EmployedSpan(new DateOnly(2027, 4, 1), new DateOnly(2027, 4, 10)), new EmployedSpan(new DateOnly(2027, 4, 20), new DateOnly(2027, 4, 30))],
            days, [Basic()], []);

        // 10 + 11 = 21 days of 30.
        Assert.Equal(Money.FromRupees(21_000), Line(PayslipCalculator.Calculate(input), "Basic"));
    }

    [Fact]
    public void A_person_who_is_absent_all_month_is_paid_nothing()
    {
        var marks = Enumerable.Range(1, 30).ToDictionary(d => d, _ => DayStatus.Absent);

        var result = PayslipCalculator.Calculate(Month(2027, 4, [Basic(), Percent("HRA", 4000)], marks));

        Assert.Equal(0, result.PayableHalfDays);
        Assert.Equal(Money.Zero, result.Earnings);
        Assert.Equal(Money.Zero, result.Net);
    }

    [Fact]
    public void A_percentage_part_is_worked_out_on_the_reduced_Basic()
    {
        // Basic 30,000 less 3 Absent days is 27,000. 40% of that is 10,800, not 40% of 30,000.
        var marks = new Dictionary<int, DayStatus> { [1] = DayStatus.Absent, [2] = DayStatus.Absent, [3] = DayStatus.Absent };

        var result = PayslipCalculator.Calculate(Month(2027, 4, [Percent("HRA", 4000), Basic()], marks));

        Assert.Equal(Money.FromRupees(27_000), Line(result, "Basic"));
        Assert.Equal(Money.FromRupees(10_800), Line(result, "HRA"));
    }

    [Fact]
    public void A_part_that_does_not_reduce_with_absence_is_paid_in_full_but_not_before_joining()
    {
        var allowance = new SalaryPart(3, "Conveyance", PartKind.Earning, false, Money.FromRupees(1_000), null, false);
        var marks = new Dictionary<int, DayStatus> { [20] = DayStatus.Absent };

        var result = PayslipCalculator.Calculate(Month(2027, 4, [Basic(), allowance], marks, from: 16));

        Assert.Equal(Money.FromRupees(500), Line(result, "Conveyance"));
    }

    [Fact]
    public void Each_amount_is_rounded_once_to_the_rupee_and_half_a_rupee_goes_up()
    {
        // 10,001 x 57 / 60 = 9,500.95 -> 9,501.
        var result = PayslipCalculator.Calculate(Month(2027, 4, [Basic(10_001)], new() { [3] = DayStatus.Absent, [9] = DayStatus.HalfDay }));

        Assert.Equal(Money.FromRupees(9_501), Line(result, "Basic"));
        Assert.All(result.Lines, line => Assert.Equal(0, line.Amount.Paise % 100));
    }

    [Fact]
    public void A_deduction_part_is_taken_off_and_may_be_a_percentage()
    {
        var result = PayslipCalculator.Calculate(Month(2027, 4, [Basic(), Percent("PF", 1200, PartKind.Deduction)]));

        Assert.Equal(Money.FromRupees(3_600), result.Deductions);
        Assert.Equal(Money.FromRupees(26_400), result.Net);
    }

    [Fact]
    public void The_older_advance_is_taken_first_and_paise_are_kept_on_advances_only()
    {
        var older = new PayslipAdvance(1, new DateOnly(2027, 1, 5), new Money(2_000_050), Money.FromRupees(15_000));
        var newer = new PayslipAdvance(2, new DateOnly(2027, 2, 5), Money.FromRupees(40_000), Money.FromRupees(20_000));

        var result = PayslipCalculator.Calculate(Month(2027, 4, [Basic()], advances: [newer, older]));

        Assert.Equal([1L, 2L], result.Advances.Select(a => a.AdvanceId));
        Assert.Equal(Money.FromRupees(15_000), result.Advances[0].Recovered);
        Assert.Equal(Money.FromRupees(15_000), result.Advances[1].Recovered);
        Assert.Equal(Money.Zero, result.Net);

        var small = PayslipCalculator.Calculate(Month(2027, 4, [Basic()], advances: [older with { Left = new Money(1_234_550), MonthlyRecovery = Money.FromRupees(50_000) }]));
        Assert.Equal(new Money(1_234_550), small.Advances.Single().Recovered);
        Assert.Equal(Money.Zero, small.Advances.Single().StillLeft);
    }

    [Fact]
    public void A_day_that_is_not_final_is_read_through_the_day_rules_and_a_final_day_as_stored()
    {
        // 5 April 2027 is a Monday. A hand mark of Absent on a holiday is paid as the holiday.
        var holiday = new DayFacts(new DateOnly(2027, 4, 5), new HashSet<int> { 7 }, true, LeaveOnDay.None, DayStatus.Absent, null, []);
        var open = new PayslipDay(new DateOnly(2027, 4, 5), false, DayStatus.Absent, holiday);
        var final = new PayslipDay(new DateOnly(2027, 4, 6), true, DayStatus.Absent, holiday);
        var input = new PayslipInput(
            2027, 4, [new EmployedSpan(new DateOnly(2027, 4, 5), new DateOnly(2027, 4, 6))], [open, final], [Basic(30_000)], []);

        var result = PayslipCalculator.Calculate(input);

        // The open day counts as a holiday (2 half days), the final one as stored: Absent (0).
        Assert.Equal(2, result.PayableHalfDays);
    }

    [Fact]
    public void A_day_without_an_entry_is_named_and_refused()
    {
        var input = Month(2027, 4, [Basic()]);
        var short1 = input with { Days = [.. input.Days.Where(d => d.Day.Day != 12)] };

        Assert.Equal([new DateOnly(2027, 4, 12)], PayslipCalculator.MissingDays(short1));
        Assert.Throws<ArgumentException>(() => PayslipCalculator.Calculate(short1));
    }

    [Fact]
    public void Deductions_larger_than_earnings_leave_no_room_for_an_advance()
    {
        var advance = new PayslipAdvance(1, new DateOnly(2027, 1, 5), Money.FromRupees(5_000), Money.FromRupees(1_000));
        var result = PayslipCalculator.Calculate(Month(2027, 4, [Basic(), Percent("Fine", 10000, PartKind.Deduction), Percent("Levy", 10000, PartKind.Deduction)], advances: [advance]));

        Assert.True(result.NetBeforeAdvances.Paise < 0);
        Assert.Equal(Money.Zero, result.Advances.Single().Recovered);
        Assert.Equal(Money.FromRupees(5_000), result.Advances.Single().StillLeft);
    }
}
