using System.Globalization;
using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Data.Connection;

namespace SchoolManager.Data.Repositories;

/// <summary><c>fee_head.split_percent</c> (TBL-25, RULE-22).</summary>
public sealed class FeePercents(IClock clock) : IFeePercents
{
    // Previous dues stand alone on their date, a late fine is filled last, and a bounce charge has no
    // percentage, so it shares "Others".
    private const string TakesPart = "kind IN ('REGULAR', 'TRANSPORT')";

    public IReadOnlyList<AutoFillType> Read(IUnitOfWork work) => Rows(Unit(work))
        .Where(row => row.Used)
        .Select(row => new AutoFillType(row.Id, row.Name, row.Percent, row.Version))
        .ToList();

    public Result Save(IUnitOfWork work, IReadOnlyList<AutoFillType> types, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(types);
        ArgumentNullException.ThrowIfNull(user);
        var unit = Unit(work);
        var rows = Rows(unit);
        var used = rows.Where(row => row.Used).ToDictionary(row => row.Id);

        // The page's list must be as new as the data, and complete (DEC-47).
        if (types.Count != used.Count || types.DistinctBy(type => type.Id).Count() != used.Count
            || types.Any(type => !used.TryGetValue(type.Id, out var row) || row.Version != type.Version))
        {
            return Result.Failure(new AppError(AppErrorKind.Rule, ConcurrentChange.Message));
        }

        var wanted = types.ToDictionary(type => type.Id, type => type.Percent);

        foreach (var row in rows)
        {
            // A hidden type is not on the page, so it gives its percentage up. Else the total would not be 100.
            var percent = wanted.GetValueOrDefault(row.Id);

            if (percent == row.Percent)
            {
                continue;
            }

            unit.Connection.Execute(
                """
                UPDATE fee_head
                SET split_percent = @percent, updated_at = @now, updated_by = @user, row_version = row_version + 1
                WHERE id = @Id;
                """,
                new
                {
                    row.Id,
                    percent,
                    now = clock.UtcNow.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
                    user = user.Id,
                },
                unit.Transaction);
            unit.History.Add(user, new HistoryEntry(
                "EDIT", "fee_head", row.Id,
                OldValues: new { name = row.Name, splitPercent = row.Percent },
                NewValues: new { name = row.Name, splitPercent = percent }));
        }

        return Result.Success();
    }

    private static UnitOfWork Unit(IUnitOfWork work)
    {
        var unit = (UnitOfWork)work;
        unit.EnsureOpen();
        return unit;
    }

    private static List<Row> Rows(UnitOfWork unit) => unit.Connection
        .Query<(long Id, string Name, long? Percent, long Active, long Version)>(
            $"SELECT id, name, split_percent, is_active, row_version FROM fee_head WHERE {TakesPart} ORDER BY priority;",
            transaction: unit.Transaction)
        .Select(row => new Row(row.Id, row.Name, (int?)row.Percent, row.Active == 1, row.Version))
        .ToList();

    private sealed record Row(long Id, string Name, int? Percent, bool Used, long Version);
}
