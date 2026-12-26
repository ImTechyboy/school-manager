using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Data.Connection;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Data.Repositories;

/// <summary>The unpaid list (RULE-29, UI-15).</summary>
public sealed partial class StudentRepository : IUnpaidFees
{
    public Result<UnpaidList> ReadUnpaid() => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;
        var today = clock.Today;

        if (ReceiptRepository.School(unit) is not { } school)
        {
            return Refuse<UnpaidList>("The school is not set up yet.");
        }

        // The saved late fines are left out: they are worked out again for today below (DEC-73). The +
        // keeps the index on due_date out: with 5,000 students that way takes about three times as long.
        var dues = Query<(long Student, string DueOn, long Paise, long Finable)>(
                unit,
                """
                WITH fees AS MATERIALIZED (
                    SELECT student_id, due_date, source, net_paise - paid_paise AS owed FROM v_charge_balance
                    WHERE +due_date <= @today AND source <> 'LATE_FINE')
                SELECT student_id, due_date, sum(owed), max(source IN ('PLAN', 'TRANSPORT')) FROM fees
                WHERE owed > 0 GROUP BY student_id, due_date;
                """,
                new { today = Date(today) })
            .ToList();
        var fines = LateFineRepository.WorkOut(
            unit, dues.Where(row => row.Finable == 1).Select(row => (row.Student, row.DueOn)), today);
        var owed = dues.Select(row => (row.Student, DueOn: Day(row.DueOn), Owed: new Money(row.Paise)))
            .Concat(fines.SelectMany(student => student.Value
                .Where(fine => fine.Owed > Money.Zero && fine.DueOn <= today)
                .Select(fine => (Student: student.Key, fine.DueOn, fine.Owed))))
            .GroupBy(row => row.Student)
            .ToDictionary(
                student => student.Key,
                student => (Oldest: student.Min(row => row.DueOn), Total: student.Aggregate(Money.Zero, (sum, row) => sum + row.Owed)));

        var order = new Dictionary<string, int>();
        var rows = new List<UnpaidStudent>(owed.Count);

        foreach (var row in Query<UnpaidRow>(
            unit,
            $"""
            SELECT s.id AS Id, s.admission_no AS AdmissionNo, s.full_name AS Name, s.name_hindi AS Hindi,
                {GroupName} || ' ' || c.name AS Class, l.id AS ClassId, l.name AS Level, s.status AS Status, s.left_on AS LeftOn,
                g.full_name AS Parent, g.phone AS Phone
            FROM student s {LatestEnrolment}
            LEFT JOIN guardian g ON g.student_id = s.id AND g.is_primary = 1
            ORDER BY {ListOrder};
            """,
            new { }))
        {
            if (!owed.TryGetValue(row.Id, out var due))
            {
                continue;
            }

            var name = row.Class ?? "";
            order.TryAdd(name, order.Count);
            rows.Add(new UnpaidStudent(
                row.Id, row.AdmissionNo, row.Name, row.Hindi, name, row.ClassId, row.Level, order[name], row.Status != "ACTIVE",
                row.Parent, row.Phone, due.Oldest, today.DayNumber - due.Oldest.DayNumber, due.Total)
            {
                LeftOn = row.LeftOn is null ? null : Day(row.LeftOn),
            });
        }

        return Result.Success(new UnpaidList(today, school, unit.Settings.Get(Settings.ReceiptHindi), rows));
    });

    private sealed class UnpaidRow
    {
        public long Id { get; set; }

        public string AdmissionNo { get; set; } = "";

        public string Name { get; set; } = "";

        public string? Hindi { get; set; }

        public string? Class { get; set; }

        public long? ClassId { get; set; }

        public string? Level { get; set; }

        public string Status { get; set; } = "";

        public string? LeftOn { get; set; }

        public string? Parent { get; set; }

        public string? Phone { get; set; }
    }
}
