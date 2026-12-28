using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Licence;

namespace SchoolManager.Application.Reports;

/// <summary>
/// The Staff group of UI-40: the salary register of the final runs in a period, and the advances given in it (RULE-39). It is for those
/// who may export salaries.
/// </summary>
public sealed class PayrollReportsAction(IReportStore store, IPayrollStore payroll) : IAction
{
    public const string FinalOnly = "Only runs that are final are in the register.";
    public const string CancelledNote = "A cancelled advance has nothing left to take back.";

    public static Permission Permission => PayrollRules.Print;

    public Task<Result<ReportTable>> RunAsync(CurrentUser user, ReportRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FeeSetupAccess.IfAllowedAsync(user, Permission, () => ReportSteps.Make(store, request, head => request.Kind switch
        {
            ReportKind.SalaryRegister => ReportSteps.With(payroll.Register(request.Period.From, request.Period.To), rows => Register(head, request.Period, rows)),
            ReportKind.Advances => ReportSteps.With(payroll.Advances(request.Period.From, request.Period.To), rows => Advances(head, request.Period, rows)),
            _ => throw new ArgumentException($"{request.Kind} is not a staff report.", nameof(request)),
        }), LicenceUse.Export);
    }

    private static ReportTable Register(ReportHead head, ReportPeriod period, IReadOnlyList<SalaryRegisterRow> rows) => new(
        "Salary register",
        period.Words,
        head,
        [
            new("Month", 11), new("Staff no.", 8), new("Name", 18), new("Payslip no.", 12), new("Paid days", 7, true),
            new("Earnings", 11, true, true), new("Deductions", 11, true, true), new("Net pay", 11, true, true), new("Paid", 11),
        ],
        [
            .. rows.Select(row => new ReportRow(
            [
                PayrollRules.MonthName(row.Year, row.Month), row.StaffNo, row.Name, row.Number, $"{row.PayableHalfDays / 2.0:0.#} of {row.DaysInMonth}",
                row.Earnings, row.Deductions, row.Net, row.PaidOn is { } on ? $"{on:d MMM yyyy} {row.PaidMode}" : "Not yet",
            ])),
        ],
        Permission)
    {
        Notes = [FinalOnly],
    };

    private static ReportTable Advances(ReportHead head, ReportPeriod period, IReadOnlyList<AdvanceReportRow> rows) => new(
        "Advances",
        period.Words,
        head,
        [
            new("Date", 11), new("Staff no.", 8), new("Name", 20), new("Advance", 12, true, true), new("Monthly recovery", 12, true),
            new("Taken back", 12, true, true), new("Left", 12, true, true), new("Status", 10),
        ],
        [
            .. rows.Select(row => new ReportRow(
                [row.Date, row.StaffNo, row.Name, row.Amount, row.MonthlyRecovery, row.Recovered, row.Left, row.IsCancelled ? "Cancelled" : null],
                Counts: !row.IsCancelled)),
        ],
        Permission)
    {
        Notes = rows.Any(row => row.IsCancelled) ? [CancelledNote] : [],
    };
}
