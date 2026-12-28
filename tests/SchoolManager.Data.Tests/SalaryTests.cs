using SchoolManager.Application.Common;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TEST-177 (TASK-073): salary parts and staff salaries.</summary>
public sealed class SalaryTests : IDisposable
{
    private readonly LoginSchool _school = new();

    public void Dispose() => _school.Dispose();

    private CurrentUser Who(string username)
    {
        var row = _school.Data.Run(unit => Result.Success(unit.Users.List())).Value.Single(user => user.Username == username);
        return new CurrentUser(row.Id, row.DisplayName, row.Role);
    }

    private IReadOnlyList<SalaryPart> Parts() => _school.Data.Run(unit => Result.Success(unit.Salaries.Parts())).Value;

    private SalaryPart Part(string name) => Parts().Single(part => part.Name == name);

    private async Task<long> Staff(string name = "Sunita Verma")
    {
        var added = await new AddStaffAction(_school.Data, _school.Clock).RunAsync(
            Who("principal"), new(name, null, "Teacher", null, null, null, new DateOnly(2020, 4, 1)));
        Assert.True(added.IsSuccess, added.Error?.Message);

        return added.Value;
    }

    private SaveStaffSalaryAction Save => new(_school.Data, _school.Clock);

    private long Rows(string sql) => _school.Read<long>(sql);

    private IReadOnlyList<StaffSalary> Salaries(long staff) => _school.Data.Run(unit => Result.Success(unit.Salaries.SalariesOf(staff))).Value;

    [Fact]
    public async Task The_starting_parts_are_there_and_every_rate_starts_at_zero()
    {
        var read = await new ReadSalaryPartsAction(_school.Data).RunAsync(Who("principal"));

        Assert.Equal(["Basic", "HRA", "Other allowance", "PF", "ESI", "Professional tax"], read.Value.Parts.Select(part => part.Name));
        Assert.True(read.Value.MayChange);
        Assert.True(Part("Basic").IsBasic);
        Assert.True(Part("ESI").PercentOfBasic);
        Assert.Equal(SalaryKind.Deduction, Part("PF").Kind);
        Assert.Equal(0, Rows("SELECT count(*) FROM staff_salary_line;"));

        // The accountant views and the admin does not see salaries.
        Assert.False((await new ReadSalaryPartsAction(_school.Data).RunAsync(Who("accountant"))).Value.MayChange);
        Assert.False((await new ReadSalaryPartsAction(_school.Data).RunAsync(Who("admin"))).IsSuccess);
        Assert.False((await new ReadSalaryPartsAction(_school.Data).RunAsync(Who("reception"))).IsSuccess);
    }

    [Fact]
    public async Task Only_the_principal_changes_parts_and_each_change_is_in_the_history()
    {
        var add = new AddSalaryPartAction(_school.Data, _school.Clock);
        var bonus = new SalaryPartInput("  Bonus ", SalaryKind.Earning, false, false);

        foreach (var who in new[] { "accountant", "admin", "reception" })
        {
            Assert.False((await add.RunAsync(Who(who), bonus)).IsSuccess, who);
        }

        Assert.Equal(SalaryRules.OnlyPrincipal, (await add.RunAsync(Who("accountant"), bonus)).Error!.Message);
        var id = (await add.RunAsync(Who("principal"), bonus)).Value;
        Assert.Equal("Bonus", Part("Bonus").Name);
        Assert.Equal(SalaryRules.NameTaken, (await add.RunAsync(Who("principal"), bonus with { Name = "bonus" })).Error!.Message);
        Assert.Equal(SalaryRules.NoName, (await add.RunAsync(Who("principal"), bonus with { Name = " " })).Error!.Message);
        Assert.Equal(SalaryRules.LongName, (await add.RunAsync(Who("principal"), bonus with { Name = new string('x', 41) })).Error!.Message);
        Assert.Equal(SalaryRules.BasicOnly, (await add.RunAsync(Who("principal"), bonus with { Name = "Main", IsBasic = true })).Error!.Message);

        var change = new ChangeSalaryPartAction(_school.Data, _school.Clock);
        var version = Part("Bonus").Version;
        Assert.True((await change.RunAsync(Who("principal"), id, version, bonus with { Name = "Festival bonus", ReducesWithAbsence = true })).IsSuccess);
        Assert.Equal(UserRules.SomeoneElse, (await change.RunAsync(Who("principal"), id, version, bonus)).Error!.Message);
        Assert.True(Part("Festival bonus").ReducesWithAbsence);

        var off = new SetSalaryPartActiveAction(_school.Data, _school.Clock);
        Assert.True((await off.RunAsync(Who("principal"), id, Part("Festival bonus").Version, false)).IsSuccess);
        Assert.False(Part("Festival bonus").Active);
        Assert.Equal(SalaryRules.BasicStays, (await off.RunAsync(Who("principal"), Part("Basic").Id, Part("Basic").Version, false)).Error!.Message);
        Assert.Equal(
            SalaryRules.BasicStays,
            (await change.RunAsync(Who("principal"), Part("Basic").Id, Part("Basic").Version, new("Basic", SalaryKind.Earning, true, true))).Error!.Message);

        Assert.Equal(3, Rows("SELECT count(*) FROM audit_log WHERE entity = 'salary_component';"));
        Assert.Equal(0, Rows("SELECT count(*) FROM audit_log WHERE entity = 'salary_component' AND user_id <> " + Who("principal").Id + ";"));
    }

    [Fact]
    public async Task A_salary_is_saved_from_a_day_and_a_part_nobody_typed_is_zero()
    {
        var staff = await Staff();
        var (basic, hra, pf, esi) = (Part("Basic").Id, Part("HRA").Id, Part("PF").Id, Part("ESI").Id);
        var saved = await Save.RunAsync(
            Who("principal"), staff, new DateOnly(2027, 4, 1),
            [new(basic, 2_000_000, null), new(hra, 500_000, null), new(pf, null, 1200)]);

        Assert.True(saved.IsSuccess, saved.Error?.Message);
        Assert.Empty(saved.Value.Warnings);
        var salary = Salaries(staff).Single();
        Assert.Equal(new DateOnly(2027, 4, 1), salary.From);
        Assert.Equal(Parts().Count(part => part.Active), salary.Lines.Count);
        Assert.Equal((null, 0), (salary.Lines.Single(line => line.PartId == esi).AmountPaise, salary.Lines.Single(line => line.PartId == esi).PercentBp));
        Assert.Equal(1200, salary.Lines.Single(line => line.PartId == pf).PercentBp);

        // A share of Basic is worked out in whole rupees, 50 paise up: 12% of 20,000.00 is 2,400.00 (RULE-39).
        var (earnings, deductions) = SalaryRules.Totals(Parts(), salary.Lines);
        Assert.Equal((2_500_000, 240_000), (earnings, deductions));
        Assert.Equal(1_000, SalaryRules.Paise(new SalaryLine(pf, null, 1250), 8_000)); // 12.5% of 80.00 is 10.00
        Assert.Equal(200, SalaryRules.Paise(new SalaryLine(pf, null, 150), 12_450)); // 1.5% of 124.50 is 1.867, which is 2 rupees
        Assert.Equal(1, Rows("SELECT count(*) FROM audit_log WHERE entity = 'staff_salary' AND action = 'ADD';"));
        Assert.Equal(1, Rows("SELECT count(*) FROM audit_log WHERE entity = 'staff_salary' AND json_extract(new_json, '$.earningsPaise') = 2500000;"));
    }

    // BUG-588
    [Fact]
    public async Task A_person_who_joins_in_the_middle_of_a_month_has_a_salary_for_that_month()
    {
        var staff = await Staff();
        var basic = Part("Basic").Id;
        var principal = Who("principal");
        Assert.True((await Save.RunAsync(principal, staff, new DateOnly(2027, 4, 16), [new(basic, 1_000_000, null)])).IsSuccess);
        Assert.True((await Save.RunAsync(principal, staff, new DateOnly(2027, 4, 24), [new(basic, 1_200_000, null)])).IsSuccess);
        Assert.True((await Save.RunAsync(principal, staff, new DateOnly(2027, 6, 10), [new(basic, 1_500_000, null)])).IsSuccess);
        var all = Salaries(staff);

        long BasicOf(StaffSalary? salary) => salary!.Lines.Single(line => line.PartId == basic).AmountPaise!.Value;

        // The first salary that starts in the month counts for it; the later change counts from May.
        Assert.Equal(1_000_000, BasicOf(SalaryRules.ForMonth(all, 2027, 4)));
        Assert.Equal(1_200_000, BasicOf(SalaryRules.ForMonth(all, 2027, 5)));

        // A person with an earlier salary does not take one that starts later in the month.
        Assert.Equal(1_200_000, BasicOf(SalaryRules.ForMonth(all, 2027, 6)));
        Assert.Null(SalaryRules.ForMonth(all, 2027, 3));
    }

    // BUG-590
    [Fact]
    public async Task Saving_a_salary_again_keeps_what_it_was_before_in_the_history()
    {
        var staff = await Staff();
        var basic = Part("Basic").Id;
        var hra = Part("HRA").Id;
        var principal = Who("principal");
        var day = new DateOnly(2027, 4, 1);
        Assert.True((await Save.RunAsync(principal, staff, day, [new(basic, 1_000_000, null), new(hra, 200_000, null)])).IsSuccess);
        Assert.True((await Save.RunAsync(principal, staff, day, [new(basic, 1_000_000, null), new(hra, 150_000, null)])).IsSuccess);

        Assert.Equal(1, Rows("SELECT count(*) FROM audit_log WHERE entity = 'staff_salary' AND action = 'EDIT' AND json_extract(old_json, '$.earningsPaise') = 1200000 AND json_extract(new_json, '$.earningsPaise') = 1150000;"));
        Assert.Equal(1, Rows("SELECT count(*) FROM audit_log WHERE entity = 'staff_salary' AND action = 'EDIT' AND json_extract(old_json, '$.parts') LIKE '%HRA%2,000%' AND json_extract(new_json, '$.parts') LIKE '%HRA%1,500%';"));
        Assert.Equal(0, Rows("SELECT count(*) FROM audit_log WHERE entity = 'staff_salary' AND action = 'ADD' AND old_json IS NOT NULL;"));
    }

    [Fact]
    public async Task A_change_starts_on_its_day_and_two_changes_in_one_month_never_mix()
    {
        var staff = await Staff();
        var basic = Part("Basic").Id;
        var principal = Who("principal");

        foreach (var (day, amount) in new[] { (new DateOnly(2027, 4, 1), 1_000_000L), (new DateOnly(2027, 6, 10), 1_500_000L), (new DateOnly(2027, 6, 20), 1_700_000L), (new DateOnly(2027, 7, 1), 1_800_000L) })
        {
            Assert.True((await Save.RunAsync(principal, staff, day, [new(basic, amount, null)])).IsSuccess);
        }

        var all = Salaries(staff);
        Assert.Equal([new DateOnly(2027, 7, 1), new DateOnly(2027, 6, 20), new DateOnly(2027, 6, 10), new DateOnly(2027, 4, 1)], all.Select(one => one.From));

        long BasicOf(StaffSalary? salary) => salary!.Lines.Single(line => line.PartId == basic).AmountPaise!.Value;

        Assert.Null(SalaryRules.ForMonth(all, 2027, 3));
        Assert.Equal(1_000_000, BasicOf(SalaryRules.ForMonth(all, 2027, 5)));

        // A change in the middle of June counts from July: the one on the 1st, or the latest before it, is used.
        Assert.Equal(1_000_000, BasicOf(SalaryRules.ForMonth(all, 2027, 6)));
        Assert.Equal(1_800_000, BasicOf(SalaryRules.ForMonth(all, 2027, 7)));
        Assert.Equal(1_700_000, BasicOf(SalaryRules.InForce(all, new DateOnly(2027, 6, 30))));
        Assert.Equal(1_500_000, BasicOf(SalaryRules.InForce(all, new DateOnly(2027, 6, 10))));

        // The same day again replaces that salary only. Older ones do not move.
        Assert.True((await Save.RunAsync(principal, staff, new DateOnly(2027, 6, 20), [new(basic, 1_750_000, null)])).IsSuccess);
        all = Salaries(staff);
        Assert.Equal(4, all.Count);
        Assert.Equal(1_750_000, BasicOf(all.Single(one => one.From == new DateOnly(2027, 6, 20))));
        Assert.Equal(1_500_000, BasicOf(all.Single(one => one.From == new DateOnly(2027, 6, 10))));
        Assert.Equal(1, Rows("SELECT count(*) FROM audit_log WHERE entity = 'staff_salary' AND action = 'EDIT';"));
    }

    [Fact]
    public async Task A_staff_member_who_left_has_no_new_salary_and_a_rejoined_one_keeps_every_old_salary()
    {
        var staff = await Staff();
        var principal = Who("principal");
        var basic = Part("Basic").Id;
        Assert.True((await Save.RunAsync(principal, staff, new DateOnly(2027, 4, 1), [new(basic, 1_000_000, null)])).IsSuccess);

        var version = _school.Data.Run(unit => Result.Success(unit.Staff.Get(staff)!.Version)).Value;
        Assert.True((await new MarkStaffLeftAction(_school.Data, _school.Clock).RunAsync(principal, staff, version, new DateOnly(2027, 3, 10), null, false)).IsSuccess);
        Assert.Equal(SalaryRules.HasLeft, (await Save.RunAsync(principal, staff, new DateOnly(2027, 8, 1), [new(basic, 1_100_000, null)])).Error!.Message);

        version = _school.Data.Run(unit => Result.Success(unit.Staff.Get(staff)!.Version)).Value;
        Assert.True((await new RejoinStaffAction(_school.Data, _school.Clock).RunAsync(principal, staff, version, new DateOnly(2027, 9, 1))).IsSuccess);

        // The join day is now 1 September 2027. The old salary is still found by its own day, and the join day is not used to look for it (DEC-112).
        var all = Salaries(staff);
        Assert.Equal(new DateOnly(2027, 4, 1), all.Single().From);
        Assert.NotNull(SalaryRules.InForce(all, new DateOnly(2027, 8, 15)));
        Assert.Null(SalaryRules.InForce(all, new DateOnly(2020, 4, 1)));
        Assert.True((await Save.RunAsync(principal, staff, new DateOnly(2027, 9, 1), [new(basic, 1_100_000, null)])).IsSuccess);
        Assert.Equal(2, Salaries(staff).Count);
    }

    [Fact]
    public async Task Wrong_lines_and_wrong_days_are_refused_and_nothing_is_saved()
    {
        var staff = await Staff();
        var principal = Who("principal");
        var (basic, pf) = (Part("Basic").Id, Part("PF").Id);
        var day = new DateOnly(2027, 4, 1);

        Assert.Equal(SalaryRules.NoDate, (await Save.RunAsync(principal, staff, null, [])).Error!.Message);
        Assert.Equal(SalaryRules.WrongDate, (await Save.RunAsync(principal, staff, new DateOnly(1990, 1, 1), [])).Error!.Message);
        Assert.Equal(SalaryRules.WrongAmount, (await Save.RunAsync(principal, staff, day, [new(basic, -1, null)])).Error!.Message);
        Assert.Equal(SalaryRules.WrongPercent, (await Save.RunAsync(principal, staff, day, [new(pf, null, 10_001)])).Error!.Message);
        Assert.Equal(SalaryRules.WrongLine, (await Save.RunAsync(principal, staff, day, [new(pf, 500, null)])).Error!.Message);
        Assert.Equal(SalaryRules.WrongLine, (await Save.RunAsync(principal, staff, day, [new(basic, 1, null), new(basic, 2, null)])).Error!.Message);
        Assert.Equal(SalaryRules.WrongLine, (await Save.RunAsync(principal, staff, day, [new(9_999, 1, null)])).Error!.Message);
        Assert.Equal(SalaryRules.NotFoundStaff, (await Save.RunAsync(principal, 9_999, day, [])).Error!.Message);
        Assert.Equal(SalaryRules.OnlyPrincipal, (await Save.RunAsync(Who("accountant"), staff, day, [new(basic, 1, null)])).Error!.Message);
        Assert.False((await Save.RunAsync(Who("admin"), staff, day, [new(basic, 1, null)])).IsSuccess);
        Assert.Empty(Salaries(staff));
        Assert.Equal(0, Rows("SELECT count(*) FROM audit_log WHERE entity = 'staff_salary';"));
    }

    [Fact]
    public async Task No_basic_and_deductions_over_earnings_are_saved_with_a_warning()
    {
        var staff = await Staff();
        var principal = Who("principal");
        var (basic, hra, pf, tax) = (Part("Basic").Id, Part("HRA").Id, Part("PF").Id, Part("Professional tax").Id);

        var noBasic = await Save.RunAsync(principal, staff, new DateOnly(2027, 4, 1), [new(pf, null, 1200)]);
        Assert.Equal([SalaryRules.NoBasicWarning], noBasic.Value.Warnings);

        var over = await Save.RunAsync(principal, staff, new DateOnly(2027, 5, 1), [new(basic, 1_000_000, null), new(hra, 100_000, null), new(tax, 1_200_000, null)]);
        Assert.Equal([SalaryRules.DeductionsWarning], over.Value.Warnings);
        Assert.Equal(2, Salaries(staff).Count);
    }

    [Fact]
    public async Task A_part_in_a_saved_salary_cannot_change_between_a_fixed_amount_and_a_share()
    {
        var staff = await Staff();
        var principal = Who("principal");
        var hra = Part("HRA");
        Assert.True((await Save.RunAsync(principal, staff, new DateOnly(2027, 4, 1), [new(hra.Id, 100_000, null)])).IsSuccess);

        var change = new ChangeSalaryPartAction(_school.Data, _school.Clock);
        var asShare = new SalaryPartInput("HRA", SalaryKind.Earning, true, true);
        Assert.Equal(SalaryRules.CalculationUsed, (await change.RunAsync(principal, hra.Id, hra.Version, asShare)).Error!.Message);

        // Every salary has a line for every part in use, so the other parts are used too. A part added later is not, until a salary is saved.
        var added = (await new AddSalaryPartAction(_school.Data, _school.Clock).RunAsync(principal, new("Bonus", SalaryKind.Earning, false, false))).Value;
        var changed = await change.RunAsync(principal, added, Part("Bonus").Version, asShare with { Name = "Bonus" });
        Assert.True(changed.IsSuccess, changed.Error?.Message);
        Assert.True(Part("Bonus").PercentOfBasic);
    }

    // BUG-602: the kind and the absence rule of a part in saved salaries change them all, so the action refuses until it is told.
    [Fact]
    public async Task The_kind_or_the_absence_rule_of_a_part_in_saved_salaries_is_changed_only_when_told()
    {
        var staff = await Staff();
        var principal = Who("principal");
        var hra = Part("HRA");
        Assert.True((await Save.RunAsync(principal, staff, new DateOnly(2027, 4, 1), [new(hra.Id, 100_000, null)])).IsSuccess);

        var change = new ChangeSalaryPartAction(_school.Data, _school.Clock);
        var asDeduction = new SalaryPartInput("HRA", SalaryKind.Deduction, hra.PercentOfBasic, hra.ReducesWithAbsence);
        Assert.Equal(SalaryRules.ChangesSavedSalaries, (await change.RunAsync(principal, hra.Id, hra.Version, asDeduction)).Error!.Message);
        Assert.Equal(SalaryKind.Earning, Part("HRA").Kind);

        var reduces = asDeduction with { Kind = SalaryKind.Earning, ReducesWithAbsence = !hra.ReducesWithAbsence };
        Assert.Equal(SalaryRules.ChangesSavedSalaries, (await change.RunAsync(principal, hra.Id, hra.Version, reduces)).Error!.Message);

        // A new name alone needs no question, and a told change goes through.
        Assert.True((await change.RunAsync(principal, hra.Id, hra.Version, new SalaryPartInput("House rent", SalaryKind.Earning, hra.PercentOfBasic, hra.ReducesWithAbsence))).IsSuccess);
        Assert.True((await change.RunAsync(principal, hra.Id, Part("House rent").Version, reduces with { Name = "House rent" }, changeAll: true)).IsSuccess);
        Assert.Equal(!hra.ReducesWithAbsence, Part("House rent").ReducesWithAbsence);
    }

    // BUG-602: "saved salaries keep it" is also true when the salary of the same day is saved again.
    [Fact]
    public async Task A_part_switched_off_keeps_its_line_when_the_salary_of_the_same_day_is_saved_again()
    {
        var staff = await Staff();
        var principal = Who("principal");
        var (basic, hra) = (Part("Basic").Id, Part("HRA"));
        Assert.True((await Save.RunAsync(principal, staff, new DateOnly(2027, 4, 1), [new(basic, 1_000_000, null), new(hra.Id, 50_000, null)])).IsSuccess);
        Assert.True((await new SetSalaryPartActiveAction(_school.Data, _school.Clock).RunAsync(principal, hra.Id, hra.Version, false)).IsSuccess);

        Assert.True((await Save.RunAsync(principal, staff, new DateOnly(2027, 4, 1), [new(basic, 1_100_000, null)])).IsSuccess);
        var salary = Salaries(staff).Single();
        Assert.Equal(1_100_000, salary.Lines.Single(line => line.PartId == basic).AmountPaise);
        Assert.Equal(50_000, salary.Lines.Single(line => line.PartId == hra.Id).AmountPaise);

        // A salary of another day does not get it.
        Assert.True((await Save.RunAsync(principal, staff, new DateOnly(2027, 5, 1), [new(basic, 1_100_000, null)])).IsSuccess);
        Assert.DoesNotContain(Salaries(staff).Single(one => one.From == new DateOnly(2027, 5, 1)).Lines, line => line.PartId == hra.Id);
    }

    [Fact]
    public async Task The_salary_tab_is_read_by_the_principal_and_the_accountant_and_a_part_switched_off_is_not_in_a_new_salary()
    {
        var staff = await Staff();
        var principal = Who("principal");
        var hra = Part("HRA");
        Assert.True((await Save.RunAsync(principal, staff, new DateOnly(2027, 4, 1), [new(Part("Basic").Id, 1_000_000, null), new(hra.Id, 50_000, null)])).IsSuccess);
        Assert.True((await new SetSalaryPartActiveAction(_school.Data, _school.Clock).RunAsync(principal, hra.Id, hra.Version, false)).IsSuccess);

        var read = new ReadStaffSalariesAction(_school.Data);
        Assert.Single((await read.RunAsync(Who("accountant"), staff)).Value.Salaries);
        Assert.False((await read.RunAsync(Who("accountant"), staff)).Value.MayChange);
        Assert.True((await read.RunAsync(principal, staff)).Value.MayChange);
        Assert.False((await read.RunAsync(Who("admin"), staff)).IsSuccess);
        Assert.Equal(SalaryRules.NotFoundStaff, (await read.RunAsync(principal, 9_999)).Error!.Message);

        // The old salary keeps its HRA line. A new one does not offer it.
        Assert.Contains(Salaries(staff).Single().Lines, line => line.PartId == hra.Id);
        Assert.True((await Save.RunAsync(principal, staff, new DateOnly(2027, 5, 1), [new(Part("Basic").Id, 1_000_000, null)])).IsSuccess);
        Assert.DoesNotContain(Salaries(staff).First().Lines, line => line.PartId == hra.Id);
        Assert.Equal(SalaryRules.WrongLine, (await Save.RunAsync(principal, staff, new DateOnly(2027, 6, 1), [new(hra.Id, 1, null)])).Error!.Message);
    }

    [Theory]
    [InlineData("12", 1200)]
    [InlineData("12.5", 1250)]
    [InlineData("12.05", 1205)]
    [InlineData(" 0 ", 0)]
    [InlineData("100", 10_000)]
    [InlineData("3%", 300)]
    public void A_share_is_read_and_shown_in_hundredths_of_a_percent(string typed, int expected)
    {
        Assert.True(SalaryRules.TryReadPercent(typed, out var bp));
        Assert.Equal(expected, bp);
        Assert.True(SalaryRules.TryReadPercent(SalaryRules.ShowPercent(bp), out var again));
        Assert.Equal(bp, again);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("-1")]
    [InlineData("12.345")]
    [InlineData("100.01")]
    [InlineData("1,5")]
    [InlineData("1.2.3")]
    [InlineData(".5")]
    public void A_share_that_is_not_right_is_refused(string typed) => Assert.False(SalaryRules.TryReadPercent(typed, out _));
}
