using System.Globalization;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Payroll;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.Payroll;

/// <summary>
/// The rules of a payroll run (RULE-39, DEC-120): who is paid, which days must be final first, and the words of what
/// stops a run.
/// </summary>
public static class PayrollRules
{
    public const string NoMonth = "Choose the month.";
    public const string NotYetOver = "That month has not come yet.";
    public const string RunIsFinal = "This month's run is final. It cannot change. Put a correction in the next month, with a named line.";
    public const string NoRun = "There is no run for this month. Prepare it first.";
    public const string NotDraft = "Only a run that is not final can be changed.";
    public const string NoOne = "No one has a salary to pay this month.";
    public const string Changed =
        "Attendance or a salary changed after this run was prepared. Prepare the run again, then check it before finalising.";
    public const string NotFinal = "Pay a payslip only after the run is final.";
    public const string NoPayslip = "This payslip was not found.";
    public const string AlreadyPaid = "This payslip is already marked as paid.";
    public const string NoPayDate = "Enter the day it was paid.";
    public const string FuturePayDate = "The day it was paid cannot be in the future.";
    public const string WrongMode = "Choose cash, UPI, cheque or bank.";
    public const string NoName = "Enter a name for the line, such as \"April pay short by 500\".";
    public const string LongName = "The name of the line is too long.";
    public const string NoAmount = "Enter an amount more than zero.";
    public const string NegativeNet = "That line would make the net pay less than zero.";
    public const string NoLine = "This line was not found.";
    public const string NotCorrection = "Only a line that was added by hand can be removed.";
    public const string CashClosed = "The cash of that day is already counted. Choose a later day, or ask the principal to reopen the count.";
    public const string NoReason = "Enter the reason.";
    public const string NotPaid = "This payslip is not marked as paid.";
    public const string UndoClosed = "Today's cash count is closed, so a cash payment cannot be taken back today. Reopen the count first.";
    public const string WrongClock = "The date of this PC looks wrong. Fix it before paying.";

    public const int LongestName = 60;

    public static Permission View => new(Area.Salaries, Verb.View);

    public static Permission Prepare => new(Area.Salaries, Verb.Create);

    public static Permission Pay => new(Area.Salaries, Verb.Edit);

    public static Permission Finalise => new(Area.Salaries, Verb.Approve);

    public static Permission Print => new(Area.Salaries, Verb.Export);

    public static readonly IReadOnlyList<PaymentMode> PayModes = [PaymentMode.Cash, PaymentMode.Upi, PaymentMode.Cheque, PaymentMode.Bank];

    public static string Text(int year, int month) => $"{year:D4}-{month:D2}";

    public static string MonthName(int year, int month) =>
        new DateOnly(year, month, 1).ToString("MMMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>"3 days are not finalised for 2 staff".</summary>
    public static string BlockedText(IReadOnlyList<BlockedStaff> blocked)
    {
        var days = blocked.Sum(person => person.Days.Count);
        var dayWord = days == 1 ? "1 day is" : $"{days} days are";

        return $"{dayWord} not finalised for {(blocked.Count == 1 ? "1 staff member" : $"{blocked.Count} staff")}. Finalise them in Staff attendance first.";
    }

    internal static Result<T> Wrong<T>(string message) => FeeSetupAccess.Wrong<T>(message);

    /// <summary>The month asked for, or the reason it is wrong.</summary>
    internal static string? CheckMonth(int year, int month, IClock clock) =>
        month is < 1 or > 12 || year is < 2000 or > 2100 ? NoMonth
        : new DateOnly(year, month, 1) > clock.Today ? NotYetOver
        : null;

    /// <summary>
    /// Works out every payslip of the month. A person with a salary who has a day in their time at the school with no row or a
    /// row that is not final is listed in the blocked list, and the run cannot start (DEC-120). Days before the person joined, after they
    /// left, and between leaving and coming back are never in it.
    /// </summary>
    internal static PayrollWork Work(PayrollInputs inputs)
    {
        var prepared = new List<PreparedPayslip>();
        var blocked = new List<BlockedStaff>();
        var noSalary = new List<string>();
        var problems = new List<string>();

        foreach (var person in inputs.People.Where(one => one.Employed.Count > 0))
        {
            if (person.Parts.Count == 0)
            {
                noSalary.Add($"{person.Name} ({person.StaffNo})");
                continue;
            }

            var employed = EmployedDays(inputs.Year, inputs.Month, person.Employed);
            var rows = person.Days.Where(day => employed.Contains(day.Day)).ToDictionary(day => day.Day);
            var open = employed.Where(day => !rows.TryGetValue(day, out var row) || !row.IsFinal).Order().ToList();

            if (open.Count > 0)
            {
                blocked.Add(new(person.StaffId, person.StaffNo, person.Name, open));
                continue;
            }

            var result = PayslipCalculator.Calculate(new PayslipInput(
                inputs.Year, inputs.Month, person.Employed, [.. rows.Values.OrderBy(day => day.Day)], person.Parts, person.Advances));

            if (result.NetBeforeAdvances.Paise < 0)
            {
                problems.Add($"The deductions of {person.Name} ({person.StaffNo}) are more than the earnings. Change the salary first.");
                continue;
            }

            prepared.Add(new(person, result));
        }

        return new(prepared, blocked, noSalary, problems);
    }

    private static HashSet<DateOnly> EmployedDays(int year, int month, IReadOnlyList<EmployedSpan> spans)
    {
        var first = new DateOnly(year, month, 1);
        var last = first.AddMonths(1).AddDays(-1);

        return [.. spans.SelectMany(span =>
        {
            var from = span.From > first ? span.From : first;
            var to = span.To < last ? span.To : last;
            return from > to ? [] : Enumerable.Range(0, to.DayNumber - from.DayNumber + 1).Select(from.AddDays);
        })];
    }

    /// <summary>The same worked-out numbers, to see that a draft still matches the days and salaries (RULE-39).</summary>
    internal static bool Matches(IReadOnlyList<PreparedPayslip> fresh, IReadOnlyList<PayslipRow> saved) =>
        fresh.Count == saved.Count
        && fresh.All(one => saved.FirstOrDefault(row => row.StaffId == one.Person.StaffId) is { } row
            && row.PayableHalfDays == one.Result.PayableHalfDays
            && Basic(row) == One(one.Result)
            && AdvancesMatch(one.Result, row));

    // The lines worked out from the salary, with the salary part each one comes from. The advance lines are compared on their own.
    private static string One(PayslipResult result) =>
        string.Join('|', result.Lines.Where(line => line.AdvanceId is null).Select(line => $"{line.ComponentId}:{line.Name}:{line.Kind}:{line.Amount.Paise}"));

    private static string Basic(PayslipRow row) =>
        string.Join('|', row.Lines.Where(line => !line.IsCorrection && line.AdvanceId is null)
            .Select(line => $"{line.ComponentId}:{line.Name}:{line.Kind}:{line.Amount.Paise}"));

    // Each advance taken back must be the same advance as when the run was prepared (a cancelled one is never taken back). Less may be
    // taken only when a line added by hand left too little pay for the whole advance (RULE-39); the rest stays owed.
    private static bool AdvancesMatch(PayslipResult result, PayslipRow row)
    {
        var fresh = result.Lines.Where(line => line.AdvanceId is not null).ToDictionary(line => line.AdvanceId!.Value, line => line.Amount.Paise);
        var saved = row.Lines.Where(line => line.AdvanceId is not null).ToList();
        var corrected = row.Lines.Any(line => line.IsCorrection);

        return saved.All(line => fresh.TryGetValue(line.AdvanceId!.Value, out var wanted)
                && (line.Amount.Paise == wanted || (corrected && line.Amount.Paise < wanted)))
            && (saved.Count == fresh.Count || (corrected && saved.Count < fresh.Count));
    }
}

internal sealed record PayrollWork(
    IReadOnlyList<PreparedPayslip> Prepared, IReadOnlyList<BlockedStaff> Blocked, IReadOnlyList<string> NoSalary, IReadOnlyList<string> Problems);

/// <summary>What UI-39 shows for a month: the saved run, or what stops one from starting (DEC-120).</summary>
public sealed class ReadPayrollAction(IPayrollStore store, IClock clock) : IAction
{
    public static Permission Permission => PayrollRules.View;

    public Task<Result<PayrollView>> RunAsync(CurrentUser user, int year, int month) =>
        FeeSetupAccess.IfAllowedAsync(user, Permission, () =>
        {
            if (PayrollRules.CheckMonth(year, month, clock) is { } problem)
            {
                return PayrollRules.Wrong<PayrollView>(problem);
            }

            var saved = store.Read(year, month, user);

            if (!saved.IsSuccess || saved.Value!.Status == RunStatus.Final)
            {
                return saved.IsSuccess ? Result.Success(saved.Value! with { MayPrepare = false, MayFinalise = false }) : saved;
            }

            var inputs = store.Inputs(year, month);

            if (!inputs.IsSuccess)
            {
                return Result.Failure<PayrollView>(inputs.Error!);
            }

            var work = PayrollRules.Work(inputs.Value!);

            return Result.Success(saved.Value! with
            {
                Blocked = work.Blocked,
                NoSalary = work.NoSalary,
                Problems = work.Problems,
                MayPrepare = RolePermissions.For(user.Role, PayrollRules.Prepare) == Grant.Yes,
                MayFinalise = saved.Value.Status == RunStatus.Draft && RolePermissions.For(user.Role, PayrollRules.Finalise) == Grant.Yes,
            });
        });
}

/// <summary>
/// Starts the run of a month, or works it out again while it is not final. It starts only when every paid person has every
/// day of their time at the school finalised (DEC-120). The accountant prepares and the principal finalises (RULE-39).
/// </summary>
public sealed class PreparePayrollRunAction(IPayrollStore store, IClock clock) : IAction
{
    public static Permission Permission => PayrollRules.Prepare;

    public Task<Result<bool>> RunAsync(CurrentUser user, int year, int month) =>
        FeeSetupAccess.IfAllowedAsync(user, Permission, () =>
        {
            if (PayrollRules.CheckMonth(year, month, clock) is { } problem)
            {
                return PayrollRules.Wrong<bool>(problem);
            }

            var inputs = store.Inputs(year, month);

            if (!inputs.IsSuccess)
            {
                return Result.Failure<bool>(inputs.Error!);
            }

            var work = PayrollRules.Work(inputs.Value!);

            if (work.Blocked.Count > 0)
            {
                return PayrollRules.Wrong<bool>(PayrollRules.BlockedText(work.Blocked));
            }

            if (work.Problems.Count > 0)
            {
                return PayrollRules.Wrong<bool>(work.Problems[0]);
            }

            return work.Prepared.Count == 0
                ? PayrollRules.Wrong<bool>(PayrollRules.NoOne)
                : store.SaveDraft(year, month, work.Prepared, user);
        });
}

/// <summary>
/// The principal makes a prepared run final: payslip numbers are taken only now, and what each payslip says is kept.
/// If attendance or a salary changed since it was prepared, nothing is made final.
/// </summary>
public sealed class FinalisePayrollRunAction(IPayrollStore store, IClock clock) : IAction
{
    public static Permission Permission => PayrollRules.Finalise;

    public Task<Result<bool>> RunAsync(CurrentUser user, int year, int month) =>
        FeeSetupAccess.IfAllowedAsync(user, Permission, () =>
        {
            if (PayrollRules.CheckMonth(year, month, clock) is { } problem)
            {
                return PayrollRules.Wrong<bool>(problem);
            }

            var saved = store.Read(year, month, user);

            if (!saved.IsSuccess)
            {
                return Result.Failure<bool>(saved.Error!);
            }

            if (saved.Value!.Status == RunStatus.None)
            {
                return PayrollRules.Wrong<bool>(PayrollRules.NoRun);
            }

            if (saved.Value.Status == RunStatus.Final)
            {
                return PayrollRules.Wrong<bool>(PayrollRules.RunIsFinal);
            }

            var inputs = store.Inputs(year, month);

            if (!inputs.IsSuccess)
            {
                return Result.Failure<bool>(inputs.Error!);
            }

            var work = PayrollRules.Work(inputs.Value!);

            return work.Blocked.Count > 0 ? PayrollRules.Wrong<bool>(PayrollRules.BlockedText(work.Blocked))
                : work.Problems.Count > 0 ? PayrollRules.Wrong<bool>(work.Problems[0])
                : !PayrollRules.Matches(work.Prepared, saved.Value.Payslips) ? PayrollRules.Wrong<bool>(PayrollRules.Changed)
                : store.Finalise(year, month, user);
        });
}

/// <summary>Marks a payslip of a final run as paid. Cash goes into the daily book on the day it was paid (RULE-30).</summary>
public sealed class MarkPayslipPaidAction(IPayrollStore store, IClock clock) : IAction
{
    public static Permission Permission => PayrollRules.Pay;

    public Task<Result<bool>> RunAsync(CurrentUser user, long payslipId, DateOnly on, PaymentMode mode, string? reference) =>
        FeeSetupAccess.IfAllowedAsync(user, Permission, () =>
        {
            var clean = mode == PaymentMode.Cash ? string.Empty : TextCleaner.Clean(reference ?? string.Empty);
            var problem = !PayrollRules.PayModes.Contains(mode) ? PayrollRules.WrongMode
                : on == default ? PayrollRules.NoPayDate
                : on > clock.Today ? PayrollRules.FuturePayDate
                : on < DailyBook.DailyBookRules.Earliest(clock.Today) ? DailyBook.DailyBookRules.TooOldFor(clock.Today)
                : clean.Length > DailyBook.DailyBookRules.LongestName ? PayrollRules.LongName
                : null;

            return problem is null
                ? store.MarkPaid(payslipId, on, mode, clean.Length > 0 ? clean : null, user)
                : PayrollRules.Wrong<bool>(problem);
        });
}

/// <summary>
/// Takes back a wrong "paid" mark, with a reason. Only the principal. The cash expense in the daily book is cancelled with it, and a
/// salary payment can only be cancelled from here, so the book and the register never disagree.
/// </summary>
public sealed class UndoPayslipPaymentAction(IPayrollStore store) : IAction
{
    public static Permission Permission => PayrollRules.Finalise;

    public Task<Result<bool>> RunAsync(CurrentUser user, long payslipId, string reason) =>
        FeeSetupAccess.IfAllowedAsync(user, Permission, () =>
        {
            var clean = TextCleaner.Clean(reason ?? string.Empty);

            return clean.Length == 0 ? PayrollRules.Wrong<bool>(PayrollRules.NoReason)
                : clean.Length > DailyBook.DailyBookRules.LongestNote ? PayrollRules.Wrong<bool>(DailyBook.DailyBookRules.TooLong)
                : store.UndoPaid(payslipId, clean, user);
        });
}

/// <summary>
/// Adds a named line to a payslip of a run that is not final, such as the correction of a mistake of an earlier month
/// (RULE-39). A final run is never changed.
/// </summary>
public sealed class AddPayslipCorrectionAction(IPayrollStore store) : IAction
{
    public static Permission Permission => PayrollRules.Prepare;

    public Task<Result<bool>> RunAsync(CurrentUser user, long payslipId, string name, PartKind kind, Money amount) =>
        FeeSetupAccess.IfAllowedAsync(user, Permission, () =>
        {
            var clean = TextCleaner.Clean(name);
            var problem = clean.Length == 0 ? PayrollRules.NoName
                : clean.Length > PayrollRules.LongestName ? PayrollRules.LongName
                : amount.Paise <= 0 ? PayrollRules.NoAmount
                : null;

            return problem is null ? store.AddCorrection(payslipId, clean, kind, amount, user) : PayrollRules.Wrong<bool>(problem);
        });
}

public sealed class RemovePayslipCorrectionAction(IPayrollStore store) : IAction
{
    public static Permission Permission => PayrollRules.Prepare;

    public Task<Result<bool>> RunAsync(CurrentUser user, long lineId) =>
        FeeSetupAccess.IfAllowedAsync(user, Permission, () => store.RemoveCorrection(lineId, user));
}

/// <summary>The kept payslips of a final run, for printing. Their numbers and words are those kept at finalising.</summary>
public sealed class ReadPayslipPrintAction(IPayrollStore store) : IAction
{
    public static Permission Permission => PayrollRules.Print;

    public Task<Result<IReadOnlyList<PayslipPrint>>> RunAsync(CurrentUser user, int year, int month, IReadOnlyList<long>? staffIds = null) =>
        FeeSetupAccess.IfAllowedAsync(user, Permission, () => store.ForPrint(year, month, staffIds), Domain.Licence.LicenceUse.Export);
}

/// <summary>The Payslips tab of UI-37.</summary>
public sealed class ReadStaffPayslipsAction(IPayrollStore store) : IAction
{
    public static Permission Permission => PayrollRules.View;

    public Task<Result<IReadOnlyList<StaffPayslipRow>>> RunAsync(CurrentUser user, long staffId) =>
        FeeSetupAccess.IfAllowedAsync(user, Permission, () => store.OfStaff(staffId));
}

/// <summary>Slow, so none of these is called on the screen's thread. A printer problem is in the answer.</summary>
public interface IPayslipPaper
{
    IReadOnlyList<string> Printers();

    SchoolSettings.TestPrint Print(IReadOnlyList<PayslipPrint> slips, string printer);

    Result SavePdf(IReadOnlyList<PayslipPrint> slips, string path);
}

/// <summary>Prints payslips, or saves them as a PDF. They are the ones kept when the run was made final.</summary>
public sealed class PrintPayslipsAction(IPayslipPaper paper, SchoolSettings.IPcSettings pc) : IAction
{
    public const string NoSlips = "There is no payslip to print. Make the run final first.";
    public const string NoPrinter = "Choose a printer.";

    public static Permission Permission => PayrollRules.Print;

    public Task<Result<(IReadOnlyList<string> All, string? First)>> PrintersAsync(CurrentUser user) =>
        FeeSetupAccess.IfAllowedAsync(user, Permission, () => Result.Success(Reports.PagePrinters.Of(paper.Printers(), pc)), Domain.Licence.LicenceUse.Export);

    public Task<Result<SchoolSettings.TestPrint>> PrintAsync(CurrentUser user, IReadOnlyList<PayslipPrint> slips, string? printer)
    {
        ArgumentNullException.ThrowIfNull(slips);

        return FeeSetupAccess.IfAllowedAsync(user, Permission, () =>
            slips.Count == 0 ? FeeSetupAccess.Wrong<SchoolSettings.TestPrint>(NoSlips)
            : string.IsNullOrWhiteSpace(printer) ? FeeSetupAccess.Wrong<SchoolSettings.TestPrint>(NoPrinter)
            : Result.Success(paper.Print(slips, printer)), Domain.Licence.LicenceUse.Export);
    }

    public async Task<Result> SavePdfAsync(CurrentUser user, IReadOnlyList<PayslipPrint> slips, string path)
    {
        ArgumentNullException.ThrowIfNull(slips);

        return await FeeSetupAccess.IfAllowedAsync(user, Permission, () =>
            slips.Count == 0 ? FeeSetupAccess.Wrong<bool>(NoSlips) : FeeSetupAccess.Done(paper.SavePdf(slips, path)), Domain.Licence.LicenceUse.Export);
    }
}
