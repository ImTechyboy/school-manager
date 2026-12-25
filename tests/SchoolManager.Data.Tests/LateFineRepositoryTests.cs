using System.Globalization;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Repositories;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TEST-074 and the rules of TASK-027. The fine is 10 rupees a day after 5 days, up to 200.</summary>
public sealed class LateFineRepositoryTests : IDisposable
{
    private const long Student = 70;
    private const string By = "'2026-04-01T09:00:00Z', 1";

    private static readonly CurrentUser Principal = new(1, "System", Role.Principal);
    private static readonly CurrentUser Accountant = new(71, "Ravi", Role.Accountant);
    private static readonly DateOnly Due = new(2026, 12, 10);

    private readonly TestPc _pc = new("Sunrise School");
    private readonly MovingClock _clock = new();
    private readonly LateFineRepository _fines;
    private int _receipt = 100;

    // One student who owes tuition and transport for December, due on the 10th.
    public LateFineRepositoryTests()
    {
        _pc.Execute("UPDATE academic_year SET is_current = 1, start_date = '2026-04-01', end_date = '2027-03-31';");
        _pc.Execute($"INSERT INTO app_user (id, username, display_name, role, password_hash, created_at, created_by) VALUES (71, 'ravi', 'Ravi', 'ACCOUNTANT', 'x', {By}), (72, 'head', 'Head', 'PRINCIPAL', 'x', {By});");
        _pc.Execute($"INSERT INTO student (id, admission_no, full_name, search_text, date_of_birth, gender, admission_date, created_at, created_by) VALUES ({Student}, 'A70', 'Asha', 'asha', '2015-01-01', 'FEMALE', '2026-04-01', {By});");
        _pc.Execute($"INSERT INTO enrolment (id, student_id, academic_year_id, class_section_id, joined_on, created_at, created_by) SELECT 70, {Student}, 1, class_section_id, '2026-04-01', {By} FROM enrolment LIMIT 1;");
        Rules("DAILY", 10, 5, 200);
        Charge(701, "PLAN", "REGULAR", "2026-12-10", 1000);
        Charge(702, "TRANSPORT", "TRANSPORT", "2026-12-10", 500);
        _fines = new LateFineRepository(_pc.Database, _clock);
    }

    public void Dispose() => _pc.Dispose();

    // TEST-074
    [Fact]
    public void The_fine_stops_growing_when_the_regular_fees_are_paid()
    {
        On("2026-12-20");
        Pay(701, 1000);
        On("2026-12-24");
        Assert.Equal((Rupees(90), Date("2026-12-24")), Fine());

        // The receipt that pays the last fee saves the fine first, as RULE-27 says.
        SaveFine();
        Pay(702, 500);
        On("2027-01-03");
        Assert.Equal((Rupees(90), Date("2026-12-24")), Fine());

        Rules("DAILY", 50, 0, 0);
        Assert.Equal((Rupees(90), Date("2026-12-24")), Fine());
    }

    // BUG-112
    [Theory]
    [InlineData("NONE", 0, 0, "2026-12-24")]
    [InlineData("DAILY", 10, 10, "2026-12-18")]
    public void Fees_already_paid_get_no_fine_from_new_settings(string type, long rupees, int grace, string paidOn)
    {
        Rules(type, rupees, grace, 200);
        On(paidOn);
        Assert.Empty(Fines());
        Pay(701, 1000);
        Pay(702, 500);

        On("2027-02-01");
        Rules("DAILY", 10, 5, 200);
        Assert.Empty(Fines());
    }

    [Fact]
    public void Working_a_fine_out_saves_nothing_and_saving_it_again_changes_nothing()
    {
        On("2026-12-24");
        Fine();
        Assert.Equal(0, Number("SELECT count(*) FROM charge WHERE source = 'LATE_FINE';"));

        SaveFine();
        SaveFine();
        Assert.Equal(1, Number("SELECT count(*) FROM charge WHERE source = 'LATE_FINE' AND gross_paise = 9000 AND fine_as_of = '2026-12-24' AND enrolment_id = 70 AND period_label = 'Due 10 Dec 2026';"));
        Assert.Equal(1, Number("SELECT count(*) FROM audit_log WHERE entity = 'charge';"));

        On("2026-12-25");
        SaveFine();
        Assert.Equal(1, Number("SELECT count(*) FROM charge WHERE source = 'LATE_FINE' AND gross_paise = 10000 AND fine_as_of = '2026-12-25' AND row_version = 2;"));
        Assert.Equal(1, Number("SELECT count(*) FROM audit_log WHERE entity = 'charge' AND action = 'EDIT';"));
    }

    [Fact]
    public void Previous_dues_and_bounce_charges_earn_no_fine()
    {
        Charge(703, "PREVIOUS_DUES", "PREVIOUS_DUES", "2026-03-31", 5000);
        Charge(704, "BOUNCE", "BOUNCE_CHARGE", "2026-06-01", 200);
        On("2026-12-24");

        Assert.Equal((Rupees(90), Date("2026-12-24")), Fine());
    }

    [Fact]
    public void After_a_bounced_cheque_the_fine_is_as_if_the_payment_never_happened()
    {
        On("2026-12-24");
        SaveFine();
        Pay(701, 1000, "'CHEQUE', 'PENDING'");
        Pay(702, 500);
        On("2027-01-03");
        Assert.Equal(Rupees(90), Fine().Owed);

        _pc.Execute("UPDATE receipt SET status = 'BOUNCED', cheque_status = 'BOUNCED', status_reason = 'No money' WHERE id = 100;");
        Assert.Equal((Rupees(190), Date("2027-01-03")), Fine());
    }

    [Theory]
    [InlineData("DUE_AGAIN", 190)]
    [InlineData("FEE_CANCELLED", 90)]
    public void A_refund_brings_the_fine_back_only_if_the_fee_is_due_again(string effect, long rupees)
    {
        On("2026-12-24");
        SaveFine();
        Pay(701, 1000);
        Pay(702, 500);
        On("2027-01-03");
        _pc.Execute($"INSERT INTO refund (id, voucher_no, financial_year_id, receipt_id, refund_date, total_paise, mode, reason, approved_by, print_snapshot_json, request_id, created_at, created_by) VALUES (90, 'V90', 1, 100, '2027-01-02', 100000, 'CASH', 'Asked', 1, '{{}}', 'v-90', {By});");
        _pc.Execute($"INSERT INTO refund_line (refund_id, receipt_line_id, amount_paise, effect) SELECT 90, id, 100000, '{effect}' FROM receipt_line WHERE receipt_id = 100;");

        if (effect == "FEE_CANCELLED")
        {
            _pc.Execute("UPDATE charge SET credited_paise = 100000 WHERE id = 701;");
        }

        Assert.Equal(Rupees(rupees), Fine().Owed);
    }

    [Fact]
    public void New_settings_never_bring_a_part_paid_fine_below_what_was_paid()
    {
        On("2026-12-24");
        Pay(SaveFine(), 40);
        Assert.Equal(Rupees(50), Fine().Owed);

        Rules("DAILY", 2, 5, 200);
        Assert.Equal(Money.Zero, Fine().Owed);
        SaveFine();
        Assert.Equal(4000, Number("SELECT gross_paise FROM charge WHERE source = 'LATE_FINE';"));

        Rules("DAILY", 20, 5, 200);
        Assert.Equal(Rupees(140), Fine().Owed);
    }

    [Fact]
    public async Task Removing_a_fine_saves_it_with_the_reason_and_the_history()
    {
        On("2026-12-24");
        Ok(await Remove(Principal, 60, "  Was  ill "));

        Assert.Equal((Rupees(30), Date("2026-12-24")), Fine());
        Assert.Equal(1, Number("SELECT count(*) FROM charge WHERE source = 'LATE_FINE' AND gross_paise = 9000 AND adjusted_paise = 6000 AND net_paise = 3000;"));
        Assert.Equal(1, Number("SELECT count(*) FROM charge_adjustment WHERE kind = 'FINE_REMOVED' AND amount_paise = 6000 AND reason = 'Was ill' AND approved_by = 1 AND created_by = 1;"));
        Assert.Equal(1, Number("SELECT count(*) FROM audit_log WHERE entity = 'charge_adjustment' AND action = 'ADD' AND reason = 'Was ill';"));

        // The fees are still unpaid, so the rest goes on growing.
        On("2026-12-26");
        Assert.Equal(Rupees(50), Fine().Owed);
        Ok(await Remove(Principal, 50));
        Assert.Equal(Money.Zero, Fine().Owed);
        Assert.Equal(RemoveFineAction.NoFine, (await Remove(Principal, 10)).Error!.Message);
    }

    [Fact]
    public async Task A_wrong_removal_saves_nothing()
    {
        On("2026-12-15");
        Assert.Equal(RemoveFineAction.NoFine, (await Remove(Principal, 10)).Error!.Message);

        On("2026-12-24");
        Assert.Equal(RemoveFineAction.TooMuch, (await Remove(Principal, 91)).Error!.Message);
        Assert.Equal(RemoveFineAction.NoReason, (await Remove(Principal, 10, " ")).Error!.Message);
        Assert.Equal(RemoveFineAction.NoAmount, (await Remove(Principal, 0)).Error!.Message);
        Assert.Equal(
            RemoveFineAction.NoAmount,
            (await new RemoveFineAction(_fines).RunAsync(Principal, Student, Due, new Money(1050), "Ill")).Error!.Message);

        foreach (var role in new[] { Role.Admin, Role.AdmissionClerk, Role.Receptionist, Role.Teacher })
        {
            Assert.Equal(AppErrorKind.Permission, (await Remove(new CurrentUser(1, "Other", role), 10)).Error!.Kind);
        }

        Assert.Equal(0, Number("SELECT count(*) FROM charge WHERE source = 'LATE_FINE';"));
        Assert.Equal(0, Number($"SELECT count(*) FROM charge_adjustment a JOIN charge c ON c.id = a.charge_id WHERE c.student_id = {Student};"));
    }

    [Fact]
    public async Task Above_the_limit_the_accountant_needs_the_principal()
    {
        _pc.Execute("UPDATE app_setting SET value = '5000' WHERE key = 'fees.accountant_limit_paise';");
        On("2026-12-24");
        Ok(await Remove(Accountant, 30));

        // 30 is used, so 21 more is above 50. Nothing of a refused removal is saved, not even the fine.
        On("2026-12-25");
        Assert.Equal(LimitUse.NeedsPrincipal, (await Remove(Accountant, 21)).Error!.Message);
        Assert.Equal(9000, Number("SELECT gross_paise FROM charge WHERE source = 'LATE_FINE';"));

        var approval = new Approval(new CurrentUser(72, "Head", Role.Principal), "Agreed");
        Ok(await Remove(Accountant, 21, approval: approval));
        Assert.Equal(1, Number("SELECT count(*) FROM charge_adjustment WHERE amount_paise = 2100 AND approved_by = 72 AND created_by = 71;"));
        Assert.Equal(1, Number("SELECT count(*) FROM audit_log WHERE entity = 'charge_adjustment' AND user_id = 71 AND new_json LIKE '%Agreed%';"));

        // What the principal approved does not use up the accountant's own limit.
        Ok(await Remove(Accountant, 20));
        Assert.Equal(LimitUse.NeedsPrincipal, (await Remove(Accountant, 1)).Error!.Message);
    }

    // BUG-114
    [Fact]
    public async Task The_limit_also_holds_for_a_fine_of_last_year()
    {
        _pc.Execute("UPDATE app_setting SET value = '5000' WHERE key = 'fees.accountant_limit_paise';");
        _pc.Execute("UPDATE academic_year SET is_current = 0;");
        _pc.Execute($"INSERT INTO academic_year (id, label, start_date, end_date, is_current, created_at, created_by) VALUES (2, '2027-28', '2027-04-01', '2028-03-31', 1, {By});");
        On("2027-04-10");

        Ok(await Remove(Accountant, 30));
        Assert.Equal(LimitUse.NeedsPrincipal, (await Remove(Accountant, 21)).Error!.Message);
        Ok(await Remove(Accountant, 20));
        Assert.Equal(LimitUse.NeedsPrincipal, (await Remove(Accountant, 1)).Error!.Message);
    }

    // BUG-118: the last fee is paid with an earlier receipt date (DEC-70), after another fee was paid.
    [Fact]
    public void An_earlier_receipt_date_also_fixes_the_fine()
    {
        On("2026-12-24");
        SaveFine();
        Pay(701, 1000);

        On("2026-12-20");
        SaveFine();
        Pay(702, 500);

        On("2027-01-03");
        Assert.Equal((Rupees(90), Date("2026-12-24")), Fine());
        Rules("DAILY", 50, 0, 0);
        Assert.Equal(Rupees(90), Fine().Owed);
        Rules("NONE", 0, 0, 0);
        Assert.Equal(Rupees(90), Fine().Owed);
    }

    private Task<Result> Remove(CurrentUser user, long rupees, string reason = "Ill", Approval? approval = null) =>
        new RemoveFineAction(_fines).RunAsync(user, Student, Due, Rupees(rupees), reason, approval);

    private static void Ok(Result result) => Assert.True(result.IsSuccess, result.Error?.Message);

    private IReadOnlyList<FineDue> Fines()
    {
        using var unit = new UnitOfWork(_pc.Database, _clock);
        return LateFineRepository.WorkOut(unit, Student, _clock.Today);
    }

    private (Money Owed, DateOnly AsOf) Fine()
    {
        var fine = Assert.Single(Fines());
        Assert.Equal(Due, fine.DueOn);
        return (fine.Owed, fine.AsOf);
    }

    private long SaveFine()
    {
        using var unit = new UnitOfWork(_pc.Database, _clock);
        var id = LateFineRepository.Save(
            unit, _clock, Principal, Student, Assert.Single(LateFineRepository.WorkOut(unit, Student, _clock.Today)));
        unit.Commit();
        return id;
    }

    private void Rules(string type, long rupees, int grace, long maximum)
    {
        _pc.Execute($"UPDATE app_setting SET value = '{type}' WHERE key = 'fees.fine_type';");
        _pc.Execute($"UPDATE app_setting SET value = '{rupees * 100}' WHERE key = 'fees.fine_amount_paise';");
        _pc.Execute($"UPDATE app_setting SET value = '{grace}' WHERE key = 'fees.fine_grace_days';");
        _pc.Execute($"UPDATE app_setting SET value = '{maximum * 100}' WHERE key = 'fees.fine_max_paise';");
    }

    private void Charge(long id, string source, string kind, string dueOn, long rupees) => _pc.Execute(
        $"INSERT INTO charge (id, student_id, enrolment_id, fee_head_id, source, period_label, due_date, gross_paise, created_at, created_by) SELECT {id}, {Student}, 70, id, '{source}', 'December', '{dueOn}', {rupees * 100}, {By} FROM fee_head WHERE kind = '{kind}' LIMIT 1;");

    private void Pay(long charge, long rupees, string modeAndCheque = "'CASH', NULL")
    {
        var id = _receipt++;
        _pc.Execute($"INSERT INTO receipt (id, receipt_no, financial_year_id, academic_year_id, student_id, receipt_date, total_paise, balance_after_paise, mode, cheque_status, split_mode, status, print_snapshot_json, request_id, created_at, created_by) VALUES ({id}, 'R{id}', 1, 1, {Student}, '{_clock.Today:yyyy-MM-dd}', {rupees * 100}, 0, {modeAndCheque}, 'A', 'VALID', '{{}}', 'r-{id}', {By});");
        _pc.Execute($"INSERT INTO receipt_line (receipt_id, line_no, charge_id, head_name, period_label, amount_paise) VALUES ({id}, 1, {charge}, 'Fee', 'December', {rupees * 100});");
    }

    private void On(string day) => _clock.Today = Date(day);

    private long Number(string sql) => _pc.Read<long>(sql);

    private static Money Rupees(long rupees) => Money.FromRupees(rupees);

    private static DateOnly Date(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private sealed class MovingClock : IClock
    {
        public DateOnly Today { get; set; } = new(2026, 12, 1);

        public DateTimeOffset UtcNow => new(Today.ToDateTime(new TimeOnly(6, 0)), TimeSpan.Zero);
    }
}
