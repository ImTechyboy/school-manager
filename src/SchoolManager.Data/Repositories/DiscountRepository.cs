using System.Globalization;
using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Data.Connection;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;

namespace SchoolManager.Data.Repositories;

/// <summary>
/// Sibling and manual discounts (TBL-29, 31 and 32, RULE-02). <see cref="Follow"/> works inside a
/// transaction that is already open: whatever changes a fee, a family or a percentage calls it, and it
/// changes exactly the fees it counts (DEC-60). Permissions are checked by the actions.
/// </summary>
public sealed class DiscountRepository(DbConnectionFactory connections, IClock clock) : IDiscountStore
{
    /// <summary>Every fee that has, or may have, a discount.</summary>
    internal const string AnyDiscount =
        """
        (c.sibling_discount_paise > 0 OR c.adjusted_paise > 0
         OR c.enrolment_id IN (SELECT enrolment_id FROM concession)
         OR c.student_id IN (SELECT id FROM student WHERE family_id IN
            (SELECT family_id FROM student WHERE family_id IS NOT NULL GROUP BY family_id HAVING count(*) > 1)))
        """;

    // The fees that have the discount @discount, or any manual discount, of the student @student.
    private const string WithDiscount =
        """
        SELECT a.charge_id FROM charge_adjustment a JOIN charge o ON o.id = a.charge_id
        WHERE o.student_id = @student AND a.reversed_at IS NULL AND a.concession_id IS NOT NULL
          AND (@discount IS NULL OR a.concession_id = @discount)
        """;

    /// <summary>The fees of the student @student and of the brothers and sisters.</summary>
    internal const string Family =
        "c.student_id IN (SELECT id FROM student WHERE id = @student OR family_id = (SELECT family_id FROM student WHERE id = @student))";

    private const string NoStudent = "This student is not in a class this year.";
    private const string NothingLeft = "There is nothing left to take off in these months.";
    private const string NotFound = "This discount was not found.";
    private const string AlreadyEnded = "This discount has already ended.";
    private const string AllPaid = "Every fee with this discount is already paid, so it cannot be cancelled.";
    private const string Dates = "yyyy-MM-dd";

    private readonly UnitOfWorkFactory _work = new(connections, clock);

    public Result<DiscountForm> Read(long studentId) => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;

        if (Enrolled(unit, studentId) is not { } enrolled)
        {
            return Refuse<DiscountForm>(NoStudent);
        }

        var fees = Fees(unit, clock, "c.student_id = @student", new { student = studentId }, long.MaxValue)
            .Where(fee => fee.Left > Money.Zero)
            .ToList();
        var names = unit.Connection.Query<(long Id, string Name, string Kind)>(
                "SELECT id, name, kind FROM fee_head ORDER BY priority;", transaction: unit.Transaction)
            .ToList();
        var types = names
            .Select(name => new DiscountFeeType(
                name.Id, name.Name, name.Kind == "PREVIOUS_DUES",
                fees.Where(fee => fee.TypeId == name.Id)
                    .OrderBy(fee => fee.Month)
                    .Select(fee => new OpenFee(new DateOnly(fee.Month.Year, fee.Month.Month, 1), fee.Label, fee.Left))
                    .ToList()))
            .Where(type => type.Fees.Count > 0)
            .ToList();
        return Result.Success(new DiscountForm(enrolled.Name, types, AccountantLimit.Read(unit, studentId)));
    });

    public Result<DiscountResult> Give(NewDiscount discount, CurrentUser user, Approval? approval, bool save)
    {
        ArgumentNullException.ThrowIfNull(discount);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (Enrolled(unit, discount.StudentId) is not { } enrolled)
            {
                return Refuse<DiscountResult>(NoStudent);
            }

            var from = new DateOnly(discount.From.Year, discount.From.Month, 1);
            var to = new DateOnly(discount.To.Year, discount.To.Month, 1).AddMonths(1).AddDays(-1);

            // Everything is worked out by the code that saves it. Without a yes, nothing is committed.
            unit.EnsureOpen();
            var id = unit.Connection.ExecuteScalar<long>(
                """
                INSERT INTO concession (enrolment_id, fee_head_id, percent_bp, amount_paise, from_date, to_date, reason,
                    created_at, created_by)
                VALUES (@Enrolment, @FeeTypeId, @BasisPoints, @amount, @from, @to, @reason, @now, @user)
                RETURNING id;
                """,
                new
                {
                    enrolled.Enrolment,
                    discount.FeeTypeId,
                    discount.BasisPoints,
                    amount = discount.Amount?.Paise,
                    from = Text(from),
                    to = Text(to),
                    reason = discount.Reason.Length == 0 ? "-" : discount.Reason,
                    now = Now(clock),
                    user = user.Id,
                },
                unit.Transaction);
            var fees = Fees(
                unit, clock,
                "c.student_id = @student AND c.fee_head_id = @type AND coalesce(d.due_date, c.due_date) BETWEEN @from AND @to",
                new { student = discount.StudentId, type = discount.FeeTypeId, from = Text(from), to = Text(to) },
                long.MaxValue);
            var changes = WorkOut(unit, fees, id);
            var given = Total(changes);

            if (given == Money.Zero)
            {
                return Refuse<DiscountResult>(NothingLeft);
            }

            // The months may reach back into last year, and every school year has its own limit (DEC-66).
            var years = changes.GroupBy(change => change.Fee.Enrolment ?? enrolled.Enrolment)
                .Select(year => (Fee: year.First().Fee.Id, By: AccountantLimit.Check(
                    unit, user, approval, discount.StudentId, Total(year), year.First().Fee.Id)))
                .OrderBy(year => year.By.IsSuccess)
                .ToList();
            var (fee, approver) = years[0];
            var limit = AccountantLimit.Read(unit, discount.StudentId, fee);
            var result = new DiscountResult(
                false, !approver.IsSuccess,
                Lines(changes),
                given, limit);

            if (!save || !approver.IsSuccess)
            {
                return Result.Success(result);
            }

            Write(unit, clock, user, changes, (id, approver.Value));
            work.History.Add(user, new HistoryEntry(
                "ADD", "concession", id, discount.Reason,
                NewValues: new
                {
                    studentId = discount.StudentId,
                    feeTypeId = discount.FeeTypeId,
                    percentBp = discount.BasisPoints,
                    amountPaise = discount.Amount?.Paise,
                    fromDate = Text(from),
                    toDate = Text(to),
                    fees = changes.Count,
                    givenPaise = given.Paise,
                    approvedBy = approver.Value,
                    approvalReason = approval?.Reason,
                }));
            work.Commit();
            return Result.Success(result with { Saved = true });

            Money Total(IEnumerable<Change> some) => some.SelectMany(change => change.Manual)
                .Where(one => one.Concession == id)
                .Aggregate(Money.Zero, (sum, one) => sum + one.Amount);
        });
    }

    public Result<IReadOnlyList<GivenDiscount>> List(long studentId) => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;
        var fees = Fees(unit, clock, $"c.id IN ({WithDiscount})", new { student = studentId, discount = (long?)null }, long.MaxValue);
        var paidSince = PaidSince(unit, studentId);

        return Result.Success<IReadOnlyList<GivenDiscount>>(unit.Connection.Query<GivenRow>(
                """
                SELECT g.id AS Id, h.name AS Type, h.kind = 'PREVIOUS_DUES' AS IsPreviousDues, g.percent_bp AS Percent,
                    g.amount_paise AS Paise, g.from_date AS FromDate, g.to_date AS ToDate, g.reason AS Reason,
                    u.display_name AS GivenBy, date(g.created_at, 'localtime') AS GivenOn, g.ended_at IS NOT NULL AS IsEnded
                FROM concession g JOIN enrolment e ON e.id = g.enrolment_id JOIN fee_head h ON h.id = g.fee_head_id
                JOIN app_user u ON u.id = g.created_by
                WHERE e.student_id = @studentId ORDER BY g.id DESC;
                """,
                new { studentId },
                unit.Transaction)
            .Select(row =>
            {
                var on = fees.Where(fee => fee.Saved.Any(one => one.Concession == row.Id)).ToList();
                return new GivenDiscount(
                    row.Id, row.Type, row.IsPreviousDues == 1, (int?)row.Percent,
                    row.Paise is { } paise ? new Money(paise) : null, Date(row.FromDate), Date(row.ToDate), row.Reason, row.GivenBy,
                    Date(row.GivenOn),
                    on.SelectMany(fee => fee.Saved).Where(one => one.Concession == row.Id)
                        .Aggregate(Money.Zero, (sum, one) => sum + one.Amount),
                    row.IsEnded == 1, on.Any(fee => !IsClosed(fee, row.Id, paidSince)));
            })
            .ToList());
    });

    public Result<DiscountEnd> End(long discountId, bool cancel, string reason, CurrentUser user, bool save)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            unit.EnsureOpen();

            if (unit.Connection.Query<(long Student, string? EndedAt)>(
                "SELECT e.student_id, g.ended_at FROM concession g JOIN enrolment e ON e.id = g.enrolment_id WHERE g.id = @discountId;",
                new { discountId },
                unit.Transaction).ToList() is not [var (student, endedAt)])
            {
                return Refuse<DiscountEnd>(NotFound);
            }

            if (!cancel && endedAt is not null)
            {
                return Refuse<DiscountEnd>(AlreadyEnded);
            }

            var now = Now(clock);
            unit.Connection.Execute(
                """
                UPDATE concession SET ended_at = coalesce(ended_at, @now), updated_at = @now, updated_by = @user,
                    row_version = row_version + 1
                WHERE id = @discountId;
                """,
                new { discountId, now, user = user.Id },
                unit.Transaction);
            var paidSince = PaidSince(unit, student);
            var fees = Fees(unit, clock, $"c.id IN ({WithDiscount})", new { student, discount = (long?)discountId }, long.MaxValue)
                .Where(fee => !fee.Billed || (cancel && !IsClosed(fee, discountId, paidSince)))
                .ToList();

            if (cancel && fees.Count == 0)
            {
                return Refuse<DiscountEnd>(AllPaid);
            }

            var changes = WorkOut(unit, fees, cancelled: discountId);
            var before = new Money(unit.Connection.ExecuteScalar<long>(
                "SELECT coalesce(sum(net_paise - paid_paise), 0) FROM v_charge_balance WHERE student_id = @student;",
                new { student },
                unit.Transaction));
            var result = new DiscountEnd(
                save, Lines(changes), before,
                changes.Aggregate(before, (sum, change) => sum + (change.After.ToPay - change.Fee.Credited - change.Fee.ToPay)));

            if (save)
            {
                Write(unit, clock, user, changes, null);
                work.History.Add(user, new HistoryEntry(
                    cancel ? "CANCEL" : "EDIT", "concession", discountId, reason,
                    NewValues: new
                    {
                        studentId = student,
                        ended = true,
                        fees = changes.Count,
                        owesBeforePaise = result.OwesBefore.Paise,
                        owesAfterPaise = result.OwesAfter.Paise,
                    }));
                work.Commit();
            }

            return Result.Success(result);
        });
    }

    /// <summary>
    /// Works the discounts and the GST of these fees out again, and saves what changed. Only unbilled fees
    /// change (RULE-02), and those just made.
    /// </summary>
    /// <param name="which">A condition on the fee, c.</param>
    /// <param name="madeAfter">Fees with a higher id were made in this transaction.</param>
    /// <returns>How many fees changed.</returns>
    internal static int Follow(
        UnitOfWork unit, IClock clock, CurrentUser user, string which, object? values = null, long madeAfter = long.MaxValue)
    {
        var changes = WorkOut(
            unit, Fees(unit, clock, $"{which} AND ({ChargeRepository.Unbilled} OR c.id > @madeAfter)", values, madeAfter));
        Write(unit, clock, user, changes, null);

        if (changes.Count > 0)
        {
            unit.History.Add(user, new HistoryEntry(
                "EDIT", "charge", Reason: "Discounts worked out again",
                NewValues: new
                {
                    fees = changes.Count,
                    students = changes.Select(change => change.Fee.StudentId).Distinct().Count(),
                }));
        }

        return changes.Count;
    }

    /// <summary>Ends the discounts of fees that are cancelled. They no longer count towards the limit (RULE-03).</summary>
    internal static void Reverse(UnitOfWork unit, IClock clock, CurrentUser user, IReadOnlyCollection<long> chargeIds)
    {
        unit.EnsureOpen();
        unit.Connection.Execute(
            """
            UPDATE charge_adjustment SET reversed_at = @now, reversed_by = @user
            WHERE charge_id IN @chargeIds AND reversed_at IS NULL;
            """,
            new { chargeIds, now = Now(clock), user = user.Id },
            unit.Transaction);
    }

    /// <summary>The newest fee so far, for <see cref="Follow"/>.</summary>
    internal static long LastFee(UnitOfWork unit) => unit.Connection.ExecuteScalar<long>(
        "SELECT coalesce(max(id), 0) FROM charge;", transaction: unit.Transaction);

    // DEC-68: a fee that was paid off at the lower price is never opened again. One that only the discount
    // itself left without anything to pay is, because then the discount can have been a mistake.
    private static bool IsClosed(Fee fee, long discount, HashSet<(long, long)> paidSince) =>
        fee.Left == Money.Zero && paidSince.Contains((fee.Id, discount));

    /// <summary>The fees with a payment that came after one of their discounts was given, each with that discount.</summary>
    private static HashSet<(long Charge, long Concession)> PaidSince(UnitOfWork unit, long student) =>
        unit.Connection.Query<(long, long)>(
            """
            SELECT a.charge_id, a.concession_id
            FROM charge c JOIN charge_adjustment a ON a.charge_id = c.id JOIN concession g ON g.id = a.concession_id
            JOIN receipt_line l ON l.charge_id = c.id JOIN receipt r ON r.id = l.receipt_id
            WHERE c.student_id = @student AND a.reversed_at IS NULL AND r.status = 'VALID' AND r.created_at >= g.created_at;
            """,
            new { student },
            unit.Transaction).ToHashSet();

    private static List<DiscountLine> Lines(List<Change> changes) => changes
        .OrderBy(change => change.Fee.Month)
        .Select(change => new DiscountLine(
            change.Fee.Label, change.Fee.DueOn, change.Fee.ToPay, change.After.ToPay - change.Fee.Credited))
        .ToList();

    /// <param name="added">The discount being given now. It may also lower a billed fee.</param>
    /// <param name="cancelled">The discount being taken away now, from billed fees too.</param>
    private static List<Change> WorkOut(UnitOfWork unit, List<Fee> fees, long? added = null, long? cancelled = null)
    {
        if (fees.Count == 0)
        {
            return [];
        }

        var rules = Rules(unit);
        var changes = new List<Change>();

        foreach (var fee in fees)
        {
            var standing = rules.Concessions[(fee.StudentId, fee.TypeId)]
                .Where(one => fee.Month >= one.From && fee.Month <= one.To)
                // Previous dues are always billed, so a corrected amount keeps a discount that has ended (DEC-67).
                .Where(one => !one.IsEnded || (fee.IsPreviousDues && fee.Saved.Any(old => old.Concession == one.Discount.Id)))
                .ToList();

            // What a billed fee already has stays as it is, to the rupee.
            var manual = fee.Billed
                ? fee.Saved.Where(one => one.Concession != cancelled)
                    .Select(one => new ManualDiscount(one.Concession, null, one.Amount))
                    .Concat(standing.Where(one => one.Discount.Id == added).Select(one => one.Discount))
                    .ToList()
                : standing.Select(one => one.Discount).ToList();
            var sibling = fee.Billed ? fee.Sibling
                : fee.HasSiblingDiscount ? Rounding.Percent(fee.Gross, rules.SiblingPercent(fee.Enrolment, fee.DueOn))
                : Money.Zero;
            var gstRate = fee.Billed ? Discounts.GstRateOf(fee.Gross - fee.Sibling - fee.Adjusted, fee.Gst, fee.GstRate) : fee.GstRate;
            var after = Discounts.Work(fee.Gross, sibling, manual, gstRate, fee.Paid + fee.Credited);
            var off = manual.Zip(after.Manual, (discount, amount) => new Saved(discount.Id, amount))
                .Where(one => one.Amount > Money.Zero)
                .ToList();

            if (after.Sibling != fee.Sibling || after.Gst != fee.Gst || !off.SequenceEqual(fee.Saved)
                || off.Aggregate(Money.Zero, (sum, one) => sum + one.Amount) != fee.Adjusted)
            {
                changes.Add(new Change(fee, after, off));
            }
        }

        return changes;
    }

    /// <param name="given">The new discount and who approved it. Older ones keep their approver.</param>
    private static void Write(
        UnitOfWork unit, IClock clock, CurrentUser user, List<Change> changes, (long Concession, long By)? given)
    {
        if (changes.Count == 0)
        {
            return;
        }

        unit.EnsureOpen();
        var now = Now(clock);
        unit.Connection.Execute(
            """
            UPDATE charge SET sibling_discount_paise = @sibling, adjusted_paise = @adjusted, gst_paise = @gst,
                updated_at = @now, updated_by = @user, row_version = row_version + 1
            WHERE id = @Id;
            """,
            changes.Select(change => new
            {
                change.Fee.Id,
                sibling = change.After.Sibling.Paise,
                adjusted = change.Manual.Sum(one => one.Amount.Paise),
                gst = change.After.Gst.Paise,
                now,
                user = user.Id,
            }).ToList(),
            unit.Transaction);

        // An amount is never overwritten: the old row is reversed and a new one is added.
        var gone = changes.SelectMany(change => change.Fee.Saved.Except(change.Manual)
            .Select(one => new { charge = change.Fee.Id, concession = one.Concession, now, user = user.Id })).ToList();
        var added = changes.SelectMany(change => change.Manual.Except(change.Fee.Saved)
            .Select(one => new
            {
                charge = change.Fee.Id,
                concession = one.Concession,
                amount = one.Amount.Paise,
                by = one.Concession == given?.Concession ? given?.By : null,
                now,
                user = user.Id,
            })).ToList();
        unit.Connection.Execute(
            """
            UPDATE charge_adjustment SET reversed_at = @now, reversed_by = @user
            WHERE charge_id = @charge AND concession_id = @concession AND reversed_at IS NULL;
            """,
            gone,
            unit.Transaction);
        unit.Connection.Execute(
            """
            INSERT INTO charge_adjustment (charge_id, concession_id, kind, amount_paise, reason, approved_by, created_at, created_by)
            SELECT @charge, g.id, 'DISCOUNT', @amount, g.reason,
                coalesce(@by, (SELECT approved_by FROM charge_adjustment WHERE concession_id = g.id ORDER BY id LIMIT 1), g.created_by),
                @now, @user
            FROM concession g WHERE g.id = @concession;
            """,
            added,
            unit.Transaction);
    }

    private static List<Fee> Fees(UnitOfWork unit, IClock clock, string which, object? values, long madeAfter)
    {
        var all = new DynamicParameters(values);
        all.Add("today", Text(clock.Today));
        all.Add("madeAfter", madeAfter);
        var where = $"c.cancelled_at IS NULL AND c.source IN ('PLAN', 'TRANSPORT', 'PREVIOUS_DUES') AND {which}";
        var saved = unit.Connection.Query<(long Charge, long Concession, long Paise)>(
                $"""
                SELECT a.charge_id, a.concession_id, a.amount_paise
                FROM charge_adjustment a JOIN charge c ON c.id = a.charge_id
                LEFT JOIN fee_plan_due d ON d.id = c.fee_plan_due_id
                WHERE a.reversed_at IS NULL AND a.concession_id IS NOT NULL AND {where}
                ORDER BY a.concession_id;
                """,
                all,
                unit.Transaction)
            .ToLookup(row => row.Charge, row => new Saved(row.Concession, new Money(row.Paise)));

        return unit.Connection.Query<FeeRow>(
                $"""
                SELECT c.id AS Id, c.student_id AS StudentId, c.enrolment_id AS Enrolment, c.fee_head_id AS TypeId,
                    c.period_label AS Label, c.due_date AS DueOn, coalesce(d.due_date, c.due_date) AS Month,
                    c.gross_paise AS Gross, c.sibling_discount_paise AS Sibling, c.adjusted_paise AS Adjusted,
                    c.gst_paise AS Gst, c.credited_paise AS Credited, c.net_paise AS Net, b.paid_paise AS Paid,
                    h.gst_rate_bp AS GstRate, c.source <> 'PREVIOUS_DUES' AND h.sibling_discount_applies AS HasSiblingDiscount,
                    c.source = 'PREVIOUS_DUES' AS IsPreviousDues,
                    NOT ({ChargeRepository.Unbilled} OR c.id > @madeAfter) AS Billed
                FROM charge c JOIN fee_head h ON h.id = c.fee_head_id JOIN v_charge_balance b ON b.charge_id = c.id
                LEFT JOIN fee_plan_due d ON d.id = c.fee_plan_due_id
                WHERE {where}
                ORDER BY c.due_date, c.id;
                """,
                all,
                unit.Transaction)
            .Select(row => new Fee(
                row.Id, row.StudentId, row.Enrolment, row.TypeId, row.Label, Date(row.DueOn), Date(row.Month),
                new Money(row.Gross), new Money(row.Sibling), new Money(row.Adjusted), new Money(row.Gst),
                new Money(row.Credited), new Money(row.Net), new Money(row.Paid), (int)row.GstRate,
                row.HasSiblingDiscount == 1, row.IsPreviousDues == 1, row.Billed == 1, saved[row.Id].ToList()))
            .ToList();
    }

    private static RuleSet Rules(UnitOfWork unit)
    {
        var concessions = unit.Connection.Query<(long Id, long StudentId, long TypeId, long? Percent, long? Paise, string From, string To, long Ended)>(
                """
                SELECT g.id, e.student_id, g.fee_head_id, g.percent_bp, g.amount_paise, g.from_date, g.to_date,
                    g.ended_at IS NOT NULL
                FROM concession g JOIN enrolment e ON e.id = g.enrolment_id JOIN academic_year y ON y.id = e.academic_year_id
                JOIN fee_head h ON h.id = g.fee_head_id
                WHERE y.is_current = 1 OR h.kind = 'PREVIOUS_DUES' ORDER BY g.id;
                """,
                transaction: unit.Transaction)
            .ToLookup(
                row => (row.StudentId, row.TypeId),
                row => new Standing(
                    new ManualDiscount(row.Id, (int?)row.Percent, row.Paise is { } paise ? new Money(paise) : null),
                    Date(row.From), Date(row.To), row.Ended == 1));
        var percents = unit.Connection.Query<(long Place, long Percent)>(
                """
                SELECT r.child_position, r.percent_bp FROM sibling_discount_rule r JOIN academic_year y ON y.id = r.academic_year_id
                WHERE y.is_current = 1;
                """,
                transaction: unit.Transaction)
            .ToDictionary(row => (int)row.Place, row => (int)row.Percent);
        var children = unit.Connection.Query<(long Enrolment, long Family, string Born, string AdmissionNo, string Joined, string? Left)>(
                """
                SELECT e.id, s.family_id, s.date_of_birth, s.admission_no, e.joined_on, e.left_on
                FROM enrolment e JOIN student s ON s.id = e.student_id JOIN academic_year y ON y.id = e.academic_year_id
                WHERE y.is_current = 1 AND s.family_id IS NOT NULL;
                """,
                transaction: unit.Transaction)
            .Select(row => (row.Family, Child: new FamilyChild(
                row.Enrolment, Date(row.Born), row.AdmissionNo, Date(row.Joined), row.Left is { } left ? Date(left) : null)))
            .ToList();
        var families = children.ToLookup(row => row.Family, row => row.Child);
        return new RuleSet(
            concessions, percents,
            children.ToDictionary(row => row.Child.EnrolmentId, row => (row.Child, Family: families[row.Family].ToList())),
            unit.Settings.Get(Settings.SiblingLeaves) != SiblingLeaves.StopNextMonth);
    }

    private static (long Enrolment, string Name)? Enrolled(UnitOfWork unit, long studentId) =>
        unit.Connection.Query<(long, string)>(
            """
            SELECT e.id, s.full_name FROM enrolment e JOIN student s ON s.id = e.student_id
            JOIN academic_year y ON y.id = e.academic_year_id
            WHERE e.student_id = @studentId AND y.is_current = 1;
            """,
            new { studentId },
            unit.Transaction).ToList() is [var one] ? one : null;

    private static Result<T> Refuse<T>(string message) => Result.Failure<T>(new AppError(AppErrorKind.Rule, message));

    private static DateOnly Date(string text) => DateOnly.ParseExact(text, Dates, CultureInfo.InvariantCulture);

    private static string Text(DateOnly date) => date.ToString(Dates, CultureInfo.InvariantCulture);

    private static string Now(IClock clock) =>
        clock.UtcNow.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    /// <summary>What one manual discount takes off one fee.</summary>
    private sealed record Saved(long Concession, Money Amount);

    private sealed record Standing(ManualDiscount Discount, DateOnly From, DateOnly To, bool IsEnded);

    private sealed record Change(Fee Fee, DiscountedFee After, List<Saved> Manual);

    private sealed record Fee(
        long Id, long StudentId, long? Enrolment, long TypeId, string Label, DateOnly DueOn, DateOnly Month,
        Money Gross, Money Sibling, Money Adjusted, Money Gst, Money Credited, Money ToPay, Money Paid, int GstRate,
        bool HasSiblingDiscount, bool IsPreviousDues, bool Billed, List<Saved> Saved)
    {
        public Money Left => ToPay - Paid;
    }

    private sealed record RuleSet(
        ILookup<(long StudentId, long TypeId), Standing> Concessions,
        Dictionary<int, int> Percents,
        Dictionary<long, (FamilyChild Child, List<FamilyChild> Family)> Children,
        bool KeepWhenOlderLeaves)
    {
        // Place 2 has its own percentage, and place 3 is for every later child.
        public int SiblingPercent(long? enrolment, DateOnly dueOn) =>
            enrolment is { } id && Children.TryGetValue(id, out var row)
            && Math.Min(3, Discounts.PlaceOf(row.Child, row.Family, dueOn, KeepWhenOlderLeaves)) is > 1 and var place
                ? Percents.GetValueOrDefault(place)
                : 0;
    }

    private sealed class FeeRow
    {
        public long Id { get; set; }
        public long StudentId { get; set; }
        public long? Enrolment { get; set; }
        public long TypeId { get; set; }
        public string Label { get; set; } = "";
        public string DueOn { get; set; } = "";
        public string Month { get; set; } = "";
        public long Gross { get; set; }
        public long Sibling { get; set; }
        public long Adjusted { get; set; }
        public long Gst { get; set; }
        public long Credited { get; set; }
        public long Net { get; set; }
        public long Paid { get; set; }
        public long GstRate { get; set; }
        public long HasSiblingDiscount { get; set; }
        public long IsPreviousDues { get; set; }
        public long Billed { get; set; }
    }

    private sealed class GivenRow
    {
        public long Id { get; set; }
        public string Type { get; set; } = "";
        public long IsPreviousDues { get; set; }
        public long? Percent { get; set; }
        public long? Paise { get; set; }
        public string FromDate { get; set; } = "";
        public string ToDate { get; set; } = "";
        public string Reason { get; set; } = "";
        public string GivenBy { get; set; } = "";
        public string GivenOn { get; set; } = "";
        public long IsEnded { get; set; }
    }
}
