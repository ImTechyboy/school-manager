using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Data.Repositories;
using SchoolManager.Domain.Students;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TEST-052, TEST-053, TEST-238 and the edge cases of TASK-018.</summary>
public sealed class UserActionsTests : IDisposable
{
    private const string NotAllowed = "You are not allowed to do this.";

    private readonly LoginSchool _school = new();
    private readonly CurrentUser _principal;
    private readonly CurrentUser _admin;

    public UserActionsTests()
    {
        _principal = Who("principal");
        _admin = Who("admin");
    }

    public void Dispose() => _school.Dispose();

    private IReadOnlyList<UserRow> All() => _school.Data.Run(unit => Result.Success(unit.Users.List())).Value;

    private UserRow Row(string username) => All().Single(user => user.Username == username);

    private CurrentUser Who(string username)
    {
        var row = Row(username);
        return new CurrentUser(row.Id, row.DisplayName, row.Role);
    }

    private static UserDetails Details(string username, Role role = Role.Receptionist, long? staff = null) =>
        new(username, $"New {username}", role, staff);

    private Task<Result<string>> Add(CurrentUser by, UserDetails details) => new AddUserAction(_school.Data).RunAsync(by, details);

    private Task<Result> Edit(CurrentUser by, string username, Func<UserDetails, UserDetails> change)
    {
        var row = Row(username);
        return new EditUserAction(_school.Data, _school.Clock).RunAsync(
            by, row.Id, row.Version, change(new(row.Username, row.DisplayName, row.Role, row.StaffId)));
    }

    private Task<Result<string>> Reset(CurrentUser by, string username)
    {
        var row = Row(username);
        return new ResetPasswordAction(_school.Data, _school.Clock).RunAsync(by, row.Id, row.Version);
    }

    private Task<Result> SwitchOff(CurrentUser by, string username)
    {
        var row = Row(username);
        return new SwitchOffUserAction(_school.Data, _school.Clock).RunAsync(by, row.Id, row.Version);
    }

    private Task<Result<string>> SwitchOn(CurrentUser by, string username)
    {
        var row = Row(username);
        return new SwitchOnUserAction(_school.Data, _school.Clock).RunAsync(by, row.Id, row.Version);
    }

    private long History(string action) =>
        _school.Read<long>($"SELECT count(*) FROM audit_log WHERE action = '{action}' AND entity = 'app_user';");

    // TEST-052: the lines "Users" and "Reset the principal's password" of ARCHITECTURE.md section 8.
    [Theory]
    [InlineData(Role.Principal)]
    [InlineData(Role.Admin)]
    [InlineData(Role.Accountant)]
    [InlineData(Role.AdmissionClerk)]
    [InlineData(Role.Receptionist)]
    [InlineData(Role.Teacher)]
    [InlineData(Role.System)]
    public async Task Each_action_does_for_each_role_what_the_table_says(Role role)
    {
        // Not one of the people changed below, so only the role decides.
        var by = new CurrentUser(1, "Somebody", role);
        var list = await new ReadUsersAction(_school.Data).RunAsync(by);
        var seen = list.IsSuccess ? list.Value.Users.Select(user => user.Role).Distinct().ToHashSet() : [];
        await Add(_principal, Details("second", Role.Principal));

        foreach (var target in new[] { "principal", "admin", "accountant", "admissions", "reception" })
        {
            var its = Row(target).Role;
            var manages = role == Role.Principal || (role == Role.Admin && its is not (Role.Principal or Role.Admin));
            var resets = manages || (role == Role.Admin && its == Role.Principal);

            Assert.Equal(resets, seen.Contains(its));
            Same(manages, await Add(by, Details($"by-{role}-{its}", its)));
            Same(manages, await Edit(by, target, d => d with { DisplayName = $"Changed {target}" }));
            Same(resets, await Reset(by, target));
            Same(manages, await SwitchOff(by, target));
            _school.Execute($"UPDATE app_user SET is_active = 0 WHERE username = '{target}';");
            Same(manages, await SwitchOn(by, target));
            Assert.Equal(manages, Row(target).IsActive);
            _school.Execute($"UPDATE app_user SET is_active = 1 WHERE username = '{target}';");
        }

        static void Same(bool allowed, Result result)
        {
            Assert.Equal(allowed, result.IsSuccess);

            if (!allowed)
            {
                Assert.Equal(AppErrorKind.Permission, result.Error!.Kind);
                Assert.Equal(NotAllowed, result.Error.Message);
            }
        }
    }

    [Fact]
    public async Task An_admin_cannot_make_anyone_a_principal_or_an_admin()
    {
        foreach (var role in new[] { Role.Principal, Role.Admin })
        {
            Assert.Equal(NotAllowed, (await Edit(_admin, "reception", d => d with { Role = role })).Error!.Message);
        }

        Assert.Equal(Role.Receptionist, Row("reception").Role);
        Assert.Equal([Role.Accountant, Role.AdmissionClerk, Role.Receptionist, Role.Teacher], UserRules.RolesFor(_admin));
    }

    // TEST-053
    [Fact]
    public async Task The_last_active_principal_cannot_be_switched_off_or_get_another_role()
    {
        Assert.Equal("The last active principal cannot be switched off.", (await SwitchOff(_principal, "principal")).Error!.Message);
        Assert.Equal(UserRules.LastPrincipalRole, (await Edit(_principal, "principal", d => d with { Role = Role.Admin })).Error!.Message);

        // One that is switched off does not count.
        await Add(_principal, Details("second", Role.Principal));
        Assert.True((await SwitchOff(_principal, "second")).IsSuccess);
        Assert.Equal(UserRules.LastPrincipal, (await SwitchOff(_principal, "principal")).Error!.Message);
        Assert.True(Row("principal").IsActive);
    }

    [Fact]
    public async Task Nobody_switches_off_themselves_or_changes_their_own_role_but_another_principal_can()
    {
        await Add(_principal, Details("second", Role.Principal));

        Assert.Equal(UserRules.NotYourself, (await SwitchOff(_principal, "principal")).Error!.Message);
        Assert.Equal(UserRules.NotYourRole, (await Edit(_principal, "principal", d => d with { Role = Role.Admin })).Error!.Message);
        Assert.True((await SwitchOff(Who("second"), "principal")).IsSuccess);
    }

    [Fact]
    public async Task A_principal_cannot_reset_their_own_password_but_another_principals()
    {
        var before = _school.Read<string>("SELECT password_hash FROM app_user WHERE username = 'principal';");
        var refused = await Reset(_principal, "principal");

        Assert.Equal("Use the Password reset code to change your own password.", refused.Error!.Message);
        Assert.Equal(before, _school.Read<string>("SELECT password_hash FROM app_user WHERE username = 'principal';"));
        Assert.Equal(0, History("PASSWORD_RESET"));

        await Add(_principal, Details("second", Role.Principal));
        Assert.True((await Reset(_principal, "second")).IsSuccess);
        Assert.Equal(1, History("PASSWORD_RESET"));
    }

    [Fact]
    public async Task A_school_with_only_one_principal_manages_users_without_an_admin()
    {
        await SwitchOff(_principal, "admin");
        var password = (await Add(_principal, new(" meena ", "  Meena   Joshi ", Role.Accountant, null))).Value;
        var session = _school.Login.LogIn("MEENA", password).Value;

        Assert.Equal("Meena Joshi", session.User.Name);
        Assert.Equal(Role.Accountant, session.User.Role);
        Assert.True(session.MustChooseSecrets);
        Assert.Null(session.Notice);

        var next = (await Reset(_principal, "meena")).Value;
        Assert.False(_school.Login.LogIn("meena", password).IsSuccess);
        Assert.True(_school.Login.LogIn("meena", next).Value.MustChooseSecrets);
        Assert.True((await SwitchOff(_principal, "meena")).IsSuccess);
        Assert.Equal(LoginService.WrongLogin, _school.Login.LogIn("meena", next).Error!.Message);
        Assert.Equal(UserRules.IsOff, (await Reset(_principal, "meena")).Error!.Message);
        Assert.Equal(UserRules.IsOff, (await SwitchOff(_principal, "meena")).Error!.Message);
    }

    [Fact]
    public async Task A_username_is_used_once_whatever_its_capitals()
    {
        foreach (var name in new[] { "ACCOUNTANT", " accountant ", "System" })
        {
            Assert.Equal(UserRules.UsernameUsed, (await Add(_principal, Details(name))).Error!.Message);
        }

        Assert.True((await Add(_principal, Details("élodie"))).IsSuccess);
        Assert.Equal(UserRules.UsernameUsed, (await Add(_principal, Details("ÉLODIE"))).Error!.Message);
        Assert.Equal(UserRules.UsernameUsed, (await Edit(_principal, "reception", d => d with { Username = "Admin" })).Error!.Message);
        Assert.True((await Edit(_principal, "reception", d => d with { Username = "Reception" })).IsSuccess);
    }

    [Fact]
    public async Task What_is_missing_or_not_offered_is_refused()
    {
        Assert.Equal(UserRules.NoName, (await Add(_principal, new("a", " ", Role.Admin, null))).Error!.Message);
        Assert.Equal(UserRules.NoUsername, (await Add(_principal, new("\u200B", "A", Role.Admin, null))).Error!.Message);

        foreach (var role in new[] { Role.System, (Role)99 })
        {
            Assert.Equal(UserRules.NoRole, (await Add(_principal, Details("a", role))).Error!.Message);
            Assert.Equal(UserRules.NoRole, (await Edit(_principal, "reception", d => d with { Role = role })).Error!.Message);
        }
    }

    // TASK-053: a teacher login finds its classes through the staff member, so it must have one.
    [Fact]
    public async Task A_teacher_login_must_be_linked_to_a_staff_member()
    {
        Assert.Equal(UserRules.TeacherNeedsStaff, (await Add(_principal, Details("tara", Role.Teacher))).Error!.Message);

        _school.Execute("INSERT INTO staff (id, staff_no, full_name, designation, joined_on, created_at, created_by) VALUES (51, 'S0051', 'Tara', 'Teacher', '2026-04-01', '2026-04-01T09:00:00Z', 1);");
        var staff = _school.Data.Run(unit => Result.Success(unit.Users.Staff())).Value.Single(one => one.Id == 51);

        Assert.True((await Add(_principal, Details("tara", Role.Teacher, staff.Id))).IsSuccess);
        Assert.Equal(
            UserRules.TeacherNeedsStaff,
            (await Edit(_principal, "reception", d => d with { Role = Role.Teacher, StaffId = null })).Error!.Message);
    }

    [Fact]
    public async Task A_staff_member_has_one_login()
    {
        _school.Execute(
            """
            INSERT INTO staff (id, staff_no, full_name, designation, joined_on, left_on, created_at, created_by) VALUES
                (1, 'S1', 'Test Clerk', 'Clerk', '2026-04-01', NULL, '2026-04-01T00:00:00Z', 1),
                (2, 'S2', 'Test Former', 'Clerk', '2026-04-01', '2026-06-01', '2026-04-01T00:00:00Z', 1);
            """);

        Assert.True((await Edit(_principal, "reception", d => d with { StaffId = 1 })).IsSuccess);
        Assert.Equal("Test Clerk", Row("reception").StaffName);

        foreach (var staff in new long[] { 1, 2, 3 })
        {
            Assert.Equal(UserRules.StaffUsed, (await Add(_principal, Details("other", staff: staff))).Error!.Message);
        }

        // The link stays when they leave, and can be taken away.
        _school.Execute("UPDATE staff SET left_on = '2027-01-01' WHERE id = 1;");
        Assert.True((await Edit(_principal, "reception", d => d with { DisplayName = "Other" })).IsSuccess);
        Assert.Equal(1, Row("reception").StaffId);
        Assert.True((await Edit(_principal, "reception", d => d with { StaffId = null })).IsSuccess);
        Assert.Null(Row("reception").StaffId);
    }

    [Fact]
    public async Task A_newer_change_is_never_written_over()
    {
        var old = Row("reception");
        await Edit(_principal, "reception", d => d with { DisplayName = "First" });
        var details = new UserDetails("reception", "Second", Role.Receptionist, null);

        Assert.Equal(UserRules.SomeoneElse, (await new EditUserAction(_school.Data, _school.Clock)
            .RunAsync(_principal, old.Id, old.Version, details)).Error!.Message);
        Assert.Equal(UserRules.SomeoneElse, (await new ResetPasswordAction(_school.Data, _school.Clock)
            .RunAsync(_principal, old.Id, old.Version)).Error!.Message);
        Assert.Equal(UserRules.SomeoneElse, (await new SwitchOffUserAction(_school.Data, _school.Clock)
            .RunAsync(_principal, old.Id, old.Version)).Error!.Message);
        Assert.Equal(UserRules.SomeoneElse, (await new SwitchOnUserAction(_school.Data, _school.Clock)
            .RunAsync(_principal, old.Id, old.Version)).Error!.Message);
        Assert.Equal("First", Row("reception").DisplayName);
    }

    [Fact]
    public async Task The_system_user_can_be_neither_seen_nor_changed()
    {
        Assert.DoesNotContain(All(), user => user.Id == 1);
        Assert.False((await new ResetPasswordAction(_school.Data, _school.Clock).RunAsync(_principal, 1, 1)).IsSuccess);
        Assert.False((await new SwitchOffUserAction(_school.Data, _school.Clock).RunAsync(_principal, 1, 1)).IsSuccess);
        Assert.False((await new SwitchOnUserAction(_school.Data, _school.Clock).RunAsync(_principal, 1, 1)).IsSuccess);
    }

    [Fact]
    public async Task Every_change_is_in_the_history_without_the_password()
    {
        var password = (await Add(_principal, Details("meena"))).Value;
        await Edit(_principal, "meena", d => d with { Role = Role.Accountant });
        // Nothing changed, so nothing is written.
        await Edit(_principal, "meena", d => d);
        await SwitchOff(_principal, "meena");

        Assert.Equal(1, History("ADD"));
        Assert.Equal(2, History("EDIT"));
        Assert.Contains("Receptionist", _school.Read<string>("SELECT old_json FROM audit_log WHERE action = 'EDIT' ORDER BY id LIMIT 1;"));
        Assert.Contains("Accountant", _school.Read<string>("SELECT new_json FROM audit_log WHERE action = 'EDIT' ORDER BY id LIMIT 1;"));
        Assert.Equal(0, _school.Read<long>($"SELECT count(*) FROM audit_log WHERE coalesce(new_json, '') LIKE '%{password}%';"));
        Assert.Null(new HistoryRepository(_school.Database()).FirstBadRow().Value);
    }

    // TEST-238
    [Fact]
    public async Task A_user_who_is_switched_on_again_gets_a_new_password()
    {
        var old = _school.Password("reception");
        var id = Row("reception").Id;
        Assert.True((await SwitchOff(_admin, "reception")).IsSuccess);
        Assert.False(_school.Login.LogIn("reception", old).IsSuccess);

        var password = (await SwitchOn(_admin, "reception")).Value;
        Assert.Equal(id, Row("reception").Id);
        Assert.Equal(LoginService.WrongLogin, _school.Login.LogIn("reception", old).Error!.Message);
        Assert.True(_school.Login.LogIn("reception", password).Value.MustChooseSecrets);
        Assert.Equal(UserRules.IsOn, (await SwitchOn(_admin, "reception")).Error!.Message);

        Assert.Equal(2, History("EDIT"));
        Assert.Equal(1, _school.Read<long>("SELECT count(*) FROM audit_log WHERE action = 'EDIT' AND new_json LIKE '%\"active\":false%';"));
        Assert.Equal(1, _school.Read<long>("SELECT count(*) FROM audit_log WHERE action = 'EDIT' AND new_json LIKE '%\"active\":true%';"));
        Assert.Equal(0, _school.Read<long>($"SELECT count(*) FROM audit_log WHERE coalesce(new_json, '') LIKE '%{password}%';"));

        await Add(_principal, Details("second", Role.Principal));
        await SwitchOff(_principal, "second");
        Assert.Equal(NotAllowed, (await SwitchOn(_admin, "second")).Error!.Message);
        Assert.False(Row("second").IsActive);
        Assert.True((await SwitchOn(_principal, "second")).IsSuccess);
    }

    [Fact]
    public async Task A_reset_ends_the_wait_after_wrong_passwords()
    {
        for (var i = 0; i < 6; i++)
        {
            _school.Login.LogIn("accountant", "wrong password");
        }

        var password = (await Reset(_admin, "accountant")).Value;
        Assert.True(_school.Login.LogIn("accountant", password).IsSuccess);
    }

    // DEC-33: told at the next login, until they have chosen their own password.
    [Fact]
    public async Task A_principal_is_told_who_reset_their_password()
    {
        _school.Login.LogIn("principal", _school.Password("principal"));
        var password = (await Reset(_admin, "principal")).Value;
        var first = _school.Login.LogIn("principal", password).Value;

        Assert.StartsWith("Test admin reset your password on 10 Mar 2027, ", first.Notice, StringComparison.Ordinal);

        // Closed before choosing: whoever comes next is told again.
        var again = _school.Login.LogIn("principal", password).Value;
        Assert.NotNull(again.Notice);
        Assert.True(_school.Login.ChooseSecrets(again, "my own password", "2468").IsSuccess);
        Assert.Null(_school.Login.LogIn("principal", "my own password").Value.Notice);
    }

    [Fact]
    public async Task A_principal_who_then_uses_the_reset_code_is_told_too()
    {
        await Reset(_admin, "principal");
        Assert.True(new RecoveryCodeService(_school.Data, _school.Clock)
            .Reset("principal", _school.Made.ResetCode, "my own password").IsSuccess);

        var session = _school.Login.LogIn("principal", "my own password").Value;
        Assert.False(session.MustChooseSecrets);
        Assert.Contains("Test admin reset your password", session.Notice, StringComparison.Ordinal);
        Assert.Null(_school.Login.LogIn("principal", "my own password").Value.Notice);
    }

    // BUG-147: somebody else may have used the given password, so that login told nobody.
    [Fact]
    public async Task A_principal_is_told_even_after_someone_else_used_the_given_password()
    {
        var given = (await Reset(_admin, "principal")).Value;
        Assert.NotNull(_school.Login.LogIn("principal", given).Value.Notice);
        Assert.True(new RecoveryCodeService(_school.Data, _school.Clock)
            .Reset("principal", _school.Made.ResetCode, "my own password").IsSuccess);

        Assert.Contains("Test admin reset your password",
            _school.Login.LogIn("principal", "my own password").Value.Notice, StringComparison.Ordinal);
        Assert.Null(_school.Login.LogIn("principal", "my own password").Value.Notice);
    }

    // BUG-141
    [Fact]
    public async Task A_reset_that_was_told_is_not_told_again_after_a_later_one()
    {
        await Reset(_admin, "principal");
        await Add(_principal, Details("second", Role.Principal));
        Assert.True(new RecoveryCodeService(_school.Data, _school.Clock)
            .Reset("principal", _school.Made.ResetCode, "my own password").IsSuccess);
        Assert.Contains("Test admin reset", _school.Login.LogIn("principal", "my own password").Value.Notice, StringComparison.Ordinal);

        var password = (await Reset(Who("second"), "principal")).Value;

        // Told until they choose, and only of the new one.
        for (var i = 0; i < 2; i++)
        {
            var notice = _school.Login.LogIn("principal", password).Value.Notice;
            Assert.StartsWith("New second reset your password", notice, StringComparison.Ordinal);
            Assert.DoesNotContain("Test admin", notice, StringComparison.Ordinal);
        }
    }

    // Closed before choosing a PIN, then the reset code: the admin's reset has not been told yet.
    [Fact]
    public async Task A_new_principal_who_uses_the_reset_code_is_told_of_the_reset_before_it()
    {
        await Add(_principal, Details("second", Role.Principal));
        await Reset(_admin, "second");
        Assert.True(new RecoveryCodeService(_school.Data, _school.Clock)
            .Reset("second", _school.Made.ResetCode, "my own password").IsSuccess);

        Assert.Contains("Test admin reset", _school.Login.LogIn("second", "my own password").Value.Notice, StringComparison.Ordinal);
        Assert.Null(_school.Login.LogIn("second", "my own password").Value.Notice);
    }

    // BUG-145
    [Fact]
    public void A_principal_is_not_told_of_their_own_reset()
    {
        Assert.True(new RecoveryCodeService(_school.Data, _school.Clock)
            .Reset("principal", _school.Made.ResetCode, "my own password").IsSuccess);

        Assert.Null(_school.Login.LogIn("principal", "my own password").Value.Notice);
    }

    // BUG-143, and DEC-33 for a principal who is switched on again.
    [Fact]
    public async Task Switch_on_is_a_reset_in_the_history_and_the_principal_is_told()
    {
        await Add(_principal, Details("second", Role.Principal));
        await SwitchOff(_principal, "second");
        var password = (await SwitchOn(_principal, "second")).Value;

        Assert.Equal(1, History("PASSWORD_RESET"));
        Assert.StartsWith("Test principal reset your password", _school.Login.LogIn("second", password).Value.Notice, StringComparison.Ordinal);
    }

    // BUG-139: a username is tidied when it is saved, so it is tidied when it is typed too.
    [Theory]
    [InlineData("asha  rao")]
    [InlineData("\tasha\u200B rao ")]
    [InlineData("ल\u095Cका")]
    [InlineData("\u095Boya")]
    public async Task A_username_logs_in_as_it_was_typed_for_the_new_user(string typed)
    {
        var password = (await Add(_principal, Details(typed, Role.Principal))).Value;

        Assert.True(_school.Login.LogIn(typed, password).IsSuccess);
        Assert.True(_school.Login.LogIn(TextCleaner.Clean(typed), password).IsSuccess);
        Assert.True(new RecoveryCodeService(_school.Data, _school.Clock)
            .Reset(typed, _school.Made.ResetCode, "my own password").IsSuccess);
        Assert.True(_school.Login.LogIn(typed, "my own password").IsSuccess);
        Assert.Equal(UserRules.UsernameUsed, (await Add(_principal, Details(typed))).Error!.Message);
    }

    [Fact]
    public async Task A_lock_screen_still_opens_after_the_username_was_changed()
    {
        var session = new SessionLock(_school.Login);
        session.Start(_school.Login.LogIn("principal", _school.Password("principal")).Value);
        await Edit(_principal, "principal", d => d with { Username = "head" });
        session.Lock();

        Assert.True(session.UnlockWithPassword(_school.Password("principal")).IsSuccess);
    }
}
