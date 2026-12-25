using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI11_Profile;

namespace SchoolManager.Desktop.Screens.UI10_Students;

/// <summary>Where UI-10 and UI-11 read and save.</summary>
public sealed record StudentParts(
    IStudentQueries Queries,
    IStudentStore Store,
    IStudentMoves Moves,
    IChargeStore Charges,
    IDiscountStore Discounts,
    PrincipalApproval Approval,
    IPhotoShrinker Photos,
    IClock Clock);

/// <summary>The Students page: the list, and in its place the profile of one student.</summary>
public sealed class StudentsPage : UserControl, IPageFooter, IUnsavedWork
{
    private readonly StudentParts _parts;
    private readonly CurrentUser _user;

    public StudentsPage(StudentParts parts, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(user);
        _parts = parts;
        _user = user;
        Focusable = false;
        List = new StudentListView(parts, user);
        List.ProfileAsked += (_, id) => OpenProfile(id);
        Content = List;
        PageRoom.Fill(this);
    }

    /// <summary>Kept while a profile is open, so that its filters, its page and its row are still there.</summary>
    public StudentListView List { get; }

    /// <summary>Null while the list is shown.</summary>
    public ProfileView? Profile => Content as ProfileView;

    public Button? MainButton => Profile?.EditButton;

    public event EventHandler? MainButtonChanged;

    public bool HasUnsavedWork => Profile?.HasUnsavedWork == true;

    private void OpenProfile(long studentId)
    {
        var profile = new ProfileView(_parts, _user, studentId);
        profile.BackAsked += async (_, _) =>
        {
            Content = List;
            MainButtonChanged?.Invoke(this, EventArgs.Empty);
            await List.ReturnAsync();
        };
        Content = profile;
        MainButtonChanged?.Invoke(this, EventArgs.Empty);
    }
}
