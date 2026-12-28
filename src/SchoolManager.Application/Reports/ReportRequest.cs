using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Application.Reports;

/// <summary>The reports of UI-40 that are built.</summary>
public enum ReportKind
{
    DailyCollection,
    FeeTypes,
    UnpaidFees,
    Discounts,
    CancelledReceipts,
    Refunds,
    Cheques,
    DailyBook,
    Expenses,
    ClassList,
    Admissions,
    Left,
    Birthdays,
    MonthlyRegister,
    LowAttendance,
    ClassResults,
    SubjectAverages,
    SalaryRegister,
    Advances,
}

/// <summary>What the user can choose for a report.</summary>
public enum ReportChoice
{
    Period,
    Class,
    ClassAndSection,
    Month,
    PeriodAndCheque,
    ClassSectionAndMonth,
    PeriodAndClass,
    SectionAndExam,
}

/// <summary>The period that a report opens with.</summary>
public enum FirstPeriod
{
    Today,
    ThisMonth,
    SchoolYear,
}

/// <param name="Name">Such as "Financial year 2026-27", so that the page says which year was used. Null for dates of the user.</param>
public sealed record ReportPeriod(DateOnly From, DateOnly To, string? Name = null)
{
    public bool Holds(DateOnly day) => day >= From && day <= To;

    public string Words
    {
        get
        {
            var dates = From == To ? IndianFormat.Date(From) : $"{IndianFormat.Date(From)} to {IndianFormat.Date(To)}";
            return Name is null ? dates : $"{Name} ({dates})";
        }
    }

    public static ReportPeriod Month(DateOnly day)
    {
        var first = new DateOnly(day.Year, day.Month, 1);
        return new(first, first.AddMonths(1).AddDays(-1));
    }
}

/// <summary>One line of the Reports page.</summary>
public sealed record ReportInfo(
    ReportKind Kind, string Group, string Title, string Help, ReportChoice Choice, Permission Needed,
    FirstPeriod First = FirstPeriod.ThisMonth);

/// <param name="ClassId">Null for all classes.</param>
/// <param name="Month">1 to 12, only for the birthdays.</param>
/// <param name="ExamId">Only for the exam reports, which are for one section (<paramref name="SectionId"/>) and one exam.</param>
public sealed record ReportRequest(
    ReportKind Kind, ReportPeriod Period, long? ClassId = null, long? SectionId = null, int Month = 1,
    ChequeStatus? Cheque = null, long? ExamId = null);

/// <summary>The list of reports, in the order of the page.</summary>
public static class ReportList
{
    public const string Fees = "Fees";
    public const string Money = "Money";
    public const string Students = "Students";
    public const string Attendance = "Attendance";
    public const string Exams = "Exams";
    public const string Staff = "Staff";

    private static readonly ReportInfo[] All =
    [
        new(ReportKind.DailyCollection, Fees, "Daily collection", "Money received, by day and by way of paying",
            ReportChoice.Period, FeeReportsAction.Permission, FirstPeriod.Today),
        new(ReportKind.FeeTypes, Fees, "Collection by fee type", "Money received for tuition, exams and so on",
            ReportChoice.Period, FeeReportsAction.Permission),
        new(ReportKind.UnpaidFees, Fees, "Unpaid fees", "Who owes money today, with late fines",
            ReportChoice.Class, FeeReportsAction.Permission),
        new(ReportKind.Discounts, Fees, "Discounts and removed fines", "The total given by each staff member",
            ReportChoice.Period, DiscountReportAction.Permission),
        new(ReportKind.CancelledReceipts, Fees, "Cancelled receipts", "Who cancelled them, when and why",
            ReportChoice.Period, FeeReportsAction.Permission),
        new(ReportKind.Refunds, Fees, "Refunds", "Money paid back, to whom and why",
            ReportChoice.Period, FeeReportsAction.Permission),
        new(ReportKind.Cheques, Fees, "Cheques", "Pending, cleared and bounced",
            ReportChoice.PeriodAndCheque, FeeReportsAction.Permission, FirstPeriod.SchoolYear),
        new(ReportKind.DailyBook, Money, "Daily book", "Cash, UPI, card and bank, in and out",
            ReportChoice.Period, MoneyReportsAction.Permission, FirstPeriod.Today),
        new(ReportKind.Expenses, Money, "Expenses by category", "Every expense, with a total for each category",
            ReportChoice.Period, MoneyReportsAction.Permission),
        new(ReportKind.ClassList, Students, "Class list", "The students of a class, by roll number",
            ReportChoice.ClassAndSection, StudentReportsAction.Permission),
        new(ReportKind.Admissions, Students, "Admissions", "Students admitted in a period",
            ReportChoice.Period, StudentReportsAction.Permission, FirstPeriod.SchoolYear),
        new(ReportKind.Left, Students, "Students who left", "With the date and the reason",
            ReportChoice.Period, StudentReportsAction.Permission, FirstPeriod.SchoolYear),
        new(ReportKind.Birthdays, Students, "Birthdays", "The birthdays of a month",
            ReportChoice.Month, StudentReportsAction.Permission),
        new(ReportKind.MonthlyRegister, Attendance, "Monthly register", "Each student's marks for the month, with totals",
            ReportChoice.ClassSectionAndMonth, AttendanceReportsAction.Permission),
        new(ReportKind.LowAttendance, Attendance, "Low attendance", $"Students below {AttendanceReportsAction.LowBelow}% in a period",
            ReportChoice.PeriodAndClass, AttendanceReportsAction.Permission, FirstPeriod.SchoolYear),
        new(ReportKind.ClassResults, Exams, "Class result sheet", "The subject totals and the result of each student, as on the report cards",
            ReportChoice.SectionAndExam, ExamReportsAction.Permission),
        new(ReportKind.SubjectAverages, Exams, "Subject averages", "The average, highest and lowest total of each subject",
            ReportChoice.SectionAndExam, ExamReportsAction.Permission),
        new(ReportKind.SalaryRegister, Staff, "Salary register", "Each final payslip of the months in a period, with pay and the day it was paid",
            ReportChoice.Period, PayrollReportsAction.Permission),
        new(ReportKind.Advances, Staff, "Advances", "Money given early, what was taken back and what is left",
            ReportChoice.Period, PayrollReportsAction.Permission, FirstPeriod.SchoolYear),
    ];

    /// <summary>Only the reports this role may export.</summary>
    public static IReadOnlyList<ReportInfo> For(Role role) =>
        [.. All.Where(report => RolePermissions.For(role, report.Needed) == Grant.Yes)];
}
