using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using SchoolManager.Printing.Common;

namespace SchoolManager.Printing.Receipts;

/// <summary>
/// A saved receipt for 80mm paper (UI_GUIDE.md section 10): one column, 72 mm of printed width, as long as
/// its content. Print it with <see cref="IPrinterService.PrintStrip"/>, as a picture, so Hindi always prints.
/// </summary>
public sealed class ReceiptThermal : IDocument
{
    private const int LogoHeight = 14;

    private readonly ReceiptModel _receipt;
    private readonly Image? _logo;

    public ReceiptThermal(ReceiptModel receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);

        // Before the document can be drawn, because QuestPDF checks its settings first.
        PrintFonts.Register();
        _receipt = receipt;
        _logo = receipt.Picture() is { } logo && IsBlackAndWhite(logo) ? logo : null;
    }

    public DocumentMetadata GetMetadata() => _receipt.Metadata();

    public DocumentSettings GetSettings() => DocumentSettings.Default;

    /// <summary>The whole receipt in pure black and white, 576 dots wide.</summary>
    public BlackWhite Draw() => BlackWhite.From(Png(this));

    /// <summary>The same picture at true size on A4, for use until a thermal printer is bought.</summary>
    public IDocument OnA4() => SampleReceiptThermal.OnA4(Draw());

    public void Compose(IDocumentContainer document) =>
        document.Page(page =>
        {
            page.ContinuousSize(SampleReceiptThermal.WidthInPoints);
            page.PageColor(PrintTheme.Paper);
            page.DefaultTextStyle(t => t.FontFamily(PrintFonts.Latin, PrintFonts.Hindi).FontSize(9).FontColor(PrintTheme.Ink));
            page.Content().PaddingVertical(2, Unit.Millimetre).Column(Receipt);
        });

    private void Receipt(ColumnDescriptor column)
    {
        if (_receipt.Stamp is { } stamp)
        {
            column.Item().Border(2).BorderColor(PrintTheme.Ink).Text(text => Centred(text, stamp).FontSize(26).Bold());
        }

        foreach (var mark in _receipt.Marks)
        {
            column.Item().Text(text => Centred(text, mark).FontSize(13).Bold());
        }

        if (_logo is not null)
        {
            column.Item().AlignCenter().Height(LogoHeight, Unit.Millimetre).Image(_logo).FitArea();
        }

        column.Item().Text(text => Centred(text, _receipt.Saved.School.Name).FontSize(13).Bold());

        foreach (var line in new[] { _receipt.SchoolHindi, _receipt.Address, _receipt.Registration, _receipt.Gstin })
        {
            if (!string.IsNullOrEmpty(line))
            {
                column.Item().Text(text => Centred(text, line));
            }
        }

        Rule(column);

        if (_receipt.Title is { } title)
        {
            column.Item().Text(text => Centred(text, title).FontSize(13).Bold());
        }

        Lines(
            column, _receipt.Number, _receipt.Date, _receipt.Years, _receipt.Student, _receipt.Class, _receipt.AdmissionNo,
            _receipt.Parent);
        Rule(column);

        foreach (var (period, lines) in _receipt.Periods())
        {
            column.Item().Text(period).Bold();

            foreach (var (fee, amount) in lines)
            {
                Pair(column, fee, amount);
            }
        }

        if (_receipt.RoundOff is { } roundOff)
        {
            Pair(column, "Round-off", roundOff);
        }

        Rule(column);
        Pair(column, _receipt.TotalLabel, _receipt.Total, bold: true);
        Lines(column, _receipt.InWords, _receipt.PaidBy, _receipt.Reference, _receipt.ChequeNote);

        if (_receipt.Balance is { } balance)
        {
            Pair(column, "Balance still due", balance, bold: true);
        }

        Lines(column, [.. _receipt.Notes]);
        column.Item().PaddingTop(3, Unit.Millimetre).Text(_receipt.CollectedBy);
        column.Item().PaddingTop(6, Unit.Millimetre).Text(_receipt.Signature);
    }

    /// <summary>
    /// 80mm paper has no grey, so a logo prints on it only if it is black and white already. The soft edges
    /// that come from making a picture smaller are allowed.
    /// </summary>
    private static bool IsBlackAndWhite(Image logo)
    {
        const int MostUnclearPercent = 10;

        var picture = BlackWhite.From(Png(Document.Create(document => document.Page(page =>
        {
            page.ContinuousSize(100);
            page.PageColor(PrintTheme.Paper);
            // A very tall logo would not fit on any page (BUG-173).
            page.Content().MaxHeight(100).Image(logo).FitArea();
        }))));

        return picture.UnclearDots * 100L <= (long)picture.Width * picture.Height * MostUnclearPercent;
    }

    private static byte[] Png(IDocument document) => document.GenerateImages(new ImageGenerationSettings
    {
        ImageFormat = ImageFormat.Png, RasterDpi = SampleReceiptThermal.DotsPerInch,
    }).Single();

    private static void Lines(ColumnDescriptor column, params string?[] lines)
    {
        foreach (var line in lines.OfType<string>())
        {
            column.Item().Text(line);
        }
    }

    private static TextSpanDescriptor Centred(TextDescriptor text, string words)
    {
        text.AlignCenter();
        return text.Span(words);
    }

    private static void Rule(ColumnDescriptor column) =>
        column.Item().PaddingVertical(2).LineHorizontal(1).LineColor(PrintTheme.Ink);

    private static void Pair(ColumnDescriptor column, string left, string right, bool bold = false) =>
        column.Item().Row(row =>
        {
            var first = row.RelativeItem().Text(left);
            var second = row.AutoItem().PaddingLeft(4).Text(right);

            if (bold)
            {
                first.Bold();
                second.Bold();
            }
        });
}
