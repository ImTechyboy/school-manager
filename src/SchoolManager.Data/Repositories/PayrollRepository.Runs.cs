using System.Globalization;
using System.Text.Json;
using Dapper;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using SchoolManager.Data.Backup;
using SchoolManager.Data.Connection;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Payroll;
using SchoolManager.Domain.Time;

namespace SchoolManager.Data.Repositories;

public sealed partial class PayrollRepository
{
    public Result<PayrollView> Read(int year, int month, CurrentUser user) => _work.Run(work =>
    {
        ArgumentNullException.ThrowIfNull(user);

        return Result.Success(ReadRun((UnitOfWork)work, year, month));
    });

    private static PayrollView ReadRun(UnitOfWork unit, int year, int month)
    {
        var run = Query<(long Id, string Status, string? At, string? By)>(
            unit,
            """
            SELECT r.id, r.status, r.finalised_at, u.display_name FROM payroll_run r
            LEFT JOIN app_user u ON u.id = r.finalised_by WHERE r.month = @month;
            """,
            new { month = MonthText(year, month) }).ToList();

        if (run is not [var one])
        {
            return new(year, month, RunStatus.None, null, null, [], [], [], [], false, false);
        }

        return new(
            year, month, one.Status == "FINAL" ? RunStatus.Final : RunStatus.Draft,
            one.At is null ? null : DateTimeOffset.Parse(one.At, CultureInfo.InvariantCulture), one.By, Payslips(unit, one.Id), [], [], [], false, false);
    }

    private static List<PayslipRow> Payslips(UnitOfWork unit, long runId, long? staffId = null)
    {
        var lines = Query<(long PayslipId, long Id, string Name, string Kind, long Paise, long? Advance, long? Component)>(
            unit,
            """
            SELECT l.payslip_id, l.id, l.name, l.kind, l.amount_paise, l.advance_id, l.component_id
            FROM payslip_line l JOIN payslip p ON p.id = l.payslip_id WHERE p.payroll_run_id = @runId ORDER BY l.id;
            """,
            new { runId }).ToLookup(row => row.PayslipId);

        return [.. Query<(long Id, long StaffId, string No, string Name, string Designation, string? Number, long Days, long Half,
                long Earnings, long Deductions, string? PaidOn, string? Mode, string? Reference)>(
                unit,
                """
                SELECT p.id, p.staff_id, s.staff_no, s.full_name, s.designation, p.payslip_no, p.days_in_month, p.payable_half_days,
                    p.earnings_paise, p.deductions_paise, p.paid_on, p.paid_mode, p.paid_reference
                FROM payslip p JOIN staff s ON s.id = p.staff_id
                WHERE p.payroll_run_id = @runId AND (@staffId IS NULL OR p.staff_id = @staffId)
                ORDER BY s.full_name COLLATE NOCASE, s.id;
                """,
                new { runId, staffId })
            .Select(row => new PayslipRow(
                row.Id, row.StaffId, row.No, row.Name, row.Designation, row.Number ?? string.Empty, (int)row.Days, (int)row.Half,
                new Money(row.Earnings), new Money(row.Deductions), new Money(row.Earnings - row.Deductions),
                row.PaidOn is null ? null : Date(row.PaidOn), row.Mode is null ? null : ModeOf(row.Mode), row.Reference,
                [.. lines[row.Id].Select(line => new PayslipLine(
                    line.Id, line.Name, line.Kind == "EARNING" ? PartKind.Earning : PartKind.Deduction, new Money(line.Paise),
                    line.Advance is not null, line.Advance is null && line.Component is null, line.Advance, line.Component))]))];
    }

    public Result<bool> SaveDraft(int year, int month, IReadOnlyList<PreparedPayslip> payslips, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(payslips);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            var text = MonthText(year, month);
            var existing = Query<(long Id, string Status)>(unit, "SELECT id, status FROM payroll_run WHERE month = @text;", new { text }).ToList();

            if (existing.Any(run => run.Status == "FINAL"))
            {
                return Refuse<bool>(PayrollRules.RunIsFinal);
            }

            unit.EnsureOpen();
            var now = Now();
            long runId;
            var kept = new Dictionary<long, List<(string Name, string Kind, long Paise)>>();

            if (existing.Count == 1)
            {
                runId = existing[0].Id;

                // What was added by hand to the draft stays on it when the draft is worked out again.
                foreach (var row in Query<(long StaffId, string Name, string Kind, long Paise)>(
                    unit,
                    """
                    SELECT p.staff_id, l.name, l.kind, l.amount_paise FROM payslip_line l JOIN payslip p ON p.id = l.payslip_id
                    WHERE p.payroll_run_id = @runId AND l.component_id IS NULL AND l.advance_id IS NULL ORDER BY l.id;
                    """,
                    new { runId }))
                {
                    if (!kept.TryGetValue(row.StaffId, out var list))
                    {
                        kept[row.StaffId] = list = [];
                    }

                    list.Add((row.Name, row.Kind, row.Paise));
                }

                unit.Connection.Execute("DELETE FROM payslip WHERE payroll_run_id = @runId;", new { runId }, unit.Transaction);
                unit.Connection.Execute(
                    "UPDATE payroll_run SET updated_at = @now, updated_by = @by, row_version = row_version + 1 WHERE id = @runId;",
                    new { runId, now, by = user.Id },
                    unit.Transaction);
            }
            else
            {
                runId = unit.Connection.ExecuteScalar<long>(
                    "INSERT INTO payroll_run (month, created_at, created_by) VALUES (@text, @now, @by) RETURNING id;",
                    new { text, now, by = user.Id },
                    unit.Transaction);
            }

            foreach (var slip in payslips)
            {
                var extra = kept.GetValueOrDefault(slip.Person.StaffId) ?? [];
                var earnings = slip.Result.Earnings.Paise + extra.Where(line => line.Kind == "EARNING").Sum(line => line.Paise);
                var deductions = slip.Result.Deductions.Paise + extra.Where(line => line.Kind == "DEDUCTION").Sum(line => line.Paise);

                // The money taken back for an advance gives way first to lines added by hand, as when they are added (RULE-39).
                var amounts = slip.Result.Lines.Select(line => line.Amount.Paise).ToList();
                var deficit = deductions - earnings;

                for (var at = amounts.Count - 1; at >= 0 && deficit > 0; at--)
                {
                    if (slip.Result.Lines[at].AdvanceId is not null)
                    {
                        var cut = Math.Min(amounts[at], deficit);
                        amounts[at] -= cut;
                        deficit -= cut;
                        deductions -= cut;
                    }
                }

                if (earnings - deductions < 0)
                {
                    return Refuse<bool>($"{PayrollRules.NegativeNet} ({slip.Person.Name})");
                }

                var id = unit.Connection.ExecuteScalar<long>(
                    """
                    INSERT INTO payslip (payroll_run_id, staff_id, days_in_month, payable_half_days, earnings_paise, deductions_paise,
                        created_at, created_by)
                    VALUES (@runId, @staff, @days, @half, @earnings, @deductions, @now, @by) RETURNING id;
                    """,
                    new
                    {
                        runId, staff = slip.Person.StaffId, days = slip.Result.DaysInMonth, half = slip.Result.PayableHalfDays,
                        earnings, deductions, now, by = user.Id,
                    },
                    unit.Transaction);

                for (var at = 0; at < slip.Result.Lines.Count; at++)
                {
                    var line = slip.Result.Lines[at];

                    // An advance taken down to nothing leaves no line.
                    if (amounts[at] == 0 && line.AdvanceId is not null)
                    {
                        continue;
                    }

                    unit.Connection.Execute(
                        """
                        INSERT INTO payslip_line (payslip_id, component_id, advance_id, name, kind, amount_paise)
                        VALUES (@id, @component, @advance, @name, @kind, @paise);
                        """,
                        new
                        {
                            id, component = line.ComponentId, advance = line.AdvanceId, name = line.Name,
                            kind = line.Kind == PartKind.Earning ? "EARNING" : "DEDUCTION", paise = amounts[at],
                        },
                        unit.Transaction);
                }

                foreach (var (name, kind, paise) in extra)
                {
                    unit.Connection.Execute(
                        "INSERT INTO payslip_line (payslip_id, name, kind, amount_paise) VALUES (@id, @name, @kind, @paise);",
                        new { id, name, kind, paise },
                        unit.Transaction);
                }
            }

            unit.History.Add(user, new HistoryEntry(
                "PREPARE", "payroll_run", runId,
                NewValues: new
                {
                    month = text,
                    people = payslips.Count,
                    netPaise = payslips.Sum(slip => slip.Result.Net.Paise),
                }));
            work.Commit();

            return Result.Success(true);
        });
    }

    public Result<bool> Finalise(int year, int month, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            var text = MonthText(year, month);

            if (Query<(long Id, string Status)>(unit, "SELECT id, status FROM payroll_run WHERE month = @text;", new { text }).ToList()
                is not [var run])
            {
                return Refuse<bool>(PayrollRules.NoRun);
            }

            if (run.Status == "FINAL")
            {
                return Refuse<bool>(PayrollRules.RunIsFinal);
            }

            var school = ReceiptRepository.School(unit);

            if (school is null)
            {
                return Refuse<bool>("The school's name is not saved yet. Fill in Settings first.");
            }

            var financial = FinancialYear.For(new DateOnly(year, month, 1));
            var today = clock.Today;
            var rows = Payslips(unit, run.Id);

            unit.EnsureOpen();

            // The numbers go to the payslips in the order of the names, and are all taken together or not at all.
            foreach (var row in rows)
            {
                var next = unit.Numbers.Next("PAYSLIP", financial.Label);
                var number = $"{financial.Label}/P-{next.Number.ToString($"D{next.MinDigits}", CultureInfo.InvariantCulture)}";
                var snapshot = new PayslipSnapshot(
                    number, year, month, today, school, row.StaffNo, row.Name, row.Designation, row.DaysInMonth, row.PayableHalfDays,
                    row.Lines, row.Earnings, row.Deductions, row.Net);
                unit.Connection.Execute(
                    """
                    UPDATE payslip SET payslip_no = @number, print_snapshot_json = @json, updated_at = @now, updated_by = @by,
                        row_version = row_version + 1 WHERE id = @id;
                    """,
                    new { id = row.Id, number, json = JsonSerializer.Serialize(snapshot, Json), now = Now(), by = user.Id },
                    unit.Transaction);
            }

            unit.Connection.Execute(
                """
                UPDATE payroll_run SET status = 'FINAL', finalised_at = @now, finalised_by = @by, updated_at = @now, updated_by = @by,
                    row_version = row_version + 1 WHERE id = @id;
                """,
                new { id = run.Id, now = Now(), by = user.Id },
                unit.Transaction);
            unit.History.Add(user, new HistoryEntry(
                "FINALISE", "payroll_run", run.Id,
                OldValues: new { status = "DRAFT" },
                NewValues: new { status = "FINAL", month = text, people = rows.Count, netPaise = rows.Sum(row => row.Net.Paise) }));
            work.Commit();

            return Result.Success(true);
        });
    }

    public Result<bool> MarkPaid(long payslipId, DateOnly on, PaymentMode mode, string? reference, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (Query<(string Status, string Month, string? Number, long Earnings, long Deductions, string? PaidOn, string Name)>(
                    unit,
                    """
                    SELECT r.status, r.month, p.payslip_no, p.earnings_paise, p.deductions_paise, p.paid_on, s.full_name
                    FROM payslip p JOIN payroll_run r ON r.id = p.payroll_run_id JOIN staff s ON s.id = p.staff_id WHERE p.id = @payslipId;
                    """,
                    new { payslipId }).ToList() is not [var slip])
            {
                return Refuse<bool>(PayrollRules.NoPayslip);
            }

            if (slip.Status != "FINAL")
            {
                return Refuse<bool>(PayrollRules.NotFinal);
            }

            if (slip.PaidOn is not null)
            {
                return Refuse<bool>(PayrollRules.AlreadyPaid);
            }

            var net = slip.Earnings - slip.Deductions;
            var paidReference = reference;

            if (StartupCheck.IsClockWrong(DailyData.LastRecordAt(unit), clock.UtcNow))
            {
                return Refuse<bool>(PayrollRules.WrongClock);
            }

            if (net > 0)
            {
                if (mode == PaymentMode.Cash && Query<long>(
                    unit, "SELECT EXISTS (SELECT 1 FROM cash_day WHERE business_date >= @on AND reopened_at IS NULL);", new { on = Text(on) }).Single() == 1)
                {
                    return Refuse<bool>(PayrollRules.CashClosed);
                }

                // Every way of paying goes into the daily book on the day it was paid, on the paid-out line of that way (RULE-30).
                // A cheque counts as bank. The voucher of a cash payment is kept on the payslip.
                var voucher = SalaryExpense(unit, on, slip.Name, new Money(net), mode, reference, $"Salary {slip.Month}, payslip {slip.Number}", user);
                paidReference = mode == PaymentMode.Cash ? voucher : paidReference;
            }

            unit.EnsureOpen();
            unit.Connection.Execute(
                """
                UPDATE payslip SET paid_on = @on, paid_mode = @mode, paid_reference = @reference, updated_at = @now, updated_by = @by,
                    row_version = row_version + 1 WHERE id = @payslipId;
                """,
                new { payslipId, on = Text(on), mode = Code(mode), reference = paidReference, now = Now(), by = user.Id },
                unit.Transaction);
            unit.History.Add(user, new HistoryEntry(
                "PAY", "payslip", payslipId,
                NewValues: new { payslipNo = slip.Number, amountPaise = net, mode = Code(mode), date = Text(on) }));
            work.Commit();

            return Result.Success(true);
        });
    }

    private static string ExpenseMode(PaymentMode mode) => mode switch
    {
        PaymentMode.Cash => "CASH",
        PaymentMode.Upi => "UPI",
        _ => "BANK",
    };

    public Result<bool> UndoPaid(long payslipId, string reason, CurrentUser user)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (Query<(string Status, string? Number, long Earnings, long Deductions, string? PaidOn, string? Mode, string? Reference, string Month)>(
                    unit,
                    """
                    SELECT r.status, p.payslip_no, p.earnings_paise, p.deductions_paise, p.paid_on, p.paid_mode, p.paid_reference, r.month
                    FROM payslip p JOIN payroll_run r ON r.id = p.payroll_run_id WHERE p.id = @payslipId;
                    """,
                    new { payslipId }).ToList() is not [var slip])
            {
                return Refuse<bool>(PayrollRules.NoPayslip);
            }

            if (slip.PaidOn is null)
            {
                return Refuse<bool>(PayrollRules.NotPaid);
            }

            if (StartupCheck.IsClockWrong(DailyData.LastRecordAt(unit), clock.UtcNow))
            {
                return Refuse<bool>(PayrollRules.WrongClock);
            }

            // The daily book entry of this payment is found by its note, which names the month and the payslip.
            // Only the entries that are not cancelled yet: a payment taken back and made again has an older, cancelled entry with the same note.
            var expense = Query<(long Id, string Mode, string Voucher)>(
                unit, "SELECT id, mode, voucher_no FROM expense WHERE note = @note AND cancelled_at IS NULL;",
                new { note = $"Salary {slip.Month}, payslip {slip.Number}" }).ToList();

            // Cancelling a cash expense moves cash today, so a counted day would no longer match its count (RULE-30).
            if (expense.Any(one => one.Mode == "CASH")
                && Query<long>(
                    unit, "SELECT EXISTS (SELECT 1 FROM cash_day WHERE business_date >= @today AND reopened_at IS NULL);",
                    new { today = Text(clock.Today) }).Single() == 1)
            {
                return Refuse<bool>(PayrollRules.UndoClosed);
            }

            unit.EnsureOpen();

            foreach (var open in expense)
            {
                unit.Connection.Execute(
                    "UPDATE expense SET cancelled_at = @now, cancelled_by = @by, cancel_reason = @reason WHERE id = @id AND cancelled_at IS NULL;",
                    new { id = open.Id, now = Now(), by = user.Id, reason },
                    unit.Transaction);
                unit.History.Add(user, new HistoryEntry(
                    "CANCEL", "expense", open.Id, reason, new { status = "ACTIVE" },
                    new { status = "CANCELLED", voucherNo = open.Voucher, amountPaise = slip.Earnings - slip.Deductions }));
            }

            unit.Connection.Execute(
                """
                UPDATE payslip SET paid_on = NULL, paid_mode = NULL, paid_reference = NULL, updated_at = @now, updated_by = @by,
                    row_version = row_version + 1 WHERE id = @payslipId;
                """,
                new { payslipId, now = Now(), by = user.Id },
                unit.Transaction);
            unit.History.Add(user, new HistoryEntry(
                "UNPAY", "payslip", payslipId, reason,
                new { payslipNo = slip.Number, amountPaise = slip.Earnings - slip.Deductions, mode = slip.Mode, date = slip.PaidOn },
                new { payslipNo = slip.Number }));
            work.Commit();

            return Result.Success(true);
        });
    }

    // An expense in the daily book, in the category Salaries. The voucher number of a cash one is kept on the payslip.
    private string SalaryExpense(UnitOfWork unit, DateOnly on, string name, Money amount, PaymentMode mode, string? reference, string note, CurrentUser user)
    {
        unit.EnsureOpen();
        var category = Query<long>(unit, "SELECT id FROM expense_category WHERE name = 'Salaries';").SingleOrDefault();

        if (category == 0)
        {
            category = unit.Connection.ExecuteScalar<long>(
                "INSERT INTO expense_category (name, created_at, created_by) VALUES ('Salaries', @now, @by) RETURNING id;",
                new { now = Now(), by = user.Id },
                unit.Transaction);
            unit.History.Add(user, new HistoryEntry("ADD", "expense_category", category, NewValues: new { name = "Salaries" }));
        }

        var financial = FinancialYear.For(on);
        var yearId = Query<long>(unit, "SELECT id FROM financial_year WHERE start_date = @start;", new { start = Text(financial.Start) }).SingleOrDefault();

        if (yearId == 0)
        {
            yearId = unit.Connection.ExecuteScalar<long>(
                """
                INSERT INTO financial_year (label, start_date, end_date, created_at, created_by)
                VALUES (@label, @start, @end, @now, @by) RETURNING id;
                """,
                new { label = financial.Label, start = Text(financial.Start), end = Text(financial.End), now = Now(), by = user.Id },
                unit.Transaction);
            unit.History.Add(user, new HistoryEntry("ADD", "financial_year", yearId, NewValues: new { label = financial.Label }));
        }

        var next = unit.Numbers.Next("EXPENSE", financial.Label);
        var voucher = $"{financial.Label}/E-{next.Number.ToString($"D{next.MinDigits}", CultureInfo.InvariantCulture)}";
        var id = unit.Connection.ExecuteScalar<long>(
            """
            INSERT INTO expense (voucher_no, financial_year_id, expense_date, category_id, paid_to, amount_paise, mode, reference, note, created_at, created_by)
            VALUES (@voucher, @yearId, @on, @category, @name, @paise, @mode, @reference, @note, @now, @by) RETURNING id;
            """,
            new { voucher, yearId, on = Text(on), category, name, paise = amount.Paise, mode = ExpenseMode(mode), reference, note, now = Now(), by = user.Id },
            unit.Transaction);
        unit.History.Add(user, new HistoryEntry(
            "ADD", "expense", id,
            NewValues: new { voucherNo = voucher, category = "Salaries", amountPaise = amount.Paise, mode = ExpenseMode(mode), date = Text(on) }));

        return voucher;
    }

    public Result<bool> AddCorrection(long payslipId, string name, PartKind kind, Money amount, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (Query<(string Status, long Earnings, long Deductions, string Person)>(
                    unit,
                    """
                    SELECT r.status, p.earnings_paise, p.deductions_paise, s.full_name FROM payslip p JOIN payroll_run r ON r.id = p.payroll_run_id
                    JOIN staff s ON s.id = p.staff_id WHERE p.id = @payslipId;
                    """,
                    new { payslipId }).ToList() is not [var slip])
            {
                return Refuse<bool>(PayrollRules.NoPayslip);
            }

            if (slip.Status == "FINAL")
            {
                return Refuse<bool>(PayrollRules.RunIsFinal);
            }

            var earnings = slip.Earnings + (kind == PartKind.Earning ? amount.Paise : 0);
            var deductions = slip.Deductions + (kind == PartKind.Deduction ? amount.Paise : 0);

            unit.EnsureOpen();

            // Money taken back for an advance gives way first: it takes less, and the rest stays owed to the school (RULE-39).
            if (earnings - deductions < 0)
            {
                var deficit = deductions - earnings;
                var taken = Query<(long Id, long Paise)>(
                    unit, "SELECT id, amount_paise FROM payslip_line WHERE payslip_id = @payslipId AND advance_id IS NOT NULL ORDER BY id DESC;",
                    new { payslipId }).ToList();

                if (taken.Sum(one => one.Paise) < deficit)
                {
                    return Refuse<bool>(PayrollRules.NegativeNet);
                }

                foreach (var one in taken.TakeWhile(_ => deficit > 0))
                {
                    var cut = Math.Min(one.Paise, deficit);
                    deficit -= cut;
                    deductions -= cut;
                    unit.Connection.Execute(
                        cut == one.Paise ? "DELETE FROM payslip_line WHERE id = @id;" : "UPDATE payslip_line SET amount_paise = amount_paise - @cut WHERE id = @id;",
                        new { id = one.Id, cut },
                        unit.Transaction);
                }
            }

            var code = kind == PartKind.Earning ? "EARNING" : "DEDUCTION";
            var id = unit.Connection.ExecuteScalar<long>(
                "INSERT INTO payslip_line (payslip_id, name, kind, amount_paise) VALUES (@payslipId, @name, @code, @paise) RETURNING id;",
                new { payslipId, name, code, paise = amount.Paise },
                unit.Transaction);
            unit.Connection.Execute(
                "UPDATE payslip SET earnings_paise = @earnings, deductions_paise = @deductions, updated_at = @now, updated_by = @by, row_version = row_version + 1 WHERE id = @payslipId;",
                new { payslipId, earnings, deductions, now = Now(), by = user.Id },
                unit.Transaction);
            unit.History.Add(user, new HistoryEntry(
                "ADD", "payslip_line", id, NewValues: new { name, kind = code, amountPaise = amount.Paise, staffName = slip.Person }));
            work.Commit();

            return Result.Success(true);
        });
    }

    public Result<bool> RemoveCorrection(long lineId, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (Query<(long PayslipId, string Name, string Kind, long Paise, long? Component, long? Advance, string Status)>(
                    unit,
                    """
                    SELECT l.payslip_id, l.name, l.kind, l.amount_paise, l.component_id, l.advance_id, r.status
                    FROM payslip_line l JOIN payslip p ON p.id = l.payslip_id JOIN payroll_run r ON r.id = p.payroll_run_id WHERE l.id = @lineId;
                    """,
                    new { lineId }).ToList() is not [var line])
            {
                return Refuse<bool>(PayrollRules.NoLine);
            }

            if (line.Status == "FINAL")
            {
                return Refuse<bool>(PayrollRules.RunIsFinal);
            }

            if (line.Component is not null || line.Advance is not null)
            {
                return Refuse<bool>(PayrollRules.NotCorrection);
            }

            var slip = Query<(long Earnings, long Deductions, string Person)>(
                unit, "SELECT p.earnings_paise, p.deductions_paise, s.full_name FROM payslip p JOIN staff s ON s.id = p.staff_id WHERE p.id = @id;",
                new { id = line.PayslipId }).Single();
            var earnings = slip.Earnings - (line.Kind == "EARNING" ? line.Paise : 0);
            var deductions = slip.Deductions - (line.Kind == "DEDUCTION" ? line.Paise : 0);

            if (earnings - deductions < 0)
            {
                return Refuse<bool>(PayrollRules.NegativeNet);
            }

            unit.EnsureOpen();
            unit.Connection.Execute("DELETE FROM payslip_line WHERE id = @lineId;", new { lineId }, unit.Transaction);
            unit.Connection.Execute(
                "UPDATE payslip SET earnings_paise = @earnings, deductions_paise = @deductions, updated_at = @now, updated_by = @by, row_version = row_version + 1 WHERE id = @id;",
                new { id = line.PayslipId, earnings, deductions, now = Now(), by = user.Id },
                unit.Transaction);
            unit.History.Add(user, new HistoryEntry(
                "REMOVE", "payslip_line", lineId, OldValues: new { name = line.Name, kind = line.Kind, amountPaise = line.Paise, staffName = slip.Person }));
            work.Commit();

            return Result.Success(true);
        });
    }

    public Result<IReadOnlyList<PayslipPrint>> ForPrint(int year, int month, IReadOnlyList<long>? staffIds) => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;
        var rows = Query<(long StaffId, string Json)>(
                unit,
                """
                SELECT p.staff_id, p.print_snapshot_json FROM payslip p JOIN payroll_run r ON r.id = p.payroll_run_id
                JOIN staff s ON s.id = p.staff_id
                WHERE r.month = @month AND r.status = 'FINAL' AND p.print_snapshot_json IS NOT NULL
                ORDER BY s.full_name COLLATE NOCASE, s.id;
                """,
                new { month = MonthText(year, month) })
            .Where(row => staffIds is null || staffIds.Contains(row.StaffId))
            .ToList();
        var snapshots = rows.Select(row => JsonSerializer.Deserialize<PayslipSnapshot>(row.Json, Json)!).ToList();
        var logo = snapshots.FirstOrDefault()?.School.LogoId is { } id
            ? Query<byte[]?>(unit, "SELECT content FROM attachment WHERE id = @id;", new { id }).SingleOrDefault()
            : null;

        return Result.Success<IReadOnlyList<PayslipPrint>>([.. snapshots.Select(snapshot => new PayslipPrint(snapshot, logo))]);
    });

    public Result<IReadOnlyList<StaffPayslipRow>> OfStaff(long staffId) => _work.Run(work => Result.Success<IReadOnlyList<StaffPayslipRow>>(
        [.. Query<(string Month, string Status, string? Number, long Earnings, long Deductions, string? PaidOn, string? Mode)>(
                (UnitOfWork)work,
                """
                SELECT r.month, r.status, p.payslip_no, p.earnings_paise, p.deductions_paise, p.paid_on, p.paid_mode
                FROM payslip p JOIN payroll_run r ON r.id = p.payroll_run_id WHERE p.staff_id = @staffId ORDER BY r.month DESC;
                """,
                new { staffId })
            .Select(row => new StaffPayslipRow(
                int.Parse(row.Month[..4], CultureInfo.InvariantCulture), int.Parse(row.Month[5..], CultureInfo.InvariantCulture),
                row.Number ?? string.Empty, new Money(row.Earnings), new Money(row.Deductions), new Money(row.Earnings - row.Deductions),
                row.PaidOn is null ? null : Date(row.PaidOn), row.Mode is null ? null : ModeOf(row.Mode), row.Status == "FINAL"))]));

    public Result<IReadOnlyList<SalaryRegisterRow>> Register(DateOnly from, DateOnly to) => _work.Run(work => Result.Success<IReadOnlyList<SalaryRegisterRow>>(
        [.. Query<(string Month, string No, string Name, string Number, long Days, long Half, long Earnings, long Deductions, string? PaidOn, string? Mode)>(
                (UnitOfWork)work,
                """
                SELECT r.month, s.staff_no, s.full_name, p.payslip_no, p.days_in_month, p.payable_half_days, p.earnings_paise,
                    p.deductions_paise, p.paid_on, p.paid_mode
                FROM payslip p JOIN payroll_run r ON r.id = p.payroll_run_id JOIN staff s ON s.id = p.staff_id
                WHERE r.status = 'FINAL' AND r.month BETWEEN @from AND @to
                ORDER BY r.month, s.full_name COLLATE NOCASE, s.id;
                """,
                new { from = Text(from)[..7], to = Text(to)[..7] })
            .Select(row => new SalaryRegisterRow(
                int.Parse(row.Month[..4], CultureInfo.InvariantCulture), int.Parse(row.Month[5..], CultureInfo.InvariantCulture), row.No, row.Name,
                row.Number, (int)row.Days, (int)row.Half, new Money(row.Earnings), new Money(row.Deductions),
                new Money(row.Earnings - row.Deductions), row.PaidOn is null ? null : Date(row.PaidOn), row.Mode is null ? null : ModeOf(row.Mode)))]));

    public Result<IReadOnlyList<AdvanceReportRow>> Advances(DateOnly from, DateOnly to) => _work.Run(work => Result.Success<IReadOnlyList<AdvanceReportRow>>(
        [.. Query<(string Day, string No, string Name, long Amount, long Monthly, long Recovered, string? Cancelled)>(
                (UnitOfWork)work,
                """
                SELECT a.advance_date, s.staff_no, s.full_name, a.amount_paise, a.monthly_recovery_paise, ifnull((
                    SELECT sum(l.amount_paise) FROM payslip_line l JOIN payslip p ON p.id = l.payslip_id
                    JOIN payroll_run r ON r.id = p.payroll_run_id WHERE l.advance_id = a.id AND r.status = 'FINAL'), 0), a.cancelled_at
                FROM staff_advance a JOIN staff s ON s.id = a.staff_id
                WHERE a.advance_date BETWEEN @from AND @to ORDER BY a.advance_date, a.id;
                """,
                new { from = Text(from), to = Text(to) })
            .Select(row => new AdvanceReportRow(
                Date(row.Day), row.No, row.Name, new Money(row.Amount), new Money(row.Monthly), new Money(row.Recovered),
                row.Cancelled is null ? new Money(row.Amount - row.Recovered) : Money.Zero, row.Cancelled is not null))]));

    private static string Code(PaymentMode mode) => mode switch
    {
        PaymentMode.Cash => "CASH",
        PaymentMode.Upi => "UPI",
        PaymentMode.Cheque => "CHEQUE",
        PaymentMode.Bank => "BANK",
        _ => throw new ArgumentOutOfRangeException(nameof(mode)),
    };

    private static PaymentMode ModeOf(string code) => code switch
    {
        "CASH" => PaymentMode.Cash,
        "UPI" => PaymentMode.Upi,
        "CHEQUE" => PaymentMode.Cheque,
        _ => PaymentMode.Bank,
    };
}
