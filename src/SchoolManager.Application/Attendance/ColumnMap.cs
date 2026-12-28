using System.Text.Json;

namespace SchoolManager.Application.Attendance;

/// <summary>The order of the parts in a date such as 03/04/2026 (TASK-059). A date with the year first, such as 2026-04-03, is never ambiguous.</summary>
public enum DateOrder
{
    DayFirst,
    MonthFirst,
}

/// <summary>
/// Which columns of a machine's file are the ID, the day, the time and the direction. It is saved for each machine (TBL-47),
/// so that the next file of the same machine needs no matching (UI-28). A column is named by its heading, or "Column 3" if the
/// file has no headings.
/// </summary>
/// <param name="TimeColumn">Null if the day column holds the time too, such as "27/12/2026 08:05:03".</param>
/// <param name="DirectionColumn">Null if the file does not say IN or OUT. It is not used to work out the day.</param>
public sealed record ColumnMap(
    bool HasHeadings, string IdColumn, string DayColumn, string? TimeColumn, string? DirectionColumn, DateOrder Order)
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public string ToJson() => JsonSerializer.Serialize(this, Options);

    /// <summary>The saved map, or null if there is none or it cannot be read.</summary>
    public static ColumnMap? FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<ColumnMap>(json, Options) is { IdColumn.Length: > 0, DayColumn.Length: > 0 } map ? map : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
