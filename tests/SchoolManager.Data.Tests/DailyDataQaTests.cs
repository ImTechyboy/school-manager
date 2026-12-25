using Dapper;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Data.Backup;
using SchoolManager.Data.Connection;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>QA regression tests for TASK-013 (BUG-069).</summary>
public sealed class DailyDataQaTests : IDisposable
{
    private readonly TestPc _pc = new("Sunrise School");
    private readonly SetClock _clock = new() { UtcNow = new(2027, 3, 10, 9, 0, 0, TimeSpan.Zero) };

    public void Dispose() => _pc.Dispose();

    // Only one page of the student table is damaged, so the data still opens and can be read.
    [Fact]
    public void The_quick_check_finds_one_damaged_page()
    {
        var page = _pc.Read<long>("SELECT rootpage FROM sqlite_schema WHERE name = 'student';");

        using (var stream = new FileStream(_pc.DatabasePath, FileMode.Open))
        {
            stream.Seek(((page - 1) * 4096) + 2000, SeekOrigin.Begin);
            stream.Write(new byte[500]);
        }

        Assert.True(Data().Read().IsSuccess);
        Assert.Equal(StartState.DataDamaged, Start(Data()).State);
    }

    [Fact]
    public void Nothing_opens_the_data_before_the_undo()
    {
        var steps = new Steps(Data());

        Start(steps);

        Assert.Equal(["undo", "check", "upgrade", "read"], steps.Done);
    }

    [Fact]
    public void A_history_row_later_than_now_shows_a_wrong_clock()
    {
        Assert.False(Start(Data()).ClockLooksWrong);

        using (var unit = new UnitOfWork(_pc.Database, new SetClock { UtcNow = _clock.UtcNow.AddDays(1) }))
        {
            unit.History.Add(CurrentUser.System, new HistoryEntry("EDIT", "student", 1));
            unit.Commit();
        }

        Assert.True(Start(Data()).ClockLooksWrong);
    }

    [Fact]
    public void The_facts_come_from_the_right_rows()
    {
        Log("USB", 1, day: 1);
        Log("DAILY", 1, day: 6); // The clock was wrong here, and was then put right.
        Log("MANUAL", 1, day: 3);
        Log("PRE_RESTORE", 1, day: 4);
        Log("RESTORE", 1, day: 5);
        Log("DAILY", 0, day: 5);

        var facts = Data().Read().Value;

        Assert.Equal(
            (Day(1), Day(1), Day(4), Day(3), Day(5), true),
            (facts.FirstBackupAt, facts.LastUsbAt, facts.LastBackupAt, facts.LastDailyAt, facts.LastAttemptAt, facts.LastAttemptFailed));
    }

    private static DateTimeOffset? Day(int day) => new DateTimeOffset(2027, 3, day, 8, 0, 0, TimeSpan.Zero);

    private void Log(string kind, int succeeded, int day) => _pc.Execute(
        "INSERT INTO backup_log (kind, file_path, succeeded, at, user_id) "
            + $"VALUES ('{kind}', 'x', {succeeded}, '2027-03-0{day}T08:00:00Z', 1);");

    private DailyData Data() => new(_pc.Database, _pc.Reader(), _clock);

    private StartReport Start(IDailyData data) => new StartupCheck(data, _clock).Run(() => false);

    private sealed class SetClock : IClock
    {
        public DateTimeOffset UtcNow { get; init; }

        public DateOnly Today => DateOnly.FromDateTime(UtcNow.ToLocalTime().DateTime);
    }

    private sealed class Steps(IDailyData data) : IDailyData
    {
        public List<string> Done { get; } = [];

        public Result<bool> UndoUnfinishedRestore() => Note("undo", data.UndoUnfinishedRestore());

        public Result QuickCheck() => Note("check", data.QuickCheck());

        public Result Upgrade() => Note("upgrade", data.Upgrade());

        public Result<BackupFacts> Read() => Note("read", data.Read());

        public Result<bool> FullCheckIfDue(DateTimeOffset now) => Note("full", data.FullCheckIfDue(now));

        private T Note<T>(string step, T result)
        {
            Done.Add(step);
            return result;
        }
    }
}
