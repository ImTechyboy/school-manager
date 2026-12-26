using System.Globalization;
using Dapper;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Data.Backup;
using SchoolManager.Data.Connection;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;
using SchoolManager.Domain.Time;

namespace SchoolManager.Data.Repositories;

/// <summary>
/// Receipts and their lines (TBL-33 to TBL-35). One payment is saved in one transaction, so a power cut
/// leaves all of it or nothing, and two windows can never pay the same fee twice.
/// </summary>
public sealed partial class ReceiptRepository(DbConnectionFactory connections, IClock clock) : IReceiptStore
{
    private const string NoYear = "The school year is not set up yet.";
    private const string NoStudent = "This student was not found.";
    private const string Dates = "yyyy-MM-dd";

    private readonly UnitOfWorkFactory _work = new(connections, clock);

    public Result<PaymentPreview> Preview(Payment payment)
    {
        ArgumentNullException.ThrowIfNull(payment);

        return _work.Run(work =>
        {
            if (WrongDate(payment.On) is { } wrong)
            {
                return Refuse<PaymentPreview>(wrong);
            }

            var unit = (UnitOfWork)work;
            var plan = Preview(unit, payment);

            return plan.IsSuccess ? Result.Success(plan.Value with { ClockWrong = IsClockWrong(unit) }) : plan;
        });
    }

    public Result<byte[]?> Logo(long id) => _work.Run(work => Result.Success(
        Query<byte[]?>((UnitOfWork)work, "SELECT content FROM attachment WHERE id = @id;", new { id }).SingleOrDefault()));

    public Result<SavedReceipt> Save(CollectFee fee, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(fee);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            // First of all: a payment that is already saved stays saved, whatever has changed since.
            if (Saved(unit, fee) is { } before)
            {
                return before;
            }

            if (IsClockWrong(unit))
            {
                return Refuse<SavedReceipt>(StartupCheck.ClockWrong);
            }

            var date = CheckDate(unit, fee, user);

            if (!date.IsSuccess)
            {
                return Result.Failure<SavedReceipt>(date.Error!);
            }

            var saved = Save(unit, fee, date.Value, user);

            if (saved.IsSuccess)
            {
                work.Commit();
            }

            return saved;
        });
    }

    internal static Result<PaymentPreview> Preview(UnitOfWork unit, Payment payment) =>
        PaymentPlan.WorkOut(Unpaid(unit, payment, out _), payment);

    /// <summary>
    /// Saves inside a transaction that is already open. The caller has checked the date and that the request is new.
    /// </summary>
    internal Result<SavedReceipt> Save(UnitOfWork unit, CollectFee fee, Approval? date, CurrentUser user)
    {
        var payment = fee.Payment;

        // No cash is added to a day that is counted, or before one (RULE-30, DEC-83, DEC-96).
        if (fee.PaidBy == PaymentMode.Cash && IsCashClosed(unit, payment.On))
        {
            return Refuse<SavedReceipt>(CollectFeeAction.CountClosed);
        }

        // Step 2 of RULE-27: work out the dues again, and compare them with the page before anything else,
        // so that somebody else's payment is never reported as a wrong amount.
        var unpaid = Unpaid(unit, payment, out var fines);
        var dues = PaymentPlan.Lines(unpaid, payment);

        if (!dues.SequenceEqual(fee.Shown.Select(line => line with { Amount = Money.Zero })))
        {
            return Refuse<SavedReceipt>(CollectFeeAction.FeesChanged);
        }

        var planned = PaymentPlan.WorkOut(unpaid, payment);

        if (!planned.IsSuccess)
        {
            return Result.Failure<SavedReceipt>(planned.Error!);
        }

        var plan = planned.Value;

        // The dues are the same, so here the school's way of splitting has changed.
        if (!plan.Lines.SequenceEqual(fee.Shown))
        {
            return Refuse<SavedReceipt>(CollectFeeAction.FeesChanged);
        }

        Approval? split = null;

        if (plan.Changed)
        {
            var approved = CollectFeeAction.Approved(user, fee.SplitApproval, CollectFeeAction.NoSplitReason);

            if (!approved.IsSuccess)
            {
                return Result.Failure<SavedReceipt>(approved.Error!);
            }

            split = approved.Value;
        }

        if (Years(unit, payment) is not { } years)
        {
            return Refuse<SavedReceipt>(NoYear);
        }

        if (Student(unit, payment.StudentId, years.AcademicId) is not { } student)
        {
            return Refuse<SavedReceipt>(NoStudent);
        }

        if (School(unit) is not { } school)
        {
            return Refuse<SavedReceipt>(CreateChargesAction.FinishSetup);
        }

        // Step 3: the fine of every date this receipt touches, also when it does not pay the fine (DEC-66).
        var paid = plan.Lines.Where(line => line.Amount > Money.Zero).ToList();
        var touched = paid.Select(line => line.DueOn).ToHashSet();
        var fineIds = fines.Where(fine => touched.Contains(fine.DueOn))
            .ToDictionary(fine => fine.DueOn, fine => LateFineRepository.Save(unit, clock, user, payment.StudentId, fine));

        // Step 4.
        var financial = FinancialYear.For(payment.On);
        var financialId = FinancialYearId(unit, financial, user);
        var next = unit.Numbers.Next("RECEIPT", financial.Label);
        var number = $"{financial.Label}/{next.Number.ToString($"D{next.MinDigits}", CultureInfo.InvariantCulture)}";

        // Step 5.
        var lines = paid.Select(line =>
        {
            var charge = line.ChargeId ?? fineIds[line.DueOn];
            return (Charge: charge, Line: line, Gst: Gst(unit, charge, line.Amount));
        }).ToList();
        var print = new ReceiptSnapshot(
            number, payment.On, years.Academic, financial.Label, school, student,
            [.. lines.Select(row => new ReceiptSnapshotLine(
                row.Line.Fee, row.Line.FeeHindi, row.Line.Period, row.Line.Amount.Paise, row.Gst.Paise))],
            payment.Amount.Paise, plan.Balance.Paise, fee.PaidBy, fee.Reference, user.Name,
            unit.Settings.Get(Settings.ReceiptHindi));
        unit.EnsureOpen();
        var id = unit.Connection.ExecuteScalar<long>(
            """
            INSERT INTO receipt (receipt_no, financial_year_id, academic_year_id, student_id, receipt_date, total_paise,
                balance_after_paise, mode, reference, cheque_status, split_mode, override_by, override_reason,
                print_snapshot_json, request_id, created_at, created_by)
            VALUES (@number, @financialId, @AcademicId, @StudentId, @on, @total, @balance, @mode, @Reference, @cheque,
                @splitMode, @splitBy, @splitReason, @print, @request, @now, @user)
            RETURNING id;
            """,
            new
            {
                number,
                financialId,
                years.AcademicId,
                payment.StudentId,
                on = Text(payment.On),
                total = payment.Amount.Paise,
                balance = plan.Balance.Paise,
                mode = Mode(fee.PaidBy),
                fee.Reference,
                cheque = fee.PaidBy == PaymentMode.Cheque ? "PENDING" : null,
                splitMode = Settings.SplitMode.Write(plan.Mode),
                splitBy = split?.By.Id,
                splitReason = split?.Reason,
                print = print.Write(),
                request = Request(fee),
                now = Now(),
                user = user.Id,
            },
            unit.Transaction);

        Execute(
            unit,
            """
            INSERT INTO receipt_line (receipt_id, line_no, charge_id, head_name, period_label, amount_paise, gst_part_paise)
            VALUES (@id, @no, @Charge, @Fee, @Period, @amount, @gst);
            """,
            lines.Select((row, i) => new
            {
                id, no = i + 1, row.Charge, row.Line.Fee, row.Line.Period, amount = row.Line.Amount.Paise, gst = row.Gst.Paise,
            }));

        if (fee.PaidBy == PaymentMode.Cheque)
        {
            Execute(
                unit,
                """
                INSERT INTO cheque_event (receipt_id, to_status, event_date, created_at, created_by)
                VALUES (@id, 'PENDING', @on, @now, @user);
                """,
                new { id, on = Text(payment.On), now = Now(), user = user.Id });
        }

        unit.History.Add(user, new HistoryEntry(
            "ADD",
            "receipt",
            id,
            string.Join(" / ", new[] { date?.Reason, split?.Reason }.OfType<string>()) is { Length: > 0 } reason ? reason : null,
            NewValues: new
            {
                studentId = payment.StudentId,
                receiptNo = number,
                receiptDate = Text(payment.On),
                totalPaise = payment.Amount.Paise,
                mode = Mode(fee.PaidBy),
                dateApprovedBy = date?.By.Name,
                dateReason = date?.Reason,
                splitChangedBy = split?.By.Name,
                splitReason = split?.Reason,
                automaticSplit = split is null ? null : Shares(plan, line => plan.Automatic[line.ChargeId!.Value]),
                changedSplit = split is null ? null : Shares(plan, line => line.Amount),
            }));

        // Step 6, on what is really in the database.
        if (Query<long>(unit, "SELECT ifnull(sum(amount_paise), 0) FROM receipt_line WHERE receipt_id = @id;", new { id })
            .Single() != payment.Amount.Paise)
        {
            throw new InvalidOperationException("The lines of the receipt do not add up to its total.");
        }

        return Result.Success(new SavedReceipt(id, number, print));
    }

    /// <summary>For the history: what each fee of the part-paid month gets.</summary>
    private static object Shares(PaymentPreview plan, Func<PaymentLine, Money> amount) =>
        plan.Lines.Where(line => line.ChargeId is { } charge && plan.Movable.Contains(charge))
            .Select(line => new { fee = line.Fee, period = line.Period, amountPaise = amount(line).Paise }).ToList();

    /// <summary>The first receipt of a repeated request, or a refusal if the details differ (DEC-70).</summary>
    private static Result<SavedReceipt>? Saved(UnitOfWork unit, CollectFee fee)
    {
        if (Query<(long Id, string Number, long Student, string On, long Total, string Mode, string Print)>(
                unit,
                """
                SELECT id, receipt_no, student_id, receipt_date, total_paise, mode, print_snapshot_json
                FROM receipt WHERE request_id = @request;
                """,
                new { request = Request(fee) }).ToList() is not [var old])
        {
            return null;
        }

        var lines = Query<(long? Charge, string DueOn, long Paise)>(
            unit,
            """
            SELECT CASE c.source WHEN 'LATE_FINE' THEN NULL ELSE c.id END, c.due_date, l.amount_paise
            FROM receipt_line l JOIN charge c ON c.id = l.charge_id WHERE l.receipt_id = @Id ORDER BY l.line_no;
            """,
            new { old.Id });
        var same = old.Student == fee.Payment.StudentId && old.On == Text(fee.Payment.On)
            && old.Total == fee.Payment.Amount.Paise && old.Mode == Mode(fee.PaidBy)
            && lines.SequenceEqual(fee.Shown.Where(line => line.Amount > Money.Zero)
                .Select(line => (line.ChargeId, Text(line.DueOn), line.Amount.Paise)));

        return same
            ? Result.Success(new SavedReceipt(old.Id, old.Number, ReceiptSnapshot.Read(old.Print), Repeated: true))
            : Refuse<SavedReceipt>(CollectFeeAction.UsedRequest);
    }

    private bool IsClockWrong(UnitOfWork unit) => StartupCheck.IsClockWrong(DailyData.LastRecordAt(unit), clock.UtcNow);

    /// <summary>A date that nobody can approve.</summary>
    private string? WrongDate(DateOnly on) =>
        on > clock.Today ? CollectFeeAction.DateAhead : on < CollectFeeAction.FirstDate ? CollectFeeAction.TooEarly : null;

    /// <summary>Null when the date needs nobody's approval.</summary>
    private Result<Approval?> CheckDate(UnitOfWork unit, CollectFee fee, CurrentUser user)
    {
        var on = fee.Payment.On;

        if (WrongDate(on) is { } wrong)
        {
            return Refuse<Approval?>(wrong);
        }

        var closed = Query<long>(
            unit,
            "SELECT is_closed FROM financial_year WHERE start_date = @start;",
            new { start = Text(FinancialYear.For(on).Start) }).SingleOrDefault() == 1;

        if (on == clock.Today && !closed)
        {
            return Result.Success<Approval?>(null);
        }

        var approved = CollectFeeAction.Approved(
            user, fee.DateApproval, on == clock.Today ? CollectFeeAction.ClosedYearReason : CollectFeeAction.NoDateReason);

        return approved.IsSuccess
            ? Result.Success<Approval?>(approved.Value)
            : Result.Failure<Approval?>(approved.Error!);
    }

    /// <summary>What the student has not paid yet, with the late fines as of the receipt date (DEC-72).</summary>
    private static UnpaidFees Unpaid(UnitOfWork unit, Payment payment, out IReadOnlyList<FineDue> fines)
    {
        fines = LateFineRepository.WorkOut(unit, payment.StudentId, payment.On);
        var fineType = Query<(string Name, string? Hindi)>(
            unit, "SELECT name, name_hindi FROM fee_head WHERE kind = 'LATE_FINE';").Single();
        var fees = Query<(long Id, string DueOn, string Source, string Name, string? Hindi, string Period, long Owed,
                long Priority, long? Percent)>(
                unit,
                """
                SELECT c.id, c.due_date, c.source, h.name, h.name_hindi, c.period_label, b.net_paise - b.paid_paise,
                    h.priority, h.split_percent
                FROM charge c JOIN v_charge_balance b ON b.charge_id = c.id JOIN fee_head h ON h.id = c.fee_head_id
                WHERE c.student_id = @StudentId AND c.source <> 'LATE_FINE' AND b.net_paise > b.paid_paise
                ORDER BY c.source <> 'PREVIOUS_DUES', c.due_date, h.priority, c.id;
                """,
                new { payment.StudentId })
            .Select(row => (
                DueOn: Date(row.DueOn),
                Previous: row.Source == "PREVIOUS_DUES",
                Fee: new UnpaidFee(
                    row.Id, row.Name, row.Hindi, row.Period, new Money(row.Owed), (int)row.Priority, (int?)row.Percent)))
            .Concat(fines.Where(fine => fine.Owed > Money.Zero).Select(fine => (
                fine.DueOn,
                Previous: false,
                Fee: new UnpaidFee(
                    null, fineType.Name, fineType.Hindi, $"Due {IndianFormat.Date(fine.DueOn)}", fine.Owed))));

        // Both sorts keep the order inside a date: priority first, and the fine last.
        return new UnpaidFees(
            [.. fees.GroupBy(row => (row.DueOn, row.Previous)).OrderBy(date => date.Key.DueOn).ThenByDescending(date => date.Key.Previous)
                .Select(date => new UnpaidDate(date.Key.DueOn, [.. date.Select(row => row.Fee)]))],
            unit.Settings.Get(Settings.SplitMode),
            unit.Settings.Get(Settings.SplitOthersPercent));
    }

    /// <summary>The current school year, or for an earlier receipt the one that holds its date (DEC-70).</summary>
    private static (long AcademicId, string Academic)? Years(UnitOfWork unit, Payment payment) =>
        Query<(long Id, string Label)>(
            unit,
            """
            SELECT id, label FROM academic_year
            WHERE is_current = 1 OR (@on BETWEEN start_date AND end_date
                AND @on < (SELECT start_date FROM academic_year WHERE is_current = 1))
            ORDER BY is_current LIMIT 1;
            """,
            new { on = Text(payment.On) }).ToList() is [var year] ? year : null;

    private long FinancialYearId(UnitOfWork unit, FinancialYear year, CurrentUser user)
    {
        var row = new { year.Label, start = Text(year.Start), end = Text(year.End), now = Now(), user = user.Id };

        if (Query<long>(unit, "SELECT id FROM financial_year WHERE start_date = @start;", row).ToList() is [var id])
        {
            return id;
        }

        unit.EnsureOpen();
        var made = unit.Connection.ExecuteScalar<long>(
            """
            INSERT INTO financial_year (label, start_date, end_date, created_at, created_by)
            VALUES (@Label, @start, @end, @now, @user) RETURNING id;
            """,
            row,
            unit.Transaction);
        unit.History.Add(user, new HistoryEntry("ADD", "financial_year", made, NewValues: new { label = year.Label }));
        return made;
    }

    /// <summary>With the class of the receipt's school year, or the last class if the student was in none then.</summary>
    private static StudentSnapshot? Student(UnitOfWork unit, long studentId, long yearId) =>
        Query<(string Name, string? Hindi, string AdmissionNo, string? Class, string? Parent)>(
            unit,
            """
            SELECT s.full_name, s.name_hindi, s.admission_no, l.name || ifnull(' ' || t.name, '') || ' ' || c.name,
                (SELECT full_name FROM guardian WHERE student_id = s.id AND is_primary = 1)
            FROM student s
            LEFT JOIN enrolment e ON e.id = (
                SELECT n.id FROM enrolment n JOIN academic_year y ON y.id = n.academic_year_id
                WHERE n.student_id = s.id ORDER BY y.id = @yearId DESC, y.start_date DESC LIMIT 1)
            LEFT JOIN class_section c ON c.id = e.class_section_id
            LEFT JOIN class_level l ON l.id = c.class_level_id
            LEFT JOIN stream t ON t.id = c.stream_id
            WHERE s.id = @studentId;
            """,
            new { studentId, yearId }).ToList() is [var row]
            ? new StudentSnapshot(row.Name, row.Hindi, row.AdmissionNo, row.Class, row.Parent)
            : null;

    internal static SchoolSnapshot? School(UnitOfWork unit) =>
        Query<(string Name, string? Hindi, string Address, string? AddressHindi, string Phone, string? Registration,
            string? Gstin, long? Logo, string Signature)>(
            unit,
            """
            SELECT name, name_hindi, address, address_hindi, phone, registration_no, gstin, logo_id, signature_label
            FROM school_profile;
            """).ToList() is [var row]
            ? new SchoolSnapshot(
                row.Name, row.Hindi, row.Address, row.AddressHindi, row.Phone, row.Registration, row.Gstin,
                row.Logo, row.Signature)
            : null;

    private static Money Gst(UnitOfWork unit, long charge, Money line)
    {
        // A fee that a refund cancelled in part is still worked out on the whole fee, like its GST.
        var fee = Query<(long Paise, long Gst, long Paid)>(
            unit,
            """
            SELECT c.net_paise + c.credited_paise, c.gst_paise, b.paid_paise
            FROM charge c JOIN v_charge_balance b ON b.charge_id = c.id WHERE c.id = @charge;
            """,
            new { charge }).Single();
        var before = Query<(long Paise, long Gst, long Refunded)>(
                unit,
                """
                SELECT l.amount_paise, l.gst_part_paise,
                    ifnull((SELECT sum(f.amount_paise) FROM refund_line f WHERE f.receipt_line_id = l.id), 0)
                FROM receipt_line l JOIN receipt r ON r.id = l.receipt_id
                WHERE l.charge_id = @charge AND r.status = 'VALID';
                """,
                new { charge })
            .Aggregate(Money.Zero, (sum, row) => sum + Rounding.Share(
                new Money(row.Gst), new Money(row.Paise - row.Refunded), new Money(row.Paise)));

        return GstPart.Of(line, new Money(fee.Paise), new Money(fee.Gst), new Money(fee.Paid), before);
    }

    private static string Request(CollectFee fee) => fee.RequestId.ToString("D");

    private static string Mode(PaymentMode mode) => mode switch
    {
        PaymentMode.Cash => "CASH",
        PaymentMode.Upi => "UPI",
        PaymentMode.Cheque => "CHEQUE",
        PaymentMode.Card => "CARD",
        PaymentMode.Bank => "BANK",
        _ => throw new ArgumentOutOfRangeException(nameof(mode)),
    };

    private static Result<T> Refuse<T>(string message) =>
        Result.Failure<T>(new AppError(AppErrorKind.Rule, message));

    private static IEnumerable<T> Query<T>(UnitOfWork unit, string sql, object? values = null) =>
        unit.Connection.Query<T>(sql, values, unit.Transaction);

    private static void Execute(UnitOfWork unit, string sql, object values)
    {
        unit.EnsureOpen();
        unit.Connection.Execute(sql, values, unit.Transaction);
    }

    private static DateOnly Date(string text) => DateOnly.ParseExact(text, Dates, CultureInfo.InvariantCulture);

    private static string Text(DateOnly date) => date.ToString(Dates, CultureInfo.InvariantCulture);

    private string Now() => clock.UtcNow.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
