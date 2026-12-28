using System.Globalization;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Domain.Fees;

/// <summary>One stretch of a student's bus stop (TBL-65) with the monthly fee of that stop.</summary>
/// <param name="To">The last day on the stop, or null while it goes on.</param>
public sealed record BusSpell(DateOnly From, DateOnly? To, Money Fee);

/// <summary>The bus fee of one month: what to call it, when it is due and how much.</summary>
public sealed record BusMonth(string Label, DateOnly DueOn, Money Fee);

/// <summary>RULE-24 and RULE-38: the bus fee a student owes for each month of the school year.</summary>
public static class BusFees
{
    /// <summary>
    /// A month is charged when the student has a stop on the day that decides it, or gets one later in the month.
    /// That day is the first of the month, or today if it is later and the month is not over: a stop changed
    /// before the month's due date counts for that month, and one changed after it only from the next month, because
    /// a billed month never changes (RULE-38). The fee is the monthly fee of that stop.
    /// </summary>
    /// <param name="planDue">The due date of a month in the class's own monthly fees, or null if the class has none.</param>
    /// <param name="feesStart">Nothing due before this day is owed: previous dues cover it (DEC-32).</param>
    public static IReadOnlyList<BusMonth> For(
        IReadOnlyList<BusSpell> spells, DateOnly yearStart, DateOnly yearEnd, StudentYear student, DateOnly feesStart, DateOnly today,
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
            var decides = today > last ? first : today > first ? today : first;
            var spell = spells.FirstOrDefault(one => one.From <= decides && (one.To is null || one.To >= decides))
                ?? spells.Where(one => one.From > decides && one.From <= last).OrderBy(one => one.From).FirstOrDefault();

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

            months.Add(new BusMonth(first.ToString("MMMM", CultureInfo.InvariantCulture), due, spell.Fee));
        }

        return months;
    }

    private static DateOnly Latest(DateOnly one, DateOnly two, DateOnly three) =>
        new[] { one, two, three }.Max();
}
