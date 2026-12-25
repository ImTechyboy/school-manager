using SchoolManager.Application.Common;

namespace SchoolManager.Application.Security;

/// <summary>
/// Checks one username and password without logging anyone in or out. The login service implements it
/// (TASK-017), with the waits after wrong tries of RULE-40. It never logs what was typed.
/// </summary>
public interface IPasswordCheck
{
    Task<Result<CurrentUser>> CheckAsync(string username, string password, CancellationToken cancel);
}

/// <summary>Who approved one action, and why.</summary>
public sealed record Approval(CurrentUser By, string Reason);

/// <summary>
/// "Principal's approval needed" (UI_GUIDE.md section 6): a principal types their username and password
/// for one action, and the clerk stays logged in. Only a Principal is accepted, never an Admin.
/// </summary>
public sealed class PrincipalApproval(IPasswordCheck passwords)
{
    public const string WrongLogin = "Username or password is wrong.";
    public const string NotPrincipal = "Only the principal can approve this.";
    public const string NoReason = "Enter a reason.";

    public async Task<Result<Approval>> CheckAsync(
        string username, string password, string reason, CancellationToken cancel = default)
    {
        // The boxes are looked at from the top. An empty box is not a wrong try, so it is not counted.
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
        {
            return Refuse(AppErrorKind.Input, WrongLogin);
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return Refuse(AppErrorKind.Input, NoReason);
        }

        var checkedUser = await passwords.CheckAsync(username.Trim(), password, cancel);

        if (!checkedUser.IsSuccess)
        {
            return Result.Failure<Approval>(checkedUser.Error!);
        }

        return checkedUser.Value.Role == Role.Principal
            ? Result.Success(new Approval(checkedUser.Value, reason.Trim()))
            : Refuse(AppErrorKind.Permission, NotPrincipal);
    }

    private static Result<Approval> Refuse(AppErrorKind kind, string message) =>
        Result.Failure<Approval>(new AppError(kind, message));
}
