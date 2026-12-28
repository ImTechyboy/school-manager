namespace SchoolManager.Printing.Common;

/// <summary>
/// Every print colour (DEC-13). Printed pages are black on white and never follow Light or Dark,
/// and colour is never needed to understand a page (UI_GUIDE.md section 10).
/// </summary>
public static class PrintTheme
{
    /// <summary>On every print made in Practice mode (RULE-43).</summary>
    public const string Practice = "PRACTICE";

    public const string Ink = "#000000";

    public const string Paper = "#FFFFFF";

    /// <summary>Only for the word CANCELLED behind an A4 receipt. Any lighter, and the picture tests would not see it.</summary>
    public const string Stamp = "#999999";

    /// <summary>The colours of an ID card (DEC-125, docs/approved/task-088/design-spec.md). Each is a main colour, a tint and a dark or accent line.</summary>
    public static class IdCards
    {
        /// <summary>Text on the cards, and the grey of the small labels.</summary>
        public const string Text = "#181C24";

        public const string Label = "#60666F";

        /// <summary>The hairline that shows where to cut.</summary>
        public const string CutLine = "#B8BEC8";

        /// <summary>The hairline cut marks in the margin of the sheets for an outside printer.</summary>
        public const string Mark = "#000000";

        /// <summary>Text on a yellow or orange header.</summary>
        public const string DarkHeaderText = "#1C1E26";

        /// <summary>The 10 school colours, number 1 to 10.</summary>
        public static readonly IReadOnlyList<CardColour> School =
        [
            new("#163268", "#E5EBF7", "#E2A820", false),
            new("#781A2E", "#F9E9EB", "#D6A028", false),
            new("#125836", "#E2F1E8", "#E88A18", false),
            new("#085C6A", "#DEF0F3", "#EC6A54", false),
            new("#502A80", "#EDE7F7", "#F0B01E", false),
            new("#B44A0C", "#FDEEE0", "#1A2C5C", false),
            new("#1C54B8", "#E4EDFC", "#F0821E", false),
            new("#AC1A28", "#FBE8EA", "#182C5C", false),
            new("#2C303A", "#ECEEF2", "#DEA824", false),
            new("#8E1C5C", "#F9E8F2", "#EC961C", false),
        ];

        /// <summary>The 6 house colours: Red, Green, Blue, Yellow, Orange, Purple. Yellow and orange take dark text.</summary>
        public static readonly IReadOnlyList<CardColour> House =
        [
            new("#C81E22", "#FDE8E8", "#780E14", false),
            new("#188C42", "#E2F5E8", "#0A5426", false),
            new("#1E5CCD", "#E4EEFC", "#0E3480", false),
            new("#FAC818", "#FFF7D6", "#785800", true),
            new("#F48018", "#FEEFE0", "#8C3C00", true),
            new("#7434AA", "#F0E8FA", "#42186C", false),
        ];
    }
}

/// <summary>One colour of an ID card: the main colour, its tint, the line under the header, and whether the header takes dark text.</summary>
public sealed record CardColour(string Main, string Tint, string Line, bool DarkText);
