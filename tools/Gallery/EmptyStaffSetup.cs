using SchoolManager.Application.Attendance;
using SchoolManager.Application.Payroll;

namespace SchoolManager.Gallery;

/// <summary>Staff, shifts and machines for checks that only look at a screen: none yet, and nothing is saved.</summary>
internal sealed class EmptyStaffSetup : IStaff, IAttendanceSetup
{
    public IReadOnlyList<StaffRow> List() => [];

    public StaffRow? Get(long id) => null;

    public StaffBank Bank(long id) => new(null, null, null, null, null, null);

    public long Add(string staffNo, StaffDetails details, StaffBank bank, long by, DateTimeOffset at) => throw new NotSupportedException();

    public void Change(long id, StaffDetails details, StaffBank? bank, long by, DateTimeOffset at) => throw new NotSupportedException();

    public void SetLeft(long id, DateOnly leftOn, long by, DateTimeOffset at) => throw new NotSupportedException();

    public void Rejoin(long id, DateOnly joinedOn, long by, DateTimeOffset at) => throw new NotSupportedException();

    public IReadOnlyList<LoginChoice> Logins() => [];

    public IReadOnlyList<ShiftRow> Shifts() => [];

    public long SaveShift(long? id, ShiftDetails details, long by, DateTimeOffset at) => throw new NotSupportedException();

    public void SetShiftActive(long id, bool active, long by, DateTimeOffset at) => throw new NotSupportedException();

    public IReadOnlyList<StaffShiftRow> StaffShifts() => [];

    public void AssignShift(long staffId, long shiftId, DateOnly from, long by, DateTimeOffset at) => throw new NotSupportedException();

    public ShiftRow? ShiftOn(long staffId, DateOnly day) => null;

    public IReadOnlyList<MachineRow> Machines() => [];

    public long AddMachine(MachineDetails details, long by, DateTimeOffset at) => throw new NotSupportedException();

    public void ChangeMachine(long id, MachineDetails details, long by, DateTimeOffset at) => throw new NotSupportedException();

    public void SetMachineActive(long id, bool active, long by, DateTimeOffset at) => throw new NotSupportedException();

    public IReadOnlyList<MachineUserRow> MachineUsers() => [];

    public long AddMachineUser(long machineId, string machineUserId, long staffId, long by, DateTimeOffset at) => throw new NotSupportedException();

    public void ChangeMachineUser(long id, long staffId, long by, DateTimeOffset at) => throw new NotSupportedException();

    public void RemoveMachineUser(long id) => throw new NotSupportedException();

    public IReadOnlyList<UnmatchedId> UnmatchedIds() => [];

    public IReadOnlyList<LeaveRow> Leaves(long? staffId) => [];

    public long AddLeave(long staffId, DateOnly from, DateOnly to, bool paid, string reason, long by, DateTimeOffset at) => throw new NotSupportedException();

    public void CancelLeave(long id, DateTimeOffset at) => throw new NotSupportedException();

    public LeaveRow? LeaveOverlapping(long staffId, DateOnly from, DateOnly to) => null;

    public IReadOnlyList<StaffDayRow> StaffDays(DateOnly from, DateOnly to) => [];

    public IReadOnlyList<StaffPunch> StaffPunches(DateOnly from, DateOnly to) => [];

    public IReadOnlySet<DateOnly> StaffHolidays(DateOnly from, DateOnly to) => new HashSet<DateOnly>();

    public void SaveStaffDay(StaffDayRow day, long by, DateTimeOffset at)
    {
    }

    public void FinaliseStaffDay(long id, SchoolManager.Domain.Attendance.DayStatus status, SchoolManager.Domain.Attendance.DaySource source, long by, DateTimeOffset at) => throw new NotSupportedException();

    public IReadOnlyList<(DateOnly From, DateOnly To)> AwayRanges(long staffId) => [];

    public void RemoveOpenStaffDay(long staffId, DateOnly day)
    {
    }

    public void RemoveOpenStaffDays(long staffId, DateOnly after)
    {
    }

    public void NoteStaffDayReview(long staffId, DateOnly day, string? reason)
    {
    }

    public void MarkStaffDay(long staffId, DateOnly day, SchoolManager.Domain.Attendance.DayStatus status, long by, DateTimeOffset at) => throw new NotSupportedException();

    public bool PayrollIsFinal(DateOnly day) => false;

    public string? ColumnMapJson(long machineId) => null;

    public void SaveColumnMap(long machineId, string json, long by, DateTimeOffset at) => throw new NotSupportedException();

    public IReadOnlySet<(string MachineUserId, DateTime At)> StoredPunches(long machineId, DateTime from, DateTime to) => new HashSet<(string, DateTime)>();

    public PunchesAdded AddPunches(long machineId, string fileName, string sha256, IReadOnlyList<FilePunch> punches, long by, DateTimeOffset at, string source = "FILE") => throw new NotSupportedException();

    public int? LastRecordCount(long machineId) => null;

    public void NoteMachineRead(long machineId, bool succeeded, string? error, int? recordCount, DateTimeOffset at, string? warning = null)
    {
    }

    public IReadOnlyList<MachineLinkRow> MachineLinks() => [];

    public void ChangeMachineLink(long id, string adapterCode, int machineNumber, int checkMinutes, long by, DateTimeOffset at) => throw new NotSupportedException();

    public void SetMachineLinkOn(long id, bool on, long by, DateTimeOffset at) => throw new NotSupportedException();

    public IReadOnlyList<BadPunch> BadPunches(DateOnly firstValid, DateTime latest, int limit) => [];

    public bool WasImported(string sha256) => false;
}
