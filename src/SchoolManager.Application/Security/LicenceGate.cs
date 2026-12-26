namespace SchoolManager.Application.Security;

/// <summary>
/// Whether this school has a valid licence key (RULE-16), asked once and kept until a key is saved.
/// A user with no gate, such as setup and Practice mode, is never limited.
/// </summary>
public sealed class LicenceGate(Func<bool> read)
{
    private readonly Lock _lock = new();
    private bool? _valid;

    public bool IsValid
    {
        get
        {
            lock (_lock)
            {
                return _valid ??= read();
            }
        }
    }

    /// <summary>Forgets the answer, so the next question reads the saved key again.</summary>
    public void Reset()
    {
        lock (_lock)
        {
            _valid = null;
        }
    }
}
