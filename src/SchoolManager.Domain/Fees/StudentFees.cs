using SchoolManager.Domain.Amounts;

namespace SchoolManager.Domain.Fees;

/// <summary>One due date of a class's fee plan (TBL-27).</summary>
/// <param name="PeriodEnd">The last day of the month, term or year that the fee is for.</param>
public sealed record PlannedFee(
    long Id, long FeeTypeId, string Label, DateOnly DueOn, DateOnly PeriodEnd, Money Amount, bool NewStudentsOnly);

/// <summary>What decides which fees of the class one student pays in one school year.</summary>
/// <param name="IsNew">Admitted in this school year.</param>
/// <param name="OptedOut">The fee types this student does not pay (TBL-28).</param>
public sealed record StudentYear(DateOnly JoinedOn, bool IsNew, DateOnly? LeftOn, IReadOnlySet<long> OptedOut);

/// <summary>A fee of the plan, on the day this student has to pay it.</summary>
public sealed record StudentFee(PlannedFee Planned, DateOnly DueOn);

/// <summary>RULE-24: turns a class's fee plan into what one student owes.</summary>
public static class StudentFees
{
    private const int MonthsInYear = 12;

    /// <param name="fullYear">The school's choice for mid-year joiners. False is "from the joining month".</param>
    /// <param name="feesStart">Nothing due before this day is owed: previous dues cover it (DEC-32).</param>
    public static IReadOnlyList<StudentFee> For(
        IEnumerable<PlannedFee> plan, StudentYear student, bool fullYear, DateOnly feesStart)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(student);

        return plan
            .Where(fee => !student.OptedOut.Contains(fee.FeeTypeId)
                && (student.IsNew || !fee.NewStudentsOnly)
                // The month or term the student joins in is charged in full (DEC-54).
                && (fullYear || fee.PeriodEnd >= student.JoinedOn))
            // Nobody is late on the first day.
            .Select(fee => new StudentFee(fee, DueOn(fee.DueOn, student.JoinedOn)))
            .Where(fee => fee.DueOn >= feesStart && !(fee.DueOn > student.LeftOn))
            .ToList();
    }

    /// <summary>The plan's due date, or the joining day if that is later (DEC-32).</summary>
    public static DateOnly DueOn(DateOnly planned, DateOnly joinedOn) => planned < joinedOn ? joinedOn : planned;

    /// <summary>
    /// Whether leaving cancels an unpaid fee: only if neither its own due date nor that of the class's plan
    /// has come by the leaving date (RULE-24, DEC-68).
    /// </summary>
    /// <param name="planned">Null for a fee that is not from the class's plan.</param>
    /// <param name="leftOn">Null for a student who has not left.</param>
    public static bool EndsWithLeaving(DateOnly dueOn, DateOnly? planned, DateOnly? leftOn) =>
        dueOn > leftOn && !(planned <= leftOn);

    /// <summary>The last day a fee is for. Each fee is due in the first month of its period (DEC-53).</summary>
    /// <param name="dueDates">How many due dates the plan has in the year.</param>
    public static DateOnly PeriodEnd(DateOnly dueOn, int dueDates)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(dueDates, 1);

        return new DateOnly(dueOn.Year, dueOn.Month, 1).AddMonths(MonthsInYear / dueDates).AddDays(-1);
    }

    /// <summary>GST on what is left after discounts (RULE-02, step 4).</summary>
    public static Money Gst(Money afterDiscounts, int basisPoints) => Rounding.Percent(afterDiscounts, basisPoints);
}
