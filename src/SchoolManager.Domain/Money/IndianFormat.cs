using System.Globalization;
using System.Text;

namespace SchoolManager.Domain.Amounts;

/// <summary>
/// The one way money, dates and times are written and money is read (RULE-23). It does not use
/// the PC's regional settings, so every PC shows the same thing.
/// </summary>
public static class IndianFormat
{
    public const string WholeRupeesMessage = "Enter whole rupees only, like 4000.";

    private const char RupeeSign = '₹';

    /// <summary>₹2,16,400, with paise only when there are some: ₹10.50.</summary>
    public static string Rupees(Money amount)
    {
        // Int128 so that the smallest long can also lose its minus sign.
        var paise = Int128.Abs(amount.Paise);
        var whole = (paise / Money.PaisePerRupee).ToString(CultureInfo.InvariantCulture);
        var rest = (int)(paise % Money.PaisePerRupee);

        var text = new StringBuilder();

        if (amount.Paise < 0)
        {
            text.Append('-');
        }

        text.Append(RupeeSign);
        AppendGrouped(text, whole);

        if (rest != 0)
        {
            text.Append('.').Append(rest.ToString("00", CultureInfo.InvariantCulture));
        }

        return text.ToString();
    }

    /// <summary>
    /// Reads a whole-rupee box: digits and commas, with an optional ₹ in front. Returns false for
    /// anything else, and the screen then shows <see cref="WholeRupeesMessage"/>.
    /// </summary>
    public static bool TryReadRupees(string? text, out Money amount)
    {
        amount = Money.Zero;
        var rest = text.AsSpan().Trim();

        if (rest.StartsWith(RupeeSign))
        {
            rest = rest[1..].TrimStart();
        }

        if (rest.IsEmpty || !char.IsAsciiDigit(rest[0]) || !char.IsAsciiDigit(rest[^1]))
        {
            return false;
        }

        long rupees = 0;

        foreach (var c in rest)
        {
            if (c == ',')
            {
                continue;
            }

            // Only 0 to 9. Hindi digits are refused.
            if (!char.IsAsciiDigit(c) || rupees > ((long.MaxValue / Money.PaisePerRupee) - (c - '0')) / 10)
            {
                return false;
            }

            rupees = (rupees * 10) + (c - '0');
        }

        amount = Money.FromRupees(rupees);
        return true;
    }

    /// <summary>24 Dec 2026.</summary>
    public static string Date(DateOnly date) => date.ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>1:05 PM.</summary>
    public static string Time(TimeOnly time) => time.ToString("h:mm tt", CultureInfo.InvariantCulture);

    // The last three digits are one group, and every two digits before them are another.
    private static void AppendGrouped(StringBuilder text, string digits)
    {
        for (var i = 0; i < digits.Length; i++)
        {
            var left = digits.Length - i;

            if (i > 0 && (left == 3 || (left > 3 && left % 2 == 1)))
            {
                text.Append(',');
            }

            text.Append(digits[i]);
        }
    }
}
