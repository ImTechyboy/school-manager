using Microsoft.Data.Sqlite;
using SchoolManager.Data.Connection;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>QA regression tests for TASK-002 (BUG-011 to BUG-013).</summary>
public sealed class DbConnectionQaTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("db-qa-").FullName;
    private readonly DataKey _key = DataKey.Create();

    private string DatabasePath => Path.Combine(_folder, "school.db");

    public void Dispose()
    {
        _key.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    // BUG-011
    [Fact]
    public void A_failed_first_creation_leaves_no_file_behind()
    {
        var dead = DataKey.Create();
        dead.Dispose();

        Assert.ThrowsAny<Exception>(() => new DbConnectionFactory(DatabasePath, dead).OpenOrCreate());

        Assert.False(File.Exists(DatabasePath));
    }

    // BUG-012
    [Fact]
    public void A_file_that_cannot_be_opened_gives_a_plain_message()
    {
        Directory.CreateDirectory(DatabasePath); // A folder where the file should be.

        Assert.Throws<DatabaseException>(() => new DbConnectionFactory(DatabasePath, _key).OpenOrCreate());
    }

    // BUG-013
    [Fact]
    public void A_full_disk_gives_a_plain_message()
    {
        using var connection = new DbConnectionFactory(DatabasePath, _key).OpenOrCreate();
        Run(connection, "CREATE TABLE t (x BLOB);");
        Run(connection, "PRAGMA max_page_count = 2;"); // Makes SQLite report "full".

        var error = Assert.Throws<SqliteException>(() => Run(connection, "INSERT INTO t VALUES (randomblob(100000));"));

        Assert.NotNull(DbConnectionFactory.Describe(error));
    }

    private static void Run(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
