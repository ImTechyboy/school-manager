namespace SchoolManager.Application.Common;

/// <summary>Where time comes from, so that tests can choose the date.</summary>
public interface IClock
{
    DateTimeOffset UtcNow { get; }

    /// <summary>The PC's local date.</summary>
    DateOnly Today { get; }
}

public sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;

    public DateOnly Today => DateOnly.FromDateTime(DateTime.Now);
}
