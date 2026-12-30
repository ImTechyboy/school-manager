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
internal sealed class IdCardDesign(IdCardSheet sheet, bool practice, bool cutLine = true)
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

    /// <summary>True if every line of this student fits at 6 pt or more in the chosen style, and the photo keeps its least size. If not, the list "Check these before printing" names the student.</summary>
    internal bool Fits(IdCardStudent student) => (_look.Style switch
    {
        IdCardStyle.Round => PlanRound(student),
        IdCardStyle.Stripe => PlanStripe(student),
        _ => PlanBand(student),
    }).Fits;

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
            layers.PrimaryLayer().Svg(Background(style, colour, plan, face.Photo, cutLine));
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
        var admission = Admission(student, Width - LabelWidth);
        var classText = ClassText(student, Width);
        var strip = StripFit(student, true, Width);
        var rows = 2 * Row + parent.Height + address.Height;
        var chipHeight = 4.2f;
        var below = 1.1f + name.Height + 0.5f + chipHeight + 1.2f + rows + 0.9f + StripHeight;
        var top = HeaderBottom + 1f + 1.4f;
        var room = Bleed + CardHeight - below - top;
        if (room < PhotoLeast)
        {
            // BUG-547: the name gives way first, so that the lines below it end above the strip.
            var squeezed = NameOf(student, Width, name.Height + room - PhotoLeast);
            room += name.Height - squeezed.Height;
            name = squeezed;
        }

        var photo = Math.Clamp(room, PhotoLeast, 25f);
        var plan = new Plan(photo, photo * 0.75f, HeaderBottom, StripHeight, 0)
        {
            Fits = room >= PhotoLeast - 0.05f && name.Fits && parent.Fits && address.Fits && admission.Fits && classText.Fits && strip.Fits,
        };

        plan.Draw = (layers, face, colour) =>
        {
            var y = top;
            Header(layers, Left, Bleed + KeepOut + 1.6f, Width, colour, 2, false);
            Place(layers, Bleed + (CardWidth - plan.PhotoWidth) / 2, y, plan.PhotoWidth, photo, box => PhotoBox(box, face, colour, plan.PhotoWidth, photo));
            y += photo + 1.1f;
            Place(layers, Left, y, Width, name.Height, box => NameText(box, face.Student, name, true));
            y += name.Height + 0.5f;
            Place(layers, Bleed, y, CardWidth, chipHeight, box => Chip(box, classText, colour));
            y += chipHeight + 1.2f;
            Details(layers, Left, y, Width, face.Student, admission, parent, address, true);
            Place(layers, Left, Bleed + CardHeight - StripHeight, Width, StripHeight, box => StripText(box, strip, colour, true));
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
        var admission = Admission(student, Width - LabelWidth);
        var classText = ClassText(student, Width);
        var footer = FooterFit(student, Width);
        var rows = 2 * Row + parent.Height + address.Height;
        var chipHeight = 4.2f;
        const float CircleTop = Bleed + 22.5f;
        var below = 1.2f + 1.2f + name.Height + 0.5f + chipHeight + 1.2f + rows + 1f + FooterHeight;
        var room = Bleed + CardHeight - below - CircleTop;
        if (room < RoundLeast)
        {
            // BUG-547: the name gives way first, so that the lines below it end above the strip.
            var squeezed = NameOf(student, Width, name.Height + room - RoundLeast);
            room += name.Height - squeezed.Height;
            name = squeezed;
        }

        var diameter = Math.Clamp(room, RoundLeast, 21.6f);
        var plan = new Plan(diameter, diameter, Bleed + 22.5f + diameter / 2, FooterHeight, diameter)
        {
            Fits = room >= RoundLeast - 0.05f && name.Fits && parent.Fits && address.Fits && admission.Fits && classText.Fits && footer.Fits,
        };

        plan.Draw = (layers, face, colour) =>
        {
            Header(layers, Left, Bleed + KeepOut, Width, colour, 2, false);
            Place(layers, Bleed + (CardWidth - diameter) / 2, CircleTop, diameter, diameter, box => RoundPhoto(box, face));

            var y = CircleTop + diameter + 1.2f + 1.2f;
            Place(layers, Left, y, Width, name.Height, box => NameText(box, face.Student, name, true));
            y += name.Height + 0.5f;
            Place(layers, Bleed, y, CardWidth, chipHeight, box => Chip(box, classText, colour));
            y += chipHeight + 1.2f;
            Details(layers, Left, y, Width, face.Student, admission, parent, address, true);
            Place(layers, Left, Bleed + CardHeight - FooterHeight, Width, FooterHeight, box => Footer(box, footer, colour));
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
        var strip = StripFit(student, false, Width);
        const float Top = Bleed + KeepOut + 1.6f + 10.6f;
        var photoWidth = 0.75f * 26.5f;
        var besideWidth = Bleed + CardWidth - Safe - (Left + photoWidth + 2.5f);
        var admission = Beside(student.AdmissionNo, besideWidth);
        var rows = Row + parent.Height + address.Height;
        var chipHeight = 4.2f;
        var below = 1.1f + name.Height + 0.5f + chipHeight + 1.2f + rows + 0.9f + stripHeight;
        var room = Bleed + CardHeight - below - Top;
        if (room < PhotoLeast)
        {
            // BUG-547: the name gives way first, so that the lines below it end above the strip.
            var squeezed = NameOf(student, Width, name.Height + room - PhotoLeast);
            room += name.Height - squeezed.Height;
            name = squeezed;
        }

        var photo = Math.Clamp(room, PhotoLeast, 26.5f);
        var plan = new Plan(photo, photo * 0.75f, 0, stripHeight, 0)
        {
            Fits = room >= PhotoLeast - 0.05f && name.Fits && parent.Fits && address.Fits && admission.Fits && classText.Fits && strip.Fits,
        };

        plan.Draw = (layers, face, colour) =>
        {
            Header(layers, Left, Bleed + KeepOut + 1.6f, Width, colour, 3, true);
            Place(layers, Left, Top, plan.PhotoWidth, photo, box => PhotoBox(box, face, colour, plan.PhotoWidth, photo));

            var besideX = Left + plan.PhotoWidth + 2.5f;
            Place(layers, besideX, Top + 1f, Bleed + CardWidth - Safe - besideX, photo, box => box.Column(beside =>
            {
                Pair(beside, "Adm. no.", admission);
                beside.Item().Height(2, Unit.Millimetre);
                Pair(beside, "Session", Beside(sheet.Year, Bleed + CardWidth - Safe - besideX));
            }));

            var y = Top + photo + 1.1f;
            Place(layers, Left, y, Width, name.Height, box => NameText(box, face.Student, name, false));
            y += name.Height + 0.5f;
            Place(layers, Left, y, Width, chipHeight, box => box.AlignLeft().Element(chip => Chip(chip, classText, colour)));
            y += chipHeight + 1.2f;
            Details(layers, Left, y, Width, face.Student, admission, parent, address, false, skipAdmission: true);

            if (stripHeight > 3.4f)
            {
                Place(layers, Left, Bleed + CardHeight - stripHeight, Width, stripHeight, box => StripText(box, strip, colour, false));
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

    /// <summary>The school's logo and name below the lanyard hole, on as few lines as will do (at most <paramref name="maxLines"/>).</summary>
    private void Header(LayersDescriptor layers, float x, float y, float width, CardColour colour, int maxLines, bool onWhite)
    {
        var text = onWhite ? PrintTheme.IdCards.Text : colour.DarkText ? PrintTheme.IdCards.DarkHeaderText : PrintTheme.Paper;
        var logo = _logo is null ? 0f : 8.4f;
        var nameWidth = width - logo - (_logo is null ? 0 : 1.6f);
        var (shown, size, lines) = SchoolName(sheet.School.Name, nameWidth, maxLines);

        Place(layers, x, y, width, 9.2f, box => box.Row(row =>
        {
            if (_logo is not null)
            {
                row.ConstantItem(logo, Unit.Millimetre).Height(8.4f, Unit.Millimetre).Image(_logo).FitArea();
                row.ConstantItem(1.6f, Unit.Millimetre);
            }

            // With no logo the name is centred in the band (the third style, on white beside the stripe, keeps it at the left).
            var words = row.RelativeItem().AlignMiddle().Text(shown).FontFamily(PrintFonts.Card, PrintFonts.Hindi).FontSize(size).Bold().FontColor(text).LineHeight(1.05f).ClampLines(lines);

            if (_logo is null && !onWhite)
            {
                words.AlignCenter();
            }
        }));
    }

    // The school name at the largest size from 7.5 pt down to 6 pt, on the fewest lines, at most the number the style allows.
    // A name too long even then ends in dots, because it is the same on every card and the school can shorten it.
    private static (string Text, float Size, int Lines) SchoolName(string name, float width, int maxLines)
    {
        foreach (var size in new[] { 7.5f, 6.5f, 6f })
        {
            for (var lines = 1; lines <= maxLines; lines++)
            {
                var broken = Balanced(name, size, width, lines);

                if (broken.Split('\n').Length <= lines && broken.Split('\n').All(line => IdCardMeasure.WidthMm(line, size, true) <= width))
                {
                    return (broken, size, lines);
                }
            }
        }

        // The last step: one more line at 6 pt (the header has the room for three lines of that size), as on the third style.
        var last = Math.Min(maxLines + 1, 3);
        var three = Balanced(name, 6f, width, last);

        if (three.Split('\n').Length <= last && three.Split('\n').All(line => IdCardMeasure.WidthMm(line, 6f, true) <= width))
        {
            return (three, 6f, last);
        }

        // Too long even then: it ends in dots, with all its words in the order they have.
        return (name, 6f, last);
    }

    // The photo fills its 3:4 frame, cut from the centre and not stretched (see PhotoFrame); with none, or one that cannot be drawn, the frame says Photo.
    private static void PhotoBox(IContainer box, IdCardFace face, CardColour colour, float width, float height)
    {
        if (PhotoFrame.Svg(face.Photo, width, height, colour.Main, 0.3f, colour.Tint) is { } svg)
        {
            box.Svg(svg);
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
                .LineHeight(1.1f).ClampLines(name.Lines);

            if (centre)
            {
                heading.AlignCenter();
            }

            if (sheet.Hindi && !string.IsNullOrWhiteSpace(student.NameHindi))
            {
                var hindi = lines.Item().Text(student.NameHindi).FontFamily(PrintFonts.Card, PrintFonts.Hindi).FontSize(name.Second).FontColor(PrintTheme.IdCards.Text).ClampLines(1);

                if (centre)
                {
                    hindi.AlignCenter();
                }
            }
        });
    }

    private static void Chip(IContainer box, TextFit text, CardColour colour) => box.AlignCenter().AlignMiddle().Element(chip => chip
        .Background(colour.Tint).CornerRadius(1.2f, Unit.Millimetre).PaddingHorizontal(2.4f, Unit.Millimetre).PaddingVertical(0.5f, Unit.Millimetre)
        .Text(text.Text).FontFamily(PrintFonts.Card, PrintFonts.Hindi).FontSize(text.Size).SemiBold()
        .FontColor(colour.DarkText ? colour.Line : colour.Main).ClampLines(1));

    private void Details(
        LayersDescriptor layers, float x, float y, float width, IdCardStudent student, TextFit admission, TextFit parent, TextFit address, bool labelled,
        bool skipAdmission = false)
    {
        var rows = new List<(string Label, TextFit Text, float Height)>();

        if (!skipAdmission)
        {
            rows.Add(("Adm. no.", admission, Row));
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
                        .FontColor(PrintTheme.IdCards.Text).LineHeight(1.05f).ClampLines(text.Lines);
                });
            }

            if (!labelled && address.Text.Length > 0)
            {
                column.Item().Height(address.Height, Unit.Millimetre).Text(address.Text).FontFamily(PrintFonts.Card, PrintFonts.Hindi)
                    .FontSize(address.Size).SemiBold().FontColor(PrintTheme.IdCards.Text).ClampLines(1);
            }
        }));
    }

    private static void Pair(ColumnDescriptor column, string label, TextFit value)
    {
        column.Item().Text(label).FontFamily(PrintFonts.Card).FontSize(6).FontColor(PrintTheme.IdCards.Label);
        column.Item().Text(value.Text).FontFamily(PrintFonts.Card).FontSize(value.Size).SemiBold().FontColor(PrintTheme.IdCards.Text).ClampLines(1);
    }

    private static void StripText(IContainer box, TextFit words, CardColour colour, bool centre)
    {
        var text = colour.DarkText ? PrintTheme.IdCards.DarkHeaderText : PrintTheme.Paper;
        var line = centre ? box.AlignMiddle().AlignCenter() : box.AlignMiddle();
        var made = line.Text(words.Text).FontFamily(PrintFonts.Card, PrintFonts.Hindi).FontSize(words.Size).Bold().LetterSpacing(0.06f).FontColor(text).LineHeight(1.05f)
            .ClampLines(words.Lines);

        if (centre)
        {
            made.AlignCenter();
        }
    }

    private void Footer(IContainer box, FooterWords words, CardColour colour)
    {
        var text = colour.DarkText ? PrintTheme.IdCards.DarkHeaderText : PrintTheme.Paper;

        box.AlignMiddle().Row(row =>
        {
            row.RelativeItem().AlignMiddle().Text(words.Left).FontFamily(PrintFonts.Card).FontSize(words.Size).Bold().LetterSpacing(0.04f).FontColor(text)
                .LineHeight(1.05f).ClampLines(words.LeftLines);

            if (words.Right.Length > 0)
            {
                row.ConstantItem(0.4f, Unit.Millimetre).Height(4, Unit.Millimetre).Background(text);
                row.ConstantItem(2, Unit.Millimetre);
                row.AutoItem().AlignMiddle().Text(words.Right).FontFamily(PrintFonts.Card).FontSize(words.Size).Bold().FontColor(text);
            }
        });
    }

    private sealed record FooterWords(string Left, int LeftLines, string Right, float Size, bool Fits);

    // The width of the words of a strip, with the space between the letters that the strip puts in.
    private static float Spaced(string text, float size, float spacing) =>
        IdCardMeasure.WidthMm(text, size, true) + text.Length * spacing * size * 0.3528f;

    // The strip: the house in words, the session year and PRACTICE. The year goes first if the words are too wide, then the size
    // falls to 6 pt, then the house takes two lines. PRACTICE always stays (BUG-562).
    private TextFit StripFit(IdCardStudent student, bool withYear, float width)
    {
        var house = HouseWords(student);

        string Join(bool year)
        {
            var parts = new List<string>();

            if (house is not null)
            {
                parts.Add(house);
            }

            if (year && withYear)
            {
                parts.Add(house is null ? $"SESSION {sheet.Year}" : sheet.Year);
            }

            if (practice)
            {
                parts.Add(PrintTheme.Practice);
            }

            return string.Join(" · ", parts);
        }

        var full = Join(true);
        var noYear = house is null ? full : Join(false);

        foreach (var (text, size) in new[] { (full, 7f), (noYear, 7f), (noYear, 6.5f), (noYear, 6f) })
        {
            if (Spaced(text, size, 0.06f) <= width)
            {
                return new(text, size, 3.2f, 1);
            }
        }

        // Two lines at 6 pt: the house, then PRACTICE.
        // PRACTICE stands first, so that a long house name can never push it out of the strip (BUG-562).
        var two = Balanced(practice && house is not null ? PrintTheme.Practice + " · " + house : noYear, 6f, width, 2);
        var fits = two.Split('\n').All(line => Spaced(line, 6f, 0.06f) <= width) && two.Split('\n').Length <= 2;

        return new(two, 6f, 5.4f, 2, fits);
    }

    // The foot of the round style: the house (or the school's phone) on the left, the year and PRACTICE on the right.
    private FooterWords FooterFit(IdCardStudent student, float width)
    {
        var left = HouseWords(student) ?? (sheet.School.Phone.Length > 0 ? $"Phone {sheet.School.Phone}" : string.Empty);
        var both = practice ? $"{sheet.Year} · {PrintTheme.Practice}" : sheet.Year;
        var short_ = practice ? PrintTheme.Practice : string.Empty;

        foreach (var (right, size) in new[] { (both, 7f), (short_, 7f), (short_, 6.5f), (short_, 6f) })
        {
            var room = width - (right.Length > 0 ? Spaced(right, size, 0) + 2.4f : 0f);

            if (Spaced(left, size, 0.04f) <= room)
            {
                return new(left, 1, right, size, true);
            }
        }

        var room2 = width - (short_.Length > 0 ? Spaced(short_, 6f, 0) + 2.4f : 0f);
        var broken = Balanced(left, 6f, room2, 2);

        return new(broken, 2, short_, 6f, broken.Split('\n').Length <= 2 && broken.Split('\n').All(line => Spaced(line, 6f, 0.04f) <= room2));
    }

    // ---- Fitting long texts ---------------------------------------------------------------------------------

    private sealed record TextFit(string Text, float Size, float Height, int Lines, bool Fits = true, float Second = 7.5f);

    private static TextFit Fit(string text, float size, int lines) => new(text, size, lines * size * 0.4234f + (lines == 1 ? 0.3f : 0f), lines);

    // The Hindi name, when the school prints it, is one more line under the name.
    // "least" is the most height the name and its Hindi line may take, or null for no limit (BUG-547).
    private TextFit NameOf(IdCardStudent student, float width, float? most = null)
    {
        var hindi = sheet.Hindi && !string.IsNullOrWhiteSpace(student.NameHindi);
        var name = Name(student, width, most is { } limit ? limit - (hindi ? 3.3f : 0f) : null);

        if (!hindi)
        {
            return name;
        }

        // The Hindi name is one line under the name, from 7.5 pt down to 6 pt like the other lines (BUG-564).
        var size = IdCardMeasure.OneLine(student.NameHindi!, width, false, 7.5f, 7f, 6.5f, 6f);

        return name with { Height = name.Height + 3.3f, Second = size, Fits = name.Fits && IdCardMeasure.WidthMm(student.NameHindi!, size, false) <= width };
    }

    private static float NameHeight(int lines, float size) => lines == 1 ? 5.4f : lines * size * 0.4234f * 1.1f + 0.4f;

    /// <summary>
    /// 12 pt on one line, else balanced on two lines from 12 pt down to 6 pt, else on three lines. Never cut without dots.
    /// With a limit (<paramref name="most"/>, in millimetres), the largest size that stays within it is taken, so that the lines
    /// below the name never run into the strip at the foot (BUG-547). If nothing fits the limit, the smallest height is taken.
    /// </summary>
    private static TextFit Name(IdCardStudent student, float width, float? most = null)
    {
        var text = student.Name;

        if (IdCardMeasure.WidthMm(text, 12, true) <= width)
        {
            return new(text, 12, NameHeight(1, 12), 1);
        }

        TextFit? smallest = null;

        foreach (var (lines, sizes) in new[] { (2, new[] { 12f, 11f, 10f, 9f, 8f, 7.5f, 7f, 6.5f, 6f }), (3, new[] { 7.5f, 7f, 6.5f, 6f }) })
        {
            foreach (var size in sizes)
            {
                var balanced = Balanced(text, size, width, lines);
                var parts = balanced.Split('\n');

                if (parts.Length <= lines && parts.All(line => IdCardMeasure.WidthMm(line, size, true) <= width))
                {
                    var fit = new TextFit(balanced, size, NameHeight(parts.Length, size), parts.Length);

                    if (most is not { } limit || fit.Height <= limit)
                    {
                        return fit;
                    }

                    if (smallest is null || fit.Height < smallest.Height)
                    {
                        smallest = fit;
                    }
                }
            }
        }

        return smallest ?? new(Balanced(text, 6f, width, 3), 6f, NameHeight(3, 6f), 3, false);
    }

    /// <summary>The parent on one line, from 7.5 pt down to 6 pt, else on two lines the same way. If even that is too long, it ends in dots.</summary>
    private static TextFit Parent(IdCardStudent student, float width)
    {
        var text = student.Parent ?? string.Empty;

        foreach (var size in new[] { 7.5f, 6.5f, 6f })
        {
            if (IdCardMeasure.WidthMm(text, size, true) <= width)
            {
                return new(text, size, Row, 1);
            }
        }

        foreach (var size in new[] { 7.5f, 6.5f, 6f })
        {
            if (IdCardMeasure.Lines(text, size, width, true) <= 2)
            {
                return new(text, size, Row + 3.2f, 2);
            }
        }

        return new(text, 6f, Row + 3.2f, 2, false);
    }

    private static TextFit Address(IdCardStudent student, float width)
    {
        var text = student.Address ?? string.Empty;

        if (text.Length == 0)
        {
            return new(text, 7.5f, 0, 0);
        }

        var size = IdCardMeasure.OneLine(text, width, true, 7.5f, 7f, 6.5f, 6f);

        return new(text, size, Row, 1, IdCardMeasure.WidthMm(text, size, true) <= width);
    }

    /// <summary>The admission number has its own row in two styles, and the width beside the photo in the third.</summary>
    private static TextFit Admission(IdCardStudent student, float width) => Beside(student.AdmissionNo, width);

    private static TextFit Beside(string text, float width)
    {
        var size = IdCardMeasure.OneLine(text, width, true, 7.5f, 7f, 6.5f, 6f);

        return new(text, size, Row, 1, IdCardMeasure.WidthMm(text, size, true) <= width);
    }

    /// <summary>The address on the stripe style has the whole width and no label.</summary>
    private static TextFit AddressFull(IdCardStudent student, float width) => Address(student, width);

    private static TextFit ClassText(IdCardStudent student, float width)
    {
        var text = student.ClassName;
        var size = IdCardMeasure.OneLine(text, width - 5f, true, 7.5f, 7f, 6.5f, 6f);

        return new(text, size, 4.2f, 1, IdCardMeasure.WidthMm(text, size, true) <= width - 5f);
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

        /// <summary>False if a line of this student does not fit at 6 pt in this style, so that it is shortened with dots on the card (DEC-125).</summary>
        public bool Fits { get; set; } = true;

        public Action<LayersDescriptor, IdCardFace, CardColour> Draw { get; set; } = (_, _, _) => { };
    }

    private static string F(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private static string Background(IdCardStyle style, CardColour colour, Plan plan, byte[]? photo, bool cutLine)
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

        // The cut line is drawn last, over the colour that runs past it. Files for a printer have none: the printer cuts along the marks.
        if (cutLine)
        {
            svg.Append(CultureInfo.InvariantCulture, $"<rect x=\"{F(Bleed)}\" y=\"{F(Bleed)}\" width=\"{F(CardWidth)}\" height=\"{F(CardHeight)}\" rx=\"3.2\" fill=\"none\" stroke=\"{PrintTheme.IdCards.CutLine}\" stroke-width=\"0.15\"/>");
        }
        svg.Append("</svg>");
        return svg.ToString();
    }
}
