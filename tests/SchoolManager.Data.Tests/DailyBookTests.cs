using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.DailyBook;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using SchoolManager.Data.Backup;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Repositories;
using SchoolManager.Domain.Amounts;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TASK-038: the daily book, its expenses and its cash movements (UI-22, UI-23, RULE-30, RULE-31).</summary>
public sealed class DailyBookTests : FeeTests
{
    private static readonly CurrentUser Accountant = new(71, "Ravi", Role.Accountant);
    private static readonly CurrentUser Head = new(72, "Head", Role.Principal);

    private readonly ReceiptRepository _receipts;
    private readonly DailyBookRepository _book;

    public DailyBookTests()
    {
        _pc.Execute($"INSERT INTO app_user (id, username, display_name, role, password_hash, created_at, created_by) VALUES (71, 'ravi', 'Ravi', 'ACCOUNTANT', 'x', {By}), (72, 'head', 'Head', 'PRINCIPAL', 'x', {By});");
        _receipts = new ReceiptRepository(_pc.Database, _clock);
        _book = new DailyBookRepository(_pc.Database, _clock);

        // The test school has records of December 2026, and these tests start in April.
        Assert.True(new DailyData(_pc.Database, _pc.Reader(), _clock).ConfirmClock(Principal).Value);
    }

    // TEST-106
    [Fact]
    public async Task A_day_with_every_kind_of_entry_expects_10700()
    {
        var student = await Student(("Tuition", 20000));
        On("2026-04-09");
        _pc.Execute("INSERT INTO cash_day (business_date, opening_paise, expected_paise, counted_paise, closed_at, closed_by) VALUES ('2026-04-09', 0, 1000000, 1000000, '2026-04-09T12:00:00Z', 1);");
        On("2026-04-10");
        var earlier = await Collect(student, 2500, PaymentMode.Cheque);
        On("2026-04-11");
        Assert.True((await new ClearChequeAction(_receipts).RunAsync(Accountant, earlier.Id)).IsSuccess);
        var cash = await Collect(student, 4000);
        await Collect(student, 2000);
        await Collect(student, 1500, PaymentMode.Upi);
        var pending = await Collect(student, 3000, PaymentMode.Cheque);
        var line = (await new ReadRefundAction(_receipts).RunAsync(Head, cash.Id)).Value.Lines.Single().ReceiptLineId;
        Assert.True((await new RefundAction(_receipts).RunAsync(
            Head, new RefundMoney(Guid.NewGuid(), cash.Id, [new(line, Rupees(500))], PaymentMode.Cash, "Left the bus"))).IsSuccess);
        Assert.True((await Expense(Accountant, 800)).IsSuccess);
        Assert.True((await Expense(Accountant, 300, PaymentMode.Upi)).IsSuccess);
        Assert.True((await Move(Accountant, MovementKind.ToBank, 5000)).IsSuccess);
        Assert.True((await Move(Accountant, MovementKind.Added, 1000)).IsSuccess);

        var day = await Day(Accountant, "2026-04-11");

        Assert.Equal(Rupees(10000), day.Opening);
        Assert.Equal(Rupees(7000), day.CashIn);
        Assert.Equal(Rupees(6300), day.CashOut);
        Assert.Equal(Rupees(10700), day.Expected);
        Assert.Equal((Totals(1500, 300), Totals(0, 0), Totals(0, 0)), (day.Upi, day.Card, day.Bank));
        Assert.Equal(Rupees(1200), day.Upi.Net);
        Assert.Equal(Rupees(2500), day.ClearedCheques);
        Assert.Equal(Rupees(3000), day.PendingCheques);
        Assert.Null(day.Count);

        // Pending money is a line of its own, and the UPI expense is a line that is not cash.
        Assert.Equal(
            ["Pending", "Cleared"],
            day.Entries.Where(entry => entry.Mode == PaymentMode.Cheque).Select(entry => entry.Tag));
        Assert.Equal(Rupees(3000), day.Entries.Single(entry => entry.Tag == "Pending").Amount);
        Assert.Equal(pending.Number, day.Entries.Single(entry => entry.Tag == "Pending").Number);
        Assert.Equal(
            [false],
            day.Entries.Where(entry => entry.Source == BookSource.Expense && entry.Mode == PaymentMode.Upi).Select(entry => entry.InCash));
        Assert.Equal(
            [Rupees(4000), Rupees(2000)],
            day.Entries.Where(entry => entry.Source == BookSource.Receipt && entry.InCash).Select(entry => entry.Amount));
    }

    // A pending cheque is never counted as received (acceptance criterion of TASK-038).
    [Fact]
    public async Task A_pending_cheque_is_never_received_until_it_clears()
    {
        var student = await Student(("Tuition", 20000));
        On("2026-04-11");
        var cheque = await Collect(student, 3000, PaymentMode.Cheque);

        var first = await Day(Accountant, "2026-04-11");
        Assert.Equal((Money.Zero, Money.Zero, Rupees(3000), Money.Zero), (first.CashIn, first.Expected, first.PendingCheques, first.ClearedCheques));

        On("2026-04-12");
        Assert.True((await new ClearChequeAction(_receipts).RunAsync(Accountant, cheque.Id)).IsSuccess);

        // The day it was received still shows it as pending, and the day it cleared shows it as cleared.
        var again = await Day(Accountant, "2026-04-11");
        Assert.Equal((Rupees(3000), Money.Zero), (again.PendingCheques, again.ClearedCheques));
        var cleared = await Day(Accountant, "2026-04-12");
        Assert.Equal((Money.Zero, Rupees(3000), Money.Zero), (cleared.PendingCheques, cleared.ClearedCheques, cleared.Expected));
    }

    // TEST-107
    [Fact]
    public async Task A_receipt_cancelled_after_the_count_changes_today_and_not_yesterday()
    {
        var student = await Student(("Tuition", 20000));
        On("2026-04-10");
        var receipt = await Collect(student, 1000);
        _pc.Execute("INSERT INTO cash_day (business_date, opening_paise, expected_paise, counted_paise, closed_at, closed_by) VALUES ('2026-04-10', 0, 100000, 100000, '2026-04-10T12:00:00Z', 1);");
        var before = await Day(Accountant, "2026-04-10");

        On("2026-04-11");
        Assert.True((await new CancelReceiptAction(_receipts).RunAsync(Head, receipt.Id, "Wrong student")).IsSuccess);

        var yesterday = await Day(Accountant, "2026-04-10");
        Assert.Equal((before.Opening, before.CashIn, before.CashOut, before.Expected, before.Count), (yesterday.Opening, yesterday.CashIn, yesterday.CashOut, yesterday.Expected, yesterday.Count));
        Assert.Equal(before.Entries, yesterday.Entries);
        Assert.Equal(Rupees(1000), yesterday.Expected);

        var today = await Day(Accountant, "2026-04-11");
        Assert.Equal((Rupees(1000), Money.Zero, Rupees(1000), Money.Zero), (today.Opening, today.CashIn, today.CashOut, today.Expected));
        var line = Assert.Single(today.Entries);
        Assert.Equal((receipt.Number, true, false, "Cancelled", Rupees(1000)), (line.Number, line.IsReversal, line.IsIn, line.Tag, line.Amount));
    }

    [Fact]
    public async Task A_cancelled_UPI_receipt_comes_off_the_UPI_total_of_the_day_it_is_cancelled()
    {
        var student = await Student(("Tuition", 20000));
        On("2026-04-10");
        var receipt = await Collect(student, 700, PaymentMode.Upi);
        On("2026-04-11");
        Assert.True((await new CancelReceiptAction(_receipts).RunAsync(Head, receipt.Id, "Wrong student")).IsSuccess);

        Assert.Equal(Totals(700, 0), (await Day(Accountant, "2026-04-10")).Upi);
        Assert.Equal(Totals(-700, 0), (await Day(Accountant, "2026-04-11")).Upi);
    }

    [Fact]
    public async Task A_day_with_nothing_is_empty_and_opens_with_the_last_count()
    {
        var empty = await Day(Accountant, "2026-04-11");
        Assert.Equal((Money.Zero, Money.Zero, Money.Zero, Money.Zero, 0), (empty.Opening, empty.CashIn, empty.CashOut, empty.Expected, empty.Entries.Count));
        Assert.Equal((Totals(0, 0), Totals(0, 0), Totals(0, 0), Money.Zero, Money.Zero), (empty.Upi, empty.Card, empty.Bank, empty.ClearedCheques, empty.PendingCheques));

        _pc.Execute("INSERT INTO cash_day (business_date, opening_paise, expected_paise, counted_paise, gap_note, closed_at, closed_by) VALUES ('2026-04-08', 0, 500000, 495000, 'Short', '2026-04-08T12:00:00Z', 1);");
        _pc.Execute("INSERT INTO cash_day (business_date, opening_paise, expected_paise, counted_paise, closed_at, closed_by) VALUES ('2026-04-09', 495000, 495000, 495000, '2026-04-09T12:00:00Z', 1);");
        _pc.Execute("UPDATE cash_day SET reopened_at = '2026-04-09T13:00:00Z' WHERE business_date = '2026-04-09';");

        // A count that was reopened is not the last count.
        Assert.Equal(Rupees(4950), (await Day(Accountant, "2026-04-11")).Opening);
        var counted = await Day(Accountant, "2026-04-08");
        Assert.Equal((Money.Zero, Rupees(-50)), (counted.Opening, counted.Count!.Gap));
        Assert.Equal(("Short", Rupees(4950)), (counted.Count.Note, counted.Count.Counted));
    }

    [Fact]
    public async Task An_expense_gets_a_voucher_and_is_cancelled_never_deleted()
    {
        On("2026-04-11");
        var first = (await Expense(Accountant, 800)).Value;
        var second = (await Expense(Accountant, 120, PaymentMode.Upi, "UPI 44")).Value;

        Assert.Equal(["2026-27/E-0001", "2026-27/E-0002"], [first.Voucher, second.Voucher]);
        Assert.Equal(1, Number($"SELECT count(*) FROM expense WHERE voucher_no = '2026-27/E-0001' AND paid_to = 'Power company' AND amount_paise = 80000 AND mode = 'CASH' AND reference IS NULL AND expense_date = '2026-04-11' AND created_by = 71;"));
        Assert.Equal(1, Number("SELECT count(*) FROM expense WHERE voucher_no = '2026-27/E-0002' AND reference = 'UPI 44' AND mode = 'UPI';"));
        Assert.Equal(2, Number("SELECT count(*) FROM audit_log WHERE entity = 'expense' AND action = 'ADD';"));

        // What was typed beside the payment is not in the history.
        Assert.Equal(0, Number("SELECT count(*) FROM audit_log WHERE entity = 'expense' AND new_json LIKE '%Power company%';"));

        // Today, the accountant may cancel. It stays, with its reason.
        Assert.True((await new CancelExpenseAction(_book).RunAsync(Accountant, first.Id, " Typed twice ")).IsSuccess);
        Assert.Equal(1, Number($"SELECT count(*) FROM expense WHERE id = {first.Id} AND cancelled_by = 71 AND cancel_reason = 'Typed twice' AND cancelled_at IS NOT NULL;"));
        Assert.Equal(DailyBookRules.AlreadyCancelled, (await new CancelExpenseAction(_book).RunAsync(Head, first.Id, "Again")).Error!.Message);
        Assert.Equal(DailyBookRules.NoReason, (await new CancelExpenseAction(_book).RunAsync(Head, second.Id, " \u200b ")).Error!.Message);
        Assert.Equal(1, Number("SELECT count(*) FROM audit_log WHERE entity = 'expense' AND action = 'CANCEL' AND reason = 'Typed twice';"));

        // Cancelled on the same day: it is in and out of the box on the same day.
        var day = await Day(Accountant, "2026-04-11");
        Assert.Equal((Rupees(800), Rupees(800), Money.Zero), (day.CashIn, day.CashOut, day.Expected));
        Assert.Equal("Cancelled", day.Entries.First(entry => entry.Source == BookSource.Expense && !entry.IsReversal).Tag);

        Assert.Equal(2, Number("SELECT count(*) FROM expense WHERE voucher_no LIKE '2026-27/%';"));
    }

    [Fact]
    public async Task Only_the_principal_cancels_an_entry_of_an_earlier_day()
    {
        On("2026-04-10");
        var expense = (await Expense(Accountant, 800)).Value;
        var movement = (await Move(Accountant, MovementKind.ToBank, 5000)).Value;
        On("2026-04-11");

        var shown = await Day(Accountant, "2026-04-10");
        Assert.All(shown.Entries, entry => Assert.Equal(DailyBookRules.OnlyToday, entry.CancelRefusal));
        Assert.All((await Day(Head, "2026-04-10")).Entries, entry => Assert.Null(entry.CancelRefusal));
        Assert.Equal(DailyBookRules.OnlyToday, (await new CancelExpenseAction(_book).RunAsync(Accountant, expense.Id, "Wrong")).Error!.Message);
        Assert.Equal(DailyBookRules.OnlyToday, (await new CancelCashMovementAction(_book).RunAsync(Accountant, movement, "Wrong")).Error!.Message);

        Assert.True((await new CancelExpenseAction(_book).RunAsync(Head, expense.Id, "Wrong")).IsSuccess);
        Assert.True((await new CancelCashMovementAction(_book).RunAsync(Head, movement, "Wrong")).IsSuccess);

        // The old day keeps its figures. Today gets the money back.
        var old = await Day(Accountant, "2026-04-10");
        Assert.Equal((Money.Zero, Rupees(5800), Rupees(-5800)), (old.CashIn, old.CashOut, old.Expected));
        var today = await Day(Accountant, "2026-04-11");
        // And it opens with what went out of the box the day before, which nobody counted (DEC-94).
        Assert.Equal((Rupees(-5800), Rupees(5800), Money.Zero, Money.Zero), (today.Opening, today.CashIn, today.CashOut, today.Expected));
        Assert.All(today.Entries, entry => Assert.True(entry.IsReversal && entry.IsIn && entry.InCash));
    }

    [Fact]
    public async Task Added_cash_and_cash_taken_by_the_owner_work_the_other_way_round()
    {
        On("2026-04-11");
        var added = (await Move(Accountant, MovementKind.Added, 1000)).Value;
        await Move(Accountant, MovementKind.TakenByOwner, 400);
        Assert.Equal(Rupees(600), (await Day(Accountant, "2026-04-11")).Expected);

        On("2026-04-12");
        Assert.True((await new CancelCashMovementAction(_book).RunAsync(Head, added, "Typed twice")).IsSuccess);
        Assert.Equal(Rupees(1000), (await Day(Accountant, "2026-04-12")).CashOut);
        Assert.Equal(Rupees(600), (await Day(Accountant, "2026-04-11")).Expected);
    }

    [Fact]
    public async Task What_is_typed_is_checked()
    {
        On("2026-04-11");
        var good = new NewExpense(Date("2026-04-11"), Category(), "Power company", Rupees(800), PaymentMode.Cash);
        var action = new AddExpenseAction(_book, _clock);

        async Task<string> Try(NewExpense expense) => (await action.RunAsync(Accountant, expense)).Error!.Message;

        Assert.Equal(DailyBookRules.NoCategory, await Try(good with { CategoryId = 0 }));
        Assert.Equal(DailyBookRules.NoCategoryFound, await Try(good with { CategoryId = 999 }));
        Assert.Equal(DailyBookRules.NoPaidTo, await Try(good with { PaidTo = " \u200b " }));
        Assert.Equal(DailyBookRules.NoAmount, await Try(good with { Amount = Money.Zero }));
        Assert.Equal(DailyBookRules.NoAmount, await Try(good with { Amount = Rupees(-5) }));
        Assert.Equal(DailyBookRules.NoAmount, await Try(good with { Amount = new Money(80050) }));
        Assert.Equal(DailyBookRules.FutureDate, await Try(good with { Date = Date("2026-04-12") }));
        Assert.Equal(DailyBookRules.NoDate, await Try(good with { Date = default }));
        Assert.Equal("That date is too long ago. Choose 1 Apr 2025 or later.", await Try(good with { Date = Date("2025-03-31") }));
        Assert.Equal(DailyBookRules.TooOldFor(_clock.Today), await Try(good with { Date = new DateOnly(1, 5, 1) }));
        Assert.Equal(DailyBookRules.TooLong, await Try(good with { PaidTo = new string('a', 121) }));
        Assert.Equal(DailyBookRules.WrongMode, await Try(good with { Mode = (PaymentMode)9 }));

        var move = new AddCashMovementAction(_book);
        Assert.Equal(DailyBookRules.NoAmount, (await move.RunAsync(Accountant, new NewCashMovement(MovementKind.ToBank, Money.Zero))).Error!.Message);
        Assert.Equal(DailyBookRules.NoAmount, (await move.RunAsync(Accountant, new NewCashMovement(MovementKind.ToBank, new Money(50)))).Error!.Message);

        // A cash reference is not kept.
        Assert.True((await action.RunAsync(Accountant, good with { Reference = "x" })).IsSuccess);
        Assert.Equal(1, Number("SELECT count(*) FROM expense WHERE voucher_no LIKE '2026-27/%' AND reference IS NULL;"));
        Assert.Equal(1, Number("SELECT count(*) FROM expense WHERE voucher_no LIKE '2026-27/%';"));

        // The PC's date went back.
        On("2026-04-09");
        Assert.Equal(StartupCheck.ClockWrong, await Try(good with { Date = Date("2026-04-09") }));
    }

    // DEC-94, the worked example of Issue 63.
    [Fact]
    public async Task A_day_that_was_never_counted_loses_nothing()
    {
        var student = await Student(("Tuition", 20000));
        On("2026-05-10");
        await Collect(student, 10000);
        await Close("2026-05-10", 10000);
        On("2026-05-12");
        await Collect(student, 500);
        On("2026-05-13");
        await Collect(student, 200);

        var day = await Day(Accountant, "2026-05-13");

        Assert.Equal((Rupees(10500), Rupees(10700)), (day.Opening, day.Expected));
    }

    // Every kind of cash in and out is carried, and a cancelled one on the day it was cancelled.
    [Fact]
    public async Task The_opening_of_a_day_is_what_the_day_before_expected_while_nothing_is_counted()
    {
        var student = await Student(("Tuition", 20000));
        On("2026-04-10");
        var cash = await Collect(student, 4000);
        var cancelled = await Collect(student, 700);
        var expense = (await Expense(Accountant, 800)).Value;
        await Expense(Accountant, 90, PaymentMode.Upi);
        var added = (await Move(Accountant, MovementKind.Added, 1000)).Value;
        await Move(Accountant, MovementKind.TakenByOwner, 100);
        var moved = (await Move(Accountant, MovementKind.ToBank, 300)).Value;
        On("2026-04-12");
        var line = (await new ReadRefundAction(_receipts).RunAsync(Head, cash.Id)).Value.Lines.Single().ReceiptLineId;
        Assert.True((await new RefundAction(_receipts).RunAsync(
            Head, new RefundMoney(Guid.NewGuid(), cash.Id, [new(line, Rupees(500))], PaymentMode.Cash, "Left the bus"))).IsSuccess);
        Assert.True((await new CancelReceiptAction(_receipts).RunAsync(Head, cancelled.Id, "Wrong student")).IsSuccess);
        Assert.True((await new CancelExpenseAction(_book).RunAsync(Head, expense.Id, "Wrong")).IsSuccess);
        Assert.True((await new CancelCashMovementAction(_book).RunAsync(Head, added, "Wrong")).IsSuccess);
        Assert.True((await new CancelCashMovementAction(_book).RunAsync(Head, moved, "Wrong")).IsSuccess);

        for (var date = Date("2026-04-10"); date < Date("2026-04-14"); date = date.AddDays(1))
        {
            var next = (await new ReadDailyBookAction(_book).RunAsync(Accountant, date.AddDays(1))).Value;
            var today = (await new ReadDailyBookAction(_book).RunAsync(Accountant, date)).Value;
            Assert.Equal(today.Expected, next.Opening);
        }

        // 4,000 - 500 refunded - 100 taken by the owner.
        Assert.Equal(Rupees(3400), (await Day(Accountant, "2026-04-14")).Opening);
    }

    // TEST-108
    [Fact]
    public async Task A_count_with_a_gap_needs_a_note()
    {
        On("2026-04-11");
        await Move(Accountant, MovementKind.Added, 1000);
        var close = new CloseDayAction(_book, _clock);

        var refused = await close.RunAsync(Accountant, new NewCount(Date("2026-04-11"), Rupees(950), " \u200b "));
        Assert.Equal("The count is ₹50 short. Enter a note that says why.", refused.Error!.Message);
        Assert.Equal(0, Number("SELECT count(*) FROM cash_day;"));

        var saved = await close.RunAsync(Accountant, new NewCount(Date("2026-04-11"), Rupees(950), " Fifty missing "));
        Assert.Equal(new CashCount(Rupees(950), Rupees(-50), "Fifty missing"), saved.Value);
        Assert.Equal(1, Number("SELECT count(*) FROM cash_day WHERE business_date = '2026-04-11' AND opening_paise = 0 AND expected_paise = 100000 AND counted_paise = 95000 AND gap_paise = -5000 AND gap_note = 'Fifty missing' AND closed_by = 71;"));
        Assert.Equal(1, Number("SELECT count(*) FROM audit_log WHERE entity = 'cash_day' AND action = 'CLOSE' AND user_id = 71 AND reason = 'Fifty missing';"));

        // Tomorrow's opening is today's counted amount.
        Assert.Equal(Rupees(950), (await Day(Accountant, "2026-04-12")).Opening);
        Assert.Equal(CountCashRules.AlreadyClosed, (await close.RunAsync(Head, new NewCount(Date("2026-04-11"), Rupees(950), "x"))).Error!.Message);
    }

    // TEST-109
    [Fact]
    public async Task A_counted_day_takes_no_cash_until_the_principal_reopens_it()
    {
        var student = await Student(("Tuition", 20000));
        On("2026-04-11");
        var receipt = await Collect(student, 1000);
        await Close("2026-04-11", 1000);
        var payment = new Payment(student, Rupees(100), _clock.Today);
        var lines = (await new PreviewPaymentAction(_receipts).RunAsync(Accountant, payment)).Value.Lines;

        async Task<Result<SavedReceipt>> Take(PaymentMode mode) => await new CollectFeeAction(_receipts).RunAsync(
            Accountant, new CollectFee(Guid.NewGuid(), payment, lines, mode));

        var line = (await new ReadRefundAction(_receipts).RunAsync(Head, receipt.Id)).Value.Lines.Single().ReceiptLineId;
        var refund = new RefundMoney(Guid.NewGuid(), receipt.Id, [new(line, Rupees(10))], PaymentMode.Cash, "Left the bus");

        Assert.Equal(CollectFeeAction.CountClosed, (await Take(PaymentMode.Cash)).Error!.Message);
        Assert.Equal(RefundAction.CountClosed, (await new RefundAction(_receipts).RunAsync(Head, refund)).Error!.Message);
        Assert.Equal(DailyBookRules.CountClosed, (await Expense(Accountant, 100)).Error!.Message);
        Assert.Equal(DailyBookRules.MoveClosed, (await Move(Accountant, MovementKind.ToBank, 100)).Error!.Message);
        Assert.Equal(CancelReceiptAction.TodayCounted, (await new CancelReceiptAction(_receipts).RunAsync(Head, receipt.Id, "Wrong")).Error!.Message);
        Assert.True((await Take(PaymentMode.Upi)).IsSuccess);

        var reopen = new ReopenDayAction(_book);
        Assert.Equal(AppErrorKind.Permission, (await reopen.RunAsync(Accountant, Date("2026-04-11"), "Late fee")).Error!.Kind);
        Assert.Equal(DailyBookRules.NoReason, (await reopen.RunAsync(Head, Date("2026-04-11"), " ")).Error!.Message);
        Assert.True((await reopen.RunAsync(Head, Date("2026-04-11"), "Late fee")).IsSuccess);
        Assert.Equal(CountCashRules.NotClosed, (await reopen.RunAsync(Head, Date("2026-04-11"), "Again")).Error!.Message);
        Assert.Equal(1, Number("SELECT count(*) FROM audit_log WHERE entity = 'cash_day' AND action = 'REOPEN' AND reason = 'Late fee';"));
        Assert.Null((await Day(Accountant, "2026-04-11")).Count);

        Assert.True((await Expense(Accountant, 100)).IsSuccess);
        Assert.True((await Move(Accountant, MovementKind.ToBank, 100)).IsSuccess);
        await Close("2026-04-11", 800);
        Assert.Equal(1, Number("SELECT count(*) FROM cash_day WHERE reopened_at IS NULL AND counted_paise = 80000;"));
    }

    // Days can be counted late. A day counted already keeps the figures it was counted with.
    [Fact]
    public async Task Days_are_counted_out_of_order()
    {
        On("2026-04-10");
        await Move(Accountant, MovementKind.Added, 1000);
        On("2026-04-11");
        await Move(Accountant, MovementKind.Added, 200);
        On("2026-04-12");
        await Close("2026-04-12", 1200);
        await Close("2026-04-10", 990, "Short");

        var later = await Day(Accountant, "2026-04-12");
        Assert.Equal((Rupees(1200), Money.Zero), (later.Opening, later.Count!.Gap));
        Assert.Equal(Rupees(990), (await Day(Accountant, "2026-04-11")).Opening);
        Assert.Equal(Rupees(1200), (await Day(Accountant, "2026-04-13")).Opening);
    }

    // DEC-96: money dated before the latest count would be in no expected total.
    [Fact]
    public async Task No_cash_is_dated_on_or_before_the_latest_count()
    {
        var student = await Student(("Tuition", 20000));
        On("2026-05-12");
        await Close("2026-05-10", 0);
        await Close("2026-05-12", 0);

        async Task<Result<SavedExpense>> Spend(string day, PaymentMode mode = PaymentMode.Cash) =>
            await new AddExpenseAction(_book, _clock).RunAsync(
                Accountant, new NewExpense(Date(day), Category(), "Power company", Rupees(100), mode));

        var payment = new Payment(student, Rupees(100), Date("2026-05-09"));
        var preview = await new PreviewPaymentAction(_receipts).RunAsync(Accountant, payment);
        Assert.True(preview.IsSuccess, preview.Error?.Message);
        var lines = preview.Value.Lines;

        async Task<Result<SavedReceipt>> Take() => await new CollectFeeAction(_receipts).RunAsync(
            Accountant, new CollectFee(Guid.NewGuid(), payment, lines, PaymentMode.Cash, DateApproval: new Approval(Head, "Paid then")));

        foreach (var day in new[] { "2026-05-09", "2026-05-11", "2026-05-12" })
        {
            Assert.Equal(DailyBookRules.CountClosed, (await Spend(day)).Error!.Message);
        }

        Assert.Equal(CollectFeeAction.CountClosed, (await Take()).Error!.Message);
        Assert.True((await Spend("2026-05-11", PaymentMode.Upi)).IsSuccess);

        // The latest count is reopened. The one before it still stands.
        var reopen = new ReopenDayAction(_book);
        Assert.True((await reopen.RunAsync(Head, Date("2026-05-12"), "A late bill")).IsSuccess);
        Assert.True((await Spend("2026-05-11")).IsSuccess);
        Assert.Equal(DailyBookRules.CountClosed, (await Spend("2026-05-10")).Error!.Message);
        Assert.Equal(CollectFeeAction.CountClosed, (await Take()).Error!.Message);

        Assert.True((await reopen.RunAsync(Head, Date("2026-05-10"), "A late fee")).IsSuccess);
        Assert.True((await Take()).IsSuccess);
    }

    // RULE-16: without a licence key the book can be read, and nothing is counted or reopened.
    [Fact]
    public async Task Without_a_licence_key_the_book_is_read_and_no_day_is_counted_or_reopened()
    {
        On("2026-04-11");
        await Move(Accountant, MovementKind.Added, 100);
        await Close("2026-04-10", 0);
        var gate = new LicenceGate(() => false);
        var (clerk, principal) = (Accountant with { Licence = gate }, Head with { Licence = gate });

        var day = await Day(clerk, "2026-04-11");
        Assert.Equal(Rupees(100), day.Expected);
        Assert.Equal(RolePermissions.NeedsLicence, Assert.Single(day.Entries).CancelRefusal);
        Assert.NotNull((await Day(principal, "2026-04-10")).Count);

        var close = await new CloseDayAction(_book, _clock).RunAsync(clerk, new NewCount(Date("2026-04-11"), Rupees(100)));
        var reopen = await new ReopenDayAction(_book).RunAsync(principal, Date("2026-04-10"), "Why");

        Assert.Equal(RolePermissions.NeedsLicence, close.Error!.Message);
        Assert.Equal(RolePermissions.NeedsLicence, reopen.Error!.Message);
        Assert.Equal(1, Number("SELECT count(*) FROM cash_day WHERE business_date = '2026-04-10' AND reopened_at IS NULL;"));
        Assert.Equal(1, Number("SELECT count(*) FROM cash_day;"));
    }

    // BUG-205: an earlier day would still take no cash, so it is not reopened before the later ones.
    [Fact]
    public async Task A_day_is_reopened_only_after_every_later_count()
    {
        On("2026-05-12");
        await Close("2026-05-10", 0);
        await Close("2026-05-11", 0);
        await Close("2026-05-12", 0);
        var reopen = new ReopenDayAction(_book);

        var refused = await reopen.RunAsync(Head, Date("2026-05-10"), "A late bill");

        Assert.Equal("Days up to 12 May 2026 are counted too. Reopen those first, starting with the latest.", refused.Error!.Message);
        Assert.Equal(3, Number("SELECT count(*) FROM cash_day WHERE reopened_at IS NULL;"));

        foreach (var day in new[] { "2026-05-12", "2026-05-11", "2026-05-10" })
        {
            Assert.True((await reopen.RunAsync(Head, Date(day), "A late bill")).IsSuccess);
        }
    }

    // BUG-207
    [Fact]
    public async Task A_reopened_day_is_not_the_last_count_of_the_next_opening()
    {
        On("2026-04-11");
        await Move(Accountant, MovementKind.Added, 100);
        await Close("2026-04-11", 90, "Short");
        Assert.True((await new ReopenDayAction(_book).RunAsync(Head, Date("2026-04-11"), "Counted wrong")).IsSuccess);

        Assert.Equal(Rupees(100), (await Day(Accountant, "2026-04-12")).Opening);
    }

    // BUG-207: only cash is held back by the count.
    [Fact]
    public async Task A_UPI_receipt_is_cancelled_while_today_is_counted()
    {
        var student = await Student(("Tuition", 20000));
        On("2026-04-11");
        var receipt = await Collect(student, 700, PaymentMode.Upi);
        await Close("2026-04-11", 0);

        var cancelled = await new CancelReceiptAction(_receipts).RunAsync(Head, receipt.Id, "Wrong student");

        Assert.True(cancelled.IsSuccess, cancelled.Error?.Message);
    }

    // BUG-207
    [Fact]
    public async Task UPI_paid_out_has_the_refunds_and_loses_a_cancelled_expense()
    {
        var student = await Student(("Tuition", 20000));
        On("2026-04-11");
        var receipt = await Collect(student, 1000, PaymentMode.Upi);
        var line = (await new ReadRefundAction(_receipts).RunAsync(Head, receipt.Id)).Value.Lines.Single().ReceiptLineId;
        Assert.True((await new RefundAction(_receipts).RunAsync(
            Head, new RefundMoney(Guid.NewGuid(), receipt.Id, [new(line, Rupees(400))], PaymentMode.Upi, "Left the bus"))).IsSuccess);
        var expense = (await Expense(Accountant, 300, PaymentMode.Upi)).Value;
        Assert.Equal(Totals(1000, 700), (await Day(Accountant, "2026-04-11")).Upi);

        Assert.True((await new CancelExpenseAction(_book).RunAsync(Head, expense.Id, "Wrong")).IsSuccess);

        Assert.Equal(Totals(1000, 400), (await Day(Accountant, "2026-04-11")).Upi);
    }

    [Fact]
    public async Task What_is_counted_is_checked_and_only_some_may_count()
    {
        On("2026-04-11");
        var close = new CloseDayAction(_book, _clock);
        var good = new NewCount(Date("2026-04-11"), Money.Zero);

        async Task<string> Try(NewCount count) => (await close.RunAsync(Accountant, count)).Error!.Message;

        Assert.Equal(CountCashRules.NoCount, await Try(good with { Counted = Rupees(-1) }));
        Assert.Equal(CountCashRules.NoCount, await Try(good with { Counted = new Money(50) }));
        Assert.Equal(CountCashRules.NoCount, await Try(good with { Counted = CountCashRules.Most + Rupees(1) }));
        Assert.Equal(DailyBookRules.FutureDate, await Try(good with { Date = Date("2026-04-12") }));
        Assert.Equal(DailyBookRules.NoDate, await Try(good with { Date = default }));
        Assert.Equal(DailyBookRules.TooLong, await Try(good with { Note = new string('a', 301) }));

        foreach (var role in new[] { Role.Admin, Role.Receptionist, Role.Teacher })
        {
            var user = new CurrentUser(73, "Other", role);
            Assert.Equal(AppErrorKind.Permission, (await close.RunAsync(user, good)).Error!.Kind);
            Assert.Equal(AppErrorKind.Permission, (await new ReopenDayAction(_book).RunAsync(user, good.Date, "Why")).Error!.Kind);
        }

        Assert.Equal(0, Number("SELECT count(*) FROM cash_day;"));

        // The PC's date went back.
        await Move(Accountant, MovementKind.Added, 100);
        On("2026-04-09");
        Assert.Equal(StartupCheck.ClockWrong, await Try(good with { Date = Date("2026-04-09") }));
    }

    // RULE-30: after the count, no more cash for that day.
    [Fact]
    public async Task No_cash_is_added_to_a_closed_day()
    {
        On("2026-04-11");
        _pc.Execute("INSERT INTO cash_day (business_date, opening_paise, expected_paise, counted_paise, closed_at, closed_by) VALUES ('2026-04-11', 0, 0, 0, '2026-04-11T12:00:00Z', 1);");

        Assert.Equal(DailyBookRules.CountClosed, (await Expense(Accountant, 100)).Error!.Message);
        Assert.Equal(DailyBookRules.MoveClosed, (await Move(Accountant, MovementKind.ToBank, 100)).Error!.Message);
        Assert.True((await Expense(Accountant, 100, PaymentMode.Upi)).IsSuccess);

        _pc.Execute("UPDATE cash_day SET reopened_at = '2026-04-11T13:00:00Z';");
        Assert.True((await Expense(Accountant, 100)).IsSuccess);
    }

    // A count that matched must go on matching.
    [Fact]
    public async Task No_cash_entry_is_cancelled_after_todays_count()
    {
        On("2026-04-11");
        var cash = (await Expense(Accountant, 10)).Value;
        var upi = (await Expense(Accountant, 20, PaymentMode.Upi)).Value;
        var moved = (await Move(Accountant, MovementKind.Added, 500)).Value;
        _pc.Execute("INSERT INTO cash_day (business_date, opening_paise, expected_paise, counted_paise, closed_at, closed_by) VALUES ('2026-04-11', 0, 49000, 49000, '2026-04-11T12:00:00Z', 1);");

        Assert.Equal(DailyBookRules.CancelClosed, (await new CancelExpenseAction(_book).RunAsync(Head, cash.Id, "Wrong")).Error!.Message);
        Assert.Equal(DailyBookRules.CancelClosed, (await new CancelCashMovementAction(_book).RunAsync(Head, moved, "Wrong")).Error!.Message);
        Assert.True((await new CancelExpenseAction(_book).RunAsync(Head, upi.Id, "Wrong")).IsSuccess);
        Assert.Equal(Rupees(490), (await Day(Accountant, "2026-04-11")).Expected);
    }

    [Fact]
    public async Task Only_those_with_the_daily_book_can_use_it()
    {
        On("2026-04-11");
        var admin = new CurrentUser(73, "Admin", Role.Admin);

        foreach (var user in new[] { admin, new CurrentUser(74, "Desk", Role.Receptionist), new CurrentUser(75, "Teach", Role.Teacher) })
        {
            Assert.Equal(AppErrorKind.Permission, (await new ReadDailyBookAction(_book).RunAsync(user, Date("2026-04-11"))).Error!.Kind);
            Assert.Equal(AppErrorKind.Permission, (await Expense(user, 100)).Error!.Kind);
            Assert.Equal(AppErrorKind.Permission, (await Move(user, MovementKind.Added, 100)).Error!.Kind);
            Assert.Equal(AppErrorKind.Permission, (await new CancelExpenseAction(_book).RunAsync(user, 1, "Why")).Error!.Kind);
        }

        // Only the one row of each that the test school starts with.
        Assert.Equal(2, Number("SELECT count(*) FROM expense;") + Number("SELECT count(*) FROM cash_movement;"));
    }

    private static ModeTotals Totals(long received, long paidOut) => new(Rupees(received), Rupees(paidOut));

    private async Task Close(string day, long counted, string? note = null)
    {
        var closed = await new CloseDayAction(_book, _clock).RunAsync(Accountant, new NewCount(Date(day), Rupees(counted), note));
        Assert.True(closed.IsSuccess, closed.Error?.Message);
    }

    private async Task<long> Student(params (string Type, long Rupees)[] fees)
    {
        await Save([.. fees.Select(fee => Plan(1, fee.Type, fee.Rupees))]);
        return await Admit("2026-04-01");
    }

    private async Task<SavedReceipt> Collect(long student, long rupees, PaymentMode mode = PaymentMode.Cash)
    {
        var payment = new Payment(student, Rupees(rupees), _clock.Today);
        var preview = await new PreviewPaymentAction(_receipts).RunAsync(Accountant, payment);
        Assert.True(preview.IsSuccess, preview.Error?.Message);
        var saved = await new CollectFeeAction(_receipts).RunAsync(
            Accountant, new CollectFee(Guid.NewGuid(), payment, preview.Value.Lines, mode));
        Assert.True(saved.IsSuccess, saved.Error?.Message);
        return saved.Value;
    }

    // TEST-178: a cash advance goes into the daily book and takes cash out of the box (RULE-30).
    [Fact]
    public async Task A_cash_advance_is_in_the_book_and_comes_back_when_it_is_cancelled()
    {
        On("2026-04-10");
        var work = new UnitOfWorkFactory(_pc.Database, _clock);
        var staff = (await new AddStaffAction(work, _clock).RunAsync(
            Head, new("Sunita Verma", null, "Teacher", null, null, null, new DateOnly(2020, 4, 1)))).Value;
        Assert.True((await Move(Accountant, MovementKind.Added, 10_000)).IsSuccess);
        Assert.True((await Expense(Accountant, 800)).IsSuccess);
        var cash = (await new AddStaffAdvanceAction(work, _clock).RunAsync(Head, staff, _clock.Today, 250_000, 50_000, PaymentMode.Cash, null)).Value;
        Assert.True((await new AddStaffAdvanceAction(work, _clock).RunAsync(Head, staff, _clock.Today, 100_000, 50_000, PaymentMode.Upi, null)).IsSuccess);

        var day = await Day(Accountant, "2026-04-10");
        Assert.Equal(Rupees(10_000 - 800 - 2_500), day.Expected);
        Assert.Equal(Rupees(800 + 2_500), day.CashOut);
        var lines = day.Entries.Where(entry => entry.Source == BookSource.StaffAdvance).ToList();
        Assert.Equal(["Advance: Sunita Verma", "Advance: Sunita Verma"], lines.Select(entry => entry.About));
        Assert.Equal([true, false], lines.Select(entry => entry.InCash));
        Assert.Equal(Rupees(1_000), day.Upi.PaidOut);

        // The next day opens with what is left in the box, and the busy-days listing has the day.
        Assert.Equal(Rupees(6_700), (await Day(Accountant, "2026-04-11")).Opening);

        On("2026-04-11");
        Assert.True((await new CancelStaffAdvanceAction(work, _clock).RunAsync(Head, cash, "Given twice")).IsSuccess);
        var back = await Day(Accountant, "2026-04-11");
        Assert.Equal(Rupees(6_700 + 2_500), back.Expected);
        Assert.Contains(back.Entries, entry => entry.Source == BookSource.StaffAdvance && entry.IsReversal && entry.IsIn);
        Assert.Equal(Rupees(6_700), (await Day(Accountant, "2026-04-10")).Expected);

        // BUG-587: the day after the cancelling opens with the cash that came back, and the list of the month has both days.
        Assert.Equal(Rupees(9_200), (await Day(Accountant, "2026-04-12")).Opening);
        var month = _book.ReadDays(Date("2026-04-01"), Date("2026-04-30"), Accountant).Value;
        Assert.Equal([Date("2026-04-10"), Date("2026-04-11")], month.Select(one => one.Date).Where(one => one >= Date("2026-04-10") && one <= Date("2026-04-11")));
        Assert.Equal(Rupees(9_200), month.Single(one => one.Date == Date("2026-04-11")).Expected);
    }

    // BUG-613 (DEC-137): an advance paid by cheque leaves the bank, and cancelling it brings it back. A day with only an advance is a busy day.
    [Fact]
    public async Task A_cheque_advance_counts_with_the_bank_and_a_day_with_only_an_advance_is_listed()
    {
        On("2026-04-10");
        var work = new UnitOfWorkFactory(_pc.Database, _clock);
        var staff = (await new AddStaffAction(work, _clock).RunAsync(
            Head, new("Sunita Verma", null, "Teacher", null, null, null, new DateOnly(2020, 4, 1)))).Value;
        var give = new AddStaffAdvanceAction(work, _clock);
        var cheque = (await give.RunAsync(Head, staff, _clock.Today, 70_000, 10_000, PaymentMode.Cheque, null)).Value;
        Assert.True((await give.RunAsync(Head, staff, _clock.Today, 30_000, 10_000, PaymentMode.Bank, null)).IsSuccess);

        var day = await Day(Accountant, "2026-04-10");
        Assert.Equal(Rupees(1_000), day.Bank.PaidOut);
        Assert.Equal(Money.Zero, day.Upi.PaidOut);
        Assert.Equal(Money.Zero, day.CashOut);

        var month = _book.ReadDays(Date("2026-04-01"), Date("2026-04-30"), Accountant).Value;
        Assert.Contains(Date("2026-04-10"), month.Select(one => one.Date));

        On("2026-04-11");
        Assert.True((await new CancelStaffAdvanceAction(work, _clock).RunAsync(Head, cheque, "Wrong person")).IsSuccess);
        Assert.Equal(Rupees(1_000), (await Day(Accountant, "2026-04-10")).Bank.PaidOut);
        Assert.Equal(Rupees(-700), (await Day(Accountant, "2026-04-11")).Bank.PaidOut);
    }

    private long Category() => _book.Categories().Value[0].Id;

    private Task<Result<SavedExpense>> Expense(CurrentUser user, long rupees, PaymentMode mode = PaymentMode.Cash, string? reference = null) =>
        new AddExpenseAction(_book, _clock).RunAsync(
            user, new NewExpense(_clock.Today, Category(), " Power  company ", Rupees(rupees), mode, reference));

    private Task<Result<long>> Move(CurrentUser user, MovementKind kind, long rupees) =>
        new AddCashMovementAction(_book).RunAsync(user, new NewCashMovement(kind, Rupees(rupees)));

    private async Task<DailyBookDay> Day(CurrentUser user, string day)
    {
        var read = await new ReadDailyBookAction(_book).RunAsync(user, Date(day));
        Assert.True(read.IsSuccess, read.Error?.Message);
        return read.Value;
    }

    private static Money Rupees(long rupees) => Money.FromRupees(rupees);
}
