using SchoolManager.Application.Common;
using SchoolManager.Data.Connection;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;

namespace SchoolManager.Data.Repositories;

/// <summary>The bus fee of each month, from the student's stop (RULE-24, RULE-38, TASK-072).</summary>
public sealed partial class ChargeRepository
{
    /// <summary>What making the bus fees needs, read once for all the students.</summary>
    private sealed record BusSetupData(long HeadId, DateOnly YearStart, DateOnly YearEnd, ILookup<long, BusSpell> Spells);

    // Null when the school has no Transport fee type or nobody in this scope has a stop.
    private static BusSetupData? BusSetup(UnitOfWork unit, long year, object scope)
    {
        if (Query<long?>(unit, "SELECT id FROM fee_head WHERE kind = 'TRANSPORT';").SingleOrDefault() is not { } head)
        {
            return null;
        }

        var years = Query<(string Start, string End)>(
            unit, "SELECT start_date, end_date FROM academic_year WHERE id = @year;", new { year }).Single();
        var spells = Query<(long Enrolment, string From, string? To, long Fee)>(
                unit,
                """
                SELECT t.enrolment_id, t.from_date, t.to_date, b.monthly_fee_paise
                FROM student_transport t JOIN bus_stop b ON b.id = t.bus_stop_id
                JOIN enrolment e ON e.id = t.enrolment_id JOIN class_section s ON s.id = e.class_section_id
                WHERE e.academic_year_id = @year AND (@studentId IS NULL OR e.student_id = @studentId)
                  AND (@all OR s.class_level_id IN @classIds) AND e.id > @after;
                """,
                scope)
            .ToLookup(row => row.Enrolment, row => new BusSpell(Date(row.From), row.To is { } to ? Date(to) : null, new Money(row.Fee)));

        return new BusSetupData(head, Date(years.Start), Date(years.End), spells);
    }

    // Makes the months that are missing, changes the fee of unbilled months, and cancels unbilled months that no longer fit.
    // A month that is billed (its due date has come, or money was paid towards it) never changes (RULE-38).
    private static (int Made, int Cancelled) FitBus(
        UnitOfWork unit, IClock clock, CurrentUser user, Student student, BusSetupData bus, IEnumerable<PlannedFee> plan,
        List<Charge> live, Dictionary<long, int> gst, DateOnly feesStart, DateOnly today,
        DateOnly? back = null)
    {
        var existing = live.Where(charge => !charge.FromPlan && charge.FeeTypeId == bus.HeadId).ToList();
        var spells = bus.Spells[student.Enrolment].ToList();

        if (spells.Count == 0 && existing.Count == 0)
        {
            return (0, 0);
        }

        var monthly = plan.Where(fee => fee.PeriodEnd == new DateOnly(fee.DueOn.Year, fee.DueOn.Month, 1).AddMonths(1).AddDays(-1)).ToList();
        var wanted = student.Year.OptedOut.Contains(bus.HeadId)
            ? []
            : BusFees.For(
                spells, bus.YearStart, bus.YearEnd, student.Year, feesStart,
                first => monthly.Where(fee => fee.DueOn.Year == first.Year && fee.DueOn.Month == first.Month).Select(fee => (DateOnly?)fee.DueOn).Min());

        bool Unbilled(Charge charge) => charge.DueOn > today && !charge.PaidTowards;

        // Unbilled months that the student no longer has a stop for.
        var gone = existing
            .Where(charge => Unbilled(charge) && wanted.All(month => month.Label != charge.Label))
            .Select(charge => (charge, NoLongerRides))
            .ToList();

        if (gone.Count > 0)
        {
            Cancel(unit, clock, user, student, gone);
        }

        // Unbilled months with another fee now (a stop was changed, or its fee).
        var changed = existing
            .Where(charge => Unbilled(charge) && wanted.FirstOrDefault(month => month.Label == charge.Label) is { } month && month.Fee.Paise != charge.Gross)
            .ToList();

        if (changed.Count > 0)
        {
            Execute(
                unit,
                """
                UPDATE charge SET gross_paise = @gross, sibling_discount_paise = 0, adjusted_paise = 0, gst_paise = 0,
                    updated_at = @now, updated_by = @user, row_version = row_version + 1
                WHERE id = @Id;
                """,
                changed.Select(charge => new
                {
                    charge.Id,
                    gross = wanted.First(month => month.Label == charge.Label).Fee.Paise,
                    now = Now(clock),
                    user = user.Id,
                }).ToList());
            unit.History.Add(user, new HistoryEntry(
                "EDIT", "charge", Reason: "Bus fee changed", NewValues: new { studentId = student.Id, enrolmentId = student.Enrolment, fees = changed.Count }));
            DiscountRepository.Follow(
                unit, clock, user, "c.id IN (SELECT value FROM json_each(@ids))",
                new { ids = $"[{string.Join(',', changed.Select(charge => charge.Id))}]" });
        }

        // Unbilled months whose class due day moved: the bus fee follows it, so a family has one due date in a month (BUG-573).
        var sameDay = existing.Select(charge => charge.DueOn).ToHashSet();
        var moved = existing
            .Where(charge => Unbilled(charge) && wanted.FirstOrDefault(month => month.Label == charge.Label) is { } month
                && month.DueOn > today && month.DueOn != charge.DueOn && !sameDay.Contains(month.DueOn))
            .Select(charge => (charge.Id, On: wanted.First(month => month.Label == charge.Label).DueOn))
            .ToList();

        if (moved.Count > 0)
        {
            Execute(
                unit,
                "UPDATE charge SET due_date = @on, updated_at = @now, updated_by = @user, row_version = row_version + 1 WHERE id = @Id;",
                moved.Select(one => new { one.Id, on = Text(one.On), now = Now(clock), user = user.Id }).ToList());
            unit.History.Add(user, new HistoryEntry(
                "EDIT", "charge", Reason: "Bus fee due day changed", NewValues: new { studentId = student.Id, enrolmentId = student.Enrolment, fees = moved.Count }));
        }

        // The months that have no fee yet. One due before today is due today, so nobody is late on the day it is made.
        var has = existing.Select(charge => charge.Label).ToHashSet();
        var taken = existing.Select(charge => charge.DueOn).ToHashSet();
        var missing = new List<(BusMonth Month, DateOnly DueOn)>();

        // Only the month running today and the months after it are made. A month before that was decided already: it was billed,
        // or cancelled on purpose, so it does not come back later. A student who is back gets the months from the day back, not the
        // months away (DEC-64, BUG-559, BUG-561, BUG-563).
        var since = back ?? today;

        foreach (var month in wanted.Where(month => !has.Contains(month.Label) && month.PeriodEnd >= since))
        {
            var due = month.DueOn < today ? today : month.DueOn;

            // One bus fee for each due date of a student (TBL-30).
            while (taken.Contains(due))
            {
                due = due.AddDays(1);
            }

            taken.Add(due);
            missing.Add((month, due));
        }

        if (missing.Count > 0)
        {
            var now = Now(clock);
            Execute(
                unit,
                """
                INSERT INTO charge (student_id, enrolment_id, fee_head_id, source, period_label, due_date, gross_paise, gst_paise, created_at, created_by)
                VALUES (@student, @enrolment, @type, 'TRANSPORT', @Label, @on, @gross, @gst, @now, @user);
                """,
                missing.Select(one => new
                {
                    student = student.Id,
                    enrolment = student.Enrolment,
                    type = bus.HeadId,
                    one.Month.Label,
                    on = Text(one.DueOn),
                    gross = one.Month.Fee.Paise,
                    gst = StudentFees.Gst(one.Month.Fee, gst[bus.HeadId]).Paise,
                    now,
                    user = user.Id,
                }).ToList());
            unit.History.Add(user, new HistoryEntry(
                "ADD", "charge",
                NewValues: new
                {
                    studentId = student.Id,
                    enrolmentId = student.Enrolment,
                    fees = missing.Count,
                    totalPaise = missing.Sum(one => one.Month.Fee.Paise + StudentFees.Gst(one.Month.Fee, gst[bus.HeadId]).Paise),
                    firstDue = Text(missing.Min(one => one.DueOn)),
                    lastDue = Text(missing.Max(one => one.DueOn)),
                }));
        }

        return (missing.Count, gone.Count);
    }
}
