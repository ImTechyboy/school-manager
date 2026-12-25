using SchoolManager.Application.Common;

namespace SchoolManager.Application.Backup;

/// <summary>When the schedule is asked.</summary>
public enum BackupMoment
{
    Start,
    WhileOpen,
    Closing,
}

/// <summary>What the main window shows about backups.</summary>
/// <param name="SetUp">False while no backup folder is chosen.</param>
/// <param name="Old">True if the last backup is more than 2 days old, or there is none.</param>
/// <param name="UsbDue">True if it is time to copy a backup to USB.</param>
/// <param name="Failed">True until a backup works again.</param>
public sealed record BackupStatus(bool SetUp, DateTimeOffset? LastBackupAt, bool Old, bool UsbDue, bool Failed);

/// <summary>
/// The daily backup (ARCHITECTURE.md section 6): at the set time if the app is open, otherwise at
/// the next start or before closing. There is no timer here: the app asks.
/// </summary>
public sealed class BackupSchedule(IBackups backups, IDailyData data, IClock clock)
{
    private static readonly TimeSpan OldAfter = TimeSpan.FromDays(2);

    // While the app stays open, a failed backup is not tried again every time it asks.
    private static readonly TimeSpan RetryAfter = TimeSpan.FromHours(1);

    /// <summary>Whether <see cref="RunIfDue"/> would make a backup now.</summary>
    public bool IsDueNow(BackupMoment moment)
    {
        var read = data.Read();

        return read.IsSuccess && IsDue(read.Value, moment);
    }

    /// <summary>Makes the backup if one is due. The value is null if none was due.</summary>
    public Result<BackupInfo?> RunIfDue(BackupMoment moment)
    {
        var read = data.Read();

        if (!read.IsSuccess)
        {
            return Result.Failure<BackupInfo?>(read.Error!);
        }

        var facts = read.Value;

        if (!IsDue(facts, moment))
        {
            return Result.Success<BackupInfo?>(null);
        }

        var made = backups.Make(BackupKind.Daily, facts.Folder, CurrentUser.System);

        if (!made.IsSuccess)
        {
            return Result.Failure<BackupInfo?>(made.Error!);
        }

        Retention.Apply(facts.Folder, made.Value.Path, facts.KeepDaily, facts.KeepMonthly);
        return Result.Success<BackupInfo?>(made.Value);
    }

    private bool IsDue(BackupFacts facts, BackupMoment moment)
    {
        var now = clock.UtcNow;
        var waiting = moment == BackupMoment.WhileOpen && facts.LastAttemptFailed
            && now - facts.LastAttemptAt < RetryAfter && now >= facts.LastAttemptAt;

        return IsSetUp(facts) && !waiting
            && IsDue(facts.LastDailyAt?.ToLocalTime().DateTime, now.ToLocalTime().DateTime, facts.DailyTime, moment);
    }

    /// <summary>All times are the PC's local time.</summary>
    public static bool IsDue(DateTime? last, DateTime now, TimeOnly dailyTime, BackupMoment moment)
    {
        // A last backup later than now means the clock was moved back. Another one does no harm.
        if (last is not { } made || made > now)
        {
            return true;
        }

        var today = now.Date + dailyTime.ToTimeSpan();
        var latestDue = today <= now ? today : today.AddDays(-1);

        return made < latestDue || (moment == BackupMoment.Closing && made.Date < now.Date);
    }

    /// <summary>When the next daily backup is, in local time. Null if one is due now.</summary>
    public static DateTime? NextAt(BackupFacts facts, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var local = now.ToLocalTime().DateTime;

        if (IsDue(facts.LastDailyAt?.ToLocalTime().DateTime, local, facts.DailyTime, BackupMoment.WhileOpen))
        {
            return null;
        }

        var today = local.Date + facts.DailyTime.ToTimeSpan();
        return today > local ? today : today.AddDays(1);
    }

    public static BackupStatus Status(BackupFacts facts, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(facts);

        var setUp = IsSetUp(facts);
        var usbSince = facts.LastUsbAt ?? facts.FirstBackupAt;

        return new BackupStatus(
            setUp,
            facts.LastBackupAt,
            setUp && (facts.LastBackupAt is not { } last || now - last > OldAfter),
            setUp && now - usbSince > TimeSpan.FromDays(facts.UsbReminderDays),
            setUp && facts.LastAttemptFailed);
    }

    // A folder that is not a full path would put backups beside the app.
    private static bool IsSetUp(BackupFacts facts) => Path.IsPathFullyQualified(facts.Folder);
}
