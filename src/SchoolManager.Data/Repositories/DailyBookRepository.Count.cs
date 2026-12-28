using Dapper;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.DailyBook;
using SchoolManager.Application.Security;
using SchoolManager.Data.Connection;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Data.Repositories;

/// <summary>Counting the cash (RULE-30, TBL-41), and the cash carried into a day that is not counted (DEC-94).</summary>
public sealed partial class DailyBookRepository
{
    public Result<CashCount> CloseDay(NewCount count, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(count);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (IsClockWrong(unit))
            {
                return Refuse<CashCount>(StartupCheck.ClockWrong);
            }

            if (count.Date > clock.Today)
            {
                return Refuse<CashCount>(DailyBookRules.FutureDate);
            }

            if (IsDayClosed(unit, count.Date))
            {
                return Refuse<CashCount>(CountCashRules.AlreadyClosed);
            }

            // Worked out again inside this transaction, so that what is saved agrees with the book.
            var day = Day(unit, count.Date, user);
            var gap = CashBook.Gap(day.Expected, count.Counted);

            if (gap != Money.Zero && count.Note is null)
            {
                return Refuse<CashCount>(CountCashRules.NeedsNote(gap));
            }

            // A day that was reopened has its row already.
            unit.EnsureOpen();
            unit.Connection.Execute(
                """
                INSERT INTO cash_day (business_date, opening_paise, expected_paise, counted_paise, gap_note, closed_at, closed_by)
                VALUES (@on, @opening, @expected, @counted, @Note, @now, @user)
                ON CONFLICT (business_date) DO UPDATE SET opening_paise = @opening, expected_paise = @expected,
                    counted_paise = @counted, gap_note = @Note, closed_at = @now, closed_by = @user, reopened_at = NULL;
                """,
                new
                {
                    on = Text(count.Date),
                    opening = day.Opening.Paise,
                    expected = day.Expected.Paise,
                    counted = count.Counted.Paise,
                    count.Note,
                    now = Now(),
                    user = user.Id,
                },
                unit.Transaction);
            unit.History.Add(user, new HistoryEntry(
                "CLOSE",
                "cash_day",
                Reason: count.Note,
                NewValues: new
                {
                    date = Text(count.Date),
                    openingPaise = day.Opening.Paise,
                    expectedPaise = day.Expected.Paise,
                    countedPaise = count.Counted.Paise,
                }));
            work.Commit();

            return Result.Success(new CashCount(count.Counted, gap, count.Note));
        });
    }

    public Result<IReadOnlyList<CashDayFlag>> CashDays(DateOnly from, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            var flags = Query<(string On, long Gap)>(
                    unit,
                    """
                    SELECT business_date, gap_paise FROM cash_day
                    WHERE business_date >= @from AND reopened_at IS NULL AND gap_paise <> 0;
                    """,
                    new { from = Text(from) })
                .Select(row => new CashDayFlag(Date(row.On), new Money(row.Gap)))
                .ToList();

            // A later count has checked the cash of the days before it.
            var last = Query<string?>(unit, "SELECT max(business_date) FROM cash_day WHERE reopened_at IS NULL;").Single();
            var start = last is not null && Date(last) >= from ? Date(last).AddDays(1) : from;
            flags.AddRange(DaysCashMoved(unit, start, clock.Today).Select(day => new CashDayFlag(day, null)));

            return Result.Success<IReadOnlyList<CashDayFlag>>([.. flags.OrderByDescending(flag => flag.Day)]);
        });
    }

    public Result<bool> ReopenDay(DateOnly date, string reason, CurrentUser user)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (IsClockWrong(unit))
            {
                return Refuse<bool>(StartupCheck.ClockWrong);
            }

            if (!IsDayClosed(unit, date))
            {
                return Refuse<bool>(CountCashRules.NotClosed);
            }

            if (Query<string?>(
                    unit,
                    "SELECT max(business_date) FROM cash_day WHERE business_date > @on AND reopened_at IS NULL;",
                    new { on = Text(date) }).Single() is { } latest)
            {
                return Refuse<bool>(CountCashRules.LaterCounted(Date(latest)));
            }

            var counted = Query<long>(unit, "SELECT counted_paise FROM cash_day WHERE business_date = @on;", new { on = Text(date) })
                .Single();
            unit.EnsureOpen();
            unit.Connection.Execute(
                "UPDATE cash_day SET reopened_at = @now WHERE business_date = @on;",
                new { on = Text(date), now = Now() },
                unit.Transaction);
            unit.History.Add(user, new HistoryEntry(
                "REOPEN",
                "cash_day",
                Reason: reason,
                OldValues: new { countedPaise = counted },
                NewValues: new { date = Text(date) }));
            work.Commit();

            return Result.Success(true);
        });
    }

    /// <summary>
    /// The days from <paramref name="from"/> and before <paramref name="until"/> on which the daily book shows cash
    /// in or out. Only the days are read, not their sums: a save waits while this runs (BUG-204).
    /// </summary>
    private static IEnumerable<DateOnly> DaysCashMoved(UnitOfWork unit, DateOnly from, DateOnly until)
    {
        var entered = Query<string>(
            unit,
            """
            SELECT receipt_date FROM receipt WHERE mode = 'CASH' AND receipt_date >= @from AND receipt_date < @until
            UNION SELECT refund_date FROM refund WHERE mode = 'CASH' AND refund_date >= @from AND refund_date < @until
            UNION SELECT expense_date FROM expense WHERE mode = 'CASH' AND expense_date >= @from AND expense_date < @until
            UNION SELECT advance_date FROM staff_advance WHERE mode = 'CASH' AND advance_date >= @from AND advance_date < @until
            UNION SELECT movement_date FROM cash_movement WHERE movement_date >= @from AND movement_date < @until;
            """,
            new { from = Text(from), until = Text(until) }).Select(Date);

        // What was cancelled moved the cash again, on the PC's date of the cancelling.
        var cancelled = Query<string>(
                unit,
                """
                SELECT status_at FROM receipt WHERE mode = 'CASH' AND status = 'CANCELLED' AND status_at >= @after
                UNION ALL SELECT cancelled_at FROM expense WHERE mode = 'CASH' AND cancelled_at >= @after
                UNION ALL SELECT cancelled_at FROM staff_advance WHERE mode = 'CASH' AND cancelled_at >= @after
                UNION ALL SELECT cancelled_at FROM cash_movement WHERE cancelled_at >= @after;
                """,
                new { after = Text(from.AddDays(-1)) })
            .Select(Local)
            .Where(day => day >= from && day < until);

        return entered.Concat(cancelled).Distinct();
    }

    /// <summary>
    /// The opening cash of a day that is not counted: the last count before it, plus all cash in and out on the days
    /// between the two. Before the first count, all cash in and out on the earlier days.
    /// </summary>
    private static Money Carried(UnitOfWork unit, DateOnly date)
    {
        var (counted, on) = Query<(long Paise, string On)>(
                unit,
                """
                SELECT counted_paise, business_date FROM cash_day WHERE business_date < @on AND reopened_at IS NULL
                ORDER BY business_date DESC LIMIT 1;
                """,
                new { on = Text(date) })
            .Select(row => (row.Paise, row.On))
            .SingleOrDefault();

        // An empty text is before every date.
        var range = new { after = on ?? string.Empty, before = Text(date) };
        var entered = Query<long>(
            unit,
            """
            SELECT
                (SELECT ifnull(sum(total_paise), 0) FROM receipt
                    WHERE mode = 'CASH' AND receipt_date > @after AND receipt_date < @before)
                - (SELECT ifnull(sum(total_paise), 0) FROM refund
                    WHERE mode = 'CASH' AND refund_date > @after AND refund_date < @before)
                - (SELECT ifnull(sum(amount_paise), 0) FROM expense
                    WHERE mode = 'CASH' AND expense_date > @after AND expense_date < @before)
                - (SELECT ifnull(sum(amount_paise), 0) FROM staff_advance
                    WHERE mode = 'CASH' AND advance_date > @after AND advance_date < @before)
                + (SELECT ifnull(sum(CASE kind WHEN 'ADDED' THEN amount_paise ELSE -amount_paise END), 0) FROM cash_movement
                    WHERE movement_date > @after AND movement_date < @before);
            """,
            range).Single();

        // What was cancelled moved the cash again, on the PC's date of the cancelling.
        var after = on is null ? DateOnly.MinValue : Date(on);
        var cancelled = Query<(long Paise, string At)>(
                unit,
                """
                SELECT -total_paise, status_at FROM receipt WHERE mode = 'CASH' AND status = 'CANCELLED' AND status_at IS NOT NULL
                UNION ALL SELECT amount_paise, cancelled_at FROM expense WHERE mode = 'CASH' AND cancelled_at IS NOT NULL
                UNION ALL SELECT amount_paise, cancelled_at FROM staff_advance WHERE mode = 'CASH' AND cancelled_at IS NOT NULL
                UNION ALL SELECT CASE kind WHEN 'ADDED' THEN -amount_paise ELSE amount_paise END, cancelled_at
                    FROM cash_movement WHERE cancelled_at IS NOT NULL;
                """)
            .Where(row => Local(row.At) is var day && day > after && day < date)
            .Sum(row => row.Paise);

        return new Money(counted + entered + cancelled);
    }
}
