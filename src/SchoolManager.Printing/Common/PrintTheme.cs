namespace SchoolManager.Printing.Common;

/// <summary>
/// Every print colour (DEC-13). Printed pages are black on white and never follow Light or Dark,
/// and colour is never needed to understand a page (UI_GUIDE.md section 10).
/// </summary>
public static class PrintTheme
{
    public const string Ink = "#000000";

    public const string Paper = "#FFFFFF";
}
