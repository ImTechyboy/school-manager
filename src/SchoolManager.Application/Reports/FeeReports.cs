using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Licence;

namespace SchoolManager.Application.Reports;

/// <summary>The Fees group of UI-40, and the Receipts list as a report (DEC-71).</summary>
public sealed class FeeReportsAction(
    IReportStore store, IReceiptRecords receipts, IUnpaidFees unpaid, IChequeRecords cheques) : IAction
{
    public const string NotCounted = "Cancelled and bounced receipts are not in the total.";
    public const string PendingNote = "Pending cheques are not counted as received until they are cleared.";

    private const string PaidBack = "Paid back later (refunds)";

    private static readonly PaymentMode[] Modes =
        [PaymentMode.Cash, PaymentMode.Upi, PaymentMode.Card, PaymentMode.Bank, PaymentMode.Cheque];

    public static Permission Permission => new(Area.FeesOwedAndReceipts, Verb.Export);

    public Task<Result<ReportTable>> RunAsync(CurrentUser user, ReportRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FeeSetupAccess.IfAllowedAsync(user, Permission, () => ReportSteps.Make(store, request, head => request.Kind switch
        {
            ReportKind.DailyCollection => ReportSteps.With(
                receipts.List(new ReceiptFilter(request.Period.From, request.Period.To)), list => Collection(head, request.Period, list.Rows)),
            ReportKind.FeeTypes => ReportSteps.With(store.FeeTypes(request.Period), rows => FeeTypes(head, request.Period, rows)),
            ReportKind.UnpaidFees => ReportSteps.With(unpaid.ReadUnpaid(), list => Unpaid(head, list, request.ClassId)),
            ReportKind.CancelledReceipts => ReportSteps.With(
                store.Cancelled(request.Period), rows => Cancelled(head, request.Period, rows)),
            ReportKind.Refunds => ReportSteps.With(store.Refunds(request.Period), rows => Refunds(head, request.Period, rows)),
            ReportKind.Cheques => ReportSteps.With(
                cheques.List(new ChequeFilter(request.Cheque)), list => Cheques(head, request, list.Rows)),
            _ => throw new ArgumentException($"{request.Kind} is not a fee report.", nameof(request)),
        }));
    }

    /// <summary>The receipts of UI-16 with its filters.</summary>
    /// <param name="order">The ids in the order of the screen.</param>
    public Task<Result<ReportTable>> ReceiptsAsync(CurrentUser user, ReceiptFilter filter, IReadOnlyList<long> order)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(order);

        return FeeSetupAccess.IfAllowedAsync(user, Permission, () => filter.From > filter.To
            ? FeeSetupAccess.Wrong<ReportTable>(ReadReceiptsAction.WrongDates)
            : ReportSteps.With(store.Head(), head => ReportSteps.With(
                receipts.List(filter), list => Receipts(head, filter, ReportSteps.InOrder(list.Rows, row => row.Id, order)))));
    }

    // One day shows its receipts, and a longer period its days.
    private static ReportTable Collection(ReportHead head, ReportPeriod period, IReadOnlyList<ReceiptRow> all)
    {
        var rows = all.Where(row => row.Status is ReceiptStatus.Valid or ReceiptStatus.Pending).ToList();
        var left = all.Count - rows.Count;
        var notes = new List<string>();

        if (rows.Any(IsPending))
        {
            notes.Add(PendingNote);
        }

        if (left > 0)
        {
            notes.Add(left == 1
                ? "1 cancelled or bounced receipt is not in this report."
                : $"{IndianFormat.Count(left)} cancelled or bounced receipts are not in this report.");
        }

        var table = period.From == period.To ? ByReceipt(head, period, rows) : ByDay(head, period, rows);
        return table with { Notes = notes };
    }

    private static ReportTable ByReceipt(ReportHead head, ReportPeriod period, List<ReceiptRow> rows)
    {
        var sums = Modes
            .Select(mode => new ReportSum(mode == PaymentMode.Cheque ? "Cheques cleared" : NameOf(mode), Received(rows, mode)))
            .Append(new ReportSum("Received", Received(rows)))
            .Append(new ReportSum("Cheques pending", Pending(rows)))
            .Append(new ReportSum(PaidBack, Refunded(rows)));

        return new ReportTable(
            "Daily collection",
            period.Words,
            head,
            [
                new("Receipt no.", 13), new("Student", 22), new("Class", 14), new("Paid by", 9), new("Collected by", 15),
                new("Received", 13, true, true), new("Cheque pending", 14, true, true),
            ],
            [
                .. rows.OrderBy(row => ReceiptNumber.Order(row.Number)).Select(row => new ReportRow(
                [
                    row.Number, row.Student, row.Class, NameOf(row.PaidBy), row.CollectedBy,
                    IsPending(row) ? null : row.Total, IsPending(row) ? row.Total : null,
                ])),
            ],
            Permission)
        {
            Sums = [.. sums.Where(sum => sum.Amount > Money.Zero)],
        };
    }

    private static ReportTable ByDay(ReportHead head, ReportPeriod period, List<ReceiptRow> rows) => new(
        "Daily collection",
        period.Words,
        head,
        [
            new("Date", 13), new("Receipts", 9, true, true), new("Cash", 13, true, true), new("UPI", 13, true, true),
            new("Card", 13, true, true), new("Bank", 13, true, true), new("Cheques cleared", 13, true, true),
            new("Received", 14, true, true), new("Cheques pending", 13, true, true),
        ],
        [
            .. rows.GroupBy(row => row.Date).OrderBy(day => day.Key).Select(day => new ReportRow(
            [
                day.Key, day.Count(), .. Modes.Select(mode => (object?)Received(day, mode)), Received(day), Pending(day),
            ])),
        ],
        Permission)
    {
        Sums = Refunded(rows) is var refunded && refunded > Money.Zero ? [new(PaidBack, refunded)] : [],
    };

    private static ReportTable FeeTypes(ReportHead head, ReportPeriod period, IReadOnlyList<FeeTypeMoney> rows)
    {
        var refunded = Add(rows, row => row.Refunded);

        return new(
            "Collection by fee type",
            period.Words,
            head,
            [new("Fee type", 40), new("Received", 20, true, true), new("GST in it", 20, true, true), new("Cheques pending", 20, true, true)],
            [.. rows.Select(row => new ReportRow([row.FeeType, row.Received, row.Gst, row.Pending]))],
            Permission)
        {
            Sums = refunded > Money.Zero ? [new(PaidBack, refunded)] : [],
            Notes = rows.Any(row => row.Pending > Money.Zero) ? [PendingNote] : [],
        };
    }

    private static ReportTable Unpaid(ReportHead head, UnpaidList list, long? classId)
    {
        var name = list.Rows.FirstOrDefault(row => row.ClassId == classId)?.ClassLevel;

        return new(
            "Unpaid fees",
            $"{(classId is null ? "All classes" : name ?? "One class")}, on {IndianFormat.Date(list.Today)}",
            head,
            [
                new("Admission no.", 11), new("Student", 20), new("Class", 14), new("Left on", 11), new("Parent", 18), new("Phone", 12),
                new("Oldest due", 12), new("Days late", 7, true), new("Total due", 12, true, true),
            ],
            [
                .. list.Rows.Where(row => new UnpaidFilter(classId).Fits(row)).Select(row => new ReportRow(
                    [row.AdmissionNo, row.Name, row.ClassName, row.LeftOn, row.Parent, row.Phone, row.OldestDue, row.DaysLate, row.Total])),
            ],
            Permission);
    }

    private static ReportTable Cancelled(ReportHead head, ReportPeriod period, IReadOnlyList<CancelledReceipt> rows) => new(
        "Cancelled receipts",
        $"Cancelled {(period.From == period.To ? "on" : "in")} {period.Words}",
        head,
        [
            new("Cancelled on", 12), new("Receipt no.", 12), new("Receipt date", 12), new("Student", 18), new("Class", 12),
            new("Amount", 11, true, true), new("Cancelled by", 13), new("Reason", 20),
        ],
        [
            .. rows.Select(row => new ReportRow(
                [row.CancelledOn, row.Number, row.Date, row.Student, row.Class, row.Total, row.By, row.Reason])),
        ],
        Permission);

    private static ReportTable Refunds(ReportHead head, ReportPeriod period, IReadOnlyList<PaidBack> rows) => new(
        "Refunds",
        $"Paid back {(period.From == period.To ? "on" : "in")} {period.Words}",
        head,
        [
            new("Date", 11), new("Voucher no.", 12), new("Receipt no.", 12), new("Student", 18), new("Class", 12), new("Paid by", 8),
            new("Approved by", 12), new("Reason", 20), new("Amount", 11, true, true),
        ],
        [
            .. rows.Select(row => new ReportRow(
                [row.Date, row.Number, row.Receipt, row.Student, row.Class, NameOf(row.PaidBy), row.By, row.Reason, row.Total])),
        ],
        Permission);

    private static ReportTable Cheques(ReportHead head, ReportRequest request, IReadOnlyList<ChequeRow> all)
    {
        var rows = all.Where(row => request.Period.Holds(row.ReceivedOn)).ToList();

        return new(
            request.Cheque is { } status ? $"{status} cheques" : "Cheques",
            $"Received {(request.Period.From == request.Period.To ? "on" : "in")} {request.Period.Words}",
            head,
            [
                new("Cheque no.", 13), new("Receipt no.", 14), new("Received on", 13), new("Student", 24), new("Status", 11),
                new("Days waiting", 9, true), new("Amount", 13, true),
            ],
            [
                .. rows.Select(row => new ReportRow(
                [
                    row.ChequeNumber, row.ReceiptNumber, row.ReceivedOn, row.Student, row.Status.ToString(), row.DaysWaiting,
                    row.Amount,
                ])),
            ],
            Permission)
        {
            // Together they would add up to nothing useful.
            Sums =
            [
                .. Enum.GetValues<ChequeStatus>()
                    .Select(one => new ReportSum(one.ToString(), Add(rows.Where(row => row.Status == one), row => row.Amount)))
                    .Where(sum => sum.Amount > Money.Zero),
            ],
        };
    }

    private static ReportTable Receipts(ReportHead head, ReceiptFilter filter, IReadOnlyList<ReceiptRow> rows)
    {
        var about = new List<string>
        {
            (filter.From, filter.To) switch
            {
                (null, null) => "All dates",
                ({ } from, null) => $"From {IndianFormat.Date(from)}",
                (null, { } to) => $"Up to {IndianFormat.Date(to)}",
                ({ } from, { } to) => new ReportPeriod(from, to).Words,
            },
        };

        if (filter.PaidBy is { } mode)
        {
            about.Add($"Paid by {NameOf(mode)}");
        }

        if (filter.Status is { } status)
        {
            about.Add(status.ToString());
        }

        ReportSteps.AddText(about, filter.Text);

        return new(
            "Receipts",
            string.Join(", ", about),
            head,
            [
                new("Receipt no.", 12), new("Date", 11), new("Student", 20), new("Class", 14), new("Paid by", 8),
                new("Status", 10), new("Collected by", 14), new("Amount", 11, true, true),
            ],
            [
                .. rows.Select(row => new ReportRow(
                    [row.Number, row.Date, row.Student, row.Class, NameOf(row.PaidBy), row.Status.ToString(), row.CollectedBy, row.Total],
                    Counts: Counts(row))),
            ],
            Permission)
        {
            Notes = rows.All(Counts) ? [] : [NotCounted],
        };
    }

    private static string NameOf(PaymentMode mode) => mode == PaymentMode.Upi ? "UPI" : mode.ToString();

    private static bool Counts(ReceiptRow row) => row.Status is ReceiptStatus.Valid or ReceiptStatus.Pending;

    private static bool IsPending(ReceiptRow row) => row.Status == ReceiptStatus.Pending;

    private static Money Received(IEnumerable<ReceiptRow> rows, PaymentMode? mode = null) =>
        Add(rows.Where(row => !IsPending(row) && (mode is null || row.PaidBy == mode)), row => row.Total);

    private static Money Pending(IEnumerable<ReceiptRow> rows) => Add(rows.Where(IsPending), row => row.Total);

    private static Money Refunded(IEnumerable<ReceiptRow> rows) => Add(rows, row => row.Refunded);

    private static Money Add<T>(IEnumerable<T> rows, Func<T, Money> amount) =>
        rows.Aggregate(Money.Zero, (sum, row) => sum + amount(row));
}

/// <summary>RULE-03: only the principal sees what each staff member has given.</summary>
public sealed class DiscountReportAction(IReportStore store) : IAction
{
    public static Permission Permission => new(Area.Discounts, Verb.Approve);

    public Task<Result<ReportTable>> RunAsync(CurrentUser user, ReportRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FeeSetupAccess.IfAllowedAsync(user, Permission, () => ReportSteps.Make(store, request, head =>
            ReportSteps.With(store.Given(request.Period), rows => new ReportTable(
                "Discounts and removed fines",
                $"Given {(request.Period.From == request.Period.To ? "on" : "in")} {request.Period.Words}",
                head,
                [
                    new("Approved by", 40), new("Discounts", 20, true, true), new("Removed fines", 20, true, true),
                    new("Total", 20, true, true),
                ],
                [.. rows.Select(row => new ReportRow([row.Staff, row.Discounts, row.Fines, row.Discounts + row.Fines]))],
                Permission)
            {
                Notes = ["Sibling discounts are not in this report. Nobody approves them one by one."],
            })), LicenceUse.ViewSchoolData); // Reading only, although the permission is to approve (RULE-16).
    }
}

/// <summary>What the report actions share.</summary>
internal static class ReportSteps
{
    public static Result<ReportTable> Make(IReportStore store, ReportRequest request, Func<ReportHead, Result<ReportTable>> make)
    {
        if (request.Period.From > request.Period.To)
        {
            return FeeSetupAccess.Wrong<ReportTable>(ReadReceiptsAction.WrongDates);
        }

        return With(store.Head(), make);
    }

    public static Result<TOut> With<TIn, TOut>(Result<TIn> read, Func<TIn, TOut> make) =>
        read.IsSuccess ? Result.Success(make(read.Value)) : Result.Failure<TOut>(read.Error!);

    public static Result<TOut> With<TIn, TOut>(Result<TIn> read, Func<TIn, Result<TOut>> make) =>
        read.IsSuccess ? make(read.Value) : Result.Failure<TOut>(read.Error!);

    /// <summary>The rows as the user sorted them. A row that is new since then comes last.</summary>
    public static IReadOnlyList<T> InOrder<T>(IReadOnlyList<T> rows, Func<T, long> id, IReadOnlyList<long> order)
    {
        var places = order.Select((one, at) => (one, at)).ToDictionary(pair => pair.one, pair => pair.at);

        return [.. rows.OrderBy(row => places.GetValueOrDefault(id(row), int.MaxValue))];
    }

    public static void AddText(List<string> about, string? typed)
    {
        if (Domain.Students.TextCleaner.Clean(typed) is { Length: > 0 } text)
        {
            about.Add($"\"{text}\"");
        }
    }
}
