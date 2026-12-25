using System.Globalization;
using Dapper;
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
            var values = new
            {
                holiday.Name,
                from = holiday.From.ToString(Dates, CultureInfo.InvariantCulture),
                to = holiday.To.ToString(Dates, CultureInfo.InvariantCulture),
                appliesTo = holiday.AppliesTo.ToString().ToUpperInvariant(),
                students = holiday.AppliesTo != HolidayFor.Staff,
                staff = holiday.AppliesTo != HolidayFor.Students,
                now = clock.UtcNow.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
                user = user.Id,
            };

            if (!marksConfirmed && unit.Connection.ExecuteScalar<bool>(
                """
                SELECT (@students AND EXISTS (SELECT 1 FROM attendance_register WHERE attendance_date BETWEEN @from AND @to))
                    OR (@staff AND EXISTS (SELECT 1 FROM daily_staff_attendance
                        WHERE attendance_date BETWEEN @from AND @to AND status NOT IN ('HOLIDAY', 'WEEKLY_OFF')));
                """,
                values,
                unit.Transaction))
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
            work.History.Add(user, new HistoryEntry(
                "ADD", "holiday", id,
                NewValues: new { name = values.Name, values.from, values.to, values.appliesTo }));
            work.Commit();
            return Result.Success(true);
        });
    }

    public Result Remove(long id, long version, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            var old = unit.Connection.QuerySingleOrDefault<(string? Name, string From, string To, string For, long Version)>(
                "SELECT name, from_date, to_date, applies_to, row_version FROM holiday WHERE id = @id;",
                new { id },
                unit.Transaction);

            if (old.Name is null || old.Version != version)
            {
                return Result.Failure<bool>(new AppError(AppErrorKind.Rule, ConcurrentChange.Message));
            }

            unit.EnsureOpen();
            unit.Connection.Execute("DELETE FROM holiday WHERE id = @id;", new { id }, unit.Transaction);
            work.History.Add(user, new HistoryEntry(
                "REMOVE", "holiday", id,
                OldValues: new { name = old.Name, from = old.From, to = old.To, appliesTo = old.For }));
            work.Commit();
            return Result.Success(true);
        });
    }

    private static DateOnly Date(string text) => DateOnly.ParseExact(text, Dates, CultureInfo.InvariantCulture);
}
