using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Payroll;

namespace SchoolManager.Application.Payroll;

public enum RunStatus
{
    /// <summary>No run has been prepared for the month.</summary>
    None,

    /// <summary>Prepared by the accountant or the principal, not final. It can be prepared again.</summary>
    Draft,

    /// <summary>Finalised by the principal. It never changes (RULE-39).</summary>
    Final,
}

/// <summary>One person's part of the month as it is read for a run, before anything is worked out.</summary>
/// <param name="Days">The rows of TBL-50 for the employed days. A day with no row is not in it.</param>
/// <param name="Parts">The salary in effect for the month. Empty when the person has no salary.</param>
public sealed record PayrollPerson(
    long StaffId, string StaffNo, string Name, string Designation, IReadOnlyList<EmployedSpan> Employed,
    IReadOnlyList<PayslipDay> Days, IReadOnlyList<Domain.Payroll.SalaryPart> Parts, IReadOnlyList<PayslipAdvance> Advances);

/// <summary>Everyone who belonged to the school for any day of the month.</summary>
public sealed record PayrollInputs(int Year, int Month, IReadOnlyList<PayrollPerson> People);

/// <summary>A paid staff member who has days that are not finalised, with the days (DEC-120).</summary>
public sealed record BlockedStaff(long StaffId, string StaffNo, string Name, IReadOnlyList<DateOnly> Days);

/// <summary>A payslip as worked out, before it is saved.</summary>
public sealed record PreparedPayslip(PayrollPerson Person, PayslipResult Result);

/// <summary>One line of a payslip as shown and printed.</summary>
public sealed record PayslipLine(
    long Id, string Name, PartKind Kind, Money Amount, bool IsAdvance, bool IsCorrection, long? AdvanceId = null, long? ComponentId = null);

/// <summary>One payslip of a saved run.</summary>
/// <param name="Number">Empty until the run is final (RULE-39).</param>
public sealed record PayslipRow(
    long Id, long StaffId, string StaffNo, string Name, string Designation, string Number, int DaysInMonth, int PayableHalfDays,
    Money Earnings, Money Deductions, Money Net, DateOnly? PaidOn, PaymentMode? PaidMode, string? PaidReference,
    IReadOnlyList<PayslipLine> Lines)
{
    public Money Advance => Lines.Where(line => line.IsAdvance).Aggregate(Money.Zero, (sum, line) => sum + line.Amount);

    public bool IsPaid => PaidOn is not null;
}

/// <summary>What UI-39 shows for a month.</summary>
/// <param name="Blocked">Paid staff with days that are missing or not finalised. While it has anyone, the run cannot start.</param>
/// <param name="NoSalary">People at the school in the month who have no salary. They are not in the run.</param>
/// <param name="Problems">Plain sentences about people whose pay cannot be worked out, such as deductions larger than earnings.</param>
public sealed record PayrollView(
    int Year, int Month, RunStatus Status, DateTimeOffset? FinalisedAt, string? FinalisedBy, IReadOnlyList<PayslipRow> Payslips,
    IReadOnlyList<BlockedStaff> Blocked, IReadOnlyList<string> NoSalary, IReadOnlyList<string> Problems, bool MayPrepare, bool MayFinalise)
{
    public bool IsLocked => Status == RunStatus.Final;

    public Money TotalNet => Payslips.Aggregate(Money.Zero, (sum, row) => sum + row.Net);
}

/// <summary>What is kept at finalising, so that a payslip prints the same for ever (TBL-72 print_snapshot_json).</summary>
public sealed record PayslipSnapshot(
    string Number, int Year, int Month, DateOnly FinalisedOn, SchoolSnapshot School, string StaffNo, string Name, string Designation,
    int DaysInMonth, int PayableHalfDays, IReadOnlyList<PayslipLine> Lines, Money Earnings, Money Deductions, Money Net);

/// <summary>What the Payslips tab of UI-37 shows for one person.</summary>
public sealed record StaffPayslipRow(
    int Year, int Month, string Number, Money Earnings, Money Deductions, Money Net, DateOnly? PaidOn, PaymentMode? PaidMode, bool IsFinal);

/// <summary>A payslip ready to print.</summary>
public sealed record PayslipPrint(PayslipSnapshot Snapshot, byte[]? Logo);

/// <summary>One row of the salary register (UI-40).</summary>
public sealed record SalaryRegisterRow(
    int Year, int Month, string StaffNo, string Name, string Number, int DaysInMonth, int PayableHalfDays, Money Earnings,
    Money Deductions, Money Net, DateOnly? PaidOn, PaymentMode? PaidMode);

/// <summary>One row of the advances report (UI-40).</summary>
public sealed record AdvanceReportRow(
    DateOnly Date, string StaffNo, string Name, Money Amount, Money MonthlyRecovery, Money Recovered, Money Left, bool IsCancelled);

/// <summary>Reading and saving payroll runs (TBL-71 to TBL-73). Every method is one transaction.</summary>
public interface IPayrollStore
{
    Result<PayrollInputs> Inputs(int year, int month);

    /// <summary>The saved run of the month, with its payslips. Status None when there is none.</summary>
    Result<PayrollView> Read(int year, int month, CurrentUser user);

    /// <summary>Replaces the draft of the month, or starts it. A final run is refused.</summary>
    Result<bool> SaveDraft(int year, int month, IReadOnlyList<PreparedPayslip> payslips, CurrentUser user);

    /// <summary>Makes the draft final: payslip numbers, snapshots and the date, in one go. All or nothing.</summary>
    Result<bool> Finalise(int year, int month, CurrentUser user);

    /// <summary>Records that the payslip was paid. Cash goes into the daily book on <paramref name="on"/>.</summary>
    Result<bool> MarkPaid(long payslipId, DateOnly on, PaymentMode mode, string? reference, CurrentUser user);

    /// <summary>
    /// Adds a named line to a payslip of a draft run, such as a correction of an earlier month. The net pay may not go below zero.
    /// </summary>
    Result<bool> AddCorrection(long payslipId, string name, PartKind kind, Money amount, CurrentUser user);

    Result<bool> RemoveCorrection(long lineId, CurrentUser user);

    /// <summary>
    /// Takes back the mark "paid" of a payslip, with a reason. A cash payment is cancelled in the daily book too, so the two stay together.
    /// </summary>
    Result<bool> UndoPaid(long payslipId, string reason, CurrentUser user);

    /// <summary>The kept snapshots of a final run, for all or for some people.</summary>
    Result<IReadOnlyList<PayslipPrint>> ForPrint(int year, int month, IReadOnlyList<long>? staffIds);

    Result<IReadOnlyList<StaffPayslipRow>> OfStaff(long staffId);

    Result<IReadOnlyList<SalaryRegisterRow>> Register(DateOnly from, DateOnly to);

    Result<IReadOnlyList<AdvanceReportRow>> Advances(DateOnly from, DateOnly to);
}
