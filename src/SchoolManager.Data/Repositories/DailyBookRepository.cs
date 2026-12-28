using System.Globalization;
using Dapper;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.DailyBook;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Data.Backup;
using SchoolManager.Data.Connection;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Time;

namespace SchoolManager.Data.Repositories;

/// <summary>
/// The daily book, its expenses and its cash movements (RULE-30, RULE-31, TBL-38 to TBL-40). An entry that is
/// cancelled stays where it was. Its money comes back, or goes out again, on the day it is cancelled, so the
/// book of an earlier day, which may be counted already, never changes (TEST-107).
/// </summary>
public sealed partial class DailyBookRepository(DbConnectionFactory connections, IClock clock) : IDailyBookStore
{
    private const string Dates = "yyyy-MM-dd";

    private readonly UnitOfWorkFactory _work = new(connections, clock);

    public Result<DailyBookDay> Read(DateOnly date, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work => Result.Success(Day((UnitOfWork)work, date, user)));
    }

    public Result<IReadOnlyList<DailyBookDay>> ReadDays(DateOnly from, DateOnly to, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        // Not the lock that saves wait for: a year takes a moment, and fees go on being collected (BUG-213).
        return DatabaseGuard.Run(() =>
        {
            using var unit = new UnitOfWork(connections, clock, reading: true);
            var receiptsCancelled = CancelledDays(
                unit, "SELECT status_at FROM receipt WHERE status = 'CANCELLED' AND status_at IS NOT NULL;");
            var dates = from == to ? [from] : BusyDays(unit, from, to, receiptsCancelled);
            var days = new List<DailyBookDay>(dates.Count);
            Money? carried = null;

            // Every day with cash in or out is in the list, so each one starts where the day before it ended.
            foreach (var date in dates)
            {
                var day = Day(unit, date, user, carried, receiptsCancelled.Contains(date));
                carried = day.Count?.Counted ?? day.Expected;
                days.Add(day);
            }

            return Result.Success<IReadOnlyList<DailyBookDay>>(days);
        });
    }

    public Result<IReadOnlyList<ExpenseCategory>> Categories() => _work.Run(work => Result.Success<IReadOnlyList<ExpenseCategory>>(
        [.. Query<(long Id, string Name)>(
                (UnitOfWork)work, "SELECT id, name FROM expense_category WHERE is_active = 1 ORDER BY id;")
            .Select(row => new ExpenseCategory(row.Id, row.Name))]));

    public Result<SavedExpense> AddExpense(NewExpense expense, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(expense);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (IsClockWrong(unit))
            {
                return Refuse<SavedExpense>(StartupCheck.ClockWrong);
            }

            if (expense.Date > clock.Today)
            {
                return Refuse<SavedExpense>(DailyBookRules.FutureDate);
            }

            if (Query<string>(unit, "SELECT name FROM expense_category WHERE id = @id AND is_active = 1;", new { id = expense.CategoryId })
                    .SingleOrDefault() is not { } category)
            {
                return Refuse<SavedExpense>(DailyBookRules.NoCategoryFound);
            }

            if (expense.Mode == PaymentMode.Cash && IsCashClosed(unit, expense.Date))
            {
                return Refuse<SavedExpense>(DailyBookRules.CountClosed);
            }

            var financial = FinancialYear.For(expense.Date);
            var financialId = FinancialYearId(unit, financial, user);
            var next = unit.Numbers.Next("EXPENSE", financial.Label);
            var voucher = $"{financial.Label}/E-{next.Number.ToString($"D{next.MinDigits}", CultureInfo.InvariantCulture)}";
            unit.EnsureOpen();
            var id = Query<long>(
                unit,
                """
                INSERT INTO expense (voucher_no, financial_year_id, expense_date, category_id, paid_to, amount_paise, mode,
                    reference, note, created_at, created_by)
                VALUES (@voucher, @financialId, @on, @CategoryId, @PaidTo, @paise, @mode, @Reference, @Note, @now, @user)
                RETURNING id;
                """,
                new
                {
                    voucher,
                    financialId,
                    on = Text(expense.Date),
                    expense.CategoryId,
                    expense.PaidTo,
                    paise = expense.Amount.Paise,
                    mode = Code(expense.Mode),
                    expense.Reference,
                    expense.Note,
                    now = Now(),
                    user = user.Id,
                }).Single();

            // Who was paid is not in the history: it can be a person's name.
            unit.History.Add(user, new HistoryEntry(
                "ADD",
                "expense",
                id,
                NewValues: new { voucherNo = voucher, category, amountPaise = expense.Amount.Paise, mode = Code(expense.Mode), date = Text(expense.Date) }));
            work.Commit();

            return Result.Success(new SavedExpense(id, voucher));
        });
    }

    public Result<long> AddMovement(NewCashMovement movement, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(movement);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (IsClockWrong(unit))
            {
                return Refuse<long>(StartupCheck.ClockWrong);
            }

            if (IsCashClosed(unit, clock.Today))
            {
                return Refuse<long>(DailyBookRules.MoveClosed);
            }

            unit.EnsureOpen();
            var id = Query<long>(
                unit,
                """
                INSERT INTO cash_movement (movement_date, kind, amount_paise, note, created_at, created_by)
                VALUES (@on, @kind, @paise, @Note, @now, @user) RETURNING id;
                """,
                new { on = Text(clock.Today), kind = Code(movement.Kind), paise = movement.Amount.Paise, movement.Note, now = Now(), user = user.Id })
                .Single();
            unit.History.Add(user, new HistoryEntry(
                "ADD", "cash_movement", id, NewValues: new { kind = Code(movement.Kind), amountPaise = movement.Amount.Paise, date = Text(clock.Today) }));
            work.Commit();

            return Result.Success(id);
        });
    }

    public Result<bool> CancelExpense(long id, string reason, CurrentUser user) => Cancel("expense", "voucher_no", "mode", id, reason, user);

    public Result<bool> CancelMovement(long id, string reason, CurrentUser user) =>
        Cancel("cash_movement", "''", "'CASH'", id, reason, user);

    private static string Code(PaymentMode mode) => mode switch
    {
        PaymentMode.Cash => "CASH",
        PaymentMode.Upi => "UPI",
        PaymentMode.Cheque => "CHEQUE",
        PaymentMode.Card => "CARD",
        PaymentMode.Bank => "BANK",
        _ => throw new ArgumentOutOfRangeException(nameof(mode)),
    };

    private static PaymentMode ModeOf(string code) => Enum.GetValues<PaymentMode>().Single(mode => Code(mode) == code);

    private static string Code(MovementKind kind) => kind switch
    {
        MovementKind.ToBank => "TO_BANK",
        MovementKind.Added => "ADDED",
        MovementKind.TakenByOwner => "TAKEN_BY_OWNER",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static MovementKind KindOf(string code) => Enum.GetValues<MovementKind>().Single(kind => Code(kind) == code);

    private static Result<T> Refuse<T>(string message) => Result.Failure<T>(new AppError(AppErrorKind.Rule, message));

    private static IEnumerable<T> Query<T>(UnitOfWork unit, string sql, object? values = null) =>
        unit.Connection.Query<T>(sql, values, unit.Transaction);

    private static string Text(DateOnly date) => date.ToString(Dates, CultureInfo.InvariantCulture);

    private static DateOnly Date(string text) => DateOnly.ParseExact(text, Dates, CultureInfo.InvariantCulture);

    /// <summary>The PC's date at the moment a row was saved.</summary>
    private static DateOnly Local(string utc) => DateOnly.FromDateTime(
        TimeZoneInfo.ConvertTime(DateTimeOffset.Parse(utc, CultureInfo.InvariantCulture), TimeZoneInfo.Local).DateTime);

    private string Now() => clock.UtcNow.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private bool IsClockWrong(UnitOfWork unit) => StartupCheck.IsClockWrong(DailyData.LastRecordAt(unit), clock.UtcNow);

    // No new cash on or before the day of the latest count: it would be in no expected total (DEC-96).
    private static bool IsCashClosed(UnitOfWork unit, DateOnly day) => Query<long>(
        unit,
        "SELECT EXISTS (SELECT 1 FROM cash_day WHERE business_date >= @on AND reopened_at IS NULL);",
        new { on = Text(day) }).Single() == 1;

    private static bool IsDayClosed(UnitOfWork unit, DateOnly day) => Query<long>(
        unit,
        "SELECT EXISTS (SELECT 1 FROM cash_day WHERE business_date = @on AND reopened_at IS NULL);",
        new { on = Text(day) }).Single() == 1;

    private long FinancialYearId(UnitOfWork unit, FinancialYear year, CurrentUser user)
    {
        var row = new { year.Label, start = Text(year.Start), end = Text(year.End), user = user.Id };

        if (Query<long>(unit, "SELECT id FROM financial_year WHERE start_date = @start;", row).ToList() is [var id])
        {
            return id;
        }

        unit.EnsureOpen();
        var made = unit.Connection.ExecuteScalar<long>(
            """
            INSERT INTO financial_year (label, start_date, end_date, created_at, created_by)
            VALUES (@Label, @start, @end, @now, @user) RETURNING id;
            """,
            new { row.Label, row.start, row.end, row.user, now = Now() },
            unit.Transaction);
        unit.History.Add(user, new HistoryEntry("ADD", "financial_year", made, NewValues: new { label = year.Label }));
        return made;
    }

    private Result<bool> Cancel(string table, string number, string mode, long id, string reason, CurrentUser user)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            // "The same day" means nothing while the PC's date is wrong (RULE-23).
            if (IsClockWrong(unit))
            {
                return Refuse<bool>(StartupCheck.ClockWrong);
            }

            if (Query<(string Number, long Paise, string MadeAt, string? CancelledAt, string Mode)>(
                    unit,
                    $"SELECT {number}, amount_paise, created_at, cancelled_at, {mode} FROM {table} WHERE id = @id;",
                    new { id }).ToList() is not [var row])
            {
                return Refuse<bool>(DailyBookRules.NotFound);
            }

            if (DailyBookRules.CancelRefusal(user, row.CancelledAt is not null, Local(row.MadeAt), clock.Today) is { } refusal)
            {
                return Refuse<bool>(refusal);
            }

            // A salary payment is taken back from its payslip, so the register and the book never disagree.
            if (table == "expense" && Query<long>(
                    unit,
                    """
                    SELECT EXISTS (SELECT 1 FROM expense e JOIN payslip p ON p.paid_on IS NOT NULL JOIN payroll_run r ON r.id = p.payroll_run_id
                        WHERE e.id = @id AND e.note = 'Salary ' || r.month || ', payslip ' || p.payslip_no);
                    """,
                    new { id }).Single() == 1)
            {
                return Refuse<bool>(DailyBookRules.SalaryEntry);
            }

            // Cancelling moves cash today, so a counted day would no longer match its count (RULE-30).
            if (row.Mode == Code(PaymentMode.Cash) && IsDayClosed(unit, clock.Today))
            {
                return Refuse<bool>(DailyBookRules.CancelClosed);
            }

            unit.EnsureOpen();
            unit.Connection.Execute(
                $"UPDATE {table} SET cancelled_at = @now, cancelled_by = @user, cancel_reason = @reason WHERE id = @id AND cancelled_at IS NULL;",
                new { id, now = Now(), user = user.Id, reason },
                unit.Transaction);
            unit.History.Add(user, new HistoryEntry(
                "CANCEL",
                table,
                id,
                reason,
                new { status = "ACTIVE" },
                new { status = "CANCELLED", voucherNo = row.Number, amountPaise = row.Paise }));
            work.Commit();

            return Result.Success(true);
        });
    }

    // The dates of a period with anything in their book, so that a long period is not read day by day.
    private static List<DateOnly> BusyDays(UnitOfWork unit, DateOnly from, DateOnly to, HashSet<DateOnly> receiptsCancelled)
    {
        var days = Query<string>(
                unit,
                """
                SELECT day FROM (
                    SELECT receipt_date AS day FROM receipt
                    UNION SELECT refund_date FROM refund
                    UNION SELECT expense_date FROM expense
                    UNION SELECT advance_date FROM staff_advance
                    UNION SELECT movement_date FROM cash_movement
                    UNION SELECT event_date FROM cheque_event WHERE to_status = 'CLEARED' OR from_status = 'CLEARED'
                    UNION SELECT business_date FROM cash_day WHERE reopened_at IS NULL)
                WHERE day BETWEEN @from AND @to;
                """,
                new { from = Text(from), to = Text(to) })
            .Select(Date)
            .ToHashSet();

        // The PC's date of a cancelling, worked out as for the book of one day.
        days.UnionWith(receiptsCancelled
            .Concat(CancelledDays(
                unit,
                """
                SELECT cancelled_at FROM expense WHERE cancelled_at IS NOT NULL
                UNION ALL SELECT cancelled_at FROM staff_advance WHERE cancelled_at IS NOT NULL
                UNION ALL SELECT cancelled_at FROM cash_movement WHERE cancelled_at IS NOT NULL;
                """))
            .Where(day => day >= from && day <= to));

        return [.. days.Order()];
    }

    private static HashSet<DateOnly> CancelledDays(UnitOfWork unit, string sql) =>
        Query<string>(unit, sql).Select(Local).ToHashSet();

    // ---- One day ----

    /// <param name="carried">The opening cash, if the day before is already worked out.</param>
    /// <param name="receiptsCancelled">False if no receipt was cancelled on this day, so none has to be looked for.</param>
    private DailyBookDay Day(
        UnitOfWork unit, DateOnly date, CurrentUser user, Money? carried = null, bool receiptsCancelled = true)
    {
        var on = Text(date);
        var lines = new List<(BookEntry Entry, CashKind? Cash)>();
        var closed = Query<(long Opening, long Counted, long Gap, string? Note)>(
                unit,
                "SELECT opening_paise, counted_paise, gap_paise, gap_note FROM cash_day WHERE business_date = @on AND reopened_at IS NULL;",
                new { on })
            .Select(row => (row.Opening, Count: new CashCount(new Money(row.Counted), new Money(row.Gap), row.Note)))
            .Cast<(long Opening, CashCount Count)?>()
            .SingleOrDefault();

        // A closed day keeps the opening it was counted with. An open one carries the last count forward.
        var opening = closed is { } saved ? new Money(saved.Opening) : carried ?? Carried(unit, date);
        var upi = new ModeTotals(Money.Zero, Money.Zero);
        var card = upi;
        var bank = upi;
        var cleared = Money.Zero;
        var pending = Money.Zero;

        // What came in, and what was paid out, by a way that does not touch the box.
        void Take(PaymentMode mode, Money received, Money paidOut = default)
        {
            ModeTotals Add(ModeTotals to) => new(to.Received + received, to.PaidOut + paidOut);

            switch (mode)
            {
                case PaymentMode.Upi:
                    upi = Add(upi);
                    break;
                case PaymentMode.Card:
                    card = Add(card);
                    break;
                case PaymentMode.Bank:
                    bank = Add(bank);
                    break;
            }
        }

        // A cheque given to a member of staff leaves the bank, so it counts with the bank (DEC-137).
        static PaymentMode Counted(PaymentMode mode) => mode == PaymentMode.Cheque ? PaymentMode.Bank : mode;

        // The cancelled ones are looked for in a wider range of times, and then by the PC's date.
        var from = Text(date.AddDays(-1));
        var to = Text(date.AddDays(2));

        // Money in by receipt.
        foreach (var row in Query<(long Id, string Number, string Mode, long Paise, string Status, string? StatusAt, string Student, long Settled)>(
            unit,
            """
            SELECT r.id, r.receipt_no, r.mode, r.total_paise, r.status, r.status_at, s.full_name,
                (SELECT count(*) FROM cheque_event e WHERE e.receipt_id = r.id AND e.to_status IN ('CLEARED', 'BOUNCED')
                    AND e.event_date <= @on)
            FROM receipt r JOIN student s ON s.id = r.student_id WHERE r.receipt_date = @on ORDER BY r.id;
            """,
            new { on }))
        {
            var mode = ModeOf(row.Mode);
            var amount = new Money(row.Paise);

            if (mode == PaymentMode.Cheque)
            {
                var gone = row.Status == "CANCELLED" && Local(row.StatusAt!) <= date;

                if (row.Settled == 0 && !gone)
                {
                    pending += amount;
                    lines.Add((new BookEntry(BookSource.Receipt, row.Id, row.Number, row.Student, mode, amount, true, false, false, "Pending"), null));
                }

                continue;
            }

            Take(mode, amount);
            lines.Add((
                new BookEntry(BookSource.Receipt, row.Id, row.Number, row.Student, mode, amount, true, mode == PaymentMode.Cash, false, string.Empty),
                mode == PaymentMode.Cash ? CashKind.Receipt : null));
        }

        // Cheques that cleared today, whenever they were received.
        foreach (var row in Query<(long Id, string Number, long Paise, string Student)>(
            unit,
            """
            SELECT r.id, r.receipt_no, r.total_paise, s.full_name
            FROM cheque_event e JOIN receipt r ON r.id = e.receipt_id JOIN student s ON s.id = r.student_id
            WHERE e.to_status = 'CLEARED' AND e.event_date = @on ORDER BY e.id;
            """,
            new { on }))
        {
            cleared += new Money(row.Paise);
            lines.Add((new BookEntry(BookSource.Receipt, row.Id, row.Number, row.Student, PaymentMode.Cheque, new Money(row.Paise), true, false, false, "Cleared"), null));
        }

        // A cleared cheque that bounced after all, on the day it did.
        foreach (var row in Query<(long Id, string Number, long Paise, string Student)>(
            unit,
            """
            SELECT r.id, r.receipt_no, r.total_paise, s.full_name
            FROM cheque_event e JOIN receipt r ON r.id = e.receipt_id JOIN student s ON s.id = r.student_id
            WHERE e.from_status = 'CLEARED' AND e.to_status = 'BOUNCED' AND e.event_date = @on ORDER BY e.id;
            """,
            new { on }))
        {
            cleared -= new Money(row.Paise);
            lines.Add((new BookEntry(BookSource.Receipt, row.Id, row.Number, row.Student, PaymentMode.Cheque, new Money(row.Paise), false, false, true, "Bounced"), null));
        }

        // Money paid back.
        foreach (var row in Query<(long Id, string Number, string Mode, long Paise, string Student)>(
            unit,
            """
            SELECT f.id, f.voucher_no, f.mode, f.total_paise, s.full_name
            FROM refund f JOIN receipt r ON r.id = f.receipt_id JOIN student s ON s.id = r.student_id
            WHERE f.refund_date = @on ORDER BY f.id;
            """,
            new { on }))
        {
            var mode = ModeOf(row.Mode);
            Take(mode, Money.Zero, new Money(row.Paise));
            lines.Add((
                new BookEntry(BookSource.Refund, row.Id, row.Number, row.Student, mode, new Money(row.Paise), false, mode == PaymentMode.Cash, false, string.Empty),
                mode == PaymentMode.Cash ? CashKind.Refund : null));
        }

        // Money paid out. Who was paid is shown to those who may see the book.
        foreach (var row in Query<(long Id, string Number, string Mode, long Paise, string PaidTo, string Category, string MadeAt, string? CancelledAt)>(
            unit,
            """
            SELECT e.id, e.voucher_no, e.mode, e.amount_paise, e.paid_to, c.name, e.created_at, e.cancelled_at
            FROM expense e JOIN expense_category c ON c.id = e.category_id WHERE e.expense_date = @on ORDER BY e.id;
            """,
            new { on }))
        {
            var mode = ModeOf(row.Mode);
            var gone = row.CancelledAt is not null && Local(row.CancelledAt) <= date;
            Take(mode, Money.Zero, new Money(row.Paise));
            lines.Add((
                new BookEntry(
                    BookSource.Expense, row.Id, row.Number, $"{row.Category}: {row.PaidTo}", mode, new Money(row.Paise), false, mode == PaymentMode.Cash,
                    false, gone ? "Cancelled" : string.Empty,
                    DailyBookRules.CancelRefusal(user, row.CancelledAt is not null, Local(row.MadeAt), clock.Today)),
                mode == PaymentMode.Cash ? CashKind.Expense : null));
        }

        // Advances given to staff. The line cannot be cancelled here: that is done on the staff page.
        foreach (var row in Query<(long Id, string Mode, long Paise, string Staff, string? CancelledAt)>(
            unit,
            """
            SELECT a.id, a.mode, a.amount_paise, s.full_name, a.cancelled_at
            FROM staff_advance a JOIN staff s ON s.id = a.staff_id WHERE a.advance_date = @on ORDER BY a.id;
            """,
            new { on }))
        {
            var mode = ModeOf(row.Mode);
            var gone = row.CancelledAt is not null && Local(row.CancelledAt) <= date;
            Take(Counted(mode), Money.Zero, new Money(row.Paise));
            lines.Add((
                new BookEntry(
                    BookSource.StaffAdvance, row.Id, string.Empty, $"Advance: {row.Staff}", mode, new Money(row.Paise), false, mode == PaymentMode.Cash,
                    false, gone ? "Cancelled" : string.Empty),
                mode == PaymentMode.Cash ? CashKind.Advance : null));
        }

        // Cash that moved.
        foreach (var row in Query<(long Id, string Kind, long Paise, string? Note, string MadeAt, string? CancelledAt)>(
            unit,
            """
            SELECT id, kind, amount_paise, note, created_at, cancelled_at FROM cash_movement WHERE movement_date = @on ORDER BY id;
            """,
            new { on }))
        {
            var kind = KindOf(row.Kind);
            var gone = row.CancelledAt is not null && Local(row.CancelledAt) <= date;
            lines.Add((
                new BookEntry(
                    BookSource.CashMovement, row.Id, string.Empty, Words(kind, row.Note), PaymentMode.Cash, new Money(row.Paise), kind == MovementKind.Added, true,
                    false, gone ? "Cancelled" : string.Empty,
                    DailyBookRules.CancelRefusal(user, row.CancelledAt is not null, Local(row.MadeAt), clock.Today)),
                kind switch { MovementKind.ToBank => CashKind.ToBank, MovementKind.Added => CashKind.Added, _ => CashKind.TakenByOwner }));
        }

        // What was cancelled today, whenever it was made: its money comes back or goes out again today.
        var cancelled = !receiptsCancelled ? [] : Query<(long Id, string Number, string Mode, long Paise, string Student, string StatusAt, long Cleared)>(
            unit,
            """
            SELECT r.id, r.receipt_no, r.mode, r.total_paise, s.full_name, r.status_at,
                (SELECT count(*) FROM cheque_event e WHERE e.receipt_id = r.id AND e.to_status = 'CLEARED' AND e.event_date <= @on)
            FROM receipt r JOIN student s ON s.id = r.student_id
            WHERE r.status = 'CANCELLED' AND r.status_at >= @from AND r.status_at < @to ORDER BY r.status_at, r.id;
            """,
            new { on, from, to }).Where(row => Local(row.StatusAt) == date);

        foreach (var row in cancelled)
        {
            var mode = ModeOf(row.Mode);
            var amount = new Money(row.Paise);

            if (mode == PaymentMode.Cheque)
            {
                if (row.Cleared == 0)
                {
                    continue;
                }

                cleared -= amount;
            }
            else
            {
                Take(mode, new Money(-row.Paise));
            }

            lines.Add((
                new BookEntry(BookSource.Receipt, row.Id, row.Number, row.Student, mode, amount, false, mode == PaymentMode.Cash, true, "Cancelled"),
                mode == PaymentMode.Cash ? CashKind.ReceiptCancelled : null));
        }

        foreach (var row in Query<(long Id, string Number, string Mode, long Paise, string Category, string CancelledAt)>(
            unit,
            """
            SELECT e.id, e.voucher_no, e.mode, e.amount_paise, c.name, e.cancelled_at
            FROM expense e JOIN expense_category c ON c.id = e.category_id
            WHERE e.cancelled_at >= @from AND e.cancelled_at < @to ORDER BY e.cancelled_at, e.id;
            """,
            new { from, to }).Where(row => Local(row.CancelledAt) == date))
        {
            var mode = ModeOf(row.Mode);
            Take(mode, Money.Zero, new Money(-row.Paise));
            lines.Add((
                new BookEntry(BookSource.Expense, row.Id, row.Number, row.Category, mode, new Money(row.Paise), true, mode == PaymentMode.Cash, true, "Cancelled"),
                mode == PaymentMode.Cash ? CashKind.ExpenseCancelled : null));
        }

        foreach (var row in Query<(long Id, string Mode, long Paise, string Staff, string CancelledAt)>(
            unit,
            """
            SELECT a.id, a.mode, a.amount_paise, s.full_name, a.cancelled_at
            FROM staff_advance a JOIN staff s ON s.id = a.staff_id
            WHERE a.cancelled_at >= @from AND a.cancelled_at < @to ORDER BY a.cancelled_at, a.id;
            """,
            new { from, to }).Where(row => Local(row.CancelledAt) == date))
        {
            var mode = ModeOf(row.Mode);
            Take(Counted(mode), Money.Zero, new Money(-row.Paise));
            lines.Add((
                new BookEntry(BookSource.StaffAdvance, row.Id, string.Empty, $"Advance: {row.Staff}", mode, new Money(row.Paise), true, mode == PaymentMode.Cash, true, "Cancelled"),
                mode == PaymentMode.Cash ? CashKind.AdvanceCancelled : null));
        }

        foreach (var row in Query<(long Id, string Kind, long Paise, string? Note, string CancelledAt)>(
            unit,
            """
            SELECT id, kind, amount_paise, note, cancelled_at FROM cash_movement
            WHERE cancelled_at >= @from AND cancelled_at < @to ORDER BY cancelled_at, id;
            """,
            new { from, to }).Where(row => Local(row.CancelledAt) == date))
        {
            var kind = KindOf(row.Kind);
            lines.Add((
                new BookEntry(
                    BookSource.CashMovement, row.Id, string.Empty, Words(kind, row.Note), PaymentMode.Cash, new Money(row.Paise), kind != MovementKind.Added, true,
                    true, "Cancelled"),
                kind switch { MovementKind.ToBank => CashKind.ToBankCancelled, MovementKind.Added => CashKind.AddedCancelled, _ => CashKind.TakenByOwnerCancelled }));
        }

        var cash = lines.Where(line => line.Cash is not null).Select(line => new CashEntry(line.Cash!.Value, line.Entry.Amount)).ToList();

        return new DailyBookDay(
            date, opening, [.. lines.Select(line => line.Entry)], CashBook.In(cash), CashBook.Out(cash), CashBook.Expected(opening, cash),
            upi, card, bank, cleared, pending, closed?.Count);
    }

    private static string Words(MovementKind kind, string? note) =>
        string.IsNullOrEmpty(note) ? DailyBookRules.Name(kind) : $"{DailyBookRules.Name(kind)}: {note}";
}
