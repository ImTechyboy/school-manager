using System.Text.Encodings.Web;
using System.Text.Json;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Licence;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.Certificates;

/// <summary>The three kinds of certificate (RULE-14). Each has its own number series.</summary>
public enum CertificateKind
{
    Transfer,
    Bonafide,
    Character,
}

/// <summary>The school's letterhead as a certificate was issued on it: the picture is the attachment, kept for ever.</summary>
/// <param name="AttachmentId">The picture in the attachment table. Zero for a test page.</param>
public sealed record LetterheadInfo(long AttachmentId, string Sha256, int TopMm, int BottomMm);

/// <summary>The student as the certificate says it. Kept as text for ever with the certificate.</summary>
/// <param name="Class">The latest class the student was in. Null if the student was never put in one.</param>
/// <param name="Parent">The main contact, of any relation.</param>
/// <param name="Father">Null if the school has no father on record.</param>
public sealed record CertificatePerson(
    string Name,
    string? NameHindi,
    string AdmissionNo,
    string? Class,
    string? Parent,
    DateOnly DateOfBirth,
    DateOnly AdmittedOn,
    string Address,
    string? Father = null,
    string? Mother = null);

/// <summary>
/// Everything a certificate prints, as it was when it was issued, so that a duplicate always matches
/// (RULE-37). It is kept as text for ever: do not rename a value, and give a new one a default.
/// </summary>
/// <param name="LeftOn">Transfer Certificate only: the last day in this school.</param>
/// <param name="Reason">Transfer Certificate: why the student leaves. Bonafide: what it is for.</param>
/// <param name="Conduct">How the student behaved, in the school's words.</param>
/// <param name="Letterhead">For the LETTERHEAD design: the picture and the two spaces as they were when the certificate was issued (RULE-14). Null for the ready designs.</param>
/// <param name="Design">The look chosen when the certificate was issued. A duplicate prints in it, whatever the school chooses later (RULE-37, DEC-121).</param>
/// <param name="Active">True if the student still studies here, so that a Character certificate says so.</param>
/// <param name="DuesPaise">What the student owed on the day the Transfer Certificate was issued. Zero means paid (RULE-14).</param>
public sealed record CertificateSnapshot(
    string Number,
    CertificateKind Kind,
    DateOnly IssuedOn,
    SchoolSnapshot School,
    CertificatePerson Student,
    DateOnly? LeftOn,
    string? Reason,
    string? Conduct,
    bool Hindi = false,
    long DuesPaise = 0,
    bool Active = false,
    CertificateDesign Design = CertificateDesign.Standard,
    LetterheadInfo? Letterhead = null)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        // Hindi is kept as it is, not as \u codes.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    public string Write() => JsonSerializer.Serialize(this, Json);

    public static CertificateSnapshot Read(string text) => JsonSerializer.Deserialize<CertificateSnapshot>(text, Json)
        ?? throw new JsonException("The certificate has no print details.");
}

/// <summary>What UI-34 needs to know about a student before a certificate is filled in.</summary>
/// <param name="RowVersion">As read, so that two people cannot overwrite each other.</param>
/// <param name="DuesPaise">What the student owes on fees due up to today.</param>
/// <param name="LiveTransfer">The number of the Transfer Certificate that is not cancelled, or null.</param>
public sealed record CertificateStudent(
    long StudentId, long RowVersion, string Name, string AdmissionNo, bool IsActive, long DuesPaise, string? LiveTransfer);

/// <summary>One press of Issue.</summary>
/// <param name="LeftOn">Transfer Certificate: the last day in this school. The student is marked as left from then.</param>
/// <param name="Reason">Transfer Certificate: why. Bonafide: what for (optional).</param>
/// <param name="DuesReason">Only for a Transfer Certificate with unpaid fees: why the principal lets it go on.</param>
public sealed record IssueCertificate(
    long StudentId, long RowVersion, CertificateKind Kind, DateOnly? LeftOn, string? Reason, string? Conduct,
    string? DuesReason = null,
    Func<CertificateSnapshot, bool>? Fits = null);

/// <summary>Tells whether a certificate's details fit on one page in the space a letterhead leaves (DEC-121).</summary>
public interface ICertificateFit
{
    bool Fits(CertificateSnapshot saved);
}

public sealed record SavedCertificate(long Id, CertificateSnapshot Print);

/// <summary>One row of the Issued tab.</summary>
public sealed record IssuedCertificate(
    long Id, long StudentId, CertificateSnapshot Print, long DuesPaise, string? CancelReason, bool IsCancelled);

public interface ICertificateStore
{
    Result<CertificateStudent> ReadStudent(long studentId, CurrentUser user);

    /// <summary>
    /// Saves the certificate, and for a Transfer Certificate marks the student as left, completely or not at
    /// all (REQ-57).
    /// </summary>
    Result<SavedCertificate> Issue(IssueCertificate request, CurrentUser user);

    /// <summary>Every certificate, newest first. Of one student, or of all of them if no student is given.</summary>
    Result<IReadOnlyList<IssuedCertificate>> List(long? studentId, CurrentUser user);

    /// <summary>The school's picture for the top of a certificate. Null if there is none.</summary>
    Result<byte[]?> Logo(long logoId);

    /// <summary>The number is never used again. A student who left is not taken back by this.</summary>
    Result Cancel(long certificateId, string reason, CurrentUser user);
}

/// <summary>When a certificate can be issued (RULE-14, RULE-37), in words for the page.</summary>
public static class CertificateRules
{
    public const string NotFound = "This student was not found.";
    public const string NeedsActive = "A bonafide certificate is only for a student who is in the school now.";
    public const string NeedsLeavingDate = "Enter the day the student leaves.";
    public const string NeedsReason = "Enter the reason for leaving.";
    public const string NeedsConduct = "Enter the conduct.";
    public const string OnlyPrincipal = "Only the principal can allow a Transfer Certificate with unpaid fees.";
    public const int LongestText = 200;
    public const string ReasonTooLong = "The reason can have at most 200 letters.";
    public const string ConductTooLong = "The conduct can have at most 200 letters.";
    public const string NoDuesReason = "Enter the reason for letting it go on.";
    public const string NoCancelReason = "Enter the reason for cancelling.";
    public const string CertificateNotFound = "This certificate was not found.";
    public const string AlreadyCancelled = "This certificate is already cancelled.";

    public static Permission Issue => new(Area.Certificates, Verb.Create);

    public static Permission View => new(Area.Certificates, Verb.View);

    public static Permission Cancel => new(Area.Certificates, Verb.Cancel);

    public static Permission AllowDues => new(Area.TransferCertificateWithDues, Verb.Approve);

    public static string HasLiveTransfer(string number) =>
        $"This student already has Transfer Certificate {number}. Cancel it before issuing another.";

    /// <summary>
    /// What stops a Transfer Certificate for a student who owes money, or null if it may go on. Only the
    /// principal may go on, and only with a reason (RULE-14, REQ-58).
    /// </summary>
    public static string? DuesRefusal(CurrentUser user, string studentName, long duesPaise, string? reason)
    {
        ArgumentNullException.ThrowIfNull(user);

        if (duesPaise <= 0)
        {
            return null;
        }

        var owes = $"{studentName} owes {IndianFormat.Rupees(new Money(duesPaise))}.";

        return RolePermissions.For(user.Role, AllowDues) == Grant.No ? $"{owes} Only the principal can continue."
            : string.IsNullOrWhiteSpace(reason) ? $"{owes} {NoDuesReason}"
            : RolePermissions.Check(user, AllowDues) is { IsSuccess: false } refused ? refused.Error!.Message
            : null;
    }
}

internal static class CertificateAccess
{
    public static async Task<Result<T>> IfAllowedAsync<T>(
        CurrentUser user, Permission permission, Func<Result<T>> work, LicenceUse? use = null)
    {
        var allowed = RolePermissions.Check(user, permission, use);

        return allowed.IsSuccess ? await Task.Run(work) : Result.Failure<T>(allowed.Error!);
    }

    public static Result<T> Wrong<T>(string message) => Result.Failure<T>(new AppError(AppErrorKind.Input, message));
}

public sealed class ReadCertificateStudentAction(ICertificateStore store) : IAction
{
    public static Permission Permission => CertificateRules.View;

    public Task<Result<CertificateStudent>> RunAsync(CurrentUser user, long studentId) =>
        CertificateAccess.IfAllowedAsync(user, Permission, () => store.ReadStudent(studentId, user));
}

public sealed class IssueCertificateAction(ICertificateStore store, IClock clock, ICertificateFit? fit = null) : IAction
{
    public static Permission Permission => CertificateRules.Issue;

    public Task<Result<SavedCertificate>> RunAsync(CurrentUser user, IssueCertificate request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return CertificateAccess.IfAllowedAsync(user, Permission, () =>
        {
            var clean = request with
            {
                Fits = fit is null ? null : fit.Fits,
                Reason = Tidy(request.Reason),
                Conduct = Tidy(request.Conduct),
                DuesReason = Tidy(request.DuesReason),
                LeftOn = request.Kind == CertificateKind.Transfer ? request.LeftOn : null,
            };
            var problem = clean.Kind switch
            {
                CertificateKind.Transfer when clean.LeftOn is null => CertificateRules.NeedsLeavingDate,
                CertificateKind.Transfer when clean.LeftOn > clock.Today => MarkLeftAction.Future,
                _ when clean.Reason?.Length > CertificateRules.LongestText => CertificateRules.ReasonTooLong,
                _ when clean.Conduct?.Length > CertificateRules.LongestText => CertificateRules.ConductTooLong,
                CertificateKind.Transfer when clean.Reason is null => CertificateRules.NeedsReason,
                CertificateKind.Transfer or CertificateKind.Character when clean.Conduct is null => CertificateRules.NeedsConduct,
                _ => null,
            };

            return problem is null ? store.Issue(clean, user) : CertificateAccess.Wrong<SavedCertificate>(problem);
        });
    }

    private static string? Tidy(string? text) => TextCleaner.Clean(text) is { Length: > 0 } clean ? clean : null;
}

public sealed class ReadCertificatesAction(ICertificateStore store) : IAction
{
    public static Permission Permission => CertificateRules.View;

    public Task<Result<IReadOnlyList<IssuedCertificate>>> RunAsync(CurrentUser user, long? studentId = null) =>
        CertificateAccess.IfAllowedAsync(user, Permission, () => store.List(studentId, user));
}

public sealed class CancelCertificateAction(ICertificateStore store) : IAction
{
    public static Permission Permission => CertificateRules.Cancel;

    public Task<Result<bool>> RunAsync(CurrentUser user, long certificateId, string reason) =>
        CertificateAccess.IfAllowedAsync(user, Permission, () =>
        {
            var clean = TextCleaner.Clean(reason);

            if (clean.Length == 0)
            {
                return CertificateAccess.Wrong<bool>(CertificateRules.NoCancelReason);
            }

            var done = store.Cancel(certificateId, clean, user);

            return done.IsSuccess ? Result.Success(true) : Result.Failure<bool>(done.Error!);
        });
}
