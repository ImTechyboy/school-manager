namespace SchoolManager.Printing.Tests;

/// <summary>
/// The tests that use the real Windows printer take turns. When the first jobs on a fresh PC came
/// at the same time, "Microsoft Print to PDF" sometimes left one of the files empty for good.
/// </summary>
internal static class WindowsPrinter
{
    public const string Name = "Windows printer";
}
