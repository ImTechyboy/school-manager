using System.Globalization;
using Microsoft.Data.Sqlite;

namespace SchoolManager.Data.Connection;

/// <summary>Why the database could not be used.</summary>
public enum DatabaseProblem
{
    FileMissing,
    FolderMissing,
    FolderReadOnly,
    NotADatabase,
    CouldNotUnlock,
    Busy,
}

/// <summary>
/// A database problem the user can be told about. It carries only the plain message, never the
/// library's own error or a command, so the key cannot travel with it.
/// </summary>
public sealed class DatabaseException(DatabaseProblem problem) : Exception(MessageFor(problem))
{
    public DatabaseProblem Problem { get; } = problem;

    private static string MessageFor(DatabaseProblem problem) => problem switch
    {
        DatabaseProblem.FileMissing => "The data file was not found.",
        DatabaseProblem.FolderMissing => "The data folder was not found.",
        DatabaseProblem.FolderReadOnly => "The data folder is read-only. Allow changes to it and try again.",
        DatabaseProblem.NotADatabase => "This file is not a School Manager database.",
        DatabaseProblem.CouldNotUnlock => "This data could not be unlocked.",
        DatabaseProblem.Busy => "The data is busy. Please try again.",
        _ => throw new ArgumentOutOfRangeException(nameof(problem)),
    };
}

/// <summary>
/// The only place that opens a database connection (SCHEMA.md section 3). The file uses the
/// SQLCipher 4 format. The caller owns the key and disposes of each connection.
/// </summary>
public sealed class DbConnectionFactory
{
    private const int BusyWaitSeconds = 5;
    private const int PageSize = 4096;

    private readonly string _path;
    private readonly DataKey _key;

    static DbConnectionFactory() => SQLitePCL.Batteries_V2.Init();

    public DbConnectionFactory(string databasePath, DataKey key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        ArgumentNullException.ThrowIfNull(key);

        _path = Path.GetFullPath(databasePath);
        _key = key;
    }

    /// <summary>Opens a database that already exists.</summary>
    public SqliteConnection Open() => Connect(mayCreate: false);

    /// <summary>Opens the database, making an empty locked one first if there is no file.</summary>
    public SqliteConnection OpenOrCreate() => Connect(mayCreate: true);

    /// <summary>
    /// Turns an error from a later command into a plain one, or returns null if it is not one
    /// the user can act on.
    /// </summary>
    public static DatabaseException? Describe(SqliteException error)
    {
        ArgumentNullException.ThrowIfNull(error);

        // SQLITE_BUSY, SQLITE_LOCKED, SQLITE_READONLY, SQLITE_CORRUPT.
        return error.SqliteErrorCode switch
        {
            5 or 6 => new DatabaseException(DatabaseProblem.Busy),
            8 => new DatabaseException(DatabaseProblem.FolderReadOnly),
            11 => new DatabaseException(DatabaseProblem.NotADatabase),
            _ => null,
        };
    }

    private SqliteConnection Connect(bool mayCreate)
    {
        CheckPlace(mayCreate);

        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = _path,
            Mode = mayCreate ? SqliteOpenMode.ReadWriteCreate : SqliteOpenMode.ReadWrite,
            Pooling = false,

            // Without this the library keeps retrying a busy database for 30 seconds.
            DefaultTimeout = BusyWaitSeconds,
        }.ToString());

        try
        {
            connection.Open();
            Unlock(connection);
            CheckSettings(connection);
            return connection;
        }
        catch (SqliteException error)
        {
            connection.Dispose();

            // SQLITE_NOTADB means a wrong key, or a file that is something else.
            if (error.SqliteErrorCode == 26)
            {
                throw new DatabaseException(WhyUnreadable());
            }

            if (Describe(error) is { } plain)
            {
                throw plain;
            }

            throw;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private void CheckPlace(bool mayCreate)
    {
        var folder = Path.GetDirectoryName(_path);

        if (!Directory.Exists(folder))
        {
            throw new DatabaseException(DatabaseProblem.FolderMissing);
        }

        var file = new FileInfo(_path);

        if (!file.Exists && !mayCreate)
        {
            throw new DatabaseException(DatabaseProblem.FileMissing);
        }

        // SQLite would treat an empty file as a new database.
        if (file is { Exists: true, Length: 0 } && !mayCreate)
        {
            throw new DatabaseException(DatabaseProblem.NotADatabase);
        }

        // Saving needs new files beside the database, so the folder must accept them.
        if ((file.Exists && file.IsReadOnly) || !CanWriteTo(folder))
        {
            throw new DatabaseException(DatabaseProblem.FolderReadOnly);
        }
    }

    private static bool CanWriteTo(string folder)
    {
        try
        {
            using var probe = new FileStream(
                Path.Combine(folder, $".write-check-{Guid.NewGuid():N}"),
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 1,
                FileOptions.DeleteOnClose);
            return true;
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    // The order matters: the format first, then the key, then everything else.
    private void Unlock(SqliteConnection connection)
    {
        Execute(connection, "PRAGMA cipher = 'sqlcipher';");
        Execute(connection, "PRAGMA legacy = 4;");

        // The only command built as text, because a PRAGMA takes no parameter. Never log it.
        SendKey(connection);

        Execute(connection, "PRAGMA foreign_keys = ON;");
        Execute(connection, "PRAGMA busy_timeout = 5000;");
        Execute(connection, "PRAGMA journal_mode = WAL;");
        Execute(connection, "PRAGMA synchronous = FULL;");

        // Reading once makes a wrong key fail now and not at the first real query.
        Read(connection, "SELECT count(*) FROM sqlite_master;");
    }

    private void SendKey(SqliteConnection connection)
    {
        var command = KeyCommand(Convert.ToHexString(_key.Bytes));

        try
        {
            Execute(connection, command);
        }
        catch (SqliteException)
        {
            // The library's error is dropped on purpose, in case it repeats the command.
            throw new InvalidOperationException("The database did not accept the key.");
        }
    }

    private static string KeyCommand(string hex) =>
        hex.Length == DataKey.Length * 2 && hex.All(char.IsAsciiHexDigit)
            ? $"PRAGMA key = \"x'{hex}'\";"
            : throw new InvalidOperationException("The data key is not 64 hex digits.");

    private static void CheckSettings(SqliteConnection connection)
    {
        if (Read(connection, "PRAGMA foreign_keys;") != "1"
            || !string.Equals(Read(connection, "PRAGMA journal_mode;"), "wal", StringComparison.OrdinalIgnoreCase)
            || Read(connection, "PRAGMA synchronous;") != "2")
        {
            throw new InvalidOperationException("The database did not accept its safety settings.");
        }
    }

    // A plain SQLite file is refused as "could not be unlocked" (TEST-005). Anything else whose
    // size is not a whole number of pages cannot be a locked database at all.
    private DatabaseProblem WhyUnreadable()
    {
        using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        Span<byte> start = stackalloc byte[16];
        var read = stream.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);

        if (start[..read].SequenceEqual("SQLite format 3\0"u8))
        {
            return DatabaseProblem.CouldNotUnlock;
        }

        return stream.Length == 0 || stream.Length % PageSize != 0
            ? DatabaseProblem.NotADatabase
            : DatabaseProblem.CouldNotUnlock;
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static string? Read(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }
}
