using System.Globalization;
using Dapper;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Payroll;
using SchoolManager.Data.Backup;
using SchoolManager.Data.Connection;

namespace SchoolManager.Data.Repositories;

/// <summary>TBL-67 to TBL-69. A salary line is never changed after it is saved: a salary on the same day is replaced as a whole.</summary>
internal sealed class SalaryRepository(UnitOfWork unit) : ISalaries
{
    private const string Select = """
        SELECT id, name, kind, calculation, reduces_with_absence AS Reduces, is_basic AS Basic, is_active AS Active, row_version AS Version
        FROM salary_component
        """;

    public IReadOnlyList<SalaryPart> Parts()
    {
        unit.EnsureOpen();

        return unit.Connection
            .Query<PartRow>($"{Select} ORDER BY sort_order, id;", transaction: unit.Transaction)
            .Select(Make)
            .ToList();
    }

    public SalaryPart? Part(long id)
    {
        unit.EnsureOpen();

        return unit.Connection
            .Query<PartRow>($"{Select} WHERE id = @id;", new { id }, unit.Transaction)
            .Select(Make)
            .FirstOrDefault();
    }

    public long AddPart(SalaryPartInput part, long by, DateTimeOffset at)
    {
        unit.EnsureOpen();

        return unit.Connection.ExecuteScalar<long>(
            """
            INSERT INTO salary_component
                (name, kind, calculation, reduces_with_absence, is_basic, sort_order, created_at, created_by)
            VALUES
                (@Name, @kind, @calculation, @reduces, @basic,
                 COALESCE((SELECT MAX(sort_order) FROM salary_component), 0) + 1, @at, @by)
            RETURNING id;
            """,
            new
            {
                part.Name,
                kind = Kind(part.Kind),
                calculation = part.PercentOfBasic ? "PERCENT_OF_BASIC" : "FIXED",
                reduces = part.ReducesWithAbsence ? 1 : 0,
                basic = part.IsBasic ? 1 : 0,
                at = At(at),
                by,
            },
            unit.Transaction);
    }

    public void ChangePart(long id, SalaryPartInput part, long by, DateTimeOffset at)
    {
        unit.EnsureOpen();

        unit.Connection.Execute(
            """
            UPDATE salary_component SET name = @Name, kind = @kind, calculation = @calculation, reduces_with_absence = @reduces,
                updated_at = @at, updated_by = @by, row_version = row_version + 1
            WHERE id = @id;
            """,
            new
            {
                id,
                part.Name,
                kind = Kind(part.Kind),
                calculation = part.PercentOfBasic ? "PERCENT_OF_BASIC" : "FIXED",
                reduces = part.ReducesWithAbsence ? 1 : 0,
                at = At(at),
                by,
            },
            unit.Transaction);
    }

    public void SetPartActive(long id, bool active, long by, DateTimeOffset at)
    {
        unit.EnsureOpen();

        unit.Connection.Execute(
            "UPDATE salary_component SET is_active = @active, updated_at = @at, updated_by = @by, row_version = row_version + 1 WHERE id = @id;",
            new { id, active = active ? 1 : 0, at = At(at), by },
            unit.Transaction);
    }

    public bool PartUsed(long id)
    {
        unit.EnsureOpen();

        return unit.Connection.ExecuteScalar<long>(
            "SELECT count(*) FROM staff_salary_line WHERE component_id = @id;", new { id }, unit.Transaction) > 0;
    }

    public IReadOnlyList<StaffSalary> SalariesOf(long staffId)
    {
        unit.EnsureOpen();
        var salaries = unit.Connection
            .Query<SalaryRow>(
                "SELECT id, from_date AS FromDate, row_version AS Version FROM staff_salary WHERE staff_id = @staffId ORDER BY from_date DESC;",
                new { staffId },
                unit.Transaction)
            .ToList();
        var lines = unit.Connection
            .Query<LineRow>(
                """
                SELECT l.staff_salary_id AS SalaryId, l.component_id AS PartId, l.amount_paise AS AmountPaise, l.percent_bp AS PercentBp
                FROM staff_salary_line l
                JOIN staff_salary s ON s.id = l.staff_salary_id
                JOIN salary_component c ON c.id = l.component_id
                WHERE s.staff_id = @staffId
                ORDER BY c.sort_order, c.id;
                """,
                new { staffId },
                unit.Transaction)
            .ToLookup(line => line.SalaryId);

        return [.. salaries.Select(one => new StaffSalary(
            one.Id,
            staffId,
            DateOnly.ParseExact(one.FromDate, "yyyy-MM-dd", CultureInfo.InvariantCulture),
            [.. lines[one.Id].Select(line => new SalaryLine(line.PartId, line.AmountPaise, line.PercentBp is { } bp ? (int)bp : null))],
            one.Version))];
    }

    public long? SalaryOn(long staffId, DateOnly from)
    {
        unit.EnsureOpen();

        return unit.Connection.ExecuteScalar<long?>(
            "SELECT id FROM staff_salary WHERE staff_id = @staffId AND from_date = @day;",
            new { staffId, day = Day(from) },
            unit.Transaction);
    }

    public long Save(long staffId, DateOnly from, IReadOnlyList<SalaryLine> lines, long by, DateTimeOffset at)
    {
        unit.EnsureOpen();
        var id = SalaryOn(staffId, from);

        if (id is null)
        {
            id = unit.Connection.ExecuteScalar<long>(
                "INSERT INTO staff_salary (staff_id, from_date, created_at, created_by) VALUES (@staffId, @day, @at, @by) RETURNING id;",
                new { staffId, day = Day(from), at = At(at), by },
                unit.Transaction);
        }
        else
        {
            unit.Connection.Execute(
                "UPDATE staff_salary SET updated_at = @at, updated_by = @by, row_version = row_version + 1 WHERE id = @id;",
                new { id, at = At(at), by },
                unit.Transaction);
            unit.Connection.Execute("DELETE FROM staff_salary_line WHERE staff_salary_id = @id;", new { id }, unit.Transaction);
        }

        foreach (var line in lines)
        {
            unit.Connection.Execute(
                "INSERT INTO staff_salary_line (staff_salary_id, component_id, amount_paise, percent_bp) VALUES (@id, @PartId, @AmountPaise, @PercentBp);",
                new { id, line.PartId, line.AmountPaise, line.PercentBp },
                unit.Transaction);
        }

        return id.Value;
    }

    // ---- Advances (TBL-70) ----

    private const string AdvanceSelect = """
        SELECT a.id, a.staff_id AS StaffId, a.advance_date AS Day, a.amount_paise AS Amount, a.monthly_recovery_paise AS Monthly,
            a.mode, a.note, a.cancelled_at AS CancelledAt, a.cancel_reason AS Reason
        FROM staff_advance a
        """;

    public IReadOnlyList<StaffAdvance> AdvancesOf(long staffId)
    {
        unit.EnsureOpen();

        return unit.Connection
            .Query<AdvanceRow>($"{AdvanceSelect} WHERE a.staff_id = @staffId ORDER BY a.advance_date DESC, a.id DESC;", new { staffId }, unit.Transaction)
            .Select(MakeAdvance)
            .ToList();
    }

    public StaffAdvance? Advance(long id)
    {
        unit.EnsureOpen();

        return unit.Connection
            .Query<AdvanceRow>($"{AdvanceSelect} WHERE a.id = @id;", new { id }, unit.Transaction)
            .Select(MakeAdvance)
            .FirstOrDefault();
    }

    public long AddAdvance(NewAdvance advance, long by, DateTimeOffset at)
    {
        unit.EnsureOpen();

        return unit.Connection.ExecuteScalar<long>(
            """
            INSERT INTO staff_advance
                (staff_id, advance_date, amount_paise, monthly_recovery_paise, mode, note, approved_by, created_at, created_by)
            VALUES (@StaffId, @day, @AmountPaise, @MonthlyRecoveryPaise, @mode, @Note, @by, @at, @by)
            RETURNING id;
            """,
            new { advance.StaffId, day = Day(advance.Date), advance.AmountPaise, advance.MonthlyRecoveryPaise, mode = ModeCode(advance.Mode), advance.Note, by, at = At(at) },
            unit.Transaction);
    }

    public void CancelAdvance(long id, string reason, long by, DateTimeOffset at)
    {
        unit.EnsureOpen();
        unit.Connection.Execute(
            "UPDATE staff_advance SET cancelled_at = @at, cancel_reason = @reason WHERE id = @id AND cancelled_at IS NULL;",
            new { id, reason, at = At(at) },
            unit.Transaction);
    }

    // The same test as the daily book's: no new cash on or before the day of the latest count (DEC-96).
    public bool CashClosedFrom(DateOnly day)
    {
        unit.EnsureOpen();

        return unit.Connection.ExecuteScalar<long>(
            "SELECT EXISTS (SELECT 1 FROM cash_day WHERE business_date >= @on AND reopened_at IS NULL);",
            new { on = Day(day) },
            unit.Transaction) == 1;
    }

    public bool ClockWrong(DateTimeOffset now)
    {
        unit.EnsureOpen();

        return StartupCheck.IsClockWrong(DailyData.LastRecordAt(unit), now);
    }

    private static string ModeCode(PaymentMode mode) => mode switch
    {
        PaymentMode.Cash => "CASH",
        PaymentMode.Upi => "UPI",
        PaymentMode.Cheque => "CHEQUE",
        PaymentMode.Bank => "BANK",
        _ => throw new ArgumentOutOfRangeException(nameof(mode)),
    };

    // What final payslips have taken back (TBL-73). Drafts do not count.
    private long RecoveredOf(long advanceId) => unit.Connection.ExecuteScalar<long>(
        """
        SELECT ifnull(sum(l.amount_paise), 0) FROM payslip_line l
        JOIN payslip p ON p.id = l.payslip_id JOIN payroll_run r ON r.id = p.payroll_run_id
        WHERE l.advance_id = @advanceId AND r.status = 'FINAL';
        """,
        new { advanceId },
        unit.Transaction);

    private StaffAdvance MakeAdvance(AdvanceRow row) => new(
        row.Id, row.StaffId, DateOnly.ParseExact(row.Day, "yyyy-MM-dd", CultureInfo.InvariantCulture), row.Amount, row.Monthly,
        row.Mode switch { "UPI" => PaymentMode.Upi, "CHEQUE" => PaymentMode.Cheque, "BANK" => PaymentMode.Bank, _ => PaymentMode.Cash },
        row.Note, row.CancelledAt is not null, row.Reason, RecoveredOf(row.Id));

    private sealed record AdvanceRow(
        long Id, long StaffId, string Day, long Amount, long Monthly, string Mode, string? Note, string? CancelledAt, string? Reason);

    private static string Kind(SalaryKind kind) => kind == SalaryKind.Earning ? "EARNING" : "DEDUCTION";

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string At(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static SalaryPart Make(PartRow row) => new(
        row.Id, row.Name, row.Kind == "DEDUCTION" ? SalaryKind.Deduction : SalaryKind.Earning, row.Calculation == "PERCENT_OF_BASIC",
        row.Reduces != 0, row.Basic != 0, row.Active != 0, row.Version);

    private sealed record PartRow(long Id, string Name, string Kind, string Calculation, long Reduces, long Basic, long Active, long Version);

    private sealed record SalaryRow(long Id, string FromDate, long Version);

    private sealed record LineRow(long SalaryId, long PartId, long? AmountPaise, long? PercentBp);
}
