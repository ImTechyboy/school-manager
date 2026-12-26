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
}
