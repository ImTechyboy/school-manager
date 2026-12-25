using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Data.Connection;

namespace SchoolManager.Data.Backup;

/// <summary>Joins the writer and the reader to the actions.</summary>
public sealed class BackupStore(DbConnectionFactory database, BackupWriter writer, BackupReader reader) : IBackups
{
    public Result<BackupInfo> Make(BackupKind kind, string folder, CurrentUser user) => DatabaseGuard.Run(() =>
    {
        using var connection = database.Open();
        return writer.Write(connection, kind, folder, user);
    });

    public Result<IOpenedBackup> Open(string file, string secret, CurrentUser user)
    {
        var opened = reader.Open(file, secret, user);

        return opened.IsSuccess
            ? Result.Success<IOpenedBackup>(opened.Value)
            : Result.Failure<IOpenedBackup>(opened.Error!);
    }

    public Result Restore(IOpenedBackup backup, CurrentUser user) => reader.Restore((OpenedBackup)backup, user);
}
