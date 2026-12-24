using SchoolManager.Data.Connection;
using SchoolManager.Data.Keys;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>QA regression tests for TASK-003 (BUG-014 to BUG-016) and a helper for TEST-011.</summary>
public sealed class KeyQaTests(ITestOutputHelper output) : IDisposable
{
    private const string Password = "a long school password";

    private readonly string _folder = Directory.CreateTempSubdirectory("key-qa-").FullName;

    private string Keys => Path.Combine(_folder, "keys");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // BUG-014: JSON writes + as \u002B, and \u002b means the same.
    [Fact]
    public void Changing_the_case_of_one_letter_in_a_stored_copy_is_refused()
    {
        using var key = DataKey.Create();
        var store = new KeyStore(Keys, new NoProtector());
        var path = Path.Combine(Keys, "password.json");
        var json = string.Empty;

        // Salt, nonce, tag and result are random, so save until one of them holds a +.
        for (var i = 0; i < 40 && !json.Contains("\\u002B", StringComparison.Ordinal); i++)
        {
            store.SaveForPassword(key, Password);
            json = File.ReadAllText(path);
        }

        var at = json.IndexOf("\\u002B", StringComparison.Ordinal) + 5;
        Assert.True(at >= 5);
        File.WriteAllText(path, json[..at] + 'b' + json[(at + 1)..]);

        Assert.Throws<KeyException>(() => store.OpenWithPassword(Password));
    }

    // BUG-015
    [Fact]
    public void A_copy_that_cannot_be_saved_gives_a_plain_message()
    {
        File.WriteAllText(Keys, "a file where the folder should be");
        using var key = DataKey.Create();

        Assert.Throws<KeyException>(() => new KeyStore(Keys, new NoProtector()).SaveForPassword(key, Password));
    }

    // BUG-016
    [Fact]
    public void A_Recovery_Key_pasted_with_long_dashes_is_read()
    {
        var typed = RecoveryKey.Create().PrintedForm;

        Assert.NotNull(RecoveryKey.Parse(typed.Replace('-', '\u2013')));
        Assert.NotNull(RecoveryKey.Parse(typed.Replace('-', '\u2014')));
    }

    // TEST-011 by hand. Run once as one Windows user, then as a second one, with the same folder.
    [Fact]
    public void Test011_second_Windows_user()
    {
        var shared = Environment.GetEnvironmentVariable("QA_TEST011");
        Assert.SkipWhen(string.IsNullOrEmpty(shared), "Set QA_TEST011 to a folder both Windows users can change.");
        Assert.SkipUnless(OperatingSystem.IsWindows(), "DPAPI exists only on Windows.");

        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var protector = new DpapiProtector();
        var keys = Path.Combine(shared!, "keys");
        var database = Path.Combine(shared!, "school.db");
        var store = new KeyStore(keys, protector);
        var mine = Path.Combine(keys, $"windows-{protector.UserId}.json");

        if (!File.Exists(Path.Combine(keys, "password.json")))
        {
            Directory.CreateDirectory(shared!);
            using var created = DataKey.Create();
            store.SaveForPassword(created, Password);
            store.SaveForWindowsUser(created);
            new DbConnectionFactory(database, created).OpenOrCreate().Dispose();
            output.WriteLine("FIRST USER: copies saved. Now run this as a second Windows user.");
        }
        else if (!File.Exists(mine))
        {
            Assert.Equal(KeyProblem.Missing, Assert.Throws<KeyException>(() => store.OpenForWindowsUser()).Problem);

            // Another user's Windows copy must not open, even under this user's name.
            var theirs = Assert.Single(Directory.GetFiles(keys, "windows-S-*.json"));
            File.Copy(theirs, mine);
            Assert.Equal(KeyProblem.Damaged, Assert.Throws<KeyException>(() => store.OpenForWindowsUser()).Problem);
            File.Delete(mine);

            using var typed = store.OpenWithPassword(Password);
            new DbConnectionFactory(database, typed).Open().Dispose();
            store.SaveForWindowsUser(typed);
            output.WriteLine("SECOND USER: refused without the password, opened with it.");
        }

        using var silently = store.OpenForWindowsUser();
        new DbConnectionFactory(database, silently).Open().Dispose();
        output.WriteLine($"Opened silently for {protector.UserId}.");
    }

    // These tests are about the password copy, so Windows protection is not needed.
    private sealed class NoProtector : IKeyProtector
    {
        public string UserId => "S-1-5-21-1001";

        public byte[] Protect(byte[] data) => (byte[])data.Clone();

        public byte[] Unprotect(byte[] data) => (byte[])data.Clone();
    }
}
