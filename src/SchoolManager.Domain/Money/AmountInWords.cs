namespace SchoolManager.Domain.Amounts;

/// <summary>RULE-23: "Rupees Two Lakh Sixteen Thousand Four Hundred Only", for receipts.</summary>
public static class AmountInWords
{
    private const long Crore = 1_00_00_000;
    private const long Lakh = 1_00_000;
    private const long Thousand = 1_000;
    private const long Hundred = 100;

    private static readonly string[] BelowTwenty =
    [
        "Zero", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine", "Ten",
        "Eleven", "Twelve", "Thirteen", "Fourteen", "Fifteen", "Sixteen", "Seventeen", "Eighteen", "Nineteen",
    ];

    private static readonly string[] Tens =
    [
        "", "", "Twenty", "Thirty", "Forty", "Fifty", "Sixty", "Seventy", "Eighty", "Ninety",
    ];

    public static string For(Money amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount.Paise, nameof(amount));

        var words = new List<string> { "Rupees" };
        Add(words, amount.Paise / Money.PaisePerRupee);

        var paise = amount.Paise % Money.PaisePerRupee;

        if (paise != 0)
        {
            words.Add("and");
            Add(words, paise);
            words.Add(paise == 1 ? "Paisa" : "Paise");
        }

        words.Add("Only");
        return string.Join(' ', words);
    }

    private static void Add(List<string> words, long number)
    {
        if (number == 0)
        {
            words.Add(BelowTwenty[0]);
            return;
        }

        // Above 99 crore the number of crores is itself written out, as in "One Hundred Crore".
        foreach (var (size, name) in new[] { (Crore, "Crore"), (Lakh, "Lakh"), (Thousand, "Thousand"), (Hundred, "Hundred") })
        {
            if (number >= size)
            {
                Add(words, number / size);
                words.Add(name);
                number %= size;
            }
        }

        if (number >= 20)
        {
            words.Add(Tens[number / 10]);
            number %= 10;
        }

        if (number > 0)
        {
            words.Add(BelowTwenty[number]);
        }
    }
}
