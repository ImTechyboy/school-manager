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
public sealed record MachineTestResult(bool Succeeded, string Message, DateTime? MachineTime = null)
{
    public static MachineTestResult Success() => new(true, "The machine answered.");

    /// <summary>The machine answered and gave its own time (TASK-082).</summary>
    public static MachineTestResult Success(DateTime? machineTime, string message = "The machine answered.") => new(true, message, machineTime);

    public static MachineTestResult Failure(string message) => new(false, message);
}

/// <summary>The machine's own clock (TASK-082, DEC-129). Apart from the reading interface: reading never sets anything.</summary>
public interface IMachineClock
{
    /// <summary>Reads the machine's time. It changes nothing.</summary>
    Task<MachineClockResult> ReadClockAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets the machine's clock to the time that <paramref name="pcNow"/> gives, the PC time to the second, taken just before it is sent.
    /// The only input is a time. The machine is always started again, also after an error.
    /// </summary>
    Task<MachineClockFixResult> FixClockAsync(Func<DateTime> pcNow, CancellationToken cancellationToken = default);
}

/// <summary>The machine's time, without a time zone, or a plain message.</summary>
public sealed record MachineClockResult(bool Succeeded, DateTime? Time, string Message)
{
    public static MachineClockResult Success(DateTime time) => new(true, time, string.Empty);

    public static MachineClockResult Failure(string message) => new(false, null, message);
}

/// <summary>What setting the clock did. <see cref="Resumed"/> says whether the machine takes punches again.</summary>
public sealed record MachineClockFixResult(bool Succeeded, DateTime? MachineTime, DateTime? PcTime, bool Resumed, string Message);
