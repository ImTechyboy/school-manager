using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SchoolManager.Application.Security;

/// <summary>
/// Passwords, PINs and the reset code, kept only as salted PBKDF2-SHA256 hashes (ARCHITECTURE.md
/// section 7). The stored text is <c>pbkdf2-sha256$rounds$salt$hash</c>.
/// </summary>
public static class PasswordHasher
{
    public const int Rounds = 600_000;

    private const string Name = "pbkdf2-sha256";
    private const int SaltLength = 16;
    private const int HashLength = 32;

    // Checked when there is no such user, so that the answer takes as long as a wrong password.
    private static readonly Lazy<string> Nobody = new(() => Hash(Convert.ToHexString(Random(HashLength))));

    public static string Hash(string secret)
    {
        ArgumentException.ThrowIfNullOrEmpty(secret);
        var salt = Random(SaltLength);

        return string.Join('$', Name, Rounds.ToString(CultureInfo.InvariantCulture),
            Convert.ToBase64String(salt), Convert.ToBase64String(Derive(secret, salt, Rounds, HashLength)));
    }

    /// <summary>False for a wrong secret, and for stored text that is not one of these hashes.</summary>
    public static bool Matches(string? secret, string? stored)
    {
        var parts = (stored ?? Nobody.Value).Split('$');

        if (parts is not [Name, var count, var saltText, var hashText]
            || !int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out var rounds)
            || rounds is < 1 or > 10 * Rounds)
        {
            return false;
        }

        try
        {
            var expected = Convert.FromBase64String(hashText);
            var actual = Derive(secret ?? "", Convert.FromBase64String(saltText), rounds, HashLength);

            return CryptographicOperations.FixedTimeEquals(actual, expected) && stored is not null;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static byte[] Random(int length) => RandomNumberGenerator.GetBytes(length);

    private static byte[] Derive(string secret, byte[] salt, int rounds, int length) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(secret), salt, rounds, HashAlgorithmName.SHA256, length);
}
