using QuestPDF.Infrastructure;
using QuestPDF.Fluent;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Printing.Common;
using SchoolManager.Printing.Receipts;
using Xunit;

namespace SchoolManager.Printing.Tests;

/// <summary>TEST-202 and DEC-23: the 80mm picture sent to a stand-in printer.</summary>
[Collection(WindowsPrinter.Name)]
public sealed class StripTests
{
    private static readonly StripPaper Receipt = new(80, 72.1, 3000, 203, 203);
    private static readonly StripPaper A4 = new(210, 200, 287, 600, 600);

    private static SampleReceiptThermal Long() =>
        new(Enumerable.Range(1, 200).Select(n => ($"ट्यूशन शुल्क / Head {n}", "100")).ToArray());

    [Theory]
    [InlineData(false, 3000)]
    [InlineData(true, 3000)]
    [InlineData(true, 200)]
    public void The_picture_goes_out_72_mm_wide_with_no_dot_lost_and_no_grey(bool longOne, double pageLength)
    {
        var picture = (longOne ? Long() : new SampleReceiptThermal()).Draw();
        var printer = new StandIn { Paper = Receipt with { PrintableHeight = pageLength } };

        var result = new PrinterService(printer).PrintStrip(picture, "Counter");

        Assert.True(result.Printed, result.Message);
        var pages = printer.Sent.Select(page => (page, Png: Png.Read(page.Png))).ToList();
        // One dot of the picture is one dot of the printer: 576 dots are 72 mm at 203 dpi.
        Assert.All(pages, p => Assert.Equal((576, 576, p.Png.Height), (p.page.Width, p.Png.Width, p.page.Height)));
        Assert.All(pages, p => Assert.True(p.page.Height <= pageLength * 203 / 25.4));
        Assert.Equal(picture.Height, pages.Sum(p => p.Png.Height));
        Assert.Equal(pageLength == 200, pages.Count > 1);

        // Each page is exactly the rows of the whole picture that it stands for.
        var first = 0;

        foreach (var (page, png) in pages)
        {
            Assert.Equal(picture.ToPng(203, first, png.Height), page.Png);
            first += png.Height;
        }
    }

    [Fact]
    public void A_printer_of_other_dots_still_prints_it_72_mm_wide()
    {
        var picture = new SampleReceiptThermal().Draw();
        var printer = new StandIn { Paper = new(80, 72, 3000, 180, 360) };

        Assert.True(new PrinterService(printer).PrintStrip(picture, "Counter").Printed);

        var page = Assert.Single(printer.Sent);
        Assert.Equal(510, page.Width);
        Assert.Equal(picture.Height * 72.0 / 576 * 360 / 25.4, page.Height, 1.0);
    }

    [Theory]
    [InlineData(210, 200)]
    [InlineData(80, 64)]
    [InlineData(58, 48)]
    public void Wrong_paper_prints_nothing_and_says_which_to_choose(double width, double printable)
    {
        var printer = new StandIn { Paper = new(width, printable, 287, 203, 203) };

        var result = new PrinterService(printer).PrintStrip(new SampleReceiptThermal().Draw(), "Counter");

        Assert.False(result.Printed);
        Assert.Equal(PrinterService.NotReceiptPaper, result.Message);
        Assert.Empty(printer.Sent);
    }

    [Fact]
    public void An_A4_printer_is_refused_and_one_that_is_off_is_said_to_be()
    {
        var picture = new SampleReceiptThermal().Draw();

        Assert.Equal(PrinterService.NotReceiptPaper, new PrinterService(new StandIn { Paper = A4 }).PrintStrip(picture, "Counter").Message);
        Assert.Equal(PrinterService.PrinterOff, new PrinterService(new StandIn()).PrintStrip(picture, "Counter").Message);
        Assert.Equal(PrinterService.NoPrinter, new PrinterService(new StandIn()).PrintStrip(picture, "Gone").Message);
    }

    [Fact]
    public void The_test_page_follows_the_layout()
    {
        var thermal = new StandIn { Paper = Receipt };
        var sheet = new StandIn();

        Assert.True(new TestPagePrinter(new PrinterService(thermal)).PrintTestPage(ReceiptLayout.Thermal, "Counter").Printed);
        Assert.True(new TestPagePrinter(new PrinterService(sheet)).PrintTestPage(ReceiptLayout.A4, "Counter").Printed);

        Assert.Equal((1, 0), (thermal.Sent.Count, thermal.A4Pages));
        Assert.Equal((0, 1), (sheet.Sent.Count, sheet.A4Pages));
    }

    // The real Windows calls, into a file, on the paper the PDF printer has.
    [Fact]
    public void Windows_prints_the_strip_through_Microsoft_Print_to_PDF()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Printing needs Windows.");
        const string Pdf = "Microsoft Print to PDF";
        var file = Path.Combine(Path.GetTempPath(), $"strip-{Guid.NewGuid():N}.pdf");
        var system = new WindowsPrintSystem { OutputFile = file, AnyPaper = true };
        Assert.SkipUnless(system.Printers().Contains(Pdf), "This PC has no Microsoft Print to PDF.");

        try
        {
            var result = new PrinterService(system).PrintStrip(Long().Draw(), Pdf);

            Assert.True(result.Printed, string.Join("; ", result.Attempts.Select(a => a.Detail)));
            SpinWait.SpinUntil(() => File.Exists(file) && new FileInfo(file).Length > 1000, TimeSpan.FromSeconds(30));
            var size = File.Exists(file) ? new FileInfo(file).Length : 0;
            Assert.True(size > 1000, $"Windows wrote {size} bytes.");
        }
        finally
        {
            try
            {
                File.Delete(file);
            }
            catch (IOException)
            {
                // The spooler still holds it.
            }
        }
    }

    // Issue 168: each ruler bar is 100 mm long with 11 ticks, method n has n + 1 small squares and page n has n + 1 at the right.
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    public void The_ruler_bar_is_100_mm_and_tells_its_method_and_page(int method, int page)
    {
        var made = PrintGeometry.RulerShapes(method, page);

        Assert.Equal(1 + 11 + (method + 1) + (page + 1), made.Count);
        Assert.Contains(made, shape => shape is { X: 20, Width: 100, Height: 5 });
        Assert.Equal(11, made.Count(shape => shape is { Width: 0.5, Height: 6 }));
        Assert.True(PrintGeometry.RulerShapes(0, 0)[0].Y < PrintGeometry.RulerShapes(1, 0)[0].Y);
    }

    // Issue 168: the picture of a ruler sheet is true to size, so a wrong print is not the picture's fault. A 100 mm bar is 1181 dots at 300 dpi.
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void The_ruler_picture_holds_a_bar_100_mm_long_and_a_square_100_mm_across(int page)
    {
        PrintFonts.Register();
        var picture = Png.Read(PrinterService.RulerPicture(page)
            .GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = 300 }).Single());
        var bar = Enumerable.Range(0, picture.Height).Select(y => Dark(picture, y)).FirstOrDefault(row => row.Count > 1000);

        Assert.InRange(bar.Count, 1181 - 3, 1181 + 3);
        Assert.InRange(bar.First * 25.4 / 300, 19.5, 20.5);
        // Along the right edge of the bar: the bar itself, 5 mm, and the right side of the square, 100 mm and a little for its 1 mm line.
        var tall = Enumerable.Range(0, picture.Height).Count(y => picture.Shade(bar.First + bar.Count - 5, y) < 100);
        Assert.InRange(tall * 25.4 / 300, 104.5, 107.5);
    }

    private static (int First, int Count) Dark(Png picture, int y)
    {
        var dark = Enumerable.Range(0, picture.Width).Where(x => picture.Shade(x, y) < 100).ToArray();
        return dark.Length == 0 ? (0, 0) : (dark[0], dark.Length);
    }

    // The real Windows calls for the ruler pages, into a file, on the paper the PDF printer has.
    [Fact]
    public void Windows_prints_the_ruler_pages_through_Microsoft_Print_to_PDF()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Printing needs Windows.");
        const string Pdf = "Microsoft Print to PDF";
        var file = Path.Combine(Path.GetTempPath(), $"ruler-{Guid.NewGuid():N}.pdf");
        var system = new WindowsPrintSystem { OutputFile = file, AnyPaper = true };
        Assert.SkipUnless(system.Printers().Contains(Pdf), "This PC has no Microsoft Print to PDF.");

        try
        {
            var result = new PrinterService(system).PrintRuler(Pdf);

            Assert.True(result.Printed, string.Join("; ", result.Attempts.Select(a => a.Detail)));
            SpinWait.SpinUntil(() => File.Exists(file) && new FileInfo(file).Length > 1000, TimeSpan.FromSeconds(30));
            var size = File.Exists(file) ? new FileInfo(file).Length : 0;
            Assert.True(size > 1000, $"Windows wrote {size} bytes.");
        }
        finally
        {
            try
            {
                File.Delete(file);
            }
            catch (IOException)
            {
                // The spooler still holds it.
            }
        }
    }

    private sealed class StandIn : IPrintSystem
    {
        /// <summary>Null is a printer that is off.</summary>
        public StripPaper? Paper { get; init; }

        public List<StripPage> Sent { get; } = [];

        public int A4Pages { get; private set; }

        public IReadOnlyList<string> Printers() => ["Counter"];

        public PrinterState State(string printer) => PrinterState.Ready;

        public void Print(string printer, byte[]?[] pages) => A4Pages += pages.Length;

        public StripPaper? Strip(string printer, double length) => Paper;

        public void PrintStrip(string printer, IReadOnlyList<StripPage> pages, double length) => Sent.AddRange(pages);
    }
}
