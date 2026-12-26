using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Data.Backup;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Keys;
using SchoolManager.TestSchool;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>A school made by <c>TestSchool</c>, with a clock and a running timer that tests move.</summary>
internal sealed class LoginSchool : IDisposable
{
    public LoginSchool()
    {
        Made = SchoolMaker.Make(Root, Protector, Clock, "1.0.0")!;
        Keys = new KeyStore(Path.Combine(Root, "keys"), Protector);
        Data = new UnitOfWorkFactory(Database(), Clock);
        Login = new LoginService(Data, Clock, Timer);
    }

    public string Root { get; } = Directory.CreateTempSubdirectory("login-test-").FullName;

    public TestPc.TestProtector Protector { get; } = new();

    public Hands Clock { get; } = new() { UtcNow = new(2027, 3, 10, 9, 0, 0, TimeSpan.Zero) };

    public Stopped Timer { get; } = new();

    public MadeSchool Made { get; }

    public KeyStore Keys { get; }

    public IUnitOfWorkFactory Data { get; }

    public LoginService Login { get; }

    public string DatabasePath => Path.Combine(Root, "data", "school.db");

    public DbConnectionFactory Database() => new(DatabasePath, new KeyStore(Path.Combine(Root, "keys"), Protector).OpenForWindowsUser());

    public MadeUser User(string username) => Made.Users.Single(user => user.Username == username);

    public string Password(string username) => User(username).Password;

    /// <summary>Time passes, on the clock and on the running timer alike.</summary>
    public void Pass(int minutes)
    {
        Clock.UtcNow = Clock.UtcNow.AddMinutes(minutes);
        Timer.Ticks += TimeSpan.FromMinutes(minutes).Ticks;
    }

    public void Execute(string sql)
    {
        using var connection = Database().Open();
        Dapper.SqlMapper.Execute(connection, sql);
    }

    public T Read<T>(string sql)
    {
        using var connection = Database().Open();
        return Dapper.SqlMapper.ExecuteScalar<T>(connection, sql)!;
    }

    public void Dispose() => Directory.Delete(Root, recursive: true);

    internal sealed class Hands : IClock
    {
        public DateTimeOffset UtcNow { get; set; }

        public DateOnly Today => DateOnly.FromDateTime(UtcNow.ToLocalTime().DateTime);
    }

    internal sealed class Stopped : TimeProvider
    {
        public long Ticks { get; set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Ticks;
    }
}

/// <summary>TEST-049, TEST-050, TEST-218 and the rules behind the login (TASK-017 part 1).</summary>
public sealed class LoginTests : IDisposable
{
    private const string Wrong = "Username or password is wrong.";
    private const string Wait1 = "Too many tries. Wait 1 minute.";

    private readonly LoginSchool _school = new();

    public void Dispose() => _school.Dispose();

    private Result<Session> LogIn(string username, string password) => _school.Login.LogIn(username, password);

    private Result<Session> Right(string username) => LogIn(username, _school.Password(username));

    private Result<Session> Mistake(string username = "principal") => LogIn(username, "not the password");

    private void Mistakes(int count, string username = "principal")
    {
        for (var mistake = 0; mistake < count; mistake++)
        {
            Mistake(username);
        }
    }

    [Fact]
    public void The_right_password_logs_in_and_is_written_to_the_history()
    {
        var session = LogIn(" PRINCIPAL ", _school.Password("principal")).Value;

        Assert.Equal(Role.Principal, session.User.Role);
        Assert.False(session.MustChooseSecrets);
        Assert.True(Right("accountant").Value.MustChooseSecrets);
        Assert.Equal(2, _school.Read<long>("SELECT count(*) FROM audit_log WHERE action = 'LOGIN';"));
    }

    [Theory]
    [InlineData("principal", "not the password")]
    [InlineData("nobody", "test-principal-1")]
    [InlineData("system", "")]
    [InlineData("", "test-principal-1")]
    public void A_wrong_login_never_says_which_part_is_wrong(string username, string password) =>
        Assert.Equal(Wrong, LogIn(username, password).Error!.Message);

    [Fact]
    public void A_switched_off_user_and_a_teacher_with_teacher_logins_off_are_refused()
    {
        _school.Execute("UPDATE app_user SET is_active = 0 WHERE username = 'admin';");
        _school.Execute("UPDATE app_user SET role = 'TEACHER' WHERE username = 'reception';");

        Assert.Equal(Wrong, Right("admin").Error!.Message);
        Assert.Equal(Wrong, Right("reception").Error!.Message);

        _school.Execute("UPDATE app_setting SET value = 'ON' WHERE key = 'security.teacher_logins';");
        Assert.True(Right("reception").IsSuccess);
    }

    [Fact]
    public void Five_wrong_PINs_then_five_wrong_passwords_stop_the_PIN_and_start_a_doubling_wait()
    {
        var id = Right("principal").Value.User.Id;

        Assert.Equal("Wrong PIN. 4 tries left.", _school.Login.CheckPin(id, "0000").Error!.Message);
        Assert.Equal("Wrong PIN. 3 tries left.", _school.Login.CheckPin(id, "0000").Error!.Message);
        _school.Login.CheckPin(id, "0000");
        Assert.Equal("Wrong PIN. 1 try left.", _school.Login.CheckPin(id, "0000").Error!.Message);
        Assert.Equal(LoginService.EnterPassword, _school.Login.CheckPin(id, "0000").Error!.Message);
        Assert.Equal(LoginService.EnterPassword, _school.Login.CheckPin(id, "1111").Error!.Message);

        Mistakes(4);
        Assert.Equal(Wait1, Mistake().Error!.Message);
        Assert.Equal(Wait1, Right("principal").Error!.Message);

        foreach (var (passed, next) in new[] { (1, 2), (2, 4), (4, 8), (8, 15), (15, 15) })
        {
            _school.Pass(passed);
            Assert.Equal($"Too many tries. Wait {next} minutes.", Mistake().Error!.Message);
        }

        _school.Pass(15);
        Assert.True(Right("principal").IsSuccess);
        Assert.True(_school.Login.CheckPin(id, "1111").IsSuccess);
        Assert.Equal(Wrong, Mistake().Error!.Message);
    }

    [Fact]
    public void The_wait_is_still_there_after_a_restart()
    {
        Mistakes(5);

        var restarted = new LoginService(_school.Data, _school.Clock);

        Assert.Equal(Wait1, restarted.LogIn("principal", _school.Password("principal")).Error!.Message);
    }

    [Fact]
    public void Moving_the_clock_neither_ends_a_running_wait_nor_makes_it_longer()
    {
        Mistakes(5);

        _school.Clock.UtcNow = _school.Clock.UtcNow.AddDays(1);
        Assert.Equal(Wait1, Right("principal").Error!.Message);

        _school.Clock.UtcNow = _school.Clock.UtcNow.AddDays(-30);
        var restarted = new LoginService(_school.Data, _school.Clock, _school.Timer);
        Assert.Equal(Wait1, restarted.LogIn("principal", _school.Password("principal")).Error!.Message);

        _school.Pass(1);
        Assert.True(restarted.LogIn("principal", _school.Password("principal")).IsSuccess);
    }

    [Fact]
    public async Task Wrong_tries_in_the_approval_box_and_at_the_login_count_together()
    {
        var box = new PrincipalApproval(_school.Login);
        var right = _school.Password("principal");

        Mistakes(3);
        await box.CheckAsync("principal", "not the password", "a reason", TestContext.Current.CancellationToken);
        var fifth = await box.CheckAsync("principal", "not the password", "a reason", TestContext.Current.CancellationToken);

        Assert.Equal(Wait1, fifth.Error!.Message);
        Assert.Equal(Wait1, Right("principal").Error!.Message);
        var during = await box.CheckAsync("principal", right, "a reason", TestContext.Current.CancellationToken);
        Assert.Equal(Wait1, during.Error!.Message);

        _school.Pass(1);
        var after = await box.CheckAsync("principal", right, "a reason", TestContext.Current.CancellationToken);
        Assert.Equal(Role.Principal, after.Value.By.Role);
    }

    // TEST-229 (DEC-46).
    [Fact]
    public async Task A_password_someone_else_gave_cannot_approve_until_the_principal_chooses_their_own()
    {
        _school.Execute("UPDATE app_user SET must_change_password = 1 WHERE username = 'principal';");
        var box = new PrincipalApproval(_school.Login);
        var given = _school.Password("principal");
        Mistakes(4);

        var first = await box.CheckAsync("principal", given, "a reason", TestContext.Current.CancellationToken);

        Assert.Equal("Log in and choose your own password first, then approve.", first.Error!.Message);
        Assert.Equal(4, _school.Read<long>("SELECT failed_password_count FROM app_user WHERE username = 'principal';"));

        var session = Right("principal").Value;
        _school.Login.ChooseSecrets(session, "my own word", "1234");
        var again = await box.CheckAsync("principal", "my own word", "a reason", TestContext.Current.CancellationToken);
        Assert.True(again.IsSuccess);
    }

    // What the login and lock screens read: the school's name, the last person's theme and the lock time.
    [Fact]
    public void The_login_screen_shows_the_school_the_last_theme_and_the_set_lock_time()
    {
        Assert.Equal("Test School (made up)", _school.Login.SchoolName());
        _school.Execute("UPDATE app_user SET theme = 'DARK' WHERE username = 'principal';");
        Assert.False(_school.Login.StartsDark());

        Assert.True(_school.Login.LogIn("principal", _school.Password("principal")).IsSuccess);
        Assert.True(_school.Login.StartsDark());
        _school.Pass(5);
        Assert.True(_school.Login.LogIn("accountant", _school.Password("accountant")).IsSuccess);
        Assert.False(_school.Login.StartsDark());

        Assert.Equal(10, _school.Login.LockMinutes());
        _school.Execute("UPDATE app_setting SET value = '3' WHERE key = 'security.auto_lock_minutes';");
        Assert.Equal(3, _school.Login.LockMinutes());
    }

    // DEC-47: both messages about a key that cannot be read give the advice about permission.
    [Fact]
    public void An_unreadable_key_says_whom_to_ask()
    {
        const string Advice = "If this keeps happening, ask your computer person to check that you are allowed to open it.";

        Assert.EndsWith(Advice, new KeyException(KeyProblem.CouldNotRead).Message, StringComparison.Ordinal);
        Assert.EndsWith(Advice, UnlockData.KeyNotRead, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_approval_box_refuses_a_switched_off_principal()
    {
        _school.Execute("UPDATE app_user SET is_active = 0 WHERE username = 'principal';");

        var answer = await new PrincipalApproval(_school.Login).CheckAsync(
            "principal", _school.Password("principal"), "a reason", TestContext.Current.CancellationToken);

        Assert.Equal(Wrong, answer.Error!.Message);
    }

    [Fact]
    public void The_first_login_asks_for_a_new_password_and_a_PIN()
    {
        var session = Right("accountant").Value;

        Assert.Equal(LoginService.ShortPassword, _school.Login.ChooseSecrets(session, "1234567", "1234").Error!.Message);
        Assert.Equal(LoginService.BadPin, _school.Login.ChooseSecrets(session, "my own word", "123").Error!.Message);
        Assert.Equal(LoginService.BadPin, _school.Login.ChooseSecrets(session, "my own word", "1234567").Error!.Message);
        Assert.Equal(LoginService.BadPin, _school.Login.ChooseSecrets(session, "my own word", "12a4").Error!.Message);
        Assert.Equal(
            LoginService.SamePassword,
            _school.Login.ChooseSecrets(session, _school.Password("accountant"), "1234").Error!.Message);

        Assert.False(_school.Login.ChooseSecrets(session, "my own word", "482913").Value.MustChooseSecrets);
        Assert.False(LogIn("accountant", "my own word").Value.MustChooseSecrets);
        Assert.True(_school.Login.CheckPin(session.User.Id, "482913").IsSuccess);
        Assert.False(_school.Login.ChooseSecrets(session, "another word", "1234").IsSuccess);
    }

    [Fact]
    public void The_principals_username_can_be_read_for_the_reset_sheet()
    {
        Assert.Equal("principal", _school.Login.PrincipalUsername());
    }

    // BUG-231: a switched-off principal must not be the name printed for the one who can reset.
    [Fact]
    public void A_switched_off_principal_is_not_the_name_on_the_reset_sheet()
    {
        _school.Execute("UPDATE app_user SET is_active = 0 WHERE role = 'PRINCIPAL';");
        _school.Execute(
            "INSERT INTO app_user (username, display_name, role, password_hash, must_change_password, is_active, created_at, created_by) "
            + "SELECT 'second.principal', 'Second', 'PRINCIPAL', password_hash, 0, 1, created_at, id "
            + "FROM app_user WHERE role = 'PRINCIPAL' LIMIT 1;");

        Assert.Equal("second.principal", _school.Login.PrincipalUsername());

        _school.Execute("UPDATE app_user SET is_active = 0 WHERE role = 'PRINCIPAL';");

        Assert.Equal(string.Empty, _school.Login.PrincipalUsername());
    }

    [Fact]
    public void A_reset_code_works_once_and_gives_the_next_one()
    {
        var codes = new RecoveryCodeService(_school.Data, _school.Clock);
        var typed = _school.Made.ResetCode.Replace("-", " ", StringComparison.Ordinal).ToLowerInvariant();
        Mistakes(5);

        var next = codes.Reset("principal", typed, "a new password").Value;

        Assert.True(LogIn("principal", "a new password").IsSuccess);
        Assert.Equal(
            RecoveryCodeService.WrongCode,
            codes.Reset("principal", _school.Made.ResetCode, "another password").Error!.Message);
        Assert.True(codes.Reset("principal", next, "another password").IsSuccess);
        Assert.Equal(1, _school.Read<long>(
            "SELECT count(*) FROM recovery_code WHERE used_at IS NULL AND replaced_at IS NULL;"));
    }

    [Fact]
    public void Only_an_active_principal_can_use_the_reset_code()
    {
        var codes = new RecoveryCodeService(_school.Data, _school.Clock);

        foreach (var username in new[] { "accountant", "nobody" })
        {
            Assert.Equal(
                RecoveryCodeService.WrongCode,
                codes.Reset(username, _school.Made.ResetCode, "a new password").Error!.Message);
        }

        Assert.Equal(
            LoginService.ShortPassword, codes.Reset("principal", _school.Made.ResetCode, "short").Error!.Message);
        _school.Execute("UPDATE app_user SET is_active = 0 WHERE username = 'principal';");
        Assert.False(codes.Reset("principal", _school.Made.ResetCode, "a new password").IsSuccess);
    }

    [Fact]
    public void No_password_PIN_or_code_is_in_the_history_or_readable_in_the_database()
    {
        var session = Right("accountant").Value;
        _school.Login.ChooseSecrets(session, "my own word", "482913");
        var next = new RecoveryCodeService(_school.Data, _school.Clock)
            .Reset("principal", _school.Made.ResetCode, "a new password").Value;

        var kept = _school.Read<string>("""
            SELECT group_concat(ifnull(old_json, '') || ifnull(new_json, '') || ifnull(reason, '') || action, ' ')
            FROM audit_log;
            """)
            + _school.Read<string>("SELECT group_concat(ifnull(password_hash, '') || ifnull(pin_hash, ''), ' ') FROM app_user;")
            + _school.Read<string>("SELECT group_concat(code_hash, ' ') FROM recovery_code;");

        foreach (var secret in new[] { "my own word", "a new password", "482913", _school.Made.ResetCode, next })
        {
            Assert.DoesNotContain(secret, kept, StringComparison.OrdinalIgnoreCase);
        }

        Assert.StartsWith("pbkdf2-sha256$600000$", _school.Read<string>(
            "SELECT password_hash FROM app_user WHERE username = 'principal';"), StringComparison.Ordinal);
    }

    [Fact]
    public void Each_hash_has_its_own_salt_and_damaged_text_matches_nothing()
    {
        var hash = PasswordHasher.Hash("1234");

        Assert.NotEqual(hash, PasswordHasher.Hash("1234"));
        Assert.True(PasswordHasher.Matches("1234", hash));
        Assert.False(PasswordHasher.Matches("1235", hash));

        foreach (var damaged in new[] { "", "1234", "pbkdf2-sha256$0$AA==$AA==", "pbkdf2-sha256$600000$!$!", null })
        {
            Assert.False(PasswordHasher.Matches("1234", damaged));
        }
    }

    [Fact]
    public void The_lock_opens_with_the_PIN_or_the_same_users_password()
    {
        var session = new SessionLock(_school.Login);
        session.Start(Right("principal").Value);
        session.Lock();

        Assert.False(session.UnlockWithPin("0000").IsSuccess);
        Assert.True(session.IsLocked);
        Assert.True(session.UnlockWithPin("1111").IsSuccess);
        Assert.False(session.IsLocked);

        session.Lock();
        Assert.False(session.UnlockWithPassword("not the password").IsSuccess);
        Assert.True(session.IsLocked);
        Assert.True(session.UnlockWithPassword(_school.Password("principal")).IsSuccess);
        Assert.False(session.IsLocked);

        session.End();
        Assert.Null(session.Session);
    }

    [Theory]
    [InlineData(599, false)]
    [InlineData(600, true)]
    public void The_screen_locks_after_the_set_minutes(int idleSeconds, bool due) =>
        Assert.Equal(due, SessionLock.IsDue(TimeSpan.FromSeconds(idleSeconds), 10));
}

/// <summary>TEST-224 (DEC-41) and TEST-227 (DEC-43).</summary>
public sealed class UnlockTests : IDisposable
{
    private readonly LoginSchool _school = new();

    public void Dispose() => _school.Dispose();

    private string Keys => Path.Combine(_school.Root, "keys");

    private string WindowsCopy => Path.Combine(Keys, "windows-tester.json");

    private StartState Start()
    {
        var files = new SchoolFiles(_school.DatabasePath, Keys, Path.Combine(_school.Root, "backups"));
        using var data = new PcData(files, _school.Protector, "1.0.0", _school.Clock);
        return new StartupCheck(data, _school.Clock).Run(() => false).State;
    }

    private UnlockReport Unlock(string answer)
    {
        using var steps = new DataUnlocker(_school.DatabasePath, _school.Keys);
        return new UnlockData(steps).Unlock(answer);
    }

    private void SpoilDatabase()
    {
        using var stream = new FileStream(_school.DatabasePath, FileMode.Open);
        stream.Position = 3000;
        var old = stream.ReadByte();
        stream.Position = 3000;
        stream.WriteByte((byte)(old ^ 0xFF));
    }

    private void DamageSharedCopies()
    {
        File.WriteAllText(Path.Combine(Keys, "password.json"), "damaged");
        File.Delete(Path.Combine(Keys, "recovery.json"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_missing_or_wrong_key_copy_is_made_again_after_a_right_answer(bool anotherSchool)
    {
        if (anotherSchool)
        {
            using var other = DataKey.Create();
            _school.Keys.SaveForWindowsUser(other);
        }
        else
        {
            File.Delete(WindowsCopy);
        }

        Assert.Equal(StartState.DataNotUnlocked, Start());
        var wrong = Unlock("not the password");
        Assert.Equal(UnlockState.WrongAnswer, wrong.State);
        Assert.Equal("That password or Recovery Key is not right.", wrong.Message);
        Assert.False(wrong.MayOfferRestore);

        var answer = anotherSchool ? _school.Made.RecoveryKey : _school.Made.BackupPassword;
        Assert.Equal(UnlockState.Unlocked, Unlock(answer).State);
        Assert.Equal(StartState.Ready, Start());
    }

    [Fact]
    public void A_right_answer_with_damaged_data_offers_a_restore_and_changes_nothing()
    {
        SpoilDatabase();
        var before = File.ReadAllBytes(_school.DatabasePath);

        Assert.Equal(StartState.DataNotUnlocked, Start());
        Assert.False(Unlock("not the password").MayOfferRestore);
        var report = Unlock(_school.Made.BackupPassword);

        Assert.Equal(UnlockState.DataDamaged, report.State);
        Assert.True(report.MayOfferRestore);
        Assert.Contains("looks damaged", report.Message, StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllBytes(_school.DatabasePath));
    }

    [Fact]
    public void With_both_shared_copies_damaged_a_restore_may_be_offered()
    {
        SpoilDatabase();
        DamageSharedCopies();
        var before = File.ReadAllBytes(_school.DatabasePath);

        foreach (var answer in new[] { "not the password", _school.Made.BackupPassword })
        {
            var report = Unlock(answer);
            Assert.Equal(UnlockState.CannotCheck, report.State);
            Assert.True(report.MayOfferRestore);
        }

        Assert.Equal(before, File.ReadAllBytes(_school.DatabasePath));
    }

    [Fact]
    public void Shared_copies_held_by_another_program_never_offer_a_restore()
    {
        File.Delete(WindowsCopy);

        using (Held("password.json"))
        using (Held("recovery.json"))
        {
            var report = Unlock(_school.Made.BackupPassword);
            Assert.Equal(UnlockState.Problem, report.State);
            Assert.False(report.MayOfferRestore);
        }

        Assert.Equal(UnlockState.Unlocked, Unlock(_school.Made.BackupPassword).State);
    }

    [Fact]
    public void A_busy_Windows_copy_is_a_data_problem_and_not_the_unlock_box()
    {
        using (Held("windows-tester.json"))
        {
            Assert.Equal(StartState.DataProblem, Start());
        }

        Assert.Equal(StartState.Ready, Start());
    }

    private FileStream Held(string name) =>
        new(Path.Combine(Keys, name), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

    [Fact]
    public void The_test_school_is_never_made_over_data_or_a_key()
    {
        var files = Snapshot();
        Assert.Null(SchoolMaker.Make(_school.Root, _school.Protector, _school.Clock, "1.0.0"));
        Assert.Equal(files, Snapshot());

        Directory.Delete(Path.Combine(_school.Root, "data"), recursive: true);
        foreach (var file in Directory.GetFiles(Keys).Where(file => !file.EndsWith("password.json", StringComparison.Ordinal)))
        {
            File.Delete(file);
        }

        files = Snapshot();
        Assert.Null(SchoolMaker.Make(_school.Root, _school.Protector, _school.Clock, "1.0.0"));
        Assert.Equal(files, Snapshot());
    }

    [Fact]
    public void Every_user_of_the_test_school_can_log_in_and_there_is_no_teacher()
    {
        Assert.Equal(
            [Role.Principal, Role.Admin, Role.Accountant, Role.AdmissionClerk, Role.Receptionist],
            _school.Made.Users.Select(user => user.Role));

        foreach (var user in _school.Made.Users)
        {
            Assert.Equal(user.Role, _school.Login.LogIn(user.Username, user.Password).Value.User.Role);
        }

        Assert.Equal(StartState.Ready, Start());
    }

    private string[] Snapshot() =>
        Directory.GetFiles(_school.Root, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .Select(path => path + " " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path))))
            .ToArray();
}

/// <summary>TEST-226 (BUG-091).</summary>
public sealed class UnreadableFolderTests : IDisposable
{
    private readonly LoginSchool _school = new();

    public void Dispose() => _school.Dispose();

    [Theory]
    [InlineData("data")]
    [InlineData("")]
    public void A_folder_that_may_not_be_read_is_a_data_problem_and_nothing_changes(string part)
    {
        var folder = Path.Combine(_school.Root, part);
        var files = new SchoolFiles(
            _school.DatabasePath, Path.Combine(_school.Root, "keys"), Path.Combine(_school.Root, "backups"));
        var before = File.ReadAllBytes(_school.DatabasePath);
        StartReport report;

        MayRead(folder, false);

        try
        {
            try
            {
                _ = Directory.EnumerateFiles(Path.Combine(_school.Root, "data")).Any();
                Assert.Skip("Folder permissions do not stop this user, for example root.");
            }
            catch (UnauthorizedAccessException)
            {
            }

            using var data = new PcData(files, _school.Protector, "1.0.0", _school.Clock);
            report = new StartupCheck(data, _school.Clock).Run(() => false);
        }
        finally
        {
            MayRead(folder, true);
        }

        Assert.Equal(StartState.DataProblem, report.State);
        Assert.StartsWith("The data file could not be opened.", report.Message, StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllBytes(_school.DatabasePath));
    }

    // Unix takes the folder's own modes. Windows gets a rule that denies listing, to it and what is inside.
    private static void MayRead(string folder, bool allowed)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(folder, allowed
                ? UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                : UnixFileMode.None);
            return;
        }

        var user = $"{Environment.UserDomainName}\\{Environment.UserName}";
        using var icacls = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
            "icacls", allowed ? [folder, "/remove:d", user, "/q"] : [folder, "/deny", $"{user}:(OI)(CI)(RD)", "/q"])
        {
            RedirectStandardOutput = true,
        })!;
        icacls.StandardOutput.ReadToEnd();
        icacls.WaitForExit();
        Assert.Equal(0, icacls.ExitCode);
    }
}
