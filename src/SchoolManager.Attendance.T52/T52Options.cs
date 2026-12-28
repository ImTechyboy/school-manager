namespace SchoolManager.Attendance.T52;

/// <summary>The time limits of one read (TASK-077). The defaults are the ones in the task; tests use shorter ones.</summary>
public sealed record T52Options
{
    /// <summary>Longest wait for the connection.</summary>
    public TimeSpan Connect { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Longest wait with no new byte.</summary>
    public TimeSpan Idle { get; init; } = TimeSpan.FromSeconds(8);

    /// <summary>The overall limit is this plus <see cref="PerRecord"/> for each record.</summary>
    public TimeSpan OverallBase { get; init; } = TimeSpan.FromSeconds(8);

    public TimeSpan PerRecord { get; init; } = TimeSpan.FromMilliseconds(5);

    public TimeSpan OverallMax { get; init; } = TimeSpan.FromSeconds(120);

    /// <summary>Silence after the count that allows the one fallback request.</summary>
    public TimeSpan FallbackQuiet { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>How long to wait for the closing status after the records.</summary>
    public TimeSpan TrailingGrace { get; init; } = TimeSpan.FromSeconds(1);

    public static T52Options Default { get; } = new();
}
