using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Security.Principal;

namespace SchoolManager.Data.Keys;

/// <summary>Windows Data Protection (DPAPI), tied to the current Windows login (DEC-09).</summary>
[SupportedOSPlatform("windows")]
public sealed class DpapiProtector : IKeyProtector
{
    // Not a secret. It only keeps our protected bytes apart from other programs' ones.
    private static readonly byte[] Purpose = "SchoolManager data key"u8.ToArray();

    public string UserId
    {
        get
        {
            using var user = WindowsIdentity.GetCurrent();
            return user.User?.Value ?? throw new InvalidOperationException("Windows did not name the current user.");
        }
    }

    public byte[] Protect(byte[] data) => ProtectedData.Protect(data, Purpose, DataProtectionScope.CurrentUser);

    public byte[] Unprotect(byte[] data) => ProtectedData.Unprotect(data, Purpose, DataProtectionScope.CurrentUser);
}
