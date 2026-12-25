using SchoolManager.Application.Backup;
using Xunit;

namespace SchoolManager.Application.Tests;

/// <summary>TASK-047: the list of backups and the time of the next one.</summary>
public sealed class BackupListTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("backup-list-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Only_finished_backups_are_listed_newest_first_and_once()
    {
        foreach (var name in new[]
        {
            "SchoolManager-20261224-130000-DAILY.smbackup", "SchoolManager-20261225-090000-PRE_RESTORE.smbackup",
            "SchoolManager-20261223-090000-MANUAL-2.smbackup", ".backup-1234.tmp", ".backup-1234.db", "notes.txt",
            "SchoolManager-20269999-090000-DAILY.smbackup", "SchoolManager-20261225-090000-DAILY.smbackup.tmp",
        })
        {
            File.WriteAllText(Path.Combine(_folder, name), "12345");
        }

        var listed = BackupFiles.List([_folder, _folder + Path.DirectorySeparatorChar, "", Path.Combine(_folder, "none")]).Files;

        Assert.Equal([BackupKind.PreRestore, BackupKind.Daily, BackupKind.Manual], listed.Select(file => file.Kind));
        Assert.Equal((new DateTime(2026, 12, 25, 9, 0, 0), 5), (listed[0].MadeAt, listed[0].SizeBytes));
    }

    [Theory]
    [InlineData("2026-12-25 13:00", "2026-12-25 15:00", "2026-12-26 13:00")]
    [InlineData("2026-12-25 09:00", "2026-12-25 10:00", "2026-12-25 13:00")]
    [InlineData("2026-12-24 13:00", "2026-12-25 12:59", "2026-12-25 13:00")]
    [InlineData("2026-12-24 13:00", "2026-12-25 13:00", null)]
    [InlineData(null, "2026-12-25 10:00", null)]
    public void The_next_backup_is_at_the_daily_time_or_is_due_now(string? last, string now, string? next)
    {
        DateTimeOffset At(string text) => new(DateTime.Parse(text, System.Globalization.CultureInfo.InvariantCulture));
        var facts = new BackupFacts(
            _folder, new TimeOnly(13, 0), 14, 12, 7, null, null, null, null, last is null ? null : At(last), null, false);

        Assert.Equal(next is null ? null : At(next).DateTime, BackupSchedule.NextAt(facts, At(now)));
    }
}
