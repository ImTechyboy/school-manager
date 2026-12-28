using System.Globalization;
using System.Text;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using SchoolManager.Application.Common;
using SchoolManager.Application.IdCards;
using SchoolManager.Application.Students;
using SchoolManager.Printing.Common;

namespace SchoolManager.Printing.IdCards;

/// <summary>
/// One upright ID card, 54 x 85.6 mm, in one of three styles (DEC-125, TASK-088, docs/approved/task-088/design-spec.md). It is
/// drawn in a cell of 58 x 89.6 mm: the card with 2 mm of bleed on every side, so that the colour runs past the cut line.
/// Nothing is closer than 3 mm to the cut line, and the top 13.3 mm (the lanyard hole) holds only plain colour. The same drawing
/// is used for the A4 print and for the preview, so that they cannot differ.
/// </summary>
internal sealed class IdCardDesign(IdCardSheet sheet, bool practice)
{
    public const float CardWidth = 54f;
    public const float CardHeight = 85.6f;
    public const float Bleed = 2f;
    public const float CellWidth = CardWidth + 2 * Bleed;
    public const float CellHeight = CardHeight + 2 * Bleed;

    /// <summary>The lanyard hole: nothing is printed in the top 13.3 mm of the card.</summary>
    public const float KeepOut = 13.3f;

    private const float Safe = 3f;
    private const float Row = 3.7f;
    private const float LabelWidth = 12.5f;

    private readonly IdCardLook _look = sheet.Look ?? new IdCardLook();
    private readonly Image? _logo = sheet.Logo is null ? null : Image.FromBinaryData(sheet.Logo);

    /// <summary>The look of this card: the colour of the house if houses are on and the student has one, else the school colour.</summary>
    public CardColour ColourOf(IdCardStudent student) =>
        _look.UseHouses && student.HouseColour is { } house ? PrintTheme.IdCards.House[(int)house]
        : PrintTheme.IdCards.School[Math.Clamp(_look.Colour, 1, 10) - 1];

    /// <summary>The house name in words, such as "RED HOUSE", or null if there is none to show.</summary>
    public string? HouseWords(IdCardStudent student) => _look.UseHouses && !string.IsNullOrWhiteSpace(student.House)
        ? (student.House.EndsWith("house", StringComparison.OrdinalIgnoreCase) ? student.House : $"{student.House} House").ToUpperInvariant()
        : null;

    /// <summary>The height of the photo of this student: 25 mm in style 1, 26.5 mm in style 3 and a round 21.6 mm in style 2 when all is normal.</summary>
    internal float PhotoHeight(IdCardStudent student) => (_look.Style switch
    {
        IdCardStyle.Round => PlanRound(student),
        IdCardStyle.Stripe => PlanStripe(student),
        _ => PlanBand(student),
    }).PhotoHeight;

    public void Cell(IContainer cell, IdCardFace face)
    {
        var student = face.Student;
        var colour = ColourOf(student);
        var style = _look.Style;
        var plan = style switch
        {
            IdCardStyle.Round => PlanRound(student),
            IdCardStyle.Stripe => PlanStripe(student),
            _ => PlanBand(student),
        };

        cell.Width(CellWidth, Unit.Millimetre).Height(CellHeight, Unit.Millimetre).Layers(layers =>
        {
            layers.PrimaryLayer().Svg(Background(style, colour, plan, face.Photo));
            plan.Draw(layers, face, colour);
        });
    }

    // ---- Band header (style 1) ----------------------------------------------------------------------------

    private Plan PlanBand(IdCardStudent student)
    {
        const float Left = Bleed + Safe;
        const float Width = CardWidth - 2 * Safe;
        const float HeaderBottom = Bleed + 23.4f;
        const float StripHeight = 6.4f;
        var name = NameOf(student, Width);
        var parent = Parent(student, Width - LabelWidth);
        var address = Address(student, Width - LabelWidth);
        var classText = ClassText(student, Width);
        var rows = 2 * Row + parent.Height + address.Height;
        var chipHeight = 4.2f;
        var below = 1.1f + name.Height + 0.5f + chipHeight + 1.2f + rows + 0.9f + StripHeight;
        var top = HeaderBottom + 1f + 1.4f;
        var photo = Math.Clamp(Bleed + CardHeight - below - top, PhotoLeast, 25f);
        var plan = new Plan(photo, photo * 0.75f, HeaderBottom, StripHeight, 0);

        plan.Draw = (layers, face, colour) =>
        {
            var y = top;
            Header(layers, Left, Bleed + KeepOut + 1.6f, Width, colour, 3, false);
            Place(layers, Bleed + (CardWidth - plan.PhotoWidth) / 2, y, plan.PhotoWidth, photo, box => PhotoBox(box, face, colour));
            y += photo + 1.1f;
            Place(layers, Left, y, Width, name.Height, box => NameText(box, face.Student, name, true));
            y += name.Height + 0.5f;
            Place(layers, Bleed, y, CardWidth, chipHeight, box => Chip(box, classText, colour));
            y += chipHeight + 1.2f;
            Details(layers, Left, y, Width, face.Student, parent, address, true);
            Place(layers, Left, Bleed + CardHeight - StripHeight, Width, StripHeight, box => StripText(
                box, StripWords(face.Student, true), colour, true));
        };

        return plan;
    }

    // ---- Round photo (style 2) ----------------------------------------------------------------------------

    private Plan PlanRound(IdCardStudent student)
    {
        const float Left = Bleed + Safe;
        const float Width = CardWidth - 2 * Safe;
        const float FooterHeight = 8.4f;
        var name = NameOf(student, Width);
        var parent = Parent(student, Width - LabelWidth);
        var address = Address(student, Width - LabelWidth);
        var classText = ClassText(student, Width);
        var rows = 2 * Row + parent.Height + address.Height;
        var chipHeight = 4.2f;
        const float CircleTop = Bleed + 22.5f;
        var below = 1.2f + 1.2f + name.Height + 0.5f + chipHeight + 1.2f + rows + 1f + FooterHeight;
        var diameter = Math.Clamp(Bleed + CardHeight - below - CircleTop, RoundLeast, 21.6f);
        var plan = new Plan(diameter, diameter, Bleed + 22.5f + diameter / 2, FooterHeight, diameter);

        plan.Draw = (layers, face, colour) =>
        {
            Header(layers, Left, Bleed + KeepOut + 0.5f, Width, colour, 2, false);
            Place(layers, Bleed + (CardWidth - diameter) / 2, CircleTop, diameter, diameter, box => RoundPhoto(box, face));

            var y = CircleTop + diameter + 1.2f + 1.2f;
            Place(layers, Left, y, Width, name.Height, box => NameText(box, face.Student, name, true));
            y += name.Height + 0.5f;
            Place(layers, Bleed, y, CardWidth, chipHeight, box => Chip(box, classText, colour));
            y += chipHeight + 1.2f;
            Details(layers, Left, y, Width, face.Student, parent, address, true);
            Place(layers, Left, Bleed + CardHeight - FooterHeight, Width, FooterHeight, box => Footer(box, face.Student, colour));
        };

        return plan;
    }

    // ---- Side stripe (style 3) ----------------------------------------------------------------------------

    private Plan PlanStripe(IdCardStudent student)
    {
        const float Left = Bleed + 6.4f + 0.9f + 2f;
        const float Width = Bleed + CardWidth - Safe - Left;
        var houseWords = HouseWords(student);
        var stripHeight = houseWords is null && !practice ? 3.4f : 6.4f;
        var name = NameOf(student, Width);
        var parent = Parent(student, Width - LabelWidth);
        var address = AddressFull(student, Width);
        var classText = ClassText(student, Width);
        var rows = Row + parent.Height + address.Height;
        var chipHeight = 4.2f;
        const float Top = Bleed + KeepOut + 1.6f + 10.6f;
        var below = 1.1f + name.Height + 0.5f + chipHeight + 1.2f + rows + 0.9f + stripHeight;
        var photo = Math.Clamp(Bleed + CardHeight - below - Top, PhotoLeast, 26.5f);
        var plan = new Plan(photo, photo * 0.75f, 0, stripHeight, 0);

        plan.Draw = (layers, face, colour) =>
        {
            Header(layers, Left, Bleed + KeepOut + 1.6f, Width, colour, 3, true);
            Place(layers, Left, Top, plan.PhotoWidth, photo, box => PhotoBox(box, face, colour));

            var besideX = Left + plan.PhotoWidth + 2.5f;
            Place(layers, besideX, Top + 1f, Bleed + CardWidth - Safe - besideX, photo, box => box.Column(beside =>
            {
                Pair(beside, "Adm. no.", face.Student.AdmissionNo, 7.5f);
                beside.Item().Height(2, Unit.Millimetre);
                Pair(beside, "Session", sheet.Year, 7.5f);
            }));

            var y = Top + photo + 1.1f;
            Place(layers, Left, y, Width, name.Height, box => NameText(box, face.Student, name, false));
            y += name.Height + 0.5f;
            Place(layers, Left, y, Width, chipHeight, box => box.AlignLeft().Element(chip => Chip(chip, classText, colour)));
            y += chipHeight + 1.2f;
            Details(layers, Left, y, Width, face.Student, parent, address, false, skipAdmission: true);

            if (stripHeight > 3.4f)
            {
                Place(layers, Left, Bleed + CardHeight - stripHeight, Width, stripHeight, box => StripText(
                    box, StripWords(face.Student, false), colour, false));
            }
        };

        return plan;
    }

    // ---- Parts ---------------------------------------------------------------------------------------------

    // The least height of a photo (20.5 mm) and of a round photo (19 mm) that a long name may take it down to.
    private const float PhotoLeast = 20.5f;
    private const float RoundLeast = 19f;

    private static void Place(LayersDescriptor layers, float x, float y, float width, float height, Action<IContainer> draw) =>
        draw(layers.Layer()
            .OffsetX(x, Unit.Millimetre).OffsetY(y, Unit.Millimetre)
            .Width(width, Unit.Millimetre).Height(height, Unit.Millimetre));

    /// <summary>The school's logo and name below the lanyard hole.</summary>
    private void Header(LayersDescriptor layers, float x, float y, float width, CardColour colour, int lines, bool onWhite)
    {
        var text = onWhite ? PrintTheme.IdCards.Text : colour.DarkText ? PrintTheme.IdCards.DarkHeaderText : PrintTheme.Paper;
        var logo = _logo is null ? 0f : 8.4f;
        var nameWidth = width - logo - (_logo is null ? 0 : 1.6f);
        var name = sheet.School.Name;
        var size = IdCardMeasure.Lines(name, 7.5f, nameWidth, true) <= lines ? 7.5f : IdCardMeasure.Lines(name, 6.25f, nameWidth, true) <= lines ? 6.25f : 6f;
        var shown = Balanced(name, size, nameWidth, lines);

        Place(layers, x, y, width, 9.2f, box => box.Row(row =>
        {
            if (_logo is not null)
            {
                row.ConstantItem(logo, Unit.Millimetre).Height(8.4f, Unit.Millimetre).Image(_logo).FitArea();
                row.ConstantItem(1.6f, Unit.Millimetre);
            }

            row.RelativeItem().AlignMiddle().Text(shown).FontFamily(PrintFonts.Card, PrintFonts.Hindi).FontSize(size).Bold().FontColor(text).LineHeight(1.05f);
        }));
    }

    private static void PhotoBox(IContainer box, IdCardFace face, CardColour colour)
    {
        if (face.Photo is { Length: > 0 } photo)
        {
            box.Border(0.3f).BorderColor(colour.Main).Image(Image.FromBinaryData(photo)).FitArea();
        }
        else
        {
            box.Border(0.3f).BorderColor(colour.Main).Background(colour.Tint).AlignCenter().AlignMiddle()
                .Text("Photo").FontFamily(PrintFonts.Card).FontSize(6).FontColor(PrintTheme.IdCards.Label);
        }
    }

    // The round photo is cut to a circle in the picture of the background, which holds the photo itself.
    private static void RoundPhoto(IContainer box, IdCardFace face)
    {
        if (face.Photo is not { Length: > 0 })
        {
            box.AlignCenter().AlignMiddle().Text("Photo").FontFamily(PrintFonts.Card).FontSize(6).FontColor(PrintTheme.IdCards.Label);
        }
    }

    private void NameText(IContainer box, IdCardStudent student, TextFit name, bool centre)
    {
        var column = centre ? box.AlignCenter() : box;

        column.Column(lines =>
        {
            var heading = lines.Item().Text(name.Text).FontFamily(PrintFonts.Card, PrintFonts.Hindi).FontSize(name.Size).Bold().FontColor(PrintTheme.IdCards.Text)
                .LineHeight(1.1f);

            if (centre)
            {
                heading.AlignCenter();
            }

            if (sheet.Hindi && !string.IsNullOrWhiteSpace(student.NameHindi))
            {
                lines.Item().Text(student.NameHindi).FontFamily(PrintFonts.Card, PrintFonts.Hindi).FontSize(7.5f).FontColor(PrintTheme.IdCards.Text).ClampLines(1);
            }
        });
    }

    private static void Chip(IContainer box, TextFit text, CardColour colour) => box.AlignCenter().AlignMiddle().Element(chip => chip
        .Background(colour.Tint).CornerRadius(1.2f, Unit.Millimetre).PaddingHorizontal(2.4f, Unit.Millimetre).PaddingVertical(0.5f, Unit.Millimetre)
        .Text(text.Text).FontFamily(PrintFonts.Card, PrintFonts.Hindi).FontSize(text.Size).SemiBold()
        .FontColor(colour.DarkText ? colour.Line : colour.Main).ClampLines(1));

    private void Details(
        LayersDescriptor layers, float x, float y, float width, IdCardStudent student, TextFit parent, TextFit address, bool labelled,
        bool skipAdmission = false)
    {
        var rows = new List<(string Label, TextFit Text, float Height)>();

        if (!skipAdmission)
        {
            rows.Add(("Adm. no.", Fit(student.AdmissionNo, 7.5f, 1), Row));
        }

        rows.Add(("Parent", parent, parent.Height));

        if (!string.IsNullOrWhiteSpace(student.Phone))
        {
            rows.Add(("Phone", Fit(student.Phone!, 7.5f, 1), Row));
        }

        if (labelled && address.Text.Length > 0)
        {
            rows.Add(("Address", address, address.Height));
        }

        Place(layers, x, y, width, rows.Sum(row => row.Height) + (labelled ? 0 : address.Height), box => box.Column(column =>
        {
            foreach (var (label, text, height) in rows)
            {
                if (label == "Parent" && string.IsNullOrWhiteSpace(student.Parent))
                {
                    continue;
                }

                column.Item().Height(height, Unit.Millimetre).Row(row =>
                {
                    row.ConstantItem(LabelWidth, Unit.Millimetre).PaddingTop(0.5f, Unit.Millimetre)
                        .Text(label).FontFamily(PrintFonts.Card).FontSize(6).FontColor(PrintTheme.IdCards.Label);
                    row.RelativeItem().Text(text.Text).FontFamily(PrintFonts.Card, PrintFonts.Hindi).FontSize(text.Size).SemiBold()
                        .FontColor(PrintTheme.IdCards.Text).LineHeight(1.05f).ClampLines(2);
                });
            }

            if (!labelled && address.Text.Length > 0)
            {
                column.Item().Height(address.Height, Unit.Millimetre).Text(address.Text).FontFamily(PrintFonts.Card, PrintFonts.Hindi)
                    .FontSize(address.Size).SemiBold().FontColor(PrintTheme.IdCards.Text).ClampLines(1);
            }
        }));
    }

    private static void Pair(ColumnDescriptor column, string label, string value, float size)
    {
        column.Item().Text(label).FontFamily(PrintFonts.Card).FontSize(6).FontColor(PrintTheme.IdCards.Label);
        column.Item().Text(value).FontFamily(PrintFonts.Card).FontSize(size).SemiBold().FontColor(PrintTheme.IdCards.Text).ClampLines(1);
    }

    private static void StripText(IContainer box, string words, CardColour colour, bool centre)
    {
        var text = colour.DarkText ? PrintTheme.IdCards.DarkHeaderText : PrintTheme.Paper;
        var line = centre ? box.AlignMiddle().AlignCenter() : box.AlignMiddle();

        line.Text(words).FontFamily(PrintFonts.Card, PrintFonts.Hindi).FontSize(7).Bold().LetterSpacing(0.06f).FontColor(text).ClampLines(1);
    }

    private void Footer(IContainer box, IdCardStudent student, CardColour colour)
    {
        var text = colour.DarkText ? PrintTheme.IdCards.DarkHeaderText : PrintTheme.Paper;
        var left = HouseWords(student) ?? (sheet.School.Phone.Length > 0 ? $"Phone {sheet.School.Phone}" : string.Empty);
        var right = practice ? $"{sheet.Year} · {PrintTheme.Practice}" : sheet.Year;

        box.AlignMiddle().Row(row =>
        {
            row.RelativeItem().AlignMiddle().Text(left).FontFamily(PrintFonts.Card).FontSize(7).Bold().LetterSpacing(0.04f).FontColor(text).ClampLines(1);
            row.ConstantItem(0.4f, Unit.Millimetre).Height(4, Unit.Millimetre).Background(text);
            row.ConstantItem(2, Unit.Millimetre);
            row.AutoItem().AlignMiddle().Text(right).FontFamily(PrintFonts.Card).FontSize(7).Bold().FontColor(text);
        });
    }

    private string StripWords(IdCardStudent student, bool withYear)
    {
        var house = HouseWords(student);
        var parts = new List<string>();

        if (house is not null)
        {
            parts.Add(house);
        }

        if (withYear)
        {
            parts.Add(house is null ? $"SESSION {sheet.Year}" : sheet.Year);
        }

        if (practice)
        {
            parts.Add(PrintTheme.Practice);
        }

        return string.Join(" · ", parts);
    }

    // ---- Fitting long texts ---------------------------------------------------------------------------------

    private sealed record TextFit(string Text, float Size, float Height, int Lines);

    private static TextFit Fit(string text, float size, int lines) => new(text, size, lines * size * 0.4234f + (lines == 1 ? 0.3f : 0f), lines);

    // The Hindi name, when the school prints it, is one more line under the name.
    private TextFit NameOf(IdCardStudent student, float width)
    {
        var name = Name(student, width);

        return sheet.Hindi && !string.IsNullOrWhiteSpace(student.NameHindi) ? name with { Height = name.Height + 3.3f } : name;
    }

    /// <summary>12 pt on one line, else 12 pt on two balanced lines, else smaller down to 7.5 pt on two lines.</summary>
    private static TextFit Name(IdCardStudent student, float width)
    {
        var text = student.Name;

        if (IdCardMeasure.WidthMm(text, 12, true) <= width)
        {
            return new(text, 12, 5.4f, 1);
        }

        foreach (var size in new[] { 12f, 11f, 10f, 9f, 8f, 7.5f })
        {
            var balanced = Balanced(text, size, width, 2);

            if (balanced.Split('\n').All(line => IdCardMeasure.WidthMm(line, size, true) <= width))
            {
                return new(balanced, size, 2 * size * 0.4234f * 1.1f + 0.4f, 2);
            }
        }

        return new(Balanced(text, 7.5f, width, 2), 7.5f, 2 * 7.5f * 0.4234f * 1.1f + 0.4f, 2);
    }

    /// <summary>The parent on one line, down to 6.25 pt, and on two lines at the normal size if even that is too long.</summary>
    private static TextFit Parent(IdCardStudent student, float width)
    {
        var text = student.Parent ?? string.Empty;

        if (IdCardMeasure.WidthMm(text, 7.5f, true) <= width)
        {
            return new(text, 7.5f, Row, 1);
        }

        return IdCardMeasure.WidthMm(text, 6.25f, true) <= width ? new(text, 6.25f, Row, 1) : new(text, 7.5f, Row + 3.2f, 2);
    }

    private static TextFit Address(IdCardStudent student, float width)
    {
        var text = student.Address ?? string.Empty;

        return text.Length == 0 ? new(text, 7.5f, 0, 0) : new(text, IdCardMeasure.OneLine(text, width, true, 7.5f, 7f, 6.5f, 6f), Row, 1);
    }

    /// <summary>The address on the stripe style has the whole width and no label.</summary>
    private static TextFit AddressFull(IdCardStudent student, float width) => Address(student, width);

    private static TextFit ClassText(IdCardStudent student, float width)
    {
        var text = student.ClassName;
        var size = IdCardMeasure.OneLine(text, width - 5f, true, 7.5f, 7f, 6.5f, 6f);

        return new(text, size, 4.2f, 1);
    }

    /// <summary>A school's name or a student's name on this many lines, broken at the space that makes the lines most alike.</summary>
    private static string Balanced(string text, float size, float width, int lines)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        if (lines < 2 || words.Length < 2 || IdCardMeasure.WidthMm(text, size, true) <= width)
        {
            return text;
        }

        if (lines == 2 || words.Length == 2)
        {
            var best = 1;
            var bestWidth = float.MaxValue;

            for (var cut = 1; cut < words.Length; cut++)
            {
                var wide = Math.Max(
                    IdCardMeasure.WidthMm(string.Join(' ', words.Take(cut)), size, true),
                    IdCardMeasure.WidthMm(string.Join(' ', words.Skip(cut)), size, true));

                if (wide < bestWidth)
                {
                    bestWidth = wide;
                    best = cut;
                }
            }

            return string.Join(' ', words.Take(best)) + "\n" + string.Join(' ', words.Skip(best));
        }

        // Three lines: greedy about a third of the whole each.
        var target = IdCardMeasure.WidthMm(text, size, true) / lines;
        var result = new StringBuilder();
        var line = 0f;
        var made = 1;

        foreach (var word in words)
        {
            var wordWidth = IdCardMeasure.WidthMm(word, size, true);

            if (line > 0 && line + wordWidth > target * 1.1f && made < lines)
            {
                result.Append('\n');
                line = 0;
                made++;
            }
            else if (line > 0)
            {
                result.Append(' ');
                line += IdCardMeasure.WidthMm(" ", size, true);
            }

            result.Append(word);
            line += wordWidth;
        }

        return result.ToString();
    }

    // ---- The coloured background -----------------------------------------------------------------------------

    internal sealed class Plan(float photoHeight, float photoWidth, float curve, float strip, float circle)
    {
        public float PhotoHeight { get; } = photoHeight;

        public float PhotoWidth { get; } = photoWidth;

        public float Curve { get; } = curve;

        public float Strip { get; } = strip;

        public float Circle { get; } = circle;

        public Action<LayersDescriptor, IdCardFace, CardColour> Draw { get; set; } = (_, _, _) => { };
    }

    private static string F(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private static string Background(IdCardStyle style, CardColour colour, Plan plan, byte[]? photo)
    {
        var svg = new StringBuilder();
        svg.Append(CultureInfo.InvariantCulture, $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {F(CellWidth)} {F(CellHeight)}\">");

        // The card itself, white, with the line to cut along.
        svg.Append(CultureInfo.InvariantCulture, $"<rect x=\"{F(Bleed)}\" y=\"{F(Bleed)}\" width=\"{F(CardWidth)}\" height=\"{F(CardHeight)}\" rx=\"3.2\" fill=\"{PrintTheme.Paper}\"/>");

        var bottom = Bleed + CardHeight;

        switch (style)
        {
            case IdCardStyle.Round:
                svg.Append(CultureInfo.InvariantCulture, $"<path d=\"M0 0 H{F(CellWidth)} V{F(Bleed + 22)} Q{F(CellWidth / 2)} {F(Bleed + 34)} 0 {F(Bleed + 22)} Z\" fill=\"{colour.Main}\"/>");
                svg.Append(CultureInfo.InvariantCulture, $"<path d=\"M0 {F(Bleed + 23.2f)} Q{F(CellWidth / 2)} {F(Bleed + 35.2f)} {F(CellWidth)} {F(Bleed + 23.2f)}\" fill=\"none\" stroke=\"{colour.Line}\" stroke-width=\"0.8\"/>");
                svg.Append(CultureInfo.InvariantCulture, $"<rect x=\"0\" y=\"{F(bottom - plan.Strip)}\" width=\"{F(CellWidth)}\" height=\"{F(CellHeight - (bottom - plan.Strip))}\" fill=\"{colour.Main}\"/>");
                var centre = Bleed + 22.5f + plan.Circle / 2;
                svg.Append(CultureInfo.InvariantCulture, $"<circle cx=\"{F(CellWidth / 2)}\" cy=\"{F(centre)}\" r=\"{F(plan.Circle / 2 + 1.2f)}\" fill=\"{PrintTheme.Paper}\"/>");
                svg.Append(CultureInfo.InvariantCulture, $"<circle cx=\"{F(CellWidth / 2)}\" cy=\"{F(centre)}\" r=\"{F(plan.Circle / 2 + 1.2f)}\" fill=\"none\" stroke=\"{colour.Line}\" stroke-width=\"0.35\"/>");
                svg.Append(CultureInfo.InvariantCulture, $"<circle cx=\"{F(CellWidth / 2)}\" cy=\"{F(centre)}\" r=\"{F(plan.Circle / 2)}\" fill=\"{colour.Tint}\"/>");

                if (photo is { Length: > 0 } && FileKind.MimeType(photo) is { } mime)
                {
                    var r = plan.Circle / 2;
                    svg.Append(CultureInfo.InvariantCulture, $"<defs><clipPath id=\"round\"><circle cx=\"{F(CellWidth / 2)}\" cy=\"{F(centre)}\" r=\"{F(r)}\"/></clipPath></defs>");
                    svg.Append(CultureInfo.InvariantCulture, $"<image x=\"{F(CellWidth / 2 - r)}\" y=\"{F(centre - r)}\" width=\"{F(2 * r)}\" height=\"{F(2 * r)}\" preserveAspectRatio=\"xMidYMid slice\" clip-path=\"url(#round)\" href=\"data:{mime};base64,{Convert.ToBase64String(photo)}\"/>");
                }
                break;

            case IdCardStyle.Stripe:
                svg.Append(CultureInfo.InvariantCulture, $"<rect x=\"0\" y=\"0\" width=\"{F(Bleed + 6.4f)}\" height=\"{F(CellHeight)}\" fill=\"{colour.Main}\"/>");
                svg.Append(CultureInfo.InvariantCulture, $"<rect x=\"{F(Bleed + 6.4f)}\" y=\"0\" width=\"0.9\" height=\"{F(CellHeight)}\" fill=\"{colour.Line}\"/>");
                svg.Append(CultureInfo.InvariantCulture, $"<rect x=\"{F(Bleed + 7.3f)}\" y=\"{F(bottom - plan.Strip)}\" width=\"{F(CellWidth - Bleed - 7.3f)}\" height=\"{F(CellHeight - (bottom - plan.Strip))}\" fill=\"{colour.Main}\"/>");
                break;

            default:
                svg.Append(CultureInfo.InvariantCulture, $"<rect x=\"0\" y=\"0\" width=\"{F(CellWidth)}\" height=\"{F(plan.Curve)}\" fill=\"{colour.Main}\"/>");
                svg.Append(CultureInfo.InvariantCulture, $"<rect x=\"0\" y=\"{F(plan.Curve)}\" width=\"{F(CellWidth)}\" height=\"1\" fill=\"{colour.Line}\"/>");
                svg.Append(CultureInfo.InvariantCulture, $"<rect x=\"0\" y=\"{F(bottom - plan.Strip)}\" width=\"{F(CellWidth)}\" height=\"{F(CellHeight - (bottom - plan.Strip))}\" fill=\"{colour.Main}\"/>");
                break;
        }

        // The cut line is drawn last, over the colour that runs past it.
        svg.Append(CultureInfo.InvariantCulture, $"<rect x=\"{F(Bleed)}\" y=\"{F(Bleed)}\" width=\"{F(CardWidth)}\" height=\"{F(CardHeight)}\" rx=\"3.2\" fill=\"none\" stroke=\"{PrintTheme.IdCards.CutLine}\" stroke-width=\"0.15\"/>");
        svg.Append("</svg>");
        return svg.ToString();
    }
}
