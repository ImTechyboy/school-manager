using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using SchoolManager.Domain.Students;

namespace SchoolManager.Domain.Licence;

/// <summary>What a person can do in the app, as far as the licence is concerned.</summary>
public enum LicenceUse
{
    PracticeMode,
    ViewSchoolData,
    BackUp,
    Export,
    LogIn,
    RestoreBackup,
    EnterLicenceKey,
    ChangeSchoolData,
}

/// <summary>
/// RULE-16: one key for each school, checked offline with a digital signature. It never expires
/// and is not tied to a PC.
/// <para>
/// A key is two parts of URL-safe Base64 with a full stop between them. The first holds a version
/// byte and the cleaned school name in UTF-8. The second is its ECDSA P-256 signature with
/// SHA-256. A licence key is never written to a log or shown in a message, so nothing here returns
/// one in an error.
/// </para>
/// <para>
/// DEC-161: a version 2 key holds, after the version byte, two bytes (big-endian) with the days since
/// 1 January 2020 up to the paid-until date, and then the name. The date is signed with the rest. It
/// is only read (<see cref="PaidUntil(string?, string?)"/>): nothing is locked or shown, and a date in
/// the past is still a valid key. A version 1 key has no date and never expires.
/// </para>
/// </summary>
public static class LicenceKey
{
    /// <summary>
    /// The Product Owner's public key, as Base64 of its SubjectPublicKeyInfo. Printed by
    /// <c>LicenceMaker new-keys</c>.
    /// </summary>
    public const string AppPublicKey =
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEmlJ3tMz9CUpfY8Wyk9LUKtSW9Ew6fovH3ZlcS6qy7tz0nCSdjVzra6Cy/lZtn206U8XOeoC4KgM52riYujkY2Q==";

    private const byte VersionOne = 1;

    private const byte VersionTwo = 2;

    /// <summary>The first day a paid-until date can be (day 0).</summary>
    public static readonly DateOnly FirstPaidUntil = new(2020, 1, 1);

    /// <summary>The last day a paid-until date can be (day 65535).</summary>
    public static readonly DateOnly LastPaidUntil = FirstPaidUntil.AddDays(ushort.MaxValue);

    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    /// <summary>True if the key was signed for this school by the Product Owner.</summary>
    public static bool IsValid(string? key, string? schoolName) => IsValid(key, schoolName, AppPublicKey);

    /// <summary>The same check against another public key, for tests.</summary>
    public static bool IsValid(string? key, string? schoolName, string publicKey) => Check(key, schoolName, publicKey) is not null;

    /// <summary>
    /// The paid-until date in a good version 2 key for this school. Null for a version 1 key (it never
    /// expires) and for a key that is not valid. Nothing in the app locks on it yet (DEC-161).
    /// </summary>
    public static DateOnly? PaidUntil(string? key, string? schoolName) => PaidUntil(key, schoolName, AppPublicKey);

    /// <summary>The same question against another public key, for tests.</summary>
    public static DateOnly? PaidUntil(string? key, string? schoolName, string publicKey) => Check(key, schoolName, publicKey)?.PaidUntil;

    // Null when the key is not good. Otherwise the date of a version 2 key, or none for a version 1 key.
    private static (DateOnly? PaidUntil, bool Good)? Check(string? key, string? schoolName, string publicKey)
    {
        if (string.IsNullOrEmpty(publicKey) || Read(key) is not var (payload, signature))
        {
            return null;
        }

        using var verifier = ECDsa.Create();
        verifier.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey), out _);

        if (!verifier.VerifyData(payload, signature, HashAlgorithmName.SHA256) || payload.Length < 2)
        {
            return null;
        }

        // Version 1: the name follows the version byte. Version 2: two bytes of date come first.
        var (nameAt, paidUntil) = payload[0] switch
        {
            VersionOne => (1, (DateOnly?)null),
            VersionTwo when payload.Length >= 4 => (3, FirstPaidUntil.AddDays((payload[1] << 8) | payload[2])),
            _ => (0, null),
        };

        if (nameAt == 0)
        {
            return null;
        }

        return SameName(StrictUtf8.GetString(payload, nameAt, payload.Length - nameAt), schoolName) ? (paidUntil, true) : null;
    }

    /// <summary>Makes a school's key. Only LicenceMaker and tests have a private key to give it.</summary>
    public static string Create(string schoolName, ECDsa privateKey)
    {
        var name = TextCleaner.Clean(schoolName);

        if (name.Length == 0)
        {
            throw new ArgumentException("The school name is empty.", nameof(schoolName));
        }

        if (privateKey.KeySize != 256)
        {
            throw new ArgumentException("The signing key must be a P-256 key.", nameof(privateKey));
        }

        byte[] payload = [VersionOne, .. StrictUtf8.GetBytes(name)];
        var signature = privateKey.SignData(payload, HashAlgorithmName.SHA256);

        return Base64Url.EncodeToString(payload) + "." + Base64Url.EncodeToString(signature);
    }

    /// <summary>
    /// Makes a version 2 key that holds a paid-until date (DEC-161), from 1 January 2020 to 6 June 2199.
    /// The app reads the date but locks nothing on it. The message for a date outside the range is plain
    /// and holds no key.
    /// </summary>
    public static string Create(string schoolName, DateOnly paidUntil, ECDsa privateKey)
    {
        var name = TextCleaner.Clean(schoolName);

        if (name.Length == 0)
        {
            throw new ArgumentException("The school name is empty.", nameof(schoolName));
        }

        if (privateKey.KeySize != 256)
        {
            throw new ArgumentException("The signing key must be a P-256 key.", nameof(privateKey));
        }

        if (paidUntil < FirstPaidUntil || paidUntil > LastPaidUntil)
        {
            throw new ArgumentOutOfRangeException(nameof(paidUntil), "The paid-until date must be from 2020-01-01 to 2199-06-06.");
        }

        var days = paidUntil.DayNumber - FirstPaidUntil.DayNumber;
        byte[] payload = [VersionTwo, (byte)(days >> 8), (byte)(days & 0xFF), .. StrictUtf8.GetBytes(name)];
        var signature = privateKey.SignData(payload, HashAlgorithmName.SHA256);

        return Base64Url.EncodeToString(payload) + "." + Base64Url.EncodeToString(signature);
    }

    /// <summary>
    /// True if saving the new name would stop a working key from matching, so the app must warn
    /// first. Changes only to capital letters or extra spaces need no warning.
    /// </summary>
    public static bool NameChangeNeedsWarning(string? key, string? oldName, string? newName) =>
        NameChangeNeedsWarning(key, oldName, newName, AppPublicKey);

    /// <summary>The same question against another public key, for tests.</summary>
    public static bool NameChangeNeedsWarning(string? key, string? oldName, string? newName, string publicKey) =>
        IsValid(key, oldName, publicKey) && !IsValid(key, newName, publicKey);

    /// <summary>
    /// Without a valid key only Practice mode, viewing, backup and export are allowed (RULE-16,
    /// N-17), and logging in, restoring a backup and entering a key (DEC-35).
    /// </summary>
    public static bool Allows(bool keyIsValid, LicenceUse use) =>
        keyIsValid || use is LicenceUse.PracticeMode or LicenceUse.ViewSchoolData or LicenceUse.BackUp or LicenceUse.Export
            or LicenceUse.LogIn or LicenceUse.RestoreBackup or LicenceUse.EnterLicenceKey;

    private static bool SameName(string inKey, string? typed) =>
        string.Equals(inKey, TextCleaner.Clean(typed), StringComparison.OrdinalIgnoreCase);

    // Spaces and line breaks picked up while pasting are ignored. Anything else that differs from
    // what Create writes is refused.
    private static (byte[] Payload, byte[] Signature)? Read(string? key)
    {
        var parts = string.Concat((key ?? "").Where(c => !char.IsWhiteSpace(c))).Split('.');

        if (parts.Length != 2)
        {
            return null;
        }

        var payload = Decode(parts[0]);
        var signature = Decode(parts[1]);

        return payload is null || signature is null ? null : (payload, signature);
    }

    private static byte[]? Decode(string text)
    {
        if (!Base64Url.IsValid(text))
        {
            return null;
        }

        var bytes = Base64Url.DecodeFromChars(text);

        return Base64Url.EncodeToString(bytes) == text ? bytes : null;
    }
}
