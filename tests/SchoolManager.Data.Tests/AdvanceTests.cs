using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TEST-178 (TASK-074): staff advances.</summary>
public sealed class AdvanceTests : IDisposable
{
    private readonly LoginSchool _school = new();

    public void Dispose() => _school.Dispose();

    private CurrentUser Who(string username)
    {
        var row = _school.Data.Run(unit => Result.Success(unit.Users.List())).Value.Single(user => user.Username == username);
        return new CurrentUser(row.Id, row.DisplayName, row.Role);
    }

    private async Task<long> Staff(string name = "Sunita Verma")
    {
        var added = await new AddStaffAction(_school.Data, _school.Clock).RunAsync(
            Who("principal"), new(name, null, "Teacher", null, null, null, new DateOnly(2020, 4, 1)));
        Assert.True(added.IsSuccess, added.Error?.Message);

        return added.Value;
    }

    private Task<Result<long>> Give(string who, long staff, long rupees, long monthly, PaymentMode mode = PaymentMode.Cash, DateOnly? on = null, string? note = null) =>
        new AddStaffAdvanceAction(_school.Data, _school.Clock).RunAsync(Who(who), staff, on ?? _school.Clock.Today, rupees * 100, monthly * 100, mode, note);

    private IReadOnlyList<StaffAdvance> Advances(long staff) => _school.Data.Run(unit => Result.Success(unit.Salaries.AdvancesOf(staff))).Value;

    // A recovery on the payslip of a payroll run (TASK-076 makes these; here they are put in by hand).
    private void Recover(long staff, long advance, long paise, string month, bool final)
    {
        _school.Execute(
            $"""
            INSERT INTO payroll_run (month, status, finalised_at, finalised_by, created_at, created_by)
            SELECT '{month}', '{(final ? "FINAL" : "DRAFT")}', {(final ? "'2027-03-10T09:00:00Z'" : "NULL")}, {(final ? "1" : "NULL")}, '2027-03-10T09:00:00Z', 1
            WHERE NOT EXISTS (SELECT 1 FROM payroll_run WHERE month = '{month}');
            INSERT INTO payslip (payroll_run_id, staff_id, days_in_month, payable_half_days, earnings_paise, deductions_paise, created_at, created_by)
            VALUES ((SELECT id FROM payroll_run WHERE month = '{month}'), {staff}, 30, 60, 1000000, {paise}, '2027-03-10T09:00:00Z', 1);
            INSERT INTO payslip_line (payslip_id, advance_id, name, kind, amount_paise)
            VALUES ((SELECT max(id) FROM payslip), {advance}, 'Advance', 'DEDUCTION', {paise});
            """);
    }

    [Fact]
    public async Task The_principal_gives_an_advance_and_it_is_in_the_history_and_the_list()
    {
        var staff = await Staff();
        var id = (await Give("principal", staff, 5000, 1000, note: "  School   fees ")).Value;

        var read = (await new ReadStaffAdvancesAction(_school.Data).RunAsync(Who("principal"), staff)).Value;
        var advance = Assert.Single(read.Advances);
        Assert.Equal(id, advance.Id);
        Assert.Equal(500_000, advance.AmountPaise);
        Assert.Equal(100_000, advance.MonthlyRecoveryPaise);
        Assert.Equal(500_000, advance.LeftPaise);
        Assert.Equal("School fees", advance.Note);
        Assert.Equal(500_000, read.OwedPaise);
        Assert.True(read.MayGive);
        Assert.Equal(1, _school.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'staff_advance' AND action = 'ADD';"));
        Assert.Equal(Who("principal").Id, _school.Read<long>("SELECT approved_by FROM staff_advance;"));
    }

    // DEC-136
    [Fact]
    public async Task The_principal_and_the_accountant_give_and_only_the_principal_cancels()
    {
        var staff = await Staff();
        var id = (await Give("principal", staff, 1000, 500)).Value;
        var byAccountant = await Give("accountant", staff, 2000, 500);
        Assert.True(byAccountant.IsSuccess, byAccountant.Error?.Message);
        Assert.Equal(Who("accountant").Id, _school.Read<long>($"SELECT created_by FROM staff_advance WHERE id = {byAccountant.Value};"));
        Assert.Equal(1, _school.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'staff_advance' AND action = 'ADD' AND user_id = " + Who("accountant").Id + ";"));

        foreach (var who in new[] { "admin", "reception" })
        {
            Assert.False((await Give(who, staff, 1000, 500)).IsSuccess, who);
            Assert.False((await new ReadStaffAdvancesAction(_school.Data).RunAsync(Who(who), staff)).IsSuccess, who);
        }

        var cancel = new CancelStaffAdvanceAction(_school.Data, _school.Clock);

        foreach (var who in new[] { "accountant", "admin", "reception" })
        {
            Assert.False((await cancel.RunAsync(Who(who), id, "Mistake")).IsSuccess, who);
            Assert.False((await cancel.RunAsync(Who(who), byAccountant.Value, "Mistake")).IsSuccess, who);
        }

        Assert.Equal(AdvanceRules.OnlyPrincipalCancels, (await cancel.RunAsync(Who("accountant"), id, "Mistake")).Error?.Message);

        var accountantPage = (await new ReadStaffAdvancesAction(_school.Data).RunAsync(Who("accountant"), staff)).Value;
        Assert.True(accountantPage.MayGive);
        Assert.False(accountantPage.MayCancel);
        var principalPage = (await new ReadStaffAdvancesAction(_school.Data).RunAsync(Who("principal"), staff)).Value;
        Assert.True(principalPage.MayGive);
        Assert.True(principalPage.MayCancel);
        Assert.Equal(2, Advances(staff).Count);
        Assert.True((await cancel.RunAsync(Who("principal"), byAccountant.Value, "Given twice")).IsSuccess);
    }

    [Fact]
    public async Task A_wrong_advance_is_refused_with_its_reason()
    {
        var staff = await Staff();
        var action = new AddStaffAdvanceAction(_school.Data, _school.Clock);
        var principal = Who("principal");
        var today = _school.Clock.Today;

        async Task<string> Why(DateOnly? on, long amount, long monthly, PaymentMode mode = PaymentMode.Cash, string? note = null, long who = 0) =>
            (await action.RunAsync(principal, who == 0 ? staff : who, on, amount, monthly, mode, note)).Error!.Message;

        Assert.Equal(AdvanceRules.NoDate, await Why(null, 1000, 100));
        Assert.Equal(AdvanceRules.FutureDate, await Why(today.AddDays(1), 1000, 100));
        Assert.Equal(AdvanceRules.WrongDate, await Why(new DateOnly(1999, 1, 1), 1000, 100));
        Assert.Equal(AdvanceRules.WrongAmount, await Why(today, 0, 100));
        Assert.Equal(AdvanceRules.WrongAmount, await Why(today, 100_000_000_000, 100));
        Assert.Equal(AdvanceRules.NoRecovery, await Why(today, 1000, 0));
        Assert.Equal(AdvanceRules.RecoveryTooBig, await Why(today, 1000, 1001));
        Assert.Equal(AdvanceRules.WrongMode, await Why(today, 1000, 100, PaymentMode.Card));
        Assert.Equal(AdvanceRules.LongNote, await Why(today, 1000, 100, note: new string('a', 201)));
        Assert.Equal(AdvanceRules.NotFoundStaff, await Why(today, 1000, 100, who: 9999));

        // The first day is the same as for an expense, and nobody is given money before joining (BUG-589).
        var noJoin = (await new AddStaffAction(_school.Data, _school.Clock).RunAsync(
            principal, new("Meera Das", null, "Clerk", null, null, null, new DateOnly(2000, 1, 1)))).Value;
        Assert.Equal(SchoolManager.Application.DailyBook.DailyBookRules.TooOldFor(today), await Why(new DateOnly(2001, 4, 11), 1000, 100, who: noJoin));
        Assert.Equal(AdvanceRules.BeforeJoining, await Why(new DateOnly(2020, 3, 31), 1000, 100));
        Assert.Empty(Advances(staff));
    }

    [Fact]
    public async Task Advances_may_have_paise_and_nothing_can_be_deleted()
    {
        var staff = await Staff();
        var added = await new AddStaffAdvanceAction(_school.Data, _school.Clock).RunAsync(
            Who("principal"), staff, _school.Clock.Today, 123_450, 50_025, PaymentMode.Upi, null);

        Assert.True(added.IsSuccess, added.Error?.Message);
        Assert.Equal(123_450, Advances(staff).Single().AmountPaise);
        Assert.ThrowsAny<Exception>(() => _school.Execute("DELETE FROM staff_advance;"));
    }

    [Fact]
    public async Task What_is_left_is_the_amount_minus_the_recoveries_on_final_payslips_only()
    {
        var staff = await Staff();
        var id = (await Give("principal", staff, 5000, 1000)).Value;
        Recover(staff, id, 100_000, "2027-01", final: true);
        Recover(staff, id, 100_000, "2027-02", final: false);

        var advance = Advances(staff).Single();
        Assert.Equal(100_000, advance.RecoveredPaise);
        Assert.Equal(400_000, advance.LeftPaise);

        Recover(staff, id, 100_000, "2027-03", final: true);
        Assert.Equal(300_000, Advances(staff).Single().LeftPaise);
    }

    [Fact]
    public async Task A_cancelled_advance_stays_in_the_list_and_owes_nothing_but_not_after_a_recovery()
    {
        var staff = await Staff();
        var cancel = new CancelStaffAdvanceAction(_school.Data, _school.Clock);
        var first = (await Give("principal", staff, 2000, 500)).Value;
        var second = (await Give("principal", staff, 3000, 500)).Value;
        var principal = Who("principal");

        Assert.Equal(AdvanceRules.NoReason, (await cancel.RunAsync(principal, first, "  ")).Error!.Message);
        Assert.True((await cancel.RunAsync(principal, first, "Given by mistake")).IsSuccess);
        Assert.Equal(AdvanceRules.AlreadyCancelled, (await cancel.RunAsync(principal, first, "Again")).Error!.Message);
        Assert.Equal(AdvanceRules.NotFound, (await cancel.RunAsync(principal, 999, "No")).Error!.Message);

        var read = (await new ReadStaffAdvancesAction(_school.Data).RunAsync(principal, staff)).Value;
        Assert.Equal(2, read.Advances.Count);
        Assert.Equal(300_000, read.OwedPaise);
        Assert.Equal(1, _school.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'staff_advance' AND action = 'CANCEL' AND json_extract(new_json, '$.staff') = 'Sunita Verma';"));

        Recover(staff, second, 50_000, "2027-01", final: true);
        Assert.Equal(AdvanceRules.Recovered, (await cancel.RunAsync(principal, second, "Too late")).Error!.Message);
    }

    [Fact]
    public async Task A_staff_member_who_has_left_still_owes_but_gets_no_new_advance()
    {
        var staff = await Staff();
        await Give("principal", staff, 4000, 1000);
        var version = _school.Read<long>($"SELECT row_version FROM staff WHERE id = {staff};");
        Assert.True((await new MarkStaffLeftAction(_school.Data, _school.Clock).RunAsync(
            Who("principal"), staff, version, _school.Clock.Today, null, false)).IsSuccess);

        var read = (await new ReadStaffAdvancesAction(_school.Data).RunAsync(Who("principal"), staff)).Value;
        Assert.True(read.HasLeft);
        Assert.Equal(400_000, read.OwedPaise);
        Assert.Equal(AdvanceRules.HasLeft, (await Give("principal", staff, 100, 100)).Error!.Message);
    }

    [Fact]
    public async Task A_cash_advance_cannot_go_on_a_counted_day_and_cancelling_needs_an_open_day()
    {
        var staff = await Staff();
        var id = (await Give("principal", staff, 1000, 500)).Value;
        var today = _school.Clock.Today;
        _school.Execute(
            $"INSERT INTO cash_day (business_date, opening_paise, expected_paise, counted_paise, closed_at, closed_by) VALUES ('{today:yyyy-MM-dd}', 0, 0, 0, '2027-03-10T10:00:00Z', 1);");

        Assert.Equal(AdvanceRules.CountClosed, (await Give("principal", staff, 1000, 500)).Error!.Message);
        Assert.Equal(AdvanceRules.CancelClosed, (await new CancelStaffAdvanceAction(_school.Data, _school.Clock).RunAsync(Who("principal"), id, "No")).Error!.Message);

        // Money that does not touch the cash box is not stopped.
        Assert.True((await Give("principal", staff, 1000, 500, PaymentMode.Bank)).IsSuccess);
    }
}
