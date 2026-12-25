using System.Globalization;
using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Data.Connection;
using SchoolManager.Domain.Time;

namespace SchoolManager.Data.Repositories;

/// <summary>What UI-03 saves by itself, and how far it has come (TBL-02, TBL-04).</summary>
public sealed class SetupStore(DbConnectionFactory connections, IClock clock) : ISetupStore, ILicenceStore
{
    private const string YearInUse = "The school year cannot be changed after fees or students were saved for it.";

    private readonly UnitOfWorkFactory _work = new(connections, clock);

    public Result<SetupProgress> ReadProgress() => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;
        var steps = unit.Connection.Query<(long Step, long Skipped)>(
            """
            SELECT entity_id, ifnull(json_extract(new_json, '$.skipped'), 0) FROM audit_log
            WHERE entity = @StepEntity AND action = @StepAction ORDER BY id;
            """,
            new { Setup.StepEntity, Setup.StepAction },
            unit.Transaction);
        var (finished, principal) = unit.Connection.QuerySingle<(long, long)>(
            """
            SELECT EXISTS (SELECT 1 FROM school_profile WHERE setup_completed_at IS NOT NULL),
                EXISTS (SELECT 1 FROM app_user WHERE role = 'PRINCIPAL');
            """,
            transaction: unit.Transaction);

        return Result.Success(SetupProgress.From(
            steps.Select(row => ((SetupStep)row.Step, row.Skipped == 1)).ToList(), finished == 1, principal == 1));
    });

    public Result<(string SchoolName, string? Key)> ReadLicence() => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;

        return Result.Success(unit.Connection.QuerySingle<(string, string?)>(
            "SELECT name, licence_key FROM school_profile WHERE id = 1;", transaction: unit.Transaction));
    });

    public Result SaveLicence(string schoolName, string licenceKey, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            var before = unit.Connection.QuerySingle<string>(
                "SELECT name FROM school_profile WHERE id = 1;", transaction: unit.Transaction);
            unit.Connection.Execute(
                """
                UPDATE school_profile SET name = @schoolName, licence_key = @licenceKey, updated_at = @now,
                    updated_by = @user, row_version = row_version + 1 WHERE id = 1;
                """,
                new { schoolName, licenceKey, now = Now, user = user.Id },
                unit.Transaction);
            unit.History.Add(user, new HistoryEntry(
                "LICENCE_ENTERED", "school_profile", 1,
                OldValues: new { name = before }, NewValues: new { name = schoolName }));
            unit.Commit();
            return Result.Success(true);
        });
    }

    public Result<SchoolYears> ReadYears() => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;
        var month = unit.Connection.QuerySingle<int>(
            "SELECT academic_start_month FROM school_profile WHERE id = 1;", transaction: unit.Transaction);

        return Result.Success(new SchoolYears(month, unit.Settings.Get(Settings.FeesStartDate)));
    });

    public Result SaveYears(AcademicYear year, SchoolYears years, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(year);
        ArgumentNullException.ThrowIfNull(years);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (SaveYear(unit, year, user) is { } refused)
            {
                return Result.Failure<bool>(refused);
            }

            SaveStartMonth(unit, years.StartMonth, user);
            var before = unit.Settings.Get(Settings.FeesStartDate);

            if (before != years.FeesFrom)
            {
                var saved = unit.Settings.Set(Settings.FeesStartDate, years.FeesFrom, user);

                if (!saved.IsSuccess)
                {
                    return Result.Failure<bool>(saved.Error!);
                }

                unit.History.Add(user, new HistoryEntry(
                    "EDIT", "app_setting",
                    OldValues: new { setting = Settings.FeesStartDate.Key, value = Settings.FeesStartDate.Write(before) },
                    NewValues: new { setting = Settings.FeesStartDate.Key, value = Settings.FeesStartDate.Write(years.FeesFrom) }));
            }

            unit.History.Add(user, Setup.Record(SetupStep.Years));
            unit.Commit();
            return Result.Success(true);
        });
    }

    public Result Finish(CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            unit.Connection.Execute(
                """
                UPDATE school_profile SET setup_completed_at = @now, updated_at = @now, updated_by = @user,
                    row_version = row_version + 1 WHERE id = 1;
                """,
                new { now = Now, user = user.Id },
                unit.Transaction);
            unit.History.Add(user, Setup.Record(SetupStep.Finish));
            unit.Commit();
            return Result.Success(true);
        });
    }

    private string Now => clock.UtcNow.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static string Text(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private AppError? SaveYear(UnitOfWork unit, AcademicYear year, CurrentUser user)
    {
        var values = new
        {
            label = year.Label,
            start = Text(year.Start),
            end = Text(year.End),
            now = Now,
            user = user.Id,
        };
        var after = new { values.label, values.start, values.end };
        var current = unit.Connection.QuerySingleOrDefault<(long Id, string Label, string Start, string End, long Used)?>(
            """
            SELECT id, label, start_date, end_date,
                EXISTS (SELECT 1 FROM fee_plan p WHERE p.academic_year_id = y.id)
                    OR EXISTS (SELECT 1 FROM enrolment e WHERE e.academic_year_id = y.id)
            FROM academic_year y WHERE is_current = 1;
            """,
            transaction: unit.Transaction);

        if (current is not { } old)
        {
            var id = unit.Connection.ExecuteScalar<long>(
                """
                INSERT INTO academic_year (label, start_date, end_date, is_current, created_at, created_by)
                VALUES (@label, @start, @end, 1, @now, @user) RETURNING id;
                """,
                values,
                unit.Transaction);
            unit.History.Add(user, new HistoryEntry("ADD", "academic_year", id, NewValues: after));
            return null;
        }

        if (old.Start == values.start)
        {
            return null;
        }

        if (old.Used == 1)
        {
            return new AppError(AppErrorKind.Rule, YearInUse);
        }

        unit.Connection.Execute(
            """
            UPDATE academic_year SET label = @label, start_date = @start, end_date = @end, updated_at = @now,
                updated_by = @user, row_version = row_version + 1 WHERE is_current = 1;
            """,
            values,
            unit.Transaction);
        unit.History.Add(user, new HistoryEntry(
            "EDIT", "academic_year", old.Id,
            OldValues: new { label = old.Label, start = old.Start, end = old.End }, NewValues: after));
        return null;
    }

    private void SaveStartMonth(UnitOfWork unit, int month, CurrentUser user)
    {
        var before = unit.Connection.QuerySingle<int>(
            "SELECT academic_start_month FROM school_profile WHERE id = 1;", transaction: unit.Transaction);

        if (before == month)
        {
            return;
        }

        unit.Connection.Execute(
            """
            UPDATE school_profile SET academic_start_month = @month, updated_at = @now, updated_by = @user,
                row_version = row_version + 1 WHERE id = 1;
            """,
            new { month, now = Now, user = user.Id },
            unit.Transaction);
        unit.History.Add(user, new HistoryEntry(
            "EDIT", "school_profile", 1,
            OldValues: new { academicStartMonth = before }, NewValues: new { academicStartMonth = month }));
    }
}
