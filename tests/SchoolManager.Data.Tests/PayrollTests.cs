using SchoolManager.Application.Common;
using SchoolManager.Application.DailyBook;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Reports;
using SchoolManager.Application.Security;
using SchoolManager.Data.Repositories;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Payroll;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TEST-182 and TEST-183, and the acceptance criteria and edge cases of TASK-076 (RULE-39, DEC-120).</summary>
public sealed class PayrollTests : IDisposable
{
    // February 2027 has 28 days and 1 February is a Monday. The school's clock says 10 March.
    private const int Year = 2027;
    private const int Feb = 2;

    private readonly LoginSchool _school = new();
    private readonly PayrollRepository _store;

    public PayrollTests() => _store = new PayrollRepository(_school.Database(), _school.Clock);

    public void Dispose() => _school.Dispose();

    private CurrentUser Who(string username)
    {
        var row = _school.Data.Run(unit => Result.Success(unit.Users.List())).Value.Single(user => user.Username == username);
        return new CurrentUser(row.Id, row.DisplayName, row.Role);
    }

    private async Task<long> Staff(string name, DateOnly? joined = null)
    {
        var added = await new AddStaffAction(_school.Data, _school.Clock).RunAsync(
            Who("principal"), new StaffDetails(name, null, "Teacher", null, null, null, joined ?? new DateOnly(2026, 4, 1)));
        Assert.True(added.IsSuccess, added.Error?.Message);
        return added.Value;
    }

    // A Basic of this much a month from this day, and nothing else.
    private void Salary(long staff, long rupees, DateOnly? from = null)
    {
        _school.Execute(
            $"INSERT INTO staff_salary (staff_id, from_date, created_at, created_by) VALUES ({staff}, '{from ?? new DateOnly(2026, 4, 1):yyyy-MM-dd}', '2026-04-01T00:00:00Z', 1);");
        _school.Execute(
            $"""
            INSERT INTO staff_salary_line (staff_salary_id, component_id, amount_paise)
            VALUES ((SELECT max(id) FROM staff_salary), (SELECT id FROM salary_component WHERE is_basic = 1), {rupees * 100});
            """);
    }

    private void Days(long staff, DateOnly from, DateOnly to, string status = "PRESENT", bool final = true)
    {
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            _school.Execute(
                $"""
                INSERT INTO daily_staff_attendance (staff_id, attendance_date, status, source, is_final, created_at, created_by)
                VALUES ({staff}, '{day:yyyy-MM-dd}', '{status}', 'MANUAL', {(final ? 1 : 0)}, '2027-03-01T00:00:00Z', 1)
                ON CONFLICT (staff_id, attendance_date) DO UPDATE SET status = excluded.status, is_final = excluded.is_final;
                """);
        }
    }

    private static DateOnly Feb1 => new(Year, Feb, 1);

    private static DateOnly Feb28 => new(Year, Feb, 28);

    private Task<Result<bool>> Prepare(string by = "accountant", int month = Feb) =>
        new PreparePayrollRunAction(_store, _school.Clock).RunAsync(Who(by), Year, month);

    private Task<Result<bool>> Finalise(string by = "principal", int month = Feb) =>
        new FinalisePayrollRunAction(_store, _school.Clock).RunAsync(Who(by), Year, month);

    private async Task<PayrollView> View(int month = Feb, string by = "principal")
    {
        var read = await new ReadPayrollAction(_store, _school.Clock).RunAsync(Who(by), Year, month);
        Assert.True(read.IsSuccess, read.Error?.Message);
        return read.Value!;
    }

    private long Count(string sql) => _school.Read<long>(sql);

    // TEST-182: the accountant prepares, only the principal finalises.
    [Fact]
    public async Task The_accountant_prepares_and_only_the_principal_finalises()
    {
        var asha = await Staff("Asha Rao");
        Salary(asha, 28000);
        Days(asha, Feb1, Feb28);

        Assert.True((await Prepare()).IsSuccess);
        var draft = await View();
        Assert.Equal(RunStatus.Draft, draft.Status);
        var slip = Assert.Single(draft.Payslips);
        Assert.Equal(new Money(2_800_000), slip.Net);
        Assert.Equal(string.Empty, slip.Number);
        Assert.Equal(0, Count("SELECT count(*) FROM number_series WHERE series = 'PAYSLIP';"));

        Assert.False((await Prepare("admin")).IsSuccess);
        Assert.False((await Finalise("accountant")).IsSuccess);
        Assert.False((await Finalise("admin")).IsSuccess);
        Assert.Equal(RunStatus.Draft, (await View()).Status);
        Assert.Equal(0, Count("SELECT count(*) FROM payslip WHERE payslip_no IS NOT NULL;"));

        Assert.True((await Finalise()).IsSuccess);
        var final = await View();
        Assert.Equal(RunStatus.Final, final.Status);
        Assert.Matches(@"^2026-27/P-\d+$", final.Payslips.Single().Number);
        Assert.Equal(1, Count("SELECT count(*) FROM payslip WHERE print_snapshot_json IS NOT NULL;"));
        Assert.Equal(1, Count("SELECT count(*) FROM audit_log WHERE entity = 'payroll_run' AND action = 'PREPARE';"));
        Assert.Equal(1, Count("SELECT count(*) FROM audit_log WHERE entity = 'payroll_run' AND action = 'FINALISE';"));
    }

    // TEST-183: days that are not final stop the run, and the people with a day that has no row are listed too.
    [Fact]
    public async Task Days_that_are_not_final_or_have_no_row_block_the_run_and_are_listed()
    {
        var asha = await Staff("Asha Rao");
        var noShift = await Staff("Bina Shah");
        Salary(asha, 28000);
        Salary(noShift, 20000);
        Days(asha, Feb1, Feb28);
        Days(asha, new DateOnly(Year, Feb, 5), new DateOnly(Year, Feb, 7), final: false);

        var refused = await Prepare();
        Assert.False(refused.IsSuccess);
        Assert.Equal(
            "31 days are not finalised for 2 staff. Finalise them in Staff attendance first.", refused.Error!.Message);

        var blocked = (await View()).Blocked;
        Assert.Equal(["Asha Rao", "Bina Shah"], blocked.Select(one => one.Name));
        Assert.Equal(3, blocked[0].Days.Count);
        Assert.Equal(28, blocked[1].Days.Count);
        Assert.Equal(RunStatus.None, (await View()).Status);
        Assert.Equal(0, Count("SELECT count(*) FROM payroll_run;"));
    }

    [Fact]
    public async Task Days_before_joining_after_leaving_and_between_leaving_and_coming_back_are_never_listed()
    {
        var joiner = await Staff("Chitra Joshi", new DateOnly(Year, Feb, 16));
        var leaver = await Staff("Deepak Nair");
        var returner = await Staff("Esha Kapoor");
        Salary(joiner, 14000, new DateOnly(Year, Feb, 16));
        Salary(leaver, 14000);
        Salary(returner, 14000);

        // The joiner has rows from the 16th, the leaver up to the 10th, and the returner up to the 8th and from the 20th.
        Days(joiner, new DateOnly(Year, Feb, 16), Feb28);
        Days(leaver, Feb1, new DateOnly(Year, Feb, 10));
        Days(returner, Feb1, new DateOnly(Year, Feb, 8));
        Days(returner, new DateOnly(Year, Feb, 20), Feb28);

        Assert.True((await new MarkStaffLeftAction(_school.Data, _school.Clock).RunAsync(
            Who("principal"), leaver, Version(leaver), new DateOnly(Year, Feb, 10), "Moved away", false)).IsSuccess);
        _school.Clock.UtcNow = new(Year, Feb, 9, 9, 0, 0, TimeSpan.Zero);
        Assert.True((await new MarkStaffLeftAction(_school.Data, _school.Clock).RunAsync(
            Who("principal"), returner, Version(returner), new DateOnly(Year, Feb, 8), "Away", false)).IsSuccess);
        _school.Clock.UtcNow = new(Year, Feb, 20, 9, 0, 0, TimeSpan.Zero);
        Assert.True((await new RejoinStaffAction(_school.Data, _school.Clock).RunAsync(
            Who("principal"), returner, Version(returner), new DateOnly(Year, Feb, 20))).IsSuccess);
        _school.Clock.UtcNow = new(Year, 3, 10, 9, 0, 0, TimeSpan.Zero);
        Days(returner, new DateOnly(Year, Feb, 20), Feb28);

        var view = await View();
        Assert.Empty(view.Blocked);

        Assert.True((await Prepare()).IsSuccess);
        var slips = (await View()).Payslips.ToDictionary(row => row.Name);
        Assert.Equal(3, slips.Count);

        // 13 days of 28, 10 days of 28, and 8 + 9 days of 28, never more than the days at the school.
        Assert.Equal(new Money(Money13(14000, 13)), slips["Chitra Joshi"].Net);
        Assert.Equal(new Money(Money13(14000, 10)), slips["Deepak Nair"].Net);
        Assert.Equal(new Money(Money13(14000, 17)), slips["Esha Kapoor"].Net);
    }

    private long Version(long staff) => _school.Data.Run(unit => Result.Success(unit.Staff.Get(staff)!)).Value.Version;

    private static long Money13(long rupees, int days) => rupees * 100 * days / 28;

    [Fact]
    public async Task A_person_with_no_salary_is_named_and_does_not_block_the_run()
    {
        var asha = await Staff("Asha Rao");
        await Staff("Farid Khan");
        Salary(asha, 28000);
        Days(asha, Feb1, Feb28);

        Assert.True((await Prepare()).IsSuccess);
        var view = await View();
        Assert.Single(view.Payslips);
        Assert.Single(view.NoSalary);
        Assert.Contains("Farid Khan", view.NoSalary[0]);
    }

    [Fact]
    public async Task Deductions_larger_than_the_earnings_stop_the_run_with_the_name()
    {
        var asha = await Staff("Asha Rao");
        Salary(asha, 1000);
        _school.Execute(
            $"""
            INSERT INTO staff_salary_line (staff_salary_id, component_id, amount_paise)
            VALUES ((SELECT max(id) FROM staff_salary), (SELECT id FROM salary_component WHERE kind = 'DEDUCTION' LIMIT 1), 500000);
            """);
        Days(asha, Feb1, Feb28);

        var refused = await Prepare();
        Assert.False(refused.IsSuccess);
        Assert.Contains("Asha Rao", refused.Error!.Message);
        Assert.Equal(0, Count("SELECT count(*) FROM payroll_run;"));
    }

    [Fact]
    public async Task A_final_run_cannot_change_and_a_correction_goes_in_the_next_month_with_a_named_line()
    {
        var asha = await Staff("Asha Rao");
        Salary(asha, 28000);
        Days(asha, Feb1, Feb28);
        Assert.True((await Prepare()).IsSuccess);
        Assert.True((await Finalise()).IsSuccess);
        var slipId = (await View()).Payslips.Single().Id;
        var corrections = new AddPayslipCorrectionAction(_store);

        Assert.Equal(PayrollRules.RunIsFinal, (await Prepare()).Error!.Message);
        Assert.Equal(PayrollRules.RunIsFinal, (await corrections.RunAsync(Who("accountant"), slipId, "Short pay", PartKind.Earning, new Money(50_000))).Error!.Message);
        Assert.Equal(PayrollRules.RunIsFinal, (await Finalise()).Error!.Message);

        // The next month has the correction, and the old month is as it was.
        _school.Clock.UtcNow = new(Year, 4, 2, 9, 0, 0, TimeSpan.Zero);
        Days(asha, new DateOnly(Year, 3, 1), new DateOnly(Year, 3, 31));
        Assert.True((await Prepare(month: 3)).IsSuccess);
        var march = await View(3);
        var marchSlip = march.Payslips.Single();
        Assert.True((await corrections.RunAsync(
            Who("accountant"), marchSlip.Id, "  February pay was short  ", PartKind.Earning, new Money(50_000))).IsSuccess);

        // Preparing again keeps the line that was added by hand.
        Assert.True((await Prepare(month: 3)).IsSuccess);
        Assert.True((await Finalise(month: 3)).IsSuccess);
        var done = (await View(3)).Payslips.Single();
        Assert.Equal(new Money(2_850_000), done.Net);
        Assert.Contains(done.Lines, line => line.IsCorrection && line.Name == "February pay was short" && line.Amount == new Money(50_000));
        Assert.Equal(new Money(2_800_000), (await View()).Payslips.Single().Net);
    }

    [Fact]
    public async Task A_correction_cannot_take_the_net_pay_below_zero_and_needs_a_name()
    {
        var asha = await Staff("Asha Rao");
        Salary(asha, 1000);
        Days(asha, Feb1, Feb28);
        Assert.True((await Prepare()).IsSuccess);
        var slipId = (await View()).Payslips.Single().Id;
        var corrections = new AddPayslipCorrectionAction(_store);

        Assert.Equal(PayrollRules.NegativeNet, (await corrections.RunAsync(Who("accountant"), slipId, "Over paid", PartKind.Deduction, new Money(200_000))).Error!.Message);
        Assert.Equal(PayrollRules.NoName, (await corrections.RunAsync(Who("accountant"), slipId, "  ", PartKind.Earning, new Money(100))).Error!.Message);
        Assert.Equal(PayrollRules.NoAmount, (await corrections.RunAsync(Who("accountant"), slipId, "x", PartKind.Earning, Money.Zero)).Error!.Message);
        Assert.False((await corrections.RunAsync(Who("admin"), slipId, "Over paid", PartKind.Deduction, new Money(100))).IsSuccess);
    }

    [Fact]
    public async Task A_day_changed_after_preparing_stops_the_finalising()
    {
        var asha = await Staff("Asha Rao");
        Salary(asha, 28000);
        Days(asha, Feb1, Feb28);
        Assert.True((await Prepare()).IsSuccess);

        Days(asha, new DateOnly(Year, Feb, 3), new DateOnly(Year, Feb, 3), "ABSENT");
        var refused = await Finalise();

        Assert.Equal(PayrollRules.Changed, refused.Error!.Message);
        Assert.Equal(RunStatus.Draft, (await View()).Status);
        Assert.Equal(0, Count("SELECT count(*) FROM payslip WHERE payslip_no IS NOT NULL;"));

        Assert.True((await Prepare()).IsSuccess);
        Assert.True((await Finalise()).IsSuccess);
    }

    [Fact]
    public async Task Stopping_while_finalising_leaves_the_run_as_it_was_and_no_number_is_used()
    {
        var asha = await Staff("Asha Rao");
        var bina = await Staff("Bina Shah");
        Salary(asha, 28000);
        Salary(bina, 20000);
        Days(asha, Feb1, Feb28);
        Days(bina, Feb1, Feb28);
        Assert.True((await Prepare()).IsSuccess);

        // The second payslip cannot be numbered.
        _school.Execute(
            $"CREATE TRIGGER stop_second BEFORE UPDATE OF payslip_no ON payslip WHEN NEW.staff_id = {bina} BEGIN SELECT RAISE(ABORT, 'stopped'); END;");

        // The stop is a failure of the data file. Nothing that was done before it stays.
        await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() => Finalise());
        Assert.Equal(RunStatus.Draft, (await View()).Status);
        Assert.Equal(0, Count("SELECT count(*) FROM payslip WHERE payslip_no IS NOT NULL OR print_snapshot_json IS NOT NULL;"));
        Assert.Equal(0, Count("SELECT count(*) FROM number_series WHERE series = 'PAYSLIP' AND next_number > 1;"));

        _school.Execute("DROP TRIGGER stop_second;");
        Assert.True((await Finalise()).IsSuccess);
        Assert.Equal(["2026-27/P-0001", "2026-27/P-0002"], (await View()).Payslips.Select(row => row.Number));
    }

    [Fact]
    public async Task An_advance_is_taken_back_by_the_monthly_amount_and_the_rest_is_carried_forward()
    {
        var asha = await Staff("Asha Rao");
        Salary(asha, 28000);
        Days(asha, Feb1, Feb28);
        _school.Execute(
            $"""
            INSERT INTO staff_advance (staff_id, advance_date, amount_paise, monthly_recovery_paise, mode, approved_by, created_at, created_by)
            VALUES ({asha}, '2027-01-15', 1000000, 400000, 'CASH', 1, '2027-01-15T00:00:00Z', 1);
            """);

        // Working the draft out twice takes the money back only once.
        Assert.True((await Prepare()).IsSuccess);
        Assert.True((await Prepare()).IsSuccess);
        var draft = (await View()).Payslips.Single();
        Assert.Equal(new Money(400_000), draft.Advance);
        Assert.Equal(new Money(2_400_000), draft.Net);
        Assert.True((await Finalise()).IsSuccess);

        var report = await _store.AdvancesAsync();
        var row = Assert.Single(report);
        Assert.Equal(new Money(400_000), row.Recovered);
        Assert.Equal(new Money(600_000), row.Left);
    }

    [Fact]
    public async Task Cash_salary_goes_into_the_daily_book_on_the_day_it_is_paid_and_other_ways_do_not()
    {
        var asha = await Staff("Asha Rao");
        var bina = await Staff("Bina Shah");
        Salary(asha, 28000);
        Salary(bina, 20000);
        Days(asha, Feb1, Feb28);
        Days(bina, Feb1, Feb28);
        var pay = new MarkPayslipPaidAction(_store, _school.Clock);

        Assert.True((await Prepare()).IsSuccess);
        var early = (await View()).Payslips[0].Id;
        Assert.Equal(PayrollRules.NotFinal, (await pay.RunAsync(Who("accountant"), early, new DateOnly(Year, 3, 9), PaymentMode.Cash, null)).Error!.Message);
        Assert.True((await Finalise()).IsSuccess);
        var slips = (await View()).Payslips;
        var cash = slips[0];
        var upi = slips[1];

        Assert.Equal(PayrollRules.FuturePayDate, (await pay.RunAsync(Who("accountant"), cash.Id, new DateOnly(Year, 3, 11), PaymentMode.Cash, null)).Error!.Message);
        Assert.Equal(PayrollRules.WrongMode, (await pay.RunAsync(Who("accountant"), cash.Id, new DateOnly(Year, 3, 9), PaymentMode.Card, null)).Error!.Message);
        Assert.False((await pay.RunAsync(Who("admin"), cash.Id, new DateOnly(Year, 3, 9), PaymentMode.Cash, null)).IsSuccess);

        Assert.True((await pay.RunAsync(Who("accountant"), cash.Id, new DateOnly(Year, 3, 9), PaymentMode.Cash, null)).IsSuccess);
        Assert.True((await pay.RunAsync(Who("accountant"), upi.Id, new DateOnly(Year, 3, 9), PaymentMode.Upi, "  UTR 123 ")).IsSuccess);
        Assert.Equal(PayrollRules.AlreadyPaid, (await pay.RunAsync(Who("accountant"), cash.Id, new DateOnly(Year, 3, 9), PaymentMode.Cash, null)).Error!.Message);

        Assert.Equal(1, Count("SELECT count(*) FROM expense WHERE mode = 'CASH' AND expense_date = '2027-03-09' AND paid_to = 'Asha Rao';"));
        Assert.Equal(cash.Net.Paise, Count("SELECT amount_paise FROM expense WHERE paid_to = 'Asha Rao';"));

        // Every way of paying is in the daily book on its own paid-out line (RULE-30), with the reference kept.
        Assert.Equal(1, Count("SELECT count(*) FROM expense WHERE paid_to = 'Bina Shah' AND mode = 'UPI' AND reference = 'UTR 123' AND expense_date = '2027-03-09';"));
        Assert.Equal(2, Count("SELECT count(*) FROM expense e JOIN expense_category c ON c.id = e.category_id WHERE c.name = 'Salaries';"));
        Assert.Equal(
            1,
            Count("SELECT count(*) FROM payslip p JOIN expense e ON e.voucher_no = p.paid_reference WHERE p.id = " + cash.Id + ";"));
        var after = (await View()).Payslips;
        Assert.All(after, row => Assert.True(row.IsPaid));
        Assert.Equal("UTR 123", after[1].PaidReference);
    }

    [Fact]
    public async Task A_cash_salary_is_refused_when_the_cash_of_that_day_is_already_counted()
    {
        var asha = await Staff("Asha Rao");
        Salary(asha, 28000);
        Days(asha, Feb1, Feb28);
        Assert.True((await Prepare()).IsSuccess);
        Assert.True((await Finalise()).IsSuccess);
        var slip = (await View()).Payslips.Single();
        _school.Execute(
            """
            INSERT INTO cash_day (business_date, opening_paise, expected_paise, counted_paise, closed_at, closed_by)
            VALUES ('2027-03-09', 0, 0, 0, '2027-03-09T10:00:00Z', 1);
            """);

        var refused = await new MarkPayslipPaidAction(_store, _school.Clock)
            .RunAsync(Who("accountant"), slip.Id, new DateOnly(Year, 3, 9), PaymentMode.Cash, null);

        Assert.Equal(PayrollRules.CashClosed, refused.Error!.Message);
        Assert.Equal(0, Count("SELECT count(*) FROM expense;"));
        Assert.False((await View()).Payslips.Single().IsPaid);
    }

    [Fact]
    public async Task The_staff_reports_show_the_final_runs_and_the_advances_for_those_who_may_export_salaries()
    {
        var asha = await Staff("Asha Rao");
        Salary(asha, 28000);
        Days(asha, Feb1, Feb28);
        _school.Execute(
            $"""
            INSERT INTO staff_advance (staff_id, advance_date, amount_paise, monthly_recovery_paise, mode, approved_by, created_at, created_by)
            VALUES ({asha}, '2027-01-15', 1000000, 400000, 'CASH', 1, '2027-01-15T00:00:00Z', 1);
            """);
        var reports = new PayrollReportsAction(new ReportRepository(_school.Database(), _school.Clock), _store);
        var period = new ReportPeriod(new DateOnly(2027, 1, 1), Feb28);

        Assert.Empty((await reports.RunAsync(Who("accountant"), new ReportRequest(ReportKind.SalaryRegister, period))).Value!.Rows);
        Assert.True((await Prepare()).IsSuccess);
        Assert.True((await Finalise()).IsSuccess);

        var register = (await reports.RunAsync(Who("accountant"), new ReportRequest(ReportKind.SalaryRegister, period))).Value!;
        var row = Assert.Single(register.Rows);
        Assert.Equal("February 2027", row.Cells[0]);
        Assert.Equal(new Money(2_400_000), row.Cells[7]);

        var advances = (await reports.RunAsync(Who("principal"), new ReportRequest(ReportKind.Advances, period))).Value!;
        var advance = Assert.Single(advances.Rows).Cells;
        Assert.Equal(new Money(400_000), advance[5]);
        Assert.Equal(new Money(600_000), advance[6]);

        Assert.False((await reports.RunAsync(Who("admin"), new ReportRequest(ReportKind.Advances, period))).IsSuccess);
    }

    [Fact]
    public async Task The_staff_tab_and_the_reports_read_only_what_is_final()
    {
        var asha = await Staff("Asha Rao");
        Salary(asha, 28000);
        Days(asha, Feb1, Feb28);
        Assert.True((await Prepare()).IsSuccess);

        Assert.Empty(_store.Register(Feb1, Feb28).Value!);
        var tab = await new ReadStaffPayslipsAction(_store).RunAsync(Who("accountant"), asha);
        Assert.False(Assert.Single(tab.Value!).IsFinal);
        Assert.False((await new ReadStaffPayslipsAction(_store).RunAsync(Who("reception"), asha)).IsSuccess);

        Assert.True((await Finalise()).IsSuccess);
        var register = Assert.Single(_store.Register(Feb1, Feb28).Value!);
        Assert.Equal("Asha Rao", register.Name);
        Assert.Equal(new Money(2_800_000), register.Net);
        Assert.True(Assert.Single((await new ReadStaffPayslipsAction(_store).RunAsync(Who("principal"), asha)).Value!).IsFinal);

        var prints = (await new ReadPayslipPrintAction(_store).RunAsync(Who("accountant"), Year, Feb)).Value!;
        var print = Assert.Single(prints);
        Assert.Equal("Asha Rao", print.Snapshot.Name);
        Assert.Equal(new Money(2_800_000), print.Snapshot.Net);
        Assert.False((await new ReadPayslipPrintAction(_store).RunAsync(Who("admin"), Year, Feb)).IsSuccess);
    }

    private void Advance(long staff, string day, long amount, long monthly) =>
        _school.Execute(
            $"""
            INSERT INTO staff_advance (staff_id, advance_date, amount_paise, monthly_recovery_paise, mode, approved_by, created_at, created_by)
            VALUES ({staff}, '{day}', {amount}, {monthly}, 'CASH', 1, '{day}T00:00:00Z', 1);
            """);

    // BUG-591: months made final out of order take an advance back once only.
    [Fact]
    public async Task An_advance_is_never_taken_back_twice_when_months_are_made_final_out_of_order()
    {
        var asha = await Staff("Asha Rao");
        Salary(asha, 28000);
        Days(asha, new DateOnly(Year, 1, 1), Feb28);
        Advance(asha, "2027-01-05", 500_000, 500_000);

        Assert.True((await Prepare()).IsSuccess);
        Assert.True((await Finalise()).IsSuccess);
        Assert.Equal(new Money(500_000), (await View()).Payslips.Single().Advance);

        Assert.True((await Prepare(month: 1)).IsSuccess);
        Assert.Equal(Money.Zero, (await View(1)).Payslips.Single().Advance);
        Assert.True((await Finalise(month: 1)).IsSuccess);

        var row = Assert.Single(await _store.AdvancesAsync());
        Assert.Equal(new Money(500_000), row.Recovered);
        Assert.Equal(Money.Zero, row.Left);
    }

    // BUG-591: a month prepared before another is made final no longer matches, so it must be worked out again.
    [Fact]
    public async Task A_draft_prepared_before_another_month_was_made_final_is_refused()
    {
        var asha = await Staff("Asha Rao");
        Salary(asha, 28000);
        Days(asha, new DateOnly(Year, 1, 1), Feb28);
        Advance(asha, "2027-01-05", 500_000, 500_000);
        Assert.True((await Prepare(month: 1)).IsSuccess);
        Assert.True((await Prepare()).IsSuccess);
        Assert.True((await Finalise()).IsSuccess);

        Assert.Equal(PayrollRules.Changed, (await Finalise(month: 1)).Error!.Message);
        Assert.True((await Prepare(month: 1)).IsSuccess);
        Assert.True((await Finalise(month: 1)).IsSuccess);
        Assert.Equal(new Money(500_000), Assert.Single(await _store.AdvancesAsync()).Recovered);
    }

    // BUG-593: an advance that was cancelled and given again after preparing stops the finalising.
    [Fact]
    public async Task An_advance_changed_after_preparing_stops_the_finalising()
    {
        var asha = await Staff("Asha Rao");
        Salary(asha, 28000);
        Days(asha, Feb1, Feb28);
        Advance(asha, "2027-01-15", 5_000_000, 100_000);
        Assert.True((await Prepare()).IsSuccess);

        _school.Execute("UPDATE staff_advance SET cancelled_at = '2027-03-01T00:00:00Z', cancel_reason = 'Typed wrong';");
        Advance(asha, "2027-01-15", 500_000, 100_000);

        Assert.Equal(PayrollRules.Changed, (await Finalise()).Error!.Message);
        Assert.True((await Prepare()).IsSuccess);
        Assert.True((await Finalise()).IsSuccess);

        var rows = await _store.AdvancesAsync();
        Assert.Equal(Money.Zero, rows.Single(one => one.IsCancelled).Recovered);
        Assert.Equal(new Money(100_000), rows.Single(one => !one.IsCancelled).Recovered);
    }

    // BUG-603: a line added by hand takes less money back for an advance instead of being refused.
    [Fact]
    public async Task A_correction_that_takes_money_off_makes_the_advance_take_less()
    {
        var asha = await Staff("Asha Rao");
        Salary(asha, 5000);
        Days(asha, Feb1, Feb28);
        Advance(asha, "2027-01-15", 600_000, 600_000);
        Assert.True((await Prepare()).IsSuccess);
        var slip = (await View()).Payslips.Single();
        Assert.Equal(Money.Zero, slip.Net);
        Assert.Equal(new Money(500_000), slip.Advance);

        var added = await new AddPayslipCorrectionAction(_store).RunAsync(
            Who("accountant"), slip.Id, "Over paid in January", PartKind.Deduction, new Money(50_000));
        Assert.True(added.IsSuccess, added.Error?.Message);
        Assert.Equal(1, Count("SELECT count(*) FROM audit_log WHERE entity = 'payslip_line' AND action = 'ADD' AND json_extract(new_json, '$.staffName') = 'Asha Rao';"));
        var after = (await View()).Payslips.Single();
        Assert.Equal(Money.Zero, after.Net);
        Assert.Equal(new Money(450_000), after.Advance);

        // More than the advance can give is still refused.
        Assert.Equal(
            PayrollRules.NegativeNet,
            (await new AddPayslipCorrectionAction(_store).RunAsync(Who("accountant"), slip.Id, "Too much", PartKind.Deduction, new Money(500_000))).Error!.Message);

        Assert.True((await Finalise()).IsSuccess);
        var row = Assert.Single(await _store.AdvancesAsync());
        Assert.Equal(new Money(450_000), row.Recovered);
        Assert.Equal(new Money(150_000), row.Left);
    }

    // BUG-595: a payment marked by mistake is taken back by the principal, with the cash entry, and the daily book cannot do it alone.
    [Fact]
    public async Task A_wrong_payment_is_taken_back_with_a_reason_and_the_cash_entry_goes_with_it()
    {
        var asha = await Staff("Asha Rao");
        Salary(asha, 28000);
        Days(asha, Feb1, Feb28);
        Assert.True((await Prepare()).IsSuccess);
        Assert.True((await Finalise()).IsSuccess);
        var slip = (await View()).Payslips.Single();
        var pay = new MarkPayslipPaidAction(_store, _school.Clock);
        var undo = new UndoPayslipPaymentAction(_store);

        Assert.StartsWith("That date is too long ago", (await pay.RunAsync(Who("accountant"), slip.Id, new DateOnly(2007, 1, 2), PaymentMode.Cash, null)).Error!.Message);
        Assert.Equal(0, Count("SELECT count(*) FROM expense;"));
        Assert.Equal(PayrollRules.NotPaid, (await undo.RunAsync(Who("principal"), slip.Id, "Wrong person")).Error!.Message);

        Assert.True((await pay.RunAsync(Who("accountant"), slip.Id, new DateOnly(Year, 3, 9), PaymentMode.Cash, null)).IsSuccess);
        var expense = Count("SELECT id FROM expense;");
        var book = new CancelExpenseAction(new DailyBookRepository(_school.Database(), _school.Clock));
        Assert.Equal(DailyBookRules.SalaryEntry, (await book.RunAsync(Who("principal"), expense, "Wrong")).Error!.Message);

        Assert.False((await undo.RunAsync(Who("accountant"), slip.Id, "Paid by bank")).IsSuccess);
        Assert.False((await undo.RunAsync(Who("admin"), slip.Id, "Paid by bank")).IsSuccess);
        Assert.Equal(PayrollRules.NoReason, (await undo.RunAsync(Who("principal"), slip.Id, "  ")).Error!.Message);
        Assert.True((await undo.RunAsync(Who("principal"), slip.Id, "Paid by bank")).IsSuccess);

        Assert.False((await View()).Payslips.Single().IsPaid);
        Assert.Equal(1, Count("SELECT count(*) FROM expense WHERE cancelled_at IS NOT NULL AND cancel_reason = 'Paid by bank';"));
        Assert.Equal(1, Count("SELECT count(*) FROM audit_log WHERE entity = 'payslip' AND action = 'UNPAY';"));

        // It can now be marked again the right way.
        Assert.True((await pay.RunAsync(Who("accountant"), slip.Id, new DateOnly(Year, 3, 9), PaymentMode.Bank, "NEFT 1")).IsSuccess);
        Assert.Equal(1, Count("SELECT count(*) FROM expense WHERE cancelled_at IS NULL AND mode = 'BANK' AND reference = 'NEFT 1';"));
        Assert.Equal(PaymentMode.Bank, (await View()).Payslips.Single().PaidMode);

        // A bank payment is also taken back from the payslip only, and a cheque counts as bank.
        var bankExpense = Count("SELECT id FROM expense WHERE cancelled_at IS NULL;");
        Assert.Equal(DailyBookRules.SalaryEntry, (await book.RunAsync(Who("principal"), bankExpense, "Wrong")).Error!.Message);
        Assert.True((await undo.RunAsync(Who("principal"), slip.Id, "Cheque instead")).IsSuccess);
        Assert.True((await pay.RunAsync(Who("accountant"), slip.Id, new DateOnly(Year, 3, 9), PaymentMode.Cheque, "Chq 7")).IsSuccess);
        Assert.Equal(1, Count("SELECT count(*) FROM expense WHERE cancelled_at IS NULL AND mode = 'BANK' AND reference = 'Chq 7';"));
    }

    // BUG-623: a payment taken back and made again, then taken back again, leaves nothing in the daily book.
    [Fact]
    public async Task A_payment_taken_back_twice_leaves_no_entry_in_the_daily_book_and_a_counted_day_stops_it()
    {
        var asha = await Staff("Asha Rao");
        Salary(asha, 28000);
        Days(asha, Feb1, Feb28);
        Assert.True((await Prepare()).IsSuccess);
        Assert.True((await Finalise()).IsSuccess);
        var slip = (await View()).Payslips.Single();
        var pay = new MarkPayslipPaidAction(_store, _school.Clock);
        var undo = new UndoPayslipPaymentAction(_store);

        foreach (var round in new[] { "one", "two", "three" })
        {
            Assert.True((await pay.RunAsync(Who("accountant"), slip.Id, new DateOnly(Year, 3, 9), PaymentMode.Cash, null)).IsSuccess, round);
            Assert.Equal(1, Count("SELECT count(*) FROM expense WHERE cancelled_at IS NULL;"));
            Assert.True((await undo.RunAsync(Who("principal"), slip.Id, "Wrong " + round)).IsSuccess, round);
            Assert.Equal(0, Count("SELECT count(*) FROM expense WHERE cancelled_at IS NULL;"));
        }

        Assert.Equal(3, Count("SELECT count(*) FROM expense WHERE cancelled_at IS NOT NULL;"));

        // Paid again by cheque, the book has one salary only.
        Assert.True((await pay.RunAsync(Who("accountant"), slip.Id, new DateOnly(Year, 3, 9), PaymentMode.Cheque, "Chq 9")).IsSuccess);
        Assert.Equal(2_800_000, Count("SELECT sum(amount_paise) FROM expense WHERE cancelled_at IS NULL;"));
        Assert.True((await undo.RunAsync(Who("principal"), slip.Id, "Cash after all")).IsSuccess);
        Assert.Equal(0, Count("SELECT count(*) FROM expense WHERE cancelled_at IS NULL;"));

        // A cash payment cannot be taken back on a day whose cash is counted (RULE-30).
        Assert.True((await pay.RunAsync(Who("accountant"), slip.Id, new DateOnly(Year, 3, 9), PaymentMode.Cash, null)).IsSuccess);
        _school.Execute(
            """
            INSERT INTO cash_day (business_date, opening_paise, expected_paise, counted_paise, closed_at, closed_by)
            VALUES ('2027-03-10', 0, 0, 0, '2027-03-10T10:00:00Z', 1);
            """);
        Assert.Equal(PayrollRules.UndoClosed, (await undo.RunAsync(Who("principal"), slip.Id, "Too late")).Error!.Message);
        Assert.True((await View()).Payslips.Single().IsPaid);
        Assert.Equal(1, Count("SELECT count(*) FROM expense WHERE cancelled_at IS NULL;"));
    }

    // BUG-625: working the run out again keeps the advance giving way to a line that takes money off.
    [Fact]
    public async Task Working_the_run_out_again_keeps_a_line_that_takes_money_off_when_an_advance_takes_the_whole_pay()
    {
        var asha = await Staff("Asha Rao");
        Salary(asha, 5000);
        Days(asha, Feb1, Feb28);
        Advance(asha, "2027-01-15", 600_000, 600_000);
        Assert.True((await Prepare()).IsSuccess);
        var slip = (await View()).Payslips.Single();
        Assert.True((await new AddPayslipCorrectionAction(_store).RunAsync(
            Who("accountant"), slip.Id, "Over paid in January", PartKind.Deduction, new Money(50_000))).IsSuccess);

        var again = await Prepare();
        Assert.True(again.IsSuccess, again.Error?.Message);
        var after = (await View()).Payslips.Single();
        Assert.Equal(Money.Zero, after.Net);
        Assert.Equal(new Money(450_000), after.Advance);
        Assert.Contains(after.Lines, line => line.IsCorrection);
        Assert.True((await Finalise()).IsSuccess);
    }

    // BUG-601: the days before the first row of someone who came back are listed, and the days before they joined are not.
    [Fact]
    public async Task The_first_stay_of_someone_who_came_back_starts_on_the_day_they_joined()
    {
        var joined = new DateOnly(Year, 1, 10);
        var withRows = await Staff("Fatima Khan", joined);
        var noRows = await Staff("Gopal Das", joined);
        Salary(withRows, 14000);
        Salary(noRows, 14000);
        Days(withRows, new DateOnly(Year, 1, 20), new DateOnly(Year, 1, 24));

        foreach (var one in new[] { withRows, noRows })
        {
            _school.Clock.UtcNow = new(Year, 1, 24, 9, 0, 0, TimeSpan.Zero);
            Assert.True((await new MarkStaffLeftAction(_school.Data, _school.Clock).RunAsync(
                Who("principal"), one, Version(one), new DateOnly(Year, 1, 24), "Away", false)).IsSuccess);
            _school.Clock.UtcNow = new(Year, 2, 1, 9, 0, 0, TimeSpan.Zero);
            Assert.True((await new RejoinStaffAction(_school.Data, _school.Clock).RunAsync(
                Who("principal"), one, Version(one), new DateOnly(Year, 2, 1))).IsSuccess);
        }

        _school.Clock.UtcNow = new(Year, 3, 10, 9, 0, 0, TimeSpan.Zero);
        var blocked = (await View(1)).Blocked.ToDictionary(one => one.Name);

        Assert.Equal(10, blocked["Fatima Khan"].Days.Count);
        Assert.Equal(new DateOnly(Year, 1, 10), blocked["Fatima Khan"].Days[0]);
        Assert.Equal(new DateOnly(Year, 1, 19), blocked["Fatima Khan"].Days[^1]);
        Assert.Equal(15, blocked["Gopal Das"].Days.Count);
        Assert.Equal(new DateOnly(Year, 1, 10), blocked["Gopal Das"].Days[0]);
    }
}

internal static class PayrollTestExtensions
{
    public static Task<IReadOnlyList<AdvanceReportRow>> AdvancesAsync(this PayrollRepository store) =>
        Task.FromResult(store.Advances(new DateOnly(2000, 1, 1), new DateOnly(2100, 1, 1)).Value!);
}
