namespace SchoolManager.Attendance.Contracts;

/// <summary>One punch as the machine stores it. Time is the machine's own clock (no time zone). The flag is kept as it came and is not used.</summary>
public sealed record MachineRecord(DateTime Time, string EnrollNumber, string Flag);
