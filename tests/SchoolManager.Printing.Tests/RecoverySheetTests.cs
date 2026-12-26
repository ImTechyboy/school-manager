using System.Text;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Printing.Certificates;
using SchoolManager.Printing.Common;
using Xunit;

namespace SchoolManager.Printing.Tests;

/// <summary>RULE-41: the sheet of step 5 (TASK-023). Its codes are made up.</summary>
public sealed class RecoverySheetTests
{
    private const string School = "Vidya Public School";
    private const string Key = "AAAA-BBBB-CCCC-DDDD-EEEE-FFFF-GGGG-HHHH-JJJJ-KKKK-MMMM-NNNN-PPPP";
    private const string Code = "QQQQ-RRRR-SSSS";

    private static SafetyCodes Codes() => new(Key, Code, new(2026, 12, 25, 6, 0, 0, TimeSpan.Zero));

    [Fact]
    public void One_page_holds_both_codes_and_their_warnings()
    {
        var sheet = new RecoverySheet(School, Codes());

        Assert.Single(sheet.GenerateImages(new ImageGenerationSettings { RasterDpi = 50 }));
        var words = string.Concat(PdfText.Read(sheet.GeneratePdf()).Where(letter => !char.IsWhiteSpace(letter)));

        foreach (var part in new[]
        {
            School, Key, Code, "Recovery Key", "Password reset code", "both lost", "It works once",
            "Keep a Windows login password switched on",
        })
        {
            Assert.Contains(part.Replace(" ", "", StringComparison.Ordinal), words, StringComparison.Ordinal);
        }
    }

    // BUG: a school remembered the password but not the username.
    [Fact]
    public void The_principals_username_is_on_the_sheet()
    {
        var sheet = new RecoverySheet(School, new SafetyCodes(Key, Code, new(2026, 12, 25, 6, 0, 0, TimeSpan.Zero)) { Username = "principal.vidya" });
        var words = string.Concat(PdfText.Read(sheet.GeneratePdf()).Where(letter => !char.IsWhiteSpace(letter)));

        Assert.Contains("Principalusername:principal.vidya", words, StringComparison.Ordinal);
    }

    [Fact]
    public void A_sheet_without_a_username_has_no_empty_line()
    {
        var words = string.Concat(PdfText.Read(new RecoverySheet(School, Codes()).GeneratePdf()).Where(letter => !char.IsWhiteSpace(letter)));

        Assert.DoesNotContain("Principalusername", words, StringComparison.Ordinal);
    }

    // What can be seen of a file without opening it.
    [Fact]
    public void The_title_holds_neither_code()
    {
        var file = Encoding.Latin1.GetString(new RecoverySheet(School, Codes()).GeneratePdf());

        Assert.DoesNotContain(Key[..9], file, StringComparison.Ordinal);
        Assert.DoesNotContain(Code[..9], file, StringComparison.Ordinal);
    }

    [Fact]
    public void A_pdf_that_cannot_be_saved_is_said_without_its_path()
    {
        var folder = Directory.CreateTempSubdirectory("sheet-");

        try
        {
            var printer = new RecoverySheetPrinter(new NoPrinters());
            Assert.True(printer.SavePdf(School, Codes(), Path.Combine(folder.FullName, "sheet.pdf")).IsSuccess);

            foreach (var path in new[] { folder.FullName, Path.Combine(folder.FullName, "no folder", "sheet.pdf"), "" })
            {
                var saved = printer.SavePdf(School, Codes(), path);
                Assert.Equal((AppErrorKind.Outside, RecoverySheetPrinter.NotSaved), (saved.Error!.Kind, saved.Error.Message));
            }
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void Without_a_printer_it_says_so()
    {
        var printed = new RecoverySheetPrinter(new NoPrinters()).Print(School, Codes(), "Printer");

        Assert.Equal(new TestPrint(false, PrinterService.NoPrinter), printed);
    }

    private sealed class NoPrinters : IPrinterService
    {
        public IReadOnlyList<string> Printers() => [];

        public PrintResult Print(IDocument document, string printer) => new(false, PrinterService.NoPrinter, []);

        public PrintResult PrintStrip(BlackWhite picture, string printer) => new(false, PrinterService.NoPrinter, []);
    }
}
