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

        return new CertificateA4(certificate.Saved, certificate.Logo, certificate.Duplicate)
            .GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = dotsPerInch })
            .First();
    }
}
