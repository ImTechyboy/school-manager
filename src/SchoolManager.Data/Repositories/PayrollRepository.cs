using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Dapper;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using SchoolManager.Data.Backup;
using SchoolManager.Data.Connection;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Attendance;
using SchoolManager.Domain.Payroll;
using SchoolManager.Domain.Time;
using DomainPart = SchoolManager.Domain.Payroll.SalaryPart;

namespace SchoolManager.Data.Repositories;

/// <summary>
/// Payroll runs, payslips and their lines (RULE-39, TBL-71 to TBL-73). Each method is one transaction. A final run is never
/// changed again: nothing here writes to its amounts, and the payment of a payslip only fills in how and when it was paid.
/// </summary>
public sealed partial class PayrollRepository(DbConnectionFactory connections, IClock clock) : IPayrollStore
{
    private const string Dates = "yyyy-MM-dd";

    private static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() } };

    private readonly UnitOfWorkFactory _work = new(connections, clock);

    private static readonly Dictionary<string, DayStatus> Statuses = new()
    {
        ["PRESENT"] = DayStatus.Present,
        ["LATE"] = DayStatus.Late,
        ["HALF_DAY"] = DayStatus.HalfDay,
        ["ABSENT"] = DayStatus.Absent,
        ["PAID_LEAVE"] = DayStatus.PaidLeave,
        ["UNPAID_LEAVE"] = DayStatus.UnpaidLeave,
        ["HOLIDAY"] = DayStatus.Holiday,
        ["WEEKLY_OFF"] = DayStatus.WeeklyOff,
    };

    public Result<PayrollInputs> Inputs(int year, int month) => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;
        var first = new DateOnly(year, month, 1);
        var last = first.AddMonths(1).AddDays(-1);

        var staff = Query<(long Id, string No, string Name, string Designation, string Joined, string? Left)>(
            unit,
            "SELECT id, staff_no, full_name, designation, joined_on, left_on FROM staff ORDER BY full_name COLLATE NOCASE, id;").ToList();
        var firstRows = Query<(long StaffId, string Day)>(
            unit, "SELECT staff_id, min(attendance_date) FROM daily_staff_attendance GROUP BY staff_id;")
            .ToDictionary(row => row.StaffId, row => Date(row.Day));
        var moves = Query<(long Id, string Action, string Json)>(
            unit,
            "SELECT entity_id, action, new_json FROM audit_log WHERE entity = 'staff' AND action IN ('ADD', 'EDIT', 'LEFT', 'BACK') ORDER BY id;")
            .ToLookup(row => row.Id);
        var days = Query<(long StaffId, string Day, string Status, long IsFinal)>(
            unit,
            "SELECT staff_id, attendance_date, status, is_final FROM daily_staff_attendance WHERE attendance_date BETWEEN @first AND @last;",
            new { first = Text(first), last = Text(last) })
            .ToLookup(row => row.StaffId);
        var salaries = Salaries(unit, first, last);
        var advances = Advances(unit, first, last, Text(first));

        var people = new List<PayrollPerson>();

        foreach (var person in staff)
        {
            var spans = Spans(person.Joined, person.Left, moves[person.Id].ToList(), firstRows.GetValueOrDefault(person.Id), first, last);

            if (spans.Count == 0)
            {
                continue;
            }

            people.Add(new(
                person.Id, person.No, person.Name, person.Designation, spans,
                [.. days[person.Id].Select(row => new PayslipDay(Date(row.Day), row.IsFinal == 1, Statuses[row.Status]))],
                salaries.GetValueOrDefault(person.Id) ?? [],
                advances.GetValueOrDefault(person.Id) ?? []));
        }

        return Result.Success(new PayrollInputs(year, month, people));
    });

    /// <summary>
    /// The stays at the school that touch the month. A person who came back has the day they left and the day they returned in the
    /// history, so the days between are never paid (BUG-410). The first stay of someone who came back starts at their first day row.
    /// </summary>
    private static List<EmployedSpan> Spans(
        string joined, string? left, List<(long Id, string Action, string Json)> moves, DateOnly? firstRow, DateOnly first, DateOnly last)
    {
        var stays = new List<EmployedSpan>();
        DateOnly? start = Date(joined);

        if (moves.Any(move => move.Action == "BACK"))
        {
            start = FirstJoined(moves) ?? firstRow ?? FirstLeft(moves);
        }

        foreach (var (_, action, json) in moves)
        {
            using var document = JsonDocument.Parse(json);

            if (action == "LEFT" && start is { } open && document.RootElement.TryGetProperty("leftOn", out var on))
            {
                stays.Add(new(open, Date(on.GetString()!)));
                start = null;
            }
            else if (action == "BACK" && document.RootElement.TryGetProperty("joinedSchool", out var back))
            {
                start = Date(back.GetString()!);
            }
        }

        if (start is { } now)
        {
            stays.Add(new(now, left is null ? DateOnly.MaxValue : Date(left)));
        }

        return [.. stays
            .Where(stay => stay.To >= stay.From && stay.From <= last && stay.To >= first)
            .Select(stay => new EmployedSpan(stay.From < first ? first : stay.From, stay.To > last ? last : stay.To))];
    }

    // The day the person first joined, as it was written when they were added or changed before they first left (joined_on is
    // overwritten when they come back).
    private static DateOnly? FirstJoined(List<(long Id, string Action, string Json)> moves)
    {
        DateOnly? joined = null;

        foreach (var (_, action, json) in moves)
        {
            if (action == "LEFT")
            {
                break;
            }

            if (action is "ADD" or "EDIT")
            {
                using var document = JsonDocument.Parse(json);

                if (document.RootElement.TryGetProperty("joinedSchool", out var on) && on.ValueKind == JsonValueKind.String)
                {
                    joined = Date(on.GetString()!);
                }
            }
        }

        return joined;
    }

    private static DateOnly? FirstLeft(List<(long Id, string Action, string Json)> moves)
    {
        foreach (var (_, action, json) in moves.Where(move => move.Action == "LEFT"))
        {
            using var document = JsonDocument.Parse(json);

            if (document.RootElement.TryGetProperty("leftOn", out var on))
            {
                return Date(on.GetString()!);
            }
        }

        return null;
    }

    /// <summary>
    /// The salary in effect on the first of the month: the latest one that started on or before it. Someone whose first salary starts
    /// later in the month, such as a person who joined on the 16th, is paid by that salary (RULE-39).
    /// </summary>
    private static Dictionary<long, IReadOnlyList<DomainPart>> Salaries(UnitOfWork unit, DateOnly first, DateOnly last)
    {
        var chosen = Query<(long StaffId, long SalaryId)>(
            unit,
            """
            SELECT s.staff_id, (
                SELECT x.id FROM staff_salary x WHERE x.staff_id = s.staff_id AND x.from_date <= @last
                ORDER BY CASE WHEN x.from_date <= @first THEN 0 ELSE 1 END, CASE WHEN x.from_date <= @first THEN x.from_date END DESC, x.from_date
                LIMIT 1)
            FROM (SELECT DISTINCT staff_id FROM staff_salary) s;
            """,
            new { first = Text(first), last = Text(last) }).Where(row => row.SalaryId != 0).ToList();
        var lines = Query<(long SalaryId, long ComponentId, string Name, string Kind, long IsBasic, long Reduces, long? Paise, long? Bp)>(
            unit,
            """
            SELECT l.staff_salary_id, c.id, c.name, c.kind, c.is_basic, c.reduces_with_absence, l.amount_paise, l.percent_bp
            FROM staff_salary_line l JOIN salary_component c ON c.id = l.component_id
            ORDER BY c.sort_order, c.id;
            """).ToLookup(row => row.SalaryId);

        return chosen.ToDictionary(
            row => row.StaffId,
            row => (IReadOnlyList<DomainPart>)[.. lines[row.SalaryId].Select(line => new DomainPart(
                line.ComponentId, line.Name, line.Kind == "EARNING" ? PartKind.Earning : PartKind.Deduction, line.IsBasic == 1,
                new Money(line.Paise ?? 0), line.Bp is { } bp ? (int)bp : null, line.Reduces == 1))]);
    }

    // What is still owed on each advance given by the month, before this month's recovery. Every other final run took money back, also a
    // later month made final first, so an advance is never taken back twice.
    private static Dictionary<long, IReadOnlyList<PayslipAdvance>> Advances(UnitOfWork unit, DateOnly first, DateOnly last, string firstText) =>
        Query<(long Id, long StaffId, string Day, long Amount, long Monthly, long Recovered)>(
            unit,
            """
            SELECT a.id, a.staff_id, a.advance_date, a.amount_paise, a.monthly_recovery_paise, ifnull((
                SELECT sum(l.amount_paise) FROM payslip_line l JOIN payslip p ON p.id = l.payslip_id
                JOIN payroll_run r ON r.id = p.payroll_run_id
                WHERE l.advance_id = a.id AND r.status = 'FINAL' AND r.month <> @month), 0)
            FROM staff_advance a WHERE a.cancelled_at IS NULL AND a.advance_date <= @last;
            """,
            new { month = firstText[..7], last = Text(last) })
            .Where(row => row.Amount - row.Recovered > 0)
            .GroupBy(row => row.StaffId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<PayslipAdvance>)[.. group.Select(row => new PayslipAdvance(
                    row.Id, Date(row.Day), new Money(row.Amount - row.Recovered), new Money(row.Monthly)))]);

    private static Result<T> Refuse<T>(string message) => Result.Failure<T>(new AppError(AppErrorKind.Rule, message));

    private static IEnumerable<T> Query<T>(UnitOfWork unit, string sql, object? values = null) =>
        unit.Connection.Query<T>(sql, values, unit.Transaction);

    private static string Text(DateOnly date) => date.ToString(Dates, CultureInfo.InvariantCulture);

    private static DateOnly Date(string text) => DateOnly.ParseExact(text, Dates, CultureInfo.InvariantCulture);

    private static string MonthText(int year, int month) => PayrollRules.Text(year, month);

    private string Now() => clock.UtcNow.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
