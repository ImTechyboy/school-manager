using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using SchoolManager.Application.IdCards;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Printing.Common;

namespace SchoolManager.Printing.IdCards;

/// <summary>Prints ID cards on A4, on the printer chosen for this PC, and draws the first card as a picture for the preview.</summary>
public sealed class IdCardPrinter(IPrinterService printing, bool practice = false) : IIdCardPaper, IIdCardPreview
{
    public TestPrint Print(IdCardSheet sheet, string printer)
    {
        ArgumentNullException.ThrowIfNull(sheet);

        var result = printing.Print(new IdCardA4(sheet, practice), printer);

        return new(result.Printed, result.Message);
    }

    public byte[] Picture(IdCardSheet sheet, int dotsPerInch)
    {
        ArgumentNullException.ThrowIfNull(sheet);

        return new IdCardPreviewPage(sheet).GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = dotsPerInch }).First();
    }
}
