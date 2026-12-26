using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Printing.Common;

namespace SchoolManager.Printing.Certificates;

/// <summary>
/// The Recovery Key and the password reset code on one A4 page (RULE-41, step 5 of UI-03), with
/// a dotted line between them so they can be kept in two places.
/// </summary>
public sealed class RecoverySheet : IDocument
{
    private readonly string _school;
    private readonly SafetyCodes _codes;

    public RecoverySheet(string school, SafetyCodes codes)
    {
        PrintFonts.Register();
        _school = school;
        _codes = codes;
    }

    // A PDF's title can be seen without opening it, so it holds neither code.
    public DocumentMetadata GetMetadata() => new()
    {
        Title = "Recovery sheet",
        CreationDate = _codes.MadeAt,
        ModifiedDate = _codes.MadeAt,
    };

    public DocumentSettings GetSettings() => DocumentSettings.Default;

    public void Compose(IDocumentContainer document) => document.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(20, Unit.Millimetre);
        page.PageColor(PrintTheme.Paper);
        page.DefaultTextStyle(t => t.FontFamily(PrintFonts.Latin, PrintFonts.Hindi).FontSize(12).FontColor(PrintTheme.Ink));
        page.Content().Column(sheet =>
        {
            Code(sheet, "Recovery Key", _codes.RecoveryKey, 18,
                "It opens the school's data and backups on a new PC.",
                "If this key and the backup password are both lost, the school's data cannot be opened on another PC. "
                + "Nobody can make this key again for you.",
                "Keep it safe, away from the PC. It stays the same until the principal makes a new one.",
                "Keep a Windows login password switched on for this PC. Without it, a stolen PC can be opened.");
            sheet.Item().PaddingVertical(12, Unit.Millimetre)
                .LineHorizontal(1).LineColor(PrintTheme.Ink).LineDashPattern([2, 3]);
            Code(sheet, "Password reset code", _codes.ResetCode, 26,
                "It lets the principal choose a new password when the old one is forgotten.",
                _codes.Username.Length > 0 ? "Principal username: " + _codes.Username : "",
                "It works once. A new one is shown after it is used.",
                "Keep it safe, where only the principal can get it.");
        });
    });

    private void Code(ColumnDescriptor sheet, string title, string code, float size, params string[] notes)
    {
        sheet.Item().Text(_school).FontSize(12);
        sheet.Item().Text(title).FontSize(20).Bold();
        sheet.Item().Text("Made on " + _codes.MadeAt.ToLocalTime().ToString("dd MMM yyyy", CultureInfo.InvariantCulture));
        sheet.Item().PaddingVertical(6, Unit.Millimetre).Border(1).BorderColor(PrintTheme.Ink)
            .Padding(5, Unit.Millimetre).AlignCenter().Text(code).FontSize(size).Bold();

        foreach (var note in notes.Where(note => note.Length > 0))
        {
            sheet.Item().PaddingBottom(2, Unit.Millimetre).Text(note);
        }
    }
}

/// <summary>Prints the sheet, or saves it as a PDF on a PC without a printer.</summary>
public sealed class RecoverySheetPrinter(IPrinterService printing) : IRecoverySheet
{
    public const string NotSaved = "The PDF could not be saved. Choose another place and try again.";

    public IReadOnlyList<string> Printers() => printing.Printers();

    public TestPrint Print(string school, SafetyCodes codes, string printer)
    {
        var result = printing.Print(new RecoverySheet(school, codes), printer);
        return new(result.Printed, result.Message);
    }

    public Result SavePdf(string school, SafetyCodes codes, string path)
    {
        try
        {
            File.WriteAllBytes(path, new RecoverySheet(school, codes).GeneratePdf());
            return Result.Success();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException)
        {
            // Its own text holds the file path.
            return Result.Failure(new AppError(AppErrorKind.Outside, NotSaved));
        }
    }
}
