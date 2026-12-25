using System.Globalization;

namespace SchoolManager.Desktop.Screens.UI41_Backup;

internal static class FileSize
{
    /// <summary>12.4 MB. The same on every PC, whatever its Windows region is.</summary>
    public static string Text(long bytes)
    {
        var (unit, name) = bytes switch
        {
            >= 1L << 30 => (1L << 30, "GB"),
            >= 1L << 20 => (1L << 20, "MB"),
            _ => (1L << 10, "KB"),
        };

        return string.Create(CultureInfo.InvariantCulture, $"{(double)bytes / unit:0.#} {name}");
    }
}
