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

/// <summary>What UI-41 shows.</summary>
/// <param name="NextAt">Local time. Null if a backup is due now.</param>
/// <param name="Files">Those that could be read.</param>
/// <param name="FolderRead">False if backups may be missing from the list, as when the backup disk is unplugged.</param>
/// <param name="DatabaseBytes">The size of the data. A backup needs twice this much free space.</param>
public sealed record BackupOverview(
    BackupFacts Facts, BackupStatus Status, DateTime? NextAt, IReadOnlyList<BackupOnPc> Files, bool FolderRead,
    long DatabaseBytes)
{
    public long SpaceNeeded => DatabaseBytes * 2;
}

/// <summary>Where this PC keeps its data and the backups made before a restore or an update.</summary>
public interface IBackupPlace
{
    string OwnBackupFolder { get; }

    long DatabaseBytes { get; }
}

public sealed class ShowBackupsAction(IDailyData data, IBackupPlace place, IClock clock) : IAction
{
    public static Permission Permission => new(Area.Backup, Verb.Create);

    public async Task<Result<BackupOverview>> RunAsync(CurrentUser user)
    {
        var allowed = RolePermissions.Check<ShowBackupsAction>(user);

        return allowed.IsSuccess ? await Task.Run(Read) : Result.Failure<BackupOverview>(allowed.Error!);
    }

    private Result<BackupOverview> Read()
    {
        var read = data.Read();

        if (!read.IsSuccess)
        {
            return Result.Failure<BackupOverview>(read.Error!);
        }

        var facts = read.Value;
        var now = clock.UtcNow;

        // The copy made before a restore is always in this PC's own folder, so both are listed.
        var list = BackupFiles.List([facts.Folder, place.OwnBackupFolder]);

        // Before the first backup the folder may not be there yet. After it, its disk is away (BUG-131).
        var gone = facts.LastBackupAt is not null && Path.IsPathFullyQualified(facts.Folder) && !Directory.Exists(facts.Folder);
        return Result.Success(new BackupOverview(
            facts, BackupSchedule.Status(facts, now), BackupSchedule.NextAt(facts, now),
            list.Files, list.AllRead && !gone, place.DatabaseBytes));
    }
}

/// <summary>Saves the backup folder, for "Back up now" when none is set (DEC-37).</summary>
public sealed class ChooseBackupFolderAction(IUnitOfWorkFactory work) : IAction
{
    public static Permission Permission => new(Area.Settings, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, string folder)
    {
        // Marked A in BUSINESS_RULES.md section 12, so an admin may change it too.
        var allowed = RolePermissions.Check<ChooseBackupFolderAction>(user);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        if (!Path.IsPathFullyQualified(folder))
        {
            return Result.Failure(new AppError(AppErrorKind.Input, "Choose a folder for the backups."));
        }

        return await Task.Run(() => work.Run(unit =>
        {
            var before = unit.Settings.Get(Settings.BackupFolder);
            var saved = unit.Settings.Set(Settings.BackupFolder, folder, user);

            if (!saved.IsSuccess)
            {
                return Result.Failure<bool>(saved.Error!);
            }

            unit.History.Add(user, new HistoryEntry(
                "EDIT", "app_setting",
                OldValues: new { setting = Settings.BackupFolder.Key, value = before },
                NewValues: new { setting = Settings.BackupFolder.Key, value = folder }));
            unit.Commit();
            return Result.Success(true);
        }));
    }
}

/// <summary>"Check history" (RULE-42). The value is the first bad row, or null if all are good.</summary>
public sealed class CheckHistoryAction(IUnitOfWorkFactory work) : IAction
{
    public static Permission Permission => new(Area.History, Verb.View);

    public async Task<Result<long?>> RunAsync(CurrentUser user)
    {
        var allowed = RolePermissions.Check<CheckHistoryAction>(user);

        return allowed.IsSuccess
            ? await Task.Run(() => work.Run(unit => Result.Success(unit.History.FirstBadRow())))
            : Result.Failure<long?>(allowed.Error!);
    }
}

/// <summary>Makes and saves the Recovery Key. Neither step ever logs it.</summary>
public interface IRecoveryKeys
{
    /// <summary>A new key in its printed form. Nothing is saved.</summary>
    string NewKey();

    /// <summary>Puts it in place of the old one on this PC, with a history row.</summary>
    Result Save(string printedKey, CurrentUser user);
}

/// <summary>
/// "New Recovery Key" (RULE-41). The old one stays until the principal has typed back part of the
/// new one, which proves that it is on paper.
/// </summary>
public sealed class NewRecoveryKeyAction(IRecoveryKeys keys) : IAction
{
    public const int TypedBack = 6;
    public const string NotTheSame = "Those characters are not the same as on the paper. Check them and try again.";

    public static Permission Permission => new(Area.RestoreAndRecoveryKey, Verb.Create);

    public Result<string> Make(CurrentUser user)
    {
        var allowed = RolePermissions.Check<NewRecoveryKeyAction>(user);

        return allowed.IsSuccess ? Result.Success(keys.NewKey()) : Result.Failure<string>(allowed.Error!);
    }

    /// <param name="typed">The last 6 characters, as read from the paper.</param>
    public async Task<Result> SaveAsync(CurrentUser user, string printedKey, string typed)
    {
        ArgumentNullException.ThrowIfNull(printedKey);
        var allowed = RolePermissions.Check<NewRecoveryKeyAction>(user);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        return IsTypedBack(typed, printedKey)
            ? await Task.Run(() => keys.Save(printedKey, user))
            : Result.Failure(new AppError(AppErrorKind.Input, NotTheSame));
    }

    internal static bool IsTypedBack(string? typed, string printedKey) => Plain(typed) == Plain(printedKey)[^TypedBack..];

    // Read as a Recovery Key is: capitals or not, no dashes or spaces, and O, I and L as 0 and 1.
    private static string Plain(string? text) => string.Concat((text ?? string.Empty)
        .Where(char.IsLetterOrDigit)
        .Select(char.ToUpperInvariant)
        .Select(letter => letter switch
        {
            'O' => '0',
            'I' or 'L' => '1',
            _ => letter,
        }));
}

/// <summary>The steps of a restore, for the one window that shows them after and before login.</summary>
public interface IRestoreSteps
{
    Task<Result<IOpenedBackup>> OpenAsync(string file, string secret);

    Task<Result> RestoreAsync(IOpenedBackup backup);
}

/// <summary>
/// A restore by the logged-in principal. While the data is replaced no backup runs, and once it has
/// been replaced, or is stuck halfway, none is made any more (DEC-37).
/// </summary>
public sealed class RestoreAsUser(IBackups backups, BackupRunner runner, CurrentUser user) : IRestoreSteps
{
    public Task<Result<IOpenedBackup>> OpenAsync(string file, string secret) =>
        new OpenBackupAction(backups).RunAsync(user, file, secret);

    public Task<Result> RestoreAsync(IOpenedBackup backup) => runner.AloneAsync(async () =>
    {
        var restored = await new RestoreBackupAction(backups).RunAsync(user, backup);

        if (restored.IsSuccess || restored.Error!.MustClose)
        {
            runner.Stop();
        }

        return restored;
    });
}

/// <summary>
/// A restore while nobody can log in (DEC-36). The backup's own password or Recovery Key is the
/// permission. It is refused if the data on this PC turns out to be healthy.
/// </summary>
/// <param name="allowed">Looks at the data again. Asked before each step.</param>
public sealed class RestoreBeforeLogin(IBackups backups, Func<bool> allowed) : IRestoreSteps
{
    public const string NotNeeded =
        "The data on this PC is not damaged, so it was not replaced. Close School Manager and open it again.";

    public Task<Result<IOpenedBackup>> OpenAsync(string file, string secret) => Task.Run(() =>
        allowed() ? backups.Open(file, secret, CurrentUser.System) : Result.Failure<IOpenedBackup>(Refused));

    public Task<Result> RestoreAsync(IOpenedBackup backup) => Task.Run(() =>
        allowed() ? backups.Restore(backup, CurrentUser.System) : Result.Failure(Refused));

    private static AppError Refused => new(AppErrorKind.Rule, NotNeeded);
}
