using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SchoolManager.Printing.Common;

namespace SchoolManager.Printing.Receipts;

/// <summary>
/// A saved receipt on A4 (UI_GUIDE.md section 10): two copies on one page with a dotted cut line at the
/// middle, or each copy on its own page when one does not fit in half a page.
/// </summary>
public sealed class ReceiptA4 : IDocument
{
    private const int Margin = 10;
    private const int CutHeight = 3;
    private const int PageWidth = 210;
    private const int PageHeight = 297;
    private const float HalfHeight = (PageHeight - (2 * Margin) - CutHeight) / 2f;
    private const int SideWidth = 30;
    private const int LogoHeight = 16;

    private static readonly string[] Copies = ["School copy", "Parent copy"];

    private readonly ReceiptModel _receipt;
    private readonly Image? _logo;

    // How many pages one copy takes by itself, or 0 if two copies share a page.
    private readonly Lazy<int> _pagesOfACopy;

    public ReceiptA4(ReceiptModel receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);

        // Before the document can be drawn, because QuestPDF checks its settings first.
        PrintFonts.Register();
        _receipt = receipt;
        _logo = receipt.Picture();
        _pagesOfACopy = new(PagesOfACopy);
    }

    public DocumentMetadata GetMetadata() => _receipt.Metadata();

    public DocumentSettings GetSettings() => DocumentSettings.Default;

    public void Compose(IDocumentContainer document)
    {
        if (_pagesOfACopy.Value > 0)
        {
            foreach (var copy in Copies)
            {
                document.Page(page => OwnPages(page, copy, numbered: _pagesOfACopy.Value > 1));
            }

            return;
        }

        document.Page(page =>
        {
            Prepare(page);
            page.Content().Column(halves =>
            {
                halves.Item().Height(HalfHeight, Unit.Millimetre).Element(half => Half(half, Copies[0]));
                halves.Item().Height(CutHeight, Unit.Millimetre).AlignMiddle()
                    .LineHorizontal(1).LineColor(PrintTheme.Ink).LineDashPattern([2, 3]);
                halves.Item().Height(HalfHeight, Unit.Millimetre).Element(half => Half(half, Copies[1]));
            });
        });
    }

    // The real height decides, not only the number of lines (BUG-026). So one copy is laid out on paper of
    // half a page: if it needs a second one, it does not fit.
    private int PagesOfACopy()
    {
        if (_receipt.Saved.Lines.Count <= ReceiptModel.MostLinesInHalfAPage)
        {
            var half = Pages(Document.Create(document => document.Page(page =>
            {
                Style(page);
                page.Size(PageWidth - (2 * Margin), HalfHeight, Unit.Millimetre);
                page.Content().Element(half => Half(half, Copies[0]));
            })));

            if (half == 1)
            {
                return 0;
            }
        }

        return Pages(Document.Create(document => document.Page(page => OwnPages(page, Copies[0], numbered: true))));
    }

    // Only the number of pictures is used, so they are small.
    private static int Pages(IDocument document) => document
        .GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = 36 }).Count();

    private static void Style(PageDescriptor page)
    {
        page.PageColor(PrintTheme.Paper);
        page.DefaultTextStyle(t => t.FontFamily(PrintFonts.Latin, PrintFonts.Hindi).FontSize(9).FontColor(PrintTheme.Ink));
    }

    private static void Prepare(PageDescriptor page)
    {
        Style(page);
        page.Size(PageSizes.A4);
        page.Margin(Margin, Unit.Millimetre);
    }

    private void OwnPages(PageDescriptor page, string copy, bool numbered)
    {
        Prepare(page);

        if (_receipt.Stamp is { } stamp)
        {
            page.Background().Element(part => Stamp(part, stamp));
        }

        // A page header is repeated on every page.
        page.Header().Column(column => Heading(column, copy));
        page.Content().Section(copy).Column(Body);

        if (numbered)
        {
            page.Footer().AlignRight().Text(text =>
            {
                text.Span("Page ");
                text.PageNumberWithinSection(copy);
                text.Span(" of ");
                text.TotalPagesWithinSection(copy);
            });
        }
    }

    // As high as its text, so that the stamp goes across the words and not below them.
    private void Half(IContainer container, string copy) => container.AlignTop().Layers(layers =>
    {
        if (_receipt.Stamp is { } stamp)
        {
            layers.Layer().Element(part => Stamp(part, stamp));
        }

        layers.PrimaryLayer().PaddingVertical(1, Unit.Millimetre).Column(column =>
        {
            Heading(column, copy);
            Body(column);
        });
    });

    // Half of the word's width to the left. CANCELLED is 150 mm wide.
    private static void Stamp(IContainer container, string word) => container.AlignCenter().AlignMiddle().Unconstrained()
        .OffsetX(-75f * word.Length / 9, Unit.Millimetre).OffsetY(-13, Unit.Millimetre).Rotate(-12)
        .Text(word).FontSize(72).Bold().FontColor(PrintTheme.Stamp);

    private void Heading(ColumnDescriptor column, string copy)
    {
        // The logo and the copy's name stand beside the school's name, to leave room for 12 fee lines.
        column.Item().Row(top =>
        {
            var left = top.ConstantItem(SideWidth, Unit.Millimetre);

            if (_logo is not null)
            {
                left.MaxHeight(LogoHeight, Unit.Millimetre).AlignLeft().Image(_logo).FitArea();
            }

            top.RelativeItem().Column(school =>
            {
                school.Item().AlignCenter().Text(text => Centred(text, _receipt.Saved.School.Name).FontSize(14).Bold());

                if (_receipt.SchoolHindi is { } hindi)
                {
                    school.Item().Text(text => Centred(text, hindi).FontSize(12));
                }

                foreach (var line in new[]
                {
                    _receipt.Address, ReceiptModel.Joined(" • ", _receipt.Registration, _receipt.Gstin),
                }.Where(line => line.Length > 0))
                {
                    school.Item().Text(text => Centred(text, line));
                }
            });

            top.ConstantItem(SideWidth, Unit.Millimetre).Column(marks =>
            {
                marks.Item().AlignRight().Text(copy).Bold();

                foreach (var mark in _receipt.Marks)
                {
                    marks.Item().AlignRight().Text(mark).FontSize(12).Bold();
                }
            });
        });
        Rule(column);

        if (_receipt.Title is { } title)
        {
            column.Item().Text(text => Centred(text, title).FontSize(12).Bold());
        }

        Pair(column, _receipt.Number, _receipt.Date);
        column.Item().Text(_receipt.Years);
        Pair(column, _receipt.Student, _receipt.Class);
        Pair(column, _receipt.AdmissionNo, _receipt.Parent);
        Rule(column);
    }

    private void Body(ColumnDescriptor column)
    {
        foreach (var (period, lines) in _receipt.Periods())
        {
            // A month that goes on on the next page is named there again (DEC-77). Its name never stays
            // alone at the end of a page, and no line is cut in half.
            column.Item().Decoration(month =>
            {
                month.Before().Column(name =>
                {
                    name.Item().ShowOnce().Text(period).Bold();
                    name.Item().SkipOnce().Text($"{period} (continued)").Bold();
                });
                month.Content().Column(fees =>
                {
                    foreach (var (fee, amount) in lines)
                    {
                        fees.Item().ShowEntire().Column(line => Pair(line, fee, amount));
                    }
                });
            });
        }

        column.Item().ShowEntire().Column(End);
    }

    // Always together on one page: the total, the amount in words, the balance and the signature.
    private void End(ColumnDescriptor column)
    {
        if (_receipt.RoundOff is { } roundOff)
        {
            Pair(column, "Round-off", roundOff);
        }

        Rule(column);
        Pair(column, _receipt.TotalLabel, _receipt.Total, bold: true);
        column.Item().Text(_receipt.InWords);
        Pair(column, ReceiptModel.Joined(" • ", _receipt.PaidBy, _receipt.ChequeNote), _receipt.Reference);

        if (_receipt.Balance is { } balance)
        {
            Pair(column, "Balance still due", balance, bold: true);
        }

        foreach (var note in _receipt.Notes)
        {
            column.Item().Text(note);
        }

        column.Item().PaddingTop(4, Unit.Millimetre).Row(row =>
        {
            row.RelativeItem().Text(_receipt.CollectedBy);
            row.RelativeItem().AlignRight().Text(_receipt.Signature);
        });
    }

    private static TextSpanDescriptor Centred(TextDescriptor text, string words)
    {
        text.AlignCenter();
        return text.Span(words);
    }

    private static void Rule(ColumnDescriptor column) =>
        column.Item().PaddingVertical(1.5f).LineHorizontal(0.75f).LineColor(PrintTheme.Ink);

    // Both sides wrap: a long name on the right never pushes the left one off the page.
    private static void Pair(ColumnDescriptor column, string left, string? right, bool bold = false) =>
        column.Item().Row(row =>
        {
            var first = row.RelativeItem().Text(left);

            if (bold)
            {
                first.Bold();
            }

            if (right is not null)
            {
                var second = row.AutoItem().MaxWidth(90, Unit.Millimetre).PaddingLeft(3, Unit.Millimetre).AlignRight().Text(right);

                if (bold)
                {
                    second.Bold();
                }
            }
        });
}
