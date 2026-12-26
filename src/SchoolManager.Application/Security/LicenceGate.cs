namespace SchoolManager.Application.Security;

/// <summary>
/// Whether this school has a valid licence key (RULE-16), asked once and kept until a key is saved.
/// The read gives null if the key could not be read. A user with no gate, such as setup and Practice mode, is never limited.
/// </summary>
public sealed class LicenceGate(Func<bool?> read)
{
    private readonly Lock _lock = new();
    private bool? _valid;

    public bool IsValid
    {
        get
        {
            lock (_lock)
            {
                // A key that could not be read counts as none this once, and is asked for again.
                return (_valid ??= read()) ?? false;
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
