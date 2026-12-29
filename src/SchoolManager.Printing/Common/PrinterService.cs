using System.ComponentModel;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace SchoolManager.Printing.Common;

/// <summary>Draws each page as a picture and sends it through the Windows print system (ARCHITECTURE.md section 9).</summary>
public sealed class PrinterService : IPrinterService
{
    public const string NoPrinter = "No printer was found. Connect a printer and try again.";
    public const string PrinterOff = "The printer is off or not connected. Switch it on and try again.";
    public const string NotA4 = "The printer is not set to A4 paper. Choose A4 in the printer's settings and try again.";
    public const string Landscape = "This printer is set to landscape. Please set it to portrait and try again.";
    public const string NotReceiptPaper =
        "The printer is not set to 80mm paper. Choose 80mm paper in the printer's settings, or choose A4 here, and try again.";
    public const string Cancelled = "Printing was cancelled. Nothing was printed.";
    public const string Failed = "The page could not be printed. Check the printer and try again.";

    // 200 dpi is the second try, for printers such as the HP LaserJet 1005 that rely on the PC.
    private static readonly int[] Qualities = [300, 200];

    // Windows' ERROR_CANCELLED, for example when a PDF printer's "Save as" box is closed.
    private const int CancelledByUser = 1223;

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
                    var message = state switch
                    {
                        PrinterState.Off => PrinterOff,
                        PrinterState.Landscape => Landscape,
                        _ => NotA4,
                    };
                    return new(false, message, attempts);
                }

                PrintFonts.Register();
                var pages = document.GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = dpi }).ToArray();
                _system.Print(printer, pages);
                attempts.Add(new(dpi, true, "Sent to the printer."));
                return new(true, "Sent to the printer.", attempts) { Numbers = _system.Numbers };
            }
            catch (Win32Exception error) when (error.NativeErrorCode == CancelledByUser)
            {
                attempts.Add(new(dpi, false, error.Message));
                return new(false, Cancelled, attempts);
            }
            catch (Exception error) when (IsPrinterProblem(error))
            {
                attempts.Add(new(dpi, false, error.Message));
            }
        }

        return new(false, Failed, attempts);
    }

    /// <summary>
    /// Issue 168: prints three A4 test pages. Each has a bar 100 mm long and a 100 mm square, drawn a different way,
    /// so a ruler shows which way the PC's printer gets right.
    /// </summary>
    public PrintResult PrintRuler(string printer)
    {
        var attempts = new List<PrintAttempt>();

        if (!Printers().Contains(printer, StringComparer.OrdinalIgnoreCase))
        {
            return new(false, NoPrinter, attempts);
        }

        try
        {
            _system.Ruler(printer);
            PrintFonts.Register();
            var pictures = Enumerable.Range(0, 3)
                .Select(page => RulerPicture(page).GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = Qualities[0] }).Single())
                .ToArray();
            _system.RulerPictures(printer, pictures);
            attempts.Add(new(0, true, "Sent to the printer."));
            return new(true, "Sent to the printer.", attempts);
        }
        catch (Win32Exception error) when (error.NativeErrorCode == CancelledByUser)
        {
            attempts.Add(new(0, false, error.Message));
            return new(false, Cancelled, attempts);
        }
        catch (Exception error) when (IsPrinterProblem(error))
        {
            attempts.Add(new(0, false, error.Message));
            return new(false, Failed, attempts);
        }
    }

    /// <summary>
    /// A sheet of A4 with a black bar 100 mm long 20 mm from the left and the top, a square 100 mm across outlined below it,
    /// and page + 1 small squares under that. Made as a receipt picture is, so it goes through the same drawing.
    /// </summary>
    internal static IDocument RulerPicture(int page) => Document.Create(document => document.Page(sheet =>
    {
        const float Left = 20;
        sheet.Size(QuestPDF.Helpers.PageSizes.A4);
        sheet.Margin(0);
        sheet.PageColor(PrintTheme.Paper);
        sheet.Content().Column(column =>
        {
            column.Item().PaddingLeft(Left, Unit.Millimetre).PaddingTop(20, Unit.Millimetre)
                .Width(100, Unit.Millimetre).Height(5, Unit.Millimetre).Background(PrintTheme.Ink);
            column.Item().PaddingLeft(Left, Unit.Millimetre).PaddingTop(15, Unit.Millimetre)
                .Width(100, Unit.Millimetre).Height(100, Unit.Millimetre).Border(1, Unit.Millimetre).BorderColor(PrintTheme.Ink);
            column.Item().PaddingLeft(Left, Unit.Millimetre).PaddingTop(10, Unit.Millimetre).Row(row =>
            {
                row.Spacing(5, Unit.Millimetre);

                for (var count = 0; count <= page; count++)
                {
                    row.ConstantItem(5, Unit.Millimetre).Height(5, Unit.Millimetre).Background(PrintTheme.Ink);
                }
            });
        });
    }));

    public PrintResult PrintStrip(BlackWhite picture, string printer)
    {
        ArgumentNullException.ThrowIfNull(picture);
        var attempts = new List<PrintAttempt>();

        if (!Printers().Contains(printer, StringComparer.OrdinalIgnoreCase))
        {
            return new(false, NoPrinter, attempts);
        }

        try
        {
            var length = picture.Height * 25.4 / Receipts.SampleReceiptThermal.DotsPerInch;

            if (_system.Strip(printer, length) is not { } paper)
            {
                return new(false, PrinterOff, attempts);
            }

            if (!paper.Is80Millimetres)
            {
                return new(false, NotReceiptPaper, attempts);
            }

            _system.PrintStrip(printer, StripPages(picture, paper), length);
            attempts.Add(new(paper.DotsPerInchX, true, "Sent to the printer."));
            return new(true, "Sent to the printer.", attempts) { Numbers = _system.Numbers };
        }
        catch (Win32Exception error) when (error.NativeErrorCode == CancelledByUser)
        {
            attempts.Add(new(Receipts.SampleReceiptThermal.DotsPerInch, false, error.Message));
            return new(false, Cancelled, attempts);
        }
        catch (Exception error) when (IsPrinterProblem(error))
        {
            attempts.Add(new(Receipts.SampleReceiptThermal.DotsPerInch, false, error.Message));
            return new(false, Failed, attempts);
        }
    }

    // 72 mm wide. A printer of 203 dots an inch gets each dot of the picture as one of its own.
    private static List<StripPage> StripPages(BlackWhite picture, StripPaper paper)
    {
        const int Own = Receipts.SampleReceiptThermal.DotsPerInch;
        const double Millimetres = 72;

        var width = Math.Abs(paper.DotsPerInchX - Own) <= 1
            ? picture.Width
            : (int)Math.Round(Millimetres * paper.DotsPerInchX / 25.4);
        var tall = Math.Abs(paper.DotsPerInchY - Own) <= 1
            ? 1
            : Millimetres / picture.Width * paper.DotsPerInchY / 25.4;
        var rows = (int)(paper.PrintableHeight * paper.DotsPerInchY / 25.4 / tall);

        return picture.Pieces(Math.Max(1, rows))
            .Select(piece => new StripPage(
                picture.ToPng(Own, piece.First, piece.Rows), width, (int)Math.Round(piece.Rows * tall)))
            .ToList();
    }

    // What a printer, its driver or a lack of memory can cause. A mistake in our own code is not hidden.
    private static bool IsPrinterProblem(Exception error) =>
        error is Win32Exception or System.Runtime.InteropServices.ExternalException
            or IOException or OutOfMemoryException or DllNotFoundException;
}

internal enum PrinterState
{
    Ready,
    Off,
    NotA4,
    Landscape,
}

/// <summary>A receipt printer's paper, in millimetres, and its dots.</summary>
internal readonly record struct StripPaper(
    double Width, double PrintableWidth, double PrintableHeight, int DotsPerInchX, int DotsPerInchY)
{
    // "About 80 mm wide with at least 72 mm that can be printed". Some drivers call the paper by
    // its printed width, so 72 mm is taken too. A4 and A5 are far wider.
    public bool Is80Millimetres => Width is >= 71.5 and <= 85 && PrintableWidth >= 71.9;
}

/// <summary>One page of a receipt: a picture, and the size in printer dots to draw it at.</summary>
internal sealed record StripPage(byte[] Png, int Width, int Height);

/// <summary>The part that talks to Windows, kept apart so the rules above can be tested anywhere.</summary>
internal interface IPrintSystem
{
    IReadOnlyList<string> Printers();

    PrinterState State(string printer);

    /// <summary>Prints PNG pictures of A4 pages, releasing each one after its page.</summary>
    void Print(string printer, byte[]?[] pages);

    /// <summary>The numbers of the print that was made last. Null where there is nothing to say, as in tests.</summary>
    PrintNumbers? Numbers => null;

    /// <summary>The paper for a receipt this many millimetres long. Null when the printer is off.</summary>
    StripPaper? Strip(string printer, double length);

    /// <summary>Prints each page from the left edge of what the printer can print, with no smoothing.</summary>
    void PrintStrip(string printer, IReadOnlyList<StripPage> pages, double length);

    /// <summary>Three test pages with the same 100 mm bar, drawn three ways (issue 168). Only Windows has them.</summary>
    void Ruler(string printer) => throw new NotSupportedException("The ruler pages need Windows.");

    /// <summary>
    /// Three more test pages (issue 168): the same pictures of a 100 mm bar as receipts are made, each sent to the printer
    /// a different way. The pictures are of whole A4 sheets.
    /// </summary>
    void RulerPictures(string printer, byte[][] pictures) => throw new NotSupportedException("The ruler pages need Windows.");
}
