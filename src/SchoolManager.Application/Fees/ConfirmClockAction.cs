using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;

namespace SchoolManager.Application.Fees;

public interface IClockStore
{
    /// <summary>
    /// Saves a history row. From then on, only records saved after it are compared with the PC's clock (DEC-39).
    /// </summary>
    /// <returns>False if the clock was not wrong, so there was nothing to confirm.</returns>
    Result<bool> ConfirmClock(CurrentUser user);
}

/// <summary>
/// "The date is right": the principal says that the PC's date is right, although a saved record is later
/// (RULE-23). When somebody else is logged in, the user here is the principal from the approval box.
/// </summary>
public sealed class ConfirmClockAction(IClockStore store) : IAction
{
    public static Permission Permission => new(Area.Settings, Verb.Edit);

    public async Task<Result<bool>> RunAsync(CurrentUser user)
    {
        var allowed = SettingsAccess.Check(user, Permission, SettingOwner.Principal);

        return allowed.IsSuccess
            ? await Task.Run(() => store.ConfirmClock(user))
            : Result.Failure<bool>(allowed.Error!);
    }
}
