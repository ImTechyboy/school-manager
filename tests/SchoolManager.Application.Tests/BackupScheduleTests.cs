using System.Globalization;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using Xunit;

namespace SchoolManager.Application.Tests;

/// <summary>TEST-041, and when a backup is due.</summary>
public sealed class BackupScheduleTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("schedule-test-").FullName;
    private readonly Fake _pc;
    private readonly BackupSchedule _schedule;

    public BackupScheduleTests()
    {
        _pc = new Fake(_folder);
        _schedule = new BackupSchedule(_pc, _pc, _pc);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // TEST-041
    [Fact]
    public void Forty_days_leave_the_last_14_days_and_the_newest_of_each_month()
    {
        foreach (var other in new[] { "MANUAL", "PRE_UPDATE", "PRE_RESTORE", "USB" })
        {
            File.WriteAllText(Path.Combine(_folder, $"SchoolManager-20260101-090000-{other}.smbackup"), "x");
        }

        var first = new DateTime(2026, 11, 22, 14, 0, 0);

        for (var day = 0; day < 40; day++)
        {
            _pc.Local = first.AddDays(day);
            Assert.NotNull(_schedule.RunIfDue(BackupMoment.WhileOpen).Value);
        }

        // 22 November to 31 December: the last 14 days, and 30 November for its month.
        Assert.Equal(
            ["20261130", .. Enumerable.Range(18, 14).Select(day => $"202612{day}")],
            Dates("DAILY"));
        Assert.Equal(4, Directory.GetFiles(_folder).Count(path => !path.Contains("-DAILY", StringComparison.Ordinal)));
    }

    [Fact]
    public void Only_12_months_are_kept()
    {
        for (var month = 0; month < 30; month++)
        {
            _pc.Local = new DateTime(2025, 1, 5, 14, 0, 0).AddMonths(month);
            _schedule.RunIfDue(BackupMoment.Start);
        }

        // With one backup a month, the 14 newest days reach further back than the 12 months.
        Assert.Equal(14, Dates("DAILY").Length);
    }

    [Fact]
    public void A_file_dated_after_the_new_backup_is_left_alone()
    {
        var future = Path.Combine(_folder, "SchoolManager-20300101-130000-DAILY.smbackup");
        File.WriteAllText(future, "x");
        _pc.Local = new DateTime(2026, 12, 25, 14, 0, 0);

        _schedule.RunIfDue(BackupMoment.Start);

        Assert.True(File.Exists(future));
    }

    [Theory]
    // No backup yet, and 3 days closed.
    [InlineData(null, "2026-12-25 09:00", BackupMoment.Start, true)]
    [InlineData("2026-12-22 13:00", "2026-12-25 09:00", BackupMoment.Start, true)]
    // Yesterday's was made: nothing until 1:00 PM.
    [InlineData("2026-12-24 13:00", "2026-12-25 09:00", BackupMoment.Start, false)]
    [InlineData("2026-12-24 13:00", "2026-12-25 12:59", BackupMoment.WhileOpen, false)]
    [InlineData("2026-12-24 13:00", "2026-12-25 13:00", BackupMoment.WhileOpen, true)]
    // Closing before 1:00 PM.
    [InlineData("2026-12-24 13:00", "2026-12-25 12:00", BackupMoment.Closing, true)]
    [InlineData("2026-12-25 10:00", "2026-12-25 12:00", BackupMoment.Closing, false)]
    [InlineData("2026-12-25 13:01", "2026-12-25 17:00", BackupMoment.Closing, false)]
    // The clock was moved back a day.
    [InlineData("2026-12-25 13:00", "2026-12-24 15:00", BackupMoment.Start, true)]
    public void A_backup_is_due(string? last, string now, BackupMoment moment, bool due) =>
        Assert.Equal(due, BackupSchedule.IsDue(
            last is null ? null : DateTime.Parse(last, CultureInfo.InvariantCulture),
            DateTime.Parse(now, CultureInfo.InvariantCulture),
            new TimeOnly(13, 0),
            moment));

    [Theory]
    [InlineData("")]
    [InlineData("backups")]
    public void With_no_backup_folder_nothing_is_tried_or_written(string folder)
    {
        _pc.Folder = folder;
        _pc.Local = new DateTime(2026, 12, 25, 14, 0, 0);

        Assert.Null(_schedule.RunIfDue(BackupMoment.Closing).Value);

        Assert.Equal(0, _pc.Tries);
        Assert.False(BackupSchedule.Status(_pc.Read().Value, _pc.UtcNow).SetUp);
    }

    [Fact]
    public void While_open_a_failed_backup_waits_an_hour_before_the_next_try()
    {
        _pc.Fails = true;
        _pc.Local = new DateTime(2026, 12, 25, 14, 0, 0);
        Assert.False(_schedule.RunIfDue(BackupMoment.WhileOpen).IsSuccess);

        _pc.Local = _pc.Local.AddMinutes(59);
        Assert.True(_schedule.RunIfDue(BackupMoment.WhileOpen).IsSuccess);
        Assert.Equal(1, _pc.Tries);
        Assert.True(BackupSchedule.Status(_pc.Read().Value, _pc.UtcNow).Failed);

        _pc.Local = _pc.Local.AddMinutes(1);
        _schedule.RunIfDue(BackupMoment.WhileOpen);
        Assert.Equal(2, _pc.Tries);
    }

    [Theory]
    [InlineData(48, false)]
    [InlineData(49, true)]
    public void The_last_backup_is_old_after_2_days(int hours, bool old)
    {
        _pc.Local = new DateTime(2026, 12, 25, 14, 0, 0);
        _schedule.RunIfDue(BackupMoment.Start);

        var status = BackupSchedule.Status(_pc.Read().Value, _pc.UtcNow.AddHours(hours));

        Assert.Equal(old, status.Old);
    }

    [Theory]
    [InlineData(null, 7, false)]
    [InlineData(null, 8, true)]
    [InlineData(5, 12, false)]
    [InlineData(5, 13, true)]
    public void The_USB_reminder_comes_after_7_days(int? copiedOnDay, int today, bool due)
    {
        var start = new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);
        var facts = _pc.Read().Value with
        {
            FirstBackupAt = start,
            LastUsbAt = copiedOnDay is { } day ? start.AddDays(day) : null,
        };

        Assert.Equal(due, BackupSchedule.Status(facts, start.AddDays(today)).UsbDue);
    }

    // TEST-221: the closing message shows only when there is a backup to make.
    [Fact]
    public async Task The_screen_is_told_before_a_backup_and_only_then()
    {
        using var runner = new BackupRunner(_schedule, _pc, _pc);
        var told = 0;
        _pc.Local = new DateTime(2026, 12, 25, 14, 0, 0);

        Assert.NotNull((await runner.BackUpIfDueAsync(BackupMoment.Closing, () => told++)).Value);
        Assert.Null((await runner.BackUpIfDueAsync(BackupMoment.Closing, () => told++)).Value);

        Assert.Equal((1, 1), (told, _pc.Tries));
        Assert.False((await runner.StatusAsync())!.Failed);
    }

    private string[] Dates(string kind) =>
        Directory.GetFiles(_folder, $"*-{kind}.smbackup").Select(path => Path.GetFileName(path).Split('-')[1]).Order().ToArray();

    // A clock, the backups and the data's facts in one.
    // DEC-39: one backup at a time.
    [Fact]
    public async Task Two_askers_at_once_make_one_backup()
    {
        using var runner = new BackupRunner(_schedule, _pc, _pc);
        _pc.Local = new DateTime(2026, 12, 25, 14, 0, 0);

        var both = await Task.WhenAll(
            Enumerable.Range(0, 8).Select(_ => runner.BackUpIfDueAsync(BackupMoment.Closing)));

        Assert.Single(both, made => made.Value is not null);
        Assert.Equal(1, _pc.Tries);
    }

    // BUG-075: closing while a backup runs must say "please wait" at once.
    [Fact]
    public async Task The_screen_is_told_at_once_while_a_backup_is_running()
    {
        using var runner = new BackupRunner(_schedule, _pc, _pc);
        using var running = new SemaphoreSlim(0);
        using var finish = new ManualResetEventSlim();
        _pc.Local = new DateTime(2026, 12, 25, 14, 0, 0);
        _pc.Making = () =>
        {
            running.Release();
            finish.Wait(TimeSpan.FromSeconds(30));
        };

        var first = runner.BackUpIfDueAsync(BackupMoment.WhileOpen);
        Assert.True(await running.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
        var told = 0;
        var closing = runner.BackUpIfDueAsync(BackupMoment.Closing, () => told++);

        Assert.Equal((1, false), (told, closing.IsCompleted));
        finish.Set();
        await Task.WhenAll(first, closing);
        Assert.Equal((1, 1), (told, _pc.Tries));
    }

    private sealed class Fake(string folder) : IClock, IBackups, IDailyData
    {
        private BackupFacts _facts = new("", new TimeOnly(13, 0), 14, 12, 7, null, null, null, null, null, null, false);

        public DateTime Local { get; set; } = new(2026, 12, 25, 9, 0, 0);

        public string Folder { get; set; } = folder;

        public bool Fails { get; set; }

        public int Tries { get; private set; }

        public Action? Making { get; set; }

        public DateTimeOffset UtcNow => new DateTimeOffset(Local, TimeZoneInfo.Local.GetUtcOffset(Local)).ToUniversalTime();

        public DateOnly Today => DateOnly.FromDateTime(Local);

        public Result<BackupInfo> Make(BackupKind kind, string target, CurrentUser user)
        {
            Tries++;
            Making?.Invoke();
            _facts = _facts with { LastAttemptAt = UtcNow, LastAttemptFailed = Fails };

            if (Fails)
            {
                return Result.Failure<BackupInfo>(new AppError(AppErrorKind.Outside, "No."));
            }

            var path = Path.Combine(target, $"SchoolManager-{Local:yyyyMMdd-HHmmss}-DAILY.smbackup");
            File.WriteAllText(path, "x");
            _facts = _facts with { LastDailyAt = UtcNow, LastBackupAt = UtcNow };
            return Result.Success(new BackupInfo(path, 1, ""));
        }

        public Result<BackupFacts> Read() => Result.Success(_facts with { Folder = Folder });

        public Result<IOpenedBackup> Open(string file, string secret, CurrentUser user) => throw new NotSupportedException();

        public Result Restore(IOpenedBackup backup, CurrentUser user) => throw new NotSupportedException();

        public Result<bool> UndoUnfinishedRestore() => Result.Success(false);

        public Result QuickCheck() => Result.Success();

        public Result<bool> FullCheckIfDue(DateTimeOffset now) => Result.Success(false);
    }
}
