namespace SchoolManager.Application.Common;

/// <summary>How a user likes the main window (<c>app_user</c>, TBL-11).</summary>
public sealed record UserChoices(bool Dark, bool SidebarFolded);

public interface IUserChoices
{
    /// <summary>Light and unfolded if there is no data, or no such user.</summary>
    UserChoices Read(long userId);

    Result Save(long userId, UserChoices choices);
}
