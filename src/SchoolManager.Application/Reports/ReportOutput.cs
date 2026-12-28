using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Licence;

namespace SchoolManager.Application.Reports;

/// <summary>Slow, so none of these is called on the screen's thread. A printer problem is in the answer.</summary>
public interface IReportPaper
{
    IReadOnlyList<string> Printers();

    TestPrint Print(ReportTable table, string printer);

    Result SavePdf(ReportTable table, string path);

    Result SaveExcel(ReportTable table, string path);
}

/// <summary>Makes any report of the page. Each group checks its own permission.</summary>
public sealed class ReportMaker(
    IReportStore store, FeeReportsAction fees, DiscountReportAction discounts, StudentReportsAction students,
    MoneyReportsAction money, AttendanceReportsAction? attendance = null, ExamReportsAction? exams = null, PayrollReportsAction? payroll = null)
{
    public FeeReportsAction Fees => fees;

    public StudentReportsAction Students => students;

    public MoneyReportsAction Money => money;

    /// <summary>The years and classes to choose from, for a role that has any report.</summary>
    public async Task<Result<ReportStart>> StartAsync(CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        if (ReportList.For(user.Role) is not [var first, ..])
        {
            return Result.Failure<ReportStart>(RolePermissions.Check(user, FeeReportsAction.Permission).Error!);
        }

        var start = await FeeSetupAccess.IfAllowedAsync(user, first.Needed, () => ReportSteps.With(
            store.Years(), years => ReportSteps.With(students.Sections(), sections => new ReportStart(years, sections))));

        // The sections with an exam are only read for a role that has the exam reports.
        if (!start.IsSuccess || exams is null || RolePermissions.For(user.Role, ExamReportsAction.Permission) != Grant.Yes)
        {
            return start;
        }

        var choices = await exams.ChoicesAsync(user);

        return Result.Success(start.Value with { Exams = choices.IsSuccess ? choices.Value : [], ExamsFailed = choices.IsSuccess ? null : choices.Error });
    }

    public Task<Result<ReportTable>> MakeAsync(CurrentUser user, ReportRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return request.Kind switch
        {
            ReportKind.MonthlyRegister or ReportKind.LowAttendance => attendance is null
                ? Task.FromResult(Result.Failure<ReportTable>(new AppError(AppErrorKind.Rule, "Attendance reports are not ready.")))
                : attendance.RunAsync(user, request),
            ReportKind.ClassResults or ReportKind.SubjectAverages => exams is null
                ? Task.FromResult(Result.Failure<ReportTable>(new AppError(AppErrorKind.Rule, "Exam reports are not ready.")))
                : exams.RunAsync(user, request),
            ReportKind.SalaryRegister or ReportKind.Advances => payroll is null
                ? Task.FromResult(Result.Failure<ReportTable>(new AppError(AppErrorKind.Rule, "Staff reports are not ready.")))
                : payroll.RunAsync(user, request),
            ReportKind.Discounts => discounts.RunAsync(user, request),
            ReportKind.DailyBook or ReportKind.Expenses => money.RunAsync(user, request),
            ReportKind.ClassList or ReportKind.Admissions or ReportKind.Left or ReportKind.Birthdays => students.RunAsync(user, request),
            _ => fees.RunAsync(user, request),
        };
    }
}

/// <summary>Prints a report, or saves it as a PDF or an Excel file, for those who may export what is in it.</summary>
public sealed class ReportOutput(IReportPaper paper, IPcSettings pc)
{
    /// <summary>About 150 pages. The Excel file has no limit.</summary>
    public const int MostRows = 5000;

    public const string TooMany = "At most 5,000 rows can be printed or saved as a PDF. Choose fewer, or use Excel.";
    public const string NoPrinter = "Choose a printer.";

    public static bool FitsPaper(ReportTable table)
    {
        ArgumentNullException.ThrowIfNull(table);

        return table.Rows.Count <= MostRows;
    }

    /// <summary>
    /// The printers of this PC, and the one to offer first: the receipt printer, unless it prints on 80mm paper.
    /// </summary>
    public Task<Result<(IReadOnlyList<string> All, string? First)>> PrintersAsync(CurrentUser user, ReportTable table)
    {
        ArgumentNullException.ThrowIfNull(table);

        return FeeSetupAccess.IfAllowedAsync(user, table.Needed, () => Result.Success(PagePrinters.Of(paper.Printers(), pc)), LicenceUse.Export);
    }

    public Task<Result<TestPrint>> PrintAsync(CurrentUser user, ReportTable table, string? printer)
    {
        ArgumentNullException.ThrowIfNull(table);

        return FeeSetupAccess.IfAllowedAsync(user, table.Needed, () =>
            !FitsPaper(table) ? FeeSetupAccess.Wrong<TestPrint>(TooMany)
            : string.IsNullOrWhiteSpace(printer) ? FeeSetupAccess.Wrong<TestPrint>(NoPrinter)
            : Result.Success(paper.Print(table, printer)), LicenceUse.Export);
    }

    public async Task<Result> SavePdfAsync(CurrentUser user, ReportTable table, string path)
    {
        ArgumentNullException.ThrowIfNull(table);

        return await FeeSetupAccess.IfAllowedAsync(user, table.Needed, () =>
            FitsPaper(table) ? FeeSetupAccess.Done(paper.SavePdf(table, path)) : FeeSetupAccess.Wrong<bool>(TooMany), LicenceUse.Export);
    }

    public async Task<Result> SaveExcelAsync(CurrentUser user, ReportTable table, string path)
    {
        ArgumentNullException.ThrowIfNull(table);

        return await FeeSetupAccess.IfAllowedAsync(user, table.Needed, () => FeeSetupAccess.Done(paper.SaveExcel(table, path)), LicenceUse.Export);
    }
}

/// <summary>Finding a printer for A4 pages.</summary>
internal static class PagePrinters
{
    public static (IReadOnlyList<string> All, string? First) Of(IReadOnlyList<string> all, IPcSettings pc)
    {
        var here = pc.Read();
        var known = here.Layout == ReceiptLayout.A4 ? all.FirstOrDefault(name => name == here.Printer) : null;

        return (all, known ?? all.FirstOrDefault(name => name != here.Printer));
    }
}
