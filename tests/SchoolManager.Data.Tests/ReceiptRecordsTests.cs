using Microsoft.Data.Sqlite;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Data.Backup;
using SchoolManager.Data.Repositories;
using SchoolManager.Domain.Amounts;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TASK-034: finding and cancelling receipts (UI-16, RULE-28).</summary>
public sealed class ReceiptRecordsTests : FeeTests
{
    private static readonly CurrentUser Accountant = new(71, "Ravi", Role.Accountant);
    private static readonly CurrentUser Head = new(72, "Head", Role.Principal);

    private readonly ReceiptRepository _receipts;

    public ReceiptRecordsTests()
    {
        _pc.Execute($"INSERT INTO app_user (id, username, display_name, role, password_hash, created_at, created_by) VALUES (71, 'ravi', 'Ravi', 'ACCOUNTANT', 'x', {By}), (72, 'head', 'Head', 'PRINCIPAL', 'x', {By});");
        _receipts = new ReceiptRepository(_pc.Database, _clock);

        // The test school has records of December 2026, and these tests start in April.
        Assert.True(new DailyData(_pc.Database, _pc.Reader(), _clock).ConfirmClock(Principal).Value);
    }

    // TEST-096
    [Fact]
    public async Task The_accountant_cancels_today_and_only_the_principal_tomorrow()
    {
        var student = await Student(("Tuition", 1000));
        On("2026-04-10");
        var today = await Collect(student, 300);
        var tomorrow = await Collect(student, 200);

        var cancelled = await Cancel(Accountant, today.Id, "  Wrong   student ");

        Assert.Equal((today.Number, ReceiptStatus.Cancelled), (cancelled.Value.Number, cancelled.Value.Status));
        Assert.Equal(1, Number($"SELECT count(*) FROM receipt WHERE id = {today.Id} AND status = 'CANCELLED' AND status_reason = 'Wrong student' AND status_by = 71 AND status_at = '2026-04-10T06:00:00Z';"));
        Assert.Equal(1, Number($"SELECT count(*) FROM audit_log WHERE entity = 'receipt' AND entity_id = {today.Id} AND action = 'CANCEL' AND user_id = 71 AND reason = 'Wrong student' AND json_extract(old_json, '$.status') = 'VALID' AND json_extract(new_json, '$.receiptNo') = '{today.Number}';"));

        On("2026-04-11");
        Assert.Equal(CancelReceiptAction.OnlyToday, (await Cancel(Accountant, tomorrow.Id)).Error!.Message);
        Assert.Equal("VALID", Status(tomorrow.Id));
        Assert.Equal(CancelReceiptAction.OnlyToday, (await Read(Accountant, tomorrow.Id)).CancelRefusal);
        Assert.Null((await Read(Head, tomorrow.Id)).CancelRefusal);
        Assert.True((await Cancel(Head, tomorrow.Id)).IsSuccess);
    }

    // TEST-096, Issue 260: the plug is pulled while a receipt is being cancelled. It stays valid, nothing is written to the history, what the
    // student owes and the cash of the day book are as they were. Then the same cancel is made, whole.
    [Theory]
    [InlineData("UPDATE ON receipt")]
    [InlineData("INSERT ON audit_log WHEN NEW.action = 'CANCEL'")]
    public async Task A_stopped_cancel_changes_nothing_the_clerk_can_see_and_the_same_cancel_then_goes_through(string step)
    {
        var student = await Student(("Tuition", 1000));
        On("2026-04-10");
        var kept = await Collect(student, 300);
        var receipt = await Collect(student, 200);
        var book = new DailyBookRepository(_pc.Database, _clock);
        Money Cash() => book.Read(_clock.Today, Accountant).Value.Expected;
        async Task<Money> Due() => (await new PreviewPaymentAction(_receipts).RunAsync(Accountant, new Payment(student, Rupees(100), _clock.Today))).Value.Due;
        var charges = $"SELECT group_concat(id || ':' || net_paise || ':' || row_version || ':' || ifnull(cancelled_at, '')) FROM charge WHERE student_id = {student};";
        var history = "SELECT count(*) FROM audit_log;";
        var (statuses, owed, cash, charged, written) = (
            Rows("SELECT group_concat(id || status) FROM receipt;"), await Due(), Cash(), Rows(charges), Number(history));

        _pc.Execute($"CREATE TRIGGER power_cut AFTER {step} BEGIN SELECT RAISE(ABORT, 'power cut'); END;");
        await Assert.ThrowsAsync<SqliteException>(() => Cancel(Accountant, receipt.Id));

        Assert.Equal(statuses, Rows("SELECT group_concat(id || status) FROM receipt;"));
        Assert.Equal("VALID", Status(receipt.Id));
        Assert.Equal(written, Number(history));
        Assert.Equal(charged, Rows(charges));
        Assert.Equal(owed, await Due());
        Assert.Equal(cash, Cash());

        _pc.Execute("DROP TRIGGER power_cut;");
        Assert.True((await Cancel(Accountant, receipt.Id)).IsSuccess);
        Assert.Equal("CANCELLED", Status(receipt.Id));
        Assert.Equal("VALID", Status(kept.Id));
        Assert.Equal(1, Number($"SELECT count(*) FROM audit_log WHERE entity = 'receipt' AND entity_id = {receipt.Id} AND action = 'CANCEL';"));
        Assert.Equal(owed + Rupees(200), await Due());
        Assert.Equal(cash - Rupees(200), Cash());
    }

    // TEST-097
    [Fact]
    public async Task Exactly_the_fees_of_the_receipt_are_unpaid_again()
    {
        var student = await Student(("Tuition", 1000), ("Exam", 500), ("Computer", 300));
        On("2026-05-12");
        var first = await Collect(student, 1800);
        await Collect(student, 1500);
        var paid = Rows($"SELECT charge_id FROM receipt_line WHERE receipt_id = {first.Id} ORDER BY charge_id;");
        Assert.Equal(3, paid.Count);
        const string Open = "SELECT b.charge_id FROM v_charge_balance b JOIN charge c ON c.id = b.charge_id WHERE b.paid_paise = 0 AND c.due_date <= '2026-05-31' ORDER BY b.charge_id;";
        var before = Rows(Open);
        Assert.Empty(before.Intersect(paid));

        Assert.True((await Cancel(Accountant, first.Id)).IsSuccess);

        Assert.Equal(paid, Rows(Open).Except(before));
        Assert.Equal(180000, Number($"SELECT sum(net_paise - paid_paise) FROM v_charge_balance WHERE charge_id IN ({string.Join(',', paid)});"));

        // The same fees can be paid again, on a new number, and the old receipt keeps its lines.
        var again = await Collect(student, 1800);
        Assert.NotEqual(first.Number, again.Number);
        Assert.Equal(paid, Rows($"SELECT charge_id FROM receipt_line WHERE receipt_id = {again.Id} ORDER BY charge_id;"));
        Assert.Equal(3, Number($"SELECT count(*) FROM receipt_line WHERE receipt_id = {first.Id};"));
    }

    // TEST-098
    [Fact]
    public async Task A_refunded_receipt_is_not_cancelled()
    {
        var student = await Student(("Tuition", 1000));
        On("2026-04-10");
        var saved = await Collect(student, 1000);
        Refund(saved.Id, 400);

        Assert.Equal(CancelReceiptAction.HasRefund, (await Cancel(Head, saved.Id)).Error!.Message);
        Assert.Equal("VALID", Status(saved.Id));

        var read = await Read(Head, saved.Id);
        Assert.Equal(CancelReceiptAction.HasRefund, read.CancelRefusal);
        Assert.Equal(Rupees(400), read.Row.Refunded);
        Assert.Equal(["Saved", "₹400 paid back"], read.History.Select(step => step.What));
        Assert.Equal("Left the bus", read.History[1].Reason);
    }

    [Fact]
    public async Task A_closed_cash_count_leaves_it_to_the_principal()
    {
        var student = await Student(("Tuition", 1000));
        On("2026-04-10");
        var one = await Collect(student, 300);
        var two = await Collect(student, 200);
        _pc.Execute("INSERT INTO cash_day (business_date, opening_paise, expected_paise, counted_paise, closed_at, closed_by) VALUES ('2026-04-10', 0, 50000, 50000, '2026-04-10T05:00:00Z', 1);");

        // The cash would leave the box today, which is counted, so nobody may until it is reopened (BUG-170).
        Assert.Equal(CancelReceiptAction.TodayCounted, (await Cancel(Accountant, one.Id)).Error!.Message);
        Assert.Equal(CancelReceiptAction.TodayCounted, (await Cancel(Head, one.Id)).Error!.Message);

        // Opened again, the accountant may.
        _pc.Execute("UPDATE cash_day SET reopened_at = '2026-04-10T05:30:00Z';");
        Assert.True((await Cancel(Accountant, two.Id)).IsSuccess);

        // Counted on a later day than the receipt's, only the principal may (RULE-28).
        _pc.Execute("UPDATE cash_day SET reopened_at = NULL;");
        On("2026-04-11");
        Assert.True((await Cancel(Head, one.Id)).IsSuccess);
    }

    // BUG-187: only the count of the printed date is closed, not that of the day it was made.
    [Fact]
    public async Task The_closed_count_of_an_earlier_receipt_date_counts()
    {
        var student = await Student(("Tuition", 1000));
        On("2026-04-20");
        var fee = await Fee(new Payment(student, Rupees(300), Date("2026-04-15")));
        var saved = (await new CollectFeeAction(_receipts).RunAsync(
            Accountant, fee with { DateApproval = new Approval(Head, "Paid on the 15th") })).Value;
        _pc.Execute("INSERT INTO cash_day (business_date, opening_paise, expected_paise, counted_paise, closed_at, closed_by) VALUES ('2026-04-15', 0, 0, 0, '2026-04-15T12:00:00Z', 1);");

        Assert.Equal(CancelReceiptAction.CountClosed, (await Read(Accountant, saved.Id)).CancelRefusal);
        Assert.Equal(CancelReceiptAction.CountClosed, (await Cancel(Accountant, saved.Id)).Error!.Message);
        Assert.True((await Cancel(Head, saved.Id)).IsSuccess);
    }

    // BUG-185: the class on the paper, in the school's order.
    [Fact]
    public async Task The_list_knows_the_order_of_the_classes()
    {
        var first = await Student(("Tuition", 1000));
        On("2026-04-10");
        await Collect(first, 100);
        await Collect(first, 100);
        await Collect(first, 100);
        _pc.Execute("DROP TRIGGER tr_receipt_fixed;");
        string[] classes = ["Class 10 A", "Class 2 A", "Nursery A"];

        for (var i = 0; i < classes.Length; i++)
        {
            _pc.Execute($"UPDATE receipt SET print_snapshot_json = json_set(print_snapshot_json, '$.Student.Class', '{classes[i]}') WHERE id = (SELECT id FROM receipt WHERE student_id = {first} ORDER BY id LIMIT 1 OFFSET {i});");
        }

        var rows = (await List(new ReceiptFilter(_clock.Today, _clock.Today))).Rows;
        Assert.Equal(["Nursery A", "Class 2 A", "Class 10 A"], rows.OrderBy(row => row.ClassOrder).Select(row => row.Class));
        Assert.Equal(3, rows.Select(row => row.ClassOrder).Distinct().Count());
    }

    // What counts is the day it was made, not the earlier date on the paper.
    [Fact]
    public async Task A_receipt_with_an_earlier_date_is_cancelled_on_the_day_it_was_made()
    {
        var student = await Student(("Tuition", 1000));
        On("2026-04-20");
        var fee = await Fee(new Payment(student, Rupees(300), Date("2026-04-15")));
        var saved = (await new CollectFeeAction(_receipts).RunAsync(
            Accountant, fee with { DateApproval = new Approval(Head, "Paid on the 15th") })).Value;

        Assert.Null((await Read(Accountant, saved.Id)).CancelRefusal);
        Assert.True((await Cancel(Accountant, saved.Id)).IsSuccess);
    }

    [Fact]
    public async Task What_cannot_be_cancelled_is_refused_in_plain_words()
    {
        var student = await Student(("Tuition", 1000));
        On("2026-04-10");
        var saved = await Collect(student, 300);

        Assert.Equal(CancelReceiptAction.NoReason, (await Cancel(Head, saved.Id, " \u200b ")).Error!.Message);
        Assert.Equal(CancelReceiptAction.NotFound, (await Cancel(Head, 999999)).Error!.Message);
        Assert.Equal(AppErrorKind.Permission, (await Cancel(new CurrentUser(1, "Office", Role.Receptionist), saved.Id)).Error!.Kind);

        // A wrong clock could make an old receipt look like one of today.
        On("2026-04-09");
        Assert.Equal(StartupCheck.ClockWrong, (await Cancel(Accountant, saved.Id)).Error!.Message);

        On("2026-04-10");
        Assert.True((await Cancel(Accountant, saved.Id)).IsSuccess);
        Assert.Equal(CancelReceiptAction.AlreadyCancelled, (await Cancel(Head, saved.Id)).Error!.Message);
    }

    [Fact]
    public async Task A_bounced_cheque_is_not_cancelled_and_a_waiting_one_is()
    {
        var student = await Student(("Tuition", 1000));
        On("2026-04-10");
        var bounced = await Collect(student, 300, PaymentMode.Cheque);
        var waiting = await Collect(student, 200, PaymentMode.Cheque);
        _pc.Execute($"UPDATE receipt SET status = 'BOUNCED', cheque_status = 'BOUNCED', status_reason = 'No money', status_at = '2026-04-10T06:00:00Z', status_by = 1 WHERE id = {bounced.Id};");
        _pc.Execute($"INSERT INTO cheque_event (receipt_id, from_status, to_status, event_date, reason, created_at, created_by) VALUES ({bounced.Id}, 'PENDING', 'BOUNCED', '2026-04-10', 'No money', '2026-04-10T06:00:00Z', 1);");

        Assert.Equal(CancelReceiptAction.HasBounced, (await Cancel(Head, bounced.Id)).Error!.Message);
        Assert.Equal(["Saved", "Cheque bounced"], (await Read(Head, bounced.Id)).History.Select(step => step.What));
        Assert.Equal(ReceiptStatus.Pending, (await Read(Head, waiting.Id)).Row.Status);
        Assert.True((await Cancel(Accountant, waiting.Id)).IsSuccess);
        Assert.Equal(["Saved", "Cancelled"], (await Read(Head, waiting.Id)).History.Select(step => step.What));
    }

    [Fact]
    public async Task The_list_follows_every_filter_and_keeps_cancelled_receipts()
    {
        var student = await Student(("Tuition", 1000));
        On("2026-04-10");
        var cash = await Collect(student, 100);
        var cheque = await Collect(student, 200, PaymentMode.Cheque);
        On("2026-04-11");
        var upi = await Collect(student, 300, PaymentMode.Upi);
        Assert.True((await Cancel(Accountant, upi.Id)).IsSuccess);
        _pc.Execute($"UPDATE student SET full_name = 'Asha Verma' WHERE id = {student};");
        DateOnly tenth = Date("2026-04-10"), eleventh = Date("2026-04-11");

        Assert.Equal([upi.Number, cheque.Number, cash.Number], await Found(new(tenth, eleventh)));
        Assert.Equal([upi.Number], await Found(new(eleventh, eleventh)));
        Assert.Equal([cheque.Number, cash.Number], await Found(new(null, tenth, Text: "asha")));
        Assert.Equal([cheque.Number], await Found(new(tenth, eleventh, PaymentMode.Cheque)));
        Assert.Equal([cheque.Number], await Found(new(tenth, eleventh, Status: ReceiptStatus.Pending)));
        Assert.Equal([cash.Number], await Found(new(tenth, eleventh, Status: ReceiptStatus.Valid)));
        Assert.Equal([upi.Number], await Found(new(tenth, eleventh, Status: ReceiptStatus.Cancelled)));
        Assert.Empty(await Found(new(tenth, eleventh, Status: ReceiptStatus.Bounced)));
        Assert.Equal([cash.Number], await Found(new(tenth, eleventh, Text: cash.Number)));

        // By the name now and by the name on the paper, in any order, and never as a pattern.
        Assert.Equal(3, (await Found(new(tenth, eleventh, Text: " VERMA asha "))).Count);
        Assert.Equal(3, (await Found(new(tenth, eleventh, Text: "rao"))).Count);
        Assert.Empty(await Found(new(tenth, eleventh, Text: "%")));

        var row = (await List(new(eleventh, eleventh))).Rows.Single();
        Assert.Equal(("Asha Verma", Rupees(300), PaymentMode.Upi, "Ravi"), (row.Student, row.Total, row.PaidBy, row.CollectedBy));
        Assert.EndsWith(" Q", row.Class, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_empty_school_is_told_apart_from_filters_that_match_nothing()
    {
        // The test school has receipts of its own.
        Assert.True((await List(new(Date("2001-01-01"), Date("2001-01-01")))).Any);
        Assert.Equal(
            ReadReceiptsAction.WrongDates,
            (await new ReadReceiptsAction(_receipts).RunAsync(Head, new(Date("2026-04-02"), Date("2026-04-01")))).Error!.Message);
        Assert.Equal(
            AppErrorKind.Permission,
            (await new ReadReceiptsAction(_receipts).RunAsync(new CurrentUser(1, "Office", Role.Admin), new(null, null))).Error!.Kind);
    }

    [Fact]
    public async Task The_drawer_shows_the_receipt_as_it_was_printed()
    {
        var student = await Student(("Tuition", 1000), ("Exam", 500));
        On("2026-04-10");
        var saved = await Collect(student, 1200, PaymentMode.Upi);
        _pc.Execute($"UPDATE student SET full_name = 'Asha Verma' WHERE id = {student};");
        Assert.True((await Cancel(Accountant, saved.Id, "Paid twice")).IsSuccess);

        var read = await Read(Accountant, saved.Id);

        Assert.Equal("Asha Rao", read.Saved.Student.Name);
        Assert.Equal(saved.Print.Lines, read.Saved.Lines);
        Assert.Equal(CancelReceiptAction.AlreadyCancelled, read.CancelRefusal);
        Assert.Equal(
            [("Saved", "Ravi", null), ("Cancelled", "Ravi", "Paid twice")],
            read.History.Select(step => (step.What, step.By, step.Reason)));
        Assert.Equal(_clock.UtcNow, read.History[1].At);
    }

    private async Task<long> Student(params (string Type, long Rupees)[] fees)
    {
        await Save([.. fees.Select(fee => Plan(1, fee.Type, fee.Rupees))]);
        return await Admit("2026-04-01");
    }

    private async Task<CollectFee> Fee(Payment payment, PaymentMode mode = PaymentMode.Cash)
    {
        var preview = await new PreviewPaymentAction(_receipts).RunAsync(Accountant, payment);
        Assert.True(preview.IsSuccess, preview.Error?.Message);
        return new CollectFee(Guid.NewGuid(), payment, preview.Value.Lines, mode);
    }

    private async Task<SavedReceipt> Collect(long student, long rupees, PaymentMode mode = PaymentMode.Cash)
    {
        var fee = await Fee(new Payment(student, Rupees(rupees), _clock.Today), mode);
        var saved = await new CollectFeeAction(_receipts).RunAsync(Accountant, fee);
        Assert.True(saved.IsSuccess, saved.Error?.Message);
        return saved.Value;
    }

    private void Refund(long receipt, long rupees)
    {
        _pc.Execute($$"""INSERT INTO refund (id, voucher_no, financial_year_id, receipt_id, refund_date, total_paise, mode, reason, approved_by, print_snapshot_json, request_id, created_at, created_by) SELECT 900, 'R-1', financial_year_id, id, receipt_date, {{rupees * 100}}, 'CASH', 'Left the bus', 72, '{}', 'refund-900', '2026-04-10T06:00:00Z', 72 FROM receipt WHERE id = {{receipt}};""");
        _pc.Execute($"INSERT INTO refund_line (refund_id, receipt_line_id, amount_paise, effect) SELECT 900, id, {rupees * 100}, 'DUE_AGAIN' FROM receipt_line WHERE receipt_id = {receipt} LIMIT 1;");
    }

    private Task<Result<ReceiptRow>> Cancel(CurrentUser user, long id, string reason = "Mistake") =>
        new CancelReceiptAction(_receipts).RunAsync(user, id, reason);

    private async Task<ReceiptDetails> Read(CurrentUser user, long id)
    {
        var read = await new ReadReceiptAction(_receipts).RunAsync(user, id);
        Assert.True(read.IsSuccess, read.Error?.Message);
        return read.Value;
    }

    private async Task<ReceiptList> List(ReceiptFilter filter)
    {
        var list = await new ReadReceiptsAction(_receipts).RunAsync(Accountant, filter);
        Assert.True(list.IsSuccess, list.Error?.Message);
        return list.Value;
    }

    private async Task<List<string>> Found(ReceiptFilter filter) => [.. (await List(filter)).Rows.Select(row => row.Number)];

    private static Money Rupees(long rupees) => Money.FromRupees(rupees);

    private string Status(long id) => Rows($"SELECT status FROM receipt WHERE id = {id};").Single();
}
