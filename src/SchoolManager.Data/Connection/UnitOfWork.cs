using Microsoft.Data.Sqlite;
using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using SchoolManager.Data.Repositories;

namespace SchoolManager.Data.Connection;

/// <summary>One transaction on its own connection. Repositories use its connection and transaction.</summary>
public sealed class UnitOfWork : IUnitOfWork
{
    private bool _committed;

    /// <param name="reading">
    /// For a long read that saves nothing. It sees the data of one moment, and others can save while it goes on (DEC-34).
    /// </param>
    public UnitOfWork(DbConnectionFactory connections, IClock clock, bool reading = false)
    {
        ArgumentNullException.ThrowIfNull(connections);
        ArgumentNullException.ThrowIfNull(clock);

        Connection = connections.Open();

        try
        {
            // BEGIN IMMEDIATE, so that nobody else can save at the same moment.
            Transaction = Connection.BeginTransaction(deferred: reading);
        }
        catch
        {
            Connection.Dispose();
            throw;
        }

        History = new AuditRepository(this, clock);
        Numbers = new NumberSeries(this);
        Settings = new SettingsRepository(this, clock);
        Users = new UserRepository(this, clock);
        Staff = new StaffRepository(this);
        Salaries = new SalaryRepository(this);
        Attendance = new AttendanceSetupRepository(this);
    }

    public SqliteConnection Connection { get; }

    public SqliteTransaction Transaction { get; }

    public IHistory History { get; }

    public INumberSeries Numbers { get; }

    public ISettings Settings { get; }

    public IUsers Users { get; }

    public IStaff Staff { get; }

    public ISalaries Salaries { get; }

    public IAttendanceSetup Attendance { get; }

    public void Commit()
    {
        EnsureOpen();
        Transaction.Commit();
        _committed = true;
    }

    public void Dispose()
    {
        // Disposing an unfinished transaction undoes it.
        Transaction.Dispose();
        Connection.Dispose();
    }

    // After some errors, such as a full disk, SQLite ends the transaction by itself. Anything written
    // after that would be saved on its own, so nothing more is allowed.
    internal void EnsureOpen()
    {
        if (_committed || SQLitePCL.raw.sqlite3_get_autocommit(Connection.Handle) != 0)
        {
            throw new InvalidOperationException("This transaction has ended.");
        }
    }
}

/// <summary>The one place where a data file problem becomes a failed result with its plain message.</summary>
public static class DatabaseGuard
{
    public static Result<T> Run<T>(Func<Result<T>> work)
    {
        ArgumentNullException.ThrowIfNull(work);

        try
        {
            return work();
        }
        catch (DatabaseException error)
        {
            return Failed<T>(error.Message, error.SqliteErrorCode);
        }
        catch (NewerDatabaseException error)
        {
            return Failed<T>(error.Message, code: null);
        }
        catch (SqliteException error) when (DbConnectionFactory.Describe(error) is { } plain)
        {
            return Failed<T>(plain.Message, plain.SqliteErrorCode);
        }
    }

    private static Result<T> Failed<T>(string message, int? code) =>
        Result.Failure<T>(new AppError(AppErrorKind.Outside, message, code));
}

public sealed class UnitOfWorkFactory(DbConnectionFactory connections, IClock clock) : IUnitOfWorkFactory
{
    public Result<T> Run<T>(Func<IUnitOfWork, Result<T>> work)
    {
        ArgumentNullException.ThrowIfNull(work);

        return DatabaseGuard.Run(() =>
        {
            using var unit = new UnitOfWork(connections, clock);
            return work(unit);
        });
    }
}
