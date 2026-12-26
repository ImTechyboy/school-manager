using System.Globalization;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Data.Connection;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Students;

namespace SchoolManager.Data.Repositories;

/// <summary>What UI-16 shows, and cancelling a receipt (RULE-28).</summary>
public sealed partial class ReceiptRepository : IReceiptRecords
{
    private const string Columns = """
        SELECT r.id AS Id, r.receipt_no AS Number, r.receipt_date AS Date, s.full_name AS Student,
            json_extract(r.print_snapshot_json, '$.Student.Class') AS Class, r.total_paise AS Total, r.mode AS Mode,
            r.status AS Status, r.cheque_status AS Cheque, u.display_name AS CollectedBy,
            (SELECT ifnull(sum(f.total_paise), 0) FROM refund f WHERE f.receipt_id = r.id) AS Refunded,
            r.created_at AS MadeAt, r.student_id AS StudentId,
            (SELECT l.sort_order FROM class_level l
             WHERE instr(json_extract(r.print_snapshot_json, '$.Student.Class') || ' ', l.name || ' ') = 1
             ORDER BY length(l.name) DESC LIMIT 1) AS ClassOrder
        FROM receipt r JOIN student s ON s.id = r.student_id JOIN app_user u ON u.id = r.created_by
        """;

    public Result<ReceiptList> List(ReceiptFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            var words = Words(filter.Text);
            var values = WordValues(words);
            values["from"] = filter.From is { } from ? Text(from) : null;
            values["to"] = filter.To is { } to ? Text(to) : null;
            values["mode"] = filter.PaidBy is { } mode ? Mode(mode) : null;

            var status = filter.Status switch
            {
                ReceiptStatus.Valid => "AND r.status = 'VALID' AND ifnull(r.cheque_status, 'CLEARED') <> 'PENDING'",
                ReceiptStatus.Pending => "AND r.status = 'VALID' AND r.cheque_status = 'PENDING'",
                ReceiptStatus.Cancelled => "AND r.status = 'CANCELLED'",
                ReceiptStatus.Bounced => "AND r.status = 'BOUNCED'",
                _ => string.Empty,
            };

            // A school that has corrected a name still finds the receipt by the name on the paper.
            const string Searched =
                "lower(r.receipt_no || ' ' || s.full_name || ' ' || ifnull(json_extract(r.print_snapshot_json, '$.Student.Name'), ''))";
            var rows = Query<RecordRow>(
                    unit,
                    $"""
                    {Columns}
                    WHERE (@from IS NULL OR r.receipt_date >= @from) AND (@to IS NULL OR r.receipt_date <= @to)
                        AND (@mode IS NULL OR r.mode = @mode) {status}
                        {Matching(Searched, words)}
                    ORDER BY r.receipt_date DESC, r.id DESC;
                    """,
                    values)
                .Select(Row)
                .ToList();
            var any = rows.Count > 0 || Query<long>(unit, "SELECT EXISTS (SELECT 1 FROM receipt);").Single() == 1;

            return Result.Success(new ReceiptList(rows, any));
        });
    }

    public Result<ReceiptDetails> Read(long receiptId, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (Record(unit, receiptId) is not { } record)
            {
                return Refuse<ReceiptDetails>(CancelReceiptAction.NotFound);
            }

            var print = Query<string>(
                unit, "SELECT print_snapshot_json FROM receipt WHERE id = @receiptId;", new { receiptId }).Single();

            return Result.Success(new ReceiptDetails(
                Row(record), ReceiptSnapshot.Read(print), Events(unit, receiptId), Refusal(unit, record, user),
                AfterLeaving(unit, receiptId), RefundRefusal(record, user), Refunds(unit, receiptId)));
        });
    }

    public Result<ReceiptRow> Cancel(long receiptId, string reason, CurrentUser user)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            // "The same day" means nothing while the PC's date is wrong (RULE-23).
            if (IsClockWrong(unit))
            {
                return Refuse<ReceiptRow>(StartupCheck.ClockWrong);
            }

            if (Record(unit, receiptId) is not { } record)
            {
                return Refuse<ReceiptRow>(CancelReceiptAction.NotFound);
            }

            if (Refusal(unit, record, user) is { } refusal)
            {
                return Refuse<ReceiptRow>(refusal);
            }

            Execute(
                unit,
                """
                UPDATE receipt SET status = 'CANCELLED', status_at = @now, status_by = @user, status_reason = @reason
                WHERE id = @receiptId;
                """,
                new { receiptId, now = Now(), user = user.Id, reason });
            unit.History.Add(user, new HistoryEntry(
                "CANCEL",
                "receipt",
                receiptId,
                reason,
                new { status = record.Status },
                new { status = "CANCELLED", receiptNo = record.Number, totalPaise = record.Total }));
            ChargeRepository.EndAfterLeaving(unit, clock, user, record.StudentId, receiptId);
            var cancelled = Row(Record(unit, receiptId)!);
            work.Commit();

            return Result.Success(cancelled);
        });
    }

    private static Money AfterLeaving(UnitOfWork unit, long receiptId) => new(Query<long>(
        unit,
        "SELECT ifnull(sum(amount_paise), 0) FROM receipt_line WHERE receipt_id = @receiptId AND charge_id IN @ending;",
        new { receiptId, ending = ChargeRepository.NotOwedAfter(unit, receiptId) }).Single());

    private string? Refusal(UnitOfWork unit, RecordRow record, CurrentUser user)
    {
        var closed = IsDayClosed(unit, Date(record.Date));

        return CancelReceiptAction.Refusal(
            user,
            new CancelFacts(
                StatusOf(record), record.Refunded > 0, Moment(record.MadeAt), closed,
                record.Mode == Mode(PaymentMode.Cash) && IsDayClosed(unit, clock.Today)),
            clock.Today,
            TimeZoneInfo.Local);
    }

    // A receipt that waits for its cheque is saved and pending in the same second, so that is one line.
    private static List<ReceiptEvent> Events(UnitOfWork unit, long receiptId) =>
        Query<EventRow>(
                unit,
                """
                SELECT * FROM (
                    SELECT 0 AS Step, r.created_at AS At, 'SAVED' AS What, u.display_name AS By, NULL AS Reason, NULL AS Paise
                    FROM receipt r JOIN app_user u ON u.id = r.created_by WHERE r.id = @receiptId
                    UNION ALL
                    SELECT 1, e.created_at, e.to_status, u.display_name, e.reason, NULL
                    FROM cheque_event e JOIN app_user u ON u.id = e.created_by
                    WHERE e.receipt_id = @receiptId AND e.from_status IS NOT NULL
                    UNION ALL
                    SELECT 2, f.created_at, 'REFUNDED', u.display_name, f.reason, f.total_paise
                    FROM refund f JOIN app_user u ON u.id = f.created_by WHERE f.receipt_id = @receiptId
                    UNION ALL
                    SELECT 3, r.status_at, 'CANCELLED', u.display_name, r.status_reason, NULL
                    FROM receipt r JOIN app_user u ON u.id = r.status_by WHERE r.id = @receiptId AND r.status = 'CANCELLED')
                ORDER BY At, Step;
                """,
                new { receiptId })
            .Select(row => new ReceiptEvent(
                Moment(row.At),
                row.What switch
                {
                    "SAVED" => "Saved",
                    "PENDING" => "Cheque waiting to clear",
                    "CLEARED" => "Cheque cleared",
                    "BOUNCED" => "Cheque bounced",
                    "REFUNDED" => $"{IndianFormat.Rupees(new Money(row.Paise ?? 0))} paid back",
                    _ => "Cancelled",
                },
                row.By,
                row.Reason))
            .ToList();

    private static RecordRow? Record(UnitOfWork unit, long receiptId) =>
        Query<RecordRow>(unit, $"{Columns} WHERE r.id = @receiptId;", new { receiptId }).SingleOrDefault();

    private static ReceiptRow Row(RecordRow row) => new(
        row.Id, row.Number, Date(row.Date), row.Student, row.Class ?? string.Empty, new Money(row.Total), ModeOf(row.Mode),
        StatusOf(row), row.CollectedBy, new Money(row.Refunded), (int)(row.ClassOrder ?? int.MaxValue),
        Moment(row.MadeAt));

    private static ReceiptStatus StatusOf(RecordRow row) => row switch
    {
        { Status: "CANCELLED" } => ReceiptStatus.Cancelled,
        { Status: "BOUNCED" } => ReceiptStatus.Bounced,
        { Cheque: "PENDING" } => ReceiptStatus.Pending,
        _ => ReceiptStatus.Valid,
    };

    private static PaymentMode ModeOf(string code) => Enum.GetValues<PaymentMode>().Single(mode => Mode(mode) == code);

    private static DateTimeOffset Moment(string text) => DateTimeOffset.Parse(text, CultureInfo.InvariantCulture);

    private sealed class RecordRow
    {
        public long Id { get; init; }

        public string Number { get; init; } = "";

        public string Date { get; init; } = "";

        public string Student { get; init; } = "";

        public string? Class { get; init; }

        public long Total { get; init; }

        public string Mode { get; init; } = "";

        public string Status { get; init; } = "";

        public string? Cheque { get; init; }

        public string CollectedBy { get; init; } = "";

        public long Refunded { get; init; }

        public string MadeAt { get; init; } = "";

        public long StudentId { get; init; }

        public long? ClassOrder { get; init; }
    }

    private sealed class EventRow
    {
        public string At { get; init; } = "";

        public string What { get; init; } = "";

        public string By { get; init; } = "";

        public string? Reason { get; init; }

        public long? Paise { get; init; }
    }
}
