using SchoolManager.Application.Common;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TEST-135 and the acceptance criteria and edge cases of TASK-052.</summary>
public sealed class StaffActionsTests : IDisposable
{
    private readonly LoginSchool _school = new();

    public void Dispose() => _school.Dispose();

    private CurrentUser Who(string username)
    {
        var row = _school.Data.Run(unit => Result.Success(unit.Users.List())).Value.Single(user => user.Username == username);
        return new CurrentUser(row.Id, row.DisplayName, row.Role);
    }

    private static StaffDetails Details(string name = "Sunita Verma", string? phone = "98765 43210") =>
        new(name, null, "Teacher", phone, "Main road", new DateOnly(1990, 4, 2), new DateOnly(2020, 4, 1));

    private static StaffBank Bank() => new("State Bank", "123456789012", "sbin0001234", "abcde1234f", "123456789012", "1234567890");

    private AddStaffAction Add => new(_school.Data, _school.Clock);

    private async Task<long> Added(string name = "Sunita Verma", StaffBank? bank = null)
    {
        var added = await Add.RunAsync(Who("principal"), Details(name), bank);
        Assert.True(added.IsSuccess, added.Error?.Message);
        return added.Value;
    }

    private StaffRow Row(long id) => _school.Data.Run(unit => Result.Success(unit.Staff.Get(id)!)).Value;

    private long Count(string action) => _school.Read<long>($"SELECT count(*) FROM audit_log WHERE entity = 'staff' AND action = '{action}';");

    [Fact]
    public async Task A_new_staff_member_gets_the_next_staff_number_and_a_tidy_phone()
    {
        var first = await Added();
        var second = await Added("Rakesh Kumar");

        Assert.Equal("S0001", Row(first).StaffNo);
        Assert.Equal("S0002", Row(second).StaffNo);
        Assert.Equal("9876543210", Row(first).Details.Phone);
        Assert.Equal(1, Count("ADD") - 1);
    }

    [Theory]
    [InlineData("", "Teacher", StaffRules.NoName)]
    [InlineData("A", "", StaffRules.NoDesignation)]
    public async Task Missing_boxes_are_refused(string name, string job, string message)
    {
        var result = await Add.RunAsync(Who("principal"), Details(name) with { Designation = job });

        Assert.Equal(message, result.Error!.Message);
    }

    [Fact]
    public async Task Dates_and_numbers_are_checked()
    {
        var principal = Who("principal");

        Assert.Equal(StaffRules.WrongPhone, (await Add.RunAsync(principal, Details(phone: "123"))).Error!.Message);
        Assert.Equal(
            StaffRules.BornAfterJoining,
            (await Add.RunAsync(principal, Details() with { DateOfBirth = new DateOnly(2021, 1, 1) })).Error!.Message);
        Assert.Equal(StaffRules.NoJoinDate, (await Add.RunAsync(principal, Details() with { JoinedOn = null })).Error!.Message);
        Assert.Equal(StaffRules.WrongPan, (await Add.RunAsync(principal, Details(), Bank() with { Pan = "123" })).Error!.Message);
        Assert.Equal(StaffRules.WrongUan, (await Add.RunAsync(principal, Details(), Bank() with { Uan = "12" })).Error!.Message);
    }

    // TEST-135: ARCHITECTURE.md section 8. Only roles that see salaries get bank and tax numbers.
    [Theory]
    [InlineData("principal", true)]
    [InlineData("accountant", true)]
    [InlineData("admin", false)]
    public async Task Bank_and_tax_numbers_come_only_for_the_allowed_roles(string username, bool sees)
    {
        var id = await Added(bank: Bank());

        var profile = await new ReadStaffProfileAction(_school.Data).RunAsync(Who(username), id);

        Assert.True(profile.IsSuccess);
        Assert.Equal(sees, profile.Value.Bank is not null);

        if (sees)
        {
            Assert.Equal("SBIN0001234", profile.Value.Bank!.BankIfsc);
            Assert.Equal("ABCDE1234F", profile.Value.Bank.Pan);
        }
    }

    [Theory]
    [InlineData("admissions")]
    [InlineData("reception")]
    public async Task Roles_without_staff_details_get_nothing(string username)
    {
        var id = await Added(bank: Bank());
        var user = Who(username);

        Assert.False((await new ReadStaffAction(_school.Data).RunAsync(user)).IsSuccess);
        Assert.False((await new ReadStaffProfileAction(_school.Data).RunAsync(user, id)).IsSuccess);
        Assert.False((await Add.RunAsync(user, Details("Another"))).IsSuccess);
    }

    [Fact]
    public async Task The_list_holds_no_bank_number_for_anyone()
    {
        await Added(bank: Bank());

        foreach (var username in new[] { "principal", "admin", "accountant" })
        {
            var list = await new ReadStaffAction(_school.Data).RunAsync(Who(username));
            Assert.True(list.IsSuccess);
            Assert.DoesNotContain("123456789012", list.Value.Staff.Single().ToString());
        }
    }

    [Fact]
    public async Task An_admin_may_add_and_edit_but_never_touches_bank_numbers()
    {
        var admin = Who("admin");
        var edit = new EditStaffAction(_school.Data, _school.Clock);
        var id = await Added(bank: Bank());

        Assert.False((await Add.RunAsync(admin, Details("Another"), Bank())).IsSuccess);
        Assert.True((await Add.RunAsync(admin, Details("Another"))).IsSuccess);

        var row = Row(id);
        var saved = await edit.RunAsync(admin, id, row.Version, row.Details with { Designation = "Clerk" });
        Assert.True(saved.IsSuccess);
        Assert.False((await edit.RunAsync(admin, id, Row(id).Version, row.Details, Bank())).IsSuccess);

        var profile = await new ReadStaffProfileAction(_school.Data).RunAsync(Who("principal"), id);
        Assert.Equal("Clerk", profile.Value.Staff.Details.Designation);
        Assert.Equal("123456789012", profile.Value.Bank!.BankAccount);
    }

    [Fact]
    public async Task The_history_keeps_no_bank_number()
    {
        var id = await Added(bank: Bank());
        var row = Row(id);

        await new EditStaffAction(_school.Data, _school.Clock).RunAsync(
            Who("principal"), id, row.Version, row.Details, Bank() with { BankAccount = "999999999999" });

        Assert.Equal(0, _school.Read<long>(
            "SELECT count(*) FROM audit_log WHERE new_json LIKE '%999999999999%' OR new_json LIKE '%ABCDE1234F%';"));
        Assert.Equal(1, Count("EDIT"));
    }

    [Fact]
    public async Task Someone_elses_change_is_noticed()
    {
        var id = await Added();
        var row = Row(id);
        var edit = new EditStaffAction(_school.Data, _school.Clock);

        Assert.True((await edit.RunAsync(Who("principal"), id, row.Version, row.Details with { Designation = "Clerk" })).IsSuccess);
        var late = await edit.RunAsync(Who("principal"), id, row.Version, row.Details with { Designation = "Cook" });

        Assert.Equal(StaffRules.SomeoneElse, late.Error!.Message);
    }

    private async Task<string> LoginFor(long staffId, Role role = Role.Accountant, string username = "sunita")
    {
        var made = await new AddUserAction(_school.Data).RunAsync(
            Who("principal"), new UserDetails(username, "Sunita", role, staffId));
        Assert.True(made.IsSuccess, made.Error?.Message);
        return username;
    }

    private Task<Result> Leave(string by, long id, bool switchOff, DateOnly? on = null) =>
        new MarkStaffLeftAction(_school.Data, _school.Clock).RunAsync(
            Who(by), id, Row(id).Version, on ?? new DateOnly(2027, 3, 1), "Moved away", switchOff);

    [Fact]
    public async Task A_staff_member_who_leaves_is_kept_and_the_login_goes_off_when_asked()
    {
        var id = await Added();
        var username = await LoginFor(id);

        Assert.True((await Leave("principal", id, switchOff: true)).IsSuccess);

        Assert.Equal(new DateOnly(2027, 3, 1), Row(id).LeftOn);
        Assert.False(Row(id).LoginActive);
        Assert.Equal(1, _school.Read<long>("SELECT count(*) FROM staff;"));
        Assert.Equal(1, Count("LEFT"));
        Assert.Equal(0, _school.Read<long>($"SELECT is_active FROM app_user WHERE username = '{username}';"));
    }

    [Fact]
    public async Task The_login_stays_on_if_the_answer_was_to_keep_it()
    {
        var id = await Added();
        await LoginFor(id);

        Assert.True((await Leave("principal", id, switchOff: false)).IsSuccess);

        Assert.True(Row(id).LoginActive);
    }

    [Fact]
    public async Task Leaving_dates_are_checked_and_a_second_leaving_is_refused()
    {
        var id = await Added();

        Assert.Equal(StaffRules.FutureLeaveDate, (await Leave("principal", id, false, new DateOnly(2027, 4, 1))).Error!.Message);
        Assert.Equal(StaffRules.LeftBeforeJoining, (await Leave("principal", id, false, new DateOnly(2019, 1, 1))).Error!.Message);
        Assert.True((await Leave("principal", id, false)).IsSuccess);
        Assert.Equal(StaffRules.HasLeft, (await Leave("principal", id, false)).Error!.Message);
    }

    // TEST-135: the same table for every role, from RolePermissions.
    [Theory]
    [InlineData(Role.Principal, true, true)]
    [InlineData(Role.Admin, false, false)]
    [InlineData(Role.Accountant, true, false)]
    [InlineData(Role.AdmissionClerk, false, false)]
    [InlineData(Role.Receptionist, false, false)]
    [InlineData(Role.Teacher, false, false)]
    [InlineData(Role.System, false, false)]
    public void Bank_rights_are_the_same_for_each_role(Role role, bool sees, bool changes)
    {
        var user = new CurrentUser(99, "Somebody", role);

        Assert.Equal(sees, StaffRules.SeesBank(user));
        Assert.Equal(changes, StaffRules.MayEditBank(user));
    }

    [Fact]
    public async Task The_last_principals_login_cannot_be_switched_off_or_unlinked()
    {
        var id = await Added();
        var principal = Who("principal");
        _school.Execute($"UPDATE app_user SET staff_id = {id} WHERE id = {principal.Id};");

        var left = await Leave("principal", id, switchOff: true);
        var unlinked = await new LinkStaffLoginAction(_school.Data, _school.Clock).RunAsync(principal, id, null);

        Assert.Equal(StaffRules.OnlyPrincipalLeft, left.Error!.Message);
        Assert.Equal(StaffRules.LastPrincipalLinked, unlinked.Error!.Message);
        Assert.Null(Row(id).LeftOn);
        Assert.Equal(principal.Id, Row(id).UserId);
    }

    [Fact]
    public async Task The_only_principal_cannot_switch_off_their_own_login_by_leaving()
    {
        var id = await Added();
        var principal = _school.Data.Run(unit => Result.Success(unit.Users.List())).Value.Single(user => user.Username == "principal");
        _school.Execute($"UPDATE app_user SET staff_id = {id} WHERE id = {principal.Id};");

        var refused = await Leave("principal", id, switchOff: true);

        Assert.Equal(StaffRules.OnlyPrincipalLeft, refused.Error!.Message);
        Assert.Null(Row(id).LeftOn);
    }

    // BUG-273, TEST-135: the only principal is never marked as left, whoever does it and whatever is done
    // with the login. With two active principals, one of them can still be marked as left.
    [Theory]
    [InlineData("principal", true)]
    [InlineData("principal", false)]
    [InlineData("admin", true)]
    [InlineData("admin", false)]
    public async Task The_only_principal_cannot_be_marked_as_left_with_or_without_the_login_switched_off(string by, bool switchOff)
    {
        var id = await Added();
        var principal = Who("principal");
        _school.Execute($"UPDATE app_user SET staff_id = {id} WHERE id = {principal.Id};");

        var refused = await Leave(by, id, switchOff);

        Assert.False(refused.IsSuccess);
        Assert.Null(Row(id).LeftOn);
        Assert.Equal(principal.Id, Row(id).UserId);
    }

    [Fact]
    public async Task With_two_active_principals_one_of_them_can_be_marked_as_left()
    {
        var id = await Added();
        await LoginFor(id, Role.Principal, "heads");

        var left = await Leave("principal", id, switchOff: false);

        Assert.True(left.IsSuccess, left.Error?.Message);
        Assert.NotNull(Row(id).LeftOn);
    }

    // DEC-114: a principal who has left but still has a login does not count as a working principal.
    [Fact]
    public async Task A_principal_who_has_left_does_not_count_as_another_working_principal()
    {
        var id = await Added();
        await LoginFor(id, Role.Principal, "heads");
        Assert.True((await Leave("principal", id, switchOff: false)).IsSuccess);

        var first = _school.Data.Run(unit => Result.Success(unit.Users.List().First(user => user.Username == "principal"))).Value;
        var refused = await new SwitchOffUserAction(_school.Data, _school.Clock).RunAsync(Who("heads"), first.Id, first.Version);

        Assert.False(refused.IsSuccess);
        Assert.Equal(UserRules.LastPrincipal, refused.Error!.Message);
    }

    // BUG-279, TEST-135: the only working principal cannot be unlinked from the user screen and then be marked as left.
    [Fact]
    public async Task The_only_working_principal_cannot_be_unlinked_from_the_user_screen()
    {
        var id = await Added();
        await LoginFor(id, Role.Principal, "heads");
        var users = _school.Data.Run(unit => Result.Success(unit.Users.List())).Value;
        var first = users.First(user => user.Username == "principal");
        var heads = users.First(user => user.Username == "heads");

        // With two working principals, the link can be changed. It is put back here.
        var edit = new EditUserAction(_school.Data, _school.Clock);
        var changed = await edit.RunAsync(Who("principal"), heads.Id, heads.Version, new UserDetails(heads.Username, heads.DisplayName, heads.Role, null));
        Assert.True(changed.IsSuccess, changed.Error?.Message);
        heads = _school.Data.Run(unit => Result.Success(unit.Users.List())).Value.First(user => user.Username == "heads");
        var relinked = await edit.RunAsync(Who("principal"), heads.Id, heads.Version, new UserDetails(heads.Username, heads.DisplayName, heads.Role, id));
        Assert.True(relinked.IsSuccess, relinked.Error?.Message);

        // Now the other principal is switched off, and "heads" is the only working one.
        var off = await new SwitchOffUserAction(_school.Data, _school.Clock).RunAsync(Who("heads"), first.Id, first.Version);
        Assert.True(off.IsSuccess, off.Error?.Message);
        heads = _school.Data.Run(unit => Result.Success(unit.Users.List())).Value.First(user => user.Username == "heads");
        var refused = await edit.RunAsync(Who("heads"), heads.Id, heads.Version, new UserDetails(heads.Username, heads.DisplayName, heads.Role, null));

        Assert.False(refused.IsSuccess);
        Assert.Equal(StaffRules.LastPrincipalLinked, refused.Error!.Message);
        Assert.Equal(id, _school.Data.Run(unit => Result.Success(unit.Users.List())).Value.First(user => user.Username == "heads").StaffId);
    }

    [Fact]
    public async Task An_admin_cannot_switch_off_a_principals_login_by_marking_them_left()
    {
        var id = await Added();
        await LoginFor(id, Role.Principal, "heads");

        var refused = await Leave("admin", id, switchOff: true);

        Assert.False(refused.IsSuccess);
        Assert.Null(Row(id).LeftOn);
    }

    [Fact]
    public async Task A_staff_member_who_rejoins_keeps_the_number_and_the_history()
    {
        var id = await Added();
        var number = Row(id).StaffNo;
        await Leave("principal", id, false);
        var rejoin = new RejoinStaffAction(_school.Data, _school.Clock);

        Assert.Equal(
            StaffRules.BackBeforeLeaving,
            (await rejoin.RunAsync(Who("principal"), id, Row(id).Version, new DateOnly(2027, 2, 1))).Error!.Message);
        Assert.True((await rejoin.RunAsync(Who("principal"), id, Row(id).Version, new DateOnly(2027, 3, 10))).IsSuccess);

        Assert.Null(Row(id).LeftOn);
        Assert.Equal(new DateOnly(2027, 3, 10), Row(id).Details.JoinedOn);
        Assert.Equal(number, Row(id).StaffNo);
        Assert.Equal(1, Count("LEFT"));
        Assert.Equal(1, Count("BACK"));
        Assert.Equal(
            StaffRules.HasNotLeft,
            (await rejoin.RunAsync(Who("principal"), id, Row(id).Version, new DateOnly(2027, 3, 10))).Error!.Message);
    }

    [Fact]
    public async Task A_staff_member_is_linked_to_one_login_and_the_link_can_be_removed()
    {
        var first = await Added();
        var second = await Added("Rakesh Kumar");
        var user = (await new AddUserAction(_school.Data).RunAsync(
            Who("principal"), new UserDetails("sunita", "Sunita", Role.Accountant, null))).IsSuccess
            ? _school.Data.Run(unit => Result.Success(unit.Users.List())).Value.Single(row => row.Username == "sunita").Id
            : 0;
        var link = new LinkStaffLoginAction(_school.Data, _school.Clock);

        Assert.True((await link.RunAsync(Who("principal"), first, user)).IsSuccess);
        Assert.Equal(user, Row(first).UserId);
        Assert.Equal(StaffRules.LoginUsed, (await link.RunAsync(Who("principal"), second, user)).Error!.Message);

        Assert.True((await link.RunAsync(Who("principal"), first, null)).IsSuccess);
        Assert.Null(Row(first).UserId);
        Assert.True((await link.RunAsync(Who("principal"), second, user)).IsSuccess);
    }

    [Fact]
    public async Task A_staff_member_who_left_gets_no_new_link()
    {
        var id = await Added();
        await Leave("principal", id, false);

        var linked = await new LinkStaffLoginAction(_school.Data, _school.Clock).RunAsync(Who("principal"), id, Who("accountant").Id);

        Assert.Equal(StaffRules.LeftCannotLink, linked.Error!.Message);
    }

    // The same rule as for users: an admin may not give a principal or an admin a link.
    [Fact]
    public async Task An_admin_cannot_link_a_principal_or_an_admin()
    {
        var id = await Added();
        var link = new LinkStaffLoginAction(_school.Data, _school.Clock);

        Assert.False((await link.RunAsync(Who("admin"), id, Who("principal").Id)).IsSuccess);
        Assert.False((await link.RunAsync(Who("admin"), id, Who("admin").Id)).IsSuccess);
        Assert.True((await link.RunAsync(Who("admin"), id, Who("accountant").Id)).IsSuccess);
    }

    // BUG-245: a refused login saves nothing, and uses no staff number.
    [Fact]
    public async Task A_refused_login_saves_no_staff_member_and_uses_no_number()
    {
        var admin = Who("admin");
        var refused = await Add.RunAsync(admin, Details("Another"), null, new LoginSet(Who("principal").Id));

        Assert.Equal(StaffRules.NotYourLogin, refused.Error!.Message);
        Assert.Equal(0, _school.Read<long>("SELECT count(*) FROM staff;"));

        var saved = await Add.RunAsync(admin, Details("Another"), null, new LoginSet(Who("accountant").Id));
        Assert.True(saved.IsSuccess);
        Assert.Equal("S0001", Row(saved.Value).StaffNo);
        Assert.Equal(Who("accountant").Id, Row(saved.Value).UserId);
    }

    [Fact]
    public async Task A_refused_login_on_an_edit_leaves_the_details_as_they_were()
    {
        var id = await Added();
        var row = Row(id);
        var edit = new EditStaffAction(_school.Data, _school.Clock);

        var refused = await edit.RunAsync(
            Who("admin"), id, row.Version, row.Details with { Designation = "Clerk" }, null, new LoginSet(Who("principal").Id));

        Assert.False(refused.IsSuccess);
        Assert.Equal("Teacher", Row(id).Details.Designation);
        Assert.Equal(row.Version, Row(id).Version);
        Assert.True((await edit.RunAsync(
            Who("admin"), id, row.Version, row.Details with { Designation = "Clerk" }, null, new LoginSet(Who("accountant").Id))).IsSuccess);
        Assert.Equal(("Clerk", Who("accountant").Id), (Row(id).Details.Designation, Row(id).UserId!.Value));
    }

    // BUG-247: the history names the login, not a number that reads as a staff member.
    [Fact]
    public async Task The_link_row_in_the_history_holds_the_username()
    {
        var id = await Added();
        await new LinkStaffLoginAction(_school.Data, _school.Clock).RunAsync(Who("principal"), id, Who("accountant").Id);

        var row = _school.Read<string>("SELECT new_json FROM audit_log WHERE entity = 'staff' AND action = 'LINK';");

        Assert.Contains("\"login\":\"accountant\"", row);
        Assert.DoesNotContain("staffId", row);
    }

    // BUG-251: nobody is offered, or shown, a login they may not see in Users.
    [Theory]
    [InlineData("principal", 5, true)]
    [InlineData("admin", 3, false)]
    [InlineData("accountant", 0, false)]
    public async Task The_list_gives_only_the_logins_the_role_may_see(string username, int logins, bool seesPrincipalLogin)
    {
        var id = await Added();
        await new LinkStaffLoginAction(_school.Data, _school.Clock).RunAsync(Who("principal"), id, Who("principal").Id);

        var list = await new ReadStaffAction(_school.Data).RunAsync(Who(username));

        Assert.Equal(logins, list.Value.Logins.Count);
        Assert.Equal(seesPrincipalLogin, list.Value.Staff.Single().Username is not null);
    }

    // BUG-269, TEST-135: an admin does not see a principal's login and does not change it, but may still
    // save the details of that staff member. The link stays as it was.
    [Fact]
    public async Task An_admin_can_save_a_staff_member_whose_login_is_a_principals_and_the_link_stays()
    {
        var id = await Added();
        await new LinkStaffLoginAction(_school.Data, _school.Clock).RunAsync(Who("principal"), id, Who("principal").Id);
        var row = Row(id);

        var saved = await new EditStaffAction(_school.Data, _school.Clock).RunAsync(
            Who("admin"), id, row.Version, row.Details with { Designation = "Clerk" });

        Assert.True(saved.IsSuccess, saved.Error?.Message);
        Assert.Equal(("Clerk", Who("principal").Id), (Row(id).Details.Designation, Row(id).UserId));

        // Choosing another login for them is still refused: the principal's link is not the admin's to change.
        var swapped = await new EditStaffAction(_school.Data, _school.Clock).RunAsync(
            Who("admin"), id, Row(id).Version, row.Details, null, new LoginSet(Who("accountant").Id));
        Assert.False(swapped.IsSuccess);
        Assert.Equal(Who("principal").Id, Row(id).UserId);
    }

    // BUG-259
    [Fact]
    public async Task A_staff_member_who_left_cannot_be_given_a_joining_day_after_leaving()
    {
        var id = await Added();
        await Leave("principal", id, false);
        var row = Row(id);

        var refused = await new EditStaffAction(_school.Data, _school.Clock).RunAsync(
            Who("principal"), id, row.Version, row.Details with { JoinedOn = new DateOnly(2027, 3, 5) });

        Assert.Equal(StaffRules.JoinedAfterLeaving, refused.Error!.Message);
    }

    // TEST-135: the bank numbers of a staff member who left can still be corrected, by the Principal only.
    [Fact]
    public async Task A_staff_member_who_left_can_have_the_bank_corrected_by_the_principal_only()
    {
        var id = await Added(bank: Bank());
        await Leave("principal", id, false);
        var row = Row(id);
        var edit = new EditStaffAction(_school.Data, _school.Clock);

        Assert.False((await edit.RunAsync(Who("admin"), id, row.Version, row.Details, Bank() with { BankAccount = "999999999999" })).IsSuccess);
        Assert.False((await edit.RunAsync(Who("accountant"), id, row.Version, row.Details)).IsSuccess);
        Assert.Equal(
            StaffRules.LeftOnlyBank,
            (await edit.RunAsync(Who("principal"), id, row.Version, row.Details with { Designation = "Cook" })).Error!.Message);

        Assert.True((await edit.RunAsync(Who("principal"), id, row.Version, row.Details, Bank() with { BankAccount = "999999999999" })).IsSuccess);

        var profile = await new ReadStaffProfileAction(_school.Data).RunAsync(Who("accountant"), id);
        Assert.Equal("999999999999", profile.Value.Bank!.BankAccount);
        Assert.Equal("Teacher", profile.Value.Staff.Details.Designation);
    }
}
