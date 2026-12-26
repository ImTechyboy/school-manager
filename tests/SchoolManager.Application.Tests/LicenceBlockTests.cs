using System.Reflection;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Domain.Licence;
using Xunit;

namespace SchoolManager.Application.Tests;

/// <summary>TASK-023 part 2: without a valid licence key, the shared permission check stops saving (RULE-16).</summary>
public sealed class LicenceBlockTests
{
    private static readonly CurrentUser Principal = new(2, "Principal", Role.Principal);

    private static IEnumerable<Permission> EveryAction() =>
        typeof(RolePermissions).Assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false } && type.IsAssignableTo(typeof(IAction)))
            .Select(type => (Permission)type.GetProperty(nameof(IAction.Permission), BindingFlags.Public | BindingFlags.Static)!
                .GetValue(null)!)
            .Distinct();

    // TEST-213
    [Fact]
    public void Without_a_key_every_action_built_so_far_is_stopped_unless_the_rule_allows_it()
    {
        var without = Principal with { Licence = new LicenceGate(() => false) };
        var with = Principal with { Licence = new LicenceGate(() => true) };
        var stopped = 0;

        foreach (var permission in EveryAction())
        {
            var usual = RolePermissions.Check(Principal, permission);
            var allowed = permission.Verb is Verb.View or Verb.Export
                || permission.Area is Area.Backup or Area.RestoreAndRecoveryKey or Area.PrincipalPasswordReset;

            Assert.Equal(usual.IsSuccess, RolePermissions.Check(with, permission).IsSuccess);

            var result = RolePermissions.Check(without, permission);

            if (!usual.IsSuccess || allowed)
            {
                Assert.Equal(usual.IsSuccess, result.IsSuccess);
                continue;
            }

            stopped++;
            Assert.False(result.IsSuccess);
            Assert.Equal(RolePermissions.NeedsLicence, result.Error!.Message);
        }

        Assert.True(stopped > 5);
        Assert.Equal(
            "This needs a valid licence key. You can still view, back up and export your data.", RolePermissions.NeedsLicence);
    }

    [Fact]
    public async Task Entering_a_key_still_works_without_one_and_then_everything_does()
    {
        var store = new Store();
        var gate = new LicenceGate(() => store.Saved);
        var user = Principal with { Licence = gate };
        var edit = new Permission(Area.FeeSetup, Verb.Edit);

        Assert.False(RolePermissions.Check(user, edit).IsSuccess);
        Assert.False(gate.IsValid);

        // The key is checked against a pair made here, never the app's.
        using var signer = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        var publicKey = Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo());
        var key = LicenceKey.Create("St. Mary's Public School", signer);

        var saved = await new SaveLicenceAction(store, publicKey).RunAsync(user, "St. Mary's Public School", key);

        Assert.True(saved.IsSuccess);
        Assert.True(gate.IsValid);
        Assert.True(RolePermissions.Check(user, edit).IsSuccess);
    }

    // BUG-162
    [Fact]
    public void A_key_that_could_not_be_read_is_asked_for_again()
    {
        var answers = new Queue<bool?>([null, true]);
        var gate = new LicenceGate(answers.Dequeue);

        Assert.False(gate.IsValid);
        Assert.True(gate.IsValid);
        Assert.True(gate.IsValid);
    }

    // BUG-160
    [Fact]
    public async Task A_new_school_name_is_checked_against_the_key_at_once()
    {
        var matches = true;
        var gate = new LicenceGate(() => matches);
        var user = Principal with { Licence = gate };
        Assert.True(gate.IsValid);

        matches = false;
        var profile = new SchoolProfile("New Name", null, "1 Road", null, "0141-222", null, null, null, null, null, null);
        var saved = await new SaveSchoolAction(new School()).RunAsync(user, profile, 1, null, nameConfirmed: true);

        Assert.True(saved.IsSuccess, saved.Error?.Message);
        Assert.False(gate.IsValid);
    }

    [Fact]
    public void A_user_with_no_gate_is_never_limited() =>
        Assert.True(RolePermissions.Check(Principal, new Permission(Area.FeeSetup, Verb.Edit)).IsSuccess);

    private sealed class School : ISchoolStore
    {
        public Result<SchoolPage> Read() => throw new InvalidOperationException("Not asked.");

        public Result<string?> ReadLicenceKey() => throw new InvalidOperationException("Not asked.");

        public Result Save(SchoolProfile profile, long version, LogoChange? logo, CurrentUser user) => Result.Success();
    }

    private sealed class Store : ILicenceStore
    {
        public bool Saved { get; private set; }

        public Result<(string SchoolName, string? Key)> ReadLicence() => Result.Success(("School", (string?)null));

        public Result SaveLicence(string schoolName, string licenceKey, CurrentUser user)
        {
            Saved = true;

            return Result.Success();
        }
    }
}
