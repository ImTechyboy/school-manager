using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Licence;

namespace SchoolManager.Application.SchoolSettings;

/// <summary>
/// The principal sees and changes every setting. An admin sees and changes only those marked A in
/// BUSINESS_RULES.md section 12.
/// </summary>
public static class SettingsAccess
{
    public static Result Check(CurrentUser user, Permission permission, SettingOwner owner, LicenceUse? use = null)
    {
        var allowed = RolePermissions.Check(user, permission, use);

        if (!allowed.IsSuccess)
        {
            return Result.Failure(allowed.Error!);
        }

        return allowed.Value == Grant.Yes || (allowed.Value == Grant.ItemsMarkedA && owner == SettingOwner.PrincipalOrAdmin)
            ? Result.Success()
            : Result.Failure(new AppError(AppErrorKind.Permission, "You are not allowed to do this."));
    }
}
