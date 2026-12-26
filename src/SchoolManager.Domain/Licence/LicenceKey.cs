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
/// </summary>
public static class LicenceKey
{
    /// <summary>
    /// The Product Owner's public key, as Base64 of its SubjectPublicKeyInfo. Printed by
    /// <c>LicenceMaker new-keys</c>.
    /// </summary>
    public const string AppPublicKey =
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEmlJ3tMz9CUpfY8Wyk9LUKtSW9Ew6fovH3ZlcS6qy7tz0nCSdjVzra6Cy/lZtn206U8XOeoC4KgM52riYujkY2Q==";

    private const byte Version = 1;

    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    /// <summary>True if the key was signed for this school by the Product Owner.</summary>
    public static bool IsValid(string? key, string? schoolName) => IsValid(key, schoolName, AppPublicKey);

    /// <summary>The same check against another public key, for tests.</summary>
    public static bool IsValid(string? key, string? schoolName, string publicKey)
    {
        if (string.IsNullOrEmpty(publicKey) || Read(key) is not var (payload, signature))
        {
            return false;
        }

        using var verifier = ECDsa.Create();
        verifier.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey), out _);

        if (!verifier.VerifyData(payload, signature, HashAlgorithmName.SHA256)
            || payload.Length < 2
            || payload[0] != Version)
        {
            return false;
        }

        return SameName(StrictUtf8.GetString(payload, 1, payload.Length - 1), schoolName);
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

        byte[] payload = [Version, .. StrictUtf8.GetBytes(name)];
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
