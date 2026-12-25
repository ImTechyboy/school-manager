using Dapper;
using Microsoft.Data.Sqlite;
using SchoolManager.Application.Common;
using SchoolManager.Data.Connection;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>The messages of ARCHITECTURE.md section 6 (DEC-16, DEC-26).</summary>
public sealed class DataFileMessageTests : IDisposable
{
    private const string Damaged =
        "The data file looks damaged. Please restore a backup. The damaged file will be kept.";
    private const string NotOurs = "This file is not a School Manager database.";
    private const string CouldNotOpen =
        "The data file could not be opened. Close other programs that may be using it, then try again. "
        + "If this keeps happening, ask your computer person to check that you are allowed to open it.";
    private const string CouldNotReadOrSave =
        "The data could not be read or saved. Check that the disk is connected, then try again.";

    private readonly string _folder = Directory.CreateTempSubdirectory("messages-test-").FullName;
    private readonly DataKey _key = DataKey.Create();

    private string DatabasePath => Path.Combine(_folder, "school.db");

    private DbConnectionFactory Own => new(DatabasePath, _key);

    public void Dispose()
    {
        _key.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    // TEST-204
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(15)]
    public void A_file_of_1_to_15_bytes_gives_a_plain_message_and_is_not_changed(int length)
    {
        var bytes = Enumerable.Repeat((byte)'x', length).ToArray();
        File.WriteAllBytes(DatabasePath, bytes);
        var picked = new DbConnectionFactory(DatabasePath, _key, pickedByUser: true);

        foreach (var (factory, message) in new[] { (Own, Damaged), (picked, NotOurs) })
        {
            foreach (var open in new Func<SqliteConnection>[] { factory.Open, factory.OpenOrCreate })
            {
                var error = Assert.Throws<DatabaseException>(() => open());

                Assert.Equal(DatabaseProblem.NotADatabase, error.Problem);
                Assert.Equal(message, error.Message);
                Assert.Equal(bytes, File.ReadAllBytes(DatabasePath));
                Assert.Equal([DatabasePath], Directory.GetFiles(_folder));
            }
        }
    }

    [Theory]
    [InlineData(100)]
    [InlineData(5000)]
    public void A_school_file_of_an_impossible_size_is_damaged(int length)
    {
        File.WriteAllBytes(DatabasePath, Enumerable.Repeat((byte)'x', length).ToArray());

        Assert.Equal(Damaged, Assert.Throws<DatabaseException>(() => Own.Open()).Message);
        Assert.Equal(length, new FileInfo(DatabasePath).Length);
    }

    [Fact]
    public void An_empty_school_file_is_damaged()
    {
        File.WriteAllBytes(DatabasePath, []);

        Assert.Equal(Damaged, Assert.Throws<DatabaseException>(() => Own.Open()).Message);
    }

    // TEST-193
    [Fact]
    public void A_failed_first_creation_removes_only_what_it_made()
    {
        var dead = DataKey.Create();
        dead.Dispose();
        var factory = new DbConnectionFactory(DatabasePath, dead);

        Assert.Throws<ObjectDisposedException>(() => factory.OpenOrCreate());
        Assert.Empty(Directory.GetFiles(_folder));

        File.WriteAllBytes(DatabasePath, []);
        Assert.Throws<ObjectDisposedException>(() => factory.OpenOrCreate());
        Assert.Equal(0, new FileInfo(DatabasePath).Length);
    }

    [Fact]
    public void A_failed_first_creation_keeps_a_side_file_that_was_there()
    {
        File.WriteAllText(DatabasePath + "-wal", "older");
        var dead = DataKey.Create();
        dead.Dispose();

        Assert.Throws<ObjectDisposedException>(() => new DbConnectionFactory(DatabasePath, dead).OpenOrCreate());

        Assert.False(File.Exists(DatabasePath));
        Assert.True(File.Exists(DatabasePath + "-wal"));
    }

    // TEST-194: a folder where SQLite needs a file gives a real error 14.
    [Fact]
    public void Error_14_has_its_message()
    {
        Own.OpenOrCreate().Dispose();
        Directory.CreateDirectory(DatabasePath + "-wal");

        var error = Assert.Throws<DatabaseException>(() => Own.Open());

        Assert.Equal(
            (DatabaseProblem.CouldNotOpen, 14, CouldNotOpen),
            (error.Problem, error.SqliteErrorCode, error.Message));
        Assert.Null(error.InnerException);
    }

    // TEST-194: a real error 10. Windows and Linux need different ways to make the disk refuse a read.
    [Fact]
    public void Error_10_has_its_message()
    {
        FillWithNotes();

        var result = DatabaseGuard.Run(() =>
        {
            if (OperatingSystem.IsWindows())
            {
                // Another handle locks every page after the first, so reading them fails.
                using var connection = Own.Open();
                using var other = new FileStream(DatabasePath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
                other.Lock(4096, other.Length - 4096);
                return Result.Success(ReadNotes(connection));
            }

            // Elsewhere such a lock stops nothing. A folder where the journal would be does.
            Directory.CreateDirectory(DatabasePath + "-journal");
            using var blocked = Own.Open();
            return Result.Success(ReadNotes(blocked));
        });

        Assert.Equal(CouldNotReadOrSave, result.Error?.Message);
        Assert.Equal(10, result.Error?.Code);
    }

    // TEST-196
    [Theory]
    [InlineData("a damaged page")]
    [InlineData("cut at a page")]
    [InlineData("cut inside a page")]
    public void A_damaged_file_says_so_and_is_kept_as_it_is(string damage)
    {
        FillWithNotes();

        var bytes = File.ReadAllBytes(DatabasePath);

        if (damage == "a damaged page")
        {
            for (var i = bytes.Length - 2000; i < bytes.Length - 1900; i++)
            {
                bytes[i] ^= 0x55;
            }
        }
        else
        {
            bytes = bytes[..(damage == "cut at a page" ? bytes.Length / 8192 * 4096 : (bytes.Length / 2) + 77)];
        }

        File.WriteAllBytes(DatabasePath, bytes);

        var result = DatabaseGuard.Run(() =>
        {
            using var connection = Own.Open();
            return Result.Success(ReadNotes(connection));
        });

        Assert.Equal(Damaged, result.Error?.Message);
        Assert.Equal(bytes, File.ReadAllBytes(DatabasePath));
    }

    // About 30 pages, so that reading them all goes to the disk.
    private void FillWithNotes()
    {
        using var connection = Own.OpenOrCreate();
        connection.Execute(
            """
            CREATE TABLE note (content BLOB);
            WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 60)
            INSERT INTO note SELECT randomblob(2000) FROM n;
            """);
    }

    private static long ReadNotes(SqliteConnection connection) =>
        connection.ExecuteScalar<long>("SELECT sum(length(hex(content))) FROM note;");
}
