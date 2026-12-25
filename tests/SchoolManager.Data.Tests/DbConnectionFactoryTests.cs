using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Data.Sqlite;
using SchoolManager.Data.Connection;
using Xunit;

namespace SchoolManager.Data.Tests;

public sealed class DbConnectionFactoryTests : IDisposable
{
    private const string Hindi = "विद्यालय शुल्क रसीद";

    private readonly string _folder = Directory.CreateTempSubdirectory("db-test-").FullName;
    private readonly byte[] _keyBytes = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
    private readonly DataKey _key;

    public DbConnectionFactoryTests() => _key = DataKey.FromBytes(_keyBytes);

    private string DatabasePath => Path.Combine(_folder, "school.db");

    private DbConnectionFactory Factory => new(DatabasePath, _key);

    public void Dispose()
    {
        _key.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    // TEST-004
    [Fact]
    public void A_locked_file_is_read_back_after_closing_including_Hindi()
    {
        CreateWithOneRow();

        using var connection = Factory.Open();

        Assert.Equal(Hindi, Scalar(connection, "SELECT name FROM note;"));
    }

    [Fact]
    public void A_new_file_is_not_a_plain_SQLite_file()
    {
        CreateWithOneRow();

        var bytes = File.ReadAllBytes(DatabasePath);

        Assert.False(bytes.AsSpan().StartsWith("SQLite format 3"u8));
        Assert.True(bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(Hindi)) < 0, "The text is readable in the file.");
    }

    // TEST-005
    [Fact]
    public void A_wrong_key_is_refused_and_the_file_is_not_changed()
    {
        CreateWithOneRow();
        var before = File.ReadAllBytes(DatabasePath);
        using var otherKey = DataKey.Create();

        var error = Assert.Throws<DatabaseException>(() => new DbConnectionFactory(DatabasePath, otherKey).Open());

        Assert.Equal("This data could not be unlocked.", error.Message);
        Assert.Equal(before, File.ReadAllBytes(DatabasePath));

        // Only the plain message travels: no library error, no command and no key.
        Assert.Null(error.InnerException);
        Assert.DoesNotContain("PRAGMA", error.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Convert.ToHexString(_keyBytes), error.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    // TEST-005
    [Fact]
    public void A_plain_SQLite_file_is_refused_and_not_changed()
    {
        using (var plain = new SqliteConnection($"Data Source={DatabasePath};Pooling=False"))
        {
            _ = Factory; // Starts the SQLite library.
            plain.Open();
            Run(plain, "CREATE TABLE note (name TEXT);");
        }

        var before = File.ReadAllBytes(DatabasePath);

        var error = Assert.Throws<DatabaseException>(() => Factory.Open());

        Assert.Equal("This data could not be unlocked.", error.Message);
        Assert.Equal(before, File.ReadAllBytes(DatabasePath));
    }

    // TEST-006
    [Fact]
    public void The_SQLCipher_4_program_opens_the_file()
    {
        var program = FindSqlCipher();
        // Only Windows may skip (TEST_PLAN.md). On Linux a missing program is a failure.
        Assert.SkipWhen(
            program is null && OperatingSystem.IsWindows(),
            "The sqlcipher program is not installed. Set SQLCIPHER_PATH to run TEST-006.");
        Assert.True(program is not null, "Install the sqlcipher program to run TEST-006.");
        CreateWithOneRow();

        var output = RunSqlCipher(
            program!,
            $"PRAGMA key = \"x'{Convert.ToHexString(_keyBytes)}'\";\nPRAGMA cipher_version;\nSELECT name FROM note;\n");

        Assert.Contains("4.", output, StringComparison.Ordinal);
        Assert.Contains(Hindi, output, StringComparison.Ordinal);
    }

    // TEST-007
    [Fact]
    public void Every_new_connection_has_the_approved_settings()
    {
        using var first = Factory.OpenOrCreate();
        using var second = Factory.Open();

        foreach (var connection in new[] { first, second })
        {
            Assert.Equal("sqlcipher", Scalar(connection, "PRAGMA cipher;"));
            Assert.Equal("4", Scalar(connection, "PRAGMA legacy;"));
            Assert.Equal("1", Scalar(connection, "PRAGMA foreign_keys;"));
            Assert.Equal("wal", Scalar(connection, "PRAGMA journal_mode;"));
            Assert.Equal("2", Scalar(connection, "PRAGMA synchronous;"));
            Assert.Equal("5000", Scalar(connection, "PRAGMA busy_timeout;"));
        }
    }

    [Fact]
    public void A_closed_connection_frees_the_file_at_once()
    {
        CreateWithOneRow();

        File.Move(DatabasePath, DatabasePath + ".moved");

        Assert.False(File.Exists(DatabasePath));
    }

    [Fact]
    public void A_missing_file_has_its_own_message_and_is_not_created()
    {
        var error = Assert.Throws<DatabaseException>(() => Factory.Open());

        Assert.Equal("The data file was not found.", error.Message);
        Assert.False(File.Exists(DatabasePath));
    }

    [Fact]
    public void A_missing_folder_has_its_own_message()
    {
        var factory = new DbConnectionFactory(Path.Combine(_folder, "nowhere", "school.db"), _key);

        var error = Assert.Throws<DatabaseException>(() => factory.OpenOrCreate());

        Assert.Equal("The data folder was not found.", error.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    [InlineData(5000)]
    public void A_picked_file_that_is_not_a_database_has_its_own_message(int length)
    {
        File.WriteAllBytes(DatabasePath, Encoding.ASCII.GetBytes(new string('x', length)));

        var error = Assert.Throws<DatabaseException>(
            () => new DbConnectionFactory(DatabasePath, _key, pickedByUser: true).Open());

        Assert.Equal("This file is not a School Manager database.", error.Message);
        Assert.Equal(length, new FileInfo(DatabasePath).Length);
    }

    [Fact]
    public void A_read_only_file_is_reported()
    {
        CreateWithOneRow();
        File.SetAttributes(DatabasePath, FileAttributes.ReadOnly);

        try
        {
            var error = Assert.Throws<DatabaseException>(() => Factory.Open());

            Assert.Equal(DatabaseProblem.FolderReadOnly, error.Problem);
        }
        finally
        {
            File.SetAttributes(DatabasePath, FileAttributes.Normal);
        }
    }

    [Fact]
    public void A_read_only_folder_has_its_own_message()
    {
        Assert.SkipWhen(
            !OperatingSystem.IsWindows() && Environment.IsPrivilegedProcess,
            "The administrator account can write to any folder.");
        CreateWithOneRow();
        using var readOnly = MakeReadOnly(_folder);

        var error = Assert.Throws<DatabaseException>(() => Factory.Open());

        Assert.Equal("The data folder is read-only. Allow changes to it and try again.", error.Message);
    }

    [Fact]
    public void A_second_connection_waits_five_seconds_then_says_the_data_is_busy()
    {
        using var first = Factory.OpenOrCreate();
        Run(first, "PRAGMA locking_mode = EXCLUSIVE;");
        Run(first, "CREATE TABLE note (name TEXT);");
        var watch = Stopwatch.StartNew();

        var error = Assert.Throws<DatabaseException>(() => Factory.Open());

        Assert.Equal("The data is busy. Please try again.", error.Message);
        Assert.InRange(watch.Elapsed.TotalSeconds, 4.5, 15);
    }

    [Fact]
    public void A_second_writer_gets_the_busy_message()
    {
        CreateWithOneRow();
        using var first = Factory.Open();
        using var second = Factory.Open();
        Run(first, "BEGIN IMMEDIATE;");

        var error = Assert.Throws<SqliteException>(() => Run(second, "BEGIN IMMEDIATE;"));

        Assert.Equal("The data is busy. Please try again.", DbConnectionFactory.Describe(error)?.Message);
    }

    [Fact]
    public void A_key_shows_nothing_and_cannot_be_used_after_disposal()
    {
        var key = DataKey.Create();
        Assert.Equal(string.Empty, key.ToString());

        key.Dispose();

        Assert.Throws<ObjectDisposedException>(() => new DbConnectionFactory(DatabasePath, key).OpenOrCreate());
    }

    [Theory]
    [InlineData(31)]
    [InlineData(33)]
    public void A_key_must_be_32_bytes(int length) =>
        Assert.Throws<ArgumentException>(() => DataKey.FromBytes(new byte[length]));

    private void CreateWithOneRow()
    {
        using var connection = Factory.OpenOrCreate();
        Run(connection, "CREATE TABLE note (name TEXT NOT NULL);");
        using var insert = connection.CreateCommand();
        insert.CommandText = "INSERT INTO note (name) VALUES ($name);";
        insert.Parameters.AddWithValue("$name", Hindi);
        insert.ExecuteNonQuery();
    }

    private static void Run(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static string? Scalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string? FindSqlCipher()
    {
        var chosen = Environment.GetEnvironmentVariable("SQLCIPHER_PATH");

        if (!string.IsNullOrEmpty(chosen))
        {
            return chosen;
        }

        var name = OperatingSystem.IsWindows() ? "sqlcipher.exe" : "sqlcipher";

        return (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(folder => Path.Combine(folder, name))
            .FirstOrDefault(File.Exists);
    }

    private string RunSqlCipher(string program, string commands)
    {
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var start = new ProcessStartInfo(program)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            StandardInputEncoding = utf8,
            StandardOutputEncoding = utf8,
        };
        start.ArgumentList.Add(DatabasePath);

        using var process = Process.Start(start)!;
        process.StandardInput.Write(commands);
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return output;
    }

    private static IDisposable MakeReadOnly(string folder)
    {
        if (OperatingSystem.IsWindows())
        {
            return DenyNewFiles(folder);
        }

        var before = File.GetUnixFileMode(folder);
        File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        return new Undo(() =>
        {
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(folder, before);
            }
        });
    }

    // On Windows the read-only mark on a folder stops nothing, so deny the permission instead.
    [SupportedOSPlatform("windows")]
    private static Undo DenyNewFiles(string folder)
    {
        var directory = new DirectoryInfo(folder);
        var rule = new FileSystemAccessRule(
            WindowsIdentity.GetCurrent().User!,
            FileSystemRights.CreateFiles,
            AccessControlType.Deny);
        var security = directory.GetAccessControl();
        security.AddAccessRule(rule);
        directory.SetAccessControl(security);

        return new Undo(() =>
        {
            if (OperatingSystem.IsWindows())
            {
                security.RemoveAccessRule(rule);
                directory.SetAccessControl(security);
            }
        });
    }

    private sealed class Undo(Action action) : IDisposable
    {
        public void Dispose() => action();
    }
}
