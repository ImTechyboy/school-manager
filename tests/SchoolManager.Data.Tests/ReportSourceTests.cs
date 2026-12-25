using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Application.Reports;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Reports;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>BUG-084 (QA's test on PR 22): every kind of private detail stops the report.</summary>
public sealed class ReportSourceTests : IDisposable
{
    private const string At = "2026-12-25T05:00:00Z";
    private readonly TestDatabase _database = new();
    private readonly string _logs = Directory.CreateTempSubdirectory("report-src-").FullName;

    public ReportSourceTests()
    {
        using var connection = _database.Factory.OpenOrCreate();
        new MigrationRunner("1.0.0").Upgrade(connection, _ => { });
        connection.Execute("""
            INSERT INTO student (id, admission_no, full_name, name_hindi, search_text, date_of_birth, gender,
                                 admission_date, address, srn_apaar_id, created_at, created_by)
            VALUES (1, 1, 'Pupil Aone', 'दिया वर्मा', 'x', '2015-05-01', 'MALE', '2026-04-01', 'Model Town Lane', 'SRN5550001', @At, 1);
            INSERT INTO guardian (student_id, relation, full_name, name_hindi, phone, phone_digits, email, created_at, created_by)
            VALUES (1, 'FATHER', 'Parent Btwo', 'राम वर्मा', '9811100001', '9811100001', 'btwo@example.in', @At, 1);
            INSERT INTO staff (id, staff_no, full_name, name_hindi, designation, phone, address, bank_account, pan, uan, esi_no, bank_ifsc,
                               joined_on, created_at, created_by)
            VALUES (1, 'S1', 'Staff Cthree', 'सीता देवी', 'Teacher', '9811100002', 'Canal Road Colony', '55667788990', 'ABCDE1234F', '100200300400', '3100456789', 'SBIN0001234', '2020-04-01', @At, 1);
            INSERT INTO vehicle (registration_no, seats, driver_name, driver_phone, created_at, created_by)
            VALUES ('HR12X0001', 40, 'Driver Dfour', '9811100003', @At, 1);
            INSERT INTO app_user (id, username, display_name, role, password_hash, created_at, created_by)
            VALUES (2, 'efive', 'User Efive', 'ADMIN', 'not-a-hash', @At, 1);
            """, new { At });
    }

    public void Dispose()
    {
        _database.Dispose();
        Directory.Delete(_logs, recursive: true);
    }

    [Theory]
    [InlineData("nothing private", true)]
    [InlineData("Pupil Aone", false)]
    [InlineData("दिया वर्मा", false)]
    [InlineData("Model Town Lane", false)]
    [InlineData("SRN5550001", false)]
    [InlineData("Parent Btwo", false)]
    [InlineData("राम वर्मा", false)]
    [InlineData("9811100001", false)]
    [InlineData("btwo@example.in", false)]
    [InlineData("Staff Cthree", false)]
    [InlineData("सीता देवी", false)]
    [InlineData("9811100002", false)]
    [InlineData("Canal Road Colony", false)]
    [InlineData("55667788990", false)]
    [InlineData("ABCDE1234F", false)]
    [InlineData("Driver Dfour", false)]
    [InlineData("9811100003", false)]
    [InlineData("User Efive", false)]
    [InlineData("100200300400", false)]
    [InlineData("3100456789", false)]
    [InlineData("SBIN0001234", false)]
    public void Every_kind_of_private_detail_stops_the_report(string text, bool allowed)
    {
        File.WriteAllText(Path.Combine(_logs, "app-20261225.log"), text + "\n");
        var report = new ProblemReport(new ReportDataReader(_database.Factory), _logs, "1.0.0",
            () => new PcFacts("Windows 11", 0, "1366 x 768", []), new Day());

        Assert.Equal(allowed, report.Prepare().IsSuccess);
    }

    private sealed class Day : IClock
    {
        public DateTimeOffset UtcNow => new(2026, 12, 25, 5, 0, 0, TimeSpan.Zero);

        public DateOnly Today => new(2026, 12, 25);
    }
}
