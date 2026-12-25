using SchoolManager.Application.Common;

namespace SchoolManager.Application.Backup;

/// <summary>Why a backup was made, as <c>backup_log</c> (TBL-09) names it.</summary>
public enum BackupKind
{
    Daily,
    Usb,
    Manual,
    PreUpdate,
    PreRestore,
}

/// <summary>A finished backup that was opened again and proved good.</summary>
/// <param name="Sha256">The fingerprint of the database inside it.</param>
public sealed record BackupInfo(string Path, long SizeBytes, string Sha256);

/// <summary>What a backup holds, to show before it is restored (UI-41).</summary>
/// <param name="SchoolName">Empty if the school had not been set up yet.</param>
/// <param name="FromAnotherSchool">True if the data on this PC has another school's name, so warn first.</param>
public sealed record BackupContents(string SchoolName, DateTimeOffset MadeAt, string AppVersion, bool FromAnotherSchool);

/// <summary>A backup that was unlocked and checked. Disposing of it removes the unlocked working copy.</summary>
public interface IOpenedBackup : IDisposable
{
    BackupContents Contents { get; }
}

/// <summary>Makes and restores backups (ARCHITECTURE.md section 6). The caller checks the permission.</summary>
public interface IBackups
{
    Result<BackupInfo> Make(BackupKind kind, string folder, CurrentUser user);

    /// <param name="secret">The backup password or the Recovery Key.</param>
    Result<IOpenedBackup> Open(string file, string secret, CurrentUser user);

    /// <summary>Saves the current data first. If any step fails, the current data stays in use.</summary>
    Result Restore(IOpenedBackup backup, CurrentUser user);
}

/// <summary>What the data says about its backups and its last saves. All times are UTC.</summary>
/// <param name="Folder">The backup folder on this PC. Empty until setup is finished (DEC-30).</param>
/// <param name="LastRecordAt">The newest record of any kind, to check the PC's clock. Those before a confirmed date do not count (DEC-39).</param>
/// <param name="LastBackupAt">The last backup that worked, of any kind.</param>
/// <param name="FirstBackupAt">The first backup that worked.</param>
/// <param name="LastUsbAt">The last copy to USB that worked.</param>
/// <param name="LastDailyAt">The last daily or "Back up now" backup that worked.</param>
/// <param name="LastAttemptAt">The last daily or "Back up now" try.</param>
public sealed record BackupFacts(
    string Folder,
    TimeOnly DailyTime,
    int KeepDaily,
    int KeepMonthly,
    int UsbReminderDays,
    DateTimeOffset? LastRecordAt,
    DateTimeOffset? LastBackupAt,
    DateTimeOffset? FirstBackupAt,
    DateTimeOffset? LastUsbAt,
    DateTimeOffset? LastDailyAt,
    DateTimeOffset? LastAttemptAt,
    bool LastAttemptFailed);

/// <summary>Why the data could not be checked. Only the first two may offer a restore before login.</summary>
public enum DataFault
{
    Other,
    Missing,
    Damaged,

    /// <summary>A wrong key and a damaged first page look the same (DEC-41).</summary>
    NotUnlocked,
}

/// <summary>A failed quick check, saying what kind of problem it was (DEC-40).</summary>
public sealed class QuickCheckFailure(AppError error, DataFault fault) : Result(error)
{
    public DataFault Fault { get; } = fault;
}

/// <summary>What the start-up checks and the backup timing need from the data.</summary>
public interface IDailyData
{
    /// <summary>
    /// Puts the old files back if a restore was cut off. True if it did. A failure means the data
    /// must not be opened.
    /// </summary>
    Result<bool> UndoUnfinishedRestore();

    /// <summary>True on a PC where setup has not made any data yet, so there is nothing to check.</summary>
    bool IsNewPc() => false;

    /// <summary>Opens the data and runs the quick check.</summary>
    Result QuickCheck();

    /// <summary>
    /// Brings data of an older version up to date, after a backup of it (SCHEMA.md section 12). A failure
    /// means that the data is as it was, and this version must not use it.
    /// </summary>
    Result Upgrade() => Result.Success();

    Result<BackupFacts> Read();

    /// <summary>Runs the full check if the last one is a week old. True if it ran.</summary>
    Result<bool> FullCheckIfDue(DateTimeOffset now);
}
