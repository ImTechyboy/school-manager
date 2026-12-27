using SchoolManager.Application.IdCards;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Printing.Common;

namespace SchoolManager.Printing.IdCards;

/// <summary>Prints ID cards on A4, on the printer chosen for this PC.</summary>
public sealed class IdCardPrinter(IPrinterService printing, bool practice = false) : IIdCardPaper
{
    public TestPrint Print(IdCardSheet sheet, string printer)
    {
        ArgumentNullException.ThrowIfNull(sheet);

        var result = printing.Print(new IdCardA4(sheet, practice), printer);

        return new(result.Printed, result.Message);
    }
}
