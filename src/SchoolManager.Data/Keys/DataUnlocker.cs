using Dapper;
using Microsoft.Data.Sqlite;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Data.Connection;

namespace SchoolManager.Data.Keys;

/// <summary>The data side of the "Unlock this PC" box. It never changes <c>school.db</c> itself.</summary>
public sealed class DataUnlocker(string databasePath, KeyStore keys) : IUnlockSteps, IDisposable
{
    private DataKey? _key;

    public SecretCheck Try(string answer)
    {
        _key?.Dispose();
        _key = null;
        var readable = false;
        var unread = false;

        foreach (var open in new Func<string, DataKey>[] { keys.OpenWithPassword, keys.OpenWithRecoveryKey })
        {
            try
            {
                _key = open(answer);
                return SecretCheck.Right;
            }
            catch (KeyException error)
            {
                readable |= error.Problem is KeyProblem.WrongPassword or KeyProblem.WrongRecoveryKey;
                unread |= error.Problem is KeyProblem.CouldNotRead;
            }
        }

        // A copy that cannot be read just now may well accept this answer, so no restore is offered.
        return unread ? SecretCheck.CannotRead : readable ? SecretCheck.Wrong : SecretCheck.CannotCheck;
    }

    public (OpenCheck Result, string? Message) Open()
    {
        var key = _key ?? throw new InvalidOperationException("No answer has been accepted.");

        try
        {
            using var connection = new DbConnectionFactory(databasePath, key).Open();

            return connection.Query<string>("PRAGMA quick_check;").ToArray() is ["ok"]
                ? (OpenCheck.Opens, null)
                : (OpenCheck.Damaged, new DatabaseException(DatabaseProblem.Damaged).Message);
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

    public Result SaveForThisUser()
    {
        try
        {
            keys.SaveForWindowsUser(_key ?? throw new InvalidOperationException("No answer has been accepted."));
            return Result.Success();
        }
        catch (KeyException error)
        {
            return Result.Failure(new AppError(AppErrorKind.Outside, error.Message));
        }
    }

    public void Dispose() => _key?.Dispose();

    // With a right key, "could not be unlocked" can only mean that the data itself is damaged.
    private static (OpenCheck, string?) Failed(DatabaseException error) => error.Problem
        is DatabaseProblem.CouldNotUnlock or DatabaseProblem.Damaged or DatabaseProblem.NotADatabase
            ? (OpenCheck.Damaged, new DatabaseException(DatabaseProblem.Damaged).Message)
            : (OpenCheck.Problem, error.Message);
}
