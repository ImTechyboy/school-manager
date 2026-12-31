using System.Security.Cryptography;
using Dapper;
using Microsoft.Data.Sqlite;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Data.Backup;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Keys;
using SchoolManager.Data.Repositories;
using SchoolManager.Data.SampleSchools;
using SchoolManager.Domain.Amounts;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>A PC with a real school, and the whole practice school beside it. Making it takes a while, so tests share it.</summary>
public sealed class PracticePc : IAsyncLifetime
{
    internal TestPc Pc { get; } = new("Real School");

    internal PracticeSchool Practice { get; private set; } = null!;

    // The app writes the starting values with the PC's time, so both schools are made at the same moment.
    internal static LoginSchool.Hands Clock { get; } = new() { UtcNow = new(2027, 5, 3, 6, 0, 0, TimeSpan.Zero) };

    internal static SchoolFiles Files(TestPc pc) => new(pc.DatabasePath, pc.KeysFolder, pc.BackupFolder);

    public async ValueTask InitializeAsync()
    {
        Practice = new PracticeSchool(Files(Pc), Pc.Protector, "1.0.0", Clock);
        var made = await Practice.OpenAsync();
        Assert.True(made.IsSuccess, made.Error?.Message);
    }

    public ValueTask DisposeAsync()
    {
        Practice.Dispose();
        Pc.Dispose();
        return ValueTask.CompletedTask;
    }
}

/// <summary>The sample school of TEST_PLAN.md section 4 (TASK-048 part 1). These tests only read it.</summary>
public sealed class SampleSchoolTests(PracticePc shared) : IClassFixture<PracticePc>
{
    private DbConnectionFactory Database => shared.Practice.Database!;

    [Fact]
    public void It_has_400_students_in_every_class_and_a_third_section_in_Class_2()
    {
        using var connection = Database.Open();

        Assert.Equal(400, connection.ExecuteScalar<long>("SELECT count(*) FROM student;"));
        Assert.Equal(31, connection.ExecuteScalar<long>("SELECT count(DISTINCT class_section_id) FROM enrolment;"));
        Assert.Equal("Sunrise Public School|सनराइज पब्लिक स्कूल|1", connection.ExecuteScalar<string>(
            "SELECT name || '|' || name_hindi || '|' || is_practice FROM school_profile;"));
        Assert.Equal(
            PracticeMode.Users.Select(user => user.Username).Order(),
            connection.Query<string>("SELECT username FROM app_user WHERE id > 1 ORDER BY username;"));
    }

    [Theory]
    [InlineData("1042", "Tuition 2500, Transport 1200, Exam 600, Computer 400")]
    [InlineData("1107", "Tuition 1500, Transport 900, Exam 333, Computer 250")]
    [InlineData("1215", "Tuition 2200, Exam 500, Computer 300")]
    [InlineData("1163", "Tuition 2450, Transport 1000, Computer 350, Tuition 2450, Transport 1000, Exam 550, Computer 350")]
    [InlineData("1019", "")]
    [InlineData("1230", "Tuition 3000, Computer 450, Tuition 3000, Exam 800, Computer 450")]
    [InlineData("0988", "Tuition 2800, Computer 450, Bounce charge 250")]
    public void The_students_of_the_test_plan_owe_what_it_says(string admissionNo, string expected) =>
        Assert.Equal(expected, string.Join(", ", Owed(admissionNo).Where(line => !line.IsLateFine)
            .Select(line => $"{line.Fee} {line.Owed.Paise / Money.PaisePerRupee}")));

    [Fact]
    public void Previous_dues_and_a_full_scholarship_are_there()
    {
        var farhan = Owed(NumberOf("Farhan Sheikh"))[0];

        Assert.Equal(Money.FromRupees(7300), farhan.Owed);
        Assert.Empty(Owed(NumberOf("Zoya Mirza")));
        Assert.Equal(0, Read<long>(
            "SELECT count(*) FROM receipt r JOIN student s ON s.id = r.student_id WHERE s.full_name = 'Zoya Mirza';"));
    }

    [Fact]
    public void Brothers_and_sisters_are_linked_and_get_their_discount_but_the_twins_are_not()
    {
        // Aarav pays in full, Diya 10% less and Vihaan 20% less.
        Assert.Equal(
            [2800, 2160, 1600],
            new[] { "Aarav Gupta", "Diya Gupta", "Vihaan Gupta" }.Select(name =>
                Owed(NumberOf(name))[0].Owed.Paise / Money.PaisePerRupee));
        Assert.Equal(1, Read<long>(
            "SELECT count(DISTINCT family_id) FROM student WHERE full_name IN ('Aarav Gupta', 'Diya Gupta', 'Vihaan Gupta');"));
        Assert.Equal(0, Read<long>(
            "SELECT count(family_id) FROM student WHERE full_name IN ('Riya Das', 'Siya Das');"));
    }

    // BUG-197: the app asks this PC which day a time was on, so a day starts at 9:00 in this PC's zone.
    [Theory]
    [InlineData("Pacific Standard Time", -8)]
    [InlineData("Eastern Standard Time", -5)]
    [InlineData("India Standard Time", 5.5)]
    [InlineData("Line Islands Time", 14)]
    public void The_practice_day_is_on_the_same_date_in_any_time_zone(string name, double hours)
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone(name, TimeSpan.FromHours(hours), name, name);
        var day = new DateOnly(2026, 4, 1);

        for (var step = 0; step < 400; step++, day = day.AddDays(1))
        {
            var at = PracticeSchool.OfficeStart(day, zone);

            Assert.Equal(day, DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime));
        }
    }

    [Theory]
    [InlineData("Dev Patel", "SELECT status || ' ' || left_on FROM student WHERE id = @id;", "LEFT 2026-12-15")]
    [InlineData("Sana Ali", "SELECT admission_date FROM student WHERE id = @id;", "2026-08-17")]
    [InlineData("Leela Joshi", "SELECT date_of_birth FROM student WHERE id = @id;", "2016-02-29")]
    [InlineData("Imran Khan", "SELECT count(*) FROM receipt WHERE student_id = @id AND cheque_status = 'BOUNCED';", "1")]
    [InlineData("Neha Rao", "SELECT count(*) FROM receipt WHERE student_id = @id AND cheque_status = 'PENDING';", "1")]
    [InlineData("Arjun Mehta", "SELECT count(*) FROM receipt WHERE student_id = @id AND status = 'CANCELLED';", "2")]
    [InlineData("Pooja Iyer", "SELECT sum(r.total_paise) FROM refund r JOIN receipt p ON p.id = r.receipt_id WHERE p.student_id = @id;", "50000")]
    [InlineData("Rohan Sharma", "SELECT name_hindi FROM student WHERE id = @id;", "रोहन शर्मा")]
    [InlineData("Shrikrishna Kshatriya", "SELECT name_hindi FROM student WHERE id = @id;", "श्रीकृष्ण क्षत्रिय")]
    [InlineData("O'Brien Fernandes", "SELECT count(*) FROM student WHERE id = @id;", "1")]
    [InlineData("=Test", "SELECT count(*) FROM student WHERE id = @id;", "1")]
    [InlineData("Venkatanarasimharajuvaripeta Lakshminarayanan", "SELECT count(*) FROM student WHERE id = @id;", "1")]
    public void The_special_cases_are_there(string name, string sql, string expected)
    {
        using var connection = Database.Open();
        var id = connection.ExecuteScalar<long>("SELECT id FROM student WHERE full_name = @name;", new { name });

        Assert.Equal(expected, connection.ExecuteScalar<string>(sql, new { id }));
    }

    // The expenses and cash movements of the worked example of the daily book (DEC-85).
    [Fact]
    public void The_daily_book_of_the_test_plan_is_there()
    {
        using var connection = Database.Open();
        Assert.Equal(
            ["2026-12-23 CASH 80000", "2026-12-23 UPI 30000"],
            connection.Query<string>("SELECT expense_date || ' ' || mode || ' ' || amount_paise FROM expense ORDER BY id;"));
        Assert.Equal(
            ["2026-12-23 TO_BANK 500000", "2026-12-23 ADDED 100000"],
            connection.Query<string>("SELECT movement_date || ' ' || kind || ' ' || amount_paise FROM cash_movement ORDER BY id;"));

        // The day before is counted, with no gap.
        Assert.Equal(
            ["2026-12-22 0"],
            connection.Query<string>("SELECT business_date || ' ' || gap_paise FROM cash_day;"));
    }

    [Fact]
    public void Everybody_in_the_list_can_log_in_with_the_known_password_and_PIN()
    {
        var login = new LoginService(new UnitOfWorkFactory(Database, shared.Practice.Clock), shared.Practice.Clock);

        foreach (var user in PracticeMode.Users)
        {
            var session = login.LogIn(user.Username, PracticeMode.Password);

            Assert.True(session.IsSuccess, session.Error?.Message);
            Assert.Equal(user.Role, session.Value.User.Role);
            Assert.False(session.Value.MustChooseSecrets);
            Assert.True(login.CheckPin(session.Value.User.Id, PracticeMode.Pin).IsSuccess);
        }
    }

    [Fact]
    public void The_data_is_whole_and_nothing_in_it_is_later_than_the_practice_date()
    {
        using var connection = Database.Open();

        Assert.Equal("ok", connection.ExecuteScalar<string>("PRAGMA integrity_check;"));
        Assert.Empty(connection.Query("PRAGMA foreign_key_check;"));
        Assert.True(connection.ExecuteScalar<string>("SELECT max(created_at) FROM receipt;")!
            .CompareTo("2026-12-23T18:30:00Z") < 0);
        Assert.False(new ReceiptRepository(Database, shared.Practice.Clock)
            .Preview(new Payment(1, Money.Zero, shared.Practice.Clock.Today)).Value.ClockWrong);
    }

    [Fact]
    public async Task It_is_the_same_school_every_time()
    {
        using var pc = new TestPc(null);
        using var second = new PracticeSchool(PracticePc.Files(pc), pc.Protector, "1.0.0", PracticePc.Clock);
        Assert.True((await second.OpenAsync()).IsSuccess);

        var (one, two) = (Tables(Database), Tables(second.Database!));

        Assert.Equal(one.Keys.Order(), two.Keys.Order());
        Assert.All(one.Keys, table => Assert.Equal(one[table], two[table]));
    }

    private static Dictionary<string, List<string>> Tables(DbConnectionFactory database)
    {
        using var connection = database.Open();

        // The version has the PC's own time, and each password hash has its own salt. A login changes the user and the history.
        return connection.Query<string>(
                "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' "
                + "AND name NOT IN ('schema_version', 'app_user') ORDER BY name;").ToList()
            .ToDictionary(table => table, table => connection.Query(
                    $"SELECT * FROM {table}{(table == "audit_log" ? " WHERE action <> 'LOGIN'" : "")};")
                .Select(row => string.Join('|', ((IDictionary<string, object?>)row).Values)).ToList());
    }

    private T Read<T>(string sql)
    {
        using var connection = Database.Open();
        return connection.ExecuteScalar<T>(sql)!;
    }

    private string NumberOf(string name)
    {
        using var connection = Database.Open();
        return connection.QuerySingle<string>("SELECT admission_no FROM student WHERE full_name = @name;", new { name });
    }

    private List<PaymentLine> Owed(string admissionNo)
    {
        using var connection = Database.Open();
        var id = connection.QuerySingle<long>("SELECT id FROM student WHERE admission_no = @admissionNo;", new { admissionNo });
        var preview = new ReceiptRepository(Database, shared.Practice.Clock).Preview(new Payment(id, Money.Zero, PracticeMode.FirstDay));

        Assert.True(preview.IsSuccess, preview.Error?.Message);
        return [.. preview.Value.Lines.Where(line => line.Owed > Money.Zero)];
    }
}

/// <summary>TEST-127, and how practice data stays apart from the real school (RULE-43, DEC-85).</summary>
public sealed class PracticeTests : IDisposable
{
    private readonly TestPc _pc = new("Real School");
    private readonly LoginSchool.Hands _clock = new() { UtcNow = new(2027, 5, 3, 6, 0, 0, TimeSpan.Zero) };
    private int _made;

    public void Dispose() => _pc.Dispose();

    private string Folder => Path.GetDirectoryName(_pc.DatabasePath)!;

    private string PracticePath => Path.Combine(Folder, "practice.db");

    private string PracticeKeys => Path.Combine(_pc.KeysFolder, "practice");

    // With one school and nothing in it, so that it is made at once.
    private PracticeSchool Small(TestPc? pc = null) => new(PracticePc.Files(pc ?? _pc), (pc ?? _pc).Protector, "1.0.0", _clock)
    {
        Fill = FillSmall,
    };

    private Task FillSmall(DbConnectionFactory database)
    {
        _made++;
        using var connection = database.Open();
        connection.Execute(
            """
            INSERT INTO school_profile (id, name, is_practice, created_at, created_by)
            VALUES (1, 'Practice', 1, '2026-04-01T09:00:00Z', 1);
            """);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Making_using_and_resetting_it_leaves_the_real_files_as_they_were()
    {
        _pc.BackUp();
        var note = Path.Combine(Folder, "practice.db.txt");
        File.WriteAllText(note, "Not ours");
        var before = Hashes();
        Assert.Contains(before.Keys, file => file.EndsWith("school.db", StringComparison.Ordinal));

        using var practice = new PracticeSchool(PracticePc.Files(_pc), _pc.Protector, "1.0.0", _clock);
        Assert.True((await practice.OpenAsync()).IsSuccess);
        var receipts = new ReceiptRepository(practice.Database!, practice.Clock);
        var user = new CurrentUser(4, "Accountant", Role.Accountant);
        var asha = Count(practice, "SELECT id FROM student WHERE admission_no = '1042';");

        // Issue 247: every class of the practice school studies a few subjects, so Exams can be tried at once.
        Assert.Equal(4, Count(practice, "SELECT count(*) FROM subject WHERE name IN ('English', 'Hindi', 'Maths', 'Science');"));
        Assert.Equal(0, Count(
            practice,
            """
            SELECT count(*) FROM (
                SELECT k.id FROM class_section k LEFT JOIN class_subject c ON c.class_level_id = k.class_level_id AND c.stream_id IS k.stream_id
                GROUP BY k.id HAVING count(c.id) < 4);
            """));
        var payment = new Payment(asha, Money.FromRupees(500), practice.Clock.Today);
        var lines = receipts.Preview(payment).Value.Lines;
        var paid = await new CollectFeeAction(receipts).RunAsync(
            user, new CollectFee(Guid.NewGuid(), payment, lines, PaymentMode.Cash, null));
        Assert.True(paid.IsSuccess, paid.Error?.Message);
        var receiptsNow = Count(practice, "SELECT count(*) FROM receipt;");
        Assert.Equal(before, Hashes());

        Assert.True((await practice.ResetAsync()).IsSuccess);

        Assert.Equal(receiptsNow - 1, Count(practice, "SELECT count(*) FROM receipt;"));
        Assert.Equal(before, Hashes());
        Assert.Equal("Real School", _pc.Read<string>("SELECT name FROM school_profile;"));
    }

    [Fact]
    public async Task It_is_made_once_and_opened_after_that()
    {
        using (var practice = Small())
        {
            Assert.True((await practice.OpenAsync()).IsSuccess);
            Assert.True((await practice.OpenAsync()).IsSuccess);
        }

        using var next = Small();
        Assert.True((await next.OpenAsync()).IsSuccess);
        Assert.Equal(1, _made);
    }

    [Theory]
    [InlineData("no file")]
    [InlineData("no key")]
    [InlineData("damaged key")]
    [InlineData("damaged file")]
    [InlineData("not practice data")]
    [InlineData("the key of another PC")]
    public async Task It_is_made_again_when_it_cannot_be_used(string problem)
    {
        using (var practice = Small())
        {
            Assert.True((await practice.OpenAsync()).IsSuccess);

            if (problem == "not practice data")
            {
                using var connection = practice.Database!.Open();
                connection.Execute("UPDATE school_profile SET is_practice = 0;");
            }
        }

        var key = Assert.Single(Directory.GetFiles(PracticeKeys));

        switch (problem)
        {
            case "no file":
                File.Delete(PracticePath);
                break;
            case "no key":
                File.Delete(key);
                break;
            case "damaged key":
                File.WriteAllText(key, "{");
                break;
            case "damaged file":
                File.WriteAllBytes(PracticePath, RandomNumberGenerator.GetBytes(20_000));
                break;
            case "the key of another PC":
                using (var other = DataKey.Create())
                {
                    new KeyStore(PracticeKeys, _pc.Protector).SaveForWindowsUser(other);
                }

                break;
        }

        using var again = Small();
        var opened = await again.OpenAsync();

        Assert.True(opened.IsSuccess, opened.Error?.Message);
        Assert.Equal(2, _made);
        Assert.Equal(1, Count(again, "SELECT is_practice FROM school_profile;"));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public async Task Data_of_another_version_of_the_app_is_made_again_and_not_upgraded(int more)
    {
        var known = MigrationRunner.Embedded();
        IReadOnlyList<Migration> longer = [.. known, new Migration(known.Count + 1, "later", "CREATE TABLE later (id INTEGER);")];
        PracticeSchool With(IReadOnlyList<Migration> migrations) => new(PracticePc.Files(_pc), _pc.Protector, "1.0.0", _clock)
        {
            Fill = FillSmall,
            Migrations = migrations,
        };

        using (var first = With(more > 0 ? known : longer))
        {
            Assert.True((await first.OpenAsync()).IsSuccess);
        }

        using var second = With(more > 0 ? longer : known);
        Assert.True((await second.OpenAsync()).IsSuccess);
        Assert.Equal(2, _made);
    }

    [Fact]
    public async Task A_busy_file_is_told_and_not_made_again()
    {
        using var practice = Small();
        Assert.True((await practice.OpenAsync()).IsSuccess);
        using var key = new KeyStore(PracticeKeys, _pc.Protector).OpenForWindowsUser();
        using var other = new DbConnectionFactory(PracticePath, key).Open();
        other.Execute("PRAGMA locking_mode = EXCLUSIVE;");
        other.Execute("UPDATE school_profile SET name = 'Kept';");

        using var second = Small();
        var opened = await second.OpenAsync();

        Assert.False(opened.IsSuccess);
        Assert.Equal(1, _made);
        Assert.Equal("Kept", other.ExecuteScalar<string>("SELECT name FROM school_profile;"));
    }

    [Fact]
    public async Task A_reset_that_fails_leaves_the_old_practice_school()
    {
        using (var practice = Small())
        {
            Assert.True((await practice.OpenAsync()).IsSuccess);
        }

        using (var failing = new PracticeSchool(PracticePc.Files(_pc), _pc.Protector, "1.0.0", _clock)
        {
            Fill = _ => throw new IOException("There is not enough space on the disk."),
        })
        {
            Assert.False((await failing.ResetAsync()).IsSuccess);
        }

        Assert.Equal(["practice.db", "school.db"], Directory.GetFiles(Folder).Select(Path.GetFileName).Order());

        using var after = Small();
        Assert.True((await after.OpenAsync()).IsSuccess);
        Assert.Equal(1, _made);
    }

    [Fact]
    public async Task Each_file_has_its_own_key()
    {
        using var practice = Small();
        Assert.True((await practice.OpenAsync()).IsSuccess);
        using var practiceKey = new KeyStore(PracticeKeys, _pc.Protector).OpenForWindowsUser();

        Assert.Equal(DatabaseProblem.CouldNotUnlock, Assert.Throws<DatabaseException>(
            () => new DbConnectionFactory(PracticePath, _pc.Key).Open()).Problem);
        Assert.Equal(DatabaseProblem.CouldNotUnlock, Assert.Throws<DatabaseException>(
            () => new DbConnectionFactory(_pc.DatabasePath, practiceKey).Open()).Problem);
    }

    [Fact]
    public async Task Practice_data_cannot_be_backed_up()
    {
        using var practice = Small();
        Assert.True((await practice.OpenAsync()).IsSuccess);
        using var connection = practice.Database!.Open();

        var backup = _pc.Writer().Write(connection, BackupKind.Manual, _pc.BackupFolder, CurrentUser.System);

        Assert.Equal("This is practice data. It cannot be backed up or restored as a school.", backup.Error?.Message);
        Assert.False(Directory.Exists(_pc.BackupFolder) && Directory.EnumerateFileSystemEntries(_pc.BackupFolder).Any());
    }

    [Fact]
    public async Task A_backup_of_the_school_holds_the_school_and_not_the_practice_data()
    {
        using var practice = Small();
        Assert.True((await practice.OpenAsync()).IsSuccess);
        var made = _pc.BackUp();
        Assert.True(made.IsSuccess, made.Error?.Message);

        using (var zip = System.IO.Compression.ZipFile.OpenRead(made.Value.Path))
        {
            Assert.DoesNotContain(zip.Entries, entry => entry.FullName.Contains("practice", StringComparison.OrdinalIgnoreCase));
        }

        using var opened = _pc.Reader().Open(made.Value.Path, TestPc.Password, CurrentUser.System).Value;
        Assert.Equal("Real School", opened.Contents.SchoolName);
    }

    [Fact]
    public void A_backup_file_with_practice_data_in_it_is_refused()
    {
        // The app never makes one, so the data turns into practice data after the first check, just before it is copied.
        var made = _pc.BackUp(freeSpace: _ =>
        {
            _pc.Execute("UPDATE school_profile SET is_practice = 1;");
            return long.MaxValue;
        });
        Assert.True(made.IsSuccess, made.Error?.Message);
        _pc.Execute("UPDATE school_profile SET is_practice = 0;");

        var opened = _pc.Reader().Open(made.Value.Path, TestPc.Password, CurrentUser.System);

        Assert.Equal("This is practice data. It cannot be backed up or restored as a school.", opened.Error?.Message);
        Assert.Equal("Real School", _pc.Read<string>("SELECT name FROM school_profile;"));
    }

    [Fact]
    public async Task A_new_PC_is_still_new_after_practice()
    {
        using var pc = new TestPc(null);
        using var practice = Small(pc);
        Assert.True((await practice.OpenAsync()).IsSuccess);
        using var data = new PcData(PracticePc.Files(pc), pc.Protector, "1.0.0", _clock);

        Assert.True(data.IsNewPc());
        Assert.True(data.Create("Real School", "").IsSuccess);
        Assert.False(data.IsNewPc());
        Assert.True((await practice.OpenAsync()).IsSuccess);
        Assert.Equal(1, _made);
    }

    [Fact]
    public async Task The_practice_password_and_PIN_do_not_work_in_the_real_school()
    {
        using var school = new LoginSchool();
        using var practice = new PracticeSchool(
            new SchoolFiles(school.DatabasePath, Path.Combine(school.Root, "keys"), Path.Combine(school.Root, "backups")),
            school.Protector, "1.0.0", _clock)
        {
            Fill = FillSmall,
        };
        Assert.True((await practice.OpenAsync()).IsSuccess);

        foreach (var user in PracticeMode.Users)
        {
            Assert.Equal(LoginService.WrongLogin, school.Login.LogIn(user.Username, PracticeMode.Password).Error?.Message);
        }

        var principal = school.Login.LogIn("principal", school.Password("principal")).Value.User;
        Assert.False(school.Login.CheckPin(principal.Id, PracticeMode.Pin).IsSuccess);
    }

    [Fact]
    public async Task The_practice_date_starts_on_24_December_and_goes_on_each_day()
    {
        using (var practice = Small())
        {
            Assert.True((await practice.OpenAsync()).IsSuccess);
            Assert.Equal(new DateOnly(2026, 12, 24), practice.Clock.Today);
        }

        _clock.UtcNow = _clock.UtcNow.AddDays(9);
        using var later = Small();
        Assert.True((await later.OpenAsync()).IsSuccess);
        Assert.Equal(new DateOnly(2027, 1, 2), later.Clock.Today);
        Assert.Equal(_clock.UtcNow.TimeOfDay, later.Clock.UtcNow.TimeOfDay);

        Assert.True((await later.ResetAsync()).IsSuccess);
        Assert.Equal(new DateOnly(2026, 12, 24), later.Clock.Today);
    }

    private static long Count(PracticeSchool practice, string sql)
    {
        using var connection = practice.Database!.Open();
        return connection.ExecuteScalar<long>(sql);
    }

    // Everything on the PC but the practice school's own files.
    private Dictionary<string, string> Hashes() => Directory.GetFiles(_pc.Root, "*", SearchOption.AllDirectories)
        .Where(file => Path.GetDirectoryName(file) != PracticeKeys
            && file != PracticePath && file != PracticePath + "-wal" && file != PracticePath + "-shm")
        .ToDictionary(file => file, file => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))));
}
