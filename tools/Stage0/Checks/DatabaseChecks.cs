using System.IO;
using Microsoft.Data.Sqlite;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Keys;

namespace SchoolManager.Stage0;

internal sealed record CheckOutcome(CheckStatus Status, string Message);

/// <summary>The checks of the locked database and its keys. All data here is made up.</summary>
internal static class DatabaseChecks
{
    public const string KeyTestFolder = "SchoolManagerKeyTest";

    public const string SamePc = "This key test was made on this PC. Open it on the other PC.";

    public const string NoKeyTest = "There is no key test in that folder. Choose the folder that was used to save it.";

    private const string Word = "विद्यालय School";

    /// <summary>Saves and reads in a locked database, and tries a wrong key.</summary>
    public static CheckOutcome LockedDatabase(string folder)
    {
        var file = Path.Combine(folder, "locked.db");

        try
        {
            Directory.CreateDirectory(folder);
            Remove(file);
            using var key = DataKey.Create();
            Write(new DbConnectionFactory(file, key), Word);

            var read = Read(new DbConnectionFactory(file, key));

            if (read != Word)
            {
                return new(CheckStatus.Failed, "What was read is not what was saved.");
            }

            if (File.ReadAllBytes(file).AsSpan().StartsWith("SQLite format 3"u8))
            {
                return new(CheckStatus.Failed, "The file is not locked.");
            }

            using var wrong = DataKey.Create();

            try
            {
                Read(new DbConnectionFactory(file, wrong));
                return new(CheckStatus.Failed, "A wrong key opened the database.");
            }
            catch (DatabaseException error) when (error.Problem == DatabaseProblem.CouldNotUnlock)
            {
                return new(CheckStatus.Passed, "Saved, read back, and a wrong key was refused.");
            }
        }
        catch (Exception error) when (IsExpected(error))
        {
            return new(CheckStatus.Failed, SampleData.PlainMessage(error));
        }
        finally
        {
            Remove(file);
        }
    }

    /// <summary>Protects a made-up key for this Windows user and opens it again.</summary>
    public static CheckOutcome WindowsKey(string folder, IKeyProtector protector)
    {
        var keys = Path.Combine(folder, "windows-key");
        var file = Path.Combine(folder, "windows-key.db");

        try
        {
            Directory.CreateDirectory(folder);
            Remove(file);
            var store = new KeyStore(keys, protector);

            using (var key = DataKey.Create())
            {
                Write(new DbConnectionFactory(file, key), Word);
                store.SaveForWindowsUser(key);
            }

            using var opened = store.OpenForWindowsUser();

            return Read(new DbConnectionFactory(file, opened)) == Word
                ? new(CheckStatus.Passed, "Windows protected the key and gave it back.")
                : new(CheckStatus.Failed, "The key that came back did not read the data.");
        }
        catch (Exception error) when (IsExpected(error))
        {
            return new(CheckStatus.Failed, SampleData.PlainMessage(error));
        }
        finally
        {
            Remove(file);

            if (Directory.Exists(keys))
            {
                Directory.Delete(keys, recursive: true);
            }
        }
    }

    /// <summary>
    /// Writes a small locked database and the Recovery Key's copy of its key into
    /// <paramref name="chosen"/>. The code is returned to be written down, and is stored nowhere.
    /// </summary>
    public static (string Code, string TestId) SaveKeyTest(string chosen, IKeyProtector protector)
    {
        var folder = Path.Combine(chosen, KeyTestFolder);
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "keytest.db");
        Remove(file);

        var id = Guid.NewGuid().ToString("N");
        var code = RecoveryKey.Create();
        using var key = DataKey.Create();
        Write(new DbConnectionFactory(file, key), id);
        new KeyStore(Path.Combine(folder, "keys"), protector).SaveForRecoveryKey(key, code);
        return (code.PrintedForm, id);
    }

    /// <summary>Opens a saved key test with the typed code (TEST-026).</summary>
    public static CheckOutcome OpenKeyTest(string chosen, string typed, IKeyProtector protector, IReadOnlyCollection<string> madeHere)
    {
        // Either the folder that was chosen for saving, or the one made inside it.
        var folder = Path.GetFileName(Path.TrimEndingDirectorySeparator(chosen)) == KeyTestFolder
            ? chosen
            : Path.Combine(chosen, KeyTestFolder);
        var file = Path.Combine(folder, "keytest.db");

        if (!File.Exists(file))
        {
            return new(CheckStatus.NotTested, NoKeyTest);
        }

        try
        {
            using var key = new KeyStore(Path.Combine(folder, "keys"), protector).OpenWithRecoveryKey(typed);
            var id = Read(new DbConnectionFactory(file, key));

            return id is not null && madeHere.Contains(id)
                ? new(CheckStatus.NotTested, SamePc)
                : new(CheckStatus.Passed, "The Recovery Key opened the copy made on the other PC.");
        }
        catch (Exception error) when (IsExpected(error))
        {
            return new(CheckStatus.Failed, SampleData.PlainMessage(error));
        }
    }

    private static void Write(DbConnectionFactory factory, string word)
    {
        using var connection = factory.OpenOrCreate();
        using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE stage0 (word TEXT NOT NULL); INSERT INTO stage0 (word) VALUES (@word);";
        command.Parameters.AddWithValue("@word", word);
        command.ExecuteNonQuery();
    }

    private static string? Read(DbConnectionFactory factory)
    {
        using var connection = factory.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT word FROM stage0;";
        return command.ExecuteScalar() as string;
    }

    private static void Remove(string file)
    {
        foreach (var ending in new[] { "", "-wal", "-shm" })
        {
            File.Delete(file + ending);
        }
    }

    private static bool IsExpected(Exception error) =>
        error is SqliteException or IOException or UnauthorizedAccessException or DatabaseException or KeyException;
}
