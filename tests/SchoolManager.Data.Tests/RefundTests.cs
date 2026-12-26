using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Data.Backup;
using SchoolManager.Data.Repositories;
using SchoolManager.Domain.Amounts;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TASK-036: money given back with a voucher (UI-18, RULE-06, DEC-83).</summary>
public sealed class RefundTests : FeeTests
{
    private static readonly CurrentUser Accountant = new(71, "Ravi", Role.Accountant);
    private static readonly CurrentUser Head = new(72, "Head", Role.Principal);

    private readonly ReceiptRepository _receipts;

    public RefundTests()
    {
        _pc.Execute($"INSERT INTO app_user (id, username, display_name, role, password_hash, created_at, created_by) VALUES (71, 'ravi', 'Ravi', 'ACCOUNTANT', 'x', {By}), (72, 'head', 'Head', 'PRINCIPAL', 'x', {By});");
        _receipts = new ReceiptRepository(_pc.Database, _clock);

        // The test school has records of December 2026, and these tests start in April.
        Assert.True(new DailyData(_pc.Database, _pc.Reader(), _clock).ConfirmClock(Principal).Value);
    }

    // TEST-101
    [Theory]
    [InlineData(RefundEffect.FeeCancelled, 0)]
    [InlineData(RefundEffect.DueAgain, 500)]
    public async Task A_cancelled_fee_is_not_owed_and_a_due_one_is(RefundEffect effect, long balance)
    {
        var student = await Student(("Tuition", 2000));
        On("2026-04-10");
        var receipt = await Collect(student, 2000);
        var before = Rows("SELECT quote(id) || status || total_paise || balance_after_paise || print_snapshot_json || ifnull(status_at, '-') FROM receipt;");
        var lines = Rows("SELECT id || ' ' || charge_id || ' ' || amount_paise || ' ' || gst_part_paise FROM receipt_line ORDER BY id;");
        On("2026-04-12");

        var saved = await Refund(receipt.Id, [500], effect);

        Assert.True(saved.IsSuccess, saved.Error?.Message);
        Assert.Equal("2026-27/R-0001", saved.Value.Number);
        Assert.Equal(balance * 100, Owed(student, "2026-04-10"));
        Assert.Equal(before, Rows("SELECT quote(id) || status || total_paise || balance_after_paise || print_snapshot_json || ifnull(status_at, '-') FROM receipt;"));
        Assert.Equal(lines, Rows("SELECT id || ' ' || charge_id || ' ' || amount_paise || ' ' || gst_part_paise FROM receipt_line ORDER BY id;"));
        Assert.Equal(1, Number($"SELECT count(*) FROM refund WHERE voucher_no = '2026-27/R-0001' AND receipt_id = {receipt.Id} AND refund_date = '2026-04-12' AND total_paise = 50000 AND mode = 'CASH' AND reference IS NULL AND reason = 'Left the bus' AND approved_by = 72 AND created_by = 72;"));
        Assert.Equal(1, Number($"SELECT count(*) FROM audit_log WHERE entity = 'refund' AND entity_id = {saved.Value.Id} AND action = 'ADD' AND user_id = 72 AND reason = 'Left the bus' AND json_extract(new_json, '$.voucherNo') = '2026-27/R-0001' AND json_extract(new_json, '$.lines[0].amountPaise') = 50000 AND json_extract(new_json, '$.lines[0].effect') = '{(effect == RefundEffect.DueAgain ? "DUE_AGAIN" : "FEE_CANCELLED")}';"));

        // What is owed is what the next payment asks for.
        var plan = await new PreviewPaymentAction(_receipts).RunAsync(Accountant, new Payment(student, Money.Zero, _clock.Today));
        Assert.Equal(Rupees(balance), plan.Value.Due);

        // The drawer.
        Assert.False((await Read(receipt.Id)).HasLateFine);
        var read = (await new ReadReceiptAction(_receipts).RunAsync(Head, receipt.Id)).Value;
        Assert.Equal((Rupees(500), null), (read.Row.Refunded, read.RefundRefusal));
        Assert.Equal(saved.Value.Print.Write(), Assert.Single(read.Refunds!).Print.Write());
        Assert.Equal(("₹500 paid back", "Head", "Left the bus"), (read.History[^1].What, read.History[^1].By, read.History[^1].Reason));
        Assert.Equal(CancelReceiptAction.HasRefund, read.CancelRefusal);
    }

    // TEST-102
    [Fact]
    public async Task A_pending_cheque_and_more_than_was_paid_are_refused()
    {
        var student = await Student(("Tuition", 2000), ("Exam", 300));
        On("2026-04-10");
        var cheque = await Collect(student, 2300, PaymentMode.Cheque);
        Assert.Equal(RefundRules.IsPending, (await Refund(cheque.Id, [500])).Error!.Message);
        Assert.Equal(RefundRules.IsPending, (await Read(cheque.Id)).Refusal);
        Assert.True((await new ClearChequeAction(_receipts).RunAsync(Accountant, cheque.Id)).IsSuccess);

        Assert.Equal("Only ₹2,000 of Tuition, April can still be paid back.", (await Refund(cheque.Id, [2001])).Error!.Message);

        // Two parts of one line, up to exactly the line. The other line does not lend it anything.
        Assert.True((await Refund(cheque.Id, [1200, 0])).IsSuccess);
        Assert.Equal("Only ₹800 of Tuition, April can still be paid back.", (await Refund(cheque.Id, [801, 0])).Error!.Message);
        Assert.Equal("2026-27/R-0002", (await Refund(cheque.Id, [800, 0], RefundEffect.DueAgain)).Value.Number);
        Assert.Equal("Tuition, April is already paid back.", (await Refund(cheque.Id, [1, 0])).Error!.Message);
        Assert.Equal([Money.Zero, Rupees(300)], (await Read(cheque.Id)).Lines.Select(line => line.Left));
        Assert.True((await Refund(cheque.Id, [0, 300])).IsSuccess);
        Assert.Equal(RefundRules.NothingLeft, (await Read(cheque.Id)).Refusal);
        Assert.Equal(RefundRules.NothingLeft, (await Refund(cheque.Id, [1, 0])).Error!.Message);
        Assert.Equal(230000, Number($"SELECT sum(f.amount_paise) FROM refund_line f JOIN receipt_line l ON l.id = f.receipt_line_id WHERE l.receipt_id = {cheque.Id};"));
        Assert.Equal(80000, Owed(student, "2026-04-10"));
    }

    // TEST-251
    [Theory]
    [InlineData(1000, 400, RefundEffect.FeeCancelled)]
    [InlineData(1000, 400, RefundEffect.DueAgain)]
    [InlineData(333, 332, RefundEffect.FeeCancelled)]
    [InlineData(777, 1, RefundEffect.DueAgain)]
    [InlineData(1000, 1000, RefundEffect.DueAgain)]
    public async Task The_GST_still_adds_up_after_a_part_refund(long first, long back, RefundEffect effect)
    {
        await Save(Plan(1, "Tuition", 1000));
        await Rate(1800, 0);
        var student = await Admit("2026-04-01");
        On("2026-04-10");
        var fee = Rows($"SELECT net_paise || ' ' || gst_paise FROM charge WHERE student_id = {student} AND due_date = '2026-04-10';");
        Assert.Equal(["118000 18000"], fee);
        var receipt = await Collect(student, first);
        Assert.True((await Refund(receipt.Id, [back], effect)).IsSuccess);
        var rest = Owed(student, "2026-04-10") / 100;
        Assert.Equal(1180 - first + (effect == RefundEffect.DueAgain ? back : 0), rest);
        await Collect(student, rest);

        var counted = Rows(
            $"""
            SELECT l.gst_part_paise || ' ' || l.amount_paise || ' ' || ifnull((SELECT sum(amount_paise) FROM refund_line f WHERE f.receipt_line_id = l.id), 0)
            FROM receipt_line l JOIN charge c ON c.id = l.charge_id WHERE c.student_id = {student};
            """)
            .Select(row => row.Split(' ').Select(long.Parse).ToArray())
            .Aggregate(Money.Zero, (sum, row) => sum + Rounding.Share(new Money(row[0]), new Money(row[1] - row[2]), new Money(row[1])));

        // A cancelled part takes its share of the GST with it.
        var expected = effect == RefundEffect.DueAgain ? 180 : 180 * (1180 - back) / 1180.0;
        Assert.InRange(counted.Paise / 100.0, expected - 1, expected + 1);

        if (effect == RefundEffect.DueAgain)
        {
            Assert.Equal(Rupees(180), counted);
        }
    }

    [Fact]
    public async Task What_cannot_be_refunded_is_refused_in_plain_words()
    {
        var student = await Student(("Tuition", 2000));
        On("2026-04-10");
        var cancelled = await Collect(student, 500);
        Assert.True((await new CancelReceiptAction(_receipts).RunAsync(Head, cancelled.Id, "Mistake")).IsSuccess);
        var bounced = await Collect(student, 500, PaymentMode.Cheque);
        Assert.True((await new BounceChequeAction(_receipts).RunAsync(Head, bounced.Id, "No money")).IsSuccess);
        var receipt = await Collect(student, 500);
        var line = (await Read(receipt.Id)).Lines.Single().ReceiptLineId;

        Assert.Equal(RefundRules.IsCancelled, (await Refund(cancelled.Id, [100])).Error!.Message);
        Assert.Equal(RefundRules.HasBounced, (await Refund(bounced.Id, [100])).Error!.Message);
        Assert.Equal(RefundAction.NotFound, (await new ReadRefundAction(_receipts).RunAsync(Head, 999999)).Error!.Message);

        async Task<string?> Try(RefundMoney refund) => (await new RefundAction(_receipts).RunAsync(Head, refund)).Error?.Message;
        var good = new RefundMoney(Guid.NewGuid(), receipt.Id, [new(line, Rupees(100))], PaymentMode.Cash, "Asked");
        Assert.Equal(RefundAction.NotFound, await Try(good with { ReceiptId = 999999 }));
        Assert.Equal(RefundAction.NoAmount, await Try(good with { Lines = [] }));
        Assert.Equal(RefundAction.WrongAmount, await Try(good with { Lines = [new(line, new Money(10050))] }));
        Assert.Equal(RefundAction.WrongAmount, await Try(good with { Lines = [new(line, Money.Zero)] }));
        Assert.Equal(RefundAction.WrongAmount, await Try(good with { Lines = [new(line, Rupees(-100))] }));
        Assert.Equal(RefundAction.OtherLines, await Try(good with { Lines = [new(line, Rupees(300)), new(line, Rupees(300))] }));
        Assert.Equal(RefundAction.OtherLines, await Try(good with { Lines = [new(line, Rupees(100)), new(line - 1, Rupees(100))] }));
        Assert.Equal(RefundAction.WrongMode, await Try(good with { PaidBy = PaymentMode.Card }));
        Assert.Equal(RefundAction.WrongMode, await Try(good with { PaidBy = PaymentMode.Cheque }));
        Assert.Equal(RefundAction.NoReason, await Try(good with { Reason = " \u200b " }));

        On("2026-04-09");
        Assert.Equal(StartupCheck.ClockWrong, await Try(good));
        Assert.Equal(0, Number($"SELECT (SELECT count(*) FROM refund WHERE receipt_id IN ({cancelled.Id}, {bounced.Id}, {receipt.Id})) + (SELECT count(*) FROM audit_log WHERE entity = 'refund') + (SELECT sum(credited_paise) FROM charge WHERE student_id = {student});"));
    }

    // The same press twice, also after something else changed.
    [Fact]
    public async Task The_same_request_gives_one_voucher()
    {
        var student = await Student(("Tuition", 2000));
        On("2026-04-10");
        var receipt = await Collect(student, 500);
        var line = (await Read(receipt.Id)).Lines.Single().ReceiptLineId;
        var refund = new RefundMoney(Guid.NewGuid(), receipt.Id, [new(line, Rupees(400))], PaymentMode.Upi, "Asked", " UPI  77 ");
        var action = new RefundAction(_receipts);

        var first = (await action.RunAsync(Head, refund)).Value;
        var again = (await action.RunAsync(Head, refund)).Value;

        Assert.Equal((first.Id, first.Number, false, true), (again.Id, again.Number, first.Repeated, again.Repeated));
        Assert.Equal(first.Print.Write(), again.Print.Write());
        Assert.Equal("UPI 77", again.Print.Reference);
        Assert.Equal(40000, Number($"SELECT sum(credited_paise) FROM charge WHERE student_id = {student};"));
        Assert.Equal(1, Number("SELECT count(*) FROM audit_log WHERE entity = 'refund';"));
        Assert.Equal(RefundAction.UsedRequest, (await action.RunAsync(Head, refund with { Lines = [new(line, Rupees(100))] })).Error!.Message);
        Assert.Equal(RefundAction.UsedRequest, (await action.RunAsync(Head, refund with { Lines = [new(line, Rupees(400), RefundEffect.DueAgain)] })).Error!.Message);
        Assert.Equal(RefundAction.UsedRequest, (await action.RunAsync(Head, refund with { PaidBy = PaymentMode.Bank })).Error!.Message);
        Assert.Equal(RefundAction.UsedRequest, (await action.RunAsync(Head, refund with { Reason = "Moved" })).Error!.Message);
        Assert.Equal(RefundAction.UsedRequest, (await action.RunAsync(Head, refund with { Reference = "UPI 78" })).Error!.Message);
        Assert.Equal(1, Number($"SELECT count(*) FROM refund WHERE receipt_id = {receipt.Id};"));
    }

    // DEC-83 and RULE-30: only cash, only today, and not after the count is reopened.
    [Fact]
    public async Task No_cash_leaves_the_drawer_after_the_count()
    {
        var student = await Student(("Tuition", 2000));
        On("2026-04-10");
        var receipt = await Collect(student, 1000);
        Close("2026-04-10");
        Assert.Equal(RefundAction.CountClosed, (await Refund(receipt.Id, [100])).Error!.Message);
        Assert.True((await Refund(receipt.Id, [100], mode: PaymentMode.Upi)).IsSuccess);
        Assert.True((await Refund(receipt.Id, [100], mode: PaymentMode.Bank)).IsSuccess);

        // Yesterday's count does not matter.
        On("2026-04-11");
        Assert.True((await Refund(receipt.Id, [100])).IsSuccess);
        Close("2026-04-11");
        Assert.Equal(RefundAction.CountClosed, (await Refund(receipt.Id, [100])).Error!.Message);
        _pc.Execute("UPDATE cash_day SET reopened_at = '2026-04-11T12:00:00Z';");
        Assert.True((await Refund(receipt.Id, [100])).IsSuccess);
    }

    // The voucher belongs to the year of the refund, and its numbers start again there.
    [Fact]
    public async Task A_receipt_of_last_year_is_refunded_with_this_years_number()
    {
        var student = await Student(("Tuition", 1000));
        _pc.Execute("UPDATE app_setting SET value = 'ON' WHERE key = 'print.receipt_hindi';");
        _pc.Execute("UPDATE fee_head SET name_hindi = 'शिक्षण शुल्क' WHERE name = 'Tuition';");
        On("2027-03-30");
        var receipt = await Collect(student, 1000);
        Assert.Equal("2026-27/R-0001", (await Refund(receipt.Id, [100])).Value.Number);
        On("2027-04-02");

        var print = (await Refund(receipt.Id, [200], RefundEffect.DueAgain, PaymentMode.Bank)).Value.Print;

        Assert.Equal(("2027-28/R-0001", Date("2027-04-02"), "2027-28"), (print.Number, print.Date, print.FinancialYear));
        Assert.Equal((receipt.Number, Date("2027-03-30")), (print.ReceiptNumber, print.ReceiptDate));
        Assert.Equal(("Asha Rao", "Head", "Left the bus", 20000L), (print.Student.Name, print.ApprovedBy, print.Reason, print.TotalPaise));
        Assert.True(print.Hindi);
        Assert.Equal([new RefundSnapshotLine("Tuition", "शिक्षण शुल्क", "April", 20000, RefundEffect.DueAgain)], print.Lines);
    }

    // A fine that was paid in full, and then given back.
    [Theory]
    [InlineData(RefundEffect.FeeCancelled, 0)]
    [InlineData(RefundEffect.DueAgain, 50)]
    public async Task A_late_fine_can_be_given_back_too(RefundEffect effect, long owed)
    {
        var student = await Student(("Tuition", 1000));
        _pc.Execute("UPDATE app_setting SET value = 'FIXED' WHERE key = 'fees.fine_type';");
        _pc.Execute("UPDATE app_setting SET value = '5000' WHERE key = 'fees.fine_amount_paise';");
        On("2026-04-20");
        var receipt = await Collect(student, 1050);
        Assert.Equal(["Tuition", "Late fine"], (await Read(receipt.Id)).Lines.Select(line => line.Fee));
        Assert.True((await Read(receipt.Id)).HasLateFine);

        Assert.True((await Refund(receipt.Id, [0, 50], effect)).IsSuccess);

        var plan = await new PreviewPaymentAction(_receipts).RunAsync(Accountant, new Payment(student, Money.Zero, _clock.Today));
        Assert.Equal(Rupees(owed), plan.Value.Due);
    }

    [Fact]
    public async Task A_voucher_prints_again_from_what_was_saved()
    {
        var student = await Student(("Tuition", 1000));
        On("2026-04-10");
        var receipt = await Collect(student, 1000);
        var saved = (await Refund(receipt.Id, [100])).Value;
        var paper = new Paper();
        var action = new PrintRefundAction(_receipts, new Here("Office"), paper);

        Assert.True((await action.RunAsync(Accountant, saved.Print, duplicate: true)).Value.Printed);

        Assert.Equal((saved.Print, true, ReceiptLayout.Thermal, "Office"), (paper.Got!.Saved, paper.Got.Duplicate, paper.Layout, paper.Printer));
        Assert.Equal(new TestPrint(false, PrintReceiptAction.NoPrinter), (await new PrintRefundAction(_receipts, new Here(null), paper).RunAsync(Head, saved.Print, false)).Value);
        Assert.Equal(AppErrorKind.Permission, (await action.RunAsync(new CurrentUser(1, "Desk", Role.Receptionist), saved.Print, false)).Error!.Kind);
    }

    private sealed record Here(string? Printer) : IPcSettings
    {
        public PcSettings Read() => new(Printer, ReceiptLayout.Thermal);

        public Result Save(PcSettings settings) => throw new NotSupportedException();
    }

    private sealed class Paper : IReceiptPaper
    {
        public RefundPrint? Got { get; private set; }

        public ReceiptLayout? Layout { get; private set; }

        public string? Printer { get; private set; }

        public TestPrint Print(ReceiptPrint receipt, ReceiptLayout layout, string printer) => throw new NotSupportedException();

        public TestPrint PrintRefund(RefundPrint refund, ReceiptLayout layout, string printer)
        {
            (Got, Layout, Printer) = (refund, layout, printer);
            return new(true, "Sent to the printer.");
        }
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

    /// <param name="rupees">For each line of the receipt, in its order. Zero leaves the line out.</param>
    private async Task<Result<SavedRefund>> Refund(
        long receipt, long[] rupees, RefundEffect effect = RefundEffect.FeeCancelled, PaymentMode mode = PaymentMode.Cash)
    {
        var lines = (await Read(receipt)).Lines.Zip(rupees, (line, amount) => new RefundLine(line.ReceiptLineId, Rupees(amount), effect));
        return await new RefundAction(_receipts).RunAsync(
            Head, new RefundMoney(Guid.NewGuid(), receipt, [.. lines.Where(line => line.Amount > Money.Zero)], mode, " Left the  bus "));
    }

    private async Task<RefundDetails> Read(long receipt)
    {
        var read = await new ReadRefundAction(_receipts).RunAsync(Head, receipt);
        Assert.True(read.IsSuccess, read.Error?.Message);
        return read.Value;
    }

    private void Close(string day) => _pc.Execute(
        $"INSERT INTO cash_day (business_date, opening_paise, expected_paise, counted_paise, closed_at, closed_by) VALUES ('{day}', 0, 0, 0, '{day}T05:00:00Z', 1);");

    private long Owed(long student, string dueOn) => Number(
        $"SELECT sum(b.net_paise - b.paid_paise) FROM v_charge_balance b WHERE b.student_id = {student} AND b.due_date = '{dueOn}';");

    private static Money Rupees(long rupees) => Money.FromRupees(rupees);
}
