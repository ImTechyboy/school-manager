using System.IO.Compression;
using System.Text;
using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Application.Reports;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Reports;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TEST-129 and RULE-20: what a problem report holds, and what stops it.</summary>
public sealed class ProblemReportTests : IDisposable
{
    private const string At = "2026-12-25T05:00:00Z";

    private const string PasswordHash = "pbkdf2.600000.q83vEjRWeJA9kL2mNbVcXz1aSdFgHjKl.Zm9vYmFyYmF6cXV4MTIzNDU2Nzg";

    private const string LicenceKey = "AVNhbXBsZSBTY2hvb2w.Qm9ndXMtc2lnbmF0dXJlLTEyMzQ1Njc4OTAtYWJjZGVmZ2hpamtsbW5vcA";

    private static readonly string[] First =
        ["Aarav", "Diya", "Vihaan", "Ananya", "Kabir", "Ishita", "Reyansh", "Meher", "Arjun", "Saanvi"];

    private static readonly string[] Last =
        ["Sharma", "Verma", "Gupta", "Malik", "Chauhan", "Dahiya", "Saini", "Yadav", "Bansal", "Hooda"];

    private readonly TestDatabase _database = new();
    private readonly string _logs = Directory.CreateTempSubdirectory("report-logs-").FullName;
    private readonly List<string> _printers = ["HP LaserJet 1005"];
    private readonly List<string> _secret = [];

    public ProblemReportTests()
    {
        using var connection = _database.Factory.OpenOrCreate();
        new MigrationRunner("1.0.0").Upgrade(connection, _ => { });

        connection.Execute(
            """
            INSERT INTO school_profile (id, name, licence_key, created_at, created_by)
            VALUES (1, 'Sample School', @LicenceKey, @At, 1);
            INSERT INTO app_user (id, username, display_name, role, password_hash, pin_hash, created_at, created_by)
            VALUES (2, 'sunita', 'Sunita Rani', 'PRINCIPAL', @PasswordHash, @PasswordHash, @At, 1);
            INSERT INTO staff (id, staff_no, full_name, designation, phone, joined_on, created_at, created_by)
            VALUES (1, 'S1', 'Rakesh Kumar', 'Teacher', '+91 94160-55555', '2020-04-01', @At, 1);
            INSERT INTO backup_log (kind, file_path, size_bytes, succeeded, message, at, user_id)
            VALUES ('DAILY', 'D:\Rakesh Kumar\school.smbackup', 52000, 1, 'Sunita Rani', @At, 1);
            """,
            new { LicenceKey, PasswordHash, At });

        for (var i = 1; i <= 100; i++)
        {
            var name = $"{First[i % 10]} {Last[i / 10 % 10]}";
            var parent = $"{Last[i % 10]} Singh {First[i / 10 % 10]}";
            var phone = $"98{i:D3}4{i:D4}";
            connection.Execute(
                """
                INSERT INTO student (id, admission_no, full_name, name_hindi, search_text, date_of_birth, gender,
                                     admission_date, created_at, created_by)
                VALUES (@i, @i, @name, 'आरव शर्मा', @name, '2015-05-01', 'MALE', '2026-04-01', @At, 1);
                INSERT INTO guardian (student_id, relation, full_name, phone, phone_digits, created_at, created_by)
                VALUES (@i, 'FATHER', @parent, @phone, @phone, @At, 1);
                """,
                new { i, name, parent, phone, At });
            _secret.AddRange([name, parent, phone]);
        }

        _secret.AddRange(["Sunita Rani", "Rakesh Kumar", "9416055555", "आरव शर्मा", PasswordHash, LicenceKey]);
    }

    public void Dispose()
    {
        _database.Dispose();
        Directory.Delete(_logs, recursive: true);
    }

    private ProblemReport Report() => new(
        new ReportDataReader(_database.Factory),
        _logs,
        "1.2.3",
        () => new PcFacts("Microsoft Windows 10.0.19045", 4L * 1024 * 1024 * 1024, "1366 x 768", _printers),
        new FixedDay());

    private void Log(string day, string text) => File.WriteAllText(Path.Combine(_logs, $"app-{day}.log"), text);

    private static Dictionary<string, string> Open(PreparedReport report)
    {
        using var zip = new ZipArchive(new MemoryStream(report.Zip));

        return zip.Entries.ToDictionary(e => e.FullName, e =>
        {
            using var reader = new StreamReader(e.Open(), Encoding.UTF8);
            return reader.ReadToEnd();
        });
    }

    // TEST-129
    [Fact]
    public void A_report_of_a_filled_school_holds_no_name_phone_hash_or_key()
    {
        Log("20261225", """
            2026-12-25 10:31:02.114 +05:30 [ERR] Error 7F3A: System.InvalidOperationException (0x80131509)
              at SchoolManager.Desktop.Shell.ShellWindow.Show

            """);

        var made = Report().Prepare();

        Assert.True(made.IsSuccess, made.Error?.Message);
        var files = Open(made.Value);
        Assert.Equal(made.Value.Items.Select(i => i.File), files.Keys);
        Assert.Equal(["about.txt", "tables.txt", "backups.txt", "logs/app-20261225.log"], files.Keys);
        Assert.Contains("HP LaserJet 1005", files["about.txt"]);
        Assert.Contains("4096 MB", files["about.txt"]);
        Assert.Contains("student: 100", files["tables.txt"]);
        Assert.Equal($"{At} DAILY worked 52000 bytes\n", files["backups.txt"]);

        var all = string.Concat(files.Values);
        Assert.All(_secret, secret => Assert.DoesNotContain(secret, all, StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("Could not save Diya Sharma.")]
    [InlineData("could not save DIYA   SHARMA")]
    [InlineData("आरव शर्मा")]
    [InlineData("Sunita Rani logged in")]
    [InlineData("call 9800140001 now")]
    [InlineData("call 98001-40001")]
    [InlineData("call +91 9416055555")]
    [InlineData(PasswordHash)]
    [InlineData(LicenceKey)]
    [InlineData("key 0123456789abcdef0123456789abcdef")]
    [InlineData("7KQ2-M9XD-4TRB-8HNC-2WPF-6JVA-3SYE-5GZ1")]
    [InlineData("7kq2 m9xd 4trb 8hnc 2wpf 6jva 3sye 5gz1")]
    public void Private_text_in_a_log_stops_the_report(string leaked)
    {
        Log("20261224", $"[ERR] {leaked}\n");

        var made = Report().Prepare();

        Assert.Equal(ProblemReport.HoldsPrivateDetails, made.Error?.Message);
    }

    [Fact]
    public void A_printer_named_after_a_student_stops_the_report()
    {
        _printers.Add("Diya Sharma's printer");

        Assert.False(Report().Prepare().IsSuccess);
    }

    [Fact]
    public void Only_the_last_seven_days_of_logs_go_in()
    {
        Log("20261218", "old\n");
        Log("20261219", "first\n");
        Log("20261219_001", "second\n");
        Log("20261225", "today\n");
        File.WriteAllText(Path.Combine(_logs, "notes.txt"), "not a log");

        var files = Open(Report().Prepare().Value);

        Assert.Equal(
            ["logs/app-20261219.log", "logs/app-20261219_001.log", "logs/app-20261225.log"],
            files.Keys.Where(f => f.StartsWith("logs/", StringComparison.Ordinal)));
    }

    [Fact]
    public void A_log_that_is_still_being_written_is_read()
    {
        using var writer = new FileStream(
            Path.Combine(_logs, "app-20261225.log"), FileMode.Create, FileAccess.Write, FileShare.Read);
        writer.Write("open\n"u8);
        writer.Flush();

        Assert.Equal("open\n", Open(Report().Prepare().Value)["logs/app-20261225.log"]);
    }

    [Fact]
    public void Saving_writes_exactly_what_was_listed_and_a_failure_leaves_nothing()
    {
        var report = Report();
        var made = report.Prepare().Value;
        var path = Path.Combine(_logs, "report.zip");

        Assert.True(report.Save(made, path).IsSuccess);
        Assert.Equal(made.Zip, File.ReadAllBytes(path));

        var missing = Path.Combine(_logs, "no-such-folder", "report.zip");
        Assert.Equal(ProblemReport.CouldNotSave, report.Save(made, missing).Error?.Message);
        Assert.False(File.Exists(missing + ".part"));
    }

    private sealed class FixedDay : IClock
    {
        public DateTimeOffset UtcNow => new(2026, 12, 25, 5, 0, 0, TimeSpan.Zero);

        public DateOnly Today => new(2026, 12, 25);
    }
}
