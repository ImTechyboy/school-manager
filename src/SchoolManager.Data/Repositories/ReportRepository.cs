using System.Globalization;
using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Application.Reports;
using SchoolManager.Data.Connection;
using SchoolManager.Domain.Amounts;
using SchoolManager.Application.Fees;

namespace SchoolManager.Data.Repositories;

/// <summary>What the reports of UI-40 read and the lists do not have.</summary>
public sealed class ReportRepository(DbConnectionFactory database, IClock clock) : IReportStore
{
    // The day on which a discount was first given counts, also for the part of a fee that was made or
    // changed later. A discount that was taken back is in no total (RULE-03).
    private const string GivenOn = "date(coalesce(g.created_at, a.created_at), 'localtime')";

    private const string StudentColumns = $"""
        s.admission_no AS AdmissionNo, s.full_name AS Name, s.name_hindi AS Hindi,
            {StudentRepository.GroupName} || ' ' || c.name AS Class, p.full_name AS Parent, p.phone AS Phone
        """;

    private const string StudentTables = $"""
        FROM student s {StudentRepository.LatestEnrolment}
        LEFT JOIN guardian p ON p.student_id = s.id AND p.is_primary = 1
        """;

    private readonly UnitOfWorkFactory _work = new(database, clock);

    public Result<ReportHead> Head() => _work.Run(work =>
        ReceiptRepository.School((UnitOfWork)work) is { } school
            ? Result.Success(new ReportHead(school.Name, clock.Today))
            : Result.Failure<ReportHead>(new AppError(AppErrorKind.Input, "The school is not set up yet.")));

    public Result<ReportYears> Years() => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;

        List<(ReportPeriod Period, bool IsCurrent)> Read(string table, string current, string name) => Query<YearRow>(
                unit,
                $"SELECT label AS Label, start_date AS First, end_date AS Last, {current} AS IsCurrent FROM {table} ORDER BY start_date DESC;",
                new { })
            .Select(row => (new ReportPeriod(Day(row.First), Day(row.Last), $"{name} {row.Label}"), row.IsCurrent == 1))
            .ToList();

        var school = Read("academic_year", "is_current", "School year");

        return Result.Success(new ReportYears(
            clock.Today,
            [.. Read("financial_year", "0", "Financial year").Select(year => year.Period)],
            [.. school.Select(year => year.Period)],
            school.Where(year => year.IsCurrent).Select(year => year.Period).FirstOrDefault()));
    });

    public Result<IReadOnlyList<FeeTypeMoney>> FeeTypes(ReportPeriod period) => List(
        """
        SELECT h.name AS Name, sum(CASE WHEN r.cheque_status = 'PENDING' THEN 0 ELSE l.amount_paise END) AS Received,
            sum(CASE WHEN r.cheque_status = 'PENDING' THEN 0 ELSE l.gst_part_paise END) AS Gst,
            sum(CASE WHEN r.cheque_status = 'PENDING' THEN l.amount_paise ELSE 0 END) AS Pending,
            sum(ifnull((SELECT sum(f.amount_paise) FROM refund_line f WHERE f.receipt_line_id = l.id), 0)) AS Refunded
        FROM receipt r JOIN receipt_line l ON l.receipt_id = r.id JOIN charge c ON c.id = l.charge_id
        JOIN fee_head h ON h.id = c.fee_head_id
        WHERE r.status = 'VALID' AND r.receipt_date BETWEEN @from AND @to
        GROUP BY h.id ORDER BY h.priority;
        """,
        Dates(period),
        (MoneyRow row) => new FeeTypeMoney(row.Name, new(row.Received), new(row.Gst), new(row.Pending), new(row.Refunded)));

    public Result<IReadOnlyList<GivenBy>> Given(ReportPeriod period) => List(
        $"""
        SELECT u.display_name AS Name, sum(CASE a.kind WHEN 'DISCOUNT' THEN a.amount_paise ELSE 0 END) AS Discounts,
            sum(CASE a.kind WHEN 'DISCOUNT' THEN 0 ELSE a.amount_paise END) AS Fines
        FROM charge_adjustment a JOIN charge c ON c.id = a.charge_id JOIN app_user u ON u.id = a.approved_by
        LEFT JOIN concession g ON g.id = a.concession_id
        WHERE a.reversed_at IS NULL AND c.cancelled_at IS NULL AND {GivenOn} BETWEEN @from AND @to
        GROUP BY u.id ORDER BY u.display_name COLLATE NOCASE, u.id;
        """,
        Dates(period),
        (GivenRow row) => new GivenBy(row.Name, new(row.Discounts), new(row.Fines)));

    public Result<IReadOnlyList<CancelledReceipt>> Cancelled(ReportPeriod period) => List(
        """
        SELECT r.receipt_no AS Number, r.receipt_date AS Date, s.full_name AS Student,
            ifnull(json_extract(r.print_snapshot_json, '$.Student.Class'), '') AS Class, r.total_paise AS Total,
            date(r.status_at, 'localtime') AS CancelledOn, u.display_name AS By, r.status_reason AS Reason
        FROM receipt r JOIN student s ON s.id = r.student_id JOIN app_user u ON u.id = r.status_by
        WHERE r.status = 'CANCELLED' AND date(r.status_at, 'localtime') BETWEEN @from AND @to
        ORDER BY r.status_at DESC, r.id DESC;
        """,
        Dates(period),
        (CancelledRow row) => new CancelledReceipt(
            row.Number, Day(row.Date), row.Student, row.Class, new(row.Total), Day(row.CancelledOn), row.By, row.Reason));

    public Result<IReadOnlyList<PaidBack>> Refunds(ReportPeriod period) => List(
        """
        SELECT f.refund_date AS Date, f.voucher_no AS Number, r.receipt_no AS Receipt, s.full_name AS Student,
            ifnull(json_extract(r.print_snapshot_json, '$.Student.Class'), '') AS Class, f.mode AS Mode,
            u.display_name AS By, f.reason AS Reason, f.total_paise AS Total
        FROM refund f JOIN receipt r ON r.id = f.receipt_id JOIN student s ON s.id = r.student_id
        JOIN app_user u ON u.id = f.created_by
        WHERE f.refund_date BETWEEN @from AND @to
        ORDER BY f.refund_date, f.id;
        """,
        Dates(period),
        (RefundRow row) => new PaidBack(
            Day(row.Date), row.Number, row.Receipt, row.Student, row.Class, ModeOf(row.Mode), row.By, row.Reason, new(row.Total)));

    public Result<IReadOnlyList<ExpenseLine>> Expenses(ReportPeriod period) => List(
        """
        SELECT e.expense_date AS Date, e.voucher_no AS Number, c.name AS Category, e.paid_to AS PaidTo, e.mode AS Mode,
            e.note AS Note, e.amount_paise AS Total, e.cancelled_at AS CancelledAt
        FROM expense e JOIN expense_category c ON c.id = e.category_id
        WHERE e.expense_date BETWEEN @from AND @to
        ORDER BY e.expense_date, e.id;
        """,
        Dates(period),
        (ExpenseRow row) => new ExpenseLine(
            Day(row.Date), row.Number, row.Category, row.PaidTo, ModeOf(row.Mode), row.Note, new(row.Total), row.CancelledAt is not null));

    public Result<IReadOnlyList<StudentMove>> Admitted(ReportPeriod period) => Moves("admission_date", period);

    public Result<IReadOnlyList<StudentMove>> Left(ReportPeriod period) => Moves("left_on", period);

    public Result<IReadOnlyList<StudentMove>> LastAdmitted(int count) => List(
        $"""
        SELECT s.admission_date AS OnDay, {StudentColumns}, s.status AS Status, s.left_reason AS Reason {StudentTables}
        WHERE s.admission_date IS NOT NULL
        ORDER BY s.admission_date DESC, s.id DESC
        LIMIT @count;
        """,
        new { count },
        (StudentLine row) => Move(row));

    public Result<IReadOnlyList<StudentBirthday>> Birthdays(int month) => List(
        $"""
        SELECT s.date_of_birth AS OnDay, {StudentColumns} {StudentTables}
        WHERE s.status = 'ACTIVE' AND substr(s.date_of_birth, 6, 2) = @month
        ORDER BY substr(s.date_of_birth, 9), s.full_name COLLATE NOCASE, s.id;
        """,
        new { month = month.ToString("00", CultureInfo.InvariantCulture) },
        (StudentLine row) => new StudentBirthday(Day(row.OnDay), row.AdmissionNo, row.Name, row.Hindi, row.Class ?? "", row.Phone));

    private Result<IReadOnlyList<StudentMove>> Moves(string date, ReportPeriod period) => List(
        $"""
        SELECT s.{date} AS OnDay, {StudentColumns}, s.status AS Status, s.left_reason AS Reason {StudentTables}
        WHERE s.{date} BETWEEN @from AND @to
        ORDER BY s.{date}, s.full_name COLLATE NOCASE, s.id;
        """,
        Dates(period),
        (StudentLine row) => Move(row));

    private static StudentMove Move(StudentLine row) => new(
        Day(row.OnDay), row.AdmissionNo, row.Name, row.Hindi, row.Class ?? "", row.Parent, row.Phone,
        row.Status == "PASSED_OUT", row.Reason);

    private Result<IReadOnlyList<TOut>> List<TRow, TOut>(string sql, object values, Func<TRow, TOut> make) =>
        _work.Run(work => Result.Success<IReadOnlyList<TOut>>([.. Query<TRow>((UnitOfWork)work, sql, values).Select(make)]));

    private static IEnumerable<T> Query<T>(UnitOfWork unit, string sql, object values)
    {
        unit.EnsureOpen();
        return unit.Connection.Query<T>(sql, values, unit.Transaction);
    }

    private static object Dates(ReportPeriod period) => new { from = Text(period.From), to = Text(period.To) };

    private static string Text(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static DateOnly Day(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private sealed class YearRow
    {
        public string Label { get; init; } = "";

        public string First { get; init; } = "";

        public string Last { get; init; } = "";

        public long IsCurrent { get; init; }
    }

    private sealed class MoneyRow
    {
        public string Name { get; init; } = "";

        public long Received { get; init; }

        public long Gst { get; init; }

        public long Pending { get; init; }

        public long Refunded { get; init; }
    }

    private sealed class GivenRow
    {
        public string Name { get; init; } = "";

        public long Discounts { get; init; }

        public long Fines { get; init; }
    }

    private sealed class CancelledRow
    {
        public string Number { get; init; } = "";

        public string Date { get; init; } = "";

        public string Student { get; init; } = "";

        public string Class { get; init; } = "";

        public long Total { get; init; }

        public string CancelledOn { get; init; } = "";

        public string By { get; init; } = "";

        public string Reason { get; init; } = "";
    }

    private static PaymentMode ModeOf(string code) => Enum.Parse<PaymentMode>(code, ignoreCase: true);

    private sealed class RefundRow
    {
        public string Date { get; init; } = "";

        public string Number { get; init; } = "";

        public string Receipt { get; init; } = "";

        public string Student { get; init; } = "";

        public string Class { get; init; } = "";

        public string Mode { get; init; } = "";

        public string By { get; init; } = "";

        public string Reason { get; init; } = "";

        public long Total { get; init; }
    }

    private sealed class ExpenseRow
    {
        public string Date { get; init; } = "";

        public string Number { get; init; } = "";

        public string Category { get; init; } = "";

        public string PaidTo { get; init; } = "";

        public string Mode { get; init; } = "";

        public string? Note { get; init; }

        public long Total { get; init; }

        public string? CancelledAt { get; init; }
    }

    private sealed class StudentLine
    {
        public string OnDay { get; init; } = "";

        public string AdmissionNo { get; init; } = "";

        public string Name { get; init; } = "";

        public string? Hindi { get; init; }

        public string? Class { get; init; }

        public string? Parent { get; init; }

        public string? Phone { get; init; }

        public string Status { get; init; } = "";

        public string? Reason { get; init; }
    }
}
