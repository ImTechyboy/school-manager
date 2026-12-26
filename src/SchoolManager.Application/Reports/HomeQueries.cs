using SchoolManager.Application.Common;
using SchoolManager.Application.DailyBook;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Licence;

namespace SchoolManager.Application.Reports;

/// <summary>The money received on one day: what the daily collection report calls "Received".</summary>
public sealed record DayMoney(DateOnly Day, Money Received);

/// <summary>The numbers of the accountant's and the principal's Home (UI-05, UI-06).</summary>
/// <param name="Month">From the first of this month to today.</param>
/// <param name="Days">The last 14 days, the oldest first.</param>
/// <param name="Receipts">Today's, the newest first.</param>
/// <param name="CashInHand">What was counted today, or else what the daily book expects in the box.</param>
/// <param name="CashDays">Of the last 14 days, the newest first.</param>
public sealed record MoneyHome(
    DateOnly Today, Money Collected, Money Month, IReadOnlyList<DayMoney> Days, int ChequesWaiting, Money ChequesValue,
    Money Unpaid, IReadOnlyList<ReceiptRow> Receipts, Money CashInHand, IReadOnlyList<CashDayFlag> CashDays);

/// <summary>
/// Home of those who see fees. Each number is worked out from the same rows as the list it opens, so the two
/// agree.
/// </summary>
public sealed class ReadMoneyHomeAction(
    IReceiptRecords receipts, IChequeRecords cheques, IUnpaidFees unpaid, IDailyBookStore book, IClock clock) : IAction
{
    public const int DaysShown = 14;

    public static Permission Permission => new(Area.FeesOwedAndReceipts, Verb.View);

    public Task<Result<MoneyHome>> RunAsync(CurrentUser user) => FeeSetupAccess.IfAllowedAsync(user, Permission, () => Read(user));

    private Result<MoneyHome> Read(CurrentUser user)
    {
        var today = clock.Today;
        var first = ReportPeriod.Month(today).From;
        var start = today.AddDays(1 - DaysShown);

        return ReportSteps.With(
            receipts.List(new ReceiptFilter(first < start ? first : start, today)), taken =>
                ReportSteps.With(cheques.List(new ChequeFilter(ChequeStatus.Pending)), waiting =>
                    ReportSteps.With(unpaid.ReadUnpaid(), owed =>
                        ReportSteps.With(book.Read(today, user), box =>
                            ReportSteps.With(book.CashDays(start, user), days => Result.Success(
                                Add(today, taken.Rows, waiting.Rows, owed.Rows) with
                                {
                                    CashInHand = box.Count?.Counted ?? box.Expected,
                                    CashDays = days,
                                }))))));
    }

    private static MoneyHome Add(
        DateOnly today, IReadOnlyList<ReceiptRow> taken, IReadOnlyList<ChequeRow> waiting, IReadOnlyList<UnpaidStudent> owed)
    {
        // A pending cheque is not received yet (RULE-04).
        var received = taken.Where(row => row.Status == ReceiptStatus.Valid).ToList();
        var days = Enumerable.Range(0, DaysShown)
            .Select(back => today.AddDays(back - DaysShown + 1))
            .Select(day => new DayMoney(day, Sum(received.Where(row => row.Date == day), row => row.Total)))
            .ToList();
        var month = ReportPeriod.Month(today).From;

        return new(
            today, days[^1].Received, Sum(received.Where(row => row.Date >= month), row => row.Total), days,
            waiting.Count, Sum(waiting, row => row.Amount), Sum(owed, row => row.Total),
            [.. taken.Where(row => row.Date == today)], Money.Zero, []);
    }

    private static Money Sum<T>(IEnumerable<T> rows, Func<T, Money> amount) =>
        rows.Aggregate(Money.Zero, (sum, row) => sum + amount(row));
}

/// <summary>Home of the admission clerk (UI-08): the last students admitted.</summary>
public sealed class ReadAdmissionsHomeAction(IReportStore store) : IAction
{
    public const int Shown = 10;

    public static Permission Permission => new(Area.StudentDetails, Verb.Create);

    // Reading only, although the permission is to admit: without a licence key it is still shown (RULE-16).
    public Task<Result<IReadOnlyList<StudentMove>>> RunAsync(CurrentUser user) =>
        FeeSetupAccess.IfAllowedAsync(user, Permission, () => store.LastAdmitted(Shown), LicenceUse.ViewSchoolData);
}
