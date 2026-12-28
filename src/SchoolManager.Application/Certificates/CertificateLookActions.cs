using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Licence;

namespace SchoolManager.Application.Certificates;

/// <summary>How the school's certificates look now (DEC-121). The letterhead values count only for LETTERHEAD.</summary>
public sealed record CertificateLook(CertificateDesign Design, long? LetterheadId = null, int TopMm = 40, int BottomMm = 25);

public interface ICertificateLookStore
{
    Result<CertificateLook> Read();

    /// <summary>Saves the look and writes who changed it, with the old and new choice. The caller checks the permission.</summary>
    Result Save(CertificateLook look, CurrentUser user);

    /// <summary>The school's own details, for a test page. Null before the setup is finished.</summary>
    Result<SchoolSnapshot?> School();

    /// <summary>The school's picture for the top of a certificate. Null if there is none.</summary>
    Result<byte[]?> Logo(long logoId);
}

/// <summary>Draws one certificate as a picture, for the small pictures and the preview of the Look tab.</summary>
public interface ICertificatePictures
{
    /// <summary>The first page as a PNG. <paramref name="dotsPerInch"/> is about 40 for a small picture.</summary>
    byte[] Picture(CertificatePrint certificate, int dotsPerInch);
}

public static class CertificateLookRules
{
    /// <summary>Only the principal looks at the choice and changes it (DEC-121).</summary>
    public static Permission Change => new(Area.Settings, Verb.Edit);

    public static Permission See => new(Area.Settings, Verb.View);

    public const string UseReadyDesign = "Choose a ready design.";

    /// <summary>Made-up details, never a real student, for a preview and the test page (DEC-121).</summary>
    public static CertificatePrint Sample(CertificateKind kind, CertificateDesign design, SchoolSnapshot school, byte[]? logo, bool hindi)
    {
        ArgumentNullException.ThrowIfNull(school);

        var person = new CertificatePerson(
            "Asha Verma", hindi ? "आशा वर्मा" : null, "SAMPLE-001", "Class 8 A", "Rakesh Verma", new DateOnly(2013, 5, 1),
            new DateOnly(2019, 4, 1), "12, Gandhi Nagar, Jaipur", "Rakesh Verma", "Sunita Verma");
        var saved = new CertificateSnapshot(
            kind switch { CertificateKind.Transfer => "TC/SAMPLE", CertificateKind.Bonafide => "BON/SAMPLE", _ => "CHR/SAMPLE" },
            kind, new DateOnly(2027, 1, 5), school, person,
            kind == CertificateKind.Transfer ? new DateOnly(2027, 1, 4) : null,
            kind switch { CertificateKind.Transfer => "Moved to another city", CertificateKind.Bonafide => "Bank account opening", _ => null },
            kind == CertificateKind.Bonafide ? null : "Very good", hindi, 0, true, design);

        return new CertificatePrint(saved, logo, false);
    }
}

public sealed class ReadCertificateLookAction(ICertificateLookStore store) : IAction
{
    public static Permission Permission => CertificateLookRules.See;

    public Task<Result<CertificateLook>> RunAsync(CurrentUser user) =>
        Allowed(user, Permission, store.Read);

    internal static async Task<Result<T>> Allowed<T>(CurrentUser user, Permission permission, Func<Result<T>> work, LicenceUse? use = null)
    {
        var allowed = SettingsAccess.Check(user, permission, SettingOwner.Principal, use);

        return allowed.IsSuccess ? await Task.Run(work) : Result.Failure<T>(allowed.Error!);
    }
}

/// <summary>Saves the look. Only the principal may, and the action checks it, not only the screen.</summary>
public sealed class SaveCertificateLookAction(ICertificateLookStore store) : IAction
{
    public static Permission Permission => CertificateLookRules.Change;

    public Task<Result<bool>> RunAsync(CurrentUser user, CertificateLook look)
    {
        ArgumentNullException.ThrowIfNull(look);

        return ReadCertificateLookAction.Allowed(user, Permission, () =>
        {
            // The ready designs only, until the letterhead is built.
            if (look.Design == CertificateDesign.Letterhead)
            {
                return CertificateAccess.Wrong<bool>(CertificateLookRules.UseReadyDesign);
            }

            var saved = store.Save(look, user);

            return saved.IsSuccess ? Result.Success(true) : Result.Failure<bool>(saved.Error!);
        });
    }
}

/// <summary>Prints a test page with made-up details in the look chosen on the screen. It saves nothing, so it works without a key (RULE-16).</summary>
public sealed class PrintCertificateTestAction(ICertificateLookStore store, IPcSettings pc, ICertificatePaper paper) : IAction
{
    public static Permission Permission => CertificateLookRules.Change;

    public Task<Result<TestPrint>> RunAsync(CurrentUser user, CertificateLook look, CertificateKind kind)
    {
        ArgumentNullException.ThrowIfNull(look);

        return ReadCertificateLookAction.Allowed(user, Permission, () =>
        {
            var here = pc.Read();

            if (string.IsNullOrWhiteSpace(here.Printer))
            {
                return Result.Success(new TestPrint(false, PrintReceiptAction.NoPrinter));
            }

            var school = store.School();

            if (!school.IsSuccess || school.Value is null)
            {
                return CertificateAccess.Wrong<TestPrint>("Finish the school's setup first.");
            }

            var logo = school.Value.LogoId is { } id && store.Logo(id) is { IsSuccess: true, Value: var picture } ? picture : null;

            return Result.Success(paper.Print(CertificateLookRules.Sample(kind, look.Design, school.Value, logo, hindi: false), here.Printer));
        }, LicenceUse.Export);
    }
}
