using Dapper;
using Microsoft.Data.Sqlite;
using SchoolManager.Application.Common;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Repositories;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>QA regression tests for TASK-011 (BUG-051 and BUG-052).</summary>
public sealed class SavingQaTests : IDisposable
{
    private readonly TestDatabase _database = new();
    private readonly UnitOfWorkFactory _units;

    public SavingQaTests()
    {
        using var connection = _database.Factory.OpenOrCreate();
        new MigrationRunner("1.0.0").Upgrade(connection, _ => { });
        _units = new UnitOfWorkFactory(_database.Factory, new SystemClock());
    }

    public void Dispose() => _database.Dispose();

    // BUG-052
    [Theory]
    [InlineData("at")]
    [InlineData("user_id")]
    [InlineData("user_name")]
    [InlineData("action")]
    [InlineData("entity")]
    [InlineData("entity_id")]
    [InlineData("reason")]
    [InlineData("old_json")]
    [InlineData("new_json")]
    [InlineData("prev_hash")]
    [InlineData("row_hash")]
    public void A_change_in_any_field_of_the_history_is_found(string column)
    {
        Add(new HistoryEntry("EDIT", "student", 1, "why", new { a = 1 }, new { a = 2 }));
        Add(new HistoryEntry("EDIT", "student", 2, "why", new { a = 1 }, new { a = 2 }));

        using (var connection = _database.Factory.Open())
        {
            connection.Execute("DROP TRIGGER tr_audit_log_no_update; PRAGMA foreign_keys = OFF;");
            connection.Execute($"UPDATE audit_log SET {column} = 99 WHERE id = 1;");
        }

        Assert.Equal(1, FirstBadRow());
    }

    // BUG-052
    [Fact]
    public void Text_moved_from_one_field_to_the_next_is_found()
    {
        Add(new HistoryEntry("EDIT", "student", 1, "why"));

        using (var connection = _database.Factory.Open())
        {
            connection.Execute("DROP TRIGGER tr_audit_log_no_update;");
            connection.Execute("UPDATE audit_log SET action = 'EDITs', entity = 'tudent';");
        }

        Assert.Equal(1, FirstBadRow());
    }

    // BUG-052
    [Fact]
    public void A_save_holds_the_data_from_its_first_moment() =>
        _units.Run(_ =>
        {
            // Nothing has been written yet, but BEGIN IMMEDIATE already keeps others out.
            using var other = _database.Factory.Open();
            other.Execute("PRAGMA busy_timeout = 0;");
            using var command = other.CreateCommand();
            command.CommandTimeout = 1;
            command.CommandText = "BEGIN IMMEDIATE;";

            Assert.Equal(5, Assert.Throws<SqliteException>(() => command.ExecuteNonQuery()).SqliteErrorCode);
            return Result.Success(true);
        });

    // BUG-052
    [Fact]
    public void Error_26_after_opening_means_damage() =>
        Assert.Equal(DatabaseProblem.Damaged, DbConnectionFactory.Describe(new SqliteException("x", 26))?.Problem);

    // BUG-051
    [Theory]
    [InlineData("WrappedKey")]
    [InlineData("ProtectedKey")]
    [InlineData("KeyHex")]
    [InlineData("NewCode")]
    [InlineData("OneTimeCode")]
    [InlineData("passcode")]
    public void Every_kind_of_key_and_code_is_removed(string name)
    {
        Add(new HistoryEntry("EDIT", "app_user", 1, NewValues: new Dictionary<string, object> { [name] = "do-not-keep" }));

        using var connection = _database.Factory.Open();
        Assert.Equal("{}", connection.ExecuteScalar<string>("SELECT new_json FROM audit_log;"));
    }

    private void Add(HistoryEntry entry) => _units.Run(unit =>
    {
        var id = unit.History.Add(CurrentUser.System, entry);
        unit.Commit();
        return Result.Success(id);
    });

    private long? FirstBadRow() => new HistoryRepository(_database.Factory).FirstBadRow().Value;
}
