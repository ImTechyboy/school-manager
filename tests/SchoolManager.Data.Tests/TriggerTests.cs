using Dapper;
using Microsoft.Data.Sqlite;
using SchoolManager.Data.Connection;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TEST-031: every forbidden change of SCHEMA.md section 10 is refused.</summary>
public sealed class TriggerTests : IDisposable
{
    private const string Fixed = "2026-12-25T09:00:00Z";

    // Each case: the trigger, the forbidden command, and the words the trigger answers with.
    private static readonly (string Trigger, string Sql, string Message)[] Cases =
    [
        .. NoChange("audit_log", "action = 'x'"),
        .. NoChange("raw_punches", "machine_user_id = '9'"),
        .. NoChange("receipt_line", "amount_paise = 200"),
        .. NoChange("refund", "reason = 'x'"),
        .. NoChange("refund_line", "amount_paise = 200"),
        .. NoChange("cheque_event", "to_status = 'CLEARED'"),
        .. NoChange("schema_version", "name = 'x'"),
        NoDelete("receipt"),
        NoDelete("charge"),
        NoDelete("charge_adjustment"),
        NoDelete("expense"),
        NoDelete("cash_movement"),
        NoDelete("certificate"),
        NoDelete("student"),
        NoDelete("enrolment"),
        NoDelete("staff"),
        NoDelete("app_user"),
        NoDelete("staff_advance"),
        NoDelete("recovery_code"),
        ("tr_receipt_fixed", "UPDATE receipt SET total_paise = 100 WHERE id = 1;", "receipt details cannot be changed"),
        ("tr_expense_fixed", "UPDATE expense SET amount_paise = 1 WHERE id = 1;", "expense details cannot be changed"),
        ("tr_certificate_fixed", "UPDATE certificate SET certificate_no = 'x' WHERE id = 1;", "certificate details cannot be changed"),
        ("tr_receipt_status", "UPDATE receipt SET status = 'VALID', status_reason = NULL WHERE id = 2;", "a cancelled or bounced receipt cannot be reopened"),
        ("tr_receipt_status_refunded", "UPDATE receipt SET status = 'CANCELLED', status_reason = 'x' WHERE id = 1;", "a refunded receipt cannot be cancelled or bounced"),
        // Charge 1 is for 1,000 paise, of which 500 are paid and 100 of those given back.
        ("tr_receipt_line_not_over", Line(receipt: 3, charge: 1, paise: 700), "payment is more than the fee owed"),
        ("tr_charge_not_below_paid", "UPDATE charge SET gross_paise = 300 WHERE id = 1;", "fee cannot go below what is already paid"),
        ("tr_charge_not_below_paid", "UPDATE charge SET cancelled_at = '" + Fixed + "', cancel_reason = 'x' WHERE id = 1;", "fee cannot go below what is already paid"),
        ("tr_refund_line_not_over", RefundLine(refund: 2, receiptLine: 1, paise: 500), "refund is more than was paid"),
        // Receipt line 2 belongs to another receipt than the refund does.
        ("tr_refund_line_not_over", RefundLine(refund: 2, receiptLine: 2, paise: 100), "refund is more than was paid"),
        // Receipt 2 is cancelled, and receipt 3 is a cheque that has not cleared.
        ("tr_refund_allowed", Refund(id: 3, receipt: 2), "this receipt cannot be refunded"),
        ("tr_refund_allowed", Refund(id: 3, receipt: 3), "this receipt cannot be refunded"),
    ];

    private readonly TestDatabase _database = new();

    public static TheoryData<int, string> CaseNames()
    {
        var data = new TheoryData<int, string>();

        for (var index = 0; index < Cases.Length; index++)
        {
            data.Add(index, Cases[index].Trigger);
        }

        return data;
    }

    public void Dispose() => _database.Dispose();

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void The_forbidden_change_is_refused(int index, string trigger)
    {
        var (name, sql, message) = Cases[index];
        Assert.Equal(trigger, name);
        using var connection = CreateFilled();
        var before = Snapshot(connection);

        var error = Assert.Throws<SqliteException>(() => connection.Execute(sql));

        Assert.Contains(message, error.Message, StringComparison.Ordinal);
        Assert.Equal(before, Snapshot(connection));
    }

    [Fact]
    public void Every_trigger_in_the_database_has_a_test()
    {
        using var connection = CreateFilled();

        var triggers = connection.Query<string>("SELECT name FROM sqlite_master WHERE type = 'trigger' ORDER BY name;");

        Assert.Equal(triggers, Cases.Select(item => item.Trigger).Distinct().Order(StringComparer.Ordinal));
    }

    private static (string, string, string)[] NoChange(string table, string change) =>
    [
        ($"tr_{table}_no_update", $"UPDATE {table} SET {change};", $"{table} rows cannot be changed"),
        ($"tr_{table}_no_delete", $"DELETE FROM {table};", $"{table} rows cannot be changed"),
    ];

    private static (string, string, string) NoDelete(string table) =>
        ($"tr_{table}_no_delete", $"DELETE FROM {table};", $"{table} rows cannot be deleted");

    private static string Line(int receipt, int charge, int paise) =>
        "INSERT INTO receipt_line (receipt_id, line_no, charge_id, head_name, period_label, amount_paise) "
        + $"VALUES ({receipt}, 9, {charge}, 'Tuition', 'April', {paise});";

    private static string Refund(int id, int receipt) =>
        "INSERT INTO refund (id, voucher_no, financial_year_id, receipt_id, refund_date, total_paise, mode, reason, "
        + "approved_by, print_snapshot_json, request_id, created_at, created_by) "
        + $"VALUES ({id}, 'RF{id}', 1, {receipt}, '2026-12-25', 100, 'CASH', 'Left', 1, '{{}}', 'refund-{id}', '{Fixed}', 1);";

    private static string RefundLine(int refund, int receiptLine, int paise) =>
        "INSERT INTO refund_line (refund_id, receipt_line_id, amount_paise, effect) "
        + $"VALUES ({refund}, {receiptLine}, {paise}, 'DUE_AGAIN');";

    private static string Receipt(int id, string mode, string chequeStatus, string status, string reason) =>
        "INSERT INTO receipt (id, receipt_no, financial_year_id, academic_year_id, student_id, receipt_date, total_paise, "
        + "balance_after_paise, mode, cheque_status, split_mode, status, status_reason, print_snapshot_json, request_id, "
        + $"created_at, created_by) VALUES ({id}, 'R{id}', 1, 1, 1, '2026-12-25', 500, 0, '{mode}', {chequeStatus}, 'A', "
        + $"'{status}', {reason}, '{{}}', 'receipt-{id}', '{Fixed}', 1);";

    // The row counts and the values the cases try to change.
    private static string Snapshot(SqliteConnection connection)
    {
        var tables = connection.Query<string>(
            "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name;").ToArray();
        var rows = tables.Select(table => string.Join(
            ";",
            connection.Query($"SELECT * FROM \"{table}\";")
                .Cast<IDictionary<string, object>>()
                .Select(row => string.Join(",", row.Values))));

        return string.Join("\n", rows);
    }

    private SqliteConnection CreateFilled()
    {
        var connection = _database.Factory.OpenOrCreate();
        new MigrationRunner("1.0.0").Upgrade(connection, _ => { });
        Fill(connection);
        return connection;
    }

    // One row in every table that has a trigger.
    internal static void Fill(SqliteConnection connection)
    {
        const string By = $"'{Fixed}', 1";

        string[] rows =
        [
            $"INSERT INTO academic_year (id, label, start_date, end_date, created_at, created_by) VALUES (1, '2026-27', '2026-04-01', '2027-03-31', {By});",
            $"INSERT INTO financial_year (id, label, start_date, end_date, created_at, created_by) VALUES (1, '2026-27', '2026-04-01', '2027-03-31', {By});",
            $"INSERT INTO class_section (id, academic_year_id, class_level_id, name, created_at, created_by) VALUES (1, 1, 1, 'A', {By});",
            $"INSERT INTO student (id, admission_no, full_name, search_text, date_of_birth, gender, admission_date, created_at, created_by) VALUES (1, 'A1', 'Asha', 'asha', '2015-01-01', 'FEMALE', '2026-04-01', {By});",
            $"INSERT INTO enrolment (id, student_id, academic_year_id, class_section_id, joined_on, created_at, created_by) VALUES (1, 1, 1, 1, '2026-04-01', {By});",
            .. Enumerable.Range(1, 2).Select(id => $"INSERT INTO charge (id, student_id, fee_head_id, source, period_label, due_date, gross_paise, created_at, created_by) VALUES ({id}, 1, 2, 'PLAN', 'Month {id}', '2026-04-10', 1000, {By});"),
            $"INSERT INTO charge_adjustment (id, charge_id, kind, amount_paise, reason, approved_by, created_at, created_by) VALUES (1, 2, 'DISCOUNT', 100, 'x', 1, {By});",
            Receipt(1, "CASH", "NULL", "VALID", "NULL"),
            Receipt(2, "CASH", "NULL", "CANCELLED", "'Wrong student'"),
            Receipt(3, "CHEQUE", "'PENDING'", "VALID", "NULL"),
            "INSERT INTO receipt_line (id, receipt_id, line_no, charge_id, head_name, period_label, amount_paise) VALUES (1, 1, 1, 1, 'Tuition', 'Month 1', 500);",
            "INSERT INTO receipt_line (id, receipt_id, line_no, charge_id, head_name, period_label, amount_paise) VALUES (2, 3, 1, 2, 'Tuition', 'Month 2', 500);",
            Refund(1, 1),
            RefundLine(refund: 1, receiptLine: 1, paise: 100),
            // A second refund of receipt 1, with no lines yet.
            Refund(2, 1),
            $"INSERT INTO cheque_event (id, receipt_id, to_status, event_date, created_at, created_by) VALUES (1, 3, 'PENDING', '2026-12-25', {By});",
            $"INSERT INTO audit_log (id, at, user_id, user_name, action, entity, prev_hash, row_hash) VALUES (1, '{Fixed}', 1, 'System', 'ADD', 'student', '', 'hash');",
            $"INSERT INTO attendance_machine (id, name, created_at, created_by) VALUES (1, 'Gate', {By});",
            $"INSERT INTO raw_punches (id, machine_id, machine_user_id, punched_at, source, created_at, created_by) VALUES (1, 1, '1', '2026-12-25T08:00:00', 'FILE', {By});",
            $"INSERT INTO expense (id, voucher_no, financial_year_id, expense_date, category_id, paid_to, amount_paise, mode, created_at, created_by) VALUES (1, 'E1', 1, '2026-12-25', 1, 'Board', 100, 'CASH', {By});",
            $"INSERT INTO cash_movement (id, movement_date, kind, amount_paise, created_at, created_by) VALUES (1, '2026-12-25', 'TO_BANK', 100, {By});",
            $"INSERT INTO certificate (id, kind, certificate_no, student_id, issued_on, print_snapshot_json, created_at, created_by) VALUES (1, 'BONAFIDE', 'B1', 1, '2026-12-25', '{{}}', {By});",
            $"INSERT INTO staff (id, staff_no, full_name, designation, joined_on, created_at, created_by) VALUES (1, 'S1', 'Ravi', 'Teacher', '2026-04-01', {By});",
            $"INSERT INTO staff_advance (id, staff_id, advance_date, amount_paise, monthly_recovery_paise, mode, approved_by, created_at, created_by) VALUES (1, 1, '2026-12-25', 100, 100, 'CASH', 1, {By});",
            $"INSERT INTO recovery_code (id, code_hash, created_at) VALUES (1, 'hash', '{Fixed}');",
        ];

        foreach (var row in rows)
        {
            connection.Execute(row);
        }
    }
}
