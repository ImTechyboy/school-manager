using SchoolManager.Application.Common;
using SchoolManager.Application.DailyBook;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Reports;
using SchoolManager.Application.Security;
using SchoolManager.Data.Backup;
using SchoolManager.Data.Repositories;
using SchoolManager.Domain.Amounts;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>
/// TASK-051: a made-up month, July 2026, done through the app's actions. The test keeps its own count of every
/// rupee, and the daily books, the reports and what the students owe must agree with it.
/// </summary>
public sealed class MonthTests : FeeTests
{
    private const int Students = 40;
    private const int Receipts = 200;
    private const int PerDay = 8;
    private const long BounceCharge = 100;

    private static readonly CurrentUser Accountant = new(71, "Ravi", Role.Accountant);
    private static readonly CurrentUser Head = new(72, "Head", Role.Principal);

    private static readonly PaymentMode[] Modes =
        [PaymentMode.Cash, PaymentMode.Upi, PaymentMode.Card, PaymentMode.Bank, PaymentMode.Cheque];

    private readonly ReceiptRepository _receipts;
    private readonly DailyBookRepository _book;
    private readonly ReportMaker _reports;

    private readonly List<Taken> _taken = [];
    private readonly Dictionary<int, DayCount> _days = [];
    private readonly long[] _ids = new long[Students];
    private readonly long[] _bounces = new long[Students];
    private readonly long[] _dueAgain = new long[Students];
    private readonly List<long> _refunds = [];

    public MonthTests()
    {
        _pc.Execute($"INSERT INTO app_user (id, username, display_name, role, password_hash, created_at, created_by) VALUES (71, 'ravi', 'Ravi', 'ACCOUNTANT', 'x', {By}), (72, 'head', 'Head', 'PRINCIPAL', 'x', {By});");
        _pc.Execute($"UPDATE app_setting SET value = '{BounceCharge * 100}' WHERE key = 'fees.bounce_charge_paise';");
        _receipts = new ReceiptRepository(_pc.Database, _clock);
        _book = new DailyBookRepository(_pc.Database, _clock);
        var store = new ReportRepository(_pc.Database, _clock);
        _reports = new ReportMaker(
            store, new FeeReportsAction(store, _receipts, _students, _receipts), new DiscountReportAction(store),
            new StudentReportsAction(store, _students), new MoneyReportsAction(store, _book));

        // The test school has records of December 2026, and this month is before them.
        Assert.True(new DailyData(_pc.Database, _pc.Reader(), _clock).ConfirmClock(Principal).Value);
    }

    // TEST-132
    [Fact]
    public async Task A_month_of_200_receipts_agrees_in_the_books_the_reports_and_the_balances()
    {
        await Save(Plan(1, "Tuition", 2000), Plan(2, "Tuition", 2500));

        for (var at = 0; at < Students; at++)
        {
            _ids[at] = await Admit("2026-04-01", section: at < Students / 2 ? 11 : 12);
        }

        var opening = 0L;

        for (var number = 1; number <= 31; number++)
        {
            On($"2026-07-{number:D2}");
            var day = _days[number] = new DayCount { Opening = opening };

            await SettleCheques(number, day);
            await Collect(number, day);
            await CancelReceipts(number, day);
            await RefundMoney(number, day);
            await SpendAndMove(number, day);

            await AgreesWithBook(number);
            opening = await CountCash(number, day);
        }

        // A counted day never changes, whatever happened after it.
        foreach (var number in _days.Keys)
        {
            await AgreesWithBook(number);
            var book = await Book(number);
            Assert.Equal(Rupees(_days[number].Counted), book.Count?.Counted);
        }

        Assert.Equal(Receipts, _taken.Count);
        Assert.Equal(5, _taken.Count(one => one.Cancelled));
        Assert.Equal(3, _taken.Count(one => one.Bounced));
        Assert.Equal(2, _refunds.Count);

        await ReportsAgree();
        BalancesAgree();
    }

    private static Money Rupees(long rupees) => Money.FromRupees(rupees);

    // Cheques clear two days after they come in. Those of the last day of collecting are still waiting.
    private async Task SettleCheques(int number, DayCount day)
    {
        foreach (var cheque in _taken.Where(one => one.Mode == PaymentMode.Cheque && !one.Cancelled && !one.Bounced).ToList())
        {
            if (cheque.Day == number - 1 && cheque.Day is 4 or 11 && !_taken.Any(one => one.Day == cheque.Day && one.Bounced))
            {
                var bounced = await new BounceChequeAction(_receipts).RunAsync(Accountant, cheque.Id, "No money in the account");
                Assert.True(bounced.IsSuccess, bounced.Error?.Message);
                Bounce(cheque);
            }
            else if (cheque.Day == number - 2 && cheque.Day < 25)
            {
                var cleared = await new ClearChequeAction(_receipts).RunAsync(Accountant, cheque.Id);
                Assert.True(cleared.IsSuccess, cleared.Error?.Message);
                cheque.Cleared = true;
                day.Cleared += cheque.Rupees;
            }
        }

        // One bounces after it cleared, which only the principal can record.
        if (number == 20)
        {
            var cheque = _taken.First(one => one.Cleared && one.Day == 15);
            var bounced = await new BounceChequeAction(_receipts).RunAsync(Head, cheque.Id, "The bank took it back");
            Assert.True(bounced.IsSuccess, bounced.Error?.Message);
            Bounce(cheque);
            day.Cleared -= cheque.Rupees;
        }
    }

    private void Bounce(Taken cheque)
    {
        cheque.Bounced = true;
        _bounces[cheque.Student]++;
    }

    private async Task Collect(int number, DayCount day)
    {
        for (var turn = 0; turn < PerDay && _taken.Count < Receipts; turn++)
        {
            var at = _taken.Count;
            var student = at % Students;
            var mode = Modes[(at + (at / Students)) % Modes.Length];
            var rupees = 700 + ((at * 37) % 400);
            var payment = new Payment(_ids[student], Rupees(rupees), _clock.Today);
            var preview = await new PreviewPaymentAction(_receipts).RunAsync(Accountant, payment);
            Assert.True(preview.IsSuccess, preview.Error?.Message);
            var saved = await new CollectFeeAction(_receipts).RunAsync(
                Accountant, new CollectFee(Guid.NewGuid(), payment, preview.Value.Lines, mode));
            Assert.True(saved.IsSuccess, saved.Error?.Message);
            _taken.Add(new Taken(saved.Value.Id, number, student, mode, rupees));

            switch (mode)
            {
                case PaymentMode.Cash:
                    day.CashIn += rupees;
                    break;
                case PaymentMode.Cheque:
                    day.Pending += rupees;
                    break;
                default:
                    day.Received[mode] = day.Received.GetValueOrDefault(mode) + rupees;
                    break;
            }
        }
    }

    // Five: cash and UPI on the day they were made, cash and card later, and a cheque that still waits.
    private async Task CancelReceipts(int number, DayCount day)
    {
        (Taken Receipt, CurrentUser By)? chosen = number switch
        {
            3 => (Pick(3, PaymentMode.Cash), Accountant),
            6 => (Pick(6, PaymentMode.Upi), Accountant),
            13 => (Pick(7, PaymentMode.Cash), Head),
            18 => (Pick(10, PaymentMode.Card), Head),
            22 => (Pick(22, PaymentMode.Cheque), Accountant),
            _ => null,
        };

        if (chosen is not var (receipt, user))
        {
            return;
        }

        var cancelled = await new CancelReceiptAction(_receipts).RunAsync(user, receipt.Id, "Entered by mistake");
        Assert.True(cancelled.IsSuccess, cancelled.Error?.Message);
        receipt.Cancelled = true;

        if (receipt.Mode == PaymentMode.Cash)
        {
            day.CashOut += receipt.Rupees;
        }
        else if (receipt.Mode != PaymentMode.Cheque)
        {
            day.Received[receipt.Mode] = day.Received.GetValueOrDefault(receipt.Mode) - receipt.Rupees;
        }
        else
        {
            // Cancelled on the day it came in, so it no longer waits at the end of that day.
            day.Pending -= receipt.Rupees;
        }
    }

    // One in cash, whose fee is cancelled, and one by UPI, whose fee is due again.
    private async Task RefundMoney(int number, DayCount day)
    {
        (PaymentMode Mode, int Day, long Rupees, RefundEffect Effect)? chosen = number switch
        {
            16 => (PaymentMode.Cash, 14, 300, RefundEffect.FeeCancelled),
            24 => (PaymentMode.Upi, 19, 250, RefundEffect.DueAgain),
            _ => null,
        };

        if (chosen is not var (mode, from, rupees, effect))
        {
            return;
        }

        var receipt = Pick(from, mode);
        var read = await new ReadRefundAction(_receipts).RunAsync(Head, receipt.Id);
        Assert.True(read.IsSuccess, read.Error?.Message);
        var line = read.Value.Lines.First(one => one.Left >= Rupees(rupees));
        var saved = await new RefundAction(_receipts).RunAsync(
            Head, new RefundMoney(Guid.NewGuid(), receipt.Id, [new(line.ReceiptLineId, Rupees(rupees), effect)], mode, "Left the bus"));
        Assert.True(saved.IsSuccess, saved.Error?.Message);
        _refunds.Add(rupees);

        if (effect == RefundEffect.DueAgain)
        {
            _dueAgain[receipt.Student] += rupees;
        }

        if (mode == PaymentMode.Cash)
        {
            day.CashOut += rupees;
        }
        else
        {
            day.PaidOut[mode] = day.PaidOut.GetValueOrDefault(mode) + rupees;
        }
    }

    private async Task SpendAndMove(int number, DayCount day)
    {
        var category = _book.Categories().Value[0].Id;
        var cash = await Expense(category, 200, PaymentMode.Cash);
        day.CashOut += 200;

        if (number % 3 == 0)
        {
            await Expense(category, 350, PaymentMode.Upi);
            day.PaidOut[PaymentMode.Upi] = day.PaidOut.GetValueOrDefault(PaymentMode.Upi) + 350;
        }

        if (number == 9)
        {
            await Expense(category, 1000, PaymentMode.Bank);
            day.PaidOut[PaymentMode.Bank] = day.PaidOut.GetValueOrDefault(PaymentMode.Bank) + 1000;
        }

        // An expense cancelled on a later day comes back into the box on that day.
        if (number == 8)
        {
            _days[number].Later = cash;
        }
        else if (number == 10)
        {
            var cancelled = await new CancelExpenseAction(_book).RunAsync(Head, _days[8].Later, "Paid twice");
            Assert.True(cancelled.IsSuccess, cancelled.Error?.Message);
            day.CashIn += 200;
        }

        if (number == 1)
        {
            await MoveCash(MovementKind.Added, 1000);
            day.CashIn += 1000;
        }
        else if (number % 5 == 0)
        {
            await MoveCash(MovementKind.ToBank, 1500);
            day.CashOut += 1500;
        }
        else if (number == 17)
        {
            await MoveCash(MovementKind.TakenByOwner, 500);
            day.CashOut += 500;

            // Saved by mistake and cancelled at once: out and back in.
            var wrong = await MoveCash(MovementKind.TakenByOwner, 900);
            var cancelled = await new CancelCashMovementAction(_book).RunAsync(Accountant, wrong, "Not taken");
            Assert.True(cancelled.IsSuccess, cancelled.Error?.Message);
            day.CashOut += 900;
            day.CashIn += 900;
        }
    }

    private async Task<long> Expense(long category, long rupees, PaymentMode mode)
    {
        var saved = await new AddExpenseAction(_book, _clock).RunAsync(
            Accountant, new NewExpense(_clock.Today, category, "Stationery shop", Rupees(rupees), mode));
        Assert.True(saved.IsSuccess, saved.Error?.Message);
        return saved.Value.Id;
    }

    private async Task<long> MoveCash(MovementKind kind, long rupees)
    {
        var saved = await new AddCashMovementAction(_book).RunAsync(Accountant, new NewCashMovement(kind, Rupees(rupees)));
        Assert.True(saved.IsSuccess, saved.Error?.Message);
        return saved.Value;
    }

    // The count is the test's own figure, ₹10 short on one day, so the next day starts from what was counted.
    private async Task<long> CountCash(int number, DayCount day)
    {
        var shortBy = number == 12 ? 10 : 0;
        day.Counted = day.Expected - shortBy;
        var closed = await new CloseDayAction(_book, _clock).RunAsync(
            Accountant, new NewCount(_clock.Today, Rupees(day.Counted), shortBy > 0 ? "Change given by mistake" : null));
        Assert.True(closed.IsSuccess, closed.Error?.Message);
        Assert.Equal(Money.Zero - Rupees(shortBy), closed.Value.Gap);
        return day.Counted;
    }

    private Taken Pick(int day, PaymentMode mode) =>
        _taken.First(one => one.Day == day && one.Mode == mode && !one.Cancelled && !one.Bounced);

    private async Task<DailyBookDay> Book(int number)
    {
        var read = await new ReadDailyBookAction(_book).RunAsync(Head, Date($"2026-07-{number:D2}"));
        Assert.True(read.IsSuccess, read.Error?.Message);
        return read.Value;
    }

    private async Task AgreesWithBook(int number)
    {
        var day = _days[number];
        var book = await Book(number);

        ModeTotals Totals(PaymentMode mode) =>
            new(Rupees(day.Received.GetValueOrDefault(mode)), Rupees(day.PaidOut.GetValueOrDefault(mode)));

        Assert.Equal(
            (number, Rupees(day.Opening), Rupees(day.CashIn), Rupees(day.CashOut), Rupees(day.Expected)),
            (number, book.Opening, book.CashIn, book.CashOut, book.Expected));
        Assert.Equal(
            (number, Totals(PaymentMode.Upi), Totals(PaymentMode.Card), Totals(PaymentMode.Bank)),
            (number, book.Upi, book.Card, book.Bank));
        Assert.Equal((number, Rupees(day.Cleared), Rupees(day.Pending)), (number, book.ClearedCheques, book.PendingCheques));
    }

    private async Task ReportsAgree()
    {
        var month = new ReportPeriod(Date("2026-07-01"), Date("2026-07-31"));
        var good = _taken.Where(one => !one.Cancelled && !one.Bounced).ToList();
        var pending = good.Where(one => one.Mode == PaymentMode.Cheque && !one.Cleared).ToList();
        var received = good.Except(pending).ToList();
        long Of(PaymentMode mode) => received.Where(one => one.Mode == mode).Sum(one => one.Rupees);

        // One row for each day of collecting, and the totals under them.
        var days = await Report(ReportKind.DailyCollection, month);
        Assert.Equal(25, days.Rows.Count);

        foreach (var row in days.Rows)
        {
            var date = (DateOnly)row.Cells[0]!;
            var ofDay = good.Where(one => one.Day == date.Day).ToList();

            Assert.Equal(
                [date, ofDay.Count, .. Modes.Select(mode => (object?)Rupees(ofDay.Except(pending).Where(one => one.Mode == mode).Sum(one => one.Rupees))),
                    Rupees(ofDay.Except(pending).Sum(one => one.Rupees)), Rupees(ofDay.Intersect(pending).Sum(one => one.Rupees))],
                row.Cells);
        }

        Assert.Equal(
            ["Total", (long)good.Count, .. Modes.Select(mode => (object?)Rupees(Of(mode))),
                Rupees(received.Sum(one => one.Rupees)), Rupees(pending.Sum(one => one.Rupees))],
            days.Totals);
        Assert.Equal([new ReportSum("Paid back later (refunds)", Rupees(_refunds.Sum()))], days.Sums);

        // The daily books of the month add up to the same money, each by its way of paying.
        var books = new List<DailyBookDay>();

        foreach (var number in _days.Keys)
        {
            books.Add(await Book(number));
        }

        Money Sum(Func<DailyBookDay, Money> amount) => books.Aggregate(Money.Zero, (sum, book) => sum + amount(book));
        var cash = books.SelectMany(book => book.Entries)
            .Where(entry => entry.Source == BookSource.Receipt && entry.Mode == PaymentMode.Cash)
            .Aggregate(Money.Zero, (sum, entry) => entry.IsIn ? sum + entry.Amount : sum - entry.Amount);
        Assert.Equal(
            (Rupees(Of(PaymentMode.Cash)), Rupees(Of(PaymentMode.Upi)), Rupees(Of(PaymentMode.Card)), Rupees(Of(PaymentMode.Bank)), Rupees(Of(PaymentMode.Cheque))),
            (cash, Sum(book => book.Upi.Received), Sum(book => book.Card.Received), Sum(book => book.Bank.Received), Sum(book => book.ClearedCheques)));

        var types = await Report(ReportKind.FeeTypes, month);
        Assert.Equal((days.Totals[7], days.Totals[8]), (types.Totals[1], types.Totals[3]));

        var cancelled = await Report(ReportKind.CancelledReceipts, month);
        Assert.Equal(5, cancelled.Rows.Count);
        Assert.Equal(Rupees(_taken.Where(one => one.Cancelled).Sum(one => one.Rupees)), cancelled.Totals[5]);

        var cheques = await Report(ReportKind.Cheques, month);
        Assert.Equal(
            [
                new("Pending", Rupees(pending.Sum(one => one.Rupees))),
                new("Cleared", Rupees(Of(PaymentMode.Cheque))),
                new("Bounced", Rupees(_taken.Where(one => one.Bounced).Sum(one => one.Rupees))),
                new("Cancelled", Rupees(_taken.Where(one => one.Cancelled && one.Mode == PaymentMode.Cheque).Sum(one => one.Rupees))),
            ],
            cheques.Sums);

        // The unpaid report asks for the same money as the balances.
        var unpaid = await Report(ReportKind.UnpaidFees, month);
        Assert.Equal(_students.ReadUnpaid().Value.Rows.Aggregate(Money.Zero, (sum, row) => sum + row.Total), unpaid.Totals[8]);

        var home = await new ReadMoneyHomeAction(_receipts, _receipts, _students, _book, _clock).RunAsync(Accountant);
        Assert.True(home.IsSuccess, home.Error?.Message);
        Assert.Equal(Rupees(received.Sum(one => one.Rupees)), home.Value.Month);

        // The test school has a cheque of its own that still waits.
        Assert.Equal(
            (pending.Count + 1, Rupees(pending.Sum(one => one.Rupees) + 5)), (home.Value.ChequesWaiting, home.Value.ChequesValue));
    }

    // On 31 July each student owes April to July and any bounce charge, less the money that still counts.
    private void BalancesAgree()
    {
        var unpaid = _students.ReadUnpaid().Value.Rows.ToDictionary(row => row.Id, row => row.Total);

        for (var at = 0; at < Students; at++)
        {
            var billed = (4 * (at < Students / 2 ? 2000 : 2500)) + (_bounces[at] * BounceCharge);
            var paid = _taken.Where(one => one.Student == at && !one.Cancelled && !one.Bounced).Sum(one => one.Rupees);

            Assert.Equal((at, Rupees(billed - paid + _dueAgain[at])), (at, unpaid.GetValueOrDefault(_ids[at])));
        }
    }

    private async Task<ReportTable> Report(ReportKind kind, ReportPeriod period)
    {
        var made = await _reports.MakeAsync(Head, new ReportRequest(kind, period));
        Assert.True(made.IsSuccess, made.Error?.Message);
        return made.Value;
    }

    private sealed class Taken(long id, int day, int student, PaymentMode mode, long rupees)
    {
        public long Id => id;

        public int Day => day;

        public int Student => student;

        public PaymentMode Mode => mode;

        public long Rupees => rupees;

        public bool Cleared { get; set; }

        public bool Cancelled { get; set; }

        public bool Bounced { get; set; }
    }

    private sealed class DayCount
    {
        public long Opening { get; init; }

        public long CashIn { get; set; }

        public long CashOut { get; set; }

        public long Expected => Opening + CashIn - CashOut;

        public long Counted { get; set; }

        public long Cleared { get; set; }

        public long Pending { get; set; }

        public long Later { get; set; }

        public Dictionary<PaymentMode, long> Received { get; } = [];

        public Dictionary<PaymentMode, long> PaidOut { get; } = [];
    }
}
