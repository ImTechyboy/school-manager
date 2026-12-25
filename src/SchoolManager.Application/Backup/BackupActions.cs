using SchoolManager.Application.Common;
using SchoolManager.Application.Security;

namespace SchoolManager.Application.Backup;

/// <summary>"Back up now" (UI-41).</summary>
public sealed class MakeBackupAction(IBackups backups) : IAction
{
    public static Permission Permission => new(Area.Backup, Verb.Create);

    public async Task<Result<BackupInfo>> RunAsync(CurrentUser user, string folder)
    {
        var allowed = RolePermissions.Check<MakeBackupAction>(user);

        return allowed.IsSuccess
            ? await Task.Run(() => backups.Make(BackupKind.Manual, folder, user))
            : Result.Failure<BackupInfo>(allowed.Error!);
    }
}

/// <summary>"Copy to USB" (UI-41).</summary>
public sealed class CopyBackupToUsbAction(IBackups backups) : IAction
{
    public static Permission Permission => new(Area.Backup, Verb.Export);

    public async Task<Result<BackupInfo>> RunAsync(CurrentUser user, string folder)
    {
        var allowed = RolePermissions.Check<CopyBackupToUsbAction>(user);

        return allowed.IsSuccess
            ? await Task.Run(() => backups.Make(BackupKind.Usb, folder, user))
            : Result.Failure<BackupInfo>(allowed.Error!);
    }
}

/// <summary>Unlocks and checks a backup, so its school and date can be shown before restoring.</summary>
public sealed class OpenBackupAction(IBackups backups) : IAction
{
    public static Permission Permission => new(Area.RestoreAndRecoveryKey, Verb.Create);

    public async Task<Result<IOpenedBackup>> RunAsync(CurrentUser user, string file, string secret)
    {
        var allowed = RolePermissions.Check<OpenBackupAction>(user);

        return allowed.IsSuccess
            ? await Task.Run(() => backups.Open(file, secret, user))
            : Result.Failure<IOpenedBackup>(allowed.Error!);
    }
}

public sealed class RestoreBackupAction(IBackups backups) : IAction
{
    public static Permission Permission => new(Area.RestoreAndRecoveryKey, Verb.Create);

    public async Task<Result> RunAsync(CurrentUser user, IOpenedBackup backup)
    {
        var allowed = RolePermissions.Check<RestoreBackupAction>(user);

        return allowed.IsSuccess
            ? await Task.Run(() => backups.Restore(backup, user))
            : Result.Failure(allowed.Error!);
    }
}
