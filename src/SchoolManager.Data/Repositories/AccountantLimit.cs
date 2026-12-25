using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Data.Connection;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Data.Repositories;

/// <summary>
/// RULE-03: the rupee total that accountants may give one student in one school year. Manual discounts and
/// removed fines count together. It is checked inside the transaction that saves, so two accountants
/// cannot both use the last rupee.
/// </summary>
internal static class AccountantLimit
{
    /// <summary>Call this before the new rows are added.</summary>
    /// <param name="extra">What is about to be given.</param>
    /// <param name="charge">The fee it is taken off, if that can be one of an earlier school year (BUG-114).</param>
    /// <returns>The user for approved_by, or a failure with <see cref="LimitUse.NeedsPrincipal"/>.</returns>
    public static Result<long> Check(UnitOfWork unit, CurrentUser user, Approval? approval, long studentId, Money extra, long? charge = null)
    {
        if (approval is not null)
        {
            return approval.By.Role == Role.Principal
                ? Result.Success(approval.By.Id)
                : Result.Failure<long>(new AppError(AppErrorKind.Permission, PrincipalApproval.NotPrincipal));
        }

        if (user.Role == Role.Principal)
        {
            return Result.Success(user.Id);
        }

        var use = Read(unit, studentId, charge);

        return use.Used + extra <= use.Limit
            ? Result.Success(user.Id)
            : Result.Failure<long>(new AppError(AppErrorKind.Permission, LimitUse.NeedsPrincipal));
    }

    /// <summary>
    /// What accountants gave this student in the school year of the charge, or in the current one, and the limit.
    /// </summary>
    public static LimitUse Read(UnitOfWork unit, long studentId, long? charge = null) => new(
        new Money(unit.Connection.ExecuteScalar<long>(
            """
            SELECT coalesce(sum(a.amount_paise), 0)
            FROM charge c
            JOIN charge_adjustment a ON a.charge_id = c.id
            JOIN app_user u ON u.id = a.approved_by
            LEFT JOIN concession g ON g.id = a.concession_id
            JOIN enrolment e ON e.id = coalesce(g.enrolment_id, c.enrolment_id)
            WHERE c.student_id = @studentId AND a.reversed_at IS NULL AND u.role = 'ACCOUNTANT'
              AND e.academic_year_id = coalesce(
                (SELECT f.academic_year_id FROM charge o JOIN enrolment f ON f.id = o.enrolment_id WHERE o.id = @charge),
                (SELECT id FROM academic_year WHERE is_current = 1));
            """,
            new { studentId, charge },
            unit.Transaction)),
        new Money(unit.Settings.Get(Settings.AccountantLimitPaise)));
}
