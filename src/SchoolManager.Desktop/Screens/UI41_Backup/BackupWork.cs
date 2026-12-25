namespace SchoolManager.Desktop.Screens.UI41_Backup;

/// <summary>
/// The work of UI-41 and its last message. Each visit makes a new page, so they are kept here: leaving
/// the page never hides a copy that is running, or one that failed (BUG-133).
/// </summary>
public sealed class BackupWork
{
    /// <summary>After the work or a message has changed.</summary>
    public event EventHandler? Changed;

    /// <summary>What is being done now, in words. Null while nothing is.</summary>
    public string? Doing { get; private set; }

    public string Done { get; private set; } = string.Empty;

    public string Problem { get; private set; } = string.Empty;

    /// <summary>One thing at a time. False if something else is still being done.</summary>
    public async Task<bool> RunAsync(string words, Func<Task> work)
    {
        ArgumentNullException.ThrowIfNull(work);

        if (Doing is not null)
        {
            return false;
        }

        Doing = words;
        Changed?.Invoke(this, EventArgs.Empty);

        try
        {
            await work();
        }
        finally
        {
            Doing = null;
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return true;
    }

    public void Say(string? done, string? problem)
    {
        Done = done ?? string.Empty;
        Problem = problem ?? string.Empty;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
