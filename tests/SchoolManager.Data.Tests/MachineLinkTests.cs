using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Attendance;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TEST-187, TEST-188, TEST-149 to TEST-151: the timer job, the switch of the Principal, the banner and the Review list (TASK-078 part 2).</summary>
public sealed class MachineLinkTests : IDisposable
{
    private readonly LoginSchool _school = new();
    private readonly Link _link = new();
    private readonly MachineReadGate _gate = new();
    private readonly long _staff;
    private readonly long _machine;

    public MachineLinkTests()
    {
        _staff = new AddStaffAction(_school.Data, _school.Clock).RunAsync(
            Who("principal"), new StaffDetails("Sunita Verma", null, "Teacher", null, null, null, new DateOnly(2020, 4, 1))).GetAwaiter().GetResult().Value;
        _machine = new SaveMachineAction(_school.Data, _school.Clock).RunAsync(Who("admin"), null, new MachineDetails("Gate", "127.0.0.1", 5005)).GetAwaiter().GetResult().Value;
        Assert.True(new SaveMachineLinkAction(_school.Data, _school.Clock).RunAsync(Who("admin"), _machine, new MachineLinkSettings(GetFromMachineAction.LanCodeText, 1, 5)).GetAwaiter().GetResult().IsSuccess);
        Assert.True(new MatchMachineUserAction(_school.Data, _school.Clock).RunAsync(Who("principal"), _machine, "5", _staff).GetAwaiter().GetResult().IsSuccess);
    }

    public void Dispose() => _school.Dispose();

    private DateOnly Today => _school.Clock.Today;

    private CurrentUser Who(string username)
    {
        var row = _school.Data.Run(unit => Result.Success(unit.Users.List())).Value.Single(user => user.Username == username);
        return new CurrentUser(row.Id, row.DisplayName, row.Role);
    }

    private static DateTime At(DateOnly day, string time) => day.ToDateTime(TimeOnly.Parse(time, System.Globalization.CultureInfo.InvariantCulture));

    private MachineLinkRow LinkRow(long? id = null) =>
        _school.Data.Run(unit => Result.Success(unit.Attendance.MachineLinks())).Value.Single(one => one.MachineId == (id ?? _machine));

    private Task<Result> SwitchLink(string who, bool on) => new SetMachineLinkAction(_school.Data, _school.Clock).RunAsync(Who(who), _machine, on);

    private MachineJob Job() => new(_school.Data, new GetFromMachineAction(_school.Data, _link, _gate, _school.Clock), _school.Clock);

    [Fact]
    public async Task Only_the_principal_switches_the_link_on_and_off()
    {
        foreach (var who in new[] { "admin", "accountant", "reception", "admissions" })
        {
            var refused = await SwitchLink(who, true);
            Assert.False(refused.IsSuccess, who);
        }

        Assert.False(LinkRow().LinkOn);
        Assert.True((await SwitchLink("principal", true)).IsSuccess);
        Assert.True(LinkRow().LinkOn);
        Assert.Equal(1, _school.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'attendance_machine' AND action = 'EDIT' AND new_json LIKE '%\"linkOn\":true%';"));
        Assert.True((await SwitchLink("principal", false)).IsSuccess);
        Assert.False(LinkRow().LinkOn);
    }

    [Fact]
    public async Task The_link_cannot_be_switched_on_for_a_machine_that_is_off_has_no_address_or_is_read_from_files()
    {
        _school.Execute($"UPDATE attendance_machine SET is_active = 0 WHERE id = {_machine};");
        Assert.Equal(MachineLinkRules.OffMachine, (await SwitchLink("principal", true)).Error!.Message);
        _school.Execute($"UPDATE attendance_machine SET is_active = 1, port = NULL WHERE id = {_machine};");
        Assert.Equal(MachineLinkRules.NeedsAddress, (await SwitchLink("principal", true)).Error!.Message);
        _school.Execute($"UPDATE attendance_machine SET port = 5005, adapter_code = 'FILE_ONLY' WHERE id = {_machine};");
        Assert.Equal(MachineLinkRules.NotOnNetwork, (await SwitchLink("principal", true)).Error!.Message);
    }

    [Fact]
    public async Task A_new_address_or_port_switches_the_link_off_and_a_new_name_does_not()
    {
        await SwitchLink("principal", true);
        var save = new SaveMachineAction(_school.Data, _school.Clock);

        await save.RunAsync(Who("admin"), _machine, new MachineDetails("Front gate", "127.0.0.1", 5005));
        Assert.True(LinkRow().LinkOn);

        Assert.True((await save.RunAsync(Who("admin"), _machine, new MachineDetails("Front gate", "127.0.0.2", 5005))).IsSuccess);
        Assert.False(LinkRow().LinkOn);

        await SwitchLink("principal", true);
        await save.RunAsync(Who("principal"), _machine, new MachineDetails("Front gate", "127.0.0.2", 5006));
        Assert.False(LinkRow().LinkOn);
    }

    [Fact]
    public async Task Changing_how_a_machine_is_read_checks_the_numbers_and_a_file_machine_has_its_link_off()
    {
        var save = new SaveMachineLinkAction(_school.Data, _school.Clock);
        await SwitchLink("principal", true);

        Assert.Equal(MachineLinkRules.WrongMinutes, (await save.RunAsync(Who("admin"), _machine, new MachineLinkSettings(GetFromMachineAction.LanCodeText, 1, 0))).Error!.Message);
        Assert.Equal(MachineLinkRules.WrongMinutes, (await save.RunAsync(Who("admin"), _machine, new MachineLinkSettings(GetFromMachineAction.LanCodeText, 1, 61))).Error!.Message);
        Assert.Equal(MachineLinkRules.WrongNumber, (await save.RunAsync(Who("admin"), _machine, new MachineLinkSettings(GetFromMachineAction.LanCodeText, 0, 5))).Error!.Message);
        Assert.Equal(MachineLinkRules.WrongType, (await save.RunAsync(Who("admin"), _machine, new MachineLinkSettings("OTHER", 1, 5))).Error!.Message);
        Assert.False((await save.RunAsync(Who("reception"), _machine, new MachineLinkSettings(GetFromMachineAction.LanCodeText, 1, 10))).IsSuccess);

        Assert.True((await save.RunAsync(Who("admin"), _machine, new MachineLinkSettings(GetFromMachineAction.LanCodeText, 7, 10))).IsSuccess);
        Assert.Equal((7, 10, true), (LinkRow().MachineNumber, LinkRow().CheckMinutes, LinkRow().LinkOn));

        Assert.True((await save.RunAsync(Who("admin"), _machine, new MachineLinkSettings(MachineLinkRules.FileCode, 7, 10))).IsSuccess);
        Assert.False(LinkRow().LinkOn);
    }

    [Fact]
    public void A_machine_is_due_only_when_its_link_is_on_and_its_minutes_have_passed()
    {
        var now = new DateTimeOffset(2027, 3, 10, 9, 0, 0, TimeSpan.Zero);
        MachineRow Machine(long id, string adapter = GetFromMachineAction.LanCodeText, bool active = true, string? ip = "127.0.0.1", int? port = 5005) =>
            new(id, new MachineDetails($"M{id}", ip, port), adapter, active, null, 1);
        MachineLinkRow Link(long id, bool on = true, int minutes = 5) => new(id, 1, minutes, on, null, null, null, 0, null);

        var machines = new[] { Machine(1), Machine(2), Machine(3, active: false), Machine(4, adapter: "FILE_ONLY"), Machine(5, ip: null), Machine(6, port: null), Machine(7) };
        var links = new[] { Link(1), Link(2, on: false), Link(3), Link(4), Link(5), Link(6), Link(7, minutes: 10) };

        Assert.Equal([1L, 7L], MachineJob.Due(machines, links, new Dictionary<long, DateTimeOffset>(), now));
        Assert.Equal([1L], MachineJob.Due(machines, links, new Dictionary<long, DateTimeOffset> { [1] = now.AddMinutes(-5), [7] = now.AddMinutes(-9) }, now));
        Assert.Empty(MachineJob.Due(machines, links, new Dictionary<long, DateTimeOffset> { [1] = now.AddMinutes(-4), [7] = now.AddMinutes(-9) }, now));

        // The clock of the PC was put back after the last try (BUG-477): the machine is read again at once.
        Assert.Equal([1L, 7L], MachineJob.Due(machines, links, new Dictionary<long, DateTimeOffset> { [1] = now.AddHours(3), [7] = now.AddMinutes(1) }, now));
    }

    [Fact]
    public async Task A_new_address_says_in_the_history_that_the_link_was_switched_off_and_the_boxes_are_checked_in_one_place()
    {
        await SwitchLink("principal", true);
        var saved = await new SaveMachineAction(_school.Data, _school.Clock).RunAsync(Who("admin"), _machine, new MachineDetails("Gate", "127.0.0.2", 5005));
        Assert.True(saved.IsSuccess);
        Assert.False(LinkRow().LinkOn);
        Assert.Equal(1, _school.Read<long>(
            "SELECT count(*) FROM audit_log WHERE entity = 'attendance_machine' AND action = 'EDIT' AND old_json LIKE '%\"linkOn\":true%' AND new_json LIKE '%\"linkOn\":false%';"));

        Assert.Null(MachineLinkRules.Problem(new MachineLinkSettings(GetFromMachineAction.LanCodeText, 1, 5)));
        Assert.Equal(MachineLinkRules.WrongMinutes, MachineLinkRules.Problem(new MachineLinkSettings(GetFromMachineAction.LanCodeText, 1, 99)));
        Assert.Equal(MachineLinkRules.WrongNumber, MachineLinkRules.Problem(new MachineLinkSettings(MachineLinkRules.FileCode, 0, 5)));
    }

    [Fact]
    public async Task The_banner_also_shows_the_warning_of_a_machine_that_holds_fewer_punches()
    {
        await SwitchLink("principal", true);
        _link.Punches = [new(At(Today.AddDays(-1), "08:05:00"), "5", "01000090"), new(At(Today.AddDays(-1), "14:00:00"), "5", "01000090")];
        var read = new GetFromMachineAction(_school.Data, _link, _gate, _school.Clock);
        await read.RunAsync(Who("principal"), _machine, TestContext.Current.CancellationToken);
        _link.Punches = [_link.Punches[0]];
        await read.RunAsync(Who("principal"), _machine, TestContext.Current.CancellationToken);
        await read.RunAsync(Who("principal"), _machine, TestContext.Current.CancellationToken);

        var shown = (await new ReadLinkAlertsAction(_school.Data).RunAsync(Who("principal"))).Value;
        Assert.Single(shown);
        Assert.Contains("fewer punches", shown[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_job_reads_a_machine_that_is_on_each_time_its_minutes_pass_and_never_before_the_principal_switches_it_on()
    {
        _link.Punches = [new(At(Today.AddDays(-1), "08:05:00"), "5", "01000090")];
        var job = Job();

        Assert.Equal(0, await job.TickAsync(Who("principal"), TestContext.Current.CancellationToken));
        Assert.Equal(0, _link.Calls);

        await SwitchLink("principal", true);
        Assert.Equal(1, await job.TickAsync(Who("principal"), TestContext.Current.CancellationToken));
        Assert.Equal(1, Count<long>("SELECT count(*) FROM raw_punches;"));

        _school.Clock.UtcNow = _school.Clock.UtcNow.AddMinutes(4);
        Assert.Equal(0, await job.TickAsync(Who("principal"), TestContext.Current.CancellationToken));

        _school.Clock.UtcNow = _school.Clock.UtcNow.AddMinutes(1);
        _link.Punches = [.. _link.Punches, new(At(Today.AddDays(-1), "14:01:00"), "5", "01000000")];
        Assert.Equal(1, await job.TickAsync(Who("principal"), TestContext.Current.CancellationToken));
        Assert.Equal((2, 2), (_link.Calls, (int)Count<long>("SELECT count(*) FROM raw_punches;")));
    }

    [Fact]
    public async Task The_cable_pulled_and_plugged_back_the_missed_punches_come_by_themselves()
    {
        await SwitchLink("principal", true);
        var job = Job();
        _link.Punches = [new(At(Today.AddDays(-2), "08:05:00"), "5", "01000090")];
        await job.TickAsync(Who("principal"), TestContext.Current.CancellationToken);

        _link.Failure = "The machine did not answer.";
        _school.Clock.UtcNow = _school.Clock.UtcNow.AddMinutes(5);
        await job.TickAsync(Who("principal"), TestContext.Current.CancellationToken);

        _link.Failure = null;
        _link.Punches = [.. _link.Punches, new(At(Today.AddDays(-1), "08:07:00"), "5", "01000090"), new(At(Today.AddDays(-1), "14:00:00"), "5", "01000090")];
        _school.Clock.UtcNow = _school.Clock.UtcNow.AddMinutes(5);
        await job.TickAsync(Who("principal"), TestContext.Current.CancellationToken);

        Assert.Equal(3, Count<long>("SELECT count(*) FROM raw_punches;"));
        Assert.Equal(0, LinkRow().FailedReads);
    }

    [Theory]
    [InlineData("admissions")]
    [InlineData("reception")]
    public async Task Somebody_who_may_not_import_punches_does_not_run_the_job(string who)
    {
        await SwitchLink("principal", true);

        var tries = await Job().TickAsync(Who(who), TestContext.Current.CancellationToken);

        Assert.Equal(who == "reception" ? 1 : 0, tries);
    }

    [Fact]
    public async Task After_three_failed_reads_in_a_row_the_banner_says_since_when_and_a_good_read_clears_it()
    {
        await SwitchLink("principal", true);
        var job = Job();
        _link.Punches = [new(At(Today.AddDays(-1), "08:05:00"), "5", "01000090")];
        await job.TickAsync(Who("principal"), TestContext.Current.CancellationToken);
        var alerts = new ReadLinkAlertsAction(_school.Data);

        Assert.Empty((await alerts.RunAsync(Who("principal"))).Value);

        _link.Failure = "The machine did not answer.";

        for (var i = 0; i < 2; i++)
        {
            _school.Clock.UtcNow = _school.Clock.UtcNow.AddMinutes(5);
            await job.TickAsync(Who("principal"), TestContext.Current.CancellationToken);
        }

        Assert.Empty((await alerts.RunAsync(Who("principal"))).Value);

        _school.Clock.UtcNow = _school.Clock.UtcNow.AddMinutes(5);
        await job.TickAsync(Who("principal"), TestContext.Current.CancellationToken);

        var shown = (await alerts.RunAsync(Who("reception"))).Value;
        var since = LinkRow().LastReadOkAt!.Value.ToLocalTime();
        Assert.Equal([$"The machine has not answered since {IndianFormat.Date(DateOnly.FromDateTime(since.DateTime))}, {since:HH:mm}"], shown);

        _link.Failure = null;
        _school.Clock.UtcNow = _school.Clock.UtcNow.AddMinutes(5);
        await job.TickAsync(Who("principal"), TestContext.Current.CancellationToken);
        Assert.Empty((await alerts.RunAsync(Who("principal"))).Value);
    }

    [Fact]
    public async Task A_drop_in_the_record_count_is_kept_as_a_warning_until_the_link_is_switched_on_again()
    {
        _link.Punches = [new(At(Today.AddDays(-1), "08:05:00"), "5", "01000090"), new(At(Today.AddDays(-1), "14:00:00"), "5", "01000090")];
        var read = new GetFromMachineAction(_school.Data, _link, _gate, _school.Clock);
        await read.RunAsync(Who("principal"), _machine, TestContext.Current.CancellationToken);
        _link.Punches = [_link.Punches[0]];

        await read.RunAsync(Who("principal"), _machine, TestContext.Current.CancellationToken);

        Assert.Contains("fewer punches", LinkRow().LastWarning, StringComparison.Ordinal);
        Assert.Equal(1, LinkRow().LastRecordCount);

        // The next good read does not wipe it (BUG-471): it stays until the link is switched on again.
        await read.RunAsync(Who("principal"), _machine, TestContext.Current.CancellationToken);
        await read.RunAsync(Who("principal"), _machine, TestContext.Current.CancellationToken);
        Assert.Contains("fewer punches", LinkRow().LastWarning, StringComparison.Ordinal);
        await SwitchLink("principal", true);
        Assert.Null(LinkRow().LastWarning);
    }

    [Fact]
    public async Task A_read_with_no_matched_id_changes_no_day()
    {
        _school.Execute($"DELETE FROM machine_user WHERE machine_id = {_machine};");
        _link.Punches = [new(At(Today.AddDays(-3), "08:05:00"), "5", "01000090")];

        await new GetFromMachineAction(_school.Data, _link, _gate, _school.Clock).RunAsync(Who("principal"), _machine, TestContext.Current.CancellationToken);

        Assert.Equal(1, Count<long>("SELECT count(*) FROM raw_punches;"));
        Assert.Empty(_school.Data.Run(unit => Result.Success(unit.Attendance.StaffDays(Today.AddDays(-4), Today.AddDays(-2)))).Value);
    }

    [Fact]
    public async Task The_review_lists_bad_dates_and_ids_not_matched_and_nothing_else()
    {
        var now = _school.Clock.UtcNow.ToLocalTime().DateTime;
        var ahead = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0).AddMinutes(30);
        _link.Punches =
        [
            new(At(Today.AddDays(-1), "08:05:00"), "5", "01000090"), new(new DateTime(2001, 1, 1, 8, 0, 0), "5", "01000090"),
            new(ahead, "5", "01000090"), new(At(Today.AddDays(-1), "09:00:00"), "9", "01000090"),
        ];
        await new GetFromMachineAction(_school.Data, _link, _gate, _school.Clock).RunAsync(Who("principal"), _machine, TestContext.Current.CancellationToken);

        var review = (await new ReadPunchReviewAction(_school.Data, _school.Clock).RunAsync(Who("reception"))).Value;

        Assert.Equal([ahead, new DateTime(2001, 1, 1, 8, 0, 0)], review.BadDates.Select(bad => bad.At));
        Assert.All(review.BadDates, bad => Assert.Equal(("Gate", "5", "Sunita Verma"), (bad.Machine, bad.MachineUserId, bad.Staff)));
        Assert.False(review.MoreBadDates);
        Assert.Equal([("Gate", "9", 1)], review.Unmatched.Select(one => (one.Machine, one.MachineUserId, one.Punches)));
        Assert.Equal(["Sunita Verma"], review.Staff.Select(one => one.FullName));
    }

    [Fact]
    public async Task Test_connection_says_what_the_link_said_and_does_not_run_while_a_read_runs()
    {
        var test = new TestMachineAction(_school.Data, _link, _gate, _school.Clock);

        var good = await test.RunAsync(Who("admin"), _machine, TestContext.Current.CancellationToken);
        Assert.Equal((true, "The machine answered."), (good.Value.Succeeded, good.Value.Message));

        _link.TestWorks = false;
        _link.TestMessage = "The machine did not answer.";
        Assert.False((await test.RunAsync(Who("principal"), _machine, TestContext.Current.CancellationToken)).Value.Succeeded);

        Assert.True(_gate.TryEnter());
        Assert.Equal(MachineLinkRules.Busy, (await test.RunAsync(Who("admin"), _machine, TestContext.Current.CancellationToken)).Error!.Message);
        _gate.Leave();

        Assert.False((await test.RunAsync(Who("reception"), _machine, TestContext.Current.CancellationToken)).IsSuccess);
        _school.Execute($"UPDATE attendance_machine SET adapter_code = 'FILE_ONLY' WHERE id = {_machine};");
        Assert.Equal(GetFromMachineAction.NotLan, (await test.RunAsync(Who("admin"), _machine, TestContext.Current.CancellationToken)).Error!.Message);
    }

    private DateTime PcNow => _school.Clock.UtcNow.ToLocalTime().DateTime;

    private FixMachineClockAction FixClock() => new(_school.Data, _link, _gate, _school.Clock);

    [Fact]
    public async Task Test_connection_shows_the_time_of_the_machine_and_warns_when_it_is_more_than_two_minutes_wrong()
    {
        var test = new TestMachineAction(_school.Data, _link, _gate, _school.Clock);

        _link.MachineTime = PcNow.AddSeconds(-90);
        var near = (await test.RunAsync(Who("admin"), _machine, TestContext.Current.CancellationToken)).Value;
        Assert.Equal(-90, near.SecondsOff);
        Assert.False(near.ClockIsWrong);

        _link.MachineTime = PcNow.AddSeconds(125);
        var far = (await test.RunAsync(Who("admin"), _machine, TestContext.Current.CancellationToken)).Value;
        Assert.Equal(125, far.SecondsOff);
        Assert.True(far.ClockIsWrong);

        Assert.Equal($"The time of this PC is {MachineTest.Stamp(far.PcTime)}. The machine shows {MachineTest.Stamp(far.MachineTime!.Value)}. The machine is 2 minutes 5 seconds ahead of this PC.", far.ClockWords);
        Assert.Contains("The machine is 1 minute 30 seconds behind this PC.", near.ClockWords, StringComparison.Ordinal);

        _link.MachineTime = null;
        var none = (await test.RunAsync(Who("admin"), _machine, TestContext.Current.CancellationToken)).Value;
        Assert.Null(none.SecondsOff);
        Assert.False(none.ClockIsWrong);
        Assert.EndsWith("The time of the machine could not be read.", none.ClockWords, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_words_of_the_clock_show_the_date_and_write_a_large_difference_in_days_and_hours()
    {
        var pc = new DateTime(2026, 12, 28, 12, 56, 52);
        var oneDay = new MachineTest(true, "ok", pc, pc.AddDays(-1)).ClockWords;
        var reset = new MachineTest(true, "ok", pc, new DateTime(2000, 1, 1, 0, 0, 0)).ClockWords;

        Assert.Equal("The time of this PC is 28 Dec 2026, 12:56:52. The machine shows 27 Dec 2026, 12:56:52. The machine is 1 day behind this PC.", oneDay);
        Assert.StartsWith("The time of this PC is 28 Dec 2026, 12:56:52. The machine shows 01 Jan 2000, 00:00:00. The machine is 9858 days", reset, StringComparison.Ordinal);
        Assert.DoesNotContain("minutes", reset, StringComparison.Ordinal);
        Assert.Equal(["1 second", "59 seconds", "1 minute", "2 minutes 5 seconds", "1 hour", "3 hours 20 minutes", "1 day 1 hour", "2 days"], new[] { 1, 59, 60, 125, 3600, 12000, 90000, 172800 }.Select(MachineTest.Size));
        await Task.CompletedTask;
    }

    [Fact]
    public void The_history_names_what_fix_clock_did_not_only_that_it_ran()
    {
        string What(string result) => HistoryText.What("FIX_CLOCK", "attendance_machine", $$"""{"name":"Gate","result":"{{result}}","seconds":0}""");

        Assert.Equal("Machine clock set to the PC time", What("done"));
        Assert.Equal("Fix clock did not work", What("failed"));
        Assert.Equal("Fix clock refused", What("refused: not allowed"));
        Assert.True(HistoryText.Knows("seconds"));
    }

    [Fact]
    public async Task Fix_clock_is_for_the_principal_and_the_admin_and_a_refused_attempt_is_logged()
    {
        _link.Fix = new(true, PcNow, PcNow, true, string.Empty);

        foreach (var who in new[] { "reception", "accountant", "admissions" })
        {
            var refused = await FixClock().RunAsync(Who(who), _machine, true, TestContext.Current.CancellationToken);
            Assert.Equal(AppErrorKind.Permission, refused.Error!.Kind);
        }

        Assert.Equal(0, _link.Fixes);
        Assert.Equal(3, Count<int>("SELECT count(*) FROM audit_log WHERE entity = 'attendance_machine' AND action = 'FIX_CLOCK' AND new_json LIKE '%refused%';"));

        foreach (var who in new[] { "principal", "admin" })
        {
            Assert.True((await FixClock().RunAsync(Who(who), _machine, true, TestContext.Current.CancellationToken)).IsSuccess, who);
        }

        Assert.Equal(2, _link.Fixes);
    }

    [Fact]
    public async Task Fix_clock_needs_the_confirmation_and_sets_the_pc_time_and_logs_who_which_machine_and_the_result()
    {
        var pc = PcNow;
        _link.Fix = new(true, pc.AddSeconds(3), pc, true, string.Empty);

        var unconfirmed = await FixClock().RunAsync(Who("principal"), _machine, false, TestContext.Current.CancellationToken);
        Assert.Equal(MachineLinkRules.ConfirmPc, unconfirmed.Error!.Message);
        Assert.Equal(0, _link.Fixes);

        var fixedClock = await FixClock().RunAsync(Who("principal"), _machine, true, TestContext.Current.CancellationToken);

        Assert.True(fixedClock.IsSuccess, fixedClock.Error?.Message);
        Assert.Equal(3, fixedClock.Value.SecondsOff);
        Assert.Equal(pc, _link.PcSent);

        var logged = Count<string>("SELECT new_json FROM audit_log WHERE entity = 'attendance_machine' AND action = 'FIX_CLOCK' ORDER BY id DESC LIMIT 1;");
        Assert.Contains("\"name\":\"Gate\"", logged, StringComparison.Ordinal);
        Assert.Contains("\"result\":\"done\"", logged, StringComparison.Ordinal);
        Assert.DoesNotContain("127.0.0.1", logged, StringComparison.Ordinal);
        Assert.Equal(1, Count<int>($"SELECT count(*) FROM audit_log WHERE action = 'FIX_CLOCK' AND user_id = {Who("principal").Id};"));
    }

    [Fact]
    public async Task Fix_clock_fails_plainly_when_the_machine_is_still_more_than_five_seconds_off_or_the_link_fails()
    {
        var pc = PcNow;
        _link.Fix = new(true, pc.AddSeconds(30), pc, true, string.Empty);
        var off = await FixClock().RunAsync(Who("admin"), _machine, true, TestContext.Current.CancellationToken);
        Assert.False(off.IsSuccess);
        Assert.Contains("30 seconds ahead", off.Error!.Message, StringComparison.Ordinal);

        _link.Fix = new(false, null, null, false, "The machine closed the link before it finished.");
        var failed = await FixClock().RunAsync(Who("admin"), _machine, true, TestContext.Current.CancellationToken);
        Assert.Equal("The machine closed the link before it finished.", failed.Error!.Message);

        Assert.Equal(1, Count<int>("SELECT count(*) FROM audit_log WHERE action = 'FIX_CLOCK' AND new_json LIKE '%failed%' AND new_json LIKE '%30%';"));
        Assert.Equal(2, Count<int>("SELECT count(*) FROM audit_log WHERE action = 'FIX_CLOCK' AND new_json LIKE '%failed%';"));
    }

    [Fact]
    public async Task Fix_clock_does_not_run_while_a_read_runs_or_for_a_pc_time_before_the_first_valid_date_or_a_file_machine()
    {
        _link.Fix = new(true, PcNow, PcNow, true, string.Empty);

        Assert.True(_gate.TryEnter());
        Assert.Equal(MachineLinkRules.Busy, (await FixClock().RunAsync(Who("admin"), _machine, true, TestContext.Current.CancellationToken)).Error!.Message);
        _gate.Leave();
        Assert.Equal(0, _link.Fixes);

        _school.Execute("UPDATE app_setting SET value = '2090-01-01' WHERE key = 'attendance.first_valid_date';");
        Assert.Equal(MachineLinkRules.PcBeforeFirstValid, (await FixClock().RunAsync(Who("admin"), _machine, true, TestContext.Current.CancellationToken)).Error!.Message);
        _school.Execute("UPDATE app_setting SET value = '2020-01-01' WHERE key = 'attendance.first_valid_date';");
        Assert.Equal(0, _link.Fixes);

        _school.Execute($"UPDATE attendance_machine SET adapter_code = 'FILE_ONLY' WHERE id = {_machine};");
        Assert.Equal(GetFromMachineAction.NotLan, (await FixClock().RunAsync(Who("admin"), _machine, true, TestContext.Current.CancellationToken)).Error!.Message);
        Assert.Equal(0, _link.Fixes);
    }

    private T Count<T>(string sql) => _school.Read<T>(sql);

    private GetFromMachinesAction GetFromMachines() => new(_school.Data, new GetFromMachineAction(_school.Data, _link, _gate, _school.Clock));

    [Fact]
    public async Task Get_from_machine_reads_the_network_machines_and_says_what_it_got()
    {
        _link.Punches = [new(At(Today.AddDays(-1), "08:05:00"), "5", "01000090")];
        var read = await GetFromMachines().RunAsync(Who("principal"), TestContext.Current.CancellationToken);

        Assert.True(read.IsSuccess);
        var (done, problem) = read.Value.Words();
        Assert.Equal("Gate: 1 new punches (1 on the machine).", done);
        Assert.Equal(string.Empty, problem);

        var again = await GetFromMachines().RunAsync(Who("principal"), TestContext.Current.CancellationToken);
        Assert.Equal("Gate: no new punches (1 on the machine).", again.Value.Words().Done);
    }

    [Fact]
    public async Task Get_from_machine_names_a_machine_that_did_not_answer()
    {
        _link.Failure = "No answer.";
        var read = await GetFromMachines().RunAsync(Who("principal"), TestContext.Current.CancellationToken);
        var (done, problem) = read.Value.Words();

        Assert.Equal(string.Empty, done);
        Assert.StartsWith("Gate: ", problem, StringComparison.Ordinal);
        Assert.Contains("No answer.", problem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_from_machine_has_nothing_to_read_when_no_machine_is_on_the_network_and_is_refused_for_others()
    {
        // Somebody who may not import is refused while a network machine is there to read.
        var refused = await GetFromMachines().RunAsync(Who("admissions"), TestContext.Current.CancellationToken);
        Assert.False(refused.IsSuccess);
        Assert.Equal(0, _link.Calls);

        _school.Execute($"UPDATE attendance_machine SET adapter_code = 'FILE_ONLY' WHERE id = {_machine};");
        var none = await GetFromMachines().RunAsync(Who("principal"), TestContext.Current.CancellationToken);
        Assert.Equal(GetFromMachinesAction.NoneToRead, none.Error!.Message);
    }

    private sealed class Link : IMachineLink
    {
        public IReadOnlyList<LanPunch> Punches { get; set; } = [];

        public string? Failure { get; set; }

        public int Calls { get; private set; }

        public string TestMessage { get; set; } = "The machine answered.";

        public bool TestWorks { get; set; } = true;

        public DateTime? MachineTime { get; set; }

        public LinkClockFix Fix { get; set; } = new(false, null, null, false, "No fix was set up.");

        public int Fixes { get; private set; }

        public DateTime? PcSent { get; private set; }

        public Task<LinkTest> TestAsync(MachineRow machine, CancellationToken cancellationToken) => Task.FromResult(new LinkTest(TestWorks, TestMessage, MachineTime));

        public Task<LinkClockFix> FixClockAsync(MachineRow machine, Func<DateTime> pcNow, CancellationToken cancellationToken)
        {
            Fixes++;
            PcSent = pcNow();
            return Task.FromResult(Fix);
        }

        public Task<LinkRead> ReadAsync(MachineRow machine, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(Failure is null ? new LinkRead(true, Punches, string.Empty) : new LinkRead(false, [], Failure));
        }
    }
}
