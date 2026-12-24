using SchoolManager.Stage0;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>The power-cut and speed checks of the Stage 0 app, which need no screen.</summary>
public sealed class Stage0CheckTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("stage0-data-").FullName;

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, recursive: true);
    }

    // TEST-021.
    [Fact]
    public void Fifty_sudden_stops_leave_no_half_receipt_and_no_missing_number()
    {
        var result = CrashCheck.Run(_folder, 50, CrashCheck.Writer);

        Assert.True(result.Passed, result.Message);
        Assert.Equal(50, result.GoodRounds);
        Assert.True(result.Receipts >= 50, result.Message);
        Assert.Empty(Directory.GetFileSystemEntries(_folder));
    }

    [Theory]
    // A receipt whose lines do not add up, a number used up with no receipt, and a fee left alone.
    [InlineData("""
        INSERT INTO receipt (receipt_no, financial_year_id, academic_year_id, student_id, receipt_date, total_paise,
          balance_after_paise, mode, split_mode, print_snapshot_json, request_id, created_at, created_by)
        VALUES ('2026-27/0002', 1, 1, 1, '2026-12-24', 100, 0, 'CASH', 'A', '{}', 'half', '2026-12-24', 1);
        UPDATE number_series SET next_number = 3;
        """, "Half saved")]
    [InlineData("UPDATE number_series SET next_number = next_number + 1;", "missing")]
    [InlineData("""
        INSERT INTO charge (student_id, fee_head_id, source, period_label, due_date, gross_paise, created_at, created_by)
        VALUES (1, 1, 'PLAN', 'Sample', '2026-12-24', 100, '2026-12-24', 1);
        """, "Half saved")]
    public void The_check_notices_bad_data(string damage, string message)
    {
        SampleData.Create(_folder, students: 2, feesEach: 0, receiptsEach: 0);

        using (var connection = SampleData.Open(_folder))
        {
            SampleData.SaveReceipt(connection, new Random(1));
            Assert.True(CrashCheck.Check(_folder).Good);

            using var command = connection.CreateCommand();
            command.CommandText = damage;
            command.ExecuteNonQuery();
        }

        var state = CrashCheck.Check(_folder);

        Assert.False(state.Good);
        Assert.Contains(message, state.Message);
    }

    // The same check on a small school. TEST-022 is run by hand on the Windows 11 PC.
    [Fact]
    public void The_speed_check_times_each_action_and_records_the_PC()
    {
        var lines = SpeedCheck.Run(Path.Combine(_folder, "speed"), students: 40, neededFreeBytes: 0);
        var file = Path.Combine(_folder, "results.txt");

        SpeedCheck.Save(file, "Speed check", lines);
        var saved = File.ReadAllText(file);

        Assert.Contains("40 students, 1,920 fees, 320 receipts", saved);
        Assert.Contains("Student search: slowest", saved);
        Assert.Contains("One student's fees: slowest", saved);
        Assert.Contains("Unpaid list: slowest", saved);
        Assert.Contains("Save a receipt", saved);
        Assert.Contains("Memory: ", saved);
        Assert.Contains("Processor: ", saved);
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(_folder, "speed")));
    }

    [Fact]
    public void Too_little_disk_space_gives_a_plain_message_and_leaves_nothing()
    {
        var folder = Path.Combine(_folder, "speed");

        var lines = SpeedCheck.Run(folder, neededFreeBytes: long.MaxValue);

        Assert.Equal([SampleData.DiskFull], lines);
        Assert.Empty(Directory.GetFileSystemEntries(folder));
    }
}
