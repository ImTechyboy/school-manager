using SchoolManager.Domain.Attendance;

namespace SchoolManager.Application.Attendance;

/// <summary>What is typed for a shift (TBL-45). Shifts cannot pass midnight (N-10).</summary>
/// <param name="WeeklyOffDays">1 is Monday, 7 is Sunday.</param>
public sealed record ShiftDetails(
    string Name,
    TimeOnly Start,
    TimeOnly End,
    int GraceMinutes,
    int HalfDayBelowMinutes,
    int DoubleTapMinutes,
    IReadOnlyList<int> WeeklyOffDays);

/// <param name="IsConfirmed">False until the school has saved it once (DEC-30). It is not used before.</param>
public sealed record ShiftRow(long Id, ShiftDetails Details, bool IsActive, bool IsConfirmed, long Version)
{
    public string Name => Details.Name;
}

/// <summary>A staff member follows this shift from this day, until a later row says otherwise (TBL-46).</summary>
public sealed record StaffShiftRow(long Id, long StaffId, long ShiftId, DateOnly FromDate);

/// <summary>What is typed for a machine (TBL-47).</summary>
public sealed record MachineDetails(string Name, string? IpAddress, int? Port);

public sealed record MachineRow(
    long Id, MachineDetails Details, string AdapterCode, bool IsActive, DateTimeOffset? LastSyncAt, long Version, long? SavedBy = null)
{
    public string Name => Details.Name;
}

/// <summary>The direct link of one machine: how it is read, whether the timer reads it, and what the last reads said (TBL-47).</summary>
public sealed record MachineLinkRow(
    long MachineId, int MachineNumber, int CheckMinutes, bool LinkOn, DateTimeOffset? LastReadOkAt, string? LastError, int? LastRecordCount,
    int FailedReads, string? LastWarning);

/// <summary>One punch with a bad date, for the Review list on UI-27.</summary>
public sealed record BadPunch(string Machine, string MachineUserId, DateTime At, string? Staff);

/// <summary>A Machine User ID on one machine, matched to a staff member (TBL-48).</summary>
public sealed record MachineUserRow(long Id, long MachineId, string MachineUserId, long StaffId, long Version);

/// <summary>An ID that has punched but is not matched yet.</summary>
public sealed record UnmatchedId(long MachineId, string MachineUserId, int Punches);

/// <summary>One approved leave (TBL-51).</summary>
public sealed record LeaveRow(
    long Id, long StaffId, DateOnly From, DateOnly To, bool IsPaid, string Reason, string ApprovedBy, bool IsCancelled);

/// <summary>One worked-out or hand-marked day of one staff member (TBL-50).</summary>
/// <param name="ByPrincipal">The day was last marked by hand by a Principal. Only that mark approves a late first punch (TASK-086).</param>
public sealed record StaffDayRow(
    long Id, long StaffId, DateOnly Day, DayStatus Status, TimeOnly? FirstIn, TimeOnly? LastOut, int? WorkedMinutes,
    DaySource Source, string? ReviewReason, bool IsFinal, long Version, bool ByPrincipal = false);

/// <summary>One punch of a Machine User ID that is matched to a staff member (TBL-49 and TBL-48). The time is as the machine gave it.</summary>
public sealed record StaffPunch(long StaffId, DateOnly Day, TimeOnly Time);

/// <summary>Shifts, machines and leave (TBL-45 to TBL-48 and TBL-51), inside one transaction.</summary>
public interface IAttendanceSetup
{
    IReadOnlyList<ShiftRow> Shifts();

    /// <summary>Saves a new shift (id null) or changes one. Either way the shift is confirmed from now on.</summary>
    long SaveShift(long? id, ShiftDetails details, long by, DateTimeOffset at);

    void SetShiftActive(long id, bool active, long by, DateTimeOffset at);

    IReadOnlyList<StaffShiftRow> StaffShifts();

    /// <summary>Puts a staff member on a shift from a day. A row for the same day is replaced.</summary>
    void AssignShift(long staffId, long shiftId, DateOnly from, long by, DateTimeOffset at);

    /// <summary>The shift a staff member follows on a day, or null if they have none yet.</summary>
    ShiftRow? ShiftOn(long staffId, DateOnly day);

    IReadOnlyList<MachineRow> Machines();

    long AddMachine(MachineDetails details, long by, DateTimeOffset at);

    void ChangeMachine(long id, MachineDetails details, long by, DateTimeOffset at);

    void SetMachineActive(long id, bool active, long by, DateTimeOffset at);

    IReadOnlyList<MachineUserRow> MachineUsers();

    long AddMachineUser(long machineId, string machineUserId, long staffId, long by, DateTimeOffset at);

    void ChangeMachineUser(long id, long staffId, long by, DateTimeOffset at);

    void RemoveMachineUser(long id);

    IReadOnlyList<UnmatchedId> UnmatchedIds();

    IReadOnlyList<LeaveRow> Leaves(long? staffId);

    long AddLeave(long staffId, DateOnly from, DateOnly to, bool paid, string reason, long by, DateTimeOffset at);

    void CancelLeave(long id, DateTimeOffset at);

    /// <summary>A leave that is not cancelled and covers a day between the two.</summary>
    LeaveRow? LeaveOverlapping(long staffId, DateOnly from, DateOnly to);

    /// <summary>The days saved between two days, both included (TBL-50).</summary>
    IReadOnlyList<StaffDayRow> StaffDays(DateOnly from, DateOnly to);

    /// <summary>The punches of matched Machine User IDs between two days, both included. Punches that are not matched are not given.</summary>
    IReadOnlyList<StaffPunch> StaffPunches(DateOnly from, DateOnly to);

    /// <summary>The days a holiday for staff covers, between two days, both included.</summary>
    IReadOnlySet<DateOnly> StaffHolidays(DateOnly from, DateOnly to);

    /// <summary>Saves a worked-out day. A new day is added. A day that is there is replaced, but never one that is final or marked by hand.</summary>
    void SaveStaffDay(StaffDayRow day, long by, DateTimeOffset at);

    /// <summary>Makes a day final with this status and source, which are written into the row. Only a day without a review reason can be.</summary>
    void FinaliseStaffDay(long id, DayStatus status, DaySource source, long by, DateTimeOffset at);

    /// <summary>
    /// The days when a staff member was not at the school, from the history of leaving and coming back (DEC-112): each from the day
    /// after they left to the day before they came back, or to the end of time if they have not come back.
    /// </summary>
    IReadOnlyList<(DateOnly From, DateOnly To)> AwayRanges(long staffId);

    /// <summary>Removes the worked-out days after a day, except final days and days marked by hand. Used when someone is marked as left.</summary>
    void RemoveOpenStaffDays(long staffId, DateOnly after);

    /// <summary>Removes the worked-out row of one day, unless it is final or marked by hand.</summary>
    void RemoveOpenStaffDay(long staffId, DateOnly day);

    /// <summary>Marks a day by hand (source MANUAL): a new day is added, and a day that is there takes the status and has no review reason any more. A final day stays final. The caller decides whether it may.</summary>
    void MarkStaffDay(long staffId, DateOnly day, DayStatus status, long by, DateTimeOffset at);

    /// <summary>Sets or clears the review reason of a day marked by hand that is not final. The mark itself stays as it is (TASK-086).</summary>
    void NoteStaffDayReview(long staffId, DateOnly day, string? reason);

    /// <summary>Whether the payroll of the month this day is in is final (TBL-52). After that its days cannot change.</summary>
    bool PayrollIsFinal(DateOnly day);

    /// <summary>The column map saved for a machine (TBL-47), as it was saved, or null.</summary>
    string? ColumnMapJson(long machineId);

    void SaveColumnMap(long machineId, string json, long by, DateTimeOffset at);

    /// <summary>The punches of one machine already saved between two moments, both included.</summary>
    IReadOnlySet<(string MachineUserId, DateTime At)> StoredPunches(long machineId, DateTime from, DateTime to);

    /// <summary>Saves the punches of a file under a new import batch (TBL-10). A punch that is saved already is skipped.</summary>
    PunchesAdded AddPunches(long machineId, string fileName, string sha256, IReadOnlyList<FilePunch> punches, long by, DateTimeOffset at, string source = "FILE");

    /// <summary>Writes what the last read of a machine's link did: when it worked, or why it did not, and how many records the machine held (TASK-078).</summary>
    /// <summary>The number of records the last good read found on a machine, or null if there was none yet.</summary>
    int? LastRecordCount(long machineId);

    /// <summary>
    /// Writes what a read did. A good read clears the error and the count of failed reads in a row; a failed one adds to it. The
    /// warning is a drop in the record count, or null.
    /// </summary>
    void NoteMachineRead(long machineId, bool succeeded, string? error, int? recordCount, DateTimeOffset at, string? warning = null);

    /// <summary>The link settings and the last result of every machine (TBL-47, TASK-078 part 2).</summary>
    IReadOnlyList<MachineLinkRow> MachineLinks();

    /// <summary>Changes the type, the number and the minutes. A machine that is no longer read over the network is switched off.</summary>
    void ChangeMachineLink(long id, string adapterCode, int machineNumber, int checkMinutes, long by, DateTimeOffset at);

    void SetMachineLinkOn(long id, bool on, long by, DateTimeOffset at);

    /// <summary>Punches before the first valid day or later than <paramref name="latest"/>, newest first, at most <paramref name="limit"/>.</summary>
    IReadOnlyList<BadPunch> BadPunches(DateOnly firstValid, DateTime latest, int limit);

    /// <summary>Whether a file with these exact contents was imported before.</summary>
    bool WasImported(string sha256);
}

/// <summary>What saving a file added.</summary>
public sealed record PunchesAdded(long BatchId, int Added, int Skipped);
