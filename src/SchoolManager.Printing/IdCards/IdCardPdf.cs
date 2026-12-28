using System.Globalization;
using System.Text;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SchoolManager.Application.Common;
using SchoolManager.Application.IdCards;
using SchoolManager.Printing.Common;

namespace SchoolManager.Printing.IdCards;

/// <summary>Writes the cards of a class as a PDF file for an outside printer (TASK-089, DEC-125).</summary>
public sealed class IdCardPdfWriter(bool practice = false) : IIdCardPdf
{
    public Result Save(IdCardSheet sheet, IdCardPageType pageType, string path)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        IDocument document = pageType == IdCardPageType.Card ? new IdCardBleedPages(sheet, practice) : new IdCardPrinterSheets(sheet, practice);

        try
        {
            document.GeneratePdf(path);

            return Result.Success();
        }
        catch (DirectoryNotFoundException)
        {
            return Result.Failure(new AppError(AppErrorKind.Outside, "This folder was not found. Choose a folder that exists."));
        }
        catch (UnauthorizedAccessException)
        {
            return Result.Failure(new AppError(AppErrorKind.Outside, "This folder cannot be written to. Choose another folder."));
        }
        catch (IOException)
        {
            return Result.Failure(new AppError(AppErrorKind.Outside, "The file could not be saved. It may be open in another program: close it, or choose another folder."));
        }
    }

    public bool Exists(string path) => File.Exists(path);
}

/// <summary>
/// Page type 1: A4, 9 upright cards on a page in 3 columns of 3, with cut marks in the margin outside the cards. The cards have no line drawn
/// round them, because the printer cuts along the marks. The colour runs 2 mm past the cut, so there is a 4 mm gap between the cards.
/// </summary>
internal sealed class IdCardPrinterSheets : IDocument
{
    private const float PageWidth = 210f;
    private const float PageHeight = 297f;

    // A mark is 4 mm long and starts 1 mm beyond the colour that runs past the cut (3 mm from the cut).
    private const float MarkLength = 4f;
    private const float MarkStart = IdCardDesign.Bleed + 1f;

    private readonly IdCardSheet _sheet;
    private readonly IdCardDesign _design;

    public IdCardPrinterSheets(IdCardSheet sheet, bool practice)
    {
        PrintFonts.Register();
        _sheet = sheet;
        _design = new IdCardDesign(sheet, practice, cutLine: false);
    }

    public DocumentMetadata GetMetadata() => new() { Title = "Student ID cards" };

    public DocumentSettings GetSettings() => DocumentSettings.Default;

    public static float Left => (PageWidth - IdCardA4.Columns * IdCardDesign.CellWidth) / 2;

    public static float Top => (PageHeight - IdCardA4.Rows * IdCardDesign.CellHeight) / 2;

    public void Compose(IDocumentContainer document)
    {
        var pages = _sheet.Cards.Chunk(IdCardA4.Columns * IdCardA4.Rows).ToList();

        if (pages.Count == 0)
        {
            pages.Add([]);
        }

        foreach (var cards in pages)
        {
            document.Page(page =>
            {
                page.Size(PageWidth, PageHeight, Unit.Millimetre);
                page.Margin(0);
                page.PageColor(PrintTheme.Paper);
                page.DefaultTextStyle(t => t.FontFamily(PrintFonts.Card, PrintFonts.Hindi).FontSize(7.5f).FontColor(PrintTheme.IdCards.Text));
                page.Content().Layers(layers =>
                {
                    layers.PrimaryLayer().PaddingLeft(Left, Unit.Millimetre).PaddingTop(Top, Unit.Millimetre).Column(grid =>
                    {
                        for (var row = 0; row < IdCardA4.Rows; row++)
                        {
                            var line = cards.Skip(row * IdCardA4.Columns).Take(IdCardA4.Columns).ToList();

                            if (line.Count == 0)
                            {
                                break;
                            }

                            grid.Item().Row(cells =>
                            {
                                for (var column = 0; column < IdCardA4.Columns; column++)
                                {
                                    var cell = cells.ConstantItem(IdCardDesign.CellWidth, Unit.Millimetre).Height(IdCardDesign.CellHeight, Unit.Millimetre);

                                    if (column < line.Count)
                                    {
                                        var face = line[column];
                                        cell.Element(container => _design.Cell(container, face));
                                    }
                                }
                            });
                        }
                    });
                    layers.Layer().Svg(Marks(cards.Length));
                });
            });
        }
    }

    /// <summary>The cut marks of the page: above and below the grid for each column's two cuts, and left and right for each row's two cuts. Only for the cards on this page.</summary>
    internal static string Marks(int cards)
    {
        var rows = Math.Max(1, (cards + IdCardA4.Columns - 1) / IdCardA4.Columns);
        var columns = Math.Min(cards, IdCardA4.Columns);
        var svg = new StringBuilder();
        svg.Append(CultureInfo.InvariantCulture, $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {F(PageWidth)} {F(PageHeight)}\">");

        string Line(float x1, float y1, float x2, float y2) =>
            $"<line x1=\"{F(x1)}\" y1=\"{F(y1)}\" x2=\"{F(x2)}\" y2=\"{F(y2)}\" stroke=\"{PrintTheme.IdCards.Mark}\" stroke-width=\"0.1\"/>";

        var gridTop = Top + IdCardDesign.Bleed;
        var gridBottom = Top + rows * IdCardDesign.CellHeight - IdCardDesign.Bleed;
        var gridLeft = Left + IdCardDesign.Bleed;
        var gridRight = Left + columns * IdCardDesign.CellWidth - IdCardDesign.Bleed;

        for (var column = 0; column < columns; column++)
        {
            foreach (var x in new[] { Left + column * IdCardDesign.CellWidth + IdCardDesign.Bleed, Left + (column + 1) * IdCardDesign.CellWidth - IdCardDesign.Bleed })
            {
                svg.Append(Line(x, gridTop - MarkStart - MarkLength, x, gridTop - MarkStart));
                svg.Append(Line(x, gridBottom + MarkStart, x, gridBottom + MarkStart + MarkLength));
            }
        }

        for (var row = 0; row < rows; row++)
        {
            foreach (var y in new[] { Top + row * IdCardDesign.CellHeight + IdCardDesign.Bleed, Top + (row + 1) * IdCardDesign.CellHeight - IdCardDesign.Bleed })
            {
                svg.Append(Line(gridLeft - MarkStart - MarkLength, y, gridLeft - MarkStart, y));
                svg.Append(Line(gridRight + MarkStart, y, gridRight + MarkStart + MarkLength, y));
            }
        }

        svg.Append("</svg>");

        return svg.ToString();
    }

    private static string F(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}

/// <summary>
/// Page type 2: one card on each page, the card size plus 2 mm of colour past the cut on every side (58 x 89.6 mm), for plastic card printers.
/// No line and no mark is drawn, and the hole for the lanyard is not drawn: the printer punches it.
/// </summary>
internal sealed class IdCardBleedPages : IDocument
{
    private readonly IdCardSheet _sheet;
    private readonly IdCardDesign _design;

    public IdCardBleedPages(IdCardSheet sheet, bool practice)
    {
        PrintFonts.Register();
        _sheet = sheet;
        _design = new IdCardDesign(sheet, practice, cutLine: false);
    }

    public DocumentMetadata GetMetadata() => new() { Title = "Student ID cards" };

    public DocumentSettings GetSettings() => DocumentSettings.Default;

    public void Compose(IDocumentContainer document)
    {
        if (_sheet.Cards.Count == 0)
        {
            document.Page(page =>
            {
                page.Size(IdCardDesign.CellWidth, IdCardDesign.CellHeight, Unit.Millimetre);
                page.Margin(0);
                page.PageColor(PrintTheme.Paper);
                page.Content().Text(string.Empty);
            });

            return;
        }

        foreach (var face in _sheet.Cards)
        {
            document.Page(page =>
            {
                page.Size(IdCardDesign.CellWidth, IdCardDesign.CellHeight, Unit.Millimetre);
                page.Margin(0);
                page.PageColor(PrintTheme.Paper);
                page.DefaultTextStyle(t => t.FontFamily(PrintFonts.Card, PrintFonts.Hindi).FontSize(7.5f).FontColor(PrintTheme.IdCards.Text));
                page.Content().Element(container => _design.Cell(container, face));
            });
        }
    }
}
