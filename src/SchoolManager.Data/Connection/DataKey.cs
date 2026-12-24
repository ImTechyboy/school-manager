using System.Security.Cryptography;

namespace SchoolManager.Data.Connection;

/// <summary>The 32 random bytes that lock the database (DEC-09). Dispose it to clear them from memory.</summary>
public sealed class DataKey : IDisposable
{
    public const int Length = 32;

    private readonly byte[] _bytes;
    private bool _disposed;

    private DataKey(byte[] bytes) => _bytes = bytes;

    /// <summary>Makes a new random key.</summary>
    public static DataKey Create() => new(RandomNumberGenerator.GetBytes(Length));

    /// <summary>Takes a copy of a stored key. The caller clears its own array.</summary>
    public static DataKey FromBytes(ReadOnlySpan<byte> bytes) =>
        bytes.Length == Length
            ? new DataKey(bytes.ToArray())
            : throw new ArgumentException($"A data key is {Length} bytes.", nameof(bytes));

    internal ReadOnlySpan<byte> Bytes
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _bytes;
        }
    }

    /// <summary>Gives nothing, so the key cannot reach a log or a message by accident.</summary>
    public override string ToString() => string.Empty;

    public void Dispose()
    {
        CryptographicOperations.ZeroMemory(_bytes);
        _disposed = true;
    }
}
