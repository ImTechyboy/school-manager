using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace SchoolManager.Printing.Common;

/// <summary>Draws each page as a picture and sends it through the Windows print system (ARCHITECTURE.md section 9).</summary>
public sealed class PrinterService : IPrinterService
{
    public const string NoPrinter = "No printer was found. Connect a printer and try again.";
    public const string PrinterOff = "The printer is off or not connected. Switch it on and try again.";
    public const string NotA4 = "The printer is not set to A4 paper. Choose A4 in the printer's settings and try again.";
    public const string Failed = "The page could not be printed. Check the printer and try again.";

    // 200 dpi is the second try, for printers such as the HP LaserJet 1005 that rely on the PC.
    private static readonly int[] Qualities = [300, 200];

    private readonly IPrintSystem _system;

    public PrinterService()
        : this(new WindowsPrintSystem())
    {
    }

    internal PrinterService(IPrintSystem system) => _system = system;

    public IReadOnlyList<string> Printers()
    {
        try
        {
            return _system.Printers();
        }
        catch (Exception error) when (IsPrinterProblem(error))
        {
            return [];
        }
    }

    public PrintResult Print(IDocument document, string printer)
    {
        var attempts = new List<PrintAttempt>();

        if (!Printers().Contains(printer, StringComparer.OrdinalIgnoreCase))
        {
            return new(false, NoPrinter, attempts);
        }

        foreach (var dpi in Qualities)
        {
            try
            {
                var state = _system.State(printer);

                if (state != PrinterState.Ready)
                {
                    return new(false, state == PrinterState.Off ? PrinterOff : NotA4, attempts);
                }

                PrintFonts.Register();
                var pages = document.GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = dpi }).ToArray();
                _system.Print(printer, pages);
                attempts.Add(new(dpi, true, "Sent to the printer."));
                return new(true, "Sent to the printer.", attempts);
            }
            catch (Exception error) when (IsPrinterProblem(error))
            {
                attempts.Add(new(dpi, false, error.Message));
            }
        }

        return new(false, Failed, attempts);
    }

    // What a printer, its driver or a lack of memory can cause. A mistake in our own code is not hidden.
    private static bool IsPrinterProblem(Exception error) =>
        error is System.ComponentModel.Win32Exception or System.Runtime.InteropServices.ExternalException
            or IOException or OutOfMemoryException or DllNotFoundException;
}

internal enum PrinterState
{
    Ready,
    Off,
    NotA4,
}

/// <summary>The part that talks to Windows, kept apart so the rules above can be tested anywhere.</summary>
internal interface IPrintSystem
{
    IReadOnlyList<string> Printers();

    PrinterState State(string printer);

    /// <summary>Prints PNG pictures of A4 pages, releasing each one after its page.</summary>
    void Print(string printer, byte[]?[] pages);
}
