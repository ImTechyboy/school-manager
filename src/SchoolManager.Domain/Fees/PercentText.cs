using System.Globalization;

namespace SchoolManager.Domain.Fees;

/// <summary>
/// Reads and writes a percentage as basis points: 100 of them are 1 percent, so "12.5" is 1250.
/// It never goes through a fraction number.
/// </summary>
public static class PercentText
{
    public const int Whole = 10_000;

    private const int PerPercent = 100;

    /// <summary>0 to 100, with at most two digits after the point. An empty box is 0.</summary>
    public static bool TryRead(string? text, out int basisPoints)
    {
        basisPoints = 0;
        var typed = (text ?? string.Empty).Trim();

        if (typed.EndsWith('%'))
        {
            typed = typed[..^1].TrimEnd();

            if (typed.Length == 0)
            {
                return false;
            }
        }

        if (typed.Length == 0)
        {
            return true;
        }

        var parts = typed.Split('.');

        if (parts.Length > 2
            || !parts.All(part => part.Length > 0 && part.All(char.IsAsciiDigit))
            || parts[0].Length > 3
            || (parts.Length == 2 && parts[1].Length > 2))
        {
            return false;
        }

        var hundredths = parts.Length == 2
            ? int.Parse(parts[1].PadRight(2, '0'), NumberStyles.None, CultureInfo.InvariantCulture)
            : 0;
        var read = (int.Parse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture) * PerPercent) + hundredths;

        if (read > Whole)
        {
            return false;
        }

        basisPoints = read;
        return true;
    }

    /// <summary>"18", "12.5" or "0".</summary>
    public static string Write(int basisPoints)
    {
        var whole = (basisPoints / PerPercent).ToString(CultureInfo.InvariantCulture);
        var rest = (basisPoints % PerPercent).ToString("00", CultureInfo.InvariantCulture).TrimEnd('0');

        return rest.Length == 0 ? whole : $"{whole}.{rest}";
    }
}
