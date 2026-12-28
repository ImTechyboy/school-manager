using System.Globalization;
using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Data.Connection;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;

namespace SchoolManager.Data.Repositories;

/// <summary>
/// What students owe (TBL-28 and TBL-30). The static methods work inside a transaction that is
/// already open, so that admission, import and fee setup save their fees together with the rest.
/// Permissions are checked by the actions, not here.
/// </summary>
public sealed partial class ChargeRepository(DbConnectionFactory connections, IClock clock) : IChargeStore
{
    internal const string PaidTowards =
        """
        EXISTS (SELECT 1 FROM receipt_line l JOIN receipt r ON r.id = l.receipt_id
                WHERE l.charge_id = c.id AND r.status = 'VALID')
        """;

    // Billed means that the due date has come, or that money was paid towards the fee (RULE-24, DEC-61).
    internal const string Unbilled =
        $"c.source IN ('PLAN', 'TRANSPORT') AND c.cancelled_at IS NULL AND c.due_date > @today AND NOT {PaidTowards}";

    private const string NoYear = "The school year is not set up yet.";
    private const string NoStudent = "This student is not in a class this year.";
    private const string LeftSchool = "Left school";
    private const string DoesNotPay = "Does not pay this fee";
    private const string NoLongerFits = "Class or joining day changed";
    private const string NoLongerRides = "Does not use the bus";
    private const string Dates = "yyyy-MM-dd";

    private readonly UnitOfWorkFactory _work = new(connections, clock);

    public Result<FeesMade> Create(long? studentId, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (studentId is { } id && Enrolment(unit, id) is null)
            {
                return Refuse<FeesMade>(NoStudent);
            }

            var made = Fit(unit, clock, user, studentId);

            if (made.IsSuccess)
            {
                work.Commit();
            }

            return made;
        });
    }

    public Result SavePreviousDues(long studentId, Money amount, Money shown, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (Count(
                unit,
                """
                SELECT ifnull(sum(gross_paise), 0) FROM charge
                WHERE student_id = @studentId AND source = 'PREVIOUS_DUES' AND cancelled_at IS NULL;
                """,
                new { studentId }) != shown.Paise)
            {
                return Refuse<bool>(ConcurrentChange.Message);
            }

            var saved = WritePreviousDues(unit, clock, user, studentId, amount);

            if (saved.IsSuccess)
            {
                work.Commit();
            }

            return saved;
        });
    }

    public Result OptOut(long studentId, long feeTypeId, string reason, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (Enrolment(unit, studentId) is not { } enrolment)
            {
                return Refuse<bool>(NoStudent);
            }

            if (Count(
                unit,
                "SELECT count(*) FROM fee_head WHERE id = @feeTypeId AND kind IN ('REGULAR', 'TRANSPORT') AND is_active = 1;",
                new { feeTypeId }) == 0)
            {
                return Refuse<bool>("Choose a fee type that students pay.");
            }

            if (Count(
                unit,
                "SELECT count(*) FROM fee_opt_out WHERE enrolment_id = @enrolment AND fee_head_id = @feeTypeId;",
                new { enrolment, feeTypeId }) > 0)
            {
                return Refuse<bool>("This student already does not pay this fee.");
            }

            Execute(
                unit,
                """
                INSERT INTO fee_opt_out (enrolment_id, fee_head_id, reason, created_at, created_by)
                VALUES (@enrolment, @feeTypeId, @reason, @now, @user);
                """,
                new { enrolment, feeTypeId, reason, now = Now(clock), user = user.Id });
            work.History.Add(user, new HistoryEntry(
                "ADD", "fee_opt_out", enrolment, reason, NewValues: new { studentId, feeTypeId }));

            return FitAndCommit(unit, user, studentId);
        });
    }

    public Result OptIn(long studentId, long feeTypeId, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (Enrolment(unit, studentId) is not { } enrolment)
            {
                return Refuse<bool>(NoStudent);
            }

            if (Execute(
                unit,
                "DELETE FROM fee_opt_out WHERE enrolment_id = @enrolment AND fee_head_id = @feeTypeId;",
                new { enrolment, feeTypeId }) == 0)
            {
                return Refuse<bool>("This student already pays this fee.");
            }

            work.History.Add(user, new HistoryEntry(
                "REMOVE", "fee_opt_out", enrolment, OldValues: new { studentId, feeTypeId }));

            return FitAndCommit(unit, user, studentId, feeTypeId);
        });
    }

    private Result<bool> FitAndCommit(UnitOfWork unit, CurrentUser user, long studentId, long? paysAgain = null)
    {
        var made = Fit(unit, clock, user, studentId, null, null, paysAgain);

        if (!made.IsSuccess)
        {
            return Result.Failure<bool>(made.Error!);
        }

        unit.Commit();
        return Result.Success(true);
    }

    /// <summary>Makes the missing fees, and cancels unbilled ones that no longer fit (RULE-24, DEC-61).</summary>
    /// <param name="studentId">Null for every student of the current school year.</param>
    /// <param name="before">
    /// The joining day, and whether the student was new, before a correction. Fees that only the correction
    /// brings in are made even if something is billed already, due today if their day has passed (DEC-64).
    /// </param>
    internal static Result<FeesMade> Fit(
        UnitOfWork unit, IClock clock, CurrentUser user, long? studentId, (DateOnly JoinedOn, bool IsNew)? before = null) =>
        Fit(unit, clock, user, studentId, null, before, null);

    /// <summary>
    /// After a student who left is back. The fees that leaving cancelled are made again, from the period of
    /// that day, due today if their day has passed. Back on the day after leaving means that the student never
    /// left, so exactly the cancelled fees come back instead, each as it was (DEC-68).
    /// </summary>
    internal static Result<FeesMade> FitAfterReturn(
        UnitOfWork unit, IClock clock, CurrentUser user, long studentId, DateOnly left, DateOnly back)
    {
        if (back != left.AddDays(1))
        {
            return Fit(unit, clock, user, studentId, null, null, null, back);
        }

        PutBack(unit, clock, user, studentId);
        return Fit(unit, clock, user, studentId);
    }

    // The fees that the last leaving cancelled, with their amounts and discounts. One whose day has passed is
    // due today.
    private static void PutBack(UnitOfWork unit, IClock clock, CurrentUser user, long studentId)
    {
        var fees = Query<(long Id, long Net, string CancelledAt)>(
                unit,
                """
                SELECT id, net_paise, cancelled_at FROM charge
                WHERE student_id = @studentId AND cancel_reason = @LeftSchool AND cancelled_at >= (
                    SELECT max(at) FROM audit_log WHERE entity = 'student' AND entity_id = @studentId AND action = 'LEFT');
                """,
                new { studentId, LeftSchool })
            .ToList();

        if (fees.Count == 0)
        {
            return;
        }

        // Cancelling a fee ended its discounts, which are still taken off its amount.
        Execute(
            unit,
            "UPDATE charge_adjustment SET reversed_at = NULL, reversed_by = NULL WHERE charge_id = @Id AND reversed_at >= @CancelledAt;",
            fees.Select(fee => new { fee.Id, fee.CancelledAt }).ToList());
        Execute(
            unit,
            """
            UPDATE charge SET cancelled_at = NULL, cancelled_by = NULL, cancel_reason = NULL,
                due_date = max(due_date, @today), updated_at = @now, updated_by = @user, row_version = row_version + 1
            WHERE id IN @ids;
            """,
            new { ids = fees.Select(fee => fee.Id).ToList(), today = Text(clock.Today), now = Now(clock), user = user.Id });
        unit.History.Add(user, new HistoryEntry(
            "RESTORE", "charge", NewValues: new { studentId, fees = fees.Count, totalPaise = fees.Sum(fee => fee.Net) }));
    }

    /// <summary>Makes the missing fees of every student in these classes.</summary>
    internal static Result<FeesMade> Make(
        UnitOfWork unit, IClock clock, CurrentUser user, IReadOnlyCollection<long> classIds) =>
        Fit(unit, clock, user, null, classIds, null, null);

    /// <summary>
    /// Makes the first fees of every student who joined a class after this enrolment. For an import, where
    /// one student at a time would take too long.
    /// </summary>
    internal static Result<FeesMade> MakeForNew(UnitOfWork unit, IClock clock, CurrentUser user, long lastEnrolment) =>
        Fit(unit, clock, user, null, null, null, null, after: lastEnrolment);

    private static Result<FeesMade> Fit(
        UnitOfWork unit, IClock clock, CurrentUser user, long? studentId, IReadOnlyCollection<long>? classIds,
        (DateOnly JoinedOn, bool IsNew)? before, long? paysAgain, DateOnly? back = null, long after = 0)
    {
        if (Query<long>(unit, "SELECT id FROM academic_year WHERE is_current = 1;").ToList() is not [var year])
        {
            return Refuse<FeesMade>(NoYear);
        }

        var today = clock.Today;
        var scope = new { year, studentId, all = classIds is null, classIds = classIds ?? [], after };
        var students = Students(unit, scope);
        var here = students.Where(student => !(student.Year.LeftOn <= today)).ToList();

        if (unit.Settings.Get(Settings.FeesStartDate) is not { } start)
        {
            // Without students there is nothing to make yet, for example during setup.
            return here.Count == 0
                ? Result.Success(new FeesMade(0, 0))
                : Refuse<FeesMade>(CreateChargesAction.FinishSetup);
        }

        var plans = Plans(unit, year);
        var gst = GstRates(unit);
        var fullYear = unit.Settings.Get(Settings.MidYearJoiner) == MidYearJoiner.FullYear;
        var charges = Charges(unit, scope);
        var ended = back is null ? [] : EndedByLeaving(unit, studentId!.Value);
        var newestBefore = DiscountRepository.LastFee(unit);
        var bus = BusSetup(unit, year, scope);
        var made = 0;
        var cancelled = 0;

        foreach (var student in students)
        {
            var plan = plans[(student.ClassId, student.StreamId)];
            var owed = StudentFees.For(plan, student.Year, fullYear, start);
            var live = charges[student.Enrolment].ToList();
            var moved = new HashSet<(long, string)>();

            if (classIds is null)
            {
                var wrong = Wrong(live, student.Year, owed, today);
                Cancel(unit, clock, user, student, wrong);
                cancelled += wrong.Count;
                live.RemoveAll(charge => wrong.Exists(one => one.Charge == charge));
                moved = wrong.Where(one => one.Reason == NoLongerFits)
                    .Select(one => (one.Charge.FeeTypeId, one.Charge.Label)).ToHashSet();
            }

            // Someone who has left gets no new fees.
            if (student.Year.LeftOn <= today)
            {
                continue;
            }

            var has = live.Where(charge => charge.FromPlan).Select(charge => (charge.FeeTypeId, charge.Label)).ToHashSet();
            var hadFees = has.Count > 0;
            var known = before is { } old
                ? StudentFees.For(plan, student.Year with { JoinedOn = old.JoinedOn, IsNew = old.IsNew }, fullYear, start)
                    .Select(fee => fee.Planned.Id).ToHashSet()
                : null;

            // The label tells the month or term, so one billed in another class is not charged again.
            // With fees already, a new one starts after today (DEC-53). A fee that was only cancelled to move
            // it is always made again, due today if its new day has passed (BUG-149).
            var missing = owed
                .Where(fee => !has.Contains((fee.Planned.FeeTypeId, fee.Planned.Label)))
                .Where(fee => back is { } day
                    // Coming back brings back only what leaving took away, and what is still to come.
                    ? fee.DueOn > today
                        || (fee.Planned.PeriodEnd >= day && ended.Contains((fee.Planned.FeeTypeId, fee.Planned.Label)))
                    : fee.Planned.FeeTypeId == paysAgain
                    // Paying a fee again starts with the month, term or year running today (DEC-64).
                    ? fee.Planned.PeriodEnd >= today
                    : !hadFees || fee.DueOn > today || known?.Contains(fee.Planned.Id) == false || IsMoved(fee))
                .Select(fee => fee.DueOn < today
                    && (hadFees || back is not null || known is not null || IsMoved(fee) || fee.Planned.FeeTypeId == paysAgain)
                    ? fee with { DueOn = today }
                    : fee)
                .ToList();
            Add(unit, clock, user, student, missing, gst);
            made += missing.Count;

            if (bus is not null)
            {
                var (busMade, busCancelled) = FitBus(unit, clock, user, student, bus, plan, live, gst, start, today, back ?? (after > 0 ? bus.YearStart : null));
                made += busMade;
                cancelled += busCancelled;
            }

            bool IsMoved(StudentFee fee) => moved.Contains((fee.Planned.FeeTypeId, fee.Planned.Label));
        }

        // One more or one fewer child changes the sibling discount of the whole family (RULE-02).
        var which = studentId is not null ? DiscountRepository.Family
            : classIds is null && after == 0 ? DiscountRepository.AnyDiscount
            : $"c.id > @newestBefore AND {DiscountRepository.AnyDiscount}";
        DiscountRepository.Follow(
            unit, clock, user, which, new { student = studentId, newestBefore }, newestBefore);
        return Result.Success(new FeesMade(made, cancelled));
    }

    // Unbilled fees that this student should not have. After leaving, unpaid is enough.
    private static List<(Charge Charge, string Reason)> Wrong(
        List<Charge> live, StudentYear student, IReadOnlyList<StudentFee> owed, DateOnly today)
    {
        var fits = owed.Select(fee => (fee.Planned.Id, fee.DueOn)).ToHashSet();
        var wrong = new List<(Charge, string)>();

        foreach (var charge in live.Where(charge => !charge.PaidTowards))
        {
            // A month or term that the student attended stays owed, even if a correction made it due later (DEC-68).
            if (StudentFees.EndsWithLeaving(charge.DueOn, charge.PlannedOn, student.LeftOn))
            {
                wrong.Add((charge, LeftSchool));
            }
            else if (charge.DueOn > today && student.OptedOut.Contains(charge.FeeTypeId))
            {
                wrong.Add((charge, DoesNotPay));
            }
            else if (charge.DueOn > today && charge.FromPlan && !fits.Contains((charge.DueId ?? 0, charge.DueOn)))
            {
                wrong.Add((charge, NoLongerFits));
            }
        }

        return wrong;
    }

    /// <summary>
    /// The fees of a receipt that nobody would owe without it: the student left before they were due, and no
    /// other receipt has paid towards them (DEC-81). These are the fees that leaving cancels when unpaid.
    /// </summary>
    internal static List<long> AfterLeaving(UnitOfWork unit, long receiptId) =>
        Query<(long Id, string DueOn, string? PlannedOn, string LeftOn)>(
                unit,
                """
                SELECT DISTINCT c.id, c.due_date, d.due_date, e.left_on
                FROM receipt_line p JOIN charge c ON c.id = p.charge_id
                JOIN enrolment e ON e.id = c.enrolment_id JOIN student s ON s.id = c.student_id
                LEFT JOIN fee_plan_due d ON d.id = c.fee_plan_due_id
                WHERE p.receipt_id = @receiptId AND s.status = 'LEFT' AND e.left_on IS NOT NULL
                  AND c.source IN ('PLAN', 'TRANSPORT') AND c.cancelled_at IS NULL
                  AND NOT EXISTS (SELECT 1 FROM receipt_line l JOIN receipt r ON r.id = l.receipt_id
                                  WHERE l.charge_id = c.id AND r.id <> @receiptId AND r.status = 'VALID')
                ORDER BY c.id;
                """,
                new { receiptId })
            .Where(row => StudentFees.EndsWithLeaving(
                Date(row.DueOn), row.PlannedOn is { } planned ? Date(planned) : null, Date(row.LeftOn)))
            .Select(row => row.Id)
            .ToList();

    /// <summary>
    /// What nobody owes once this receipt no longer counts: the fees of <see cref="AfterLeaving"/>, and the
    /// late fines of due dates that then have no fee left (BUG-132).
    /// </summary>
    internal static List<long> NotOwedAfter(UnitOfWork unit, long receiptId)
    {
        var ending = AfterLeaving(unit, receiptId);

        return
        [
            .. ending,
            .. Query<long>(
                unit,
                """
                SELECT c.id FROM receipt_line p JOIN charge c ON c.id = p.charge_id
                WHERE p.receipt_id = @receiptId AND c.source = 'LATE_FINE'
                  AND NOT EXISTS (SELECT 1 FROM charge o
                                  WHERE o.student_id = c.student_id AND o.due_date = c.due_date
                                    AND o.source IN ('PLAN', 'TRANSPORT') AND o.cancelled_at IS NULL AND o.id NOT IN @ending);
                """,
                new { receiptId, ending }),
        ];
    }

    /// <summary>
    /// Applies the leaving rule again after a receipt was cancelled or its cheque bounced (DEC-81). Call it
    /// when the receipt no longer counts. Taking the student back finds these fees with the others.
    /// </summary>
    internal static void EndAfterLeaving(UnitOfWork unit, IClock clock, CurrentUser user, long studentId, long receiptId)
    {
        if (AfterLeaving(unit, receiptId) is not { Count: > 0 } ids)
        {
            return;
        }

        CancelCharges(unit, clock, user, ids, LeftSchool);
        unit.History.Add(user, new HistoryEntry(
            "CANCEL", "charge", Reason: LeftSchool, OldValues: new { studentId, receiptId, chargeIds = ids }));
    }

    /// <summary>The school's charge for a cheque that bounced, due today. It never earns a fine (RULE-04).</summary>
    internal static void AddBounceCharge(
        UnitOfWork unit, IClock clock, CurrentUser user, long studentId, long receiptId, string receiptNumber, Money amount)
    {
        unit.EnsureOpen();
        var id = unit.Connection.ExecuteScalar<long>(
            """
            INSERT INTO charge (student_id, enrolment_id, fee_head_id, source, period_label, due_date, gross_paise,
                bounced_receipt_id, created_at, created_by)
            VALUES (@studentId, @enrolment, (SELECT id FROM fee_head WHERE kind = 'BOUNCE_CHARGE'), 'BOUNCE', @label, @on,
                @Paise, @receiptId, @now, @user)
            RETURNING id;
            """,
            new
            {
                studentId,
                enrolment = Enrolment(unit, studentId),
                label = $"Receipt {receiptNumber}",
                on = Text(clock.Today),
                amount.Paise,
                receiptId,
                now = Now(clock),
                user = user.Id,
            },
            unit.Transaction);
        unit.History.Add(user, new HistoryEntry(
            "ADD", "charge", id, NewValues: new { studentId, source = "BOUNCE", receiptId, amountPaise = amount.Paise }));
    }

    private static void Cancel(
        UnitOfWork unit, IClock clock, CurrentUser user, Student student, List<(Charge Charge, string Reason)> wrong)
    {
        foreach (var group in wrong.GroupBy(one => one.Reason))
        {
            var ids = group.Select(one => one.Charge.Id).ToList();
            CancelCharges(unit, clock, user, ids, group.Key);
            unit.History.Add(user, new HistoryEntry(
                "CANCEL", "charge", Reason: group.Key,
                OldValues: new { studentId = student.Id, enrolmentId = student.Enrolment, chargeIds = ids }));
        }
    }

    private static void CancelCharges(
        UnitOfWork unit, IClock clock, CurrentUser user, IReadOnlyList<long> ids, string reason)
    {
        Execute(
            unit,
            """
            UPDATE charge SET cancelled_at = @now, cancelled_by = @user, cancel_reason = @reason, updated_at = @now,
                updated_by = @user, row_version = row_version + 1
            WHERE id IN @ids;
            """,
            new { ids, reason, now = Now(clock), user = user.Id });
        DiscountRepository.Reverse(unit, clock, user, ids);
    }

    private static void Add(
        UnitOfWork unit, IClock clock, CurrentUser user, Student student, List<StudentFee> fees,
        Dictionary<long, int> gst)
    {
        if (fees.Count == 0)
        {
            return;
        }

        var now = Now(clock);
        var rows = fees.Select(fee => new
        {
            student = student.Id,
            enrolment = student.Enrolment,
            type = fee.Planned.FeeTypeId,
            due = fee.Planned.Id,
            fee.Planned.Label,
            on = Text(fee.DueOn),
            gross = fee.Planned.Amount.Paise,
            gst = StudentFees.Gst(fee.Planned.Amount, gst[fee.Planned.FeeTypeId]).Paise,
            now,
            user = user.Id,
        }).ToList();
        Execute(
            unit,
            """
            INSERT INTO charge (student_id, enrolment_id, fee_head_id, fee_plan_due_id, source, period_label, due_date,
                gross_paise, gst_paise, created_at, created_by)
            VALUES (@student, @enrolment, @type, @due, 'PLAN', @Label, @on, @gross, @gst, @now, @user);
            """,
            rows);
        unit.History.Add(user, new HistoryEntry(
            "ADD", "charge",
            NewValues: new
            {
                studentId = student.Id,
                enrolmentId = student.Enrolment,
                fees = rows.Count,
                totalPaise = rows.Sum(row => row.gross + row.gst),
                firstDue = Text(fees.Min(fee => fee.DueOn)),
                lastDue = Text(fees.Max(fee => fee.DueOn)),
            }));
    }

    /// <summary>
    /// The unbilled fees of these due dates of a plan. The same list is counted for the question and changed
    /// by <see cref="Change"/>, so the number shown is the number changed (DEC-60).
    /// </summary>
    internal static List<UnbilledFee> UnbilledOf(UnitOfWork unit, IClock clock, IReadOnlyCollection<long> planDueIds) =>
        Query<(long Id, long DueId, string? JoinedOn)>(
                unit,
                $"""
                SELECT c.id, c.fee_plan_due_id, e.joined_on
                FROM charge c LEFT JOIN enrolment e ON e.id = c.enrolment_id
                WHERE {Unbilled} AND c.fee_plan_due_id IN @planDueIds;
                """,
                new { today = Text(clock.Today), planDueIds })
            .Select(row => new UnbilledFee(row.Id, row.DueId, row.JoinedOn is { } joined ? Date(joined) : null))
            .ToList();

    /// <summary>Writes a new amount and due date, and works the discounts and the GST out again (DEC-63).</summary>
    internal static void Change(
        UnitOfWork unit, IClock clock, CurrentUser user, IReadOnlyList<UnbilledFee> fees,
        IReadOnlyDictionary<long, (DateOnly DueOn, Money Amount)> planDues, string reason)
    {
        if (fees.Count == 0)
        {
            return;
        }

        var now = Now(clock);

        // Without the old discounts for a moment, because they may be more than the new amount.
        Execute(
            unit,
            """
            UPDATE charge SET gross_paise = @gross, sibling_discount_paise = 0, adjusted_paise = 0, gst_paise = 0,
                due_date = @on, updated_at = @now, updated_by = @user, row_version = row_version + 1
            WHERE id = @Id;
            """,
            fees.Select(fee =>
            {
                var due = planDues[fee.PlanDueId];
                return new
                {
                    fee.Id,
                    on = Text(StudentFees.DueOn(due.DueOn, fee.JoinedOn ?? due.DueOn)),
                    gross = due.Amount.Paise,
                    now,
                    user = user.Id,
                };
            }).ToList());
        unit.History.Add(user, new HistoryEntry("EDIT", "charge", Reason: reason, NewValues: new { fees = fees.Count }));
        DiscountRepository.Follow(
            unit, clock, user, "c.id IN (SELECT value FROM json_each(@ids))",
            new { ids = $"[{string.Join(',', fees.Select(fee => fee.Id))}]" });
    }

    /// <summary>
    /// RULE-26. For a student already in the app, <see cref="PreviousDuesAction"/> asks for the principal.
    /// An import calls this in its own transaction (DEC-61).
    /// </summary>
    public static Result<bool> WritePreviousDues(
        UnitOfWork unit, IClock clock, CurrentUser user, long studentId, Money amount)
    {
        if (unit.Settings.Get(Settings.FeesStartDate) is not { } start)
        {
            return Refuse<bool>(CreateChargesAction.FinishSetup);
        }

        if (Count(unit, "SELECT count(*) FROM student WHERE id = @studentId;", new { studentId }) == 0)
        {
            return Refuse<bool>("This student was not found.");
        }

        var saved = Query<(long Id, long Gross, long Paid)>(
                unit,
                $"""
                SELECT c.id, c.gross_paise, {PaidTowards} FROM charge c
                WHERE c.student_id = @studentId AND c.source = 'PREVIOUS_DUES' AND c.cancelled_at IS NULL;
                """,
                new { studentId })
            .ToList();

        if (saved is [var old])
        {
            if (old.Gross == amount.Paise)
            {
                return Result.Success(true);
            }

            if (old.Paid == 1)
            {
                return Refuse<bool>(PreviousDuesAction.AlreadyPaid);
            }

            var before = new { studentId, amountPaise = old.Gross };

            if (amount == Money.Zero)
            {
                CancelCharges(unit, clock, user, [old.Id], "Corrected to zero");
                unit.History.Add(user, new HistoryEntry("CANCEL", "charge", old.Id, "Corrected to zero", before));
                return Result.Success(true);
            }

            Execute(
                unit,
                """
                UPDATE charge SET gross_paise = @Paise, adjusted_paise = 0, updated_at = @now, updated_by = @user,
                    row_version = row_version + 1
                WHERE id = @Id;
                """,
                new { amount.Paise, now = Now(clock), user = user.Id, old.Id });
            unit.History.Add(user, new HistoryEntry(
                "EDIT", "charge", old.Id, OldValues: before, NewValues: new { studentId, amountPaise = amount.Paise }));

            // A discount already given is worked out again on the corrected amount, like that of a new fee.
            DiscountRepository.Follow(unit, clock, user, "c.id = @Id", new { old.Id }, old.Id - 1);
            return Result.Success(true);
        }

        if (amount == Money.Zero)
        {
            return Result.Success(true);
        }

        unit.EnsureOpen();
        var id = unit.Connection.ExecuteScalar<long>(
            """
            INSERT INTO charge (student_id, enrolment_id, fee_head_id, source, period_label, due_date, gross_paise,
                created_at, created_by)
            VALUES (@studentId, @enrolment, (SELECT id FROM fee_head WHERE kind = 'PREVIOUS_DUES'), 'PREVIOUS_DUES',
                'Previous dues', @on, @Paise, @now, @user)
            RETURNING id;
            """,
            new
            {
                studentId,
                enrolment = Enrolment(unit, studentId),
                on = Text(start.AddDays(-1)),
                amount.Paise,
                now = Now(clock),
                user = user.Id,
            },
            unit.Transaction);
        unit.History.Add(user, new HistoryEntry(
            "ADD", "charge", id, NewValues: new { studentId, source = "PREVIOUS_DUES", amountPaise = amount.Paise }));
        return Result.Success(true);
    }

    private static List<Student> Students(UnitOfWork unit, object scope)
    {
        var optedOut = Query<(long Enrolment, long TypeId)>(
                unit,
                """
                SELECT o.enrolment_id, o.fee_head_id FROM fee_opt_out o JOIN enrolment e ON e.id = o.enrolment_id
                WHERE e.academic_year_id = @year AND (@studentId IS NULL OR e.student_id = @studentId);
                """,
                scope)
            .ToLookup(row => row.Enrolment, row => row.TypeId);

        return Query<(long Id, long StudentId, long ClassId, long? StreamId, string Joined, string? Left, long IsNew)>(
                unit,
                """
                SELECT e.id, e.student_id, s.class_level_id, s.stream_id, e.joined_on, e.left_on, e.is_new_admission
                FROM enrolment e JOIN class_section s ON s.id = e.class_section_id
                WHERE e.academic_year_id = @year AND (@studentId IS NULL OR e.student_id = @studentId)
                  AND (@all OR s.class_level_id IN @classIds) AND e.id > @after
                ORDER BY e.id;
                """,
                scope)
            .Select(row => new Student(
                row.Id, row.StudentId, row.ClassId, row.StreamId,
                new StudentYear(
                    Date(row.Joined), row.IsNew == 1, row.Left is { } left ? Date(left) : null,
                    optedOut[row.Id].ToHashSet())))
            .ToList();
    }

    // The fees that are not cancelled, by enrolment. Fees are found by student, because that has an index.
    private static ILookup<long, Charge> Charges(UnitOfWork unit, object scope) =>
        Query<(long Id, long Enrolment, long TypeId, long? DueId, string Label, string DueOn, string Source, long Paid,
                string? PlannedOn, long Gross)>(
                unit,
                $"""
                SELECT c.id, c.enrolment_id, c.fee_head_id, c.fee_plan_due_id, c.period_label, c.due_date, c.source,
                    {PaidTowards}, d.due_date, c.gross_paise
                FROM enrolment e JOIN class_section s ON s.id = e.class_section_id
                JOIN charge c ON c.student_id = e.student_id AND c.enrolment_id = e.id
                LEFT JOIN fee_plan_due d ON d.id = c.fee_plan_due_id
                WHERE e.academic_year_id = @year AND (@studentId IS NULL OR e.student_id = @studentId)
                  AND (@all OR s.class_level_id IN @classIds) AND e.id > @after
                  AND c.source IN ('PLAN', 'TRANSPORT') AND c.cancelled_at IS NULL;
                """,
                scope)
            .ToLookup(
                row => row.Enrolment,
                row => new Charge(
                    row.Id, row.TypeId, row.DueId, row.Label, Date(row.DueOn), row.Source == "PLAN", row.Paid == 1,
                    row.PlannedOn is { } planned ? Date(planned) : null, row.Gross));

    // By fee type and period, in this school year.
    private static HashSet<(long, string)> EndedByLeaving(UnitOfWork unit, long studentId) =>
        Query<(long TypeId, string Label)>(
                unit,
                """
                SELECT c.fee_head_id, c.period_label FROM charge c
                JOIN enrolment e ON e.id = c.enrolment_id JOIN academic_year y ON y.id = e.academic_year_id
                WHERE c.student_id = @studentId AND y.is_current = 1 AND c.cancel_reason = @LeftSchool;
                """,
                new { studentId, LeftSchool })
            .Select(row => (row.TypeId, row.Label))
            .ToHashSet();

    // By class and stream, the oldest due date first and then in the school's order of fee types.
    private static ILookup<(long ClassId, long? StreamId), PlannedFee> Plans(UnitOfWork unit, long year) =>
        Query<(long Id, long ClassId, long? StreamId, long TypeId, string Label, string DueOn, long Paise, long NewOnly,
                long DueDates)>(
                unit,
                """
                SELECT d.id, p.class_level_id, p.stream_id, p.fee_head_id, d.period_label, d.due_date, d.amount_paise,
                    p.applies_to = 'NEW_ONLY', count(*) OVER (PARTITION BY p.id)
                FROM fee_plan p JOIN fee_plan_due d ON d.fee_plan_id = p.id JOIN fee_head h ON h.id = p.fee_head_id
                WHERE p.academic_year_id = @year
                ORDER BY d.due_date, h.priority;
                """,
                new { year })
            .ToLookup(
                row => (row.ClassId, row.StreamId),
                row => new PlannedFee(
                    row.Id, row.TypeId, row.Label, Date(row.DueOn),
                    StudentFees.PeriodEnd(Date(row.DueOn), (int)row.DueDates), new Money(row.Paise), row.NewOnly == 1));

    private static Dictionary<long, int> GstRates(UnitOfWork unit) =>
        Query<(long Id, long Rate)>(unit, "SELECT id, gst_rate_bp FROM fee_head;")
            .ToDictionary(row => row.Id, row => (int)row.Rate);

    private static long? Enrolment(UnitOfWork unit, long studentId) => Query<long?>(
        unit,
        """
        SELECT e.id FROM enrolment e JOIN academic_year y ON y.id = e.academic_year_id
        WHERE e.student_id = @studentId AND y.is_current = 1;
        """,
        new { studentId }).SingleOrDefault();

    private static Result<T> Refuse<T>(string message) => Result.Failure<T>(new AppError(AppErrorKind.Rule, message));

    private static IEnumerable<T> Query<T>(UnitOfWork unit, string sql, object? values = null) =>
        unit.Connection.Query<T>(sql, values, unit.Transaction);

    private static long Count(UnitOfWork unit, string sql, object values) =>
        unit.Connection.ExecuteScalar<long>(sql, values, unit.Transaction);

    private static int Execute(UnitOfWork unit, string sql, object values)
    {
        unit.EnsureOpen();
        return unit.Connection.Execute(sql, values, unit.Transaction);
    }

    private static DateOnly Date(string text) => DateOnly.ParseExact(text, Dates, CultureInfo.InvariantCulture);

    private static string Text(DateOnly date) => date.ToString(Dates, CultureInfo.InvariantCulture);

    private static string Now(IClock clock) =>
        clock.UtcNow.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    internal sealed record UnbilledFee(long Id, long PlanDueId, DateOnly? JoinedOn);

    private sealed record Student(long Enrolment, long Id, long ClassId, long? StreamId, StudentYear Year);

    /// <param name="PlannedOn">The due date in the class's plan. The student's own can be later.</param>
    private sealed record Charge(
        long Id, long FeeTypeId, long? DueId, string Label, DateOnly DueOn, bool FromPlan, bool PaidTowards, DateOnly? PlannedOn, long Gross);
}
