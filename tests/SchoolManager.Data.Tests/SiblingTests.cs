using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Domain.Amounts;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>DEC-75: brothers and sisters who are in the school already.</summary>
public sealed class SiblingTests : FeeTests
{
    private const int Full = 12_000;
    private static readonly CurrentUser Clerk = new(1, "System", Role.AdmissionClerk);

    // TEST-249. Fees are due on the 10th of each month, 1,000 rupees. Seven of them are billed on 10 October.
    [Fact]
    public async Task Linking_and_removing_change_only_unbilled_fees_and_are_in_the_history()
    {
        var (a, b, c) = await School();
        On("2026-10-10");
        var alone = Fees(c);

        var linked = await Link(c, b);
        Assert.True(linked.Value.Saved);
        Assert.Equal([a, b, c], linked.Value.Everyone.Select(one => one.Id));

        Assert.Equal((Full, Full - (12 * 100), Full - (5 * 200)), (Total(a), Total(b), Total(c)));
        Assert.Equal(alone.Take(7), Fees(c).Take(7));
        Assert.Equal(1, Number("SELECT count(DISTINCT family_id) FROM student WHERE family_id IS NOT NULL;"));

        foreach (var id in new[] { a, b, c })
        {
            Assert.Equal(1, Number($"SELECT count(*) FROM audit_log WHERE action = 'LINK' AND entity = 'student' AND entity_id = {id} AND new_json LIKE '%siblings%' AND at LIKE '2026-10-10%';"));
        }

        On("2026-11-10");
        Assert.True((await new RemoveSiblingAction(_students).RunAsync(Clerk, c, b)).IsSuccess);

        // The middle one is alone. The youngest is the 2nd child from December.
        Assert.Equal((Full, Full - (8 * 100), Full - (1 * 200) - (4 * 100)), (Total(a), Total(b), Total(c)));
        Assert.Equal(0, Number($"SELECT count(*) FROM student WHERE id = {b} AND family_id IS NOT NULL;"));
        Assert.Equal(3, Number("SELECT count(*) FROM audit_log WHERE action = 'UNLINK' AND entity = 'student';"));

        // The last two: then nobody is a brother or sister.
        On("2026-12-10");
        Assert.True((await new RemoveSiblingAction(_students).RunAsync(Principal, a, c)).IsSuccess);
        Assert.Equal((Full, Full - (1 * 200) - (1 * 100)), (Total(a), Total(c)));
        Assert.Equal(0, Number($"SELECT count(*) FROM student WHERE id IN ({a}, {b}, {c}) AND family_id IS NOT NULL;"));

        var told = _students.Profile(b, new ProfileScope(null, true, false, false, true)).Value.History!;
        Assert.Contains(told, line => line.What == "Brother or sister removed" && line.Details.Any(detail => detail.StartsWith("Brothers and sisters: Asha Rao (", StringComparison.Ordinal)));
        Assert.Contains(told, line => line.What == "Linked to brothers and sisters");
    }

    [Fact]
    public async Task Two_groups_become_one_only_after_staff_saw_all_the_names()
    {
        var (a, b, c) = await School();
        var d = await Admit("2026-04-01", 11, "2018-01-01", c);
        var before = Rows("SELECT id || '|' || ifnull(family_id, '') FROM student;");

        var asked = (await Link(a, d)).Value;
        Assert.False(asked.Saved);
        Assert.Equal([a, b, c, d], asked.Everyone.Select(one => one.Id));
        Assert.False((await Link(a, d, [a, b, d])).Value.Saved);
        Assert.Equal(before, Rows("SELECT id || '|' || ifnull(family_id, '') FROM student;"));

        Assert.True((await Link(a, d, [d, c, b, a])).Value.Saved);
        Assert.Equal((Full, Full - 1200, Full - 2400, Full - 2400), (Total(a) , Total(b), BilledLater(c), BilledLater(d)));

        // What is linked already, or not there, is not linked again.
        Assert.False((await Link(a, d)).IsSuccess);
        Assert.False((await Link(a, a)).IsSuccess);
        Assert.False((await Link(a, 9999)).IsSuccess);
        Assert.False((await new RemoveSiblingAction(_students).RunAsync(Principal, a, a)).IsSuccess);
        Assert.False((await new RemoveSiblingAction(_students).RunAsync(Principal, a, 9999)).IsSuccess);
    }

    [Fact]
    public async Task The_same_phone_comes_first_and_the_group_itself_is_not_offered()
    {
        var (a, b, c) = await School();
        _pc.Execute($"UPDATE guardian SET phone = '9000011111', phone_digits = '9000011111' WHERE student_id = {c};");
        _pc.Execute($"UPDATE student SET search_text = search_text || ' zed' WHERE id IN ({b}, {c});");
        var d = await Admit("2026-04-01", 11, "2019-01-01");

        Assert.Equal([(d, true)], await Find(a, ""));
        Assert.Equal([(c, false)], await Find(a, "ZED"));
        Assert.Equal([(a, true), (b, true)], await Find(d, null));
        Assert.Equal([(b, true), (c, false)], await Find(d, "zed"));
        Assert.Empty(await Find(d, "nobody"));
    }

    [Fact]
    public async Task Only_those_who_may_edit_a_student_link_and_remove()
    {
        var (a, b, c) = await School();

        foreach (var role in new[] { Role.Accountant, Role.Receptionist, Role.Teacher })
        {
            var user = new CurrentUser(1, "System", role);
            Assert.Equal(AppErrorKind.Permission, (await new LinkSiblingAction(_students).RunAsync(user, a, c)).Error?.Kind);
            Assert.Equal(AppErrorKind.Permission, (await new LinkSiblingAction(_students).FindAsync(user, a, "")).Error?.Kind);
            Assert.Equal(AppErrorKind.Permission, (await new RemoveSiblingAction(_students).RunAsync(user, a, b)).Error?.Kind);
        }

        Assert.Equal(0, Number($"SELECT count(*) FROM student WHERE id = {c} AND family_id IS NOT NULL;"));
    }

    // TEST-252, the form. The import is in ImportTests.
    [Theory]
    [InlineData("José Müller", true)]
    [InlineData("आशा राव", true)]
    [InlineData("O’Brien-D'Souza", true)]
    [InlineData("ਗੁਰਪ੍ਰੀਤ", false)]
    [InlineData("علی", false)]
    [InlineData("Asha 😀", false)]
    public async Task Names_in_letters_that_cannot_be_printed_are_refused(string name, bool good)
    {
        var (a, _, _) = await School();
        var saved = _students.Read(a).Value;
        var edit = new EditStudentAction(_students, new NoPhotos(), _clock);
        var details = new StudentDetails("Asha", null, Date("2015-01-01"), Gender.Female, Date("2026-04-01"));
        ParentDetails[] parents = [new(ParentRelation.Father, "Mohan", "9876500000")];
        var admit = new AdmitStudentAction(_students, new NoPhotos(), _clock);

        Result[] all =
        [
            await admit.RunAsync(Principal, new Admission(details with { FullName = name }, parents, 11), true),
            await admit.RunAsync(Principal, new Admission(details with { NameHindi = name }, parents, 11), true),
            await admit.RunAsync(Principal, new Admission(details, [parents[0] with { Name = name }], 11), true),
            await edit.RunAsync(Principal, new StudentChange(a, saved.RowVersion, saved.Student with { FullName = name }, saved.Parents)),
        ];

        Assert.All(all, one => Assert.Equal(good ? null : StudentMessages.WrongLetters, one.Error?.Message));
    }

    // Two sisters, and a younger child who is not linked. The 2nd child gets 10 %, later ones 20 %.
    private async Task<(long A, long B, long C)> School()
    {
        await Save(Plan(1, "Tuition", 1000));
        var read = _setup.ReadSiblingDiscount().Value;
        Assert.True((await new SaveSiblingDiscountAction(_setup).RunAsync(
            Principal, read with { SecondChild = 1000, LaterChildren = 2000 })).Value.Saved);
        _pc.Execute("UPDATE app_setting SET value = 'KEEP_TO_YEAR_END' WHERE key = 'fees.sibling_leaves';");
        var a = await Admit("2026-04-01", born: "2014-01-01");
        var b = await Admit("2026-04-01", 11, "2015-01-01", a);
        return (a, b, await Admit("2026-04-01", born: "2016-01-01"));
    }

    private Task<Result<SiblingLink>> Link(long student, long other, long[]? agreed = null) =>
        new LinkSiblingAction(_students).RunAsync(Clerk, student, other, agreed);

    private async Task<List<(long, bool)>> Find(long student, string? text) =>
        (await new LinkSiblingAction(_students).FindAsync(Clerk, student, text)).Value.Select(one => (one.Student.Id, one.SamePhone)).ToList();

    private List<string> Fees(long student) => Rows($"SELECT net_paise || '|' || row_version FROM charge WHERE student_id = {student} ORDER BY due_date;");

    // What the year would cost at the price of its last month.
    private long BilledLater(long student) => 12 * Number($"SELECT net_paise / 100 FROM charge WHERE student_id = {student} ORDER BY due_date DESC LIMIT 1;");
}
