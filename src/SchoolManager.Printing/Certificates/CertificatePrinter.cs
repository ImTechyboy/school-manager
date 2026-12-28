using SchoolManager.Application.Certificates;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Printing.Common;

namespace SchoolManager.Printing.Certificates;

/// <summary>Prints a saved certificate on A4, on the printer chosen for this PC.</summary>
public sealed class CertificatePrinter(IPrinterService printing, bool practice = false) : ICertificatePaper
{
    public TestPrint Print(CertificatePrint certificate, string printer)
    {
        ArgumentNullException.ThrowIfNull(certificate);

        var result = printing.Print(new CertificateA4(certificate.Saved, certificate.Logo, certificate.Duplicate, practice, certificate.Letterhead), printer);

        return new(result.Printed, result.Message);
    }
}
