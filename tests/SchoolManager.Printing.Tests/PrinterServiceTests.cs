using System.ComponentModel;
using SchoolManager.Printing.Common;
using SchoolManager.Printing.Receipts;
using Xunit;

namespace SchoolManager.Printing.Tests;

[Collection(WindowsPrinter.Name)]
public sealed class PrinterServiceTests
{
    [Fact]
    public void No_printer_gives_a_plain_message()
    {
        var result = new PrinterService(new FakePrinter { Names = [] }).Print(new SampleReceiptA4(), "Office");

        Assert.False(result.Printed);
        Assert.Equal(PrinterService.NoPrinter, result.Message);
    }

    [Theory]
    [InlineData((int)PrinterState.Off, PrinterService.PrinterOff)]
    [InlineData((int)PrinterState.NotA4, PrinterService.NotA4)]
    [InlineData((int)PrinterState.Landscape, PrinterService.Landscape)]
    public void A_printer_that_is_not_ready_is_sent_nothing(int state, string message)
    {
        var printer = new FakePrinter { Ready = (PrinterState)state };

        var result = new PrinterService(printer).Print(new SampleReceiptA4(), "Office");

        Assert.False(result.Printed);
        Assert.Equal(message, result.Message);
        Assert.Empty(printer.Sent);
    }

    // Issue 168: the page is 210 x 297 mm at any printer resolution and however the drawing system counts its pixels.
    [Theory]
    [InlineData(300, 300, 1.0)]
    [InlineData(600, 600, 1.0)]
    [InlineData(1200, 1200, 1.0)]
    [InlineData(600, 600, 0.8)]
    [InlineData(600, 600, 1.25)]
    [InlineData(600, 300, 1.5)]
    public void A_page_is_drawn_210_by_297_millimetres_at_any_resolution_and_pixel_count(int dpiX, int dpiY, double pixelsPerDot)
    {
        var where = PrintGeometry.A4(dpiX, dpiY, 0, 0, pixelsPerDot, pixelsPerDot);

        // What the drawing system counts back to millimetres, through its own pixels per dot.
        Assert.Equal(210, where.Width / pixelsPerDot / dpiX * 25.4, 0.1);
        Assert.Equal(297, where.Height / pixelsPerDot / dpiY * 25.4, 0.1);
    }

    [Theory]
    [InlineData(4960, 4960, 1.0)]
    [InlineData(3968, 4960, 0.8)]
    [InlineData(0, 4960, 1.0)]
    [InlineData(100, 4960, 1.0)]
    [InlineData(4960, 0, 1.0)]
    public void The_drawing_system_is_measured_against_the_printer_and_a_strange_answer_is_ignored(double drawing, int dots, double expected) =>
        Assert.Equal(expected, PrintGeometry.PixelsPerDot(drawing, dots), 0.001);

    [Fact]
    public void The_unprinted_edge_moves_with_the_pixel_count()
    {
        var where = PrintGeometry.A4(600, 600, 100, 50, 0.8, 0.8);

        Assert.Equal(-80, where.Left);
        Assert.Equal(-40, where.Top);
    }

    [Fact]
    public void A_picture_in_printer_dots_is_scaled_by_the_pixel_count_only()
    {
        var where = PrintGeometry.Dots(576, 800, 0.8, 0.8);

        Assert.Equal(new DrawRectangle(0, 0, 461, 640), where);
    }

    // The picture is now handed to the printer in device dots (place(1, 1)), whatever the drawing system counts.
    [Theory]
    [InlineData(72, 203)]
    [InlineData(72, 300)]
    [InlineData(72, 600)]
    [InlineData(80, 203)]
    [InlineData(80, 300)]
    [InlineData(80, 600)]
    public void A_picture_drawn_in_device_dots_is_its_true_width_in_millimetres(int millimetres, int dpi)
    {
        var dots = (int)Math.Round(millimetres * dpi / 25.4);
        var where = PrintGeometry.Dots(dots, dots * 2, 1, 1);

        Assert.Equal(dots, where.Width);
        Assert.Equal(millimetres, where.Width * 25.4 / dpi, 0.1);
    }

    [Fact]
    public void An_a4_sheet_in_device_dots_is_210_by_297_mm_at_each_dpi()
    {
        foreach (var dpi in new[] { 203, 300, 600 })
        {
            var where = PrintGeometry.A4(dpi, dpi, 0, 0, 1, 1);

            Assert.Equal(210, where.Width * 25.4 / dpi, 0.1);
            Assert.Equal(297, where.Height * 25.4 / dpi, 0.1);
        }
    }

    [Fact]
    public void The_numbers_of_a_print_are_given_back_and_hold_nothing_personal()
    {
        var numbers = new PrintNumbers(600, 600, 4900, 6900, 4960, 7016, 30, 30, 1654, 2339, 96, 96, 3920, 5520, PrintGeometry.A4(600, 600, 30, 30, 0.8, 0.8));
        var printer = new FakePrinter { Report = numbers };

        var result = new PrinterService(printer).Print(new SampleReceiptA4(), "Office");

        Assert.Same(numbers, result.Numbers);
        Assert.DoesNotContain("Office", numbers.Words(), StringComparison.Ordinal);
        Assert.StartsWith("dpi 600x600; printable dots 4900x6900;", numbers.Words(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_page_is_sent_at_300_dpi()
    {
        var printer = new FakePrinter();

        var result = new PrinterService(printer).Print(new SampleReceiptA4(), "Office");

        Assert.True(result.Printed);
        // A4 is 8.27 inches wide.
        Assert.InRange(Assert.Single(printer.Sent), 2478, 2482);
        Assert.Equal(300, Assert.Single(result.Attempts).Dpi);
    }

    [Fact]
    public void A_failed_300_dpi_page_is_tried_at_200_and_both_are_recorded()
    {
        var printer = new FakePrinter { Failures = 1 };

        var result = new PrinterService(printer).Print(new SampleReceiptA4(), "Office");

        Assert.True(result.Printed);
        Assert.Equal([(300, false), (200, true)], result.Attempts.Select(a => (a.Dpi, a.Printed)));
    }

    [Fact]
    public void Two_failures_give_a_plain_message_and_no_crash()
    {
        var result = new PrinterService(new FakePrinter { Failures = 2 }).Print(new SampleReceiptA4(), "Office");

        Assert.False(result.Printed);
        Assert.Equal(PrinterService.Failed, result.Message);
        Assert.Equal(2, result.Attempts.Count);
    }

    [Fact]
    public void A_cancelled_print_is_not_tried_again()
    {
        var result = new PrinterService(new FakePrinter { Failures = 2, Error = 1223 }).Print(new SampleReceiptA4(), "Office");

        Assert.False(result.Printed);
        Assert.Equal(PrinterService.Cancelled, result.Message);
        Assert.Single(result.Attempts);
    }

    // The real Windows calls, into a file. It needs the "Microsoft Print to PDF" printer.
    [Fact]
    public void Windows_prints_the_page_through_Microsoft_Print_to_PDF()
    {
        const string Printer = "Microsoft Print to PDF";
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Printing needs Windows.");
        var folder = Directory.CreateTempSubdirectory("print-").FullName;

        try
        {
            var file = Path.Combine(folder, "receipt.pdf");
            var service = new PrinterService(new WindowsPrintSystem { OutputFile = file, AnyPaper = true });
            Assert.SkipUnless(service.Printers().Contains(Printer), $"No {Printer} printer on this PC.");

            var result = service.Print(new SampleReceiptA4(), Printer);

            Assert.True(result.Printed, string.Join("; ", result.Attempts.Select(a => $"{a.Dpi}: {a.Detail}")));
            Assert.True(WaitForFile(file), "Windows wrote no file.");
        }
        finally
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
                // The Windows spooler may still hold the file. It is only a temporary sample.
            }
        }
    }

    // A printer left on landscape is still sent an upright page, because the job asks for one.
    [Fact]
    public void Windows_turns_the_page_to_the_orientation_asked_for()
    {
        const string Printer = "Microsoft Print to PDF";
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Printing needs Windows.");
        var windows = new WindowsPrintSystem();
        Assert.SkipUnless(windows.Printers().Contains(Printer), $"No {Printer} printer on this PC.");

        var upright = windows.PaperSize(Printer);
        var turned = windows.PaperSize(Printer, orientation: 2);

        Assert.True(upright.Width < upright.Height, $"Upright: {upright}");
        Assert.True(turned.Width > turned.Height, $"Landscape: {turned}");
    }

    // TEST-017, by hand: set SCHOOLMANAGER_PRINT_TO to the printer's exact name and run the tests.
    [Fact]
    public void Print_the_sample_on_a_chosen_printer()
    {
        var printer = Environment.GetEnvironmentVariable("SCHOOLMANAGER_PRINT_TO");
        Assert.SkipUnless(OperatingSystem.IsWindows() && !string.IsNullOrWhiteSpace(printer), "No printer was chosen.");

        var result = new PrinterService().Print(new SampleReceiptA4(), printer!);

        TestContext.Current.TestOutputHelper?.WriteLine(string.Join("; ", result.Attempts.Select(a => $"{a.Dpi} dpi: {a.Detail}")));
        Assert.True(result.Printed, $"{result.Message} {string.Join("; ", result.Attempts.Select(a => $"{a.Dpi} dpi: {a.Detail}"))}");
    }

    private static bool WaitForFile(string file)
    {
        for (var tries = 0; tries < 100; tries++)
        {
            if (File.Exists(file) && new FileInfo(file).Length > 1000)
            {
                return true;
            }

            Thread.Sleep(200);
        }

        return false;
    }

    private sealed class FakePrinter : IPrintSystem
    {
        public string[] Names { get; init; } = ["Office"];

        public PrinterState Ready { get; init; } = PrinterState.Ready;

        public int Failures { get; set; }

        /// <summary>The Windows error number of a failure. 8 is "not enough memory".</summary>
        public int Error { get; init; } = 8;

        /// <summary>The width in dots of each page printed.</summary>
        public List<int> Sent { get; } = [];

        public PrintNumbers? Report { get; init; }

        public PrintNumbers? Numbers => Report;

        public IReadOnlyList<string> Printers() => Names;

        public PrinterState State(string printer) => Ready;

        public StripPaper? Strip(string printer, double length) => null;

        public void PrintStrip(string printer, IReadOnlyList<StripPage> pages, double length)
        {
        }

        public void Print(string printer, byte[]?[] pages)
        {
            if (Failures > 0)
            {
                Failures--;
                throw new Win32Exception(Error);
            }

            Sent.AddRange(pages.Select(p => Png.Read(p!).Width));
        }
    }
}
