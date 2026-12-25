using SchoolManager.Application.Security;

namespace SchoolManager.Application.Common;

/// <summary>Who is doing something.</summary>
public sealed record CurrentUser(long Id, string Name, Role Role)
{
    /// <summary>User 1, for rows the app makes by itself. It has no permissions.</summary>
    public static CurrentUser System { get; } = new(1, "System", Role.System);
}
