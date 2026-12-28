using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Licence;

namespace SchoolManager.Application.Certificates;

/// <summary>What the printing needs besides the saved certificate.</summary>
/// <param name="Logo">Null if the school has none.</param>
/// <param name="Letterhead">The school's picture for the LETTERHEAD design. Null for the ready designs.</param>
/// <param name="Duplicate">True for every print after the one made when it was issued (RULE-37).</param>
public sealed record CertificatePrint(CertificateSnapshot Saved, byte[]? Logo, bool Duplicate, byte[]? Letterhead = null);

public interface ICertificatePaper
{
    /// <summary>On A4 whatever the receipt paper is. Slow, so it is not called on the screen's thread.</summary>
    TestPrint Print(CertificatePrint certificate, string printer);
}

/// <summary>Prints a saved certificate on this PC's printer. It changes nothing, so it works without a key (RULE-16).</summary>
public sealed class PrintCertificateAction(ICertificateStore store, IPcSettings pc, ICertificatePaper paper) : IAction
{
    public static Permission Permission => new(Area.Certificates, Verb.Export);

    public Task<Result<TestPrint>> RunAsync(CurrentUser user, CertificateSnapshot saved, bool duplicate)
    {
        ArgumentNullException.ThrowIfNull(saved);

        return CertificateAccess.IfAllowedAsync(user, Permission, () =>
        {
            var here = pc.Read();

            if (string.IsNullOrWhiteSpace(here.Printer))
            {
                return Result.Success(new TestPrint(false, PrintReceiptAction.NoPrinter));
            }

            // A logo that cannot be read never stops a certificate.
            var logo = saved.School.LogoId is { } id && store.Logo(id) is { IsSuccess: true, Value: var picture } ? picture : null;

            // A duplicate prints on the picture it was issued on, even if the school has chosen another one since (RULE-37).
            byte[]? letterhead = null;

            if (saved.Design == CertificateDesign.Letterhead && saved.Letterhead is { } info)
            {
                var found = store.Logo(info.AttachmentId);

                if (!found.IsSuccess || found.Value is null)
                {
                    return CertificateAccess.Wrong<TestPrint>("The letterhead picture of this certificate could not be read.");
                }

                letterhead = found.Value;
            }

            return Result.Success(paper.Print(new CertificatePrint(saved, logo, duplicate, letterhead), here.Printer));
        }, LicenceUse.Export);
    }
}
