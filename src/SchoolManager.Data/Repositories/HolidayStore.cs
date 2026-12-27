using System.Globalization;
using Dapper;
using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Data.Connection;

namespace SchoolManager.Data.Repositories;

/// <summary>Holidays (TBL-42).</summary>
public sealed class HolidayStore(DbConnectionFactory connections, IClock clock) : IHolidayStore
{
    private const string Dates = "yyyy-MM-dd";

    private readonly UnitOfWorkFactory _work = new(connections, clock);

    public Result<IReadOnlyList<Holiday>> Read() => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;
        IReadOnlyList<Holiday> holidays = unit.Connection
            .Query<(long Id, string Name, string From, string To, string For, long Version)>(
                "SELECT id, name, from_date, to_date, applies_to, row_version FROM holiday ORDER BY from_date DESC, id;",
                transaction: unit.Transaction)
            .Select(row => new Holiday(
                row.Id, row.Name, Date(row.From), Date(row.To), Enum.Parse<HolidayFor>(row.For, ignoreCase: true),
                row.Version))
            .ToList();

        return Result.Success(holidays);
    });

    public Result Add(NewHoliday holiday, bool marksConfirmed, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(holiday);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            var values = Values(holiday, user);

            if (!marksConfirmed && Marked(unit, values))
            {
                return Result.Failure<bool>(new AppError(AppErrorKind.Rule, AddHolidayAction.MarksThere));
            }

            unit.EnsureOpen();
            var id = unit.Connection.ExecuteScalar<long>(
                """
                INSERT INTO holiday (name, from_date, to_date, applies_to, created_at, created_by)
                VALUES (@Name, @from, @to, @appliesTo, @now, @user) RETURNING id;
                """,
                values,
                unit.Transaction);
            work.History.Add(user, new HistoryEntry("ADD", "holiday", id, NewValues: Recorded(values.Name, values.from, values.to, values.appliesTo)));
            Refresh(work, user, values.appliesTo, holiday.From, holiday.To);
            work.Commit();
            return Result.Success(true);
        });
    }

    public Result Change(long id, long version, NewHoliday holiday, bool marksConfirmed, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(holiday);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (Stored(unit, id) is not { } old || old.Version != version)
            {
                return Result.Failure<bool>(new AppError(AppErrorKind.Rule, ConcurrentChange.Message));
            }

            var values = Values(holiday, user);

            if (old.Name == values.Name && old.From == values.from && old.To == values.to && old.For == values.appliesTo)
            {
                return Result.Success(true);
            }

            if (!marksConfirmed && Marked(unit, values))
            {
                return Result.Failure<bool>(new AppError(AppErrorKind.Rule, AddHolidayAction.MarksThere));
            }

            unit.EnsureOpen();
            unit.Connection.Execute(
                """
                UPDATE holiday SET name = @Name, from_date = @from, to_date = @to, applies_to = @appliesTo,
                    updated_at = @now, updated_by = @user, row_version = row_version + 1
                WHERE id = @id;
                """,
                new { values.Name, values.from, values.to, values.appliesTo, values.now, values.user, id },
                unit.Transaction);
            work.History.Add(user, new HistoryEntry(
                "EDIT", "holiday", id,
                OldValues: Recorded(old.Name!, old.From, old.To, old.For),
                NewValues: Recorded(values.Name, values.from, values.to, values.appliesTo)));
            Refresh(work, user, old.For, Date(old.From), Date(old.To));
            Refresh(work, user, values.appliesTo, holiday.From, holiday.To);
            work.Commit();
            return Result.Success(true);
        });
    }

    // Staff days on these days are worked out again, never a final day or a hand mark (TASK-057).
    private void Refresh(IUnitOfWork work, CurrentUser user, string appliesTo, DateOnly from, DateOnly to)
    {
        if (appliesTo != "STUDENTS")
        {
            WorkOutDaysAction.Refresh(work, user, clock, from, to);
        }
    }

    private Row Values(NewHoliday holiday, CurrentUser user) => new(
        holiday.Name,
        holiday.From.ToString(Dates, CultureInfo.InvariantCulture),
        holiday.To.ToString(Dates, CultureInfo.InvariantCulture),
        holiday.AppliesTo.ToString().ToUpperInvariant(),
        holiday.AppliesTo != HolidayFor.Staff,
        holiday.AppliesTo != HolidayFor.Students,
        clock.UtcNow.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
        user.Id);

    // Whether attendance is already marked on one of the days, for those the holiday is for.
    private static bool Marked(UnitOfWork unit, Row values) => unit.Connection.ExecuteScalar<bool>(
        """
        SELECT (@students AND EXISTS (SELECT 1 FROM attendance_register WHERE attendance_date BETWEEN @from AND @to))
            OR (@staff AND EXISTS (SELECT 1 FROM daily_staff_attendance
                WHERE attendance_date BETWEEN @from AND @to AND status NOT IN ('HOLIDAY', 'WEEKLY_OFF')
                    AND (source = 'MANUAL' OR is_final = 1)));
        """,
        values,
        unit.Transaction);

    private static object Recorded(string name, string from, string to, string appliesTo) =>
        new { name, from, to, appliesTo };

    private static (string? Name, string From, string To, string For, long Version)? Stored(UnitOfWork unit, long id)
    {
        var row = unit.Connection.QuerySingleOrDefault<(string? Name, string From, string To, string For, long Version)>(
            "SELECT name, from_date, to_date, applies_to, row_version FROM holiday WHERE id = @id;",
            new { id },
            unit.Transaction);

        return row.Name is null ? null : row;
    }

    private sealed record Row(
        string Name, string from, string to, string appliesTo, bool students, bool staff, string now, long user);

    public Result Remove(long id, long version, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            if (Stored(unit, id) is not { } old || old.Version != version)
            {
                return Result.Failure<bool>(new AppError(AppErrorKind.Rule, ConcurrentChange.Message));
            }

            unit.EnsureOpen();
            unit.Connection.Execute("DELETE FROM holiday WHERE id = @id;", new { id }, unit.Transaction);
            work.History.Add(user, new HistoryEntry(
                "REMOVE", "holiday", id,
                OldValues: new { name = old.Name, from = old.From, to = old.To, appliesTo = old.For }));
            Refresh(work, user, old.For, Date(old.From), Date(old.To));
            work.Commit();
            return Result.Success(true);
        });
    }

    private static DateOnly Date(string text) => DateOnly.ParseExact(text, Dates, CultureInfo.InvariantCulture);
}
