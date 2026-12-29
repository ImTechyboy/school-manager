using System.Security.Cryptography;
using System.Text.Json.Nodes;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Keys;
using Xunit;

namespace SchoolManager.Data.Tests;

public sealed class KeyTests : IDisposable
{
    private const string Password = "a long school password";

    private readonly string _folder = Directory.CreateTempSubdirectory("key-test-").FullName;
    private readonly byte[] _keyBytes = RandomNumberGenerator.GetBytes(32);
    private readonly DataKey _key;
    private readonly RecoveryKey _recoveryKey = RecoveryKey.Create();

    public KeyTests() => _key = DataKey.FromBytes(_keyBytes);

    private string Keys => Path.Combine(_folder, "keys");

    private KeyStore StoreFor(string user = "S-1-5-21-1001") => new(Keys, new FakeProtector(user));

    public void Dispose()
    {
        _key.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    // TEST-008
    [Fact]
    public void The_same_key_comes_back_with_the_password_and_with_the_Recovery_Key()
    {
        SaveAll();

        using var byPassword = StoreFor().OpenWithPassword(Password);
        using var byRecovery = StoreFor().OpenWithRecoveryKey(_recoveryKey.PrintedForm);
        using var silently = StoreFor().OpenForWindowsUser();

        AssertSameKey(byPassword);
        AssertSameKey(byRecovery);
        AssertSameKey(silently);
    }

    // TEST-009
    [Fact]
    public void A_typed_Recovery_Key_may_use_small_letters_O_I_and_L_and_no_dashes()
    {
        var typed = _recoveryKey.PrintedForm
            .Replace("-", "  ", StringComparison.Ordinal)
            .Replace('0', 'O')
            .Replace('1', 'l')
            .ToLowerInvariant();
        SaveAll();

        using var opened = StoreFor().OpenWithRecoveryKey(typed);

        AssertSameKey(opened);
    }

    [Theory]
    [InlineData("OOOO-IIII-LLLL-0000-1111-2222-3333-4444", "00001111111100001111222233334444")]
    [InlineData("abcd efgh jkmn pqrs tvwx yz01 2345 6789", "ABCDEFGHJKMNPQRSTVWXYZ0123456789")]
    public void Typed_letters_are_read_as_printed(string typed, string characters) =>
        Assert.Equal(characters, RecoveryKey.Parse(typed)?.PrintedForm.Replace("-", "", StringComparison.Ordinal));

    [Theory]
    [InlineData("")]
    [InlineData("0000-0000")]
    [InlineData("UUUU-0000-0000-0000-0000-0000-0000-0000")]
    [InlineData("0000-0000-0000-0000-0000-0000-0000-0000-0")]
    public void Text_that_cannot_be_a_Recovery_Key_is_not_read(string typed) =>
        Assert.Null(RecoveryKey.Parse(typed));

    [Fact]
    public void A_new_Recovery_Key_is_eight_groups_of_four_and_different_each_time()
    {
        var keys = Enumerable.Range(0, 200).Select(_ => RecoveryKey.Create().PrintedForm).ToArray();

        Assert.All(keys, key => Assert.Matches("^([0-9A-HJKMNP-TV-Z]{4}-){7}[0-9A-HJKMNP-TV-Z]{4}$", key));
        Assert.Equal(keys.Length, keys.Distinct().Count());
        Assert.True(keys.SelectMany(k => k).Where(c => c != '-').Distinct().Count() == 32);
        Assert.Equal(string.Empty, RecoveryKey.Create().ToString());
    }

    [Fact]
    public void Stored_copies_hold_the_approved_fields_and_never_the_secrets()
    {
        SaveAll();

        foreach (var file in new[] { "password.json", "recovery.json" })
        {
            var json = File.ReadAllText(Path.Combine(Keys, file));
            var fields = JsonNode.Parse(json)!.AsObject();

            Assert.Equal(["version", "salt", "rounds", "nonce", "tag", "result"], fields.Select(f => f.Key));
            Assert.Equal(600_000, (int)fields["rounds"]!);
            Assert.Equal(16, Convert.FromBase64String((string)fields["salt"]!).Length);
            Assert.Equal(12, Convert.FromBase64String((string)fields["nonce"]!).Length);
            Assert.DoesNotContain(Convert.ToBase64String(_keyBytes), json, StringComparison.Ordinal);
            Assert.DoesNotContain(Password, json, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Each_copy_gets_its_own_salt_and_nonce()
    {
        var first = JsonNode.Parse(Save(store => store.SaveForPassword(_key, Password), "password.json"))!;
        var second = JsonNode.Parse(Save(store => store.SaveForPassword(_key, Password), "password.json"))!;

        Assert.NotEqual((string)first["salt"]!, (string)second["salt"]!);
        Assert.NotEqual((string)first["nonce"]!, (string)second["nonce"]!);
    }

    // TEST-010
    [Theory]
    [InlineData("salt", KeyProblem.WrongPassword)]
    [InlineData("nonce", KeyProblem.WrongPassword)]
    [InlineData("tag", KeyProblem.WrongPassword)]
    [InlineData("result", KeyProblem.WrongPassword)]
    [InlineData("rounds", KeyProblem.Damaged)]
    [InlineData("version", KeyProblem.Damaged)]
    public void A_changed_value_in_a_stored_copy_is_refused(string field, KeyProblem expected)
    {
        SaveAll();
        var path = Path.Combine(Keys, "password.json");
        var copy = JsonNode.Parse(File.ReadAllText(path))!.AsObject();

        if (copy[field]!.GetValueKind() == System.Text.Json.JsonValueKind.Number)
        {
            copy[field] = (int)copy[field]! + 1;
        }
        else
        {
            var text = (string)copy[field]!;
            copy[field] = (text[0] == 'A' ? 'B' : 'A') + text[1..];
        }

        File.WriteAllText(path, copy.ToJsonString());

        var error = Assert.Throws<KeyException>(() => StoreFor().OpenWithPassword(Password));

        Assert.Equal(expected, error.Problem);
        Assert.Null(error.InnerException);
    }

    // TEST-010: every single byte of the Windows copy, then a spread of bytes in the others.
    [Fact]
    public void Changing_any_byte_of_the_Windows_copy_is_refused()
    {
        SaveAll();
        var path = Path.Combine(Keys, "windows-S-1-5-21-1001.json");

        ForEachChangedByte(path, step: 1, () =>
            Assert.Equal(KeyProblem.Damaged, Assert.Throws<KeyException>(() => StoreFor().OpenForWindowsUser()).Problem));
    }

    [Fact]
    public void Changing_a_byte_anywhere_in_the_Recovery_Key_copy_is_refused()
    {
        SaveAll();

        ForEachChangedByte(Path.Combine(Keys, "recovery.json"), step: 7, () =>
            Assert.Throws<KeyException>(() => StoreFor().OpenWithRecoveryKey(_recoveryKey.PrintedForm)));
    }

    [Fact]
    public void A_wrong_password_gives_only_that_message()
    {
        SaveAll();

        var error = Assert.Throws<KeyException>(() => StoreFor().OpenWithPassword(Password + "x"));

        Assert.Equal("That password is not right.", error.Message);
        Assert.Throws<KeyException>(() => StoreFor().OpenWithPassword(string.Empty));
    }

    [Fact]
    public void A_wrong_Recovery_Key_has_its_own_message()
    {
        SaveAll();

        var error = Assert.Throws<KeyException>(
            () => StoreFor().OpenWithRecoveryKey(RecoveryKey.Create().PrintedForm));

        Assert.Equal("That Recovery Key is not right.", error.Message);
    }

    [Fact]
    public void Another_Windows_user_must_type_a_secret_once()
    {
        SaveAll();
        var other = StoreFor("S-1-5-21-1002");

        var error = Assert.Throws<KeyException>(() => other.OpenForWindowsUser());
        Assert.Equal("The saved key was not found. Enter the backup password or Recovery Key.", error.Message);

        using (var typed = other.OpenWithPassword(Password))
        {
            other.SaveForWindowsUser(typed);
        }

        using var silently = other.OpenForWindowsUser();
        using var first = StoreFor().OpenForWindowsUser();
        AssertSameKey(silently);
        AssertSameKey(first);
    }

    [Fact]
    public void A_copy_protected_for_someone_else_does_not_open()
    {
        SaveAll();
        File.Copy(
            Path.Combine(Keys, "windows-S-1-5-21-1001.json"),
            Path.Combine(Keys, "windows-S-1-5-21-1002.json"));

        var error = Assert.Throws<KeyException>(() => StoreFor("S-1-5-21-1002").OpenForWindowsUser());

        Assert.Equal(KeyProblem.Damaged, error.Problem);
    }

    [Fact]
    public void Missing_copies_are_reported_as_missing()
    {
        Assert.Equal(KeyProblem.Missing, Assert.Throws<KeyException>(() => StoreFor().OpenForWindowsUser()).Problem);
        Assert.Equal(KeyProblem.Missing, Assert.Throws<KeyException>(() => StoreFor().OpenWithPassword("x")).Problem);
        Assert.Equal(KeyProblem.Missing, Assert.Throws<KeyException>(() => StoreFor().OpenWithRecoveryKey("x")).Problem);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{}")]
    public void An_unreadable_file_is_reported_as_damaged(string content)
    {
        Directory.CreateDirectory(Keys);
        File.WriteAllText(Path.Combine(Keys, "password.json"), content);
        File.WriteAllText(Path.Combine(Keys, "windows-S-1-5-21-1001.json"), content);

        Assert.Equal(KeyProblem.Damaged, Assert.Throws<KeyException>(() => StoreFor().OpenWithPassword("x")).Problem);
        Assert.Equal(KeyProblem.Damaged, Assert.Throws<KeyException>(() => StoreFor().OpenForWindowsUser()).Problem);
    }

    [Fact]
    public void Saving_again_replaces_the_file_and_leaves_no_temporary_one()
    {
        SaveAll();
        SaveAll();

        Assert.Equal(
            ["password.json", "recovery.json", "windows-S-1-5-21-1001.json"],
            Directory.GetFiles(Keys).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    // BUG-014 for the Windows copy: the same JSON written another way is refused.
    [Theory]
    [InlineData("\"Version\":1", "\"Version\": 1")]
    [InlineData("\"Version\":1", "\"version\":1")]
    [InlineData("}", ",\"Extra\":0}")]
    [InlineData("}", "}\n")]
    public void The_Windows_copy_must_be_exactly_as_written(string written, string changed)
    {
        SaveAll();
        var path = Path.Combine(Keys, "windows-S-1-5-21-1001.json");
        var json = File.ReadAllText(path);
        Assert.Contains(written, json, StringComparison.Ordinal);
        File.WriteAllText(path, json.Replace(written, changed, StringComparison.Ordinal));

        var error = Assert.Throws<KeyException>(() => StoreFor().OpenForWindowsUser());

        Assert.Equal(KeyProblem.Damaged, error.Problem);
    }

    // BUG-015: every way of saving gives the approved words and nothing else.
    [Fact]
    public void A_failed_save_carries_no_path_or_system_error()
    {
        File.WriteAllText(Keys, "a file where the folder should be");
        var store = StoreFor();
        Action[] saves =
        [
            () => store.SaveForWindowsUser(_key),
            () => store.SaveForPassword(_key, Password),
            () => store.SaveForRecoveryKey(_key, _recoveryKey),
        ];

        foreach (var save in saves)
        {
            var error = Assert.Throws<KeyException>(save);

            Assert.Equal(
                "The school's protected key could not be saved. Check that the disk is not full and that you are "
                    + "allowed to change the school's data folder, then try again.",
                error.Message);
            Assert.Null(error.InnerException);
            Assert.DoesNotContain(_folder, error.ToString(), StringComparison.Ordinal);
        }
    }

    // TEST-008 (BUG-661): another program holds the key file for a moment, then lets go. The key is saved.
    [Fact]
    public void A_key_file_held_for_a_moment_is_saved_when_it_is_let_go()
    {
        var target = Path.Combine(Keys, "password.json");
        Directory.CreateDirectory(Path.Combine(target, "held"));

        // A thread of its own, so a busy test run cannot delay the letting go past the last try. The hold
        // is let go 100 ms after the temporary file appears, which is just before the first rename, so the
        // first try is blocked and the third (after 50 and 100 ms) succeeds. Without the retry this fails.
        var letGo = new Thread(() =>
        {
            SpinWait.SpinUntil(() => Directory.GetFiles(Keys, "*.tmp").Length > 0, TimeSpan.FromSeconds(30));
            Thread.Sleep(100);
            Directory.Delete(target, recursive: true);
        });
        letGo.Start();

        StoreFor().SaveForPassword(_key, Password);
        letGo.Join();

        Assert.Equal(["password.json"], Directory.GetFiles(Keys).Select(Path.GetFileName));
        using var opened = StoreFor().OpenWithPassword(Password);
        AssertSameKey(opened);
    }

    // BUG-015: the rename fails, so the temporary file is removed and nothing else changes.
    [Fact]
    public void A_failed_rename_leaves_no_temporary_file()
    {
        var target = Path.Combine(Keys, "password.json");
        Directory.CreateDirectory(target);

        var error = Assert.Throws<KeyException>(() => StoreFor().SaveForPassword(_key, Password));

        Assert.Equal(KeyProblem.CouldNotSave, error.Problem);
        Assert.Empty(Directory.GetFiles(Keys));
    }

    // The real Windows protection, for the same user. TEST-011 (a second user) is done by hand.
    [Fact]
    public void Windows_protection_gives_the_key_back_to_the_same_user()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "DPAPI exists only on Windows.");

        if (OperatingSystem.IsWindows())
        {
            var store = new KeyStore(Keys, new DpapiProtector());
            store.SaveForWindowsUser(_key);

            using var opened = store.OpenForWindowsUser();

            AssertSameKey(opened);
            var file = Assert.Single(Directory.GetFiles(Keys, "windows-S-*.json"));
            Assert.DoesNotContain(Convert.ToBase64String(_keyBytes), File.ReadAllText(file), StringComparison.Ordinal);
        }
    }

    private void SaveAll()
    {
        var store = StoreFor();
        store.SaveForWindowsUser(_key);
        store.SaveForPassword(_key, Password);
        store.SaveForRecoveryKey(_key, _recoveryKey);
    }

    private string Save(Action<KeyStore> save, string file)
    {
        save(StoreFor());
        return File.ReadAllText(Path.Combine(Keys, file));
    }

    // DataKey does not show its bytes, so compare what it unlocks.
    private void AssertSameKey(DataKey opened)
    {
        var path = Path.Combine(_folder, "same-key.db");

        using (new DbConnectionFactory(path, _key).OpenOrCreate())
        {
        }

        using var connection = new DbConnectionFactory(path, opened).Open();
        Assert.NotNull(connection);
    }

    private static void ForEachChangedByte(string path, int step, Action check)
    {
        var original = File.ReadAllBytes(path);

        for (var i = 0; i < original.Length; i += step)
        {
            var changed = (byte[])original.Clone();
            changed[i] = changed[i] == (byte)'A' ? (byte)'B' : (byte)'A';
            File.WriteAllBytes(path, changed);
            check();
        }

        File.WriteAllBytes(path, original);
    }

    // Stands in for DPAPI on Linux: it locks with a key that belongs to one user name.
    private sealed class FakeProtector(string user) : IKeyProtector
    {
        public string UserId => user;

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
            if (data.Length < 28)
            {
                throw new CryptographicException("Too short.");
            }

            var plain = new byte[data.Length - 28];
            using var aes = new AesGcm(UserKey(), 16);
            aes.Decrypt(data.AsSpan(0, 12), data.AsSpan(28), data.AsSpan(12, 16), plain);
            return plain;
        }

        private byte[] UserKey() => SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(user));
    }
}
