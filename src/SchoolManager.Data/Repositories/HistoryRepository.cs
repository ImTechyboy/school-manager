using System.Globalization;
using Dapper;
using Microsoft.Data.Sqlite;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Data.Connection;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Data.Repositories;

/// <summary>
/// Reads the history for UI-44, and checks it. It uses an ordinary read transaction, not
/// <see cref="UnitOfWork"/>, so others can save while a long read goes on (DEC-34).
/// </summary>
public sealed class HistoryRepository(DbConnectionFactory database) : IHistoryRecords
{
    public const int PageSize = PagedRows<HistoryLine>.StandardPageSize;

    // The day a change was made is counted in the time of this PC, as everywhere in the app. Naming the
    // users lets the index of user and time find the days without going through every row.
    private const string Wanted = """
        user_id IN (SELECT id FROM app_user WHERE @user IS NULL OR id = @user)
            AND (@from IS NULL OR at >= @from) AND (@before IS NULL OR at < @before)
        """;

    public Result<HistoryPage> Read(HistoryFilter filter, int page, HistoryAccess access)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(access);

        return Reading((connection, transaction) =>
        {
            var values = new DynamicParameters(new
            {
                user = filter.UserId,
                from = filter.From is { } from ? Midnight(from) : null,
                before = filter.To is { } to && to < DateOnly.MaxValue ? Midnight(to.AddDays(1)) : null,
                everything = access.Everything,
                HistoryAccess.Setting,
                entities = access.Entities,
                settings = access.Settings,
                size = PageSize,
            });
            var wanted = filter is { UserId: null, From: null, To: null } ? "1 = 1" : Wanted;

            if (filter.Kind is { } kind)
            {
                values.Add("kinds", HistoryAccess.Of(kind));
                // With dates, the index of user and time finds far fewer rows than that of the types. The plus keeps
                // the latter out of it.
                wanted += filter is { From: null, To: null } ? " AND entity IN @kinds" : " AND +entity IN @kinds";
            }

            var count = connection.ExecuteScalar<int>($"SELECT count(*) FROM audit_log WHERE {wanted};", values, transaction);
            var last = Math.Max(1, (count + PageSize - 1) / PageSize);
            var shown = Math.Clamp(page, 1, last);
            values.Add("skip", (shown - 1) * PageSize);
            var order = filter.OldestFirst ? "ASC" : "DESC";

            // DEC-82: what the reader may not see never leaves the data. The number of the record, which
            // leads to its student, goes too.
            var rows = connection.Query<Row>(
                $"""
                WITH page AS (
                    SELECT id FROM audit_log WHERE {wanted} ORDER BY id {order} LIMIT @size OFFSET @skip
                ), marked AS (
                    SELECT a.*, NOT (@everything OR a.entity IN @entities OR (a.entity = @Setting
                        AND ifnull(json_extract(ifnull(a.new_json, a.old_json), '$.setting') IN @settings, 0))) AS hidden
                    FROM audit_log a JOIN page p ON p.id = a.id
                ), seen AS (
                    SELECT id, at, user_name, action, entity, hidden,
                        CASE WHEN hidden THEN NULL ELSE entity_id END AS entity_id,
                        CASE WHEN hidden THEN NULL ELSE reason END AS reason,
                        CASE WHEN hidden THEN NULL ELSE old_json END AS old_json,
                        CASE WHEN hidden THEN NULL ELSE new_json END AS new_json
                    FROM marked
                )
                SELECT id AS Id, at AS At, user_name AS Who, action AS Action, entity AS Entity, hidden AS Hidden,
                    reason AS Reason, old_json AS Old, new_json AS New, {About} AS About
                FROM seen ORDER BY id {order};
                """,
                values,
                transaction).ToList();
            var names = new Dictionary<(string, long), string?>();

            string? NameOf(string name, long id)
            {
                if (!names.TryGetValue((name, id), out var known) && Lookup(name) is { } sql)
                {
                    names[(name, id)] = known = connection.ExecuteScalar<string?>(sql, new { id }, transaction);
                }

                return known;
            }

            return new HistoryPage(
                rows.Select(row => new HistoryLine(
                    row.Id, Moment(row.At), row.Who, HistoryText.What(row.Action, row.Entity, row.New), AboutOf(row), row.Reason,
                    row.Hidden, HistoryText.Values(row.Old, row.New, NameOf))).ToList(),
                count, shown,
                count > 0 || connection.ExecuteScalar<bool>("SELECT EXISTS (SELECT 1 FROM audit_log);", transaction: transaction));
        });
    }

    public Result<IReadOnlyList<HistoryUser>> Users() => Reading<IReadOnlyList<HistoryUser>>((connection, transaction) =>
        connection.Query<HistoryUser>(
            "SELECT id AS Id, display_name AS Name FROM app_user ORDER BY display_name COLLATE NOCASE, id;", transaction: transaction)
            .ToList());

    public Result<long?> FirstBadRow() => Reading(AuditRepository.FirstBadRow);

    private Result<T> Reading<T>(Func<SqliteConnection, SqliteTransaction, T> read) => DatabaseGuard.Run(() =>
    {
        using var connection = database.Open();
        using var transaction = connection.BeginTransaction(deferred: true);
        return Result.Success(read(connection, transaction));
    });

    // Whose record it is. For one that is gone, the name kept in the row itself.
    private const string About = """
        CASE entity
            WHEN 'student' THEN (SELECT full_name FROM student WHERE id = entity_id)
            WHEN 'guardian' THEN (SELECT s.full_name FROM guardian g JOIN student s ON s.id = g.student_id WHERE g.id = entity_id)
            WHEN 'enrolment' THEN (SELECT s.full_name FROM enrolment e JOIN student s ON s.id = e.student_id WHERE e.id = entity_id)
            WHEN 'student_subject' THEN (SELECT s.full_name FROM enrolment e JOIN student s ON s.id = e.student_id WHERE e.id = entity_id)
            WHEN 'fee_opt_out' THEN (SELECT s.full_name FROM enrolment e JOIN student s ON s.id = e.student_id WHERE e.id = entity_id)
            WHEN 'student_document' THEN
                (SELECT s.full_name FROM student_document d JOIN student s ON s.id = d.student_id WHERE d.id = entity_id)
            WHEN 'receipt' THEN
                (SELECT r.receipt_no || ', ' || s.full_name FROM receipt r JOIN student s ON s.id = r.student_id WHERE r.id = entity_id)
            WHEN 'refund' THEN (SELECT f.voucher_no || ', ' || s.full_name FROM refund f JOIN receipt r ON r.id = f.receipt_id
                JOIN student s ON s.id = r.student_id WHERE f.id = entity_id)
            WHEN 'expense' THEN (SELECT voucher_no FROM expense WHERE id = entity_id)
            WHEN 'expense_category' THEN json_extract(new_json, '$.name')
            WHEN 'payroll_run' THEN (SELECT month FROM payroll_run WHERE id = entity_id)
            WHEN 'payslip' THEN (SELECT s.full_name || ', ' || r.month FROM payslip p JOIN staff s ON s.id = p.staff_id
                JOIN payroll_run r ON r.id = p.payroll_run_id WHERE p.id = entity_id)
            WHEN 'payslip_line' THEN ifnull(json_extract(new_json, '$.name'), json_extract(old_json, '$.name'))
                || ', ' || ifnull(json_extract(new_json, '$.staffName'), json_extract(old_json, '$.staffName'))
            WHEN 'cash_day' THEN json_extract(new_json, '$.date')
            WHEN 'charge' THEN (SELECT full_name FROM student WHERE id = ifnull(
                (SELECT student_id FROM charge WHERE id = entity_id), json_extract(ifnull(new_json, old_json), '$.studentId')))
            WHEN 'charge_adjustment' THEN (SELECT s.full_name FROM charge_adjustment a JOIN charge c ON c.id = a.charge_id
                JOIN student s ON s.id = c.student_id WHERE a.id = entity_id)
            WHEN 'concession' THEN (SELECT s.full_name FROM concession g JOIN enrolment e ON e.id = g.enrolment_id
                JOIN student s ON s.id = e.student_id WHERE g.id = entity_id)
            WHEN 'fee_plan' THEN (SELECT name FROM fee_head WHERE id = json_extract(ifnull(new_json, old_json), '$.feeTypeId'))
            WHEN 'class_level' THEN (SELECT name FROM class_level WHERE id = entity_id)
            WHEN 'class_section' THEN ifnull(
                (SELECT l.name || ifnull(' ' || t.name, '') || ' ' || c.name FROM class_section c
                    JOIN class_level l ON l.id = c.class_level_id LEFT JOIN stream t ON t.id = c.stream_id WHERE c.id = entity_id),
                json_extract(ifnull(new_json, old_json), '$.name'))
            WHEN 'class_subject' THEN ifnull(
                (SELECT l.name || ', ' || b.name FROM class_subject c JOIN class_level l ON l.id = c.class_level_id
                    JOIN subject b ON b.id = c.subject_id WHERE c.id = entity_id),
                (SELECT name FROM subject WHERE id = json_extract(ifnull(new_json, old_json), '$.subjectId')))
            WHEN 'app_user' THEN (SELECT display_name FROM app_user WHERE id = entity_id)
            WHEN 'app_setting' THEN json_extract(ifnull(new_json, old_json), '$.setting')
            WHEN 'import_batch' THEN json_extract(new_json, '$.fileName')
            WHEN 'attachment' THEN json_extract(new_json, '$.fileName')
            WHEN 'fee_head' THEN (SELECT name FROM fee_head WHERE id = entity_id)
            WHEN 'subject' THEN ifnull(json_extract(new_json, '$.name'), ifnull(
                (SELECT name FROM subject WHERE id = entity_id), json_extract(old_json, '$.name')))
            WHEN 'holiday' THEN json_extract(ifnull(new_json, old_json), '$.name')
        END
        """;

    private static string? AboutOf(Row row) => row switch
    {
        { Entity: HistoryAccess.Setting, About: { } key } => HistoryText.SettingName(key) ?? key,
        { Entity: "cash_day", About: { } date } => IndianFormat.Date(DateOnly.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture)),
        _ => row.About,
    };

    // Where the name behind a saved number is kept.
    private static string? Lookup(string name) => name switch
    {
        "studentId" => "SELECT full_name FROM student WHERE id = @id;",
        "classId" => "SELECT name FROM class_level WHERE id = @id;",
        "streamId" => "SELECT name FROM stream WHERE id = @id;",
        "classSectionId" => """
            SELECT l.name || ifnull(' ' || t.name, '') || ' ' || c.name FROM class_section c
            JOIN class_level l ON l.id = c.class_level_id LEFT JOIN stream t ON t.id = c.stream_id WHERE c.id = @id;
            """,
        "feeTypeId" => "SELECT name FROM fee_head WHERE id = @id;",
        "subjectId" => "SELECT name FROM subject WHERE id = @id;",
        "optionalSubjects" => "SELECT b.name FROM class_subject c JOIN subject b ON b.id = c.subject_id WHERE c.id = @id;",
        "approvedBy" => "SELECT display_name FROM app_user WHERE id = @id;",
        _ => null,
    };

    // On the first day there is, this stops at the earliest time there is.
    private static string Midnight(DateOnly day) => day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime()
        .ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static DateTimeOffset Moment(string at) =>
        DateTimeOffset.Parse(at, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);

    private sealed class Row
    {
        public long Id { get; set; }

        public string At { get; set; } = "";

        public string Who { get; set; } = "";

        public string Action { get; set; } = "";

        public string Entity { get; set; } = "";

        public bool Hidden { get; set; }

        public string? Reason { get; set; }

        public string? Old { get; set; }

        public string? New { get; set; }

        public string? About { get; set; }
    }
}
