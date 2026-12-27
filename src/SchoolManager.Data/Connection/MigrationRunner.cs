using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Dapper;
using Microsoft.Data.Sqlite;

namespace SchoolManager.Data.Connection;

/// <summary>One numbered upgrade script, such as <c>0001_initial.sql</c>.</summary>
public sealed record Migration(int Version, string Name, string Sql);

/// <summary>The database was saved by a newer version of the app, so this one must not touch it.</summary>
public sealed class NewerDatabaseException()
    : Exception("This data was saved by a newer version. Please update the app.");

/// <summary>Creates the database and upgrades it (SCHEMA.md section 12).</summary>
public sealed class MigrationRunner
{
    private const string ResourceFolder = "Migrations.";

    private readonly IReadOnlyList<Migration> _migrations;
    private readonly string _appVersion;
    private readonly TimeProvider _clock;

    public MigrationRunner(string appVersion, TimeProvider? clock = null)
        : this(Embedded(), appVersion, clock)
    {
    }

    /// <summary>Takes the scripts from the caller, so that tests can add one that fails.</summary>
    public MigrationRunner(IReadOnlyList<Migration> migrations, string appVersion, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(migrations);
        ArgumentException.ThrowIfNullOrWhiteSpace(appVersion);

        if (migrations.Count == 0 || migrations.Where((migration, index) => migration.Version != index + 1).Any())
        {
            throw new ArgumentException("The scripts must be numbered 1, 2, 3 and so on, in order.", nameof(migrations));
        }

        _migrations = migrations;
        _appVersion = appVersion;
        _clock = clock ?? TimeProvider.System;
    }

    /// <summary>The scripts built into the app, oldest first.</summary>
    public static IReadOnlyList<Migration> Embedded()
    {
        var assembly = typeof(MigrationRunner).Assembly;

        return assembly.GetManifestResourceNames()
            .Where(resource => resource.StartsWith(ResourceFolder, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .Select(resource =>
            {
                var name = resource[ResourceFolder.Length..];
                using var reader = new StreamReader(assembly.GetManifestResourceStream(resource)!, Encoding.UTF8);

                return new Migration(int.Parse(name[..4], CultureInfo.InvariantCulture), name, reader.ReadToEnd());
            })
            .ToArray();
    }

    /// <summary>
    /// Brings the database up to date. A new database is created. An existing one is first given to
    /// <paramref name="backUp"/>, and is left as it was if that or any later step fails.
    /// </summary>
    /// <param name="connection">An open connection from <see cref="DbConnectionFactory"/>.</param>
    /// <param name="backUp">Makes the PRE_UPDATE backup and checks that it opens. It throws if it cannot.</param>
    public void Upgrade(SqliteConnection connection, Action<SqliteConnection> backUp)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(backUp);

        try
        {
            var version = CurrentVersion(connection, transaction: null);

            if (version == _migrations.Count)
            {
                return;
            }

            // A new database has nothing to back up. The backup cannot run inside a transaction.
            if (version > 0)
            {
                backUp(connection);
            }

            Apply(connection);

            // A new database was made by this program, so it starts with its number (DEC-109).
            if (version == 0 && DataVersion.Of(_appVersion) is { } number)
            {
                DataVersion.Write(connection, number);
            }
        }
        catch (SqliteException error) when (DbConnectionFactory.Describe(error) is { } plain)
        {
            throw plain;
        }
    }

    // Links are off only while upgrading, so that a script can rebuild a linked table (DEC-31). The
    // setting is ignored inside a transaction, so it is changed around it. Check() looks for broken
    // links before anything is saved.
    private void Apply(SqliteConnection connection)
    {
        connection.Execute("PRAGMA foreign_keys = OFF;");

        try
        {
            ApplyInOneTransaction(connection);
        }
        finally
        {
            connection.Execute("PRAGMA foreign_keys = ON;");

            if (connection.ExecuteScalar<long>("PRAGMA foreign_keys;") != 1)
            {
                connection.Close();
                throw new InvalidOperationException("The database did not switch its links back on.");
            }
        }
    }

    // Everything here is one transaction. Leaving it without Commit undoes all of it.
    private void ApplyInOneTransaction(SqliteConnection connection)
    {
        using var transaction = connection.BeginTransaction(deferred: false);

        // Read again, now that nobody else can write.
        var version = CurrentVersion(connection, transaction);
        var now = _clock.GetUtcNow().UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

        foreach (var migration in _migrations.Skip(version))
        {
            connection.Execute(migration.Sql, transaction: transaction);

            if (migration.Version == 1)
            {
                FirstRunRows.Add(connection, transaction, now);
            }

            connection.Execute(
                """
                INSERT INTO schema_version (version, name, script_sha256, app_version, applied_at)
                VALUES (@Version, @Name, @Sha256, @AppVersion, @Now);
                """,
                new { migration.Version, migration.Name, Sha256 = Fingerprint(migration.Sql), AppVersion = _appVersion, Now = now },
                transaction);
        }

        Check(connection, transaction);
        transaction.Commit();
    }

    // 0 means an empty database.
    private int CurrentVersion(SqliteConnection connection, SqliteTransaction? transaction)
    {
        var hasVersions = connection.ExecuteScalar<long>(
            "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = 'schema_version';",
            transaction: transaction) > 0;

        var version = hasVersions
            ? connection.ExecuteScalar<long?>("SELECT max(version) FROM schema_version;", transaction: transaction) ?? 0
            : 0;

        if (version > _migrations.Count)
        {
            throw new NewerDatabaseException();
        }

        // Tables without a version belong to something else, so nothing is added to them.
        if (version == 0
            && connection.ExecuteScalar<long>("SELECT count(*) FROM sqlite_master;", transaction: transaction) > 0)
        {
            throw new DatabaseException(DatabaseProblem.NotADatabase);
        }

        return (int)version;
    }

    private static void Check(SqliteConnection connection, SqliteTransaction transaction)
    {
        if (connection.Query("PRAGMA foreign_key_check;", transaction: transaction).Any())
        {
            throw new InvalidOperationException("The upgraded database failed the foreign key check.");
        }

        var result = connection.Query<string>("PRAGMA integrity_check;", transaction: transaction).ToArray();

        if (result is not ["ok"])
        {
            throw new InvalidOperationException("The upgraded database failed the integrity check.");
        }
    }

    // Line endings are made the same first, so a Windows and a Linux build agree.
    private static string Fingerprint(string sql) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sql.ReplaceLineEndings("\n"))));
}
