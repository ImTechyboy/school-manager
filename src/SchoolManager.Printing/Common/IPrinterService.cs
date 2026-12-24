using QuestPDF.Infrastructure;

namespace SchoolManager.Printing.Common;

/// <summary>What happened when a page was sent to a printer. <see cref="Message"/> is plain English for the screen.</summary>
public sealed record PrintResult(bool Printed, string Message, IReadOnlyList<PrintAttempt> Attempts);

/// <summary>One try at one picture quality, kept so that both results can be recorded.</summary>
public sealed record PrintAttempt(int Dpi, bool Printed, string Detail);

public interface IPrinterService
{
    /// <summary>The names of the printers on this PC. Empty when there are none.</summary>
    IReadOnlyList<string> Printers();

    /// <summary>
    /// Prints an A4 document at true size. It never throws for a printer problem. It is slow,
    /// so screens call it away from their own thread.
    /// </summary>
    PrintResult Print(IDocument document, string printer);
}
