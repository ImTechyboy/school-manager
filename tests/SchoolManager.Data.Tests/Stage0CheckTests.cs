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

    [Fact]
    public void Keep_saving_with_too_little_space_gives_a_plain_message_and_leaves_nothing()
    {
        Assert.Equal(SampleData.DiskFull, CrashCheck.Prepare(_folder, neededFreeBytes: long.MaxValue));
        Assert.Empty(Directory.GetFileSystemEntries(_folder));
    }

    [Fact]
    public void Keep_saving_keeps_its_data_until_the_most_receipts_and_then_starts_again()
    {
        Assert.Null(CrashCheck.Prepare(_folder, neededFreeBytes: 0));

        using (var connection = SampleData.Open(_folder))
        {
            SampleData.SaveReceipt(connection, new Random(1));
            SampleData.SaveReceipt(connection, new Random(2));
        }

        Assert.Null(CrashCheck.Prepare(_folder, neededFreeBytes: 0, mostReceipts: 3));
        Assert.Equal(2, CrashCheck.Check(_folder).Receipts);

        Assert.Null(CrashCheck.Prepare(_folder, neededFreeBytes: 0, mostReceipts: 2));
        Assert.Equal(0, CrashCheck.Check(_folder).Receipts);
    }

    [Fact]
    public void A_writer_that_ends_at_once_is_not_waited_for_and_its_message_is_kept()
    {
        // There is no data in the folder, so CrashWriter says so and ends.
        var clock = System.Diagnostics.Stopwatch.StartNew();

        var saving = CrashCheck.SaveUntilKilled(_folder, CrashCheck.Writer, TimeSpan.Zero);

        Assert.Null(saving.Saved);
        Assert.StartsWith("The saved key was not found.", saving.Said);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30), $"Waited {clock.Elapsed}.");
    }

    [Fact]
    public void A_check_that_could_not_stop_the_writer_says_not_run()
    {
        var result = CrashCheck.Run(_folder, 3, Path.Combine(_folder, "no-such-program"));

        Assert.False(result.Passed);
        Assert.StartsWith("Not run. ", result.Verdict);
    }

    [Fact]
    public void The_check_notices_a_damaged_file()
    {
        SampleData.Create(_folder, students: 200, feesEach: 0, receiptsEach: 0);
        var file = Path.Combine(_folder, SampleData.FileName);
        var bytes = File.ReadAllBytes(file);
        bytes[bytes.Length / 2] ^= 1;
        File.WriteAllBytes(file, bytes);

        Assert.Equal("The database is damaged.", CrashCheck.Check(_folder).Message);
    }

    [Fact]
    public void The_check_notices_a_row_that_points_to_nothing()
    {
        SampleData.Create(_folder, students: 2, feesEach: 0, receiptsEach: 0);

        using (var connection = SampleData.Open(_folder))
        {
            SampleData.SaveReceipt(connection, new Random(1));
            using var command = connection.CreateCommand();
            command.CommandText = """
                PRAGMA foreign_keys = OFF;
                INSERT INTO student (id, admission_no, full_name, search_text, date_of_birth, gender, admission_date, created_at, created_by)
                VALUES (99, 'X', 'X', 'x', '2015-06-15', 'OTHER', '2026-04-01', '2026-12-24', 999);
                """;
            command.ExecuteNonQuery();
        }

        Assert.Equal("Some rows point to rows that are not there.", CrashCheck.Check(_folder).Message);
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
        Assert.Contains("Most memory in use while timing: ", saved);
        Assert.Contains("Target 350 MB: ", saved);
        Assert.Contains("Highest memory since the app opened, for information: ", saved);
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
