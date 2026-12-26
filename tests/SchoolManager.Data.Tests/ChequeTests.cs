using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Data.Backup;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Repositories;
using SchoolManager.Domain.Amounts;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TASK-035: cheques until they clear or bounce (UI-17, RULE-04), and DEC-81.</summary>
public sealed class ChequeTests : FeeTests
{
    private const string Unpaid =
        "SELECT c.id || ' ' || c.due_date || ' ' || (b.net_paise - b.paid_paise) FROM v_charge_balance b JOIN charge c ON c.id = b.charge_id WHERE b.net_paise > b.paid_paise ORDER BY c.id;";

    private static readonly CurrentUser Accountant = new(71, "Ravi", Role.Accountant);
    private static readonly CurrentUser Head = new(72, "Head", Role.Principal);

    private readonly ReceiptRepository _receipts;

    public ChequeTests()
    {
        _pc.Execute($"INSERT INTO app_user (id, username, display_name, role, password_hash, created_at, created_by) VALUES (71, 'ravi', 'Ravi', 'ACCOUNTANT', 'x', {By}), (72, 'head', 'Head', 'PRINCIPAL', 'x', {By});");
        _receipts = new ReceiptRepository(_pc.Database, _clock);

        // The test school has records of December 2026, and these tests start in April.
        Assert.True(new DailyData(_pc.Database, _pc.Reader(), _clock).ConfirmClock(Principal).Value);
    }

    // TEST-099
    [Fact]
    public async Task The_fees_of_a_bounced_cheque_are_unpaid_with_their_old_due_dates()
    {
        var student = await Student(("Tuition", 1000), ("Exam", 500));
        On("2026-05-10");
        var before = Rows(Unpaid);
        var cheque = await Collect(student, 3000);
        var lines = Rows($"SELECT id || charge_id || amount_paise FROM receipt_line WHERE receipt_id = {cheque.Id};");
        Assert.NotEqual(before, Rows(Unpaid));

        On("2026-05-15");
        var shown = await Read(Accountant, cheque.Id);
        Assert.Equal(5, shown.Row.DaysWaiting);
        Assert.Equal(["2026-04-10", "2026-04-10", "2026-05-10", "2026-05-10"], shown.Fees.Select(fee => $"{fee.DueOn:yyyy-MM-dd}"));
        Assert.Equal(300000, shown.Fees.Sum(fee => fee.Amount.Paise));
        Assert.DoesNotContain(shown.Fees, fee => fee.EndsWithLeaving || fee.IsFine);

        var bounced = await Bounce(Accountant, cheque.Id);

        Assert.True(bounced.IsSuccess, bounced.Error?.Message);
        Assert.Equal((ChequeStatus.Bounced, null), (bounced.Value.Status, bounced.Value.DaysWaiting));
        Assert.Equal(before, Rows(Unpaid));
        Assert.Equal(lines, Rows($"SELECT id || charge_id || amount_paise FROM receipt_line WHERE receipt_id = {cheque.Id};"));
        Assert.Equal(1, Number($"SELECT count(*) FROM receipt WHERE id = {cheque.Id} AND status = 'BOUNCED' AND cheque_status = 'BOUNCED' AND status_by = 71 AND status_at = '2026-05-15T06:00:00Z' AND status_reason = 'Cheque bounced';"));
        Assert.Equal(1, Number($"SELECT count(*) FROM cheque_event WHERE receipt_id = {cheque.Id} AND from_status = 'PENDING' AND to_status = 'BOUNCED' AND event_date = '2026-05-15' AND reason IS NULL AND created_by = 71;"));
        Assert.Equal(1, Number($"SELECT count(*) FROM audit_log WHERE entity = 'receipt' AND entity_id = {cheque.Id} AND action = 'BOUNCE' AND user_id = 71 AND json_extract(old_json, '$.chequeStatus') = 'PENDING' AND json_extract(new_json, '$.chequeStatus') = 'BOUNCED';"));

        // No bounce charge is set.
        Assert.Equal(0, Number("SELECT count(*) FROM charge WHERE source = 'BOUNCE';"));
    }

    // TEST-100
    [Fact]
    public async Task A_cleared_cheque_bounces_only_for_the_principal_and_with_a_reason()
    {
        var student = await Student(("Tuition", 1000));
        On("2026-04-10");
        var cheque = await Collect(student, 1000);
        var dues = Rows(Unpaid);
        Assert.Equal(ChequeStatus.Cleared, (await Clear(Accountant, cheque.Id)).Value.Status);
        Assert.Equal(dues, Rows(Unpaid));
        Assert.Equal(1, Number($"SELECT count(*) FROM audit_log WHERE entity = 'receipt' AND entity_id = {cheque.Id} AND action = 'EDIT' AND json_extract(new_json, '$.chequeStatus') = 'CLEARED';"));
        Assert.Equal(ReceiptStatus.Valid, (await new ReadReceiptAction(_receipts).RunAsync(Head, cheque.Id)).Value.Row.Status);

        Assert.Equal(ChequeRules.OnlyPrincipal, (await Bounce(Accountant, cheque.Id, "Bank error")).Error!.Message);
        Assert.Equal(ChequeRules.OnlyPrincipal, (await Read(Accountant, cheque.Id)).BounceRefusal);
        Assert.Equal(ChequeRules.NoReason, (await Bounce(Head, cheque.Id, " \u200b ")).Error!.Message);
        Assert.Equal(dues, Rows(Unpaid));
        Assert.True((await Bounce(Head, cheque.Id, "  Bank   error ")).IsSuccess);

        var read = await Read(Head, cheque.Id);
        Assert.Equal(["Saved", "Cheque cleared", "Cheque bounced"], read.History.Select(step => step.What));
        Assert.Equal(("Head", "Bank error"), (read.History[2].By, read.History[2].Reason));
        Assert.Equal((ChequeRules.AlreadyBounced, ChequeRules.AlreadyBounced), (read.ClearRefusal, read.BounceRefusal));
        Assert.Equal(ChequeRules.AlreadyBounced, (await Bounce(Head, cheque.Id, "Again")).Error!.Message);
        Assert.Equal(ChequeRules.AlreadyBounced, (await Clear(Head, cheque.Id)).Error!.Message);
    }

    [Fact]
    public async Task What_cannot_change_is_refused_in_plain_words()
    {
        var student = await Student(("Tuition", 1000));
        On("2026-04-10");
        var cleared = await Collect(student, 300);
        var cancelled = await Collect(student, 200);
        var cash = await Collect(student, 100, PaymentMode.Cash);
        Assert.True((await Clear(Head, cleared.Id)).IsSuccess);
        Assert.True((await new CancelReceiptAction(_receipts).RunAsync(Accountant, cancelled.Id, "Mistake")).IsSuccess);

        Assert.Equal(ChequeRules.AlreadyCleared, (await Clear(Accountant, cleared.Id)).Error!.Message);
        Assert.Equal(ChequeRules.IsCancelled, (await Clear(Head, cancelled.Id)).Error!.Message);
        Assert.Equal(ChequeRules.IsCancelled, (await Bounce(Head, cancelled.Id, "x")).Error!.Message);
        Assert.Equal(ChequeRules.NotFound, (await Bounce(Head, cash.Id, "x")).Error!.Message);
        Assert.Equal(ChequeRules.NotFound, (await Clear(Head, 999999)).Error!.Message);
        Assert.Equal(AppErrorKind.Permission, (await Bounce(new CurrentUser(1, "Office", Role.Receptionist), cleared.Id)).Error!.Kind);

        _pc.Execute($$"""INSERT INTO refund (id, voucher_no, financial_year_id, receipt_id, refund_date, total_paise, mode, reason, approved_by, print_snapshot_json, request_id, created_at, created_by) SELECT 900, 'R-1', financial_year_id, id, receipt_date, 10000, 'CASH', 'x', 72, '{}', 'refund-900', '2026-04-10T06:00:00Z', 72 FROM receipt WHERE id = {{cleared.Id}};""");
        Assert.Equal(ChequeRules.HasRefund, (await Bounce(Head, cleared.Id, "x")).Error!.Message);

        // The bounce charge would be due on a wrong day.
        var waiting = await Collect(student, 100);
        On("2026-04-09");
        Assert.Equal(StartupCheck.ClockWrong, (await Bounce(Head, waiting.Id)).Error!.Message);
        Assert.Equal(StartupCheck.ClockWrong, (await Clear(Head, waiting.Id)).Error!.Message);
    }

    // The bounce charge is a new fee of that day, once, and it never earns a fine.
    [Fact]
    public async Task The_bounce_charge_is_due_that_day()
    {
        var student = await Student(("Tuition", 1000));
        BounceCharge(250);
        On("2026-04-10");
        var cheque = await Collect(student, 1000);
        On("2026-04-14");
        Assert.Equal(Rupees(250), (await Read(Accountant, cheque.Id)).BounceCharge);

        Assert.True((await Bounce(Accountant, cheque.Id)).IsSuccess);

        Assert.Equal(
            [$"BOUNCE|Bounce charge|Receipt {cheque.Number}|2026-04-14|25000|{cheque.Id}|71"],
            Rows($"SELECT c.source || '|' || h.name || '|' || c.period_label || '|' || c.due_date || '|' || c.net_paise || '|' || c.bounced_receipt_id || '|' || c.created_by FROM charge c JOIN fee_head h ON h.id = c.fee_head_id WHERE c.student_id = {student} AND c.source = 'BOUNCE';"));

        // It is paid like any other fee: April first, then the charge.
        On("2026-04-20");
        var plan = await new PreviewPaymentAction(_receipts).RunAsync(Accountant, new Payment(student, Rupees(1250), _clock.Today));
        Assert.True(plan.IsSuccess, plan.Error?.Message);
        Assert.Equal(["Tuition 1000", "Bounce charge 250"], plan.Value.Lines.Where(line => line.Amount > Money.Zero).Select(line => $"{line.Fee} {line.Amount.Paise / 100}"));
    }

    // The acceptance test: two students, and one of them never paid. A newer month was paid in between.
    [Theory]
    [InlineData("DAILY")]
    [InlineData("FIXED")]
    public async Task Late_fines_after_a_bounce_are_as_if_the_payment_was_never_made(string type)
    {
        await Save(Plan(1, "Tuition", 1000));
        var bounced = await Admit("2026-04-01");
        var never = await Admit("2026-04-01");
        _pc.Execute($"UPDATE app_setting SET value = '{type}' WHERE key = 'fees.fine_type';");
        _pc.Execute("UPDATE app_setting SET value = '1000' WHERE key = 'fees.fine_amount_paise';");
        On("2026-04-20");
        var fine = Assert.Single(Fines(never));
        var cheque = await Collect(bounced, 1000 + (fine.Amount.Paise / 100));
        Assert.Equal(Money.Zero, Fines(bounced).Aggregate(Money.Zero, (sum, one) => sum + one.Owed));

        On("2026-05-08");
        await Collect(bounced, 1000, PaymentMode.Cash, Date("2026-05-10"));
        On("2026-06-20");
        Assert.Contains((await Read(Accountant, cheque.Id)).Fees, fee => fee.IsFine);
        Assert.True((await Bounce(Accountant, cheque.Id)).IsSuccess);

        // May was paid in time, and that receipt does not change.
        Assert.Equal(Fines(never).Where(one => one.DueOn != Date("2026-05-10")), Fines(bounced));
        Assert.Equal(1, Number($"SELECT count(*) FROM receipt WHERE student_id = {bounced} AND status = 'VALID';"));

        // The reopened April is the oldest, so it is paid next.
        var plan = await new PreviewPaymentAction(_receipts).RunAsync(Accountant, new Payment(bounced, Rupees(500), _clock.Today));
        Assert.Equal(Date("2026-04-10"), plan.Value.Lines.First(line => line.Amount > Money.Zero).DueOn);
    }

    [Fact]
    public async Task A_cheque_of_last_financial_year_bounces_in_this_one()
    {
        var student = await Student(("Tuition", 1000));
        BounceCharge(100);
        On("2027-03-30");
        var cheque = await Collect(student, 1000);
        On("2027-04-05");
        _pc.Execute("UPDATE financial_year SET is_closed = 1 WHERE start_date = '2026-04-01';");

        Assert.Equal(6, (await Read(Accountant, cheque.Id)).Row.DaysWaiting);
        Assert.True((await Bounce(Accountant, cheque.Id)).IsSuccess);

        Assert.Equal("2027-04-05", _pc.Read<string>("SELECT due_date FROM charge WHERE source = 'BOUNCE';"));
        Assert.Equal(1, Number($"SELECT count(*) FROM receipt WHERE id = {cheque.Id} AND receipt_no = '{cheque.Number}' AND receipt_date = '2027-03-30' AND status = 'BOUNCED';"));
    }

    // TEST-255
    [Theory]
    [InlineData(false, "2026-04-21")]
    [InlineData(true, "2026-04-21")]
    [InlineData(false, "2026-06-01")]
    [InlineData(true, "2026-06-01")]
    public async Task Fees_after_leaving_are_not_owed_again_until_the_student_is_back(bool bounces, string backOn)
    {
        var student = await Student(("Tuition", 1000));
        BounceCharge(200);
        On("2026-04-10");
        var saved = await Collect(student, 3000, PaymentMode.Cheque, Date("2026-05-10"), Date("2026-06-10"));
        On("2026-04-20");
        var left = await new MarkLeftAction(_students, _clock).RunAsync(Principal, new Leaving(student, Version(student), _clock.Today, "Moved"));
        Assert.True(left.IsSuccess, left.Error?.Message);
        Assert.Equal(3, Live(student).Count);

        On("2026-04-25");
        Assert.Equal(Rupees(2000), (await new ReadReceiptAction(_receipts).RunAsync(Head, saved.Id)).Value.AfterLeaving);
        Assert.Equal([false, true, true], (await Read(Head, saved.Id)).Fees.Select(fee => fee.EndsWithLeaving));

        if (bounces)
        {
            Assert.True((await Bounce(Accountant, saved.Id)).IsSuccess);
        }
        else
        {
            Assert.True((await new CancelReceiptAction(_receipts).RunAsync(Head, saved.Id, "Mistake")).IsSuccess);
        }

        List<string> charge = bounces ? ["2026-04-25 BOUNCE 20000"] : [];
        Assert.Equal(["2026-04-10 PLAN 100000", .. charge], Live(student));
        Assert.Equal(["2026-05-10", "2026-06-10"], Rows($"SELECT c.due_date FROM charge c JOIN receipt_line l ON l.charge_id = c.id WHERE c.cancel_reason = 'Left school' AND l.receipt_id = {saved.Id} ORDER BY c.due_date;"));

        On("2026-06-02");
        var back = await new TakeBackAction(_students, _clock).RunAsync(Principal, new Returning(student, Version(student), Date(backOn)));
        Assert.True(back.IsSuccess, back.Error?.Message);

        // Back the next day is as if the student never left (DEC-68). Otherwise from the period of that day.
        var may = backOn == "2026-04-21";
        var owed = Rows($"SELECT period_label FROM charge WHERE student_id = {student} AND cancelled_at IS NULL AND source = 'PLAN' ORDER BY due_date, id LIMIT 3;");
        Assert.Equal(may ? "April, May, June" : "April, June, July", string.Join(", ", owed));
        Assert.Equal(bounces ? 1 : 0, Number($"SELECT count(*) FROM charge WHERE student_id = {student} AND source = 'BOUNCE' AND cancelled_at IS NULL;"));
    }

    // Money of another receipt keeps a fee, as it does when a student leaves. One who stays keeps every fee.
    [Fact]
    public async Task Only_a_fee_nobody_else_paid_ends_with_the_receipt()
    {
        var student = await Student(("Tuition", 1000));
        On("2026-04-10");
        var cheque = await Collect(student, 2000, PaymentMode.Cheque, Date("2026-05-10"));
        Assert.Equal(Money.Zero, (await new ReadReceiptAction(_receipts).RunAsync(Head, cheque.Id)).Value.AfterLeaving);
        _pc.Execute($"UPDATE receipt SET status = 'CANCELLED', status_reason = 'x' WHERE id = {cheque.Id};");
        var part = await Collect(student, 1000);
        Pay(student, "2026-05-10", 400);
        _pc.Execute($"UPDATE student SET status = 'LEFT', left_on = '2026-04-10', left_reason = 'Moved' WHERE id = {student};");
        _pc.Execute($"UPDATE enrolment SET left_on = '2026-04-10' WHERE student_id = {student};");

        Assert.True((await Bounce(Accountant, part.Id)).IsSuccess);

        Assert.Contains("2026-04-10 PLAN 100000", Live(student));
        Assert.Contains("2026-05-10 PLAN 100000", Live(student));
        Assert.DoesNotContain((await Read(Head, cheque.Id)).Fees, fee => fee.EndsWithLeaving);
    }

    // BUG-132: a late fine of a fee that is not owed is not owed either, and the words say so.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_words_leave_out_the_fine_of_a_fee_after_leaving(bool bounces)
    {
        var student = await Student(("Tuition", 1000));
        _pc.Execute("UPDATE app_setting SET value = 'DAILY' WHERE key = 'fees.fine_type';");
        _pc.Execute("UPDATE app_setting SET value = '1000' WHERE key = 'fees.fine_amount_paise';");
        _pc.Execute("UPDATE app_setting SET value = '5' WHERE key = 'fees.fine_grace_days';");
        On("2026-05-20");
        var saved = await Collect(student, 2400);
        var leaving = await new MarkLeftAction(_students, _clock).RunAsync(
            Principal, new Leaving(student, Version(student), Date("2026-04-20"), "Moved"));
        Assert.True(leaving.IsSuccess, leaving.Error?.Message);

        var details = (await new ReadReceiptAction(_receipts).RunAsync(Head, saved.Id)).Value;
        var again = (await Read(Head, saved.Id)).Fees.Where(fee => !fee.EndsWithLeaving).Sum(fee => fee.Amount.Paise);
        Assert.Equal((Rupees(1050), 135000), (details.AfterLeaving, again));
        Assert.True(bounces
            ? (await Bounce(Accountant, saved.Id)).IsSuccess
            : (await new CancelReceiptAction(_receipts).RunAsync(Head, saved.Id, "Mistake")).IsSuccess);

        // The same as the page of unpaid fees.
        var unpaid = await new ReadUnpaidFeesAction(_students).RunAsync(Accountant);
        Assert.Equal(again, unpaid.Value.Rows.Where(row => row.Id == student).Sum(row => row.Total.Paise));
    }

    // BUG-134: the leaving rule goes by the date the school planned, not by one moved for this student.
    [Fact]
    public async Task A_fee_due_before_leaving_is_owed_after_a_bounce_although_its_date_was_moved()
    {
        var student = await Student(("Tuition", 1000));
        On("2026-04-10");
        var cheque = await Collect(student, 1000);
        _pc.Execute($"UPDATE charge SET due_date = '2026-04-25' WHERE student_id = {student} AND due_date = '2026-04-10';");
        On("2026-04-20");
        var leaving = await new MarkLeftAction(_students, _clock).RunAsync(
            Principal, new Leaving(student, Version(student), _clock.Today, "Moved"));
        Assert.True(leaving.IsSuccess, leaving.Error?.Message);

        Assert.True((await Bounce(Accountant, cheque.Id)).IsSuccess);

        Assert.Equal(["2026-04-25 PLAN 100000"], Live(student));
    }

    [Fact]
    public async Task The_list_starts_with_the_cheque_that_waits_longest()
    {
        var student = await Student(("Tuition", 1000));
        var others = (await List()).Rows.Select(row => row.ReceiptId).ToList();
        On("2026-04-10");
        var cleared = await Collect(student, 100);
        var oldest = await Collect(student, 100, reference: "004512");
        await Collect(student, 100, PaymentMode.Cash);
        On("2026-04-12");
        var bounced = await Collect(student, 100);
        var waiting = await Collect(student, 100);
        var cancelled = await Collect(student, 100);
        Assert.True((await Clear(Accountant, cleared.Id)).IsSuccess);
        Assert.True((await Bounce(Accountant, bounced.Id)).IsSuccess);
        Assert.True((await new CancelReceiptAction(_receipts).RunAsync(Accountant, cancelled.Id, "Mistake")).IsSuccess);

        var list = await List();
        list = list with { Rows = [.. list.Rows.Where(row => !others.Contains(row.ReceiptId))] };

        Assert.Equal([oldest.Id, waiting.Id, cancelled.Id, bounced.Id, cleared.Id], list.Rows.Select(row => row.ReceiptId));
        Assert.Equal([2, 0, null, null, null], list.Rows.Select(row => row.DaysWaiting));
        Assert.Equal(("004512", null), (list.Rows[0].ChequeNumber, list.Rows[1].ChequeNumber));
        Assert.Equal([bounced.Id], (await List(ChequeStatus.Bounced)).Rows.Select(row => row.ReceiptId));
        Assert.Equal([cleared.Id], (await List(ChequeStatus.Cleared)).Rows.Select(row => row.ReceiptId));
        Assert.Equal([oldest.Id], (await List(text: "4512 asha")).Rows.Select(row => row.ReceiptId));
        Assert.Equal([waiting.Id], (await List(text: waiting.Number)).Rows.Select(row => row.ReceiptId));
        var none = await List(ChequeStatus.Cleared, "4512");
        Assert.True(none.Any);
        Assert.Empty(none.Rows);
    }

    private async Task<long> Student(params (string Type, long Rupees)[] fees)
    {
        await Save([.. fees.Select(fee => Plan(1, fee.Type, fee.Rupees))]);
        return await Admit("2026-04-01");
    }

    private async Task<SavedReceipt> Collect(
        long student, long rupees, PaymentMode mode = PaymentMode.Cheque, params DateOnly[] months) =>
        await Collect(student, rupees, mode, null, months);

    private Task<SavedReceipt> Collect(long student, long rupees, string reference) =>
        Collect(student, rupees, PaymentMode.Cheque, reference, []);

    private async Task<SavedReceipt> Collect(long student, long rupees, PaymentMode mode, string? reference, DateOnly[] months)
    {
        var payment = new Payment(student, Rupees(rupees), _clock.Today, months);
        var preview = await new PreviewPaymentAction(_receipts).RunAsync(Accountant, payment);
        Assert.True(preview.IsSuccess, preview.Error?.Message);
        var saved = await new CollectFeeAction(_receipts).RunAsync(
            Accountant, new CollectFee(Guid.NewGuid(), payment, preview.Value.Lines, mode, reference));
        Assert.True(saved.IsSuccess, saved.Error?.Message);
        return saved.Value;
    }

    private Task<Result<ChequeRow>> Clear(CurrentUser user, long id) => new ClearChequeAction(_receipts).RunAsync(user, id);

    private Task<Result<ChequeRow>> Bounce(CurrentUser user, long id, string reason = "") =>
        new BounceChequeAction(_receipts).RunAsync(user, id, reason);

    private async Task<ChequeDetails> Read(CurrentUser user, long id)
    {
        var read = await new ReadChequeAction(_receipts).RunAsync(user, id);
        Assert.True(read.IsSuccess, read.Error?.Message);
        return read.Value;
    }

    private async Task<ChequeList> List(ChequeStatus? status = null, string? text = null)
    {
        var list = await new ReadChequesAction(_receipts).RunAsync(Accountant, new ChequeFilter(status, text));
        Assert.True(list.IsSuccess, list.Error?.Message);
        return list.Value;
    }

    private IReadOnlyList<Domain.Fees.FineDue> Fines(long student)
    {
        using var unit = new UnitOfWork(_pc.Database, _clock);
        return LateFineRepository.WorkOut(unit, student, _clock.Today);
    }

    private List<string> Live(long student) => Rows(
        $"SELECT due_date || ' ' || source || ' ' || net_paise FROM charge WHERE student_id = {student} AND cancelled_at IS NULL ORDER BY due_date, id;");

    private long Version(long student) => Number($"SELECT row_version FROM student WHERE id = {student};");

    private void BounceCharge(long rupees) =>
        _pc.Execute($"UPDATE app_setting SET value = '{rupees * 100}' WHERE key = 'fees.bounce_charge_paise';");

    private static Money Rupees(long rupees) => Money.FromRupees(rupees);
}
