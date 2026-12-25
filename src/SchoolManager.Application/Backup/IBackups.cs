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
