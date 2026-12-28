using System.Globalization;
using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Data.Connection;

namespace SchoolManager.Data.Repositories;

/// <summary>Houses (TASK-087): a name and one of six colours. Never deleted.</summary>
public sealed class HouseStore(DbConnectionFactory connections, IClock clock) : IHouseStore
{
    private readonly UnitOfWorkFactory _work = new(connections, clock);

    public Result<IReadOnlyList<House>> Read() => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;
        IReadOnlyList<House> houses = unit.Connection
            .Query<(long Id, string Name, string Colour, long Active, long Students, long Version)>(
                """
                SELECT h.id, h.name, h.colour, h.is_active, (SELECT count(*) FROM student s WHERE s.house_id = h.id), h.row_version
                FROM house h ORDER BY h.name COLLATE NOCASE, h.id;
                """,
                transaction: unit.Transaction)
            .Select(row => new House(row.Id, row.Name, Colour(row.Colour), row.Active == 1, (int)row.Students, row.Version))
            .ToList();

        return Result.Success(houses);
    });

    public Result<IReadOnlyList<HouseChoice>> Choices(long? alsoId) => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;
        IReadOnlyList<HouseChoice> houses = unit.Connection
            .Query<(long Id, string Name, string Colour, long Active)>(
                "SELECT id, name, colour, is_active FROM house WHERE is_active = 1 OR id = @alsoId ORDER BY name COLLATE NOCASE, id;",
                new { alsoId },
                unit.Transaction)
            .Select(row => new HouseChoice(row.Id, row.Name, Colour(row.Colour), row.Active == 1))
            .ToList();

        return Result.Success(houses);
    });

    public Result Add(string name, HouseColour colour, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (Taken(unit, name, null))
            {
                return Result.Failure<bool>(new AppError(AppErrorKind.Rule, HouseRules.NameTaken));
            }

            unit.EnsureOpen();
            var id = unit.Connection.ExecuteScalar<long>(
                "INSERT INTO house (name, colour, created_at, created_by) VALUES (@name, @colour, @now, @user) RETURNING id;",
                new { name, colour = Code(colour), now = Now(), user = user.Id },
                unit.Transaction);
            work.History.Add(user, new HistoryEntry("ADD", "house", id, NewValues: new { name, colour = colour.ToString() }));
            work.Commit();
            return Result.Success(true);
        });
    }

    public Result Change(long id, long version, string name, HouseColour colour, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (Stored(unit, id) is not { } old || old.Version != version)
            {
                return Result.Failure<bool>(new AppError(AppErrorKind.Rule, ConcurrentChange.Message));
            }

            if (old.Name == name && old.Colour == Code(colour))
            {
                return Result.Success(true);
            }

            if (Taken(unit, name, id))
            {
                return Result.Failure<bool>(new AppError(AppErrorKind.Rule, HouseRules.NameTaken));
            }

            unit.EnsureOpen();
            unit.Connection.Execute(
                "UPDATE house SET name = @name, colour = @colour, updated_at = @now, updated_by = @user, row_version = row_version + 1 WHERE id = @id;",
                new { name, colour = Code(colour), now = Now(), user = user.Id, id },
                unit.Transaction);
            work.History.Add(user, new HistoryEntry(
                "EDIT", "house", id,
                OldValues: new { name = old.Name, colour = Colour(old.Colour).ToString() },
                NewValues: new { name, colour = colour.ToString() }));
            work.Commit();
            return Result.Success(true);
        });
    }

    public Result SetActive(long id, long version, bool active, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (Stored(unit, id) is not { } old || old.Version != version)
            {
                return Result.Failure<bool>(new AppError(AppErrorKind.Rule, ConcurrentChange.Message));
            }

            if (old.Active == active)
            {
                return Result.Success(true);
            }

            unit.EnsureOpen();
            unit.Connection.Execute(
                "UPDATE house SET is_active = @active, updated_at = @now, updated_by = @user, row_version = row_version + 1 WHERE id = @id;",
                new { active = active ? 1 : 0, now = Now(), user = user.Id, id },
                unit.Transaction);
            work.History.Add(user, new HistoryEntry(
                "EDIT", "house", id, OldValues: new { active = old.Active }, NewValues: new { active }));
            work.Commit();
            return Result.Success(true);
        });
    }

    private static (string Name, string Colour, bool Active, long Version)? Stored(UnitOfWork unit, long id)
    {
        var row = unit.Connection.QuerySingleOrDefault<(string? Name, string Colour, long Active, long Version)>(
            "SELECT name, colour, is_active, row_version FROM house WHERE id = @id;", new { id }, unit.Transaction);

        return row.Name is null ? null : (row.Name, row.Colour, row.Active == 1, row.Version);
    }

    // The same name in any letters is the same house, active or not.
    private static bool Taken(UnitOfWork unit, string name, long? except) => unit.Connection.ExecuteScalar<bool>(
        "SELECT EXISTS (SELECT 1 FROM house WHERE name = @name COLLATE NOCASE AND id IS NOT @except);",
        new { name, except },
        unit.Transaction);

    private string Now() => clock.UtcNow.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    internal static string Code(HouseColour colour) => colour.ToString().ToUpperInvariant();

    internal static HouseColour Colour(string code) => Enum.Parse<HouseColour>(code, ignoreCase: true);
}
