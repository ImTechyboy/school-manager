using Dapper;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.Reports;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Keys;
using SchoolManager.Data.Reports;

namespace SchoolManager.Data.Backup;

/// <summary>
/// This PC's data as the app meets it at a start. The key is read only after an unfinished restore
/// has been undone, because a cut-off restore may have changed the key files (DEC-36).
/// </summary>
public sealed class PcData(SchoolFiles files, IKeyProtector protector, string appVersion, IClock clock)
    : IDailyData, IBackups, IBackupPlace, IRecoveryKeys, IUserChoices, IReportData, IDisposable
{
    private DataKey? _key;
    private DbConnectionFactory? _database;
    private DailyData? _daily;
    private BackupStore? _store;

    // New only if the folders can be read and hold neither the data nor any saved key: a PC with a
    // key but no data has lost its data (DEC-33, BUG-079).
    public bool IsNewPc() =>
        HoldsNone(DataFolder, Path.GetFileName(files.DatabasePath)) && HoldsNone(files.KeysFolder, "*.json");

    private string DataFolder => Path.GetDirectoryName(files.DatabasePath)!;

    // A folder that is not there holds nothing. One that may not be read is not known to be empty.
    private static bool HoldsNone(string folder, string pattern)
    {
        try
        {
            return !Directory.EnumerateFiles(folder, pattern).Any();
        }
        catch (DirectoryNotFoundException)
        {
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private bool DataFolderCanBeRead()
    {
        try
        {
            _ = Directory.EnumerateFiles(DataFolder).Any();
            return true;
        }
        catch (DirectoryNotFoundException)
        {
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // A folder that may not be read is said to be just that. It is not known to hold a restore, and one
    // that does is undone at the next start that can read it (BUG-091).
    public Result<bool> UndoUnfinishedRestore() => DataFolderCanBeRead()
        ? DailyData.Undo(Reader(currentKey: null))
        : Result.Failure<bool>(new AppError(
            AppErrorKind.Outside, new DatabaseException(DatabaseProblem.CouldNotOpen).Message));

    public Result QuickCheck()
    {
        if (!File.Exists(files.DatabasePath))
        {
            // Data that may not be read only looks missing, so no restore is offered for it.
            if (!DataFolderCanBeRead())
            {
                return Failed(new DatabaseException(DatabaseProblem.CouldNotOpen).Message, DataFault.Other);
            }

            var missing = Directory.Exists(Path.GetDirectoryName(files.DatabasePath))
                ? DatabaseProblem.FileMissing
                : DatabaseProblem.FolderMissing;

            return Failed(new DatabaseException(missing).Message, DataFault.Missing);
        }

        if (_daily is null)
        {
            var keys = new KeyStore(files.KeysFolder, protector);

            try
            {
                _key = keys.OpenForWindowsUser();
            }
            catch (KeyException error)
            {
                // A key file that is only busy is not a reason to ask for the backup password.
                var fault = error.Problem == KeyProblem.CouldNotRead ? DataFault.Other : DataFault.NotUnlocked;
                return Failed(error.Message, fault);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return Failed(new DatabaseException(DatabaseProblem.CouldNotOpen).Message, DataFault.Other);
            }

            _database = new DbConnectionFactory(files.DatabasePath, _key);
            var reader = Reader(_key);
            _daily = new DailyData(_database, reader, clock);
            _store = new BackupStore(_database, new BackupWriter(keys, _key, appVersion, clock), reader);
        }

        return _daily.QuickCheck();
    }

    /// <summary>The open data, for the screens. Null until the quick check has read the key.</summary>
    public DbConnectionFactory? Database => _database;

    public Result<BackupFacts> Read() => Opened(_daily).Read();

    public Result<bool> FullCheckIfDue(DateTimeOffset now) => Opened(_daily).FullCheckIfDue(now);

    public Result<BackupInfo> Make(BackupKind kind, string folder, CurrentUser user) =>
        Opened(_store).Make(kind, folder, user);

    public Result<IOpenedBackup> Open(string file, string secret, CurrentUser user)
    {
        var opened = Restorer().Open(file, secret, user);

        return opened.IsSuccess
            ? Result.Success<IOpenedBackup>(opened.Value)
            : Result.Failure<IOpenedBackup>(opened.Error!);
    }

    public Result Restore(IOpenedBackup backup, CurrentUser user) => Restorer().Restore((OpenedBackup)backup, user);

    // Before login the key may be missing, or the data itself (DEC-36). A restore works without them.
    private BackupReader Restorer() => Reader(_key);

    public string OwnBackupFolder => files.BackupFolder;

    public long DatabaseBytes => new FileInfo(files.DatabasePath) is { Exists: true } file ? file.Length : 0;

    public string NewKey() => RecoveryKey.Create().PrintedForm;

    public Result Save(string printedKey, CurrentUser user)
    {
        var recoveryKey = RecoveryKey.Parse(printedKey)
            ?? throw new ArgumentException("This is not a Recovery Key.", nameof(printedKey));
        var keys = new KeyStore(files.KeysFolder, protector);

        return DatabaseGuard.Run(() =>
        {
            using var unit = new UnitOfWork(Opened(_database), clock);
            unit.History.Add(user, new HistoryEntry("NEW_RECOVERY_KEY", "recovery_copy"));

            try
            {
                // The history row and the key are kept together, or neither is.
                keys.ReplaceRecoveryKey(Opened(_key), recoveryKey, unit.Commit);
                return Result.Success(true);
            }
            catch (KeyException error)
            {
                return Result.Failure<bool>(new AppError(AppErrorKind.Outside, error.Message));
            }
        });
    }

    public UserChoices Read(long userId)
    {
        var plain = new UserChoices(Dark: false, SidebarFolded: false);

        if (_database is null)
        {
            return plain;
        }

        var read = DatabaseGuard.Run(() =>
        {
            using var connection = _database.Open();
            var row = connection.QuerySingleOrDefault<(string? Theme, long Folded)>(
                "SELECT theme, sidebar_folded FROM app_user WHERE id = @userId;", new { userId });

            return Result.Success(new UserChoices(row.Theme == "DARK", row.Folded == 1));
        });

        return read.IsSuccess ? read.Value : plain;
    }

    public Result Save(long userId, UserChoices choices)
    {
        ArgumentNullException.ThrowIfNull(choices);

        if (_database is null)
        {
            return Result.Success();
        }

        return DatabaseGuard.Run(() =>
        {
            using var connection = _database.Open();
            connection.Execute(
                "UPDATE app_user SET theme = @theme, sidebar_folded = @folded WHERE id = @userId;",
                new { theme = choices.Dark ? "DARK" : "LIGHT", folded = choices.SidebarFolded ? 1 : 0, userId });

            return Result.Success(true);
        });
    }

    // Named in full, because IDailyData has a Read of its own.
    Result<ReportData> IReportData.Read() => new ReportDataReader(Opened(_database)).Read();

    public void Dispose() => _key?.Dispose();

    private BackupReader Reader(DataKey? currentKey) => new(files, protector, currentKey, appVersion, clock);

    private static QuickCheckFailure Failed(string message, DataFault fault) =>
        new(new AppError(AppErrorKind.Outside, message), fault);

    private static T Opened<T>(T? part)
        where T : class => part ?? throw new InvalidOperationException("The data has not been opened.");
}
