using System.Globalization;
using System.Text.Json;
using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Data.Connection;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;

namespace SchoolManager.Data.Repositories;

/// <summary>
/// Late fines (RULE-25). They are worked out each time, and saved as a charge only when a receipt or a
/// removal touches them. The static methods work inside a transaction that is already open.
/// </summary>
public sealed class LateFineRepository(DbConnectionFactory connections, IClock clock) : ILateFineStore
{
    private const string Dates = "yyyy-MM-dd";

    private readonly UnitOfWorkFactory _work = new(connections, clock);

    public Result Remove(
        long studentId, DateOnly dueOn, Money amount, string reason, Approval? approval, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            var fine = WorkOut(unit, studentId, clock.Today).SingleOrDefault(one => one.DueOn == dueOn);

            if (fine is null || fine.Owed == Money.Zero)
            {
                return Refuse(RemoveFineAction.NoFine);
            }

            if (amount > fine.Owed)
            {
                return Refuse(RemoveFineAction.TooMuch);
            }

            var charge = Save(unit, clock, user, studentId, fine);
            var approvedBy = AccountantLimit.Check(unit, user, approval, studentId, amount, charge);

            if (!approvedBy.IsSuccess)
            {
                return Result.Failure<bool>(approvedBy.Error!);
            }

            unit.EnsureOpen();
            var id = unit.Connection.ExecuteScalar<long>(
                """
                UPDATE charge SET adjusted_paise = adjusted_paise + @Paise, updated_at = @now, updated_by = @user,
                    row_version = row_version + 1
                WHERE id = @charge;
                INSERT INTO charge_adjustment (charge_id, kind, amount_paise, reason, approved_by, created_at, created_by)
                VALUES (@charge, 'FINE_REMOVED', @Paise, @reason, @approvedBy, @now, @user)
                RETURNING id;
                """,
                new { amount.Paise, charge, reason, approvedBy = approvedBy.Value, now = Now(clock), user = user.Id },
                unit.Transaction);
            unit.History.Add(user, new HistoryEntry(
                "ADD", "charge_adjustment", id, reason,
                NewValues: new
                {
                    kind = "FINE_REMOVED",
                    studentId,
                    chargeId = charge,
                    dueDate = Text(dueOn),
                    amountPaise = amount.Paise,
                    approvedBy = approvedBy.Value,
                    approvalReason = approval?.Reason,
                }));
            unit.Commit();
            return Result.Success(true);
        });
    }

    /// <summary>
    /// The late fine of each due date, on one day. A saved fine is in it with its new amount, so use this
    /// in place of the saved LATE_FINE charges and not together with them.
    /// </summary>
    /// <param name="today">For a receipt with an earlier date, the date of the receipt.</param>
    public static IReadOnlyList<FineDue> WorkOut(UnitOfWork unit, long studentId, DateOnly today) =>
        WorkOut(unit, "c.student_id = @studentId", new { studentId }, today).GetValueOrDefault(studentId, []);

    /// <summary>The same for all students at once, by student.</summary>
    /// <param name="unpaid">
    /// The due dates with a regular fee that is not fully paid. Others can have a fine only if it is saved
    /// (BUG-112), and those are found here.
    /// </param>
    public static IReadOnlyDictionary<long, IReadOnlyList<FineDue>> WorkOut(
        UnitOfWork unit, IEnumerable<(long StudentId, string DueOn)> unpaid, DateOnly today) => WorkOut(
            unit,
            """
            (c.student_id, c.due_date) IN (
                SELECT json_extract(value, '$[0]'), json_extract(value, '$[1]') FROM json_each(@dates)
                UNION SELECT student_id, due_date FROM charge WHERE source = 'LATE_FINE' AND cancelled_at IS NULL)
            """,
            new { dates = JsonSerializer.Serialize(unpaid.Select(date => new object[] { date.StudentId, date.DueOn })) },
            today);

    private static Dictionary<long, IReadOnlyList<FineDue>> WorkOut(
        UnitOfWork unit, string which, object values, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(unit);

        // A fee that a refund cancelled was paid, so it counts as paid. One that is due again was not.
        var payments = Query<(long Charge, string On, long Paise)>(
                unit,
                $"""
                SELECT l.charge_id, r.receipt_date, l.amount_paise - ifnull(
                    (SELECT sum(f.amount_paise) FROM refund_line f
                     WHERE f.receipt_line_id = l.id AND f.effect = 'DUE_AGAIN'), 0)
                FROM charge c JOIN receipt_line l ON l.charge_id = c.id JOIN receipt r ON r.id = l.receipt_id
                WHERE {which} AND r.status = 'VALID';
                """,
                values)
            .ToLookup(row => row.Charge, row => new FeePayment(Date(row.On), new Money(row.Paise)));
        var fees = Query<(long Student, long Id, string DueOn, long Paise)>(
                unit,
                $"""
                SELECT c.student_id, c.id, c.due_date, c.net_paise + c.credited_paise FROM charge c
                WHERE {which} AND c.source IN ('PLAN', 'TRANSPORT') AND c.cancelled_at IS NULL;
                """,
                values)
            .ToLookup(
                row => row.Student, row => new FinedFee(Date(row.DueOn), new Money(row.Paise), [.. payments[row.Id]]));
        var saved = Query<(long Student, string DueOn, long Paise, string AsOf, long Credited, long Removed, long Paid)>(
                unit,
                $"""
                SELECT c.student_id, c.due_date, c.gross_paise, ifnull(c.fine_as_of, c.due_date), c.credited_paise,
                    c.adjusted_paise, b.paid_paise
                FROM charge c JOIN v_charge_balance b ON b.charge_id = c.id
                WHERE {which} AND c.source = 'LATE_FINE' AND c.cancelled_at IS NULL;
                """,
                values)
            .ToLookup(
                row => row.Student,
                row => new SavedFine(
                    Date(row.DueOn), new Money(row.Paise), Date(row.AsOf), new Money(row.Paid + row.Credited),
                    new Money(row.Removed)));
        var settings = new LateFineSettings(
            unit.Settings.Get(Settings.FineType),
            new Money(unit.Settings.Get(Settings.FineAmountPaise)),
            unit.Settings.Get(Settings.FineGraceDays),
            new Money(unit.Settings.Get(Settings.FineMaxPaise)));

        return fees.Select(student => student.Key).Union(saved.Select(student => student.Key))
            .ToDictionary(id => id, id => LateFine.For(fees[id], saved[id], settings, today));
    }

    /// <summary>
    /// Saves a fine as it was worked out, and gives the id of its charge. A receipt calls this before its
    /// lines are saved, also for a fine it does not pay: a receipt that pays the last regular fee of a date
    /// fixes the fine of that date.
    /// </summary>
    public static long Save(UnitOfWork unit, IClock clock, CurrentUser user, long studentId, FineDue fine)
    {
        ArgumentNullException.ThrowIfNull(unit);
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(fine);

        var values = new
        {
            studentId,
            on = Text(fine.DueOn),
            fine.Amount.Paise,
            asOf = Text(fine.AsOf),
            label = $"Due {IndianFormat.Date(fine.DueOn)}",
            now = Now(clock),
            user = user.Id,
        };
        var newValues = new { studentId, source = "LATE_FINE", dueDate = values.on, amountPaise = values.Paise, values.asOf };
        unit.EnsureOpen();

        if (Query<(long Id, long Gross, string? AsOf)>(
                unit,
                """
                SELECT id, gross_paise, fine_as_of FROM charge
                WHERE student_id = @studentId AND due_date = @on AND source = 'LATE_FINE' AND cancelled_at IS NULL;
                """,
                values).ToList() is [var old])
        {
            if (old.Gross != values.Paise || old.AsOf != values.asOf)
            {
                unit.Connection.Execute(
                    """
                    UPDATE charge SET gross_paise = @Paise, fine_as_of = @asOf, updated_at = @now, updated_by = @user,
                        row_version = row_version + 1
                    WHERE student_id = @studentId AND due_date = @on AND source = 'LATE_FINE' AND cancelled_at IS NULL;
                    """,
                    values,
                    unit.Transaction);
                unit.History.Add(user, new HistoryEntry(
                    "EDIT", "charge", old.Id, OldValues: new { amountPaise = old.Gross, asOf = old.AsOf }, NewValues: newValues));
            }

            return old.Id;
        }

        // The fine belongs to the same school year as the fees it is for.
        var id = unit.Connection.ExecuteScalar<long>(
            """
            INSERT INTO charge (student_id, enrolment_id, fee_head_id, source, period_label, due_date, gross_paise,
                fine_as_of, created_at, created_by)
            VALUES (@studentId,
                (SELECT max(enrolment_id) FROM charge WHERE student_id = @studentId AND due_date = @on
                    AND source IN ('PLAN', 'TRANSPORT') AND cancelled_at IS NULL),
                (SELECT id FROM fee_head WHERE kind = 'LATE_FINE'), 'LATE_FINE', @label, @on, @Paise, @asOf, @now, @user)
            RETURNING id;
            """,
            values,
            unit.Transaction);
        unit.History.Add(user, new HistoryEntry("ADD", "charge", id, NewValues: newValues));
        return id;
    }

    private static Result<bool> Refuse(string message) =>
        Result.Failure<bool>(new AppError(AppErrorKind.Rule, message));

    private static IEnumerable<T> Query<T>(UnitOfWork unit, string sql, object values) =>
        unit.Connection.Query<T>(sql, values, unit.Transaction);

    private static DateOnly Date(string text) => DateOnly.ParseExact(text, Dates, CultureInfo.InvariantCulture);

    private static string Text(DateOnly date) => date.ToString(Dates, CultureInfo.InvariantCulture);

    private static string Now(IClock clock) =>
        clock.UtcNow.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
