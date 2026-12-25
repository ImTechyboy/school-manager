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
