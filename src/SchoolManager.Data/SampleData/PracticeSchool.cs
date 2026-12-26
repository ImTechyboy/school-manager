using System.Globalization;
using System.Security.Cryptography;
using Dapper;
using Microsoft.Data.Sqlite;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Data.Backup;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Keys;

namespace SchoolManager.Data.SampleSchools;

/// <summary>
/// <c>practice.db</c> with its own key, beside the school's data and apart from it (RULE-43). Nothing in it is real,
/// so whenever it cannot be used it is made again, and it is never backed up or upgraded.
/// </summary>
public sealed class PracticeSchool : IPracticeSchool, IDisposable
{
    private const string FileName = "practice.db";
    private const string Unfinished = FileName + ".new";

    // Inside the keys folder and not beside the school's keys: a new PC and a restore look at all the keys there.
    private const string KeyFolder = "practice";

    private readonly string _path;
    private readonly string _unfinished;
    private readonly string _keysFolder;
    private readonly KeyStore _keys;
    private readonly string _appVersion;
    private readonly IClock _pc;

    private DataKey? _key;
    private IClock? _clock;

    public PracticeSchool(SchoolFiles files, IKeyProtector protector, string appVersion, IClock pc)
    {
        ArgumentNullException.ThrowIfNull(files);
        var folder = Path.GetDirectoryName(Path.GetFullPath(files.DatabasePath))!;
        _path = Path.Combine(folder, FileName);
        _unfinished = Path.Combine(folder, Unfinished);
        _keysFolder = Path.Combine(Path.GetFullPath(files.KeysFolder), KeyFolder);
        _keys = new KeyStore(_keysFolder, protector);
        _appVersion = appVersion;
        _pc = pc;
    }

    /// <summary>The upgrade scripts this app knows. Tests add one.</summary>
    public IReadOnlyList<Migration> Migrations { get; init; } = MigrationRunner.Embedded();

    /// <summary>When the practice school's day starts: 9:00 in the zone. The zone is this PC's, as the app asks it (BUG-197).</summary>
    public static DateTimeOffset OfficeStart(DateOnly day, TimeZoneInfo zone) => SampleSchool.NineOClock(day, zone);

    /// <summary>Puts the sample school in the new file. Tests use a smaller one.</summary>
    public Func<DbConnectionFactory, Task> Fill { get; init; } = database => new SampleSchool(database).FillAsync();

    /// <summary>The open data, for the screens. Null until it has been opened.</summary>
    public DbConnectionFactory? Database { get; private set; }

    public IClock Clock => _clock ?? throw new InvalidOperationException("The practice school has not been opened.");

    public Task<Result> OpenAsync() => Task.Run(() => RunAsync(again: false));

    public Task<Result> ResetAsync() => Task.Run(() => RunAsync(again: true));

    public void Dispose() => Close();

    private async Task<Result> RunAsync(bool again)
    {
        try
        {
            Close();

            if (again || !TryOpen())
            {
                await MakeAsync();

                if (!TryOpen())
                {
                    throw new InvalidOperationException("The new practice school could not be opened.");
                }
            }

            return Result.Success();
        }
        catch (Exception error) when (BackupWriter.Explain(error) is not null)
        {
            var message = error is IOException or UnauthorizedAccessException or SqliteException
                ? new DatabaseException(DatabaseProblem.ReadWriteFailed).Message
                : error.Message;
            Close();
            return Result.Failure(new AppError(AppErrorKind.Outside, message));
        }
    }

    // False if it has to be made. A file that is only busy, or a full disk, is an error and changes nothing.
    private bool TryOpen()
    {
        DataKey? key = null;

        try
        {
            key = _keys.OpenForWindowsUser();
            var database = new DbConnectionFactory(_path, key);
            using var connection = database.Open();
            var (version, madeAt) = connection.QuerySingle<(long, string)>(
                "SELECT count(*), min(applied_at) FROM schema_version;");

            if (version != Migrations.Count || connection.ExecuteScalar<long>("SELECT is_practice FROM school_profile;") != 1)
            {
                return false;
            }

            // The app writes this once, by the PC's own clock. Everything else has the dates of the practice school.
            var made = DateTimeOffset.Parse(madeAt, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
            _clock = new PracticeClock(_pc, DateOnly.FromDateTime(made.LocalDateTime));
            (_key, Database, key) = (key, database, null);
            return true;
        }
        catch (KeyException error) when (error.Problem is KeyProblem.Missing or KeyProblem.Damaged)
        {
            return false;
        }
        catch (DatabaseException error) when (error.Problem is DatabaseProblem.FileMissing or DatabaseProblem.FolderMissing
            or DatabaseProblem.NotADatabase or DatabaseProblem.CouldNotUnlock or DatabaseProblem.Damaged)
        {
            return false;
        }
        catch (SqliteException error) when (error.SqliteErrorCode is 1 or 11 or 26)
        {
            // Not our tables, or damaged pages.
            return false;
        }
        finally
        {
            key?.Dispose();
        }
    }

    // It is made under another name, so that a power cut or a full disk leaves the old one, or none.
    private async Task MakeAsync()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        Remove(_unfinished);
        using var key = DataKey.Create();

        try
        {
            var database = new DbConnectionFactory(_unfinished, key) { IsDraft = true };

            using (var connection = database.OpenOrCreate())
            {
                new MigrationRunner(Migrations, _appVersion, new PcTime(_pc)).Upgrade(connection, _ => { });
            }

            await Fill(database);

            using (var made = new FileStream(_unfinished, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                made.Flush(flushToDisk: true);
            }

            // With the new key and the old file, the next start makes it again.
            _keys.SaveForWindowsUser(key);
            Remove(_path);
            File.Move(_unfinished, _path);
        }
        catch
        {
            TryRemove(_unfinished);
            throw;
        }
    }

    private void Close()
    {
        _key?.Dispose();
        (_key, _clock, Database) = (null, null, null);
    }

    // Only ever the practice file and the files that the database keeps beside it.
    private static void Remove(string path)
    {
        foreach (var file in new[] { path, path + "-wal", path + "-shm" })
        {
            File.Delete(file);
        }
    }

    private static void TryRemove(string path)
    {
        try
        {
            Remove(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // It is removed before the next one is made.
        }
    }

    private sealed class PcTime(IClock pc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => pc.UtcNow;
    }
}
