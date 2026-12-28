using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using SchoolManager.Application.Fees;
using SchoolManager.Application.IdCards;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Printing.Common;

namespace SchoolManager.Printing.IdCards;

/// <summary>Prints ID cards on A4, on the printer chosen for this PC, and draws the first card as a picture for the preview.</summary>
public sealed class IdCardPrinter(IPrinterService printing, bool practice = false) : IIdCardPaper, IIdCardPreview, IIdCardFit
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

    public IReadOnlySet<long> DoNotFit(IReadOnlyList<IdCardStudent> students, IdCardLook look, bool hindi)
    {
        ArgumentNullException.ThrowIfNull(students);
        ArgumentNullException.ThrowIfNull(look);

        PrintFonts.Register();

        // The school's own name and logo are the same on every card, so the check needs only what is the student's.
        var school = new SchoolSnapshot("School", null, string.Empty, null, string.Empty, null, null, null, string.Empty);
        var design = new IdCardDesign(new IdCardSheet(school, null, "2026-27", hindi, [], look), practice);

        return students.Where(student => !design.Fits(student)).Select(student => student.Id).ToHashSet();
    }
}
