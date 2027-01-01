using System.Windows.Controls;
using SchoolManager.Application.Certificates;
using SchoolManager.Application.IdCards;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Reports;
using SchoolManager.Application.Security;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Students;
using SchoolManager.Application.Transport;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI11_Profile;
using SchoolManager.Desktop.Screens.UI12_Admission;
using SchoolManager.Desktop.Screens.UI13_Import;

namespace SchoolManager.Desktop.Screens.UI10_Students;

/// <summary>Where UI-10 to UI-13 read and save.</summary>
public sealed record StudentParts(
    IStudentQueries Queries,
    IStudentStore Store,
    IStudentMoves Moves,
    IChargeStore Charges,
    IDiscountStore Discounts,
    ILateFineStore Fines,
    PrincipalApproval Approval,
    IPhotoShrinker Photos,
    IImportStore Imports,
    IStudentSheets Sheets,
    ISiblingStore Siblings,
    IClock Clock)
{
    /// <summary>For Excel and Print of the list.</summary>
    public ReportParts? Reports { get; init; }

    /// <summary>For the Attendance tab of the profile (UI-11). Null if there is none.</summary>
    public ReadStudentAttendanceAction? Attendance { get; init; }

    /// <summary>Certificates (UI-34, TASK-067). The tab is not shown without all three.</summary>
    public ICertificateStore? Certificates { get; init; }

    public ICertificatePaper? CertificatePaper { get; init; }

    public IPcSettings? Pc { get; init; }

    /// <summary>The Look tab of the Certificates page (UI-34, TASK-081), for the principal.</summary>
    public ICertificateLookStore? CertificateLook { get; init; }

    public ICertificatePictures? CertificatePictures { get; init; }

    public ICertificateFit? CertificateFit { get; init; }

    public bool HasLook => CertificateLook is not null && CertificatePictures is not null && CertificatePaper is not null && Pc is not null;

    /// <summary>ID cards (UI-35, TASK-068). The tab is not shown without both and a printer setting.</summary>
    public IIdCardStore? IdCards { get; init; }

    public IIdCardPaper? IdCardPaper { get; init; }

    /// <summary>Saves the ID cards as PDF files for an outside printer (TASK-089). Without it the export is not shown.</summary>
    public IIdCardPdf? IdCardPdf { get; init; }

    /// <summary>The style and colour of the ID cards, and the picture of one card (UI-35, TASK-088). Without them the tab prints in the saved look and shows no preview.</summary>
    public IIdCardLookStore? IdCardLooks { get; init; }

    public IIdCardPreview? IdCardPreview { get; init; }

    public IIdCardFit? IdCardFit { get; init; }

    public bool HasIdCards => IdCards is not null && IdCardPaper is not null && Pc is not null;

    /// <summary>The houses of the school (TASK-087). Without it the House box is not shown.</summary>
    public IHouseStore? Houses { get; init; }

    /// <summary>The bus stops, for the box of the new admission (UI-12, TASK-072). Without it the box is not shown.</summary>
    public ITransportStore? Transport { get; init; }

    public bool HasCertificates => Certificates is not null && CertificatePaper is not null && Pc is not null;
}

/// <summary>What the last step of setup can open on the Students page (UI-03).</summary>
public enum StudentsPart
{
    Import,
    Admission,
}

/// <summary>The Students page: the list, and in its place the profile of one student, a new admission or an import.</summary>
public sealed class StudentsPage : UserControl, IPageFooter, IUnsavedWork, IFitsNarrow
{
    private readonly StudentParts _parts;
    private readonly CurrentUser _user;
    private AdmissionView? _admission;

    public StudentsPage(StudentParts parts, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(user);
        _parts = parts;
        _user = user;
        Focusable = false;
        List = new StudentListView(parts, user);
        List.ProfileAsked += (_, id) => OpenProfile(id);
        List.AdmissionAsked += (_, _) => OpenAdmission();
        List.CollectAsked += OnCollectAsked;
        List.ImportAsked += (_, _) => OpenImport();
        Content = List;
        PageRoom.Fill(this);
    }

    /// <summary>Kept while another part is open, so that its filters, its page and its row are still there.</summary>
    public StudentListView List { get; }

    /// <summary>Null while no profile is shown.</summary>
    public ProfileView? Profile => Content as ProfileView;

    /// <summary>Null while no admission is shown.</summary>
    public AdmissionView? Admission => Content as AdmissionView;

    /// <summary>Null while no import is shown.</summary>
    public ImportView? Import => Content as ImportView;

    public Button? MainButton => Content switch
    {
        ProfileView profile => profile.EditButton,
        AdmissionView admission => admission.MainButton,
        ImportView import => import.MainButton,
        _ => List.AdmitButton,
    };

    /// <summary>The list, the admission, the profile and the import fit a window down to 540 (Issue 253): each shown page says so.</summary>
    public bool FitsNarrow => Content == List || (Content as IFitsNarrow)?.FitsNarrow == true;

    public Button? NewButton => Content == List ? List.AdmitButton : null;

    public Button? PrintButton => Content == List ? List.PrintButton : null;

    public event EventHandler? MainButtonChanged;

    /// <summary>Collect fee was pressed for this student (UI-14).</summary>
    public event EventHandler<long>? CollectAsked;

    /// <summary>DEC-71: only those who take fees see the button.</summary>
    internal static bool MayCollect(CurrentUser user) =>
        RolePermissions.For(user.Role, CollectFeeAction.Permission) == Grant.Yes;

    // An admission can wait behind the profile of a possible duplicate.
    public bool HasUnsavedWork => Profile?.HasUnsavedWork == true || _admission?.HasUnsavedWork == true
        || Import?.HasUnsavedWork == true;

    private void Show(UserControl part)
    {
        Content = part;
        MainButtonChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnCollectAsked(object? sender, long studentId) => CollectAsked?.Invoke(this, studentId);

    public void Open(StudentsPart part)
    {
        if (part == StudentsPart.Import)
        {
            OpenImport();
        }
        else
        {
            OpenAdmission();
        }
    }

    /// <summary>The profile of one student, in place of the list.</summary>
    public void OpenProfile(long studentId)
    {
        var profile = _admission is null
            ? new ProfileView(_parts, _user, studentId)
            : new ProfileView(_parts, _user, studentId, "Back to new admission");
        profile.CollectAsked += OnCollectAsked;
        profile.BackAsked += async (_, _) =>
        {
            if (_admission is { } waiting)
            {
                Show(waiting);
                return;
            }

            Show(List);
            await List.ReturnAsync(studentId);
        };
        Show(profile);
    }

    private void OpenAdmission()
    {
        var admission = _admission = new AdmissionView(_parts, _user);
        admission.MainButtonChanged += (_, _) => MainButtonChanged?.Invoke(this, EventArgs.Empty);
        admission.CollectAsked += OnCollectAsked;
        admission.DuplicateAsked += (_, id) => OpenProfile(id);
        admission.ProfileAsked += (_, id) =>
        {
            _admission = null;
            OpenProfile(id);
        };
        admission.BackAsked += async (_, admitted) =>
        {
            _admission = null;
            Show(List);
            await List.ReturnAsync(admitted);
        };
        Show(admission);
    }

    private void OpenImport()
    {
        var import = new ImportView(_parts, _user);
        import.MainButtonChanged += (_, _) => MainButtonChanged?.Invoke(this, EventArgs.Empty);
        import.BackAsked += async (_, _) =>
        {
            Show(List);
            await List.ReturnAsync();
        };
        Show(import);
    }
}
