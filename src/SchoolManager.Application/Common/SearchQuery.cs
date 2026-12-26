using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;

namespace SchoolManager.Application.Common;

/// <summary>What the quick search looks for.</summary>
/// <param name="TeacherId">Only students in the classes of this user. Null for every student.</param>
/// <param name="Receipts">False if the user may not see receipts. Then they are not read.</param>
/// <param name="Most">The most students, and the most receipts, to give back.</param>
public sealed record SearchQuestion(string Text, long? TeacherId, bool Receipts, int Most);

/// <summary>One group of what was found, the best match first.</summary>
/// <param name="More">How many others match too.</param>
public sealed record SearchGroup<T>(IReadOnlyList<T> Rows, int More)
{
    public static SearchGroup<T> None { get; } = new([], 0);
}

public sealed record SearchResult(SearchGroup<StudentRow> Students, SearchGroup<ReceiptRow> Receipts);

public interface ISearchQueries
{
    Result<SearchResult> Find(SearchQuestion question);
}

/// <summary>UI-09. A teacher finds only their own students, and receipts are only for roles that see fees.</summary>
public sealed class SearchQuery(ISearchQueries queries) : IAction
{
    /// <summary>For each group (UI-09).</summary>
    public const int MostShown = 8;

    public static Permission Permission => new(Area.StudentDetails, Verb.View);

    public async Task<Result<SearchResult>> RunAsync(CurrentUser user, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var allowed = RolePermissions.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return Result.Failure<SearchResult>(allowed.Error!);
        }

        var question = new SearchQuestion(
            text,
            ReadStudentsAction.TeacherId(user, allowed.Value),
            RolePermissions.For(user.Role, ReadReceiptsAction.Permission) == Grant.Yes,
            MostShown);
        return await Task.Run(() => queries.Find(question));
    }
}
