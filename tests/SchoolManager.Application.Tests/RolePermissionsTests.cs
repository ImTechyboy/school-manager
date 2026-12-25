using System.Reflection;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using Xunit;

namespace SchoolManager.Application.Tests;

public sealed class RolePermissionsTests
{
    private static readonly Role[] Columns =
        [Role.Principal, Role.Admin, Role.Accountant, Role.AdmissionClerk, Role.Receptionist, Role.Teacher];

    // The row names of ARCHITECTURE.md section 8, in the order of the table.
    private static readonly (string Name, Area Area)[] Rows =
    [
        ("Student details", Area.StudentDetails),
        ("Student documents and photo", Area.StudentDocuments),
        ("Mark a student as left", Area.StudentLeaving),
        ("Fees owed and receipts", Area.FeesOwedAndReceipts),
        ("Collect a fee", Area.FeeCollection),
        ("Change one receipt's split", Area.ReceiptSplit),
        ("Cancel a receipt", Area.ReceiptCancel),
        ("Cheque cleared or bounced", Area.ChequeStatus),
        ("Refund", Area.Refund),
        ("Discounts and removed fines", Area.Discounts),
        ("Fee setup and auto-fill mode", Area.FeeSetup),
        ("Daily book and expenses", Area.DailyBook),
        ("Count cash", Area.CashCount),
        ("Student attendance", Area.StudentAttendance),
        ("Staff attendance", Area.StaffAttendance),
        ("Machines and shifts", Area.MachinesAndShifts),
        ("Exam setup", Area.ExamSetup),
        ("Marks and remarks", Area.Marks),
        ("Medical, grace marks, final results, moving up", Area.FinalResults),
        ("Certificates and ID cards", Area.Certificates),
        ("Transfer Certificate with unpaid fees", Area.TransferCertificateWithDues),
        ("Transport", Area.Transport),
        ("Staff details", Area.StaffDetails),
        ("Salaries, advances and payslips", Area.Salaries),
        ("Users", Area.Users),
        ("Settings", Area.Settings),
        ("Backup", Area.Backup),
        ("Restore, new Recovery Key", Area.RestoreAndRecoveryKey),
        ("History", Area.History),
        ("Reset the principal's password", Area.PrincipalPasswordReset),
    ];

    // The cells that say more than letters.
    private static readonly Dictionary<string, string> Phrases = new()
    {
        ["-"] = "",
        ["V own classes"] = "V:OwnClasses",
        ["X any day"] = "X",
        ["X same day"] = "X:SameDay",
        ["E, and bounce after cleared"] = "E",
        ["C up to the limit"] = "C:UpToLimit",
        ["V C O, X same day"] = "V C O X:SameDay",
        ["C, reopen"] = "C R",
        ["V C, E 7 days, own classes"] = "V:OwnClasses C:OwnClasses E:OwnClassesSevenDays",
        ["V C E own subjects"] = "V:OwnSubjects C:OwnSubjects E:OwnSubjects",
        ["V C E, except Principal and Admin"] =
            "V:ExceptPrincipalAndAdmin C:ExceptPrincipalAndAdmin E:ExceptPrincipalAndAdmin",
        ["V E items marked A"] = "V:ItemsMarkedA E:ItemsMarkedA",
    };

    private static readonly Area[] MoneyAreas =
    [
        Area.FeesOwedAndReceipts, Area.FeeCollection, Area.ReceiptSplit, Area.ReceiptCancel, Area.ChequeStatus,
        Area.ChequeBounceAfterCleared, Area.Refund, Area.Discounts, Area.FeeSetup, Area.DailyBook, Area.CashCount,
        Area.Salaries, Area.TransferCertificateWithDues,
    ];

    private static IEnumerable<Permission> Every =>
        from area in Enum.GetValues<Area>()
        from verb in Enum.GetValues<Verb>()
        select new Permission(area, verb);

    // TEST-035
    [Fact]
    public void Every_role_and_permission_matches_the_approved_table()
    {
        var lines = DocumentTable();
        Assert.Equal(Rows.Select(row => row.Name), lines.Select(line => line[0]));
        var expected = new Dictionary<(Role, Permission), Grant>();

        for (var index = 0; index < Rows.Length; index++)
        {
            for (var column = 0; column < Columns.Length; column++)
            {
                var cell = lines[index][column + 1];

                foreach (var token in Phrases.GetValueOrDefault(cell, cell).Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    var parts = token.Split(':');
                    var verb = Enum.GetValues<Verb>()["VCEXAOR".IndexOf(parts[0], StringComparison.Ordinal)];
                    expected[(Columns[column], new Permission(Rows[index].Area, verb))] =
                        parts.Length == 1 ? Grant.Yes : Enum.Parse<Grant>(parts[1]);
                }

                if (cell == "E, and bounce after cleared")
                {
                    expected[(Columns[column], new Permission(Area.ChequeBounceAfterCleared, Verb.Edit))] = Grant.Yes;
                }
            }
        }

        foreach (var role in Enum.GetValues<Role>())
        {
            foreach (var permission in Every)
            {
                Assert.True(
                    expected.GetValueOrDefault((role, permission)) == RolePermissions.For(role, permission),
                    $"{role} {permission}: the table says {expected.GetValueOrDefault((role, permission))}, "
                    + $"the code says {RolePermissions.For(role, permission)}.");
            }
        }
    }

    // TEST-036
    [Fact]
    public void The_Admin_has_no_money_permission() =>
        Assert.All(
            Every.Where(permission => MoneyAreas.Contains(permission.Area)),
            permission => Assert.Equal(Grant.No, RolePermissions.For(Role.Admin, permission)));

    [Fact]
    public void The_Principal_has_every_permission_the_Admin_has() =>
        Assert.All(
            Every.Where(permission => RolePermissions.For(Role.Admin, permission) != Grant.No),
            permission => Assert.NotEqual(Grant.No, RolePermissions.For(Role.Principal, permission)));

    [Fact]
    public void A_refused_permission_gives_a_plain_result()
    {
        var clerk = new CurrentUser(5, "Ravi", Role.AdmissionClerk);

        var refused = RolePermissions.Check<CollectForTest>(clerk);
        var allowed = RolePermissions.Check<CollectForTest>(clerk with { Role = Role.Accountant });

        Assert.Equal(AppErrorKind.Permission, refused.Error?.Kind);
        Assert.Equal("You are not allowed to do this.", refused.Error?.Message);
        Assert.Equal(Grant.Yes, allowed.Value);
    }

    [Fact]
    public void Every_action_states_a_permission() =>
        Assert.Empty(ActionsWithoutPermission(typeof(RolePermissions).Assembly.GetTypes()));

    [Fact]
    public void An_action_without_a_permission_is_found() =>
        Assert.Equal(
            [typeof(ForgottenAction)],
            ActionsWithoutPermission([typeof(ForgottenAction), typeof(CollectForTest)]));

    // TEST-209: the ways an action could be written without stating its permission (BUG-050).
    [Fact]
    public void A_forgotten_action_is_found_however_it_is_written() =>
        Assert.Equal(
            [typeof(OneClass.UserActions), typeof(StaticClass.UserActions), typeof(CollectFee)],
            ActionsWithoutPermission([typeof(OneClass.UserActions), typeof(StaticClass.UserActions), typeof(CollectFee)]));

    // A class named ...Action or ...Actions, or with a RunAsync method, is an action
    // (ARCHITECTURE.md section 4), so it must implement IAction. A static class counts too.
    private static Type[] ActionsWithoutPermission(IEnumerable<Type> types) =>
        types.Where(type => type is { IsClass: true } and ({ IsAbstract: false } or { IsSealed: true })
                && (type.Name.EndsWith("Action", StringComparison.Ordinal)
                    || type.Name.EndsWith("Actions", StringComparison.Ordinal)
                    || type.GetMethods().Any(method => method.Name == "RunAsync"))
                && !type.IsAssignableTo(typeof(IAction)))
            .ToArray();

    private static string[][] DocumentTable()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);

        while (!File.Exists(Path.Combine(folder!.FullName, "SchoolManager.sln")))
        {
            folder = folder.Parent;
        }

        return File.ReadLines(Path.Combine(folder.FullName, "docs", "ARCHITECTURE.md"))
            .SkipWhile(line => !line.StartsWith("## 8.", StringComparison.Ordinal))
            .SkipWhile(line => !line.StartsWith("| Area |", StringComparison.Ordinal))
            .Skip(2)
            .TakeWhile(line => line.StartsWith('|'))
            .Select(line => line.Trim('|').Split('|').Select(cell => cell.Trim()).ToArray())
            .ToArray();
    }

    private sealed class ForgottenAction;

    private static class OneClass
    {
        public sealed class UserActions;
    }

    private static class StaticClass
    {
        public static class UserActions;
    }

    private sealed class CollectFee
    {
        public Task RunAsync() => Task.CompletedTask;
    }

    private sealed class CollectForTest : IAction
    {
        public static Permission Permission => new(Area.FeeCollection, Verb.Create);
    }
}
