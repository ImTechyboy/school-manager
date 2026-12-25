using System.Security.Cryptography;
using System.Text;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Keys;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>
/// TEST-199: the key copies saved by version 1 must open for ever (DEC-18). The files in
/// Samples/Keys/v1 are never made again. A new format gets a new version number and new samples,
/// and these still have to open.
/// </summary>
public sealed class KeyCompatibilityTests
{
    // All made up. They lock nothing but the samples.
    private const string Password = "sample backup password";
    private const string Code = "0123-4567-89AB-CDEF-GHJK-MNPQ-RSTV-WXYZ";
    private const string User = "S-1-5-21-1000";

    private static readonly byte[] MadeUpKey = Enumerable.Range(1, DataKey.Length).Select(value => (byte)value).ToArray();

    private static readonly string Samples = Path.Combine(AppContext.BaseDirectory, "Samples", "Keys", "v1");

    private readonly KeyStore _store = new(Samples, new TestProtector());

    [Fact]
    public void The_sample_password_copy_opens()
    {
        using var key = _store.OpenWithPassword(Password);
        AssertIsTheMadeUpKey(key);
    }

    [Fact]
    public void The_sample_Recovery_Key_copy_opens()
    {
        using var key = _store.OpenWithRecoveryKey(Code);
        AssertIsTheMadeUpKey(key);
    }

    [Fact]
    public void The_sample_Windows_copy_opens()
    {
        using var key = _store.OpenForWindowsUser();
        AssertIsTheMadeUpKey(key);
    }

    // The key's bytes cannot be read from outside, so it must open a database the made-up key locked.
    private static void AssertIsTheMadeUpKey(DataKey opened)
    {
        var folder = Directory.CreateTempSubdirectory("key-sample-").FullName;

        try
        {
            var path = Path.Combine(folder, "school.db");

            using (var key = DataKey.FromBytes(MadeUpKey))
            using (new DbConnectionFactory(path, key).OpenOrCreate())
            {
            }

            using var connection = new DbConnectionFactory(path, opened).Open();
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // Stands in for DPAPI, with a key made from the user name. It must never change.
    private sealed class TestProtector : IKeyProtector
    {
        public string UserId => User;

        public byte[] Protect(byte[] data)
        {
            var nonce = RandomNumberGenerator.GetBytes(12);
            var tag = new byte[16];
            var locked = new byte[data.Length];
            using var aes = new AesGcm(UserKey(), 16);
            aes.Encrypt(nonce, data, locked, tag);
            return [.. nonce, .. tag, .. locked];
        }

        public byte[] Unprotect(byte[] data)
        {
            var plain = new byte[data.Length - 28];
            using var aes = new AesGcm(UserKey(), 16);
            aes.Decrypt(data.AsSpan(0, 12), data.AsSpan(28), data.AsSpan(12, 16), plain);
            return plain;
        }

        private static byte[] UserKey() => SHA256.HashData(Encoding.UTF8.GetBytes(User));
    }
}
