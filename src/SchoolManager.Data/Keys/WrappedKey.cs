using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using SchoolManager.Data.Connection;

namespace SchoolManager.Data.Keys;

/// <summary>
/// A copy of the data key locked with a password or a Recovery Key: PBKDF2-SHA256, then
/// AES-256-GCM. It is kept as JSON.
/// </summary>
public sealed class WrappedKey
{
    public const int CurrentVersion = 1;
    public const int Rounds = 600_000;

    private const int SaltLength = 16;
    private const int NonceLength = 12;
    private const int TagLength = 16;

    private readonly byte[] _salt;
    private readonly byte[] _nonce;
    private readonly byte[] _tag;
    private readonly byte[] _result;

    private WrappedKey(byte[] salt, byte[] nonce, byte[] tag, byte[] result)
    {
        _salt = salt;
        _nonce = nonce;
        _tag = tag;
        _result = result;
    }

    internal static WrappedKey Wrap(DataKey key, string secret)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltLength);
        var nonce = RandomNumberGenerator.GetBytes(NonceLength);
        var tag = new byte[TagLength];
        var result = new byte[DataKey.Length];
        var lockingKey = Derive(secret, salt);

        try
        {
            using var aes = new AesGcm(lockingKey, TagLength);
            aes.Encrypt(nonce, key.Bytes, result, tag);
            return new WrappedKey(salt, nonce, tag, result);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(lockingKey);
        }
    }

    /// <summary>Returns the data key, or null if the secret is wrong or the copy was altered.</summary>
    internal DataKey? Unwrap(string secret)
    {
        var lockingKey = Derive(secret, _salt);
        var plain = new byte[DataKey.Length];

        try
        {
            using var aes = new AesGcm(lockingKey, TagLength);
            aes.Decrypt(_nonce, _result, _tag, plain);
            return DataKey.FromBytes(plain);
        }
        catch (AuthenticationTagMismatchException)
        {
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(lockingKey);
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    public string ToJson() => JsonSerializer.Serialize(
        new Stored(
            CurrentVersion,
            Convert.ToBase64String(_salt),
            Rounds,
            Convert.ToBase64String(_nonce),
            Convert.ToBase64String(_tag),
            Convert.ToBase64String(_result)),
        Json);

    /// <summary>Returns null if the text is not an undamaged copy of this version.</summary>
    public static WrappedKey? FromJson(string json)
    {
        try
        {
            var stored = JsonSerializer.Deserialize<Stored>(json, Json);

            // A changed round count is refused, so nobody can weaken or stall the unlocking.
            if (stored is not { Version: CurrentVersion, Rounds: Rounds })
            {
                return null;
            }

            var salt = Bytes(stored.Salt, SaltLength);
            var nonce = Bytes(stored.Nonce, NonceLength);
            var tag = Bytes(stored.Tag, TagLength);
            var result = Bytes(stored.Result, DataKey.Length);

            if (salt is null || nonce is null || tag is null || result is null)
            {
                return null;
            }

            // Only the exact text that was written is accepted, so no changed character goes unnoticed.
            var copy = new WrappedKey(salt, nonce, tag, result);
            return copy.ToJson() == json ? copy : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // Reads one value, refusing any spelling of it other than the one that is written.
    internal static byte[]? Bytes(string? text, int? length)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        var buffer = new byte[text.Length];

        return Convert.TryFromBase64String(text, buffer, out var written)
            && (length is null || written == length)
            && Convert.ToBase64String(buffer, 0, written) == text
                ? buffer[..written]
                : null;
    }

    private static byte[] Derive(string secret, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(secret, salt, Rounds, HashAlgorithmName.SHA256, DataKey.Length);

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
    };

    private sealed record Stored(int Version, string Salt, int Rounds, string Nonce, string Tag, string Result);
}
