using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Data.Connection;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Students;

namespace SchoolManager.Data.Repositories;

/// <summary>What UI-17 shows, and marking a cheque Cleared or Bounced (RULE-04, TBL-35).</summary>
public sealed partial class ReceiptRepository : IChequeRecords
{
    // The receipt must keep a reason (TBL-33), and for a pending cheque the user need not give one.
    private const string BouncedWithoutReason = "Cheque bounced";

    private const string ChequeColumns = """
        SELECT r.id AS Id, r.receipt_no AS Number, r.reference AS Cheque, r.receipt_date AS Date, s.full_name AS Student,
            r.total_paise AS Total, CASE r.status WHEN 'VALID' THEN r.cheque_status ELSE r.status END AS Status,
            EXISTS (SELECT 1 FROM refund f WHERE f.receipt_id = r.id) AS Refunded, r.student_id AS StudentId
        FROM receipt r JOIN student s ON s.id = r.student_id
        """;

    public Result<ChequeList> List(ChequeFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            var words = Words(filter.Text);
            var values = WordValues(words);
            values["status"] = filter.Status is { } status ? Code(status) : null;
            const string Searched =
                "lower(q.Number || ' ' || ifnull(q.Cheque, '') || ' ' || q.Student || ' ' || ifnull(json_extract(p.print_snapshot_json, '$.Student.Name'), ''))";
            var rows = Query<ChequeRecord>(
                    unit,
                    $"""
                    SELECT q.* FROM ({ChequeColumns} WHERE r.mode = 'CHEQUE') q JOIN receipt p ON p.id = q.Id
                    WHERE (@status IS NULL OR q.Status = @status){Matching(Searched, words)}
                    ORDER BY q.Status <> 'PENDING', CASE q.Status WHEN 'PENDING' THEN q.Date END, q.Date DESC,
                        CASE q.Status WHEN 'PENDING' THEN q.Id ELSE -q.Id END;
                    """,
                    values)
                .Select(ChequeRow)
                .ToList();
            var any = rows.Count > 0
                || Query<long>(unit, "SELECT EXISTS (SELECT 1 FROM receipt WHERE mode = 'CHEQUE');").Single() == 1;

            return Result.Success(new ChequeList(rows, any));
        });
    }

    public Result<ChequeDetails> ReadCheque(long receiptId, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (Cheque(unit, receiptId) is not { } cheque)
            {
                return Refuse<ChequeDetails>(ChequeRules.NotFound);
            }

            var ending = ChargeRepository.NotOwedAfter(unit, receiptId).ToHashSet();
            var fees = Query<(long Charge, string Fee, string Period, string DueOn, long Paise, string Source)>(
                    unit,
                    """
                    SELECT l.charge_id, l.head_name, l.period_label, c.due_date, l.amount_paise, c.source
                    FROM receipt_line l JOIN charge c ON c.id = l.charge_id
                    WHERE l.receipt_id = @receiptId ORDER BY l.line_no;
                    """,
                    new { receiptId })
                .Select(row => new ReopenedFee(
                    row.Fee, row.Period, Date(row.DueOn), new Money(row.Paise), row.Source == "LATE_FINE",
                    ending.Contains(row.Charge)))
                .ToList();
            var row = ChequeRow(cheque);

            return Result.Success(new ChequeDetails(
                row, fees, new Money(unit.Settings.Get(Settings.BounceChargePaise)), Events(unit, receiptId),
                ChequeRules.ClearRefusal(user, row.Status), ChequeRules.BounceRefusal(user, row.Status, cheque.Refunded == 1)));
        });
    }

    public Result<ChequeRow> Clear(long receiptId, CurrentUser user) => Change(
        receiptId,
        user,
        (_, cheque) => ChequeRules.ClearRefusal(user, StatusOf(cheque.Status)),
        (unit, cheque) =>
        {
            Execute(unit, "UPDATE receipt SET cheque_status = 'CLEARED' WHERE id = @Id;", new { cheque.Id });
            AddEvent(unit, cheque, "CLEARED", null, user);
            unit.History.Add(user, new HistoryEntry(
                "EDIT",
                "receipt",
                cheque.Id,
                OldValues: new { chequeStatus = cheque.Status },
                NewValues: new { chequeStatus = "CLEARED", receiptNo = cheque.Number, totalPaise = cheque.Total }));
        });

    public Result<ChequeRow> Bounce(long receiptId, string reason, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(reason);

        return Change(
            receiptId,
            user,
            (_, cheque) => ChequeRules.BounceRefusal(user, StatusOf(cheque.Status), cheque.Refunded == 1)
                ?? (cheque.Status == "CLEARED" && reason.Length == 0 ? ChequeRules.NoReason : null),
            (unit, cheque) =>
            {
                var given = reason.Length == 0 ? null : reason;

                // The lines stop counting by themselves, so exactly these fees are unpaid again. The late
                // fines are worked out from what is left, as if this receipt had never been.
                Execute(
                    unit,
                    """
                    UPDATE receipt SET status = 'BOUNCED', cheque_status = 'BOUNCED', status_at = @now, status_by = @user,
                        status_reason = @reason
                    WHERE id = @Id;
                    """,
                    new { cheque.Id, now = Now(), user = user.Id, reason = given ?? BouncedWithoutReason });
                AddEvent(unit, cheque, "BOUNCED", given, user);
                var charge = new Money(unit.Settings.Get(Settings.BounceChargePaise));
                unit.History.Add(user, new HistoryEntry(
                    "BOUNCE",
                    "receipt",
                    cheque.Id,
                    given,
                    new { chequeStatus = cheque.Status },
                    new
                    {
                        chequeStatus = "BOUNCED",
                        receiptNo = cheque.Number,
                        totalPaise = cheque.Total,
                        bounceChargePaise = charge.Paise,
                    }));
                ChargeRepository.EndAfterLeaving(unit, clock, user, cheque.StudentId, receiptId);

                if (charge > Money.Zero)
                {
                    ChargeRepository.AddBounceCharge(unit, clock, user, cheque.StudentId, receiptId, cheque.Number, charge);
                }
            });
    }

    private Result<ChequeRow> Change(
        long receiptId, CurrentUser user, Func<UnitOfWork, ChequeRecord, string?> refusal, Action<UnitOfWork, ChequeRecord> step)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            // The bounce charge is due today, and the day is kept with the change.
            if (IsClockWrong(unit))
            {
                return Refuse<ChequeRow>(StartupCheck.ClockWrong);
            }

            if (Cheque(unit, receiptId) is not { } cheque)
            {
                return Refuse<ChequeRow>(ChequeRules.NotFound);
            }

            if (refusal(unit, cheque) is { } refused)
            {
                return Refuse<ChequeRow>(refused);
            }

            step(unit, cheque);
            var changed = ChequeRow(Cheque(unit, receiptId)!);
            work.Commit();

            return Result.Success(changed);
        });
    }

    private void AddEvent(UnitOfWork unit, ChequeRecord cheque, string to, string? reason, CurrentUser user) => Execute(
        unit,
        """
        INSERT INTO cheque_event (receipt_id, from_status, to_status, event_date, reason, created_at, created_by)
        VALUES (@Id, @Status, @to, @on, @reason, @now, @user);
        """,
        new { cheque.Id, cheque.Status, to, on = Text(clock.Today), reason, now = Now(), user = user.Id });

    private static ChequeRecord? Cheque(UnitOfWork unit, long receiptId) => Query<ChequeRecord>(
        unit, $"{ChequeColumns} WHERE r.id = @receiptId AND r.mode = 'CHEQUE';", new { receiptId }).SingleOrDefault();

    private ChequeRow ChequeRow(ChequeRecord row)
    {
        var received = Date(row.Date);
        var status = StatusOf(row.Status);

        return new(
            row.Id, row.Number, string.IsNullOrWhiteSpace(row.Cheque) ? null : row.Cheque, received, row.Student,
            new Money(row.Total), status,
            status == ChequeStatus.Pending ? Math.Max(0, clock.Today.DayNumber - received.DayNumber) : null);
    }

    private static ChequeStatus StatusOf(string code) => Enum.GetValues<ChequeStatus>().Single(status => Code(status) == code);

    private static string Code(ChequeStatus status) => status.ToString().ToUpperInvariant();

    private static string[] Words(string? text) =>
        TextCleaner.Clean(text).ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static Dictionary<string, object?> WordValues(string[] words) =>
        words.Select((word, i) => (Name: $"word{i}", word)).ToDictionary(word => word.Name, word => (object?)word.word);

    private static string Matching(string searched, string[] words) =>
        string.Concat(words.Select((_, i) => $" AND instr({searched}, @word{i}) > 0"));

    private sealed class ChequeRecord
    {
        public long Id { get; init; }

        public string Number { get; init; } = "";

        public string? Cheque { get; init; }

        public string Date { get; init; } = "";

        public string Student { get; init; } = "";

        public long Total { get; init; }

        public string Status { get; init; } = "";

        public long Refunded { get; init; }

        public long StudentId { get; init; }
    }
}
