using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using SchoolManager.Application.Certificates;

namespace SchoolManager.Printing.Certificates;

/// <summary>Draws a certificate as a picture, for the small pictures and the preview of the Look tab (DEC-121).</summary>
public sealed class CertificatePictures : ICertificatePictures
{
    public byte[] Picture(CertificatePrint certificate, int dotsPerInch)
    {
        ArgumentNullException.ThrowIfNull(certificate);

        return new CertificateA4(certificate.Saved, certificate.Logo, certificate.Duplicate, letterhead: certificate.Letterhead)
            .GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = dotsPerInch })
            .First();
    }
}

/// <summary>Tells whether a certificate fits on one page in the space a letterhead leaves (DEC-121).</summary>
public sealed class CertificateFit : ICertificateFit
{
    public bool Fits(CertificateSnapshot saved) => CertificateA4.Fits(saved);
}
