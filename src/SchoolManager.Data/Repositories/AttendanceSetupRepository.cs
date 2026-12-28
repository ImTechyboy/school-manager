using System.Globalization;
using Dapper;
using SchoolManager.Application.Attendance;
using SchoolManager.Data.Connection;
using SchoolManager.Domain.Attendance;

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

    public IReadOnlyList<MachineRow> Machines() => Query<(long Id, string Name, string Adapter, string? Ip, long? Port, long Active, string? Sync, long Version, long SavedBy)>(
            """
            SELECT id, name, adapter_code, ip_address, port, is_active, last_sync_at, row_version, COALESCE(updated_by, created_by)
            FROM attendance_machine ORDER BY name COLLATE NOCASE, id;
            """,
            null)
        .Select(row => new MachineRow(
            row.Id,
            new MachineDetails(row.Name, row.Ip, row.Port is { } port ? (int)port : null),
            row.Adapter,
            row.Active == 1,
            row.Sync is null ? null : DateTimeOffset.Parse(row.Sync, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal),
            row.Version,
            row.SavedBy))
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
        UPDATE attendance_machine SET name = @Name,
            link_on = CASE WHEN ip_address IS NOT @IpAddress OR port IS NOT @Port THEN 0 ELSE link_on END,
            failed_reads = CASE WHEN ip_address IS NOT @IpAddress OR port IS NOT @Port THEN 0 ELSE failed_reads END,
            ip_address = @IpAddress, port = @Port,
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

    public IReadOnlyList<StaffDayRow> StaffDays(DateOnly from, DateOnly to) => Query<DayLine>(
            """
            SELECT d.id, d.staff_id, d.attendance_date, d.status, d.first_in, d.last_out, d.worked_minutes, d.source, d.review_reason,
                   d.is_final, d.row_version,
                   d.marked_by_principal AS by_principal
            FROM daily_staff_attendance d WHERE d.attendance_date BETWEEN @from AND @to ORDER BY d.attendance_date, d.staff_id;
            """,
            new { from = Text(from), to = Text(to) })
        .Select(row => new StaffDayRow(
            row.id, row.staff_id, Day(row.attendance_date), StatusOf(row.status),
            row.first_in is null ? null : TimeOnly.ParseExact(row.first_in, "HH:mm", CultureInfo.InvariantCulture),
            row.last_out is null ? null : TimeOnly.ParseExact(row.last_out, "HH:mm", CultureInfo.InvariantCulture),
            row.worked_minutes is null ? null : (int)row.worked_minutes,
            Enum.Parse<DaySource>(row.source, ignoreCase: true), row.review_reason, row.is_final == 1, row.row_version, row.by_principal == 1))
        .ToList();

    public IReadOnlyList<StaffPunch> StaffPunches(DateOnly from, DateOnly to) => Query<(long StaffId, string At)>(
            """
            SELECT DISTINCT m.staff_id, p.punched_at FROM raw_punches p
            JOIN machine_user m ON m.machine_id = p.machine_id AND m.machine_user_id = p.machine_user_id
            WHERE substr(p.punched_at, 1, 10) BETWEEN @from AND @to ORDER BY m.staff_id, p.punched_at;
            """,
            new { from = Text(from), to = Text(to) })
        .Select(row => new StaffPunch(
            row.StaffId, Day(row.At[..10]), TimeOnly.ParseExact(row.At[11..19], "HH:mm:ss", CultureInfo.InvariantCulture)))
        .ToList();

    public IReadOnlySet<DateOnly> StaffHolidays(DateOnly from, DateOnly to)
    {
        var days = new HashSet<DateOnly>();

        foreach (var (start, end) in Query<(string From, string To)>(
            "SELECT from_date, to_date FROM holiday WHERE applies_to IN ('BOTH','STAFF') AND from_date <= @to AND to_date >= @from;",
            new { from = Text(from), to = Text(to) }))
        {
            for (var day = DateOnly.Parse(start, CultureInfo.InvariantCulture); day <= DateOnly.Parse(end, CultureInfo.InvariantCulture); day = day.AddDays(1))
            {
                if (day >= from && day <= to)
                {
                    days.Add(day);
                }
            }
        }

        return days;
    }

    public void SaveStaffDay(StaffDayRow day, long by, DateTimeOffset at) => Run(
        """
        INSERT INTO daily_staff_attendance
            (staff_id, attendance_date, status, first_in, last_out, worked_minutes, source, review_reason, is_final, created_at, created_by)
        VALUES (@staffId, @day, @status, @firstIn, @lastOut, @worked, @source, @reason, 0, @at, @by)
        ON CONFLICT (staff_id, attendance_date) DO UPDATE SET
            status = excluded.status, first_in = excluded.first_in, last_out = excluded.last_out, worked_minutes = excluded.worked_minutes,
            source = excluded.source, review_reason = excluded.review_reason, marked_by_principal = 0,
            updated_at = @at, updated_by = @by, row_version = row_version + 1
        WHERE is_final = 0 AND source <> 'MANUAL';
        """,
        new
        {
            staffId = day.StaffId, day = Text(day.Day), status = Names[day.Status], firstIn = day.FirstIn is { } a ? Time(a) : null,
            lastOut = day.LastOut is { } b ? Time(b) : null, worked = day.WorkedMinutes, source = day.Source.ToString().ToUpperInvariant(),
            reason = day.ReviewReason, at = Text(at), by,
        });

    public void FinaliseStaffDay(long id, DayStatus status, DaySource source, long by, DateTimeOffset at) => Run(
        """
        UPDATE daily_staff_attendance SET is_final = 1, status = @status, source = @source, updated_at = @at, updated_by = @by, row_version = row_version + 1
        WHERE id = @id AND review_reason IS NULL;
        """,
        new { id, status = Names[status], source = source.ToString().ToUpperInvariant(), by, at = Text(at) });

    public IReadOnlyList<(DateOnly From, DateOnly To)> AwayRanges(long staffId)
    {
        var rows = Query<(string Action, string? Left, string? Back)>(
            """
            SELECT action, json_extract(new_json, '$.leftOn'), json_extract(new_json, '$.joinedSchool') FROM audit_log
            WHERE entity = 'staff' AND entity_id = @staffId AND action IN ('LEFT', 'BACK') ORDER BY id;
            """,
            new { staffId });
        var ranges = new List<(DateOnly, DateOnly)>();
        DateOnly? open = null;

        foreach (var (action, left, back) in rows)
        {
            if (action == "LEFT" && left is not null)
            {
                open = Day(left).AddDays(1);
            }
            else if (action == "BACK" && back is not null && open is { } from)
            {
                ranges.Add((from, Day(back).AddDays(-1)));
                open = null;
            }
        }

        if (open is { } still)
        {
            ranges.Add((still, DateOnly.MaxValue));
        }

        return ranges;
    }

    public void RemoveOpenStaffDay(long staffId, DateOnly day) => Run(
        "DELETE FROM daily_staff_attendance WHERE staff_id = @staffId AND attendance_date = @day AND is_final = 0 AND source <> 'MANUAL';",
        new { staffId, day = Text(day) });

    public void RemoveOpenStaffDays(long staffId, DateOnly after) => Run(
        "DELETE FROM daily_staff_attendance WHERE staff_id = @staffId AND attendance_date > @after AND is_final = 0 AND source <> 'MANUAL';",
        new { staffId, after = Text(after) });

    public void MarkStaffDay(long staffId, DateOnly day, DayStatus status, long by, DateTimeOffset at) => Run(
        """
        INSERT INTO daily_staff_attendance
            (staff_id, attendance_date, status, source, review_reason, is_final, created_at, created_by, marked_by_principal)
        VALUES (@staffId, @day, @status, 'MANUAL', NULL, 0, @at, @by, COALESCE((SELECT role = 'PRINCIPAL' FROM app_user WHERE id = @by), 0))
        ON CONFLICT (staff_id, attendance_date) DO UPDATE SET
            status = excluded.status, source = 'MANUAL', review_reason = NULL, marked_by_principal = excluded.marked_by_principal,
            updated_at = @at, updated_by = @by, row_version = row_version + 1;
        """,
        new { staffId, day = Text(day), status = Names[status], at = Text(at), by });

    public void NoteStaffDayReview(long staffId, DateOnly day, string? reason) => Run(
        """
        UPDATE daily_staff_attendance SET review_reason = @reason, row_version = row_version + 1
        WHERE staff_id = @staffId AND attendance_date = @day AND is_final = 0 AND source = 'MANUAL';
        """,
        new { staffId, day = Text(day), reason });

    public int? LastRecordCount(long machineId) => Query<long?>(
        "SELECT last_record_count FROM attendance_machine WHERE id = @machineId;", new { machineId }).FirstOrDefault() is { } count ? (int)count : null;

    public void NoteMachineRead(long machineId, bool succeeded, string? error, int? recordCount, DateTimeOffset at, string? warning = null) => Run(
        succeeded
            ? """
              UPDATE attendance_machine SET last_read_ok_at = @at, last_sync_at = @at, last_error = NULL, last_record_count = @recordCount,
                  failed_reads = 0, last_warning = coalesce(@warning, last_warning) WHERE id = @machineId;
              """
            : "UPDATE attendance_machine SET last_error = @error, failed_reads = failed_reads + 1 WHERE id = @machineId;",
        new { machineId, error, recordCount, warning, at = Text(at) });

    public IReadOnlyList<MachineLinkRow> MachineLinks() => Query<LinkLine>(
            """
            SELECT id AS MachineId, machine_number AS MachineNumber, check_minutes AS CheckMinutes, link_on AS LinkOn,
                   last_read_ok_at AS LastReadOkAt, last_error AS LastError, last_record_count AS LastRecordCount,
                   failed_reads AS FailedReads, last_warning AS LastWarning
            FROM attendance_machine ORDER BY id;
            """,
            null)
        .Select(row => new MachineLinkRow(
            row.MachineId, (int)row.MachineNumber, (int)row.CheckMinutes, row.LinkOn == 1,
            row.LastReadOkAt is null ? null : DateTimeOffset.Parse(row.LastReadOkAt, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal),
            row.LastError, row.LastRecordCount is { } count ? (int)count : null, (int)row.FailedReads, row.LastWarning))
        .ToList();

    public void ChangeMachineLink(long id, string adapterCode, int machineNumber, int checkMinutes, long by, DateTimeOffset at) => Run(
        """
        UPDATE attendance_machine SET adapter_code = @adapterCode, machine_number = @machineNumber, check_minutes = @checkMinutes,
            link_on = CASE WHEN @adapterCode = 'REALTIME_T52_LAN' THEN link_on ELSE 0 END,
            updated_at = @at, updated_by = @by, row_version = row_version + 1 WHERE id = @id;
        """,
        new { id, adapterCode, machineNumber, checkMinutes, by, at = Text(at) });

    public void SetMachineLinkOn(long id, bool on, long by, DateTimeOffset at) => Run(
        """
        UPDATE attendance_machine SET link_on = @on, failed_reads = 0, last_warning = NULL, updated_at = @at, updated_by = @by, row_version = row_version + 1
        WHERE id = @id;
        """,
        new { id, on, by, at = Text(at) });

    public IReadOnlyList<BadPunch> BadPunches(DateOnly firstValid, DateTime latest, int limit) => Query<BadLine>(
            """
            SELECT m.name AS Machine, p.machine_user_id AS MachineUserId, p.punched_at AS At,
                   (SELECT s.full_name FROM machine_user u JOIN staff s ON s.id = u.staff_id
                    WHERE u.machine_id = p.machine_id AND u.machine_user_id = p.machine_user_id) AS Staff
            FROM raw_punches p JOIN attendance_machine m ON m.id = p.machine_id
            WHERE p.punched_at < @first OR p.punched_at > @latest
            ORDER BY p.punched_at DESC, p.id DESC LIMIT @limit;
            """,
            new { first = Text(firstValid) + "T00:00:00", latest = latest.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture), limit })
        .Select(row => new BadPunch(row.Machine, row.MachineUserId, DateTime.ParseExact(row.At, "yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture), row.Staff))
        .ToList();

    public string? ColumnMapJson(long machineId) => Query<string?>(
        "SELECT column_map_json FROM attendance_machine WHERE id = @machineId;", new { machineId }).FirstOrDefault();

    public void SaveColumnMap(long machineId, string json, long by, DateTimeOffset at) => Run(
        "UPDATE attendance_machine SET column_map_json = @json, updated_at = @at, updated_by = @by, row_version = row_version + 1 WHERE id = @machineId;",
        new { machineId, json, at = Text(at), by });

    public IReadOnlySet<(string MachineUserId, DateTime At)> StoredPunches(long machineId, DateTime from, DateTime to) => Query<(string Id, string At)>(
        "SELECT machine_user_id, punched_at FROM raw_punches WHERE machine_id = @machineId AND punched_at BETWEEN @from AND @to;",
        new { machineId, from = Stamp(from), to = Stamp(to) })
        .Select(row => (row.Id, DateTime.ParseExact(row.At, "yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture)))
        .ToHashSet();

    public bool WasImported(string sha256) => Query<long>(
        "SELECT COUNT(*) FROM import_batch WHERE kind = 'PUNCHES' AND file_sha256 = @sha256;", new { sha256 }).Single() > 0;

    public PunchesAdded AddPunches(long machineId, string fileName, string sha256, IReadOnlyList<FilePunch> punches, long by, DateTimeOffset at, string source = "FILE")
    {
        unit.EnsureOpen();
        var batch = unit.Connection.ExecuteScalar<long>(
            """
            INSERT INTO import_batch (kind, file_name, file_sha256, rows_total, rows_added, rows_skipped, created_at, created_by)
            VALUES ('PUNCHES', @fileName, @sha256, @total, 0, @total, @at, @by) RETURNING id;
            """,
            new { fileName, sha256, total = punches.Count, at = Text(at), by },
            unit.Transaction);
        var added = unit.Connection.Execute(
            """
            INSERT OR IGNORE INTO raw_punches (machine_id, machine_user_id, punched_at, direction, source, import_batch_id, created_at, created_by, machine_flags)
            VALUES (@machineId, @id, @stamp, @direction, @source, @batch, @at, @by, @flags);
            """,
            punches.Select(punch => new
            {
                machineId, id = punch.MachineUserId, stamp = Stamp(punch.At), direction = punch.Direction, source, flags = punch.Flags, batch, at = Text(at), by,
            }),
            unit.Transaction);
        unit.Connection.Execute(
            "UPDATE import_batch SET rows_added = @added, rows_skipped = @skipped WHERE id = @batch;",
            new { added, skipped = punches.Count - added, batch },
            unit.Transaction);

        return new PunchesAdded(batch, added, punches.Count - added);
    }

    private static string Stamp(DateTime at) => at.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);

    public bool PayrollIsFinal(DateOnly day) => unit.Connection.ExecuteScalar<long>(
        "SELECT COUNT(*) FROM payroll_run WHERE month = @month AND status = 'FINAL';",
        new { month = day.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture) },
        unit.Transaction) > 0;

    private static readonly Dictionary<DayStatus, string> Names = new()
    {
        [DayStatus.Present] = "PRESENT",
        [DayStatus.Late] = "LATE",
        [DayStatus.HalfDay] = "HALF_DAY",
        [DayStatus.Absent] = "ABSENT",
        [DayStatus.PaidLeave] = "PAID_LEAVE",
        [DayStatus.UnpaidLeave] = "UNPAID_LEAVE",
        [DayStatus.Holiday] = "HOLIDAY",
        [DayStatus.WeeklyOff] = "WEEKLY_OFF",
    };

    private static DayStatus StatusOf(string text) => Names.First(pair => pair.Value == text).Key;

    // Named as the columns are.
    private sealed class LinkLine
    {
        public long MachineId { get; set; }

        public long MachineNumber { get; set; }

        public long CheckMinutes { get; set; }

        public long LinkOn { get; set; }

        public string? LastReadOkAt { get; set; }

        public string? LastError { get; set; }

        public long? LastRecordCount { get; set; }

        public long FailedReads { get; set; }

        public string? LastWarning { get; set; }
    }

    private sealed class BadLine
    {
        public string Machine { get; set; } = string.Empty;

        public string MachineUserId { get; set; } = string.Empty;

        public string At { get; set; } = string.Empty;

        public string? Staff { get; set; }
    }

    private sealed class DayLine
    {
        public long id { get; set; }

        public long staff_id { get; set; }

        public string attendance_date { get; set; } = "";

        public string status { get; set; } = "";

        public string? first_in { get; set; }

        public string? last_out { get; set; }

        public long? worked_minutes { get; set; }

        public string source { get; set; } = "";

        public string? review_reason { get; set; }

        public long is_final { get; set; }

        public long row_version { get; set; }

        public long by_principal { get; set; }
    }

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
