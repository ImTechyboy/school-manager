using System.Security.Cryptography;
using System.Text;
using Dapper;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Data.Backup;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Keys;
using SchoolManager.Data.Repositories;
using SchoolManager.Domain.Licence;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TEST-062 and the rules behind UI-03 (TASK-023). The key pair lives only in this test.</summary>
public sealed class SetupTests : IDisposable
{
    // The upgrade scripts the program has now.
    private static int Scripts => MigrationRunner.Embedded().Count;

    private const string School = "Test Public School";
    private const string Password = "principal password";
    private const string BackupPassword = "backup password";

    private readonly ECDsa _signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly TestPc.TestProtector _protector = new();
    private readonly LoginSchool.Hands _clock = new() { UtcNow = new(2027, 1, 10, 9, 0, 0, TimeSpan.Zero) };
    private readonly string _root = Directory.CreateTempSubdirectory("setup-test-").FullName;
    private readonly Sheet _sheet = new();

    private PcData _data;

    public SetupTests() => _data = Open();

    public void Dispose()
    {
        _data.Dispose();
        _signer.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private string PublicKey => Convert.ToBase64String(_signer.ExportSubjectPublicKeyInfo());

    private string DatabasePath => Path.Combine(_root, "data", "school.db");

    private string HalfMade => DatabasePath + ".setup";

    private string KeysFolder => Path.Combine(_root, "keys");

    private string Backups => Path.Combine(_root, "backups");

    private SetupStore Store => new(_data.Database!, _clock);

    private UnitOfWorkFactory Work => new(_data.Database!, _clock);

    private SetupProgress Progress => Store.ReadProgress().Value;

    private PcData Open() => new(new SchoolFiles(DatabasePath, KeysFolder, Backups), _protector, "1.0.0", _clock);

    // As after a power cut or closing the window: everything in memory is gone.
    private StartState Restart()
    {
        _data.Dispose();
        _data = Open();
        return new StartupCheck(_data, _clock).Run(() => false).State;
    }

    private string Key(string school = School) => LicenceKey.Create(school, _signer);

    private Task<Result> Licence(string school = School, string? key = null) =>
        new StartSchoolAction(_data, PublicKey).RunAsync(school, key ?? Key(school));

    private Task<Result> Years(int month = 4, DateOnly? from = null) =>
        new SaveYearsAction(Store, _clock).RunAsync(Setup.FirstUser, new SchoolYears(month, from ?? new(2027, 1, 1)));

    private Task<Result> Principal(string username = "principal") =>
        new AddFirstPrincipalAction(Work).RunAsync(Setup.FirstUser, "Asha Rao", username, Password, "2468");

    private CurrentUser LogIn() =>
        new LoginService(Work, _clock, TimeProvider.System).LogIn("principal", Password).Value.User;

    private SaveSafetyAction SafetyAction => new(_data, _data, _sheet, _clock);

    private async Task<(Result Saved, SafetyCodes Codes)> Safety(CurrentUser user, string? typed = null, string? folder = null)
    {
        var codes = SafetyAction.Make(user).Value;
        await SafetyAction.PrintAsync(School, codes, "Printer");
        return (await SafetyAction.SaveAsync(user, codes, typed ?? codes.RecoveryKey[^7..], BackupPassword, folder ?? Backups), codes);
    }

    private Task<Result> Record(CurrentUser user, SetupStep step, bool skipped = false) =>
        new RecordStepAction(Work).RunAsync(user, step, skipped);

    private async Task StartedSchool()
    {
        Assert.True((await Licence()).IsSuccess);
        Assert.Equal(StartState.Ready, Restart());
    }

    private async Task<CurrentUser> SchoolWithPrincipal()
    {
        await StartedSchool();
        Assert.True((await Record(Setup.FirstUser, SetupStep.School)).IsSuccess);
        Assert.True((await Years()).IsSuccess);
        Assert.True((await Principal()).IsSuccess);
        return LogIn();
    }

    private T Read<T>(string sql)
    {
        using var connection = _data.Database!.Open();
        return connection.ExecuteScalar<T>(sql)!;
    }

    private void Execute(string sql)
    {
        using var connection = _data.Database!.Open();
        connection.Execute(sql);
    }

    // TEST-062
    [Fact]
    public async Task After_a_stop_at_any_step_setup_goes_on_at_the_next_one()
    {
        Assert.Equal(StartState.Ready, Restart());
        Assert.True(_data.IsNewPc());

        Assert.True((await Licence()).IsSuccess);
        await GoesOn(SetupStep.School);
        Assert.True((await Record(Setup.FirstUser, SetupStep.School)).IsSuccess);
        await GoesOn(SetupStep.Years);
        Assert.True((await Years()).IsSuccess);
        await GoesOn(SetupStep.Principal);
        Assert.True((await Principal()).IsSuccess);
        await GoesOn(SetupStep.Safety, hasPrincipal: true);

        var user = LogIn();
        Assert.True((await Safety(user)).Saved.IsSuccess);

        foreach (var step in new[] { SetupStep.Classes, SetupStep.Fees, SetupStep.Payments, SetupStep.Printing })
        {
            await GoesOn(step, hasPrincipal: true);
            Assert.True((await Record(user, step)).IsSuccess);
        }

        await GoesOn(SetupStep.Finish, hasPrincipal: true);
        Assert.True((await new FinishSetupAction(Store).RunAsync(user)).IsSuccess);
        await GoesOn(null, hasPrincipal: true);
        Assert.Empty(Progress.Skipped);
        Assert.Null(new HistoryRepository(_data.Database!).FirstBadRow().Value);
    }

    // TEST-123, the part of HistoryTests that needs a PC with no school yet.
    [Fact]
    public async Task Every_step_of_setup_adds_a_history_row_with_its_user()
    {
        var watch = new HistoryWatch(() => _data.Database!);

        // The first rows of all come with the new data itself.
        await StartedSchool();
        Assert.Equal(1, Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'setup' AND user_id = 1;"));
        await watch.Step(nameof(RecordStepAction), Setup.FirstUser, () => Record(Setup.FirstUser, SetupStep.School));
        await watch.Step(nameof(SaveYearsAction), Setup.FirstUser, () => Years());
        await watch.Step(nameof(AddFirstPrincipalAction), Setup.FirstUser, () => Principal());
        var user = LogIn();
        await watch.Step(nameof(SaveSafetyAction), user, async () => (await Safety(user)).Saved);
        await watch.Step(nameof(SaveLicenceAction), user,
            () => new SaveLicenceAction(Store, PublicKey).RunAsync(user, "New Name", Key("New Name")));

        for (var step = SetupStep.Classes; step <= SetupStep.Printing; step++)
        {
            await Record(user, step, skipped: true);
        }

        await watch.Step(nameof(FinishSetupAction), user, () => new FinishSetupAction(Store).RunAsync(user));

        Assert.Equal(HistoryTests.OfSetup.Except([nameof(StartSchoolAction)]).Order(StringComparer.Ordinal), watch.Ran);
    }

    private Task GoesOn(SetupStep? step, bool hasPrincipal = false)
    {
        Assert.Equal(StartState.Ready, Restart());
        Assert.False(_data.IsNewPc());
        Assert.Equal((step, hasPrincipal), (Progress.Next, Progress.HasPrincipal));
        return Task.CompletedTask;
    }

    [Fact]
    public async Task A_skipped_step_is_remembered_until_it_is_done()
    {
        var user = await SchoolWithPrincipal();
        Assert.True((await Safety(user)).Saved.IsSuccess);

        foreach (var step in new[] { SetupStep.Classes, SetupStep.Fees, SetupStep.Payments, SetupStep.Printing })
        {
            await Record(user, step, skipped: true);
        }

        await new FinishSetupAction(Store).RunAsync(user);
        Assert.Equal([SetupStep.Classes, SetupStep.Fees, SetupStep.Payments, SetupStep.Printing], Progress.Skipped);

        await Record(user, SetupStep.Fees);
        Assert.Equal([SetupStep.Classes, SetupStep.Payments, SetupStep.Printing], Progress.Skipped);
        Assert.Null(Progress.Next);
    }

    [Theory]
    [InlineData(SetupStep.Licence)]
    [InlineData(SetupStep.Principal)]
    [InlineData(SetupStep.Safety)]
    [InlineData(SetupStep.Finish)]
    public async Task A_step_that_must_be_done_cannot_be_marked_by_itself(SetupStep step)
    {
        await StartedSchool();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Record(Setup.FirstUser, step));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Record(Setup.FirstUser, SetupStep.School, skipped: true));
    }

    [Fact]
    public async Task Setup_cannot_be_finished_before_its_steps()
    {
        var user = await SchoolWithPrincipal();

        Assert.Equal(FinishSetupAction.NotYet, (await new FinishSetupAction(Store).RunAsync(user)).Error!.Message);
        Assert.Equal(SetupStep.Safety, Progress.Next);
    }

    [Fact]
    public void A_school_that_never_used_setup_is_not_asked_to()
    {
        using var school = new LoginSchool();

        Assert.Null(new SetupStore(school.Database(), school.Clock).ReadProgress().Value.Next);
    }

    // Step 1.

    [Fact]
    public async Task Without_a_right_key_nothing_is_made()
    {
        foreach (var (school, key, message) in new[]
        {
            (" ", Key(), SaveLicenceAction.NoName),
            (School, " ", SaveLicenceAction.NoKey),
            (School, "abc", SaveLicenceAction.WrongKey),
            (School, Key("Another School"), SaveLicenceAction.WrongKey),
        })
        {
            Assert.Equal(message, (await Licence(school, key)).Error!.Message);
        }

        // The app's own public key refuses a key made by this test's pair.
        Assert.False((await new StartSchoolAction(_data).RunAsync(School, Key())).IsSuccess);
        Assert.Empty(Directory.GetFileSystemEntries(_root));
        Assert.True(_data.IsNewPc());
    }

    [Fact]
    public async Task The_new_data_is_locked_and_the_key_is_in_no_history()
    {
        var key = Key();
        Assert.True((await Licence("  Test   Public School ", key[..30] + "\r\n " + key[30..])).IsSuccess);
        Assert.Equal(StartState.Ready, Restart());

        Assert.Equal((School, key), Store.ReadLicence().Value);
        Assert.Equal(["school.db"], Directory.GetFiles(Path.Combine(_root, "data")).Select(Path.GetFileName));
        Assert.NotEqual("SQLite format 3", Encoding.ASCII.GetString(File.ReadAllBytes(DatabasePath)[..15]));
        Assert.Equal(0, Read<int>($"SELECT count(*) FROM audit_log WHERE new_json LIKE '%{key[..20]}%' OR old_json LIKE '%{key[..20]}%';"));
        Assert.Equal(1, Read<int>("SELECT row_version FROM school_profile;"));
    }

    // A power cut inside step 1: while the data was made, and after its key was saved.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_power_cut_in_step_1_starts_it_again(bool keySaved)
    {
        await StartedSchool();
        _data.Dispose();
        File.Move(DatabasePath, HalfMade);

        if (keySaved)
        {
            File.WriteAllText(HalfMade + "-wal", "half");
        }
        else
        {
            Directory.Delete(KeysFolder, recursive: true);
            File.WriteAllText(HalfMade, "half");
        }

        Assert.Equal(StartState.Ready, Restart());
        Assert.True(_data.IsNewPc());

        Assert.True((await Licence()).IsSuccess);
        Assert.Equal(StartState.Ready, Restart());
        Assert.Equal(SetupStep.School, Progress.Next);
        Assert.False(File.Exists(HalfMade));
        Assert.False(File.Exists(HalfMade + "-wal"));
    }

    // BUG-167: the power goes a second time, just when the half-made data is cleared. A folder in place
    // of one of its files stops the clearing there.
    [Fact]
    public async Task A_second_power_cut_in_step_1_starts_it_again_too()
    {
        await StartedSchool();
        _data.Dispose();
        File.Move(DatabasePath, HalfMade);
        Directory.CreateDirectory(HalfMade + "-wal");
        Assert.Equal(StartState.Ready, Restart());

        Assert.False((await Licence()).IsSuccess);
        Assert.Equal(StartState.Ready, Restart());
        Assert.True(_data.IsNewPc());

        Directory.Delete(HalfMade + "-wal");
        await StartedSchool();
        Assert.Equal(SetupStep.School, Progress.Next);
    }

    // TEST-250 (DEC-76): the password was forgotten before there was a reset code.
    [Fact]
    public async Task Before_step_5_is_done_setup_can_be_started_again()
    {
        await SchoolWithPrincipal();
        Assert.Equal(StartState.Ready, Restart());
        Assert.True(_data.MayStartAgain().Value);

        Assert.True((await new StartSetupAgainAction(_data).RunAsync()).IsSuccess);
        Assert.Empty(AllFiles());
        Assert.True(_data.IsNewPc());
        Assert.Equal(StartState.Ready, Restart());

        await StartedSchool();
        Assert.Equal((SetupStep.School, false), (Progress.Next, Progress.HasPrincipal));
        Assert.Equal(0, Read<int>("SELECT count(*) FROM academic_year;"));
    }

    // BUG-126: another Windows user's setup stopped in step 1, just after its key was saved.
    [Fact]
    public async Task Starting_again_also_removes_the_key_of_another_Windows_user()
    {
        await StartedSchool();
        _data.Dispose();
        File.Move(DatabasePath, HalfMade);
        File.Move(Assert.Single(Directory.GetFiles(KeysFolder)), Path.Combine(KeysFolder, "windows-ANOTHER.json"));
        Assert.Equal(StartState.Ready, Restart());
        await SchoolWithPrincipal();

        Assert.True((await new StartSetupAgainAction(_data).RunAsync()).IsSuccess);
        Assert.Equal(StartState.Ready, Restart());
        Assert.True(_data.IsNewPc());
    }

    // TEST-253 (DEC-77): without step 5 there is no backup password, so the locked file itself is copied.
    [Fact]
    public async Task An_update_before_step_5_is_done_copies_the_data_and_upgrades_it()
    {
        await SchoolWithPrincipal();
        var left = DatabasePath + ".before-update";

        // The upgrade fails: the data is exactly the copy again.
        var (state, copy) = Update("CREATE TABLE extra (id INTEGER) STRICT; INSERT INTO missing VALUES (1);");
        Assert.Equal(StartState.DataProblem, state);
        Assert.Equal(copy, File.ReadAllBytes(DatabasePath));
        Assert.False(File.Exists(left));
        Assert.Equal(StartState.Ready, Restart());
        Assert.Equal((Scripts, true), (Read<int>(Version), Progress.HasPrincipal));

        // A power cut during the copying left half a file.
        File.WriteAllText(left, "half");
        (state, copy) = Update("CREATE TABLE extra (id INTEGER) STRICT;");
        Assert.Equal((StartState.Ready, Scripts + 1, true), (state, Read<int>(Version), Progress.HasPrincipal));
        Assert.False(File.Exists(left));
        Assert.False(Directory.Exists(Backups) && Directory.EnumerateFiles(Backups).Any());

        // The copy was the whole old data, locked with the same key.
        File.WriteAllBytes(left, copy);
        using var key = new KeyStore(KeysFolder, _protector).OpenForWindowsUser();
        using var connection = new DbConnectionFactory(left, key).Open();
        Assert.Equal(Scripts, connection.ExecuteScalar<int>(Version));
        Assert.Equal("ok", connection.ExecuteScalar<string>("PRAGMA integrity_check;"));
        Assert.Equal(1, connection.ExecuteScalar<int>("SELECT count(*) FROM app_user WHERE username = 'principal';"));
    }

    // BUG-183: what was saved last may still be only in the side file. The copy must hold it too.
    [Fact]
    public async Task The_copy_before_an_upgrade_holds_what_was_saved_last()
    {
        await SchoolWithPrincipal();
        _data.Dispose();
        byte[] copy;

        using (var key = new KeyStore(KeysFolder, _protector).OpenForWindowsUser())
        using (var open = new DbConnectionFactory(DatabasePath, key).Open())
        {
            // Still open, so the row is not yet in the data file itself.
            open.Execute("UPDATE app_user SET display_name = 'Saved last' WHERE username = 'principal';");
            (_, copy) = Update("CREATE TABLE extra (id INTEGER) STRICT;");
        }

        var file = Path.Combine(_root, "copy.db");
        File.WriteAllBytes(file, copy);
        using var again = new KeyStore(KeysFolder, _protector).OpenForWindowsUser();
        using var connection = new DbConnectionFactory(file, again).Open();
        Assert.Equal("Saved last", connection.ExecuteScalar<string>("SELECT display_name FROM app_user WHERE username = 'principal';"));
    }

    // Once there may be something to lose, no backup means no upgrade (RULE-19).
    [Fact]
    public async Task An_update_with_data_to_lose_and_no_backup_password_changes_nothing()
    {
        await SchoolWithPrincipal();
        await File.WriteAllTextAsync(Path.Combine(KeysFolder, "recovery.json"), "{}", TestContext.Current.CancellationToken);

        var (state, copy) = Update("CREATE TABLE extra (id INTEGER) STRICT;");

        Assert.Equal((StartState.DataProblem, Scripts), (state, Read<int>(Version)));
        Assert.Empty(copy);
    }

    // BUG-234 (DEC-109): an update with the same layout, before step 5, makes the locked copy of DEC-77 and goes on.
    [Fact]
    public async Task An_update_with_the_same_layout_before_step_5_makes_the_locked_copy_and_goes_on()
    {
        await SchoolWithPrincipal();
        byte[] copy = [];
        _data.Dispose();
        _data = new PcData(new SchoolFiles(DatabasePath, KeysFolder, Backups), _protector, "2.0.0", _clock)
        {
            DataCopied = file => copy = File.ReadAllBytes(file),
        };

        Assert.Equal(StartState.Ready, new StartupCheck(_data, _clock).Run(() => false).State);

        Assert.NotEmpty(copy);
        Assert.Equal(2_000_000, Read<long>("PRAGMA user_version;"));
        Assert.Empty(Directory.Exists(Backups) ? Directory.GetFiles(Backups, "*PRE_UPDATE*") : []);
    }

    private const string Version = "SELECT max(version) FROM schema_version;";

    private (StartState State, byte[] Copy) Update(string sql)
    {
        byte[] copy = [];
        _data.Dispose();
        _data = new PcData(new SchoolFiles(DatabasePath, KeysFolder, Backups), _protector, "2.0.0", _clock)
        {
            Migrations = [.. MigrationRunner.Embedded(), new(MigrationRunner.Embedded().Count + 1, "9999_test.sql", sql)],
            DataCopied = file => copy = File.ReadAllBytes(file),
        };

        return (new StartupCheck(_data, _clock).Run(() => false).State, copy);
    }

    // The power goes while the old data is removed: the PC is new at every moment.
    [Fact]
    public async Task Starting_again_is_safe_from_a_power_cut()
    {
        await SchoolWithPrincipal();
        Directory.CreateDirectory(HalfMade + "-wal");

        Assert.True((await new StartSetupAgainAction(_data).RunAsync()).IsSuccess);
        Assert.NotEmpty(Directory.GetFiles(KeysFolder));
        Assert.Equal(StartState.Ready, Restart());
        Assert.True(_data.IsNewPc());

        Directory.Delete(HalfMade + "-wal");
        await StartedSchool();
        Assert.False(Progress.HasPrincipal);
    }

    [Theory]
    [InlineData("step 5")]
    [InlineData("password.json")]
    [InlineData("recovery.json")]
    [InlineData("student")]
    [InlineData("fee_plan")]
    [InlineData("no setup")]
    public async Task With_something_to_lose_setup_is_not_started_again(string there)
    {
        var user = await SchoolWithPrincipal();

        switch (there)
        {
            case "step 5":
                Assert.True((await Safety(user)).Saved.IsSuccess);
                File.Delete(Path.Combine(KeysFolder, "password.json"));
                File.Delete(Path.Combine(KeysFolder, "recovery.json"));
                break;
            case "student":
                AddStudent();
                break;
            case "fee_plan":
                AddFeePlan();
                break;
            case "no setup":
                Execute("UPDATE school_profile SET setup_completed_at = '2027-01-10T09:00:00Z';");
                break;
            default:
                File.WriteAllText(Path.Combine(KeysFolder, there), "{}");
                break;
        }

        Assert.Equal(StartState.Ready, Restart());
        var before = AllFiles();

        Assert.False(_data.MayStartAgain().Value);
        Assert.Equal(StartSetupAgainAction.TooLate, (await new StartSetupAgainAction(_data).RunAsync()).Error!.Message);
        Assert.Equal(before, AllFiles());
        Assert.Equal(StartState.Ready, Restart());
        Assert.True(Progress.HasPrincipal);
    }

    // Every file of the school with its content.
    private List<string> AllFiles() => Directory.GetFiles(_root, "*", SearchOption.AllDirectories).Order()
        .Select(file => $"{file} {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)))}").ToList();

    private void AddStudent() => Execute(
        "INSERT INTO student (admission_no, full_name, search_text, date_of_birth, gender, admission_date, created_at, created_by) "
        + "VALUES ('1', 'Test Student', 'test student', '2018-01-01', 'OTHER', '2026-04-01', '2027-01-10T09:00:00Z', 1);");

    private void AddFeePlan() => Execute(
        "INSERT INTO fee_plan (academic_year_id, class_level_id, fee_head_id, frequency, created_at, created_by) "
        + "SELECT y.id, c.id, h.id, 'MONTHLY', '2027-01-10T09:00:00Z', 1 FROM academic_year y, class_level c, fee_head h LIMIT 1;");

    // DEC-33: with a key on the PC, missing or empty data is lost data and never a new school.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Lost_data_is_never_started_over(bool empty, bool halfMade)
    {
        await SchoolWithPrincipal();
        Assert.True((await Safety(LogIn())).Saved.IsSuccess);
        _data.Dispose();
        File.Delete(DatabasePath);

        if (empty)
        {
            File.WriteAllBytes(DatabasePath, []);
        }

        if (halfMade)
        {
            File.WriteAllText(HalfMade, "half");
        }

        Assert.NotEqual(StartState.Ready, Restart());
        Assert.False(_data.IsNewPc());
        Assert.False((await Licence()).IsSuccess);
        Assert.Equal(empty, File.Exists(DatabasePath));
    }

    [Fact]
    public async Task A_key_can_be_entered_again_later_with_the_name_it_is_for()
    {
        await StartedSchool();
        var user = (await SchoolReady()).User;
        var action = new SaveLicenceAction(Store, PublicKey);
        var read = new ReadLicenceAction(Store, PublicKey);

        Assert.Equal(SaveLicenceAction.WrongKey, (await action.RunAsync(user, "New Name", Key())).Error!.Message);
        Assert.Equal(new LicenceState(School, true), (await read.RunAsync(user)).Value);

        var key = Key("New Name");
        Assert.True((await action.RunAsync(user, "New Name", key)).IsSuccess);
        Assert.Equal(new LicenceState("New Name", true), (await read.RunAsync(user)).Value);
        Assert.False((await new ReadLicenceAction(Store).RunAsync(user)).Value.IsValid);
        Assert.Equal(0, Read<int>($"SELECT count(*) FROM audit_log WHERE new_json LIKE '%{key[..20]}%';"));
        Assert.Equal(1, Read<int>("SELECT count(*) FROM audit_log WHERE action = 'LICENCE_ENTERED';"));

        foreach (var role in new[] { Role.Admin, Role.Accountant, Role.Teacher })
        {
            Assert.False((await action.RunAsync(user with { Role = role }, "New Name", key)).IsSuccess);
        }
    }

    private async Task<(CurrentUser User, bool Saved)> SchoolReady()
    {
        await Record(Setup.FirstUser, SetupStep.School);
        await Years();
        await Principal();
        return (LogIn(), true);
    }

    // Step 3.

    [Fact]
    public async Task Step_3_saves_the_current_year_and_the_month_fees_start_from()
    {
        await StartedSchool();
        Assert.Equal(new SchoolYears(4, null), (await new ReadYearsAction(Store).RunAsync(Setup.FirstUser)).Value);

        Assert.True((await Years()).IsSuccess);
        Assert.Equal("2026-27 2026-04-01 2027-03-31 1", Read<string>(
            "SELECT label || ' ' || start_date || ' ' || end_date || ' ' || is_current FROM academic_year;"));
        Assert.Equal(new SchoolYears(4, new(2027, 1, 1)), Store.ReadYears().Value);

        // Back, and another choice: still one year.
        Assert.True((await Years(month: 6, from: new(2026, 6, 1))).IsSuccess);
        Assert.Equal("2026-06-01", Read<string>("SELECT group_concat(start_date) FROM academic_year;"));
        Assert.Equal(new SchoolYears(6, new(2026, 6, 1)), Store.ReadYears().Value);
        Assert.Equal(6, Read<int>("SELECT academic_start_month FROM school_profile;"));
    }

    // RULE-26
    [Theory]
    [InlineData(4, 2027, 2, 1)]
    [InlineData(4, 2026, 3, 1)]
    [InlineData(4, 2027, 1, 2)]
    [InlineData(0, 2027, 1, 1)]
    [InlineData(13, 2027, 1, 1)]
    public async Task Fees_start_in_a_month_of_this_school_year_up_to_now(int month, int year, int feeMonth, int day)
    {
        await StartedSchool();

        Assert.Equal(AppErrorKind.Input, (await Years(month, new(year, feeMonth, day))).Error!.Kind);
        Assert.Equal(0, Read<int>("SELECT count(*) FROM academic_year;"));
        Assert.Equal(SetupStep.School, Progress.Next);
    }

    [Theory]
    [InlineData(2026, 4, 1, 1)]
    [InlineData(2027, 3, 31, 12)]
    [InlineData(2027, 1, 10, 10)]
    public void The_months_offered_run_from_the_start_of_the_year_to_today(int year, int month, int day, int count)
    {
        var months = SaveYearsAction.FeeMonths(new(year, month, day), 4);

        Assert.Equal(count, months.Count);
        Assert.Equal((new DateOnly(2026, 4, 1), new DateOnly(year, month, 1)), (months[0], months[^1]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_year_in_use_keeps_its_start(bool byStudent)
    {
        await SchoolWithPrincipal();

        if (byStudent)
        {
            AddStudent();
            Execute("INSERT INTO class_section (academic_year_id, class_level_id, name, created_at, created_by) "
                + "SELECT y.id, c.id, 'A', '2027-01-10T09:00:00Z', 1 FROM academic_year y, class_level c LIMIT 1;");
            Execute("INSERT INTO enrolment (student_id, academic_year_id, class_section_id, joined_on, created_at, created_by) "
                + "SELECT s.id, y.id, c.id, '2026-04-01', '2027-01-10T09:00:00Z', 1 FROM student s, academic_year y, class_section c;");
        }
        else
        {
            AddFeePlan();
        }

        Assert.Equal(AppErrorKind.Rule, (await Years(month: 6, from: new(2026, 6, 1))).Error!.Kind);
        Assert.Equal(4, Read<int>("SELECT academic_start_month FROM school_profile;"));
        Assert.True((await Years(from: new(2026, 12, 1))).IsSuccess);
    }

    // Step 4.

    [Fact]
    public async Task There_is_one_first_principal()
    {
        await StartedSchool();
        var action = new AddFirstPrincipalAction(Work);

        Assert.False((await action.RunAsync(Setup.FirstUser, "Asha", "principal", "short", "2468")).IsSuccess);
        Assert.False((await action.RunAsync(Setup.FirstUser, "Asha", "principal", Password, "12")).IsSuccess);
        Assert.False((await action.RunAsync(Setup.FirstUser, " ", "principal", Password, "2468")).IsSuccess);
        Assert.False(Progress.HasPrincipal);

        Assert.True((await Principal()).IsSuccess);
        Assert.Equal(AddFirstPrincipalAction.AlreadyThere, (await Principal("second")).Error!.Message);

        var session = new LoginService(Work, _clock, TimeProvider.System).LogIn("principal", Password).Value;
        Assert.Equal((Role.Principal, false, null), (session.User.Role, session.MustChooseSecrets, session.Notice));
        Assert.Equal(0, Read<int>("SELECT count(*) FROM audit_log WHERE new_json LIKE '%password%' OR new_json LIKE '%2468%';"));
    }

    // Step 5.

    [Fact]
    public async Task Both_codes_and_the_backup_password_work_after_step_5()
    {
        var user = await SchoolWithPrincipal();
        var (saved, codes) = await Safety(user);

        Assert.True(saved.IsSuccess);
        using (var byPassword = Keys.OpenWithPassword(BackupPassword))
        using (var byKey = Keys.OpenWithRecoveryKey(codes.RecoveryKey))
        {
            using var connection = new DbConnectionFactory(DatabasePath, byPassword).Open();
            using var again = new DbConnectionFactory(DatabasePath, byKey).Open();
        }

        Assert.Equal(Backups, Work.Run(unit => Result.Success(unit.Settings.Get(Settings.BackupFolder))).Value);
        Assert.True(new RecoveryCodeService(Work, _clock).Reset("principal", codes.ResetCode, "another password").IsSuccess);

        var plain = codes.RecoveryKey[..9];
        Assert.Equal(0, Read<int>(
            $"SELECT count(*) FROM audit_log WHERE new_json LIKE '%{plain}%' OR new_json LIKE '%{codes.ResetCode}%' OR new_json LIKE '%{BackupPassword}%';"));
        Assert.Equal(string.Empty, codes.ToString());
    }

    private KeyStore Keys => new(KeysFolder, _protector);

    [Fact]
    public async Task Step_5_waits_for_the_paper_and_the_6_characters()
    {
        var user = await SchoolWithPrincipal();
        var codes = SafetyAction.Make(user).Value;
        var right = codes.RecoveryKey[^7..];

        Assert.Equal(SaveSafetyAction.NotOnPaper, await Refused(right));

        _sheet.Works = false;
        Assert.False((await SafetyAction.PrintAsync(School, codes, "Printer")).Printed);
        Assert.False((await SafetyAction.SavePdfAsync(School, codes, "sheet.pdf")).IsSuccess);
        Assert.Equal(SaveSafetyAction.NotOnPaper, await Refused(right));

        _sheet.Works = true;
        Assert.True((await SafetyAction.SavePdfAsync(School, codes, "sheet.pdf")).IsSuccess);
        Assert.Equal(NewRecoveryKeyAction.NotTheSame, await Refused("ZZZZZZ"));
        Assert.Equal(NewRecoveryKeyAction.NotTheSame, await Refused(""));
        Assert.Equal(SaveSafetyAction.ShortPassword, await Refused(right, "1234567"));
        Assert.Equal(SaveSafetyAction.NoFolder, await Refused(right, folder: "backups"));
        Assert.False(File.Exists(Path.Combine(KeysFolder, "password.json")));
        Assert.Equal(SetupStep.Safety, Progress.Next);
        Assert.False(SafetyAction.Make(user with { Role = Role.Admin }).IsSuccess);

        Assert.True((await SafetyAction.SaveAsync(user, codes, right.ToLowerInvariant(), BackupPassword, Backups)).IsSuccess);

        async Task<string> Refused(string typed, string password = BackupPassword, string? folder = null) =>
            (await SafetyAction.SaveAsync(user, codes, typed, password, folder ?? Backups)).Error!.Message;
    }

    // A power cut between the key copies and the data: new codes are made, and only they work.
    [Fact]
    public async Task Step_5_done_again_replaces_both_codes()
    {
        var user = await SchoolWithPrincipal();
        var first = (await Safety(user)).Codes;
        var second = (await Safety(user)).Codes;

        Assert.Throws<KeyException>(() => Keys.OpenWithRecoveryKey(first.RecoveryKey));
        Keys.OpenWithRecoveryKey(second.RecoveryKey).Dispose();
        var codes = new RecoveryCodeService(Work, _clock);
        Assert.False(codes.Reset("principal", first.ResetCode, "another password").IsSuccess);
        Assert.True(codes.Reset("principal", second.ResetCode, "another password").IsSuccess);
    }

    [Fact]
    public async Task If_step_5_cannot_be_saved_nothing_of_it_is_kept()
    {
        var user = await SchoolWithPrincipal();
        Execute("CREATE TRIGGER stop_safety BEFORE INSERT ON audit_log WHEN NEW.entity = 'recovery_copy' "
            + "BEGIN SELECT RAISE(ABORT, 'stopped'); END;");
        await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() => Safety(user));

        Assert.Equal(0, Read<int>("SELECT count(*) FROM recovery_code;"));
        Assert.Empty(Directory.GetFiles(KeysFolder, "password.json"));
        Assert.Empty(Directory.GetFiles(KeysFolder, "recovery.json"));
        Assert.Equal(SetupStep.Safety, Progress.Next);
    }

    [Fact]
    public void Key_copies_come_back_if_the_data_cannot_be_saved()
    {
        using var school = new LoginSchool();
        using var key = school.Keys.OpenForWindowsUser();
        var folder = Path.Combine(school.Root, "keys");
        var before = Shared();

        Assert.Throws<InvalidOperationException>(() => school.Keys.ReplaceSharedCopies(
            key, "another password", RecoveryKey.Create(), () => throw new InvalidOperationException()));

        Assert.Equal(before, Shared());

        (string, string) Shared() =>
            (File.ReadAllText(Path.Combine(folder, "password.json")), File.ReadAllText(Path.Combine(folder, "recovery.json")));
    }

    // The same when there were none before: a school in step 5.
    [Fact]
    public void The_first_key_copies_are_removed_if_the_data_cannot_be_saved()
    {
        using var key = DataKey.Create();

        Assert.Throws<InvalidOperationException>(() => Keys.ReplaceSharedCopies(
            key, BackupPassword, RecoveryKey.Create(), () =>
            {
                Assert.Equal(2, Directory.GetFiles(KeysFolder).Length);
                throw new InvalidOperationException();
            }));

        Assert.Empty(Directory.GetFiles(KeysFolder));
    }

    [Theory]
    [InlineData(Role.Admin)]
    [InlineData(Role.Accountant)]
    [InlineData(Role.AdmissionClerk)]
    [InlineData(Role.Receptionist)]
    [InlineData(Role.Teacher)]
    public async Task Only_the_principal_goes_on_with_setup(Role role)
    {
        var user = await SchoolWithPrincipal();
        var other = user with { Role = role };
        var codes = SafetyAction.Make(user).Value;
        await SafetyAction.PrintAsync(School, codes, "Printer");
        var rows = Read<int>("SELECT count(*) FROM audit_log;");

        foreach (var refused in new[]
        {
            await Record(other, SetupStep.Classes),
            await new SaveYearsAction(Store, _clock).RunAsync(other, new SchoolYears(4, new(2026, 12, 1))),
            await SafetyAction.SaveAsync(other, codes, codes.RecoveryKey[^7..], BackupPassword, Backups),
        })
        {
            Assert.Equal(AppErrorKind.Permission, refused.Error?.Kind);
        }

        Assert.Equal(rows, Read<int>("SELECT count(*) FROM audit_log;"));
        Assert.False(File.Exists(Path.Combine(KeysFolder, "password.json")));
    }

    [Fact]
    public async Task A_folder_that_cannot_hold_backups_is_refused()
    {
        var user = await SchoolWithPrincipal();
        var file = Path.Combine(_root, "a file");
        File.WriteAllText(file, "");

        Assert.Equal(AppErrorKind.Input, (await Safety(user, folder: file)).Saved.Error!.Kind);
        Assert.Equal(SetupStep.Safety, Progress.Next);
    }

    // Step 6.

    [Fact]
    public void New_sections_get_the_next_free_letters()
    {
        SectionRow[] saved = [new(1, null, "b"), new(1, null, "Rose"), new(2, null, "A")];

        Assert.Equal(["A", "C"], SetupSections.ToAdd(1, saved, 4).Select(section => section.Name));
        Assert.Equal(["B"], SetupSections.ToAdd(2, saved, 2).Select(section => section.Name));
        Assert.Empty(SetupSections.ToAdd(1, saved, 0));
        Assert.Equal(26, SetupSections.ToAdd(3, saved, 26).Count);
    }

    private sealed class Sheet : IRecoverySheet
    {
        public bool Works { get; set; } = true;

        public IReadOnlyList<string> Printers() => ["Printer"];

        public TestPrint Print(string school, SafetyCodes codes, string printer) => new(Works, "");

        public Result SavePdf(string school, SafetyCodes codes, string path) =>
            Works ? Result.Success() : Result.Failure(new AppError(AppErrorKind.Outside, ""));
    }
}
