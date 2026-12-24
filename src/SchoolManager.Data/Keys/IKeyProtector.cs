namespace SchoolManager.Data.Keys;

/// <summary>Protects bytes so that only the current Windows user can read them again.</summary>
public interface IKeyProtector
{
    /// <summary>Names the current user. It becomes part of a file name.</summary>
    string UserId { get; }

    byte[] Protect(byte[] data);

    /// <summary>Throws a CryptographicException if the bytes were changed or belong to someone else.</summary>
    byte[] Unprotect(byte[] data);
}
