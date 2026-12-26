using System.Globalization;
using Dapper;
using Microsoft.Data.Sqlite;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Data.Connection;

namespace SchoolManager.Data.Backup;

/// <summary>What the start-up checks and the backup timing need from the school's data.</summary>
public sealed class DailyData(DbConnectionFactory database, BackupReader reader, IClock clock) : IDailyData, IClockStore
{
    private const string FullCheck = "FULL_CHECK";

    private static readonly TimeSpan Week = TimeSpan.FromDays(7);

    public Result<bool> UndoUnfinishedRestore() => Undo(reader);

    internal static Result<bool> Undo(BackupReader reader)
    {
        try
        {
            return Result.Success(reader.UndoUnfinishedRestore());
        }
        catch (Exception error) when (BackupWriter.Explain(error) is { } plain)
        {
            return Result.Failure<bool>(plain with
            {
                Message = new BackupException(BackupProblem.NotPutBack).Message,
                MustClose = true,
            });
        }
    }

    public Result QuickCheck()
    {
        try
        {
            using var connection = database.Open();

            return connection.Query<string>("PRAGMA quick_check;").ToArray() is ["ok"]
                ? Result.Success()
                : throw new DatabaseException(DatabaseProblem.Damaged);
        }
        catch (DatabaseException error)
        {
            return Failed(error);
        }
        catch (SqliteException error) when (DbConnectionFactory.Describe(error) is { } plain)
        {
            return Failed(plain);
        }
    }

    public Result<BackupFacts> Read() => DatabaseGuard.Run(() =>
    {
        using var unit = new UnitOfWork(database, clock);

        DateTimeOffset? Time(string sql) =>
            Parse(unit.Connection.ExecuteScalar<string?>(sql, transaction: unit.Transaction));

        const string Worked = "SELECT at FROM backup_log WHERE succeeded = 1 AND kind";
        const string Daily = "kind IN ('DAILY', 'MANUAL')";
        var attempt = unit.Connection.QuerySingleOrDefault<(string? At, long Succeeded)>(
            $"SELECT at, succeeded FROM backup_log WHERE {Daily} ORDER BY id DESC LIMIT 1;",
            transaction: unit.Transaction);

        return Result.Success(new BackupFacts(
            unit.Settings.Get(Settings.BackupFolder),
            unit.Settings.Get(Settings.BackupDailyTime),
            unit.Settings.Get(Settings.BackupKeepDaily),
            unit.Settings.Get(Settings.BackupKeepMonthly),
            unit.Settings.Get(Settings.UsbReminderDays),
            LastRecordAt(unit, everyReceipt: true),
            Time($"{Worked} <> 'RESTORE' ORDER BY id DESC LIMIT 1;"),
            Time($"{Worked} <> 'RESTORE' ORDER BY id LIMIT 1;"),
            Time($"{Worked} = 'USB' ORDER BY id DESC LIMIT 1;"),
            Time($"SELECT at FROM backup_log WHERE succeeded = 1 AND {Daily} ORDER BY id DESC LIMIT 1;"),
            Parse(attempt.At),
            attempt.At is not null && attempt.Succeeded == 0));
    });

    /// <summary>
    /// When the newest history row, receipt or backup was saved (RULE-23). After the principal confirmed the
    /// date, records saved before that do not count. The row of the confirmation itself does.
    /// </summary>
    /// <param name="everyReceipt">
    /// False looks only at the last receipt. Receipts have no index by time, so reading them all takes seconds in
    /// an old school, and every payment asks this. Each receipt has a history row of the same time, so the answer
    /// is the same.
    /// </param>
    internal static DateTimeOffset? LastRecordAt(UnitOfWork unit, bool everyReceipt = false) => Parse(unit.Connection.ExecuteScalar<string?>(
        $"""
        WITH confirmed AS (
            SELECT id, json_extract(new_json, '$.lastReceiptId') AS receipt, json_extract(new_json, '$.lastBackupId') AS backup
            FROM audit_log WHERE entity = 'clock' ORDER BY id DESC LIMIT 1)
        SELECT max(at) FROM (
            SELECT (SELECT at FROM audit_log WHERE user_id = u.id AND id >= ifnull((SELECT id FROM confirmed), 0)
                ORDER BY at DESC LIMIT 1) AS at FROM app_user u
            UNION ALL SELECT max(created_at) FROM receipt WHERE id > ifnull((SELECT receipt FROM confirmed), 0)
                {(everyReceipt ? "" : "AND id = (SELECT max(id) FROM receipt)")}
            UNION ALL SELECT max(at) FROM backup_log WHERE id > ifnull((SELECT backup FROM confirmed), 0));
        """,
        transaction: unit.Transaction));

    public Result<bool> ConfirmClock(CurrentUser user) => ConfirmClock(database, clock, user);

    // Also for the practice school, which has no backups and so no DailyData.
    internal static Result<bool> ConfirmClock(DbConnectionFactory database, IClock clock, CurrentUser user) => DatabaseGuard.Run(() =>
    {
        ArgumentNullException.ThrowIfNull(user);
        using var unit = new UnitOfWork(database, clock);
        var last = LastRecordAt(unit, everyReceipt: true);

        if (!StartupCheck.IsClockWrong(last, clock.UtcNow))
        {
            return Result.Success(false);
        }

        long Newest(string table) => unit.Connection.ExecuteScalar<long>(
            $"SELECT ifnull(max(id), 0) FROM {table};", transaction: unit.Transaction);

        // Times cannot tell which records came before the confirmation, so their numbers do.
        unit.History.Add(user, new HistoryEntry("CONFIRM", "clock", NewValues: new
        {
            lastRecordAt = last,
            lastReceiptId = Newest("receipt"),
            lastBackupId = Newest("backup_log"),
        }));
        unit.Commit();
        return Result.Success(true);
    });

    // The history keeps when the last full check passed. It only reads the data, so nobody waits.
    public Result<bool> FullCheckIfDue(DateTimeOffset now) => DatabaseGuard.Run(() =>
    {
        using (var connection = database.Open())
        {
            var last = Parse(connection.ExecuteScalar<string?>(
                "SELECT at FROM audit_log WHERE action = @FullCheck ORDER BY id DESC LIMIT 1;", new { FullCheck }));

            if (last <= now && now - last < Week)
            {
                return Result.Success(false);
            }

            BackupWriter.CheckWhole(connection);
        }

        using var unit = new UnitOfWork(database, clock);
        unit.History.Add(CurrentUser.System, new HistoryEntry(FullCheck, "database"));
        unit.Commit();
        return Result.Success(true);
    });

    // "Not a database" here is the school's own file, so it is damaged (DEC-16).
    private static QuickCheckFailure Failed(DatabaseException error) => new(
        new AppError(AppErrorKind.Outside, error.Message, error.SqliteErrorCode),
        error.Problem switch
        {
            DatabaseProblem.FileMissing or DatabaseProblem.FolderMissing => DataFault.Missing,
            DatabaseProblem.Damaged or DatabaseProblem.NotADatabase => DataFault.Damaged,
            DatabaseProblem.CouldNotUnlock => DataFault.NotUnlocked,
            _ => DataFault.Other,
        });

    private static DateTimeOffset? Parse(string? at) =>
        at is null ? null : DateTimeOffset.Parse(at, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
}
