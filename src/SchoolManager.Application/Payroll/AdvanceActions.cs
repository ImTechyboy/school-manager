using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.DailyBook;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.Payroll;

/// <summary>
/// The rules of staff advances (REQ-61, RULE-39, DEC-136). An advance is money given early and taken back from salary: no interest. The
/// principal and the accountant view and give advances; only the principal cancels one, because the cash may already be out. What is left is always the amount minus the recoveries on final payslips.
/// </summary>
public static class AdvanceRules
{
    public const string NotFoundStaff = "This staff member was not found.";
    public const string NotFound = "This advance was not found.";
    public const string HasLeft = "This staff member has left. A new advance cannot be given.";
    public const string NoDate = "Enter the day the advance was given.";
    public const string FutureDate = "The day cannot be after today.";
    public const string WrongDate = "This day is not right. Check the year.";
    public const string WrongAmount = "Enter an amount more than 0 and less than 1 crore rupees.";
    public const string NoRecovery = "Enter how much is taken back each month. It must be more than 0.";
    public const string RecoveryTooBig = "The monthly recovery cannot be more than the advance.";
    public const string WrongMode = "Choose cash, UPI, cheque or bank.";
    public const string LongNote = "A note can have 200 letters at most.";
    public const string NoReason = "Enter the reason for cancelling.";
    public const string AlreadyCancelled = "This advance is already cancelled.";
    public const string Recovered = "Part of this advance is already taken back on a payslip, so it cannot be cancelled.";
    public const string BeforeJoining = "The day cannot be before the day this person joined.";
    public const string CountClosed = "The cash of this day is already counted. Choose a later day, or reopen the count first.";
    public const string CancelClosed = "Today's cash is already counted. Reopen the count first, then cancel the advance.";

    internal const int MostNote = 200;

    public static IReadOnlyList<PaymentMode> Modes { get; } = [PaymentMode.Cash, PaymentMode.Upi, PaymentMode.Cheque, PaymentMode.Bank];

    /// <summary>The principal and the accountant give advances (DEC-136).</summary>
    public static bool MayGive(CurrentUser user) =>
        RolePermissions.For(user.Role, new Permission(Area.Salaries, Verb.Create)) == Grant.Yes;

    /// <summary>Only the principal cancels an advance.</summary>
    public const string OnlyPrincipalCancels = "Only the principal can cancel an advance.";

    public static bool MayCancel(CurrentUser user) => SalaryRules.MayChange(user);

    internal static Result<T> Giving<T>(CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);
        var check = RolePermissions.Check(user, new Permission(Area.Salaries, Verb.Create));

        return check.IsSuccess && check.Value == Grant.Yes
            ? Result.Success<T>(default!)
            : Result.Failure<T>(check.Error ?? new AppError(AppErrorKind.Permission, "You are not allowed to do this."));
    }

    /// <summary>What a staff member still owes on all advances.</summary>
    public static long Owed(IEnumerable<StaffAdvance> advances)
    {
        ArgumentNullException.ThrowIfNull(advances);

        return advances.Sum(advance => advance.LeftPaise);
    }

    internal static string Clean(string? note) => TextCleaner.Clean(note ?? string.Empty);
}

/// <summary>An advance as the tab shows it, with the staff member's state.</summary>
public sealed record AdvancesPage(IReadOnlyList<StaffAdvance> Advances, long OwedPaise, bool MayGive, bool MayCancel, bool HasLeft);

public sealed class ReadStaffAdvancesAction(IUnitOfWorkFactory data) : IAction
{
    public static Permission Permission => SalaryRules.ViewPermission;

    public async Task<Result<AdvancesPage>> RunAsync(CurrentUser user, long staffId)
    {
        var allowed = SalaryRules.Viewing<AdvancesPage>(user);

        return !allowed.IsSuccess
            ? allowed
            : await Task.Run(() => data.Run(unit =>
            {
                var staff = unit.Staff.Get(staffId);

                if (staff is null)
                {
                    return SalaryRules.Rule<AdvancesPage>(AdvanceRules.NotFoundStaff);
                }

                var advances = unit.Salaries.AdvancesOf(staffId);

                return Result.Success(new AdvancesPage(advances, AdvanceRules.Owed(advances), AdvanceRules.MayGive(user), AdvanceRules.MayCancel(user), staff.HasLeft));
            }));
    }
}

/// <summary>
/// Gives an advance. A cash advance goes into the daily book on its day and takes cash out of the box (RULE-30); an advance paid another
/// way shows in the book under its own way of paying.
/// </summary>
public sealed class AddStaffAdvanceAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => new(Area.Salaries, Verb.Create);

    public async Task<Result<long>> RunAsync(CurrentUser user, long staffId, DateOnly? date, long amountPaise, long monthlyRecoveryPaise, PaymentMode mode, string? note)
    {
        var allowed = AdvanceRules.Giving<long>(user);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        if (date is not { } day)
        {
            return SalaryRules.Wrong<long>(AdvanceRules.NoDate);
        }

        if (day.Year is < 2000 or > 2100)
        {
            return SalaryRules.Wrong<long>(AdvanceRules.WrongDate);
        }

        if (amountPaise is <= 0 or > 999_999_999_99L)
        {
            return SalaryRules.Wrong<long>(AdvanceRules.WrongAmount);
        }

        if (monthlyRecoveryPaise <= 0)
        {
            return SalaryRules.Wrong<long>(AdvanceRules.NoRecovery);
        }

        if (monthlyRecoveryPaise > amountPaise)
        {
            return SalaryRules.Wrong<long>(AdvanceRules.RecoveryTooBig);
        }

        if (!AdvanceRules.Modes.Contains(mode))
        {
            return SalaryRules.Wrong<long>(AdvanceRules.WrongMode);
        }

        var words = AdvanceRules.Clean(note);

        if (words.Length > AdvanceRules.MostNote)
        {
            return SalaryRules.Wrong<long>(AdvanceRules.LongNote);
        }

        return await Task.Run(() => data.Run(unit =>
        {
            if (unit.Salaries.ClockWrong(clock.UtcNow))
            {
                return SalaryRules.Rule<long>(StartupCheck.ClockWrong);
            }

            if (day > clock.Today)
            {
                return SalaryRules.Wrong<long>(AdvanceRules.FutureDate);
            }

            var staff = unit.Staff.Get(staffId);

            if (staff is null)
            {
                return SalaryRules.Rule<long>(AdvanceRules.NotFoundStaff);
            }

            if (staff.HasLeft)
            {
                return SalaryRules.Rule<long>(AdvanceRules.HasLeft);
            }

            if (staff.Details.JoinedOn is { } joined && day < joined)
            {
                return SalaryRules.Wrong<long>(AdvanceRules.BeforeJoining);
            }

            // The same first day as an expense has (BUG-589).
            if (day < DailyBookRules.Earliest(clock.Today))
            {
                return SalaryRules.Wrong<long>(DailyBookRules.TooOldFor(clock.Today));
            }

            if (mode == PaymentMode.Cash && unit.Salaries.CashClosedFrom(day))
            {
                return SalaryRules.Rule<long>(AdvanceRules.CountClosed);
            }

            var id = unit.Salaries.AddAdvance(
                new NewAdvance(staffId, day, amountPaise, monthlyRecoveryPaise, mode, words.Length == 0 ? null : words), user.Id, clock.UtcNow);
            unit.History.Add(user, new HistoryEntry(
                "ADD", "staff_advance", id,
                NewValues: new
                {
                    staff = staff.FullName,
                    amountPaise,
                    monthlyRecoveryPaise,
                    mode = mode.ToString().ToUpperInvariant(),
                    date = SalaryRules.Day(day),
                }));
            unit.Commit();

            return Result.Success(id);
        }));
    }
}

/// <summary>Cancels an advance that was given by mistake. It is never deleted. Cash comes back to the box today.</summary>
public sealed class CancelStaffAdvanceAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => new(Area.Salaries, Verb.Edit);

    public async Task<Result<bool>> RunAsync(CurrentUser user, long advanceId, string? reason)
    {
        var allowed = SalaryRules.Changing<bool>(user, Permission);

        if (!allowed.IsSuccess)
        {
            // The accountant may give an advance (DEC-136), so the words for cancelling say what is meant.
            return allowed.Error?.Message == SalaryRules.OnlyPrincipal
                ? Result.Failure<bool>(new AppError(AppErrorKind.Permission, AdvanceRules.OnlyPrincipalCancels))
                : allowed;
        }

        var why = AdvanceRules.Clean(reason);

        if (why.Length == 0)
        {
            return SalaryRules.Wrong<bool>(AdvanceRules.NoReason);
        }

        return await Task.Run(() => data.Run(unit =>
        {
            if (unit.Salaries.ClockWrong(clock.UtcNow))
            {
                return SalaryRules.Rule<bool>(StartupCheck.ClockWrong);
            }

            var advance = unit.Salaries.Advance(advanceId);

            if (advance is null)
            {
                return SalaryRules.Rule<bool>(AdvanceRules.NotFound);
            }

            if (advance.Cancelled)
            {
                return SalaryRules.Rule<bool>(AdvanceRules.AlreadyCancelled);
            }

            if (advance.RecoveredPaise > 0)
            {
                return SalaryRules.Rule<bool>(AdvanceRules.Recovered);
            }

            // Cancelling moves cash today, so a counted day would no longer match its count (RULE-30).
            if (advance.Mode == PaymentMode.Cash && unit.Salaries.CashClosedFrom(clock.Today))
            {
                return SalaryRules.Rule<bool>(AdvanceRules.CancelClosed);
            }

            unit.Salaries.CancelAdvance(advanceId, why, user.Id, clock.UtcNow);
            unit.History.Add(user, new HistoryEntry(
                "CANCEL", "staff_advance", advanceId, why,
                new { status = "ACTIVE" },
                new { status = "CANCELLED", staff = unit.Staff.Get(advance.StaffId)?.FullName, amountPaise = advance.AmountPaise }));
            unit.Commit();

            return Result.Success(true);
        }));
    }
}
