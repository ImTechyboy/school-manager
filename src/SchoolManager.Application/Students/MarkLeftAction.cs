using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.Students;

/// <summary>
/// The student is kept, never deleted (RULE-36). Unpaid fees due after the leaving date are cancelled,
/// and fees due on or before it stay owed (RULE-24).
/// </summary>
public sealed class MarkLeftAction(IStudentMoves moves, IClock clock) : IAction
{
    public const string NoDate = "Enter the leaving date.";
    public const string Future = "The leaving date cannot be in the future.";
    public const string NoReason = "Enter the reason.";
    public const string TooEarly = "The leaving date is before the day the student joined the class.";

    public static Permission Permission => new(Area.StudentLeaving, Verb.Create);

    public async Task<Result> RunAsync(CurrentUser user, Leaving leaving)
    {
        ArgumentNullException.ThrowIfNull(leaving);
        var allowed = StudentRules.Allowed(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        var reason = TextCleaner.Clean(leaving.Reason);
        var wrong = leaving.LeftOn is not { } day ? NoDate
            : day > clock.Today ? Future
            : reason.Length == 0 ? NoReason
            : null;

        return wrong is null
            ? await Task.Run(() => moves.MarkLeft(leaving with { Reason = reason }, user))
            : StudentRules.Refuse<bool>(wrong);
    }
}

/// <summary>
/// A student who left comes back, or was marked as left by mistake. The fees that leaving cancelled are
/// owed again, from the month or term of the day the student is back.
/// </summary>
public sealed class TakeBackAction(IStudentMoves moves, IClock clock) : IAction
{
    public const string NoDate = "Enter the day the student is back.";
    public const string Future = "The day the student is back cannot be in the future.";
    public const string TooEarly = "The student was still in school on that day.";
    public const string OtherYear = "This student left in an earlier school year, so this cannot be undone here.";
    public const string HiddenClass = "The student's class is not in use. Tick it in Settings first.";

    public static Permission Permission => new(Area.StudentLeaving, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, Returning returning)
    {
        ArgumentNullException.ThrowIfNull(returning);
        var allowed = StudentRules.Allowed(user, Permission);

        return !allowed.IsSuccess ? allowed
            : returning.BackOn is not { } day ? StudentRules.Refuse<bool>(NoDate)
            : day > clock.Today ? StudentRules.Refuse<bool>(Future)
            : await Task.Run(() => moves.TakeBack(returning, user));
    }
}
