using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SchoolManager.Application.IdCards;
using SchoolManager.Printing.Common;

namespace SchoolManager.Printing.IdCards;

/// <summary>
/// Student ID cards, upright, 54 x 85.6 mm, 9 on an A4 page in 3 columns of 3 with a 4 mm gap between the cards
/// (REQ-57, UI-35, DEC-125, TASK-088). The colour runs 2 mm past the thin line to cut along. A student with no photo
/// gets an empty frame.
/// </summary>
public sealed class IdCardA4 : IDocument
{
    public const float CardWidthMm = IdCardDesign.CardWidth;
    public const float CardHeightMm = IdCardDesign.CardHeight;
    public const int Columns = 3;
    public const int Rows = 3;

    private readonly IdCardSheet _sheet;
    private readonly IdCardDesign _design;

    public IdCardA4(IdCardSheet sheet, bool practice = false)
    {
        ArgumentNullException.ThrowIfNull(sheet);

        PrintFonts.Register();
        _sheet = sheet;
        _design = new IdCardDesign(sheet, practice);
    }

    public DocumentMetadata GetMetadata() => new() { Title = "Student ID cards" };

    public DocumentSettings GetSettings() => DocumentSettings.Default;

    public void Compose(IDocumentContainer document)
    {
        var pages = _sheet.Cards.Chunk(Columns * Rows).ToList();

        if (pages.Count == 0)
        {
            pages.Add([]);
        }

        foreach (var cards in pages)
        {
            document.Page(page =>
            {
                page.Size(PageSizes.A4);

                // Three cells of 58 mm (a card and its bleed) leave 36 mm across, and three of 89.6 mm leave 28.2 mm down.
                // A hair less than half of what is left, so that the sums of the cells never lose a hundredth of a millimetre to rounding.
                page.MarginHorizontal((210f - Columns * IdCardDesign.CellWidth) / 2 - 0.1f, Unit.Millimetre);
                page.MarginVertical((297f - Rows * IdCardDesign.CellHeight) / 2 - 0.1f, Unit.Millimetre);
                page.PageColor(PrintTheme.Paper);
                page.DefaultTextStyle(t => t.FontFamily(PrintFonts.Card, PrintFonts.Hindi).FontSize(7.5f).FontColor(PrintTheme.IdCards.Text));
                page.Content().Column(grid =>
                {
                    for (var row = 0; row < Rows; row++)
                    {
                        var line = cards.Skip(row * Columns).Take(Columns).ToList();

                        if (line.Count == 0)
                        {
                            break;
                        }

                        grid.Item().Row(cells =>
                        {
                            for (var column = 0; column < Columns; column++)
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
            });
        }
    }
}

/// <summary>The first card of a sheet on a page of its own, the same drawing as the print, for the preview on UI-35 (DEC-125).</summary>
public sealed class IdCardPreviewPage : IDocument
{
    private readonly IdCardSheet _sheet;
    private readonly IdCardDesign _design;

    public IdCardPreviewPage(IdCardSheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);

        PrintFonts.Register();
        _sheet = sheet;
        _design = new IdCardDesign(sheet, false);
    }

    public DocumentMetadata GetMetadata() => new() { Title = "Student ID card" };

    public DocumentSettings GetSettings() => DocumentSettings.Default;

    public void Compose(IDocumentContainer document) => document.Page(page =>
    {
        page.Size(IdCardDesign.CellWidth, IdCardDesign.CellHeight, Unit.Millimetre);
        page.Margin(0);
        page.PageColor(PrintTheme.Paper);
        page.DefaultTextStyle(t => t.FontFamily(PrintFonts.Card, PrintFonts.Hindi).FontSize(7.5f).FontColor(PrintTheme.IdCards.Text));

        if (_sheet.Cards.Count > 0)
        {
            var face = _sheet.Cards[0];
            page.Content().Element(container => _design.Cell(container, face));
        }
    });
}
