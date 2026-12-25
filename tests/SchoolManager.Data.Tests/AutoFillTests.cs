using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Repositories;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TASK-029: the auto-fill mode and its percentages (UI-21, RULE-22).</summary>
public sealed class AutoFillTests : IDisposable
{
    private const string Types = "kind IN ('REGULAR', 'TRANSPORT')";

    private static readonly CurrentUser Principal = new(1, "System", Role.Principal);

    private readonly TestPc _pc = new("Sunrise School");
    private readonly FeePercents _percents = new(new SystemClock());
    private readonly UnitOfWorkFactory _work;

    public AutoFillTests() => _work = new UnitOfWorkFactory(_pc.Database, new SystemClock());

    public void Dispose() => _pc.Dispose();

    // TEST-081
    [Theory]
    [InlineData(Role.Principal, true, true)]
    [InlineData(Role.Accountant, true, false)]
    [InlineData(Role.Admin, false, false)]
    [InlineData(Role.AdmissionClerk, false, false)]
    [InlineData(Role.Receptionist, false, false)]
    [InlineData(Role.Teacher, false, false)]
    public async Task Only_the_principal_changes_the_mode_and_the_accountant_sees_it(Role role, bool sees, bool changes)
    {
        var user = new CurrentUser(1, "Test user", role);

        var read = await new ReadAutoFillAction(_work, _percents).RunAsync(user);
        var saved = await new SaveAutoFillAction(_work, _percents).RunAsync(user, await Now() with { Mode = SplitMode.Proportional });

        Assert.Equal((sees, changes), (read.IsSuccess, saved.IsSuccess));
        Assert.Equal(changes ? "B" : "A", Setting("fees.split_mode"));

        if (!changes)
        {
            Assert.Equal(AppErrorKind.Permission, saved.Error!.Kind);
        }
    }

    [Fact]
    public async Task Mode_C_saves_the_mode_and_every_percentage_with_the_history()
    {
        var now = await Now();
        Assert.Equal((SplitMode.PriorityOrder, 10), (now.Mode, now.OthersPercent));
        Assert.All(now.Types, type => Assert.Null(type.Percent));
        Assert.DoesNotContain(now.Types, type => type.Name is "Previous dues" or "Late fine" or "Bounce charge");

        await Save(ModeC(now, 5, 60, 35));

        var after = await Now();
        Assert.Equal((SplitMode.SchoolPercentages, 5), (after.Mode, after.OthersPercent));
        Assert.Equal([60, 35], after.Types.Take(2).Select(type => type.Percent));
        Assert.All(after.Types.Skip(2), type => Assert.Null(type.Percent));
        Assert.Equal((2, 2), (History("app_setting"), History("fee_head")));
        Assert.Contains("\"splitPercent\":60", _pc.Read<string>("SELECT new_json FROM audit_log WHERE entity = 'fee_head' ORDER BY id LIMIT 1;"));

        // Saving the same again writes nothing.
        await Save(after);
        Assert.Equal((2, 2), (History("app_setting"), History("fee_head")));
    }

    // TEST-080, for anything that gets past the screen.
    [Theory]
    [InlineData(10, 50, 35, "The percentages add up to 95%. They must total 100%.")]
    [InlineData(10, 50, 45, "The percentages add up to 105%. They must total 100%.")]
    [InlineData(-10, 60, 50, AutoFill.WrongPercent)]
    [InlineData(0, 101, -1, AutoFill.WrongPercent)]
    public async Task Percentages_that_do_not_total_100_save_nothing(int others, int first, int second, string message)
    {
        var saved = await new SaveAutoFillAction(_work, _percents).RunAsync(Principal, ModeC(await Now(), others, first, second));

        Assert.Equal(message, saved.Error?.Message);
        Assert.Equal(("A", 0), (Setting("fees.split_mode"), History("fee_head")));
    }

    [Fact]
    public async Task Modes_A_and_B_keep_the_percentages_for_later()
    {
        await Save(ModeC(await Now(), 10, 50, 40));

        await Save(ModeC(await Now(), 3, 1, 1) with { Mode = SplitMode.Proportional });

        var after = await Now();
        Assert.Equal((SplitMode.Proportional, 10), (after.Mode, after.OthersPercent));
        Assert.Equal([50, 40], after.Types.Take(2).Select(type => type.Percent));
    }

    // The edge case of the ticket.
    [Fact]
    public async Task A_fee_type_added_later_counts_in_Others()
    {
        await Save(ModeC(await Now(), 10, 50, 40));
        _pc.Execute("INSERT INTO fee_head (name, priority, created_at, created_by) VALUES ('Books', 99, '2026-12-25T09:00:00Z', 1);");

        var after = await Now();

        Assert.Equal(("Books", null), (after.Types[^1].Name, after.Types[^1].Percent));
        Assert.Null(after.Problem);
        Assert.True(AutoFillExample.Split(after, Money.FromRupees(1000))[^1] > Money.Zero);
    }

    [Fact]
    public async Task A_list_that_is_no_longer_current_saves_nothing_not_even_the_mode()
    {
        var old = ModeC(await Now(), 10, 50, 40);
        _pc.Execute($"UPDATE fee_head SET row_version = row_version + 1 WHERE {Types};");
        Assert.Equal(ConcurrentChange.Message, (await new SaveAutoFillAction(_work, _percents).RunAsync(Principal, old)).Error?.Message);

        old = ModeC(await Now(), 10, 50, 40);
        _pc.Execute("INSERT INTO fee_head (name, priority, created_at, created_by) VALUES ('Books', 99, '2026-12-25T09:00:00Z', 1);");
        Assert.Equal(ConcurrentChange.Message, (await new SaveAutoFillAction(_work, _percents).RunAsync(Principal, old)).Error?.Message);

        Assert.Equal(("A", 0, 0), (Setting("fees.split_mode"), History("fee_head"), History("app_setting")));
    }

    [Fact]
    public async Task A_hidden_fee_type_gives_up_its_percentage_at_the_next_save()
    {
        var now = await Now();
        await Save(ModeC(now, 10, 50, 40));
        _pc.Execute($"UPDATE fee_head SET is_active = 0 WHERE id = {now.Types[0].Id};");

        var after = await Now();
        Assert.DoesNotContain(after.Types, type => type.Id == now.Types[0].Id);
        Assert.Equal("The percentages add up to 50%. They must total 100%.", after.Problem);
        await Save(after with { OthersPercent = 60 });

        Assert.Equal(100, _pc.Read<long>($"SELECT sum(split_percent) + {Setting("fees.split_others_percent")} FROM fee_head;"));
    }

    [Fact]
    public void The_example_splits_like_the_worked_example_of_RULE_22()
    {
        int?[] percents = [50, 25, 15, null, null];
        AutoFill Of(SplitMode mode, int types) => new(
            mode, 10, percents.Take(types).Select((percent, i) => new AutoFillType(i + 1, $"T{i}", percent, 1)).ToList());
        long[] Split(SplitMode mode, int types, long rupees) =>
            [.. AutoFillExample.Split(Of(mode, types), Money.FromRupees(rupees)).Select(money => money.Paise / Money.PaisePerRupee)];

        Assert.Equal([2500, 1200, 300, 0], Split(SplitMode.PriorityOrder, 4, 4000));
        Assert.Equal([2128, 1021, 511, 340], Split(SplitMode.Proportional, 4, 4000));
        Assert.Equal([2000, 1000, 600, 400], Split(SplitMode.SchoolPercentages, 4, 4000));
        Assert.Equal([2500, 1200, 600, 400, 400], Split(SplitMode.SchoolPercentages, 5, 5100));
        Assert.Empty(Split(SplitMode.PriorityOrder, 0, 0));
    }

    private static AutoFill ModeC(AutoFill now, int others, int first, int second) => new(
        SplitMode.SchoolPercentages, others,
        now.Types.Select((type, i) => type with { Percent = i == 0 ? first : i == 1 ? second : null }).ToList());

    private async Task<AutoFill> Now()
    {
        var read = await new ReadAutoFillAction(_work, _percents).RunAsync(Principal);
        Assert.True(read.IsSuccess, read.Error?.Message);
        return read.Value;
    }

    private async Task Save(AutoFill settings)
    {
        var saved = await new SaveAutoFillAction(_work, _percents).RunAsync(Principal, settings);
        Assert.True(saved.IsSuccess, saved.Error?.Message);
    }

    private string Setting(string key) => _pc.Read<string>($"SELECT value FROM app_setting WHERE key = '{key}';");

    private int History(string entity) => (int)_pc.Read<long>($"SELECT count(*) FROM audit_log WHERE entity = '{entity}';");
}
