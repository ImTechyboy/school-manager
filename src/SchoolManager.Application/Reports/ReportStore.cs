using SchoolManager.Application.Common;
using SchoolManager.Application.Students;
using SchoolManager.Domain.Amounts;
using SchoolManager.Application.Fees;

namespace SchoolManager.Application.Reports;

/// <summary>What the Reports page needs before a report is chosen. The newest year is first.</summary>
/// <param name="CurrentSchool">The running school year. It is also in <paramref name="School"/>.</param>
public sealed record ReportYears(
    DateOnly Today, IReadOnlyList<ReportPeriod> Financial, IReadOnlyList<ReportPeriod> School, ReportPeriod? CurrentSchool);

/// <summary>What the Reports page offers to choose from.</summary>
/// <param name="Exams">The sections that have an exam, for the exam reports. Null when this user has none of those.</param>
/// <param name="ExamsFailed">Why the sections with an exam could not be read, so the page says that and not that there is no exam.</param>
public sealed record ReportStart(ReportYears Years, IReadOnlyList<SectionChoice> Sections, IReadOnlyList<Exams.CardClass>? Exams = null, AppError? ExamsFailed = null);

/// <summary>The money received for one fee type.</summary>
/// <param name="Received">Without cheques that still wait.</param>
/// <param name="Gst">The GST inside it.</param>
/// <param name="Pending">Cheques that still wait.</param>
/// <param name="Refunded">Paid back later.</param>
public sealed record FeeTypeMoney(string FeeType, Money Received, Money Gst, Money Pending, Money Refunded);

/// <summary>What one staff member approved (RULE-03). Cancelled ones are not in it.</summary>
public sealed record GivenBy(string Staff, Money Discounts, Money Fines);

public sealed record CancelledReceipt(
    string Number, DateOnly Date, string Student, string Class, Money Total, DateOnly CancelledOn, string By, string Reason);

public sealed record PaidBack(
    DateOnly Date, string Number, string Receipt, string Student, string Class, PaymentMode PaidBy, string By, string Reason,
    Money Total);

public sealed record ExpenseLine(
    DateOnly Date, string Number, string Category, string PaidTo, PaymentMode PaidBy, string? Note, Money Amount, bool IsCancelled);

/// <summary>A student who joined or left.</summary>
/// <param name="ClassName">The latest class. Empty if the student was never in one.</param>
public sealed record StudentMove(
    DateOnly On, string AdmissionNo, string Name, string? NameHindi, string ClassName, string? Parent, string? Phone,
    bool HasPassedOut, string? Reason);

public sealed record StudentBirthday(DateOnly Born, string AdmissionNo, string Name, string? NameHindi, string ClassName, string? Phone);

/// <summary>What the reports read and the lists do not have.</summary>
public interface IReportStore
{
    Result<ReportHead> Head();

    Result<ReportYears> Years();

    /// <summary>By the day of the receipt, in the order of the fee types. Cancelled and bounced receipts are left out.</summary>
    Result<IReadOnlyList<FeeTypeMoney>> FeeTypes(ReportPeriod period);

    /// <summary>By the day on which it was given.</summary>
    Result<IReadOnlyList<GivenBy>> Given(ReportPeriod period);

    /// <summary>By the day of the cancelling, the newest first.</summary>
    Result<IReadOnlyList<CancelledReceipt>> Cancelled(ReportPeriod period);

    /// <summary>By the day of the refund, the oldest first.</summary>
    Result<IReadOnlyList<PaidBack>> Refunds(ReportPeriod period);

    /// <summary>By the date of the expense, the oldest first. Cancelled ones are in it, and marked.</summary>
    Result<IReadOnlyList<ExpenseLine>> Expenses(ReportPeriod period);

    Result<IReadOnlyList<StudentMove>> Admitted(ReportPeriod period);

    Result<IReadOnlyList<StudentMove>> Left(ReportPeriod period);

    /// <summary>The newest first, by admission date, and then the last one entered (UI-08).</summary>
    Result<IReadOnlyList<StudentMove>> LastAdmitted(int count);

    /// <summary>Students of the school whose birthday is in this month, by day.</summary>
    Result<IReadOnlyList<StudentBirthday>> Birthdays(int month);
}
