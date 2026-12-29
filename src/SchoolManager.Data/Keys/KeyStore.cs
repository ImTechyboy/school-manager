using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SchoolManager.Data.Connection;

namespace SchoolManager.Data.Keys;

/// <summary>Why a stored key could not be opened.</summary>
public enum KeyProblem
{
    Missing,
    Damaged,
    WrongPassword,
    WrongRecoveryKey,
    CouldNotSave,

    /// <summary>Busy, or not allowed to be read. It is not known to be damaged (BUG-074).</summary>
    CouldNotRead,
}

/// <summary>A key problem the user can be told about. It carries only the plain message.</summary>
public sealed class KeyException(KeyProblem problem) : Exception(MessageFor(problem))
{
    public KeyProblem Problem { get; } = problem;

    private static string MessageFor(KeyProblem problem) => problem switch
    {
        KeyProblem.Missing => "The saved key was not found. Enter the backup password or Recovery Key.",
        KeyProblem.Damaged => "The saved key is damaged. Enter the backup password or Recovery Key.",
        KeyProblem.CouldNotRead => "The saved key could not be read. Close other programs that may be using it, "
            + "then try again. If this keeps happening, ask your computer person to check that you are allowed "
            + "to open it.",
        KeyProblem.WrongPassword => "That password is not right.",
        KeyProblem.WrongRecoveryKey => "That Recovery Key is not right.",
        KeyProblem.CouldNotSave => "The school's protected key could not be saved. Check that the disk is not full "
            + "and that you are allowed to change the school's data folder, then try again.",
        _ => throw new ArgumentOutOfRangeException(nameof(problem)),
    };
}

/// <summary>
/// The protected copies of the data key on this PC (ARCHITECTURE.md section 6): one for each
/// Windows user, one for the backup password and one for the Recovery Key.
/// </summary>
public sealed class KeyStore
{
    internal const string PasswordFile = "password.json";
    internal const string RecoveryFile = "recovery.json";

    private readonly string _folder;
    private readonly IKeyProtector _protector;

    public KeyStore(string folder, IKeyProtector protector)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentNullException.ThrowIfNull(protector);

        _folder = Path.GetFullPath(folder);
        _protector = protector;
    }

    /// <summary>Keeps a copy that this Windows user can open without typing anything.</summary>
    public void SaveForWindowsUser(DataKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var plain = key.Bytes.ToArray();

        try
        {
            var copy = new WindowsCopy(WrappedKey.CurrentVersion, Convert.ToBase64String(_protector.Protect(plain)));
            Write(WindowsFile(), JsonSerializer.Serialize(copy));
        }
        catch (CryptographicException)
        {
            // Windows could not protect the key.
            throw new KeyException(KeyProblem.CouldNotSave);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    public void SaveForPassword(DataKey key, string backupPassword)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentException.ThrowIfNullOrEmpty(backupPassword);
        Write(PasswordFile, WrappedKey.Wrap(key, backupPassword).ToJson());
    }

    public void SaveForRecoveryKey(DataKey key, RecoveryKey recoveryKey)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(recoveryKey);
        Write(RecoveryFile, WrappedKey.Wrap(key, recoveryKey.Characters).ToJson());
    }

    /// <summary>Saves a new Recovery Key copy. If <paramref name="commit"/> fails, the old one comes back.</summary>
    public void ReplaceRecoveryKey(DataKey key, RecoveryKey recoveryKey, Action commit) =>
        Replace([RecoveryFile], () => SaveForRecoveryKey(key, recoveryKey), commit);

    /// <summary>For setup: both shared copies, or neither if <paramref name="commit"/> fails.</summary>
    public void ReplaceSharedCopies(DataKey key, string backupPassword, RecoveryKey recoveryKey, Action commit) =>
        Replace(
            [RecoveryFile, PasswordFile],
            () =>
            {
                // The password copy comes last: with it on the PC, setup is past its Safety step (DEC-33).
                SaveForRecoveryKey(key, recoveryKey);
                SaveForPassword(key, backupPassword);
            },
            commit);

    private void Replace(string[] files, Action save, Action commit)
    {
        var before = files.Select(file => (file, Text: ReadIfThere(file))).ToList();

        try
        {
            save();
            commit();
        }
        catch
        {
            foreach (var (file, text) in before)
            {
                if (text is not null)
                {
                    Write(file, text);
                }
                else
                {
                    File.Delete(Path.Combine(_folder, file));
                }
            }

            throw;
        }
    }

    private string? ReadIfThere(string name)
    {
        try
        {
            return Read(name);
        }
        catch (KeyException error) when (error.Problem == KeyProblem.Missing)
        {
            return null;
        }
    }

    /// <summary>The normal start. The caller disposes of the key.</summary>
    public DataKey OpenForWindowsUser()
    {
        var json = Read(WindowsFile());
        byte[]? plain = null;

        try
        {
            var copy = JsonSerializer.Deserialize<WindowsCopy>(json);
            var blob = copy is { Version: WrappedKey.CurrentVersion } && JsonSerializer.Serialize(copy) == json
                ? WrappedKey.Bytes(copy.Result, null)
                : null;

            if (blob is null)
            {
                throw new KeyException(KeyProblem.Damaged);
            }

            plain = _protector.Unprotect(blob);

            return plain.Length == DataKey.Length
                ? DataKey.FromBytes(plain)
                : throw new KeyException(KeyProblem.Damaged);
        }
        catch (Exception error) when (error is JsonException or CryptographicException)
        {
            throw new KeyException(KeyProblem.Damaged);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    public DataKey OpenWithPassword(string backupPassword)
    {
        var copy = ReadWrapped(PasswordFile);

        return (string.IsNullOrEmpty(backupPassword) ? null : copy.Unwrap(backupPassword))
            ?? throw new KeyException(KeyProblem.WrongPassword);
    }

    public DataKey OpenWithRecoveryKey(string typed)
    {
        var copy = ReadWrapped(RecoveryFile);
        var recoveryKey = RecoveryKey.Parse(typed);

        return (recoveryKey is null ? null : copy.Unwrap(recoveryKey.Characters))
            ?? throw new KeyException(KeyProblem.WrongRecoveryKey);
    }

    // For a backup: the two copies as the exact text of their files (DEC-18). A damaged copy is
    // refused, so that no backup is made that could never be unlocked.
    internal Backup.KeyCopies ReadProtectedCopies()
    {
        string Exact(string name)
        {
            var text = Read(name);
            return WrappedKey.FromJson(text) is null ? throw new KeyException(KeyProblem.Damaged) : text;
        }

        return new Backup.KeyCopies(Exact(PasswordFile), Exact(RecoveryFile));
    }

    // For a restore: the text goes back exactly as it was kept, never read and written again.
    internal void WriteProtectedCopies(Backup.KeyCopies copies)
    {
        Write(PasswordFile, copies.Password);
        Write(RecoveryFile, copies.Recovery);
    }

    private WrappedKey ReadWrapped(string name) =>
        WrappedKey.FromJson(Read(name)) ?? throw new KeyException(KeyProblem.Damaged);

    internal string WindowsFile()
    {
        var user = _protector.UserId;

        return user.Length > 0 && user.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')
            ? $"windows-{user}.json"
            : throw new InvalidOperationException("The user name cannot be part of a file name.");
    }

    private string Read(string name)
    {
        try
        {
            return File.ReadAllText(Path.Combine(_folder, name), Encoding.UTF8);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new KeyException(KeyProblem.Missing);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new KeyException(KeyProblem.CouldNotRead);
        }
    }

    // Written beside the real file and then renamed, so a power cut leaves the old or the new one.
    // Any failure gives the plain message only, because the system's own error holds file paths.
    private void Write(string name, string text)
    {
        try
        {
            Directory.CreateDirectory(_folder);
            var target = Path.Combine(_folder, name);
            var temporary = $"{target}.{Guid.NewGuid():N}.tmp";

            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(Encoding.UTF8.GetBytes(text));
                    stream.Flush(flushToDisk: true);
                }

                Rename(temporary, target);
            }
            finally
            {
                File.Delete(temporary);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SecurityException)
        {
            throw new KeyException(KeyProblem.CouldNotSave);
        }
    }

    // Another program (a virus scanner, for example) may hold the file for a moment, so the rename is tried
    // a few times. Only a file that is busy or not allowed is tried again; the last error is passed on.
    private static void Rename(string temporary, string target)
    {
        const int Tries = 5;

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(temporary, target, overwrite: true);
                return;
            }
            catch (Exception error) when (attempt < Tries && error is IOException or UnauthorizedAccessException)
            {
                // 50, 100, 200 and 400 ms.
                Thread.Sleep(25 << attempt);
            }
        }
    }

    private sealed record WindowsCopy(int Version, string Result);
}
