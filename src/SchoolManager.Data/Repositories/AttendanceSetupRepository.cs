using System.Globalization;
using Dapper;
using SchoolManager.Application.Attendance;
using SchoolManager.Data.Connection;

namespace SchoolManager.Data.Repositories;

/// <summary>TBL-45 to TBL-48 and TBL-51.</summary>
internal sealed class AttendanceSetupRepository(UnitOfWork unit) : IAttendanceSetup
{
    private const string ShiftColumns = """
        SELECT id, name, start_time, end_time, grace_minutes, half_day_below_minutes, double_tap_minutes,
               weekly_off_days, is_active, updated_at IS NOT NULL AS confirmed, row_version
        FROM shift_group
        """;

    public IReadOnlyList<ShiftRow> Shifts() => Query<ShiftLine>($"{ShiftColumns} ORDER BY name COLLATE NOCASE, id;", null)
        .Select(Make)
        .ToList();

    public long SaveShift(long? id, ShiftDetails details, long by, DateTimeOffset at)
    {
        unit.EnsureOpen();
        var values = new
        {
            id,
            details.Name,
            start = Time(details.Start),
            end = Time(details.End),
            details.GraceMinutes,
            details.HalfDayBelowMinutes,
            details.DoubleTapMinutes,
            off = string.Join(',', details.WeeklyOffDays),
            by,
            at = Text(at),
        };

        if (id is null)
        {
            // A shift the school adds is its own, so it counts as saved once.
            return unit.Connection.ExecuteScalar<long>(
                """
                INSERT INTO shift_group (name, start_time, end_time, grace_minutes, half_day_below_minutes,
                    double_tap_minutes, weekly_off_days, created_at, created_by, updated_at, updated_by)
                VALUES (@Name, @start, @end, @GraceMinutes, @HalfDayBelowMinutes, @DoubleTapMinutes, @off, @at, @by, @at, @by)
                RETURNING id;
                """,
                values,
                unit.Transaction);
        }

        Run(
            """
            UPDATE shift_group SET name = @Name, start_time = @start, end_time = @end, grace_minutes = @GraceMinutes,
                half_day_below_minutes = @HalfDayBelowMinutes, double_tap_minutes = @DoubleTapMinutes,
                weekly_off_days = @off, updated_at = @at, updated_by = @by, row_version = row_version + 1
            WHERE id = @id;
            """,
            values);
        return id.Value;
    }

    public void SetShiftActive(long id, bool active, long by, DateTimeOffset at) => Run(
        "UPDATE shift_group SET is_active = @active, row_version = row_version + 1 WHERE id = @id;",
        new { id, active, by, at = Text(at) });

    public IReadOnlyList<StaffShiftRow> StaffShifts() => Query<(long Id, long StaffId, long ShiftId, string From)>(
            "SELECT id, staff_id, shift_group_id, from_date FROM staff_shift ORDER BY staff_id, from_date;", null)
        .Select(row => new StaffShiftRow(row.Id, row.StaffId, row.ShiftId, Day(row.From)))
        .ToList();

    public void AssignShift(long staffId, long shiftId, DateOnly from, long by, DateTimeOffset at) => Run(
        """
        INSERT INTO staff_shift (staff_id, shift_group_id, from_date, created_at, created_by)
        VALUES (@staffId, @shiftId, @from, @at, @by)
        ON CONFLICT (staff_id, from_date) DO UPDATE SET shift_group_id = excluded.shift_group_id,
            updated_at = excluded.created_at, updated_by = excluded.created_by, row_version = row_version + 1;
        """,
        new { staffId, shiftId, from = Text(from), by, at = Text(at) });

    public ShiftRow? ShiftOn(long staffId, DateOnly day) => Query<ShiftLine>(
            $"""
            {ShiftColumns} WHERE id = (
                SELECT shift_group_id FROM staff_shift
                WHERE staff_id = @staffId AND from_date <= @day ORDER BY from_date DESC LIMIT 1);
            """,
            new { staffId, day = Text(day) })
        .Select(Make)
        .FirstOrDefault();

    public IReadOnlyList<MachineRow> Machines() => Query<(long Id, string Name, string Adapter, string? Ip, long? Port, long Active, string? Sync, long Version)>(
            """
            SELECT id, name, adapter_code, ip_address, port, is_active, last_sync_at, row_version
            FROM attendance_machine ORDER BY name COLLATE NOCASE, id;
            """,
            null)
        .Select(row => new MachineRow(
            row.Id,
            new MachineDetails(row.Name, row.Ip, row.Port is { } port ? (int)port : null),
            row.Adapter,
            row.Active == 1,
            row.Sync is null ? null : DateTimeOffset.Parse(row.Sync, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal),
            row.Version))
        .ToList();

    public long AddMachine(MachineDetails details, long by, DateTimeOffset at)
    {
        unit.EnsureOpen();

        return unit.Connection.ExecuteScalar<long>(
            """
            INSERT INTO attendance_machine (name, ip_address, port, created_at, created_by)
            VALUES (@Name, @IpAddress, @Port, @at, @by) RETURNING id;
            """,
            new { details.Name, details.IpAddress, details.Port, by, at = Text(at) },
            unit.Transaction);
    }

    public void ChangeMachine(long id, MachineDetails details, long by, DateTimeOffset at) => Run(
        """
        UPDATE attendance_machine SET name = @Name, ip_address = @IpAddress, port = @Port,
            updated_at = @at, updated_by = @by, row_version = row_version + 1 WHERE id = @id;
        """,
        new { id, details.Name, details.IpAddress, details.Port, by, at = Text(at) });

    public void SetMachineActive(long id, bool active, long by, DateTimeOffset at) => Run(
        "UPDATE attendance_machine SET is_active = @active, updated_at = @at, updated_by = @by, row_version = row_version + 1 WHERE id = @id;",
        new { id, active, by, at = Text(at) });

    public IReadOnlyList<MachineUserRow> MachineUsers() => Query<(long Id, long MachineId, string MachineUserId, long StaffId, long Version)>(
            "SELECT id, machine_id, machine_user_id, staff_id, row_version FROM machine_user ORDER BY machine_id, machine_user_id;", null)
        .Select(row => new MachineUserRow(row.Id, row.MachineId, row.MachineUserId, row.StaffId, row.Version))
        .ToList();

    public long AddMachineUser(long machineId, string machineUserId, long staffId, long by, DateTimeOffset at)
    {
        unit.EnsureOpen();

        return unit.Connection.ExecuteScalar<long>(
            """
            INSERT INTO machine_user (machine_id, machine_user_id, staff_id, created_at, created_by)
            VALUES (@machineId, @machineUserId, @staffId, @at, @by) RETURNING id;
            """,
            new { machineId, machineUserId, staffId, by, at = Text(at) },
            unit.Transaction);
    }

    public void ChangeMachineUser(long id, long staffId, long by, DateTimeOffset at) => Run(
        "UPDATE machine_user SET staff_id = @staffId, updated_at = @at, updated_by = @by, row_version = row_version + 1 WHERE id = @id;",
        new { id, staffId, by, at = Text(at) });

    public void RemoveMachineUser(long id) => Run("DELETE FROM machine_user WHERE id = @id;", new { id });

    public IReadOnlyList<UnmatchedId> UnmatchedIds() => Query<(long MachineId, string MachineUserId, long Punches)>(
            """
            SELECT p.machine_id, p.machine_user_id, count(*) FROM raw_punches p
            WHERE NOT EXISTS (SELECT 1 FROM machine_user m WHERE m.machine_id = p.machine_id AND m.machine_user_id = p.machine_user_id)
            GROUP BY p.machine_id, p.machine_user_id ORDER BY p.machine_id, p.machine_user_id;
            """,
            null)
        .Select(row => new UnmatchedId(row.MachineId, row.MachineUserId, (int)row.Punches))
        .ToList();

    public IReadOnlyList<LeaveRow> Leaves(long? staffId) => Query<(long Id, long StaffId, string From, string To, long Paid, string Reason, string By, string? Cancelled)>(
            """
            SELECT l.id, l.staff_id, l.from_date, l.to_date, l.is_paid, l.reason, u.display_name, l.cancelled_at
            FROM staff_leave l JOIN app_user u ON u.id = l.approved_by
            WHERE @staffId IS NULL OR l.staff_id = @staffId ORDER BY l.from_date DESC, l.id DESC;
            """,
            new { staffId })
        .Select(row => new LeaveRow(row.Id, row.StaffId, Day(row.From), Day(row.To), row.Paid == 1, row.Reason, row.By, row.Cancelled is not null))
        .ToList();

    public long AddLeave(long staffId, DateOnly from, DateOnly to, bool paid, string reason, long by, DateTimeOffset at)
    {
        unit.EnsureOpen();

        return unit.Connection.ExecuteScalar<long>(
            """
            INSERT INTO staff_leave (staff_id, from_date, to_date, is_paid, reason, approved_by, created_at, created_by)
            VALUES (@staffId, @from, @to, @paid, @reason, @by, @at, @by) RETURNING id;
            """,
            new { staffId, from = Text(from), to = Text(to), paid, reason, by, at = Text(at) },
            unit.Transaction);
    }

    public void CancelLeave(long id, DateTimeOffset at) => Run(
        "UPDATE staff_leave SET cancelled_at = @at WHERE id = @id;", new { id, at = Text(at) });

    public LeaveRow? LeaveOverlapping(long staffId, DateOnly from, DateOnly to) => Leaves(staffId)
        .Where(leave => !leave.IsCancelled && leave.From <= to && leave.To >= from)
        .OrderBy(leave => leave.From)
        .FirstOrDefault();

    private IEnumerable<T> Query<T>(string sql, object? values)
    {
        unit.EnsureOpen();
        return unit.Connection.Query<T>(sql, values, unit.Transaction).ToList();
    }

    private void Run(string sql, object values)
    {
        unit.EnsureOpen();
        unit.Connection.Execute(sql, values, unit.Transaction);
    }

    private static ShiftRow Make(ShiftLine row) => new(
        row.id,
        new ShiftDetails(
            row.name,
            TimeOnly.ParseExact(row.start_time, "HH:mm", CultureInfo.InvariantCulture),
            TimeOnly.ParseExact(row.end_time, "HH:mm", CultureInfo.InvariantCulture),
            (int)row.grace_minutes,
            (int)row.half_day_below_minutes,
            (int)row.double_tap_minutes,
            [.. row.weekly_off_days.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(day => int.Parse(day, CultureInfo.InvariantCulture))]),
        row.is_active == 1,
        row.confirmed == 1,
        row.row_version);

    private static string Time(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);

    private static DateOnly Day(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Text(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Text(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    // Named as the columns are.
    private sealed class ShiftLine
    {
        public long id { get; set; }

        public string name { get; set; } = "";

        public string start_time { get; set; } = "";

        public string end_time { get; set; } = "";

        public long grace_minutes { get; set; }

        public long half_day_below_minutes { get; set; }

        public long double_tap_minutes { get; set; }

        public string weekly_off_days { get; set; } = "";

        public long is_active { get; set; }

        public long confirmed { get; set; }

        public long row_version { get; set; }
    }
}
