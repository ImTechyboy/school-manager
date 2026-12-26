using SchoolManager.Application.Common;
using SchoolManager.Application.DailyBook;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Licence;

namespace SchoolManager.Application.Reports;

/// <summary>
/// The Money group of UI-40. The daily book for one day is also what Print on UI-22 gives. It is made from the same
/// days as the page, so they cannot differ.
/// </summary>
public sealed class MoneyReportsAction(IReportStore store, IDailyBookStore book) : IAction
{
    public const string CancelledNote = "Cancelled expenses are not in the totals.";

    public static Permission Permission => new(Area.DailyBook, Verb.Export);

    public Task<Result<ReportTable>> RunAsync(CurrentUser user, ReportRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FeeSetupAccess.IfAllowedAsync(user, Permission, () => ReportSteps.Make(store, request, head => request.Kind switch
        {
            ReportKind.DailyBook => ReportSteps.With(
                book.ReadDays(request.Period.From, request.Period.To, user),
                days => request.Period.From == request.Period.To
                    ? OneDay(head, request.Period, days[0])
                    : ByDay(head, request.Period, days)),
            ReportKind.Expenses => ReportSteps.With(store.Expenses(request.Period), rows => Expenses(head, request.Period, rows)),
            _ => throw new ArgumentException($"{request.Kind} is not a money report.", nameof(request)),
        }), LicenceUse.Export);
    }

    private static ReportTable OneDay(ReportHead head, ReportPeriod period, DailyBookDay day)
    {
        var sums = new List<ReportSum>
        {
            new("Opening cash", day.Opening),
            new("Cash in", day.CashIn),
            new("Cash out", day.CashOut),
            new("Expected cash", day.Expected),
        };

        if (day.Count is { } count)
        {
            sums.Add(new("Counted cash", count.Counted));

            // A right count has no line for a gap (BUG-217).
            if (count.Gap != Money.Zero)
            {
                sums.Add(count.Gap < Money.Zero ? new("Short", Money.Zero - count.Gap) : new("Extra", count.Gap));
            }
        }

        foreach (var (name, totals) in new[] { ("UPI", day.Upi), ("Card", day.Card), ("Bank", day.Bank) })
        {
            sums.Add(new($"{name} received", totals.Received));
            sums.Add(new($"{name} paid out", totals.PaidOut));
            sums.Add(new($"{name} net", totals.Net));
        }

        sums.Add(new("Cheques cleared", day.ClearedCheques));
        sums.Add(new("Cheques pending (not received yet)", day.PendingCheques));

        return new ReportTable(
            "Daily book",
            period.Words,
            head,
            [new("Entry", 22), new("Details", 34), new("Paid by", 18), new("Money in", 13, true), new("Money out", 13, true)],
            [
                .. day.Entries.Select(entry => new ReportRow(
                [
                    DailyBookRules.Words(entry),
                    entry.Source == BookSource.CashMovement ? null : entry.About,
                    entry.Tag.Length > 0 && !entry.IsReversal ? $"{NameOf(entry.Mode)}, {entry.Tag.ToLowerInvariant()}" : NameOf(entry.Mode),
                    entry.IsIn ? entry.Amount : null,
                    entry.IsIn ? null : entry.Amount,
                ])),
            ],
            Permission)
        {
            Sums = sums,
            Notes = day.Count?.Note is { Length: > 0 } note ? [$"Note on the count: {note}"] : [],
        };
    }

    private static ReportTable ByDay(ReportHead head, ReportPeriod period, IReadOnlyList<DailyBookDay> days) => new(
        "Daily book",
        period.Words,
        head,
        [
            new("Date", 12), new("Opening cash", 12, true), new("Cash in", 11, true, true), new("Cash out", 11, true, true),
            new("Expected cash", 12, true), new("Counted cash", 12, true), new("Short or extra", 10, true, true),
            new("UPI net", 11, true, true), new("Card net", 11, true, true), new("Bank net", 11, true, true),
        ],
        [
            .. days.Select(day => new ReportRow(
            [
                day.Date, day.Opening, day.CashIn, day.CashOut, day.Expected, day.Count?.Counted, day.Count?.Gap,
                day.Upi.Net, day.Card.Net, day.Bank.Net,
            ])),
        ],
        Permission);

    private static ReportTable Expenses(ReportHead head, ReportPeriod period, IReadOnlyList<ExpenseLine> rows) => new(
        "Expenses by category",
        period.Words,
        head,
        [
            new("Category", 16), new("Date", 11), new("Voucher no.", 13), new("Paid to", 20), new("Paid by", 9), new("Note", 20),
            new("Status", 10), new("Amount", 11, true, true),
        ],
        [
            .. rows.OrderBy(row => row.Category, StringComparer.OrdinalIgnoreCase).ThenBy(row => row.Date).Select(row => new ReportRow(
                [
                    row.Category, row.Date, row.Number, row.PaidTo, NameOf(row.PaidBy), row.Note,
                    row.IsCancelled ? "Cancelled" : null, row.Amount,
                ],
                Counts: !row.IsCancelled)),
        ],
        Permission)
    {
        Sums =
        [
            .. rows.Where(row => !row.IsCancelled)
                .GroupBy(row => row.Category)
                .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
                .Select(group => new ReportSum(group.Key, group.Aggregate(Money.Zero, (sum, row) => sum + row.Amount))),
        ],
        Notes = rows.Any(row => row.IsCancelled) ? [CancelledNote] : [],
    };

    private static string NameOf(PaymentMode mode) => mode == PaymentMode.Upi ? "UPI" : mode.ToString();
}
