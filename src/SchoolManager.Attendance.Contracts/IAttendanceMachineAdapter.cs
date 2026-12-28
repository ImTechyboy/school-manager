namespace SchoolManager.Attendance.Contracts;

/// <summary>The one socket every attendance machine uses (DEC-06, DEC-124). Reading only. No screens, no database.</summary>
public interface IAttendanceMachineAdapter
{
    /// <summary>Reads every punch stored on the machine. On any problem the result holds a plain message and no records.</summary>
    Task<MachineReadResult> ReadRecordsAsync(CancellationToken cancellationToken = default);

    /// <summary>Proves the link works without reading the log.</summary>
    Task<MachineTestResult> TestConnectionAsync(CancellationToken cancellationToken = default);
}

/// <summary>The answer of a read. A message is plain words, never a stack trace and never an address.</summary>
public sealed record MachineReadResult(bool Succeeded, IReadOnlyList<MachineRecord> Records, string Message)
{
    public static MachineReadResult Success(IReadOnlyList<MachineRecord> records) => new(true, records, string.Empty);

    public static MachineReadResult Failure(string message) => new(false, [], message);
}

/// <summary>The answer of a connection test.</summary>
public sealed record MachineTestResult(bool Succeeded, string Message)
{
    public static MachineTestResult Success() => new(true, "The machine answered.");

    public static MachineTestResult Failure(string message) => new(false, message);
}
