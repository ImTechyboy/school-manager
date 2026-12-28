using System.Globalization;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Domain.Fees;

/// <summary>One stretch of a student's bus stop (TBL-65) with the monthly fee of that stop.</summary>
/// <param name="To">The last day on the stop, or null while it goes on.</param>
public sealed record BusSpell(DateOnly From, DateOnly? To, Money Fee);

/// <summary>The bus fee of one month: what to call it, when it is due, how much, and the last day of the month.</summary>
public sealed record BusMonth(string Label, DateOnly DueOn, Money Fee, DateOnly PeriodEnd);

/// <summary>RULE-24 and RULE-38: the bus fee a student owes for each month of the school year.</summary>
public static class BusFees
{
    /// <summary>
    /// DEC-135: a month is charged in full when the student has a stop on the 1st of it, or gets one later in that month
    /// (a stop that starts mid-month is charged for the whole month). The fee is the monthly fee of the stop on the 1st,
    /// or of the first stop that starts later in the month. A stop changed mid-month counts from the next month, and a bus
    /// stopped mid-month is still charged for that month. A month that was billed never changes (RULE-38).
    /// </summary>
    /// <param name="planDue">The due date of a month in the class's own monthly fees, or null if the class has none.</param>
    /// <param name="feesStart">Nothing due before this day is owed: previous dues cover it (DEC-32).</param>
    public static IReadOnlyList<BusMonth> For(
        IReadOnlyList<BusSpell> spells, DateOnly yearStart, DateOnly yearEnd, StudentYear student, DateOnly feesStart,
        Func<DateOnly, DateOnly?> planDue)
    {
        ArgumentNullException.ThrowIfNull(spells);
        ArgumentNullException.ThrowIfNull(student);
        ArgumentNullException.ThrowIfNull(planDue);

        var months = new List<BusMonth>();

        if (spells.Count == 0)
        {
            return months;
        }

        for (var first = new DateOnly(yearStart.Year, yearStart.Month, 1); first <= yearEnd; first = first.AddMonths(1))
        {
            var last = first.AddMonths(1).AddDays(-1);
            var spell = spells.FirstOrDefault(one => one.From <= first && (one.To is null || one.To >= first))
                ?? spells.Where(one => one.From > first && one.From <= last).OrderBy(one => one.From).FirstOrDefault();

            if (spell is null)
            {
                continue;
            }

            // Nobody is late on the first day: due on the joining day or the day the stop starts, if that is later (DEC-32).
            var natural = planDue(first) ?? first;
            var due = Latest(natural, student.JoinedOn, spell.From);

            if (due < feesStart || due > student.LeftOn)
            {
                continue;
            }

            months.Add(new BusMonth(first.ToString("MMMM", CultureInfo.InvariantCulture), due, spell.Fee, last));
        }

        return months;
    }

    private static DateOnly Latest(DateOnly one, DateOnly two, DateOnly three) =>
        new[] { one, two, three }.Max();
}
