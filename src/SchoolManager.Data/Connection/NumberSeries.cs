using Dapper;
using SchoolManager.Application.Common;

namespace SchoolManager.Data.Connection;

/// <summary>Numbers without duplicates or gaps (SCHEMA.md section 4). It exists only inside a transaction.</summary>
internal sealed class NumberSeries(UnitOfWork unit) : INumberSeries
{
    public IssuedNumber Next(string series, string scope)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(series);
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);
        unit.EnsureOpen();

        var row = new { Series = series, Scope = scope };

        unit.Connection.Execute(
            "INSERT INTO number_series (series, scope) VALUES (@Series, @Scope) ON CONFLICT (series, scope) DO NOTHING;",
            row,
            unit.Transaction);
        var (next, digits) = unit.Connection.QuerySingle<(long, long)>(
            "SELECT next_number, min_digits FROM number_series WHERE series = @Series AND scope = @Scope;",
            row,
            unit.Transaction);
        unit.Connection.Execute(
            "UPDATE number_series SET next_number = next_number + 1 WHERE series = @Series AND scope = @Scope;",
            row,
            unit.Transaction);

        return new IssuedNumber(next, (int)digits);
    }

    public void StartAfter(string series, string scope, long number)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(series);
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);
        unit.EnsureOpen();
        unit.Connection.Execute(
            """
            INSERT INTO number_series (series, scope, next_number) VALUES (@series, @scope, @number + 1)
            ON CONFLICT (series, scope) DO UPDATE SET next_number = max(next_number, excluded.next_number);
            """,
            new { series, scope, number },
            unit.Transaction);
    }
}
