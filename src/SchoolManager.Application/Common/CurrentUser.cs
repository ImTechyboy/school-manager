using SchoolManager.Application.Security;

namespace SchoolManager.Application.Common;

/// <summary>Who is doing something.</summary>
public sealed record CurrentUser(long Id, string Name, Role Role)
{
    /// <summary>
    /// Set for a logged-in user of a real school. Without a valid key it limits what they can save
    /// (RULE-16). Null means no limit.
    /// </summary>
    public LicenceGate? Licence { get; init; }

    /// <summary>User 1, for rows the app makes by itself. It has no permissions.</summary>
    public static CurrentUser System { get; } = new(1, "System", Role.System);
}
