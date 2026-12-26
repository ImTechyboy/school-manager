using System.Globalization;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Data.Connection;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;
using SchoolManager.Domain.Time;

namespace SchoolManager.Data.Repositories;

/// <summary>Refunds (RULE-06, TBL-36, TBL-37). The receipt and its lines never change.</summary>
public sealed partial class ReceiptRepository : IRefundStore
{
    public Result<RefundDetails> ReadRefund(long receiptId, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            return Record(unit, receiptId) is not { } record
                ? Refuse<RefundDetails>(RefundAction.NotFound)
                : Result.Success(new RefundDetails(
                    Row(record), [.. RefundLines(unit, receiptId).Select(row => row.Line)], RefundRefusal(record, user),
                    unit.Settings.Get(Settings.FineType) != FineType.None));
        });
    }

    public Result<SavedRefund> Save(RefundMoney refund, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(refund);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            // First of all: a refund that is already saved stays saved, whatever has changed since.
            if (Saved(unit, refund) is { } before)
            {
                return before;
            }

            if (IsClockWrong(unit))
            {
                return Refuse<SavedRefund>(StartupCheck.ClockWrong);
            }

            if (Record(unit, refund.ReceiptId) is not { } record)
            {
                return Refuse<SavedRefund>(RefundAction.NotFound);
            }

            if (RefundRefusal(record, user) is { } refusal)
            {
                return Refuse<SavedRefund>(refusal);
            }

            if (refund.PaidBy == PaymentMode.Cash && IsCashClosed(unit, clock.Today))
            {
                return Refuse<SavedRefund>(RefundAction.CountClosed);
            }

            var saved = Save(unit, refund, record, user);

            if (saved.IsSuccess)
            {
                work.Commit();
            }

            return saved;
        });
    }

    private Result<SavedRefund> Save(UnitOfWork unit, RefundMoney refund, RecordRow record, CurrentUser user)
    {
        // In the order of the receipt, whatever order the page gave.
        var lines = RefundLines(unit, record.Id)
            .Join(refund.Lines, row => row.Line.ReceiptLineId, line => line.ReceiptLineId, (row, line) => (Of: row, Back: line))
            .ToList();

        if (lines.Count != refund.Lines.Count)
        {
            return Refuse<SavedRefund>(RefundAction.OtherLines);
        }

        if (lines.FirstOrDefault(line => line.Back.Amount > line.Of.Line.Left) is { Of: not null } over)
        {
            return Refuse<SavedRefund>(RefundRules.TooMuch(over.Of.Line));
        }

        if (Years(unit, new Payment(record.StudentId, Money.Zero, clock.Today)) is not { } years)
        {
            return Refuse<SavedRefund>(NoYear);
        }

        if (Student(unit, record.StudentId, years.AcademicId) is not { } student)
        {
            return Refuse<SavedRefund>(NoStudent);
        }

        if (School(unit) is not { } school)
        {
            return Refuse<SavedRefund>(CreateChargesAction.FinishSetup);
        }

        var financial = FinancialYear.For(clock.Today);
        var financialId = FinancialYearId(unit, financial, user);
        var next = unit.Numbers.Next("REFUND", financial.Label);
        var number = $"{financial.Label}/R-{next.Number.ToString($"D{next.MinDigits}", CultureInfo.InvariantCulture)}";
        var total = lines.Aggregate(Money.Zero, (sum, line) => sum + line.Back.Amount);
        var print = new RefundSnapshot(
            number, clock.Today, financial.Label, record.Number, Date(record.Date), school, student,
            [.. lines.Select(line => new RefundSnapshotLine(
                line.Of.Line.Fee, line.Of.FeeHindi, line.Of.Line.Period, line.Back.Amount.Paise, line.Back.Effect))],
            total.Paise, refund.PaidBy, refund.Reference, refund.Reason, user.Name, unit.Settings.Get(Settings.ReceiptHindi));
        unit.EnsureOpen();
        var id = Query<long>(
            unit,
            """
            INSERT INTO refund (voucher_no, financial_year_id, receipt_id, refund_date, total_paise, mode, reference, reason,
                approved_by, print_snapshot_json, request_id, created_at, created_by)
            VALUES (@number, @financialId, @ReceiptId, @on, @total, @mode, @Reference, @Reason, @user, @print, @request, @now, @user)
            RETURNING id;
            """,
            new
            {
                number,
                financialId,
                refund.ReceiptId,
                on = Text(clock.Today),
                total = total.Paise,
                mode = Mode(refund.PaidBy),
                refund.Reference,
                refund.Reason,
                print = print.Write(),
                request = Request(refund),
                now = Now(),
                user = user.Id,
            }).Single();
        Execute(
            unit,
            "INSERT INTO refund_line (refund_id, receipt_line_id, amount_paise, effect) VALUES (@id, @line, @paise, @effect);",
            lines.Select(line => new
            {
                id, line = line.Back.ReceiptLineId, paise = line.Back.Amount.Paise, effect = Effect(line.Back.Effect),
            }));

        // Only after the lines: a fee may never be less than what is paid of it.
        Execute(
            unit,
            """
            UPDATE charge SET credited_paise = credited_paise + @paise, updated_at = @now, updated_by = @user,
                row_version = row_version + 1
            WHERE id = @charge;
            """,
            lines.Where(line => line.Back.Effect == RefundEffect.FeeCancelled)
                .Select(line => new { charge = line.Of.ChargeId, paise = line.Back.Amount.Paise, now = Now(), user = user.Id }));
        unit.History.Add(user, new HistoryEntry(
            "ADD",
            "refund",
            id,
            refund.Reason,
            NewValues: new
            {
                studentId = record.StudentId,
                voucherNo = number,
                receiptNo = record.Number,
                totalPaise = total.Paise,
                paidBackBy = Mode(refund.PaidBy),
                lines = lines.Select(line => new
                {
                    fee = line.Of.Line.Fee,
                    period = line.Of.Line.Period,
                    amountPaise = line.Back.Amount.Paise,
                    effect = Effect(line.Back.Effect),
                }),
            }));

        return Result.Success(new SavedRefund(id, number, print));
    }

    /// <summary>The voucher of a repeated request, or a refusal if the details differ.</summary>
    private static Result<SavedRefund>? Saved(UnitOfWork unit, RefundMoney refund)
    {
        if (Query<(long Id, string Number, long Receipt, string Mode, string? Reference, string Reason, string Print)>(
                unit,
                """
                SELECT id, voucher_no, receipt_id, mode, reference, reason, print_snapshot_json
                FROM refund WHERE request_id = @request;
                """,
                new { request = Request(refund) }).ToList() is not [var old])
        {
            return null;
        }

        var lines = Query<(long Line, long Paise, string Effect)>(
            unit,
            "SELECT receipt_line_id, amount_paise, effect FROM refund_line WHERE refund_id = @Id ORDER BY receipt_line_id;",
            new { old.Id });
        var same = old.Receipt == refund.ReceiptId && old.Mode == Mode(refund.PaidBy) && old.Reference == refund.Reference
            && old.Reason == refund.Reason
            && lines.SequenceEqual(refund.Lines.OrderBy(line => line.ReceiptLineId)
                .Select(line => (line.ReceiptLineId, line.Amount.Paise, Effect(line.Effect))));

        return same
            ? Result.Success(new SavedRefund(old.Id, old.Number, RefundSnapshot.Read(old.Print), Repeated: true))
            : Refuse<SavedRefund>(RefundAction.UsedRequest);
    }

    private static List<SavedRefund> Refunds(UnitOfWork unit, long receiptId) =>
        Query<(long Id, string Number, string Print)>(
                unit,
                "SELECT id, voucher_no, print_snapshot_json FROM refund WHERE receipt_id = @receiptId ORDER BY id;",
                new { receiptId })
            .Select(row => new SavedRefund(row.Id, row.Number, RefundSnapshot.Read(row.Print)))
            .ToList();

    private static string? RefundRefusal(RecordRow record, CurrentUser user) =>
        RefundRules.Refusal(user, StatusOf(record), new Money(record.Total - record.Refunded));

    // The Hindi name is only in what was printed, where the lines stand in the same order.
    private static List<LineOfReceipt> RefundLines(UnitOfWork unit, long receiptId)
    {
        var printed = ReceiptSnapshot.Read(Query<string>(
            unit, "SELECT print_snapshot_json FROM receipt WHERE id = @receiptId;", new { receiptId }).Single()).Lines;

        return Query<(long Id, long Charge, string Fee, string Period, long Paid, long Refunded)>(
                unit,
                """
                SELECT l.id, l.charge_id, l.head_name, l.period_label, l.amount_paise,
                    ifnull((SELECT sum(f.amount_paise) FROM refund_line f WHERE f.receipt_line_id = l.id), 0)
                FROM receipt_line l WHERE l.receipt_id = @receiptId ORDER BY l.line_no;
                """,
                new { receiptId })
            .Select((row, i) => new LineOfReceipt(
                new RefundableLine(row.Id, row.Fee, row.Period, new Money(row.Paid), new Money(row.Refunded)),
                row.Charge,
                printed[i].FeeHindi))
            .ToList();
    }

    // No new cash on or before the day of the latest count: it would be in no expected total (DEC-96).
    private static bool IsCashClosed(UnitOfWork unit, DateOnly day) => Query<long>(
        unit,
        "SELECT EXISTS (SELECT 1 FROM cash_day WHERE business_date >= @on AND reopened_at IS NULL);",
        new { on = Text(day) }).Single() == 1;

    private static bool IsDayClosed(UnitOfWork unit, DateOnly day) => Query<long>(
        unit,
        "SELECT EXISTS (SELECT 1 FROM cash_day WHERE business_date = @on AND reopened_at IS NULL);",
        new { on = Text(day) }).Single() == 1;

    private static string Request(RefundMoney refund) => refund.RequestId.ToString("D");

    private static string Effect(RefundEffect effect) => effect == RefundEffect.DueAgain ? "DUE_AGAIN" : "FEE_CANCELLED";

    private sealed record LineOfReceipt(RefundableLine Line, long ChargeId, string? FeeHindi);
}
