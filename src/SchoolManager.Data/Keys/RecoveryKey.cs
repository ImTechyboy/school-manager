using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SchoolManager.Data.Keys;

/// <summary>The printed code that opens the school's data when the password is lost (RULE-41).</summary>
public sealed class RecoveryKey
{
    // No I, L, O or U, so a printed code is hard to misread.
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    private const int RandomLength = 20;
    private const int CharacterCount = 32;
    private const int GroupSize = 4;

    private RecoveryKey(string characters) => Characters = characters;

    /// <summary>The 32 characters without dashes. This is what locks the stored copy.</summary>
    internal string Characters { get; }

    /// <summary>Eight groups of four, ready to print.</summary>
    public string PrintedForm => string.Join('-', Characters.Chunk(GroupSize).Select(group => new string(group)));

    public static RecoveryKey Create()
    {
        Span<byte> random = stackalloc byte[RandomLength];
        RandomNumberGenerator.Fill(random);

        // 20 bytes are 160 bits, which is exactly 32 characters of 5 bits.
        var characters = new StringBuilder(CharacterCount);
        var buffer = 0;
        var bits = 0;

        foreach (var value in random)
        {
            buffer = ((buffer << 8) | value) & 0x1FFF;
            bits += 8;

            while (bits >= 5)
            {
                bits -= 5;
                characters.Append(Alphabet[(buffer >> bits) & 31]);
            }
        }

        CryptographicOperations.ZeroMemory(random);
        return new RecoveryKey(characters.ToString());
    }

    /// <summary>Reads a typed code. Returns null if it cannot be a Recovery Key.</summary>
    public static RecoveryKey? Parse(string? typed)
    {
        var characters = new StringBuilder(CharacterCount);

        foreach (var letter in typed ?? string.Empty)
        {
            // Word and email programs turn hyphens into longer dashes, so every dash is skipped.
            if (char.IsWhiteSpace(letter) || char.GetUnicodeCategory(letter) == UnicodeCategory.DashPunctuation)
            {
                continue;
            }

            var read = char.ToUpperInvariant(letter) switch
            {
                'O' => '0',
                'I' or 'L' => '1',
                var other => other,
            };

            if (!Alphabet.Contains(read, StringComparison.Ordinal) || characters.Length == CharacterCount)
            {
                return null;
            }

            characters.Append(read);
        }

        return characters.Length == CharacterCount ? new RecoveryKey(characters.ToString()) : null;
    }

    /// <summary>Gives nothing, so the code cannot reach a log by accident.</summary>
    public override string ToString() => string.Empty;
}
