using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Attendance;

namespace SchoolManager.Domain.Payroll;

/// <summary>Whether a part of a salary is paid or taken off (TBL-67 `kind`).</summary>
public enum PartKind
{
    Earning,
    Deduction,
}

/// <summary>
/// One part of a salary as it is on the day (TBL-67, TBL-69). A part is either a fixed amount or a percentage of the Basic.
/// </summary>
/// <param name="ComponentId">TBL-67 `id`.</param>
/// <param name="IsBasic">The one part the percentages are taken from. It is always a fixed amount.</param>
/// <param name="Amount">For a fixed part: the monthly amount. Ignored for a percentage.</param>
/// <param name="PercentOfBasicBp">For a percentage part: 100 basis points are 1 percent. Null for a fixed part.</param>
/// <param name="ReducesWithAbsence">False: absence does not reduce it, but days outside the person's time at the school still do.</param>
public sealed record SalaryPart(
    long ComponentId, string Name, PartKind Kind, bool IsBasic, Money Amount, int? PercentOfBasicBp, bool ReducesWithAbsence);

/// <summary>
/// One day of the month. A final day is read exactly as stored. A day that is not final is worked out again from its facts
/// (TASK-075 step 2, DEC-115, BUG-328), so a hand mark on a holiday, a weekly day off or approved leave is paid as that.
/// </summary>
/// <param name="Stored">The status kept in TBL-50. Used when the day is final.</param>
/// <param name="Facts">What <see cref="PunchDay.WorkOut"/> needs. Used when the day is not final.</param>
public sealed record PayslipDay(DateOnly Day, bool IsFinal, DayStatus Stored, DayFacts? Facts = null);

/// <summary>Money given early and not yet taken back (TBL-70). Older advances are taken first.</summary>
/// <param name="Left">What is still to recover. Paise are allowed (RULE-13).</param>
/// <param name="MonthlyRecovery">The most to take in one month.</param>
public sealed record PayslipAdvance(long AdvanceId, DateOnly Date, Money Left, Money MonthlyRecovery);

/// <summary>A span of days that the person was at the school, both days included.</summary>
public sealed record EmployedSpan(DateOnly From, DateOnly To);

/// <summary>Everything one payslip needs. It holds no screen, no saving and no clock.</summary>
/// <param name="Employed">The days of this month the person belonged to the school. Days outside it are not paid and are not in <see cref="Days"/>.</param>
/// <param name="Days">Exactly one entry for every employed day.</param>
public sealed record PayslipInput(
    int Year, int Month, IReadOnlyList<EmployedSpan> Employed, IReadOnlyList<PayslipDay> Days,
    IReadOnlyList<SalaryPart> Parts, IReadOnlyList<PayslipAdvance> Advances);

/// <summary>One line of a payslip (TBL-73).</summary>
public sealed record PayslipLineResult(long? ComponentId, long? AdvanceId, string Name, PartKind Kind, Money Amount);

/// <summary>What was taken for one advance, and what is still owed after it.</summary>
public sealed record AdvanceRecovery(long AdvanceId, Money Recovered, Money StillLeft);

/// <summary>
/// The worked-out payslip (TBL-72).
/// </summary>
/// <param name="PayableHalfDays">Half days that count for pay, whole month at most 2 x days in the month.</param>
/// <param name="EmployedHalfDays">Half days of the person's time at the school, before any absence.</param>
/// <param name="NetBeforeAdvances">Earnings less the deductions of the salary. Below zero means the deductions are larger than the earnings.</param>
public sealed record PayslipResult(
    int DaysInMonth, int PayableHalfDays, int EmployedHalfDays, IReadOnlyList<PayslipLineResult> Lines,
    Money Earnings, Money Deductions, Money Net, Money NetBeforeAdvances, IReadOnlyList<AdvanceRecovery> Advances);

/// <summary>RULE-39: a month's salary for one staff member, worked out in half days and whole paise.</summary>
public static class PayslipCalculator
{
    /// <summary>The employed days that have no entry in <see cref="PayslipInput.Days"/>. A run is not started while any person has one (DEC-120).</summary>
    public static IReadOnlyList<DateOnly> MissingDays(PayslipInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var have = input.Days.Select(day => day.Day).ToHashSet();

        return [.. EmployedDays(input).Where(day => !have.Contains(day))];
    }

    public static PayslipResult Calculate(PayslipInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var days = DateTime.DaysInMonth(input.Year, input.Month);
        var employed = EmployedDays(input);
        Check(input, employed);

        var halfDays = input.Days.Sum(day => HalfDaysPaid(Status(day)));
        var employedHalfDays = employed.Count * 2;
        var whole = 2 * days;

        var parts = input.Parts.OrderByDescending(part => part.IsBasic).ToList();
        var lines = new List<PayslipLineResult>();
        var basic = Money.Zero;

        // The Basic first, because the percentages are worked out on the reduced Basic.
        foreach (var part in parts)
        {
            var amount = part.PercentOfBasicBp is { } bp
                ? Rounding.Percent(basic, bp)
                : Rounding.Share(part.Amount, new Money(Factor(part, halfDays, employedHalfDays)), new Money(whole));

            if (part.IsBasic)
            {
                basic = amount;
            }

            lines.Add(new(part.ComponentId, null, part.Name, part.Kind, amount));
        }

        var earnings = Sum(lines, PartKind.Earning);
        var deductions = Sum(lines, PartKind.Deduction);
        var before = earnings - deductions;

        var recoveries = Recover(input.Advances, before, lines);
        deductions = Sum(lines, PartKind.Deduction);

        return new(days, halfDays, employedHalfDays, lines, earnings, deductions, earnings - deductions, before, recoveries);
    }

    // The time of the month the part is paid for: payable half days when absence reduces it, otherwise the person's whole time at the school.
    // A percentage part is taken from the reduced Basic, so its own factor is not used.
    private static long Factor(SalaryPart part, int payable, int employed) => part.ReducesWithAbsence ? payable : employed;

    // Older advances first. Each takes the most it may and no more than what is left of the net pay. What is not taken stays owed.
    private static List<AdvanceRecovery> Recover(IReadOnlyList<PayslipAdvance> advances, Money net, List<PayslipLineResult> lines)
    {
        var room = net.Paise > 0 ? net : Money.Zero;
        var result = new List<AdvanceRecovery>();

        foreach (var advance in advances.OrderBy(a => a.Date).ThenBy(a => a.AdvanceId))
        {
            var take = new Money(Math.Min(Math.Min(advance.MonthlyRecovery.Paise, advance.Left.Paise), room.Paise));
            take = new Money(Math.Max(0, take.Paise));
            room -= take;
            result.Add(new(advance.AdvanceId, take, advance.Left - take));

            if (take.Paise > 0)
            {
                lines.Add(new(null, advance.AdvanceId, "Advance recovery", PartKind.Deduction, take));
            }
        }

        return result;
    }

    private static Money Sum(IEnumerable<PayslipLineResult> lines, PartKind kind) =>
        lines.Where(line => line.Kind == kind).Aggregate(Money.Zero, (total, line) => total + line.Amount);

    /// <summary>Whole days of a status in half days: 2 for a paid day, 1 for a half day, 0 for no pay. Late never reduces pay.</summary>
    internal static int HalfDaysPaid(DayStatus status) => status switch
    {
        DayStatus.Absent or DayStatus.UnpaidLeave => 0,
        DayStatus.HalfDay => 1,
        _ => 2,
    };

    private static DayStatus Status(PayslipDay day)
    {
        if (day.IsFinal)
        {
            return day.Stored;
        }

        return day.Facts is { } facts ? PunchDay.WorkOut(facts).Status : day.Stored;
    }

    private static List<DateOnly> EmployedDays(PayslipInput input)
    {
        var first = new DateOnly(input.Year, input.Month, 1);
        var last = new DateOnly(input.Year, input.Month, DateTime.DaysInMonth(input.Year, input.Month));
        var days = new SortedSet<DateOnly>();

        foreach (var span in input.Employed)
        {
            for (var day = span.From < first ? first : span.From; day <= (span.To > last ? last : span.To); day = day.AddDays(1))
            {
                days.Add(day);
            }
        }

        return [.. days];
    }

    private static void Check(PayslipInput input, List<DateOnly> employed)
    {
        if (input.Month is < 1 or > 12)
        {
            throw new ArgumentOutOfRangeException(nameof(input), "The month must be 1 to 12.");
        }

        var wanted = employed.ToHashSet();

        if (input.Days.Select(day => day.Day).Distinct().Count() != input.Days.Count || input.Days.Any(day => !wanted.Contains(day.Day)))
        {
            throw new ArgumentException("Every employed day needs exactly one entry, and no other day may be given.", nameof(input));
        }

        if (MissingDays(input).Count > 0)
        {
            throw new ArgumentException("A day of the person's time at the school has no entry.", nameof(input));
        }

        if (input.Parts.Count(part => part.IsBasic) > 1 || input.Parts.Any(part => part.IsBasic && part.PercentOfBasicBp is not null))
        {
            throw new ArgumentException("There is at most one Basic, and it is a fixed amount.", nameof(input));
        }
    }
}
