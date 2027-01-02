using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using SchoolManager.Domain.Licence;
using SchoolManager.LicenceMaker;
using Xunit;

namespace SchoolManager.Domain.Tests;

/// <summary>TEST-054, TEST-055 and the TASK-019 rule that no private key is in the build.</summary>
public sealed class LicenceTests : IDisposable
{
    private const string School = "St. Mary's Public School";

    private readonly ECDsa _signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    private string PublicKey => Convert.ToBase64String(_signer.ExportSubjectPublicKeyInfo());

    public void Dispose() => _signer.Dispose();

    [Fact]
    public void A_good_key_is_accepted() =>
        Assert.True(LicenceKey.IsValid(LicenceKey.Create(School, _signer), School, PublicKey));

    [Theory]
    [InlineData("  St. Mary's Public School  ")]
    [InlineData("ST. MARY'S PUBLIC SCHOOL")]
    [InlineData("st. mary's   public\tschool")]
    public void Spaces_and_capital_letters_in_the_name_are_ignored(string typed) =>
        Assert.True(LicenceKey.IsValid(LicenceKey.Create(School, _signer), typed, PublicKey));

    [Fact]
    public void A_Hindi_name_works_however_it_was_typed()
    {
        // The same letter as one character, and as a letter with a dot under it.
        var key = LicenceKey.Create("\u095B\u093F\u0932\u093E विद्यालय", _signer);

        Assert.True(LicenceKey.IsValid(key, " \u091C\u093C\u093F\u0932\u093E  विद्यालय ", PublicKey));
        Assert.False(LicenceKey.IsValid(key, "जिला विद्यालय", PublicKey));
    }

    [Fact]
    public void A_key_pasted_over_two_lines_is_accepted()
    {
        var key = LicenceKey.Create(School, _signer);

        Assert.True(LicenceKey.IsValid($"  {key[..40]}\r\n{key[40..]} ", School, PublicKey));
    }

    [Fact]
    public void A_key_with_any_one_character_changed_is_refused()
    {
        var key = LicenceKey.Create(School, _signer);

        for (var i = 0; i < key.Length; i++)
        {
            foreach (var other in new[] { 'A', 'B', '_' }.Where(c => c != key[i]))
            {
                var changed = key[..i] + other + key[(i + 1)..];

                Assert.False(LicenceKey.IsValid(changed, School, PublicKey), $"Accepted a change at {i}.");
            }
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("not a key")]
    [InlineData("a.b.c")]
    [InlineData("!!!!.????")]
    public void Text_that_is_not_a_key_is_refused(string? key) =>
        Assert.False(LicenceKey.IsValid(key, School, PublicKey));

    [Fact]
    public void Another_schools_key_is_refused() =>
        Assert.False(LicenceKey.IsValid(LicenceKey.Create("Another School", _signer), School, PublicKey));

    [Fact]
    public void A_key_signed_by_someone_else_is_refused()
    {
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        Assert.False(LicenceKey.IsValid(LicenceKey.Create(School, other), School, PublicKey));
    }

    // The Product Owner's test pair (DEC-35). It works only for this made-up name.
    private const string TestSchool = "School Manager Test School";

    private const string TestKey =
        "AVNjaG9vbCBNYW5hZ2VyIFRlc3QgU2Nob29s.P5isBZtsj4En5-8gvGelfgUgeR9mk9jZJ1OEz5bfD8o5myDcXSK3dzMhem7js105kbx2k6-jZS4bvTHTDE4whw";

    // TEST-212
    [Fact]
    public void The_apps_public_key_accepts_the_test_key_for_the_test_school_only()
    {
        using var appKey = ECDsa.Create();
        appKey.ImportSubjectPublicKeyInfo(Convert.FromBase64String(LicenceKey.AppPublicKey), out _);

        Assert.Equal(256, appKey.KeySize);
        Assert.True(LicenceKey.IsValid(TestKey, TestSchool));
        Assert.True(LicenceKey.IsValid(TestKey, "  school manager TEST school "));
        Assert.False(LicenceKey.IsValid(TestKey, School));
        Assert.False(LicenceKey.IsValid(TestKey, ""));
        Assert.False(LicenceKey.IsValid(LicenceKey.Create(TestSchool, _signer), TestSchool));
    }

    [Theory]
    [InlineData("St. Mary's Senior School", true)]
    [InlineData("St Mary's Public School", true)]
    [InlineData("", true)]
    [InlineData(School, false)]
    [InlineData("  ST. MARY'S  public school ", false)]
    public void The_app_warns_before_a_name_change_that_would_stop_the_key(string newName, bool warns) =>
        Assert.Equal(warns, LicenceKey.NameChangeNeedsWarning(
            LicenceKey.Create(School, _signer), School, newName, PublicKey));

    // BUG-054
    [Fact]
    public void A_key_of_another_version_is_refused()
    {
        byte[] payload = [2, .. Encoding.UTF8.GetBytes(School)];
        var signature = _signer.SignData(payload, HashAlgorithmName.SHA256);
        var key = Base64Url.EncodeToString(payload) + "." + Base64Url.EncodeToString(signature);

        Assert.False(LicenceKey.IsValid(key, School, PublicKey));
    }

    // TASK-093 (DEC-161): the paid-until date in a version 2 key. Nothing is locked on it.
    private static readonly DateOnly FirstDay = new(2020, 1, 1);

    private static readonly DateOnly LastDay = new(2199, 6, 6);

    private static readonly DateOnly NormalDay = new(2027, 3, 31);

    private static byte[] PayloadOf(string key) => Base64Url.DecodeFromChars(key.Split('.')[0]);

    [Fact]
    public void A_version_1_key_is_accepted_as_before_and_has_no_paid_until_date()
    {
        var key = LicenceKey.Create(School, _signer);

        Assert.Equal(1, PayloadOf(key)[0]);
        Assert.True(LicenceKey.IsValid(key, School, PublicKey));
        Assert.Null(LicenceKey.PaidUntil(key, School, PublicKey));
    }

    [Theory]
    [InlineData(2020, 1, 1)]
    [InlineData(2027, 3, 31)]
    [InlineData(2199, 6, 6)]
    public void A_version_2_key_is_accepted_and_gives_back_its_date(int year, int month, int day)
    {
        var date = new DateOnly(year, month, day);
        var key = LicenceKey.Create(School, date, _signer);

        Assert.True(LicenceKey.IsValid(key, School, PublicKey));
        Assert.True(LicenceKey.IsValid(key, "  ST. MARY'S   public school ", PublicKey));
        Assert.Equal(date, LicenceKey.PaidUntil(key, School, PublicKey));
        Assert.False(LicenceKey.IsValid(key, "Another School", PublicKey));
        Assert.Null(LicenceKey.PaidUntil(key, "Another School", PublicKey));
    }

    [Fact]
    public void A_version_2_key_works_for_a_Hindi_name_however_it_was_typed()
    {
        var key = LicenceKey.Create("\u095B\u093F\u0932\u093E विद्यालय", NormalDay, _signer);

        Assert.True(LicenceKey.IsValid(key, " \u091C\u093C\u093F\u0932\u093E  विद्यालय ", PublicKey));
        Assert.Equal(NormalDay, LicenceKey.PaidUntil(key, " \u091C\u093C\u093F\u0932\u093E  विद्यालय ", PublicKey));
        Assert.False(LicenceKey.IsValid(key, "जिला विद्यालय", PublicKey));
    }

    // BUG-860: the stored bytes, not only the date that comes back.
    [Fact]
    public void The_date_is_stored_as_two_bytes_of_days_since_1_January_2020()
    {
        var first = PayloadOf(LicenceKey.Create(School, FirstDay, _signer));
        var last = PayloadOf(LicenceKey.Create(School, LastDay, _signer));
        var normal = PayloadOf(LicenceKey.Create(School, NormalDay, _signer));
        var days = NormalDay.DayNumber - FirstDay.DayNumber;

        Assert.Equal([2, 0, 0], first[..3]);
        Assert.Equal([2, 255, 255], last[..3]);
        Assert.Equal([2, (byte)(days >> 8), (byte)(days & 0xFF)], normal[..3]);
        Assert.Equal(Encoding.UTF8.GetBytes(School), normal[3..]);
        Assert.Equal(65535, LastDay.DayNumber - FirstDay.DayNumber);
    }

    [Fact]
    public void A_version_2_key_with_any_one_character_changed_is_refused()
    {
        var key = LicenceKey.Create(School, NormalDay, _signer);

        for (var i = 0; i < key.Length; i++)
        {
            foreach (var other in new[] { 'A', 'B', '_' }.Where(c => c != key[i]))
            {
                var changed = key[..i] + other + key[(i + 1)..];

                Assert.False(LicenceKey.IsValid(changed, School, PublicKey), $"Accepted a change at {i}.");
                Assert.Null(LicenceKey.PaidUntil(changed, School, PublicKey));
            }
        }
    }

    [Fact]
    public void A_date_changed_in_the_payload_without_a_new_signature_is_refused()
    {
        var key = LicenceKey.Create(School, NormalDay, _signer);
        var payload = PayloadOf(key);
        payload[2]++;
        var forged = Base64Url.EncodeToString(payload) + "." + key.Split('.')[1];

        Assert.False(LicenceKey.IsValid(forged, School, PublicKey));
    }

    [Theory]
    [InlineData(2019, 12, 31)]
    [InlineData(2199, 6, 7)]
    public void A_key_with_a_date_outside_the_range_cannot_be_made(int year, int month, int day) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => LicenceKey.Create(School, new DateOnly(year, month, day), _signer));

    [Fact]
    public void A_version_2_key_with_a_past_date_is_still_valid_and_the_app_allows_what_a_valid_key_allows()
    {
        var key = LicenceKey.Create(School, new DateOnly(2020, 1, 2), _signer);
        var valid = LicenceKey.IsValid(key, School, PublicKey);

        Assert.True(valid);
        Assert.True(LicenceKey.Allows(valid, LicenceUse.ChangeSchoolData));
        Assert.False(LicenceKey.NameChangeNeedsWarning(key, School, "  st. mary's public SCHOOL", PublicKey));
        Assert.True(LicenceKey.NameChangeNeedsWarning(key, School, "Another School", PublicKey));
    }

    [Fact]
    public void A_payload_of_version_3_and_a_version_2_payload_under_4_bytes_are_refused()
    {
        byte[][] payloads =
        [
            [3, 0, 0, .. Encoding.UTF8.GetBytes(School)],
            [3, .. Encoding.UTF8.GetBytes(School)],
            [2, 0, 0],
            [2, 0],
            [2],
        ];

        foreach (var payload in payloads)
        {
            var signature = _signer.SignData(payload, HashAlgorithmName.SHA256);
            var key = Base64Url.EncodeToString(payload) + "." + Base64Url.EncodeToString(signature);

            Assert.False(LicenceKey.IsValid(key, School, PublicKey));
            Assert.Null(LicenceKey.PaidUntil(key, School, PublicKey));
        }
    }

    [Fact]
    public void LicenceMaker_makes_a_version_1_key_without_a_date_and_a_version_2_key_with_one()
    {
        var folder = Directory.CreateTempSubdirectory("licence-").FullName;

        try
        {
            var file = Path.Combine(folder, "private.pem");
            var publicKey = Maker.NewKeys(file);

            var plain = Maker.MakeKey(file, School);
            var dated = Maker.MakeKey(file, School, Maker.ParsePaidUntil("2027-03-31"));

            Assert.True(LicenceKey.IsValid(plain, School, publicKey));
            Assert.Null(LicenceKey.PaidUntil(plain, School, publicKey));
            Assert.True(LicenceKey.IsValid(dated, School, publicKey));
            Assert.Equal(NormalDay, LicenceKey.PaidUntil(dated, School, publicKey));

            foreach (var bad in new[] { "", "31-03-2027", "2027-3-31", "2027-02-30", "tomorrow", "2019-12-31", "2199-06-07" })
            {
                var message = Assert.Throws<ArgumentException>(() => Maker.ParsePaidUntil(bad)).Message;

                Assert.StartsWith("The paid-until date must be", message);
            }

            Assert.Equal(FirstDay, Maker.ParsePaidUntil("2020-01-01"));
            Assert.Equal(LastDay, Maker.ParsePaidUntil("2199-06-06"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void There_is_no_warning_without_a_working_key() =>
        Assert.False(LicenceKey.NameChangeNeedsWarning(null, School, "New Name", PublicKey));

    [Theory]
    [InlineData(LicenceUse.PracticeMode, true)]
    [InlineData(LicenceUse.ViewSchoolData, true)]
    [InlineData(LicenceUse.BackUp, true)]
    [InlineData(LicenceUse.Export, true)]
    [InlineData(LicenceUse.LogIn, true)]
    [InlineData(LicenceUse.RestoreBackup, true)]
    [InlineData(LicenceUse.EnterLicenceKey, true)]
    [InlineData(LicenceUse.ChangeSchoolData, false)]
    public void Without_a_key_school_data_cannot_be_changed(LicenceUse use, bool allowed)
    {
        Assert.Equal(allowed, LicenceKey.Allows(false, use));
        Assert.True(LicenceKey.Allows(true, use));
    }

    [Fact]
    public void LicenceMaker_makes_keys_that_the_new_public_key_accepts()
    {
        var folder = Directory.CreateTempSubdirectory("licence-").FullName;

        try
        {
            var file = Path.Combine(folder, "private.pem");
            var publicKey = Maker.NewKeys(file);

            Assert.True(LicenceKey.IsValid(Maker.MakeKey(file, School), School, publicKey));
            Assert.Throws<IOException>(() => Maker.NewKeys(file));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // TASK-080: the steps behind the licence maker window give the same keys as the command line.
    [Fact]
    public void The_licence_maker_window_steps_match_the_command_line_and_speak_plainly()
    {
        var folder = Directory.CreateTempSubdirectory("licence मेकर ").FullName;

        try
        {
            var file = Path.Combine(folder, "private key.pem");

            Assert.Equal("Tick \"I understand\" first.", MakerSteps.NewKeyPair(file, understood: false).Text);
            var pair = MakerSteps.NewKeyPair(file, understood: true);
            Assert.True(pair.Worked);
            Assert.False(MakerSteps.NewKeyPair(file, understood: true).Worked);

            var typed = "  सेंट   मैरी  Public SCHOOL ";
            var made = MakerSteps.MakeKey(file, typed);

            Assert.True(made.Worked);
            Assert.True(LicenceKey.IsValid(Maker.MakeKey(file, "सेंट मैरी public school"), "सेंट मैरी Public School", pair.Text));
            Assert.True(LicenceKey.IsValid(made.Text, "सेंट मैरी Public School", pair.Text));
            Assert.False(LicenceKey.IsValid(made.Text, "Another School", pair.Text));
            Assert.Equal("सेंट मैरी Public SCHOOL", MakerSteps.CleanName(typed));

            Assert.Equal("Choose the private key file first.", MakerSteps.MakeKey("", School).Text);
            Assert.Equal("Type the school name.", MakerSteps.MakeKey(file, "   ").Text);

            var notKey = Path.Combine(folder, "empty.pem");
            File.WriteAllText(notKey, "");
            Assert.Equal("That file is not a private key.", MakerSteps.MakeKey(notKey, School).Text);

            MakerSteps.Remember(file, folder);
            Assert.Equal(file, MakerSteps.Recall(folder));
            Assert.DoesNotContain("PRIVATE", File.ReadAllText(MakerSteps.RememberFile(folder)), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void The_licence_maker_window_is_in_the_solution_and_never_in_the_installer()
    {
        var root = ProjectRoot();

        Assert.Contains("LicenceMakerWindow.csproj", File.ReadAllText(Path.Combine(root, "SchoolManager.sln")), StringComparison.Ordinal);
        Assert.Contains("*LicenceMaker*", File.ReadAllText(Path.Combine(root, "build", "publish-app.ps1")), StringComparison.Ordinal);
        Assert.Contains("*LicenceMaker*", File.ReadAllText(Path.Combine(root, "installer", "SchoolManager.iss")), StringComparison.Ordinal);
    }

    [Fact]
    public void LicenceMaker_refuses_a_private_key_inside_the_project()
    {
        var file = Path.Combine(ProjectRoot(), "tools", "private.pem");

        Assert.Throws<ArgumentException>(() => Maker.NewKeys(file));
        Assert.Throws<ArgumentException>(() => Maker.MakeKey(file, School));
        Assert.False(File.Exists(file));
    }

    [Fact]
    public void No_private_key_is_in_the_project_or_the_build()
    {
        var found = FilesToSearch().Where(file => HoldsPrivateKey(File.ReadAllBytes(file))).ToArray();

        Assert.True(found.Length == 0, "A private key is in: " + string.Join(", ", found));
    }

    [Fact]
    public void The_search_finds_a_private_key_in_each_form()
    {
        Assert.True(HoldsPrivateKey(Encoding.ASCII.GetBytes(_signer.ExportPkcs8PrivateKeyPem())));
        Assert.True(HoldsPrivateKey(Encoding.ASCII.GetBytes(_signer.ExportECPrivateKeyPem())));
        Assert.True(HoldsPrivateKey(_signer.ExportPkcs8PrivateKey()));
        Assert.True(HoldsPrivateKey(_signer.ExportECPrivateKey()));
        Assert.True(HoldsPrivateKey(Encoding.Unicode.GetBytes(Convert.ToBase64String(_signer.ExportPkcs8PrivateKey()))));
        Assert.False(HoldsPrivateKey(_signer.ExportSubjectPublicKeyInfo()));
    }

    // Every file of the project, and the built parts beside this test. The test's own file is left
    // out, because it holds the patterns being searched for.
    private static IEnumerable<string> FilesToSearch()
    {
        var root = ProjectRoot();
        var project = new[] { "src", "tools", "tests", "build", "schema" }
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(root, folder), "*", SearchOption.AllDirectories))
            .Where(file => !Path.GetRelativePath(root, file)
                .Split(Path.DirectorySeparatorChar)
                .Any(part => part is "bin" or "obj" or "TestResults"));

        return project.Concat(Directory.EnumerateFiles(AppContext.BaseDirectory, "SchoolManager*.dll")
            .Concat(Directory.EnumerateFiles(AppContext.BaseDirectory, "LicenceMaker.dll"))
            .Where(file => !file.EndsWith(".Tests.dll", StringComparison.Ordinal)));
    }

    private static bool HoldsPrivateKey(byte[] content)
    {
        // Put together here so that this file does not match itself.
        var words = "PRIVATE " + "KEY-----";
        // The fixed first bytes of a P-256 private key in its two usual layouts.
        byte[] pkcs8 = [0x02, 0x01, 0x00, 0x30, 0x13, 0x06, 0x07, 0x2A, 0x86, 0x48, 0xCE, 0x3D, 0x02, 0x01];
        byte[] sec1 = [0x02, 0x01, 0x01, 0x04, 0x20];
        string[] base64 = ["AgEAMBMG" + "ByqGSM49", "MHcCAQEE" + "I"];

        var texts = base64.Append(words).ToArray();
        ReadOnlySpan<byte> bytes = content;

        foreach (var text in texts)
        {
            if (bytes.IndexOf(Encoding.ASCII.GetBytes(text)) >= 0 || bytes.IndexOf(Encoding.Unicode.GetBytes(text)) >= 0)
            {
                return true;
            }
        }

        return bytes.IndexOf(pkcs8) >= 0 || bytes.IndexOf(sec1) >= 0;
    }

    private static string ProjectRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "SchoolManager.sln")))
            {
                return folder.FullName;
            }
        }

        throw new DirectoryNotFoundException("SchoolManager.sln was not found above the test folder.");
    }
}
