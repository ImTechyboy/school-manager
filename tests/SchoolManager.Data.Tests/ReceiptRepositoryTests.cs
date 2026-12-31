using Microsoft.Data.Sqlite;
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

/// <summary>TASK-030: saving a payment completely, or not at all.</summary>
public sealed class ReceiptRepositoryTests : FeeTests
{
    private static readonly CurrentUser Accountant = new(71, "Ravi", Role.Accountant);
    private static readonly CurrentUser Head = new(72, "Head", Role.Principal);

    private readonly ReceiptRepository _receipts;
    private readonly DailyData _daily;

    public ReceiptRepositoryTests()
    {
        _pc.Execute($"INSERT INTO app_user (id, username, display_name, role, password_hash, created_at, created_by) VALUES (71, 'ravi', 'Ravi', 'ACCOUNTANT', 'x', {By}), (72, 'head', 'Head', 'PRINCIPAL', 'x', {By});");
        _receipts = new ReceiptRepository(_pc.Database, _clock);
        _daily = new DailyData(_pc.Database, _pc.Reader(), _clock);

        // The test school has records of December 2026, and these tests start in April.
        Assert.True(_daily.ConfirmClock(Principal).Value);
    }

    [Fact]
    public async Task A_receipt_keeps_its_exact_lines_the_history_and_what_it_prints()
    {
        var student = await Student(("Tuition", 1000), ("Exam", 500));
        _pc.Execute("UPDATE school_profile SET name_hindi = 'सनराइज स्कूल', phone = '0120 1', gstin = 'GST1', registration_no = 'REG1';");
        On("2026-05-12");

        // 1,500 for April and 500 of May's 1,500.
        var preview = await Preview(student, 2000);
        Assert.Equal((Rupees(3000), Rupees(1000), false), (preview.Due, preview.Balance, preview.Changed));
        var saved = await Collect(student, 2000, mode: PaymentMode.Cheque, reference: "  004512 ");

        Assert.Equal("2026-27/0001", saved.Number);
        Assert.False(saved.Repeated);
        Assert.Equal(
            ["1|Tuition|100000", "2|Exam|50000", "3|Tuition|50000"],
            Rows($"SELECT line_no || '|' || head_name || '|' || amount_paise FROM receipt_line WHERE receipt_id = {saved.Id} ORDER BY line_no;"));
        Assert.Equal(1, Number($"SELECT count(*) FROM receipt WHERE id = {saved.Id} AND mode = 'CHEQUE' AND cheque_status = 'PENDING' AND reference = '004512' AND balance_after_paise = 100000 AND split_mode = 'A' AND override_by IS NULL AND created_by = 71;"));
        Assert.Equal(1, Number($"SELECT count(*) FROM cheque_event WHERE receipt_id = {saved.Id} AND from_status IS NULL AND to_status = 'PENDING' AND event_date = '2026-05-12';"));
        Assert.Equal(1, Number($"SELECT count(*) FROM audit_log WHERE entity = 'receipt' AND entity_id = {saved.Id} AND action = 'ADD' AND user_id = 71 AND reason IS NULL AND json_extract(new_json, '$.receiptNo') = '2026-27/0001';"));

        // What it prints does not follow later changes.
        _pc.Execute("UPDATE school_profile SET name = 'New name';");
        _pc.Execute("UPDATE student SET full_name = 'Other';");
        var print = ReceiptSnapshot.Read(Rows($"SELECT print_snapshot_json FROM receipt WHERE id = {saved.Id};").Single());
        Assert.Equal(("Sunrise School", "सनराइज स्कूल", "REG1", "GST1"), (print.School.Name, print.School.NameHindi, print.School.RegistrationNo, print.School.Gstin));
        Assert.Equal(("Asha Rao", "Mohan"), (print.Student.Name, print.Student.Parent));
        Assert.EndsWith(" Q", print.Student.Class, StringComparison.Ordinal);
        Assert.Equal((200000, 100000, PaymentMode.Cheque, "004512", "Ravi"), (print.TotalPaise, print.BalancePaise, print.PaidBy, print.Reference, print.CollectedBy));
        Assert.Equal([100000L, 50000, 50000], print.Lines.Select(line => line.AmountPaise));
        Assert.Contains("सनराइज", print.Write(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_fee_with_nothing_to_pay_is_not_on_the_page_or_the_receipt()
    {
        var student = await Student(("Tuition", 1000), ("Exam", 300));
        On("2026-04-02");
        Assert.True((await Discount(student, 100)).IsSuccess);
        On("2026-04-10");

        Assert.Equal(["Exam"], (await TryPreview(Pay(student, 300))).Value.Lines.Select(line => line.Fee).Distinct());
        Assert.Equal(["Exam"], (await Collect(student, 300)).Print.Lines.Select(line => line.Fee));
    }

    // BUG-120
    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(1999, 12, 31)]
    public async Task A_date_before_the_year_2000_is_refused_in_plain_words(int year, int month, int day)
    {
        var student = await Student(("Tuition", 1000));
        On("2026-04-10");
        var fee = await Fee(Pay(student, 1000));
        var before = Number("SELECT count(*) FROM receipt;");
        var early = fee.Payment with { On = new DateOnly(year, month, day) };

        Assert.Equal(CollectFeeAction.TooEarly, (await TryPreview(early)).Error!.Message);
        var saved = await Save(Head, fee with { Payment = early, DateApproval = new Approval(Head, "Typed wrong") });

        Assert.Equal(CollectFeeAction.TooEarly, saved.Error!.Message);
        Assert.Equal(before, Number("SELECT count(*) FROM receipt;"));
    }

    // DEC-76
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_receipt_remembers_whether_Hindi_names_were_on(bool hindi)
    {
        var student = await Student(("Tuition", 1000));
        On("2026-04-10");
        Hindi(hindi);
        var saved = await Collect(student, 400);
        Hindi(!hindi);

        Assert.Equal(hindi, saved.Print.Hindi);
        Assert.Equal(hindi, ReceiptSnapshot.Read(Rows($"SELECT print_snapshot_json FROM receipt WHERE id = {saved.Id};").Single()).Hindi);
        Assert.Equal(!hindi, (await Collect(student, 100)).Print.Hindi);

        void Hindi(bool on) => _pc.Execute($"UPDATE app_setting SET value = '{(on ? "ON" : "OFF")}' WHERE key = 'print.receipt_hindi';");
    }

    [Fact]
    public async Task A_receipt_prints_with_its_own_logo_on_the_printer_of_this_PC()
    {
        var student = await Student(("Tuition", 1000));
        On("2026-04-10");
        _pc.Execute($"INSERT INTO attachment (id, kind, file_name, mime_type, sha256, content, created_at, created_by) VALUES (900, 'LOGO', 'a.png', 'image/png', '{new string('a', 64)}', x'0102', {By});");
        _pc.Execute("UPDATE school_profile SET logo_id = 900;");
        var saved = (await Collect(student, 400)).Print;
        var paper = new Paper();

        // No printer is chosen on a new PC.
        var none = await new PrintReceiptAction(_receipts, new Here(null), paper).RunAsync(Accountant, saved, duplicate: false);
        Assert.Equal(new TestPrint(false, PrintReceiptAction.NoPrinter), none.Value);
        Assert.Null(paper.Got);

        var action = new PrintReceiptAction(_receipts, new Here("HP"), paper);
        Assert.True((await action.RunAsync(Accountant, saved, duplicate: true)).Value.Printed);
        Assert.Equal((saved, true, ReceiptLayout.Thermal, "HP"), (paper.Got!.Saved, paper.Got.Duplicate, paper.Layout, paper.Printer));
        Assert.Equal([1, 2], paper.Got.Logo!);

        Assert.True((await action.RunAsync(Accountant, saved with { School = saved.School with { LogoId = 901 } }, duplicate: false)).Value.Printed);
        Assert.Null(paper.Got.Logo);
        Assert.Equal(AppErrorKind.Permission, (await action.RunAsync(new CurrentUser(71, "Ravi", Role.AdmissionClerk), saved, false)).Error!.Kind);
    }

    private sealed record Here(string? Printer) : IPcSettings
    {
        public PcSettings Read() => new(Printer, ReceiptLayout.Thermal);

        public Result Save(PcSettings settings) => throw new NotSupportedException();
    }

    private sealed class Paper : IReceiptPaper
    {
        public ReceiptPrint? Got { get; private set; }

        public ReceiptLayout? Layout { get; private set; }

        public string? Printer { get; private set; }

        public TestPrint Print(ReceiptPrint receipt, ReceiptLayout layout, string printer)
        {
            (Got, Layout, Printer) = (receipt, layout, printer);
            return new(true, "Sent to the printer.");
        }

        public TestPrint PrintRefund(RefundPrint refund, ReceiptLayout layout, string printer) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Only_those_who_collect_fees_can_and_only_whole_rupees_up_to_what_is_due()
    {
        var student = await Student(("Tuition", 1000));
        On("2026-04-10");
        var clerk = new CurrentUser(71, "Ravi", Role.AdmissionClerk);

        Assert.Equal(AppErrorKind.Permission, (await new PreviewPaymentAction(_receipts).RunAsync(clerk, Pay(student, 100))).Error!.Kind);
        Assert.Equal(AppErrorKind.Permission, (await Save(clerk, new CollectFee(Guid.NewGuid(), Pay(student, 100), [], PaymentMode.Cash))).Error!.Kind);

        foreach (var amount in new[] { new Money(0), new Money(-100), new Money(150) })
        {
            var refused = await Save(Accountant, new CollectFee(Guid.NewGuid(), new Payment(student, amount, _clock.Today), [], PaymentMode.Cash));
            Assert.Equal(CollectFeeAction.WrongAmount, refused.Error!.Message);
        }

        Assert.Equal("₹1,001 is more than the ₹1,000 that can be paid now.", (await TryPreview(Pay(student, 1001))).Error!.Message);
        Assert.Equal(Rupees(1000), (await Preview(student, 0)).Due);
        Assert.Null((await Collect(student, 400, reference: "not for cash")).Print.Reference);
        Assert.Equal("2026-27/0002", (await Collect(student, 600)).Number);
        Assert.Empty((await Preview(student, 0)).Lines);
    }

    [Fact]
    public async Task Previous_dues_come_first_and_future_months_only_in_order_and_in_full()
    {
        var student = await Student(("Tuition", 1000), ("Exam", 500));
        await Dues(student, 300);
        On("2026-04-10");
        DateOnly may = Date("2026-05-10"), june = Date("2026-06-10");

        Assert.Equal([300L, 100, 0], Amounts(await Preview(student, 400)));
        var two = Pay(student, 4800) with { Ahead = [june, may] };
        Assert.Equal([300L, 1000, 500, 1000, 500, 1000, 500], Amounts((await TryPreview(two)).Value));
        Assert.Equal(Money.Zero, (await TryPreview(two)).Value.Balance);

        const string May = "May can only be paid in full, after everything due.";
        const string June = "June can only be paid in full, after everything due.";
        Assert.Equal(May, (await TryPreview(Pay(student, 1800) with { Ahead = [may] })).Error!.Message);
        Assert.Equal(May, (await TryPreview(Pay(student, 3299) with { Ahead = [may] })).Error!.Message);
        Assert.Equal(June, (await TryPreview(Pay(student, 3300) with { Ahead = [june] })).Error!.Message);
        Assert.Contains("more than", (await TryPreview(Pay(student, 3301) with { Ahead = [may] })).Error!.Message, StringComparison.Ordinal);

        Assert.True((await Send(Accountant, two)).IsSuccess);
        Assert.Equal(Date("2026-07-10"), (await Preview(student, 0)).Ahead[0].DueOn);
    }

    // TEST-093
    [Fact]
    public async Task Only_a_principal_with_a_reason_changes_the_split()
    {
        var student = await Student(("Tuition", 1000), ("Exam", 500));
        On("2026-04-10");
        var admin = Accountant with { Role = Role.Admin };
        var lines = (await Preview(student, 600)).Lines;
        var payment = Pay(student, 600) with
        {
            NewAmounts = new Dictionary<long, Money> { [lines[0].ChargeId!.Value] = Rupees(200), [lines[1].ChargeId!.Value] = Rupees(400) },
        };

        Assert.Equal(PrincipalApproval.NotPrincipal, (await Send(Accountant, payment)).Error!.Message);
        Assert.Equal(PrincipalApproval.NotPrincipal, (await Send(Accountant, payment, split: new Approval(Accountant, "Mine"))).Error!.Message);
        Assert.False((await Send(admin, payment)).IsSuccess);
        Assert.False((await Send(admin, payment, split: new Approval(Head, "Exam first"))).IsSuccess);
        Assert.Equal(PrincipalApproval.NotPrincipal, (await Send(Accountant, payment, split: new Approval(admin, "Mine"))).Error!.Message);
        Assert.Equal(CollectFeeAction.NoSplitReason, (await Send(Principal, payment)).Error!.Message);
        Assert.Equal(CollectFeeAction.NoSplitReason, (await Send(Accountant, payment, split: new Approval(Head, " "))).Error!.Message);
        Assert.Equal(PaymentPlan.WrongSplit, (await TryPreview(payment with
        {
            NewAmounts = new Dictionary<long, Money> { [lines[0].ChargeId!.Value] = Rupees(200) },
        })).Error!.Message);
        Assert.Equal(0, Number("SELECT count(*) FROM receipt WHERE student_id = " + student + ";"));

        var saved = await Send(Accountant, payment, split: new Approval(Head, "Exam first"));
        Assert.Equal(1, Number($"SELECT count(*) FROM receipt WHERE id = {saved.Value.Id} AND override_by = 72 AND override_reason = 'Exam first' AND created_by = 71;"));
        Assert.Equal(1, Number($"SELECT count(*) FROM audit_log WHERE entity = 'receipt' AND entity_id = {saved.Value.Id} AND reason = 'Exam first' AND json_extract(new_json, '$.splitChangedBy') = 'Head';"));
        Assert.Equal([200L, 400], saved.Value.Print.Lines.Select(line => line.AmountPaise / 100));

        // Both splits are in the history, and only when there was a change.
        const string Splits = "SELECT count(*) FROM audit_log WHERE entity = 'receipt' AND entity_id = {0} AND json_extract(new_json, '$.automaticSplit') {1} AND json_extract(new_json, '$.changedSplit') {2};";
        Assert.Equal(1, Number(string.Format(System.Globalization.CultureInfo.InvariantCulture, Splits, saved.Value.Id, Split(600, 0), Split(200, 400))));
        var plain = await Send(Accountant, Pay(student, 100));
        Assert.Equal(1, Number(string.Format(System.Globalization.CultureInfo.InvariantCulture, Splits, plain.Value.Id, "IS NULL", "IS NULL")));

        string Split(int tuition, int exam) =>
            $"= '[{{\"fee\":\"Tuition\",\"period\":\"{lines[0].Period}\",\"amountPaise\":{tuition * 100}}},{{\"fee\":\"Exam\",\"period\":\"{lines[0].Period}\",\"amountPaise\":{exam * 100}}}]'";
    }

    [Fact]
    public async Task Only_the_fees_of_a_part_paid_month_can_be_changed()
    {
        var student = await Student(("Tuition", 1000), ("Exam", 500));
        On("2026-05-10");
        var all = await Preview(student, 0);
        var (april, may) = (all.Lines.Take(2).Select(line => line.ChargeId!.Value), all.Lines.Skip(2).Select(line => line.ChargeId!.Value));

        Assert.Empty(all.Movable);
        Assert.Equal(april, (await Preview(student, 1)).Movable);
        Assert.Empty((await Preview(student, 1500)).Movable);
        Assert.Equal(may, (await Preview(student, 2700)).Movable);
        Assert.Equal([Rupees(1000), Rupees(200)], (await Preview(student, 2700)).Automatic.Values);
        Assert.Empty((await Preview(student, 3000)).Movable);

        // One fee alone has nowhere to move its money.
        await Collect(student, 1000);
        Assert.Empty((await Preview(student, 100)).Movable);
    }

    // TEST-082
    [Fact]
    public async Task The_same_request_twice_gives_one_receipt()
    {
        var student = await Student(("Tuition", 1000));
        On("2026-04-20");
        Rules("DAILY", 10, 5);
        var fee = await Fee(Pay(student, 1050));
        var first = (await Save(Accountant, fee)).Value;
        Assert.Equal("2026-27/0001", first.Number);

        // Also when the answer was lost, and it is already the next day.
        On("2026-04-21");
        var again = (await Save(Accountant, fee)).Value;
        Assert.True(again.Repeated);
        Assert.Equal((first.Id, first.Number), (again.Id, again.Number));
        Assert.Equal(first.Print.Write(), again.Print.Write());
        Assert.Equal(1, Number($"SELECT count(*) FROM receipt WHERE student_id = {student};"));
        Assert.Equal(2, Number("SELECT next_number FROM number_series WHERE series = 'RECEIPT' AND scope = '2026-27';"));
    }

    // TEST-244, the last part
    [Fact]
    public async Task A_used_request_with_other_details_is_refused()
    {
        var student = await Student(("Tuition", 1000), ("Exam", 500));
        var other = await Admit("2026-04-01");
        On("2026-04-10");
        var fee = await Fee(Pay(student, 600));
        Assert.True((await Save(Accountant, fee)).IsSuccess);

        foreach (var changed in new[]
        {
            fee with { Payment = fee.Payment with { Amount = Rupees(700) } },
            fee with { Payment = fee.Payment with { StudentId = other } },
            fee with { Payment = fee.Payment with { On = Date("2026-04-09") } },
            fee with { PaidBy = PaymentMode.Upi },
            fee with { Shown = [fee.Shown[0] with { Amount = Rupees(500) }, fee.Shown[1] with { Amount = Rupees(100) }] },
        })
        {
            Assert.Equal(CollectFeeAction.UsedRequest, (await Save(Principal, changed)).Error!.Message);
        }

        Assert.Equal(1, Number($"SELECT count(*) FROM receipt WHERE student_id IN ({student}, {other});"));
    }

    // TEST-083
    [Theory]
    [InlineData("INSERT ON charge")]
    [InlineData("INSERT ON financial_year")]
    [InlineData("UPDATE ON number_series")]
    [InlineData("INSERT ON receipt")]
    [InlineData("INSERT ON receipt_line")]
    [InlineData("INSERT ON cheque_event")]
    [InlineData("INSERT ON audit_log WHEN NEW.entity = 'receipt'")]
    public async Task Stopping_at_any_step_saves_nothing_and_loses_no_number(string step)
    {
        var student = await Student(("Tuition", 1000));
        Rules("DAILY", 10, 5);
        On("2027-04-20");
        var fee = await Fee(Pay(student, 1200), PaymentMode.Cheque);
        const string All = "SELECT (SELECT count(*) FROM charge) || ' ' || (SELECT count(*) FROM financial_year) || ' ' || (SELECT count(*) FROM number_series) || ' ' || (SELECT count(*) FROM receipt) || ' ' || (SELECT count(*) FROM receipt_line) || ' ' || (SELECT count(*) FROM cheque_event) || ' ' || (SELECT count(*) FROM audit_log);";
        var before = Rows(All);

        _pc.Execute($"CREATE TRIGGER stop AFTER {step} BEGIN SELECT RAISE(ABORT, 'stopped'); END;");
        await Assert.ThrowsAsync<SqliteException>(() => Save(Accountant, fee));
        Assert.Equal(before, Rows(All));

        _pc.Execute("DROP TRIGGER stop;");
        Assert.Equal("2027-28/0001", (await Save(Accountant, fee)).Value.Number);
    }

    // TEST-083, Issue 260: the plug is pulled while the save of a Collect Fee is writing one of its rows. Not only the row counts but what
    // the clerk sees stays as it was: what the student owes, the next number and the cash the day book expects (it has no rows of its own, it adds
    // up the receipts, so half a receipt would show there). Then the same request is saved, whole.
    [Theory]
    [InlineData("INSERT ON receipt_line WHEN NEW.line_no = 1")]
    [InlineData("INSERT ON receipt_line WHEN NEW.line_no = 2")]
    [InlineData("INSERT ON audit_log WHEN NEW.entity = 'receipt'")]
    [InlineData("UPDATE ON number_series")]
    public async Task A_stopped_cash_save_changes_nothing_the_clerk_can_see_and_the_same_request_then_saves_whole(string step)
    {
        var student = await Student(("Tuition", 1000), ("Exam", 500));
        On("2026-04-12");
        var fee = await Fee(Pay(student, 1200));
        Assert.Equal(2, fee.Shown.Count);
        var book = new DailyBookRepository(_pc.Database, _clock);
        Money Cash() => book.Read(_clock.Today, Accountant).Value.Expected;
        async Task<(Money Due, Money Balance)> Owed()
        {
            var preview = await Preview(student, 100);
            return (preview.Due, preview.Balance);
        }

        const string All = "SELECT (SELECT count(*) FROM receipt) || ' ' || (SELECT count(*) FROM receipt_line) || ' ' || (SELECT count(*) FROM cheque_event) || ' ' || (SELECT count(*) FROM audit_log) || ' ' || (SELECT group_concat(series || scope || next_number) FROM number_series) || ' ' || (SELECT group_concat(id || ':' || net_paise || ':' || row_version || ':' || ifnull(cancelled_at, '')) FROM charge);";
        var (before, owed, cash, receipts) = (Rows(All), await Owed(), Cash(), Number("SELECT count(*) FROM receipt;"));

        _pc.Execute($"CREATE TRIGGER power_cut AFTER {step} BEGIN SELECT RAISE(ABORT, 'power cut'); END;");
        await Assert.ThrowsAsync<SqliteException>(() => Save(Accountant, fee));

        Assert.Equal(before, Rows(All));
        Assert.Equal(receipts, Number("SELECT count(*) FROM receipt;"));
        Assert.Equal(owed, await Owed());
        Assert.Equal(cash, Cash());

        // The power is back: the same request makes its receipt, whole, with the number that was not lost, and the book adds up.
        _pc.Execute("DROP TRIGGER power_cut;");
        var saved = await Save(Accountant, fee);
        Assert.True(saved.IsSuccess, saved.Error?.Message);
        Assert.Equal("2026-27/0001", saved.Value.Number);
        Assert.Equal(2, Number($"SELECT count(*) FROM receipt_line WHERE receipt_id = {saved.Value.Id};"));
        Assert.Equal(120000, Number($"SELECT sum(amount_paise) FROM receipt_line WHERE receipt_id = {saved.Value.Id};"));
        Assert.Equal(120000, Number($"SELECT total_paise FROM receipt WHERE id = {saved.Value.Id};"));
        Assert.Equal(owed.Due - Rupees(1200), (await Owed()).Due);
        Assert.Equal(cash + Rupees(1200), Cash());
    }

    // TEST-084
    [Fact]
    public async Task Fees_that_changed_after_the_preview_are_refused()
    {
        var student = await Student(("Tuition", 1000));
        On("2026-04-10");
        var one = await Fee(Pay(student, 700));
        var two = await Fee(Pay(student, 700));

        // Another window was faster.
        Assert.True((await Save(Accountant, one)).IsSuccess);
        Assert.Equal(CollectFeeAction.FeesChanged, (await Save(Accountant, two)).Error!.Message);

        var third = await Fee(Pay(student, 300));
        Assert.True((await Discount(student, 10)).IsSuccess);
        Assert.Equal(CollectFeeAction.FeesChanged, (await Save(Accountant, third)).Error!.Message);

        // A fine that has grown since yesterday counts too.
        Rules("DAILY", 10, 5);
        On("2026-04-20");
        var fourth = await Fee(Pay(student, 100));
        Rules("DAILY", 20, 5);
        Assert.Equal(CollectFeeAction.FeesChanged, (await Save(Accountant, fourth)).Error!.Message);
        Assert.Equal(1, Number($"SELECT count(*) FROM receipt WHERE student_id = {student};"));
    }

    [Fact]
    public async Task A_new_way_of_splitting_after_the_preview_is_refused()
    {
        var student = await Student(("Tuition", 1000), ("Exam", 500));
        On("2026-04-10");
        var fee = await Fee(Pay(student, 600));
        _pc.Execute("UPDATE app_setting SET value = 'B' WHERE key = 'fees.split_mode';");

        Assert.Equal(CollectFeeAction.FeesChanged, (await Save(Accountant, fee)).Error!.Message);
        Assert.Equal([400L, 200], Amounts(await Preview(student, 600)));
    }

    [Fact]
    public async Task Two_windows_at_the_same_moment_save_one_payment()
    {
        var student = await Student(("Tuition", 1000));
        On("2026-04-10");
        var fees = new[] { await Fee(Pay(student, 1000)), await Fee(Pay(student, 1000)) };
        var results = await Task.WhenAll(fees.Select(fee => Save(Accountant, fee)));

        Assert.Single(results, result => result.IsSuccess);
        Assert.Equal(CollectFeeAction.FeesChanged, results.Single(result => !result.IsSuccess).Error!.Message);
    }

    // TEST-085
    [Fact]
    public async Task The_financial_year_follows_the_receipt_date()
    {
        var student = await Student(("Tuition", 1000));
        On("2027-03-31");
        Assert.Equal("2026-27/0001", (await Collect(student, 100)).Number);
        On("2027-04-01");
        var april = await Collect(student, 100);

        Assert.Equal("2027-28/0001", april.Number);
        Assert.Equal("2027-28", april.Print.FinancialYear);
        Assert.Equal(Rows("SELECT label FROM academic_year WHERE is_current = 1;").Single(), april.Print.AcademicYear);
        Assert.Equal(1, Number("SELECT count(*) FROM financial_year WHERE label = '2027-28' AND start_date = '2027-04-01' AND end_date = '2028-03-31' AND is_closed = 0;"));
        Assert.Equal("2027-28/0002", (await Collect(student, 100)).Number);
    }

    [Fact]
    public async Task Receipt_10000_gets_five_digits()
    {
        var student = await Student(("Tuition", 1000));
        On("2026-04-10");
        await Collect(student, 100);
        _pc.Execute("UPDATE number_series SET next_number = 9999 WHERE series = 'RECEIPT';");
        Assert.Equal("2026-27/9999", (await Collect(student, 100)).Number);
        Assert.Equal("2026-27/10000", (await Collect(student, 100)).Number);
    }

    // TEST-244
    [Fact]
    public async Task An_earlier_date_needs_a_principal_and_a_reason()
    {
        var student = await Student(("Tuition", 1000));
        Rules("DAILY", 10, 5);
        On("2026-04-25");
        var payment = Pay(student, 1000) with { On = Date("2026-04-14") };

        Assert.Equal(PrincipalApproval.NotPrincipal, (await Send(Accountant, payment)).Error!.Message);
        Assert.Equal(CollectFeeAction.NoDateReason, (await Send(Principal, payment)).Error!.Message);
        Assert.Equal(CollectFeeAction.DateAhead, (await TryPreview(payment with { On = Date("2026-04-26") })).Error!.Message);
        var shown = (await Preview(student, 1000)).Lines;
        Assert.Equal(CollectFeeAction.DateAhead, (await Save(Principal, new CollectFee(
            Guid.NewGuid(), payment with { On = Date("2026-04-26") }, shown, PaymentMode.Cash,
            DateApproval: new Approval(Principal, "Why")))).Error!.Message);

        // On 14 April there was no fine yet.
        var saved = await Send(Accountant, payment, date: new Approval(Head, "Paid at the gate"));
        Assert.Equal(0, saved.Value.Print.BalancePaise);
        Assert.Equal(1, Number($"SELECT count(*) FROM receipt WHERE id = {saved.Value.Id} AND receipt_date = '2026-04-14' AND override_by IS NULL AND created_at LIKE '2026-04-25%';"));
        Assert.Equal(1, Number($"SELECT count(*) FROM audit_log WHERE entity = 'receipt' AND entity_id = {saved.Value.Id} AND reason = 'Paid at the gate' AND json_extract(new_json, '$.dateApprovedBy') = 'Head';"));
        Assert.Empty((await Preview(student, 0)).Lines);
    }

    [Fact]
    public async Task A_closed_or_missing_financial_year_needs_the_same()
    {
        var student = await Student(("Tuition", 1000));
        await Dues(student, 500);
        On("2026-04-10");
        var march = Pay(student, 500) with { On = Date("2026-03-31") };
        var why = new Approval(Principal, "Old cash");
        _pc.Execute($"INSERT INTO academic_year (id, label, start_date, end_date, is_closed, created_at, created_by) VALUES (90, 'Before', '2025-04-01', '2026-03-31', 1, {By});");

        var saved = (await Send(Principal, march, date: why)).Value;
        Assert.Equal(("2025-26/0001", "2025-26", "Before"), (saved.Number, saved.Print.FinancialYear, saved.Print.AcademicYear));
        Assert.Equal(1, Number($"SELECT count(*) FROM receipt WHERE id = {saved.Id} AND academic_year_id = 90;"));

        // Today can be in a closed year as well.
        _pc.Execute("UPDATE financial_year SET is_closed = 1;");
        Assert.Equal(PrincipalApproval.NotPrincipal, (await Send(Accountant, Pay(student, 100))).Error!.Message);
        Assert.Equal(CollectFeeAction.ClosedYearReason, (await Send(Principal, Pay(student, 100))).Error!.Message);
        Assert.True((await Send(Accountant, Pay(student, 100), date: new Approval(Head, "Allowed"))).IsSuccess);
    }

    // TEST-244
    [Fact]
    public async Task The_GST_in_the_lines_adds_up_to_the_GST_of_the_fee()
    {
        await Save(Plan(1, "Tuition", 1000));
        await Rate(1800, 0);
        var student = await Admit("2026-04-01");
        On("2026-04-10");

        // 180 of 1,180. A cancelled receipt no longer counts.
        var ids = new List<long>();
        foreach (var rupees in new[] { 333, 333, 333, 514 })
        {
            ids.Add((await Collect(student, rupees)).Id);

            if (ids.Count == 1)
            {
                CancelReceipt(ids[0]);
            }
        }

        Assert.Equal(["51", "51", "78"], Rows($"SELECT gst_part_paise / 100 FROM receipt_line WHERE receipt_id IN ({string.Join(',', ids.Skip(1))}) ORDER BY id;"));
        Assert.Equal(180, Number($"SELECT sum(gst_part_paise) / 100 FROM receipt_line WHERE receipt_id IN ({string.Join(',', ids.Skip(1))});"));
    }

    [Fact]
    public async Task A_student_who_left_still_pays_old_dues()
    {
        var student = await Student(("Tuition", 1000));
        On("2026-05-20");
        _pc.Execute($"UPDATE student SET status = 'LEFT', left_on = '2026-05-20' WHERE id = {student};");
        _pc.Execute($"UPDATE enrolment SET left_on = '2026-05-20' WHERE student_id = {student};");

        Assert.EndsWith(" Q", (await Collect(student, 2000)).Print.Student.Class, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_bounce_charge_is_filled_in_priority_order_and_earns_no_fine()
    {
        var student = await Student(("Tuition", 1000));
        _pc.Execute($"INSERT INTO charge (student_id, fee_head_id, source, period_label, due_date, gross_paise, created_at, created_by) SELECT {student}, id, 'BOUNCE', 'Bounced', '2026-04-15', 20000, {By} FROM fee_head WHERE kind = 'BOUNCE_CHARGE';");
        Rules("DAILY", 10, 5);
        On("2026-04-30");

        var lines = (await Preview(student, 1350)).Lines;
        Assert.Equal([1000L, 150, 200], lines.Select(line => line.Amount.Paise / 100));
        Assert.Equal([false, true, false], lines.Select(line => line.IsLateFine));
    }

    // TEST-241
    [Fact]
    public async Task A_receipt_that_skips_the_fine_still_keeps_it()
    {
        var student = await Student(("Tuition", 1000));
        Rules("DAILY", 10, 5);
        On("2026-04-24");
        var saved = await Collect(student, 1000);
        Assert.Equal(90_00, saved.Print.BalancePaise);
        Assert.Single(saved.Print.Lines);

        // May is paid on time.
        On("2026-05-10");
        await Collect(student, 1090);
        CheckFine(paid: 90);

        void CheckFine(long paid) => Assert.Equal(paid, Number($"SELECT sum(l.amount_paise) / 100 FROM receipt_line l JOIN charge c ON c.id = l.charge_id WHERE c.student_id = {student} AND c.source = 'LATE_FINE';"));
    }

    // TEST-241
    [Fact]
    public async Task The_fine_of_the_payment_day_stays_owed_when_the_settings_change()
    {
        var student = await Student(("Tuition", 1000));
        Rules("DAILY", 10, 5);
        On("2026-04-24");
        await Collect(student, 1000);
        Rules("DAILY", 50, 0);
        On("2026-05-09");

        var fine = Assert.Single((await Preview(student, 0)).Lines);
        Assert.True(fine.IsLateFine);
        Assert.Equal(Rupees(90), fine.Owed);

        // A date paid on time gets no fine, neither then nor later.
        On("2026-05-10");
        await Collect(student, 1090);
        On("2026-06-09");
        Assert.Empty((await Preview(student, 0)).Lines);
        Assert.Equal(1, Number($"SELECT count(*) FROM charge WHERE student_id = {student} AND source = 'LATE_FINE';"));
    }

    // TEST-246
    [Fact]
    public async Task An_earlier_receipt_date_does_not_make_the_fine_smaller()
    {
        Start("2026-12-01");
        var student = await Student(("Tuition", 1000), ("Exam", 500));
        Rules("DAILY", 10, 5);
        On("2026-12-24");
        await Collect(student, 1000);
        On("2026-12-26");

        // The other fee was paid on the 20th, but the receipt is made later.
        var other = await Send(Principal, Pay(student, 500) with { On = Date("2026-12-20") }, date: new Approval(Principal, "Late slip"));
        Assert.Equal(90_00, other.Value.Print.BalancePaise);
        await Fine();
        Rules("DAILY", 70, 1);
        await Fine();
        Rules("NONE", 0, 0);
        await Fine();

        async Task Fine() => Assert.Equal(Rupees(90), Assert.Single((await Preview(student, 0)).Lines).Owed);
    }

    // TEST-222
    [Fact]
    public async Task A_wrong_clock_stops_payments_until_the_principal_confirms_the_date()
    {
        var student = await Student(("Tuition", 1000));
        _pc.Execute("INSERT INTO backup_log (kind, file_path, at, succeeded, user_id) VALUES ('MANUAL', 'x', '2027-04-10T06:00:00Z', 1, 1);");
        On("2027-04-10");
        Pay(student, "2026-04-10", 100);
        await Dues(student, 100);
        On("2026-04-20");

        var confirm = new ConfirmClockAction(_daily);
        Assert.Equal(StartupCheck.ClockWrong, (await Send(Accountant, Pay(student, 100))).Error!.Message);
        Assert.Equal(AppErrorKind.Permission, (await confirm.RunAsync(Accountant)).Error!.Kind);
        Assert.Equal(AppErrorKind.Permission, (await confirm.RunAsync(new CurrentUser(73, "Adi", Role.Admin))).Error!.Kind);
        Assert.Equal(StartupCheck.ClockWrong, (await Send(Accountant, Pay(student, 100))).Error!.Message);
        Assert.True(Start());

        Assert.True((await confirm.RunAsync(Head)).Value);
        Assert.Equal(1, Number("SELECT count(*) FROM audit_log WHERE entity = 'clock' AND action = 'CONFIRM' AND user_id = 72;"));
        Assert.False(Start());
        Assert.True((await Send(Accountant, Pay(student, 100))).IsSuccess);
        Assert.False((await confirm.RunAsync(Head)).Value);
        Assert.Equal(2, Number("SELECT count(*) FROM audit_log WHERE entity = 'clock';"));

        // One more day back is noticed again, by both checks.
        On("2026-04-19");
        Assert.True(Start());
        Assert.Equal(StartupCheck.ClockWrong, (await Send(Accountant, Pay(student, 100) with { Ahead = [] })).Error!.Message);

        bool Start() => new StartupCheck(_daily, _clock).Run(() => false).ClockLooksWrong;
    }

    [Theory]
    [InlineData("history")]
    [InlineData("receipt")]
    [InlineData("backup")]
    public async Task The_clock_is_compared_with_every_kind_of_record(string kind)
    {
        var student = await Student(("Tuition", 1000));
        On("2026-04-11");

        switch (kind)
        {
            case "history": await Dues(student, 100); break;
            case "receipt": Pay(student, "2026-04-10", 100); break;
            default: _pc.Execute("INSERT INTO backup_log (kind, file_path, at, succeeded, user_id) VALUES ('USB', 'x', '2026-04-11T06:00:00Z', 0, 1);"); break;
        }

        On("2026-04-10");
        Assert.True((await TryPreview(Pay(student, 100))).Value.ClockWrong);
        Assert.Equal(StartupCheck.ClockWrong, (await Send(Accountant, Pay(student, 100))).Error!.Message);
        On("2026-04-11");
        Assert.False((await TryPreview(Pay(student, 100))).Value.ClockWrong);
        Assert.True((await Send(Accountant, Pay(student, 100))).IsSuccess);
    }

    // BUG-157
    [Theory]
    [InlineData(300, false)]
    [InlineData(900, true)]
    public async Task A_discount_can_be_cancelled_after_part_or_cancelled_payments(long rupees, bool cancelReceipt)
    {
        var student = await Student(("Tuition", 1000));
        On("2026-04-02");
        var given = await Discount(student, 10);
        Assert.Equal(Rupees(100), given.Value.Given);
        On("2026-04-10");
        var receipt = await Collect(student, rupees);

        if (cancelReceipt)
        {
            CancelReceipt(receipt.Id);
        }

        On("2026-04-12");
        var discounts = new DiscountRepository(_pc.Database, _clock);
        var id = Number("SELECT max(id) FROM concession;");
        var cancelled = await new CancelDiscountAction(discounts).RunAsync(Principal, id, "Mistake");
        Assert.True(cancelled.IsSuccess, cancelled.Error?.Message);
        Assert.Equal(1000, Number($"SELECT net_paise / 100 FROM charge WHERE student_id = {student} AND due_date = '2026-04-10';"));
    }

    // BUG-157: here the only payment after the discount is on a cancelled receipt, and nothing is left to pay.
    [Fact]
    public async Task A_cancelled_receipt_does_not_keep_a_discount_in_place()
    {
        var student = await Student(("Tuition", 1000));
        On("2026-04-02");
        Assert.True((await Discount(student, 10)).IsSuccess);
        var first = Number("SELECT max(id) FROM concession;");
        On("2026-04-10");
        CancelReceipt((await Collect(student, 900)).Id);
        Assert.True((await Discount(student, 100)).IsSuccess);
        Assert.Empty((await Preview(student, 0)).Lines);

        var cancelled = await new CancelDiscountAction(new DiscountRepository(_pc.Database, _clock)).RunAsync(Principal, first, "Mistake");
        Assert.True(cancelled.IsSuccess, cancelled.Error?.Message);
        Assert.Equal(Rupees(100), (await Preview(student, 0)).Due);
    }

    private async Task<long> Student(params (string Type, long Rupees)[] fees)
    {
        await Save([.. fees.Select(fee => Plan(1, fee.Type, fee.Rupees))]);
        return await Admit("2026-04-01");
    }

    private Payment Pay(long student, long rupees) => new(student, Rupees(rupees), _clock.Today);

    private Task<Result<PaymentPreview>> TryPreview(Payment payment) => new PreviewPaymentAction(_receipts).RunAsync(Accountant, payment);

    private async Task<PaymentPreview> Preview(long student, long rupees)
    {
        var preview = await TryPreview(Pay(student, rupees));
        Assert.True(preview.IsSuccess, preview.Error?.Message);
        return preview.Value;
    }

    private async Task<CollectFee> Fee(Payment payment, PaymentMode mode = PaymentMode.Cash)
    {
        var preview = await TryPreview(payment);
        Assert.True(preview.IsSuccess, preview.Error?.Message);
        return new CollectFee(Guid.NewGuid(), payment, preview.Value.Lines, mode);
    }

    private Task<Result<SavedReceipt>> Save(CurrentUser user, CollectFee fee) => new CollectFeeAction(_receipts).RunAsync(user, fee);

    private async Task<Result<SavedReceipt>> Send(CurrentUser user, Payment payment, Approval? split = null, Approval? date = null) =>
        await Save(user, await Fee(payment) with { SplitApproval = split, DateApproval = date });

    private async Task<SavedReceipt> Collect(long student, long rupees, PaymentMode mode = PaymentMode.Cash, string? reference = null)
    {
        var saved = await Save(Accountant, await Fee(Pay(student, rupees), mode) with { Reference = reference });
        Assert.True(saved.IsSuccess, saved.Error?.Message);
        Assert.Equal(rupees * 100, Number($"SELECT sum(amount_paise) FROM receipt_line WHERE receipt_id = {saved.Value.Id};"));
        return saved.Value;
    }

    private Task<Result<DiscountResult>> Discount(long student, int percent) =>
        new AddDiscountAction(new DiscountRepository(_pc.Database, _clock)).RunAsync(
            Principal, new NewDiscount(student, Type("Tuition"), percent * 100, null, Date("2026-04-01"), Date("2026-04-30"), "Help"));

    private void CancelReceipt(long id) => _pc.Execute($"UPDATE receipt SET status = 'CANCELLED', status_reason = 'Mistake', status_at = '2026-04-10T09:00:00Z', status_by = 1 WHERE id = {id};");

    private void Rules(string type, long rupees, int grace) => _pc.Execute($"UPDATE app_setting SET value = CASE key WHEN 'fees.fine_type' THEN '{type}' WHEN 'fees.fine_amount_paise' THEN '{rupees * 100}' WHEN 'fees.fine_grace_days' THEN '{grace}' ELSE '0' END WHERE key LIKE 'fees.fine_%';");

    private static List<long> Amounts(PaymentPreview preview) => [.. preview.Lines.Select(line => line.Amount.Paise / Money.PaisePerRupee)];

    private static Money Rupees(long rupees) => Money.FromRupees(rupees);
}
