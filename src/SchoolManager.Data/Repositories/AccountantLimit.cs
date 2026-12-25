using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Data.Connection;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Data.Repositories;

/// <summary>
/// RULE-03: the rupee total that accountants may give one student in one school year. Manual discounts and
/// removed fines count together, in the school year of the fee they belong to (DEC-66). It is checked inside the transaction that saves, so two accountants
/// cannot both use the last rupee.
/// </summary>
internal static class AccountantLimit
{
    /// <summary>Call this before the new rows are added.</summary>
    /// <param name="extra">What is about to be given.</param>
    /// <param name="charge">The fee it is given on. Its school year counts. Null means the current year.</param>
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

    /// <summary>What accountants gave this student in one school year, and the limit.</summary>
    /// <remarks>
    /// Only a principal and accountants can approve. So everyone who is not a principal now counts, also an
    /// accountant whose role was changed later (BUG-153).
    /// </remarks>
    /// <param name="charge">A fee of that year. Null, or previous dues, which have no year of their own, means the current year.</param>
    public static LimitUse Read(UnitOfWork unit, long studentId, long? charge = null) => new(
        new Money(unit.Connection.ExecuteScalar<long>(
            """
            SELECT coalesce(sum(a.amount_paise), 0)
            FROM charge c
            JOIN charge_adjustment a ON a.charge_id = c.id
            JOIN app_user u ON u.id = a.approved_by
            LEFT JOIN concession g ON g.id = a.concession_id
            LEFT JOIN enrolment e ON e.id = CASE c.source
                WHEN 'PREVIOUS_DUES' THEN g.enrolment_id ELSE coalesce(c.enrolment_id, g.enrolment_id) END
            WHERE c.student_id = @studentId AND a.reversed_at IS NULL AND u.role NOT IN ('PRINCIPAL', 'SYSTEM')
              AND coalesce(
                e.academic_year_id,
                (SELECT id FROM academic_year WHERE date(a.created_at, 'localtime') BETWEEN start_date AND end_date),
                (SELECT id FROM academic_year WHERE is_current = 1)) = coalesce(
                (SELECT f.academic_year_id FROM charge o JOIN enrolment f ON f.id = o.enrolment_id
                 WHERE o.id = @charge AND o.source <> 'PREVIOUS_DUES'),
                (SELECT id FROM academic_year WHERE is_current = 1));
            """,
            new { studentId, charge },
            unit.Transaction)),
        new Money(unit.Settings.Get(Settings.AccountantLimitPaise)));
}
