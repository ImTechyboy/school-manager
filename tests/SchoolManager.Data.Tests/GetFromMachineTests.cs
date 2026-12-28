using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Attendance;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TEST-187, TEST-188 and TEST-149 to TEST-151: reading a machine over the network and storing it like a file (TASK-078 part 1).</summary>
public sealed class GetFromMachineTests : IDisposable
{
    // 1 March 2027 is a Monday. The school's clock says 10 March, 09:00 UTC.
    private static readonly DateOnly Monday = new(2027, 3, 1);

    private readonly LoginSchool _school = new();
    private readonly Link _link = new();
    private readonly MachineReadGate _gate = new();
    private readonly long _staff;
    private readonly long _machine;
    private readonly long _shift;

    public GetFromMachineTests()
    {
        _staff = new AddStaffAction(_school.Data, _school.Clock).RunAsync(
            Who("principal"), new StaffDetails("Sunita Verma", null, "Teacher", null, null, null, new DateOnly(2020, 4, 1))).GetAwaiter().GetResult().Value;
        var shift = new SaveShiftAction(_school.Data, _school.Clock).RunAsync(
            Who("principal"), null, new ShiftDetails("Early", new TimeOnly(8, 0), new TimeOnly(14, 0), 20, 240, 2, [7])).GetAwaiter().GetResult().Value;
        _shift = shift;
        Assert.True(new AssignShiftAction(_school.Data, _school.Clock).RunAsync(Who("principal"), _staff, shift, Monday).GetAwaiter().GetResult().IsSuccess);
        _machine = new SaveMachineAction(_school.Data, _school.Clock).RunAsync(Who("admin"), null, new MachineDetails("Gate", "127.0.0.1", 5005)).GetAwaiter().GetResult().Value;
        _school.Execute($"UPDATE attendance_machine SET adapter_code = 'REALTIME_T52_LAN' WHERE id = {_machine};");
        Assert.True(new MatchMachineUserAction(_school.Data, _school.Clock).RunAsync(Who("principal"), _machine, "5", _staff).GetAwaiter().GetResult().IsSuccess);
    }

    public void Dispose() => _school.Dispose();

    private static DateTime At(DateOnly day, string time) => day.ToDateTime(TimeOnly.Parse(time, System.Globalization.CultureInfo.InvariantCulture));

    private DateOnly Today => _school.Clock.Today;

    private CurrentUser Who(string username)
    {
        var row = _school.Data.Run(unit => Result.Success(unit.Users.List())).Value.Single(user => user.Username == username);
        return new CurrentUser(row.Id, row.DisplayName, row.Role);
    }

    private Task<Result<MachineRead>> Read(string who = "principal") =>
        new GetFromMachineAction(_school.Data, _link, _gate, _school.Clock).RunAsync(Who(who), _machine, TestContext.Current.CancellationToken);

    private StaffDayRow? Day(DateOnly day) =>
        _school.Data.Run(unit => Result.Success(unit.Attendance.StaffDays(day, day))).Value.SingleOrDefault(row => row.StaffId == _staff);

    private T Count<T>(string sql) => _school.Read<T>(sql);

    [Fact]
    public async Task A_read_stores_the_punches_like_an_import_and_works_out_the_day()
    {
        _link.Punches = [new(At(Today.AddDays(-1), "08:05:09"), "5", "01000090"), new(At(Today.AddDays(-1), "14:01:00"), "5", "01000000")];

        var read = await Read();

        Assert.True(read.IsSuccess, read.Error?.Message);
        Assert.Equal((2, 2, 0), (read.Value.Held, read.Value.Added, read.Value.Skipped));
        Assert.Equal(2, Count<long>("SELECT count(*) FROM raw_punches WHERE source = 'LAN';"));
        Assert.Equal("01000090", Count<string>("SELECT machine_flags FROM raw_punches WHERE punched_at LIKE '%08:05:09';"));
        Assert.Equal(1, Count<long>("SELECT count(*) FROM import_batch WHERE kind = 'PUNCHES';"));
        Assert.Equal(DayStatus.Present, Day(Today.AddDays(-1))!.Status);
        Assert.Equal(Who("admin").Id, Count<long>("SELECT created_by FROM raw_punches LIMIT 1;"));
    }

    [Fact]
    public async Task Reading_twice_adds_nothing_and_makes_no_second_batch()
    {
        _link.Punches = [new(At(Today.AddDays(-1), "08:05:00"), "5", "01000090"), new(At(Today.AddDays(-1), "14:01:00"), "5", "01000090")];

        await Read();
        var again = await Read();

        Assert.Equal((2, 0, 2), (again.Value.Held, again.Value.Added, again.Value.Skipped));
        Assert.Equal(2, Count<long>("SELECT count(*) FROM raw_punches;"));
        Assert.Equal(1, Count<long>("SELECT count(*) FROM import_batch;"));
    }

    [Fact]
    public async Task The_same_id_and_second_twice_in_one_read_keeps_both_flags_and_a_later_repeat_keeps_the_first()
    {
        _link.Punches = [new(At(Today.AddDays(-1), "08:05:00"), "5", "01000090"), new(At(Today.AddDays(-1), "08:05:00"), "5", "01000000")];
        await Read();

        Assert.Equal("01000000,01000090", Count<string>("SELECT machine_flags FROM raw_punches;"));

        _link.Punches = [new(At(Today.AddDays(-1), "08:05:00"), "5", "FFFFFFFF")];
        await Read();

        Assert.Equal(1, Count<long>("SELECT count(*) FROM raw_punches;"));
        Assert.Equal("01000000,01000090", Count<string>("SELECT machine_flags FROM raw_punches;"));
    }

    [Fact]
    public async Task Punches_of_an_id_that_is_not_matched_are_kept_and_listed()
    {
        _link.Punches = [new(At(Today.AddDays(-1), "08:05:00"), "9", "01000090")];

        var read = await Read();

        Assert.Equal([("9", 1)], read.Value.Unknown.Select(one => (one.MachineUserId, one.Punches)));
        Assert.Equal(1, Count<long>("SELECT count(*) FROM raw_punches WHERE machine_user_id = '9';"));
        Assert.Null(Day(Today.AddDays(-1))?.FirstIn);
    }

    [Fact]
    public async Task A_punch_10_minutes_ahead_of_the_pc_is_left_out_now_and_counts_after_10_minutes()
    {
        var now = _school.Clock.UtcNow.ToLocalTime().DateTime;
        var ahead = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0).AddMinutes(10);
        _link.Punches = [new(At(Today.AddDays(-1), "08:00:00"), "5", "01000090"), new(ahead, "5", "01000090")];

        var read = await Read();

        Assert.Equal(1, read.Value.BadDates);
        Assert.Equal(2, Count<long>("SELECT count(*) FROM raw_punches;"));
        Assert.Null(Day(Today)?.FirstIn);

        _school.Clock.UtcNow = _school.Clock.UtcNow.AddMinutes(11);
        await new WorkOutDaysAction(_school.Data, _school.Clock).RunAsync(Who("principal"), Today, Today);

        Assert.NotNull(Day(Today)?.FirstIn);
    }

    [Fact]
    public void A_punch_before_the_first_valid_day_is_a_bad_date()
    {
        var now = new DateTime(2027, 3, 10, 9, 0, 0);

        Assert.True(BadDates.IsBad(new DateTime(2019, 12, 31, 8, 0, 0), new DateOnly(2020, 1, 1), now));
        Assert.False(BadDates.IsBad(new DateTime(2020, 1, 1, 0, 0, 0), new DateOnly(2020, 1, 1), now));
        Assert.False(BadDates.IsBad(now.AddMinutes(5), new DateOnly(2020, 1, 1), now));
        Assert.True(BadDates.IsBad(now.AddMinutes(5).AddSeconds(1), new DateOnly(2020, 1, 1), now));
    }

    [Fact]
    public async Task A_bad_date_never_changes_a_day_and_a_file_import_gives_the_same_days()
    {
        var old = new DateTime(2001, 1, 1, 8, 0, 0);
        _link.Punches = [new(old, "5", "01000090"), new(At(Today.AddDays(-1), "08:05:00"), "5", "01000090"), new(At(Today.AddDays(-1), "14:00:00"), "5", "01000090")];

        await Read();

        Assert.Equal(DayStatus.Present, Day(Today.AddDays(-1))!.Status);
        Assert.Null(Day(new DateOnly(2001, 1, 1)));

        using var other = new LoginSchool();
        var staff = (await new AddStaffAction(other.Data, other.Clock).RunAsync(
            OtherWho(other), new StaffDetails("Sunita Verma", null, "Teacher", null, null, null, new DateOnly(2020, 4, 1)))).Value;
        var shift = (await new SaveShiftAction(other.Data, other.Clock).RunAsync(
            OtherWho(other), null, new ShiftDetails("Early", new TimeOnly(8, 0), new TimeOnly(14, 0), 20, 240, 2, [7]))).Value;
        await new AssignShiftAction(other.Data, other.Clock).RunAsync(OtherWho(other), staff, shift, Monday);
        var machine = (await new SaveMachineAction(other.Data, other.Clock).RunAsync(OtherWho(other), null, new MachineDetails("Gate", null, null))).Value;
        await new MatchMachineUserAction(other.Data, other.Clock).RunAsync(OtherWho(other), machine, "5", staff);
        var csv = $"User ID,Date,Time\n5,{Today.AddDays(-1):yyyy-MM-dd},08:05:00\n5,{Today.AddDays(-1):yyyy-MM-dd},14:00:00\n";
        var table = PunchFileReader.Read("same.csv", System.Text.Encoding.UTF8.GetBytes(csv), null).Value;
        var imported = await new ImportPunchesAction(other.Data, other.Clock).RunAsync(OtherWho(other), machine, table, new ColumnMap(true, "User ID", "Date", "Time", null, DateOrder.DayFirst));
        Assert.True(imported.IsSuccess, imported.Error?.Message);

        var fromFile = other.Data.Run(unit => Result.Success(unit.Attendance.StaffDays(Today.AddDays(-1), Today.AddDays(-1)))).Value.Single();
        var fromLan = Day(Today.AddDays(-1))!;
        Assert.Equal((fromFile.Status, fromFile.FirstIn, fromFile.LastOut, fromFile.WorkedMinutes), (fromLan.Status, fromLan.FirstIn, fromLan.LastOut, fromLan.WorkedMinutes));
    }

    [Fact]
    public async Task After_a_gap_staff_who_did_not_punch_are_absent_on_the_days_of_the_new_punches()
    {
        var second = (await new AddStaffAction(_school.Data, _school.Clock).RunAsync(
            Who("principal"), new StaffDetails("Meena Rao", null, "Teacher", null, null, null, new DateOnly(2020, 4, 1)))).Value;
        await new AssignShiftAction(_school.Data, _school.Clock).RunAsync(Who("principal"), second, _shift, Monday);
        _link.Punches = [new(At(Today.AddDays(-6), "08:05:00"), "5", "01000090"), new(At(Today.AddDays(-5), "08:05:00"), "5", "01000090")];

        await Read();

        var rows = _school.Data.Run(unit => Result.Success(unit.Attendance.StaffDays(Today.AddDays(-6), Today.AddDays(-5)))).Value
            .Where(row => row.StaffId == second).ToList();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, row => Assert.Equal(DayStatus.Absent, row.Status));
    }

    private static CurrentUser OtherWho(LoginSchool school)
    {
        var row = school.Data.Run(unit => Result.Success(unit.Users.List())).Value.Single(user => user.Username == "principal");
        return new CurrentUser(row.Id, row.DisplayName, row.Role);
    }

    [Fact]
    public async Task A_failed_read_saves_no_punch_and_says_why_and_a_good_one_clears_it()
    {
        _link.Failure = "The machine did not answer.";

        var failed = await Read();

        Assert.False(failed.IsSuccess);
        Assert.Equal("The machine did not answer.", failed.Error!.Message);
        Assert.Equal(0, Count<long>("SELECT count(*) FROM raw_punches;"));
        Assert.Equal("The machine did not answer.", Count<string>("SELECT last_error FROM attendance_machine;"));

        _link.Failure = null;
        _link.Punches = [new(At(Today.AddDays(-1), "08:05:00"), "5", "01000090")];
        await Read();

        Assert.Equal(1, Count<long>("SELECT count(*) FROM raw_punches;"));
        Assert.Equal(0, Count<long>("SELECT count(*) FROM attendance_machine WHERE last_error IS NOT NULL;"));
        Assert.Equal(1, Count<long>("SELECT last_record_count FROM attendance_machine;"));
        Assert.Equal(1, Count<long>("SELECT count(*) FROM attendance_machine WHERE last_read_ok_at IS NOT NULL;"));
    }

    [Fact]
    public async Task A_machine_that_holds_fewer_punches_than_before_is_flagged()
    {
        _link.Punches = [new(At(Today.AddDays(-1), "08:05:00"), "5", "01000090"), new(At(Today.AddDays(-1), "14:00:00"), "5", "01000090")];
        await Read();
        _link.Punches = [new(At(Today.AddDays(-1), "08:05:00"), "5", "01000090")];

        var smaller = await Read();

        Assert.True(smaller.Value.Smaller);
        Assert.Equal(2, Count<long>("SELECT count(*) FROM raw_punches;"));
    }

    [Fact]
    public async Task A_second_read_is_skipped_while_one_runs()
    {
        var wait = new TaskCompletionSource();
        _link.Hold = wait.Task;
        _link.Punches = [new(At(Today.AddDays(-1), "08:05:00"), "5", "01000090")];

        var first = Read();
        await _link.Started.Task;
        var second = await Read();
        wait.SetResult();
        var done = await first;

        Assert.Equal(GetFromMachineAction.Running, second.Error!.Message);
        Assert.True(done.IsSuccess);
        Assert.Equal(1, _link.Calls);
    }

    [Theory]
    [InlineData("principal", true)]
    [InlineData("admin", true)]
    [InlineData("accountant", true)]
    [InlineData("reception", true)]
    [InlineData("admissions", false)]
    public async Task Only_those_who_may_import_punches_may_read_a_machine(string who, bool allowed)
    {
        _link.Punches = [new(At(Today.AddDays(-1), "08:05:00"), "5", "01000090")];

        var read = await Read(who);

        Assert.Equal(allowed, read.IsSuccess);
        Assert.Equal(allowed ? 1 : 0, _link.Calls);
    }

    [Fact]
    public async Task A_machine_that_is_off_or_read_from_files_or_has_no_address_is_not_read()
    {
        _school.Execute($"UPDATE attendance_machine SET is_active = 0 WHERE id = {_machine};");
        Assert.Equal(PunchImportRules.MachineOff, (await Read()).Error!.Message);
        _school.Execute($"UPDATE attendance_machine SET is_active = 1, adapter_code = 'FILE_ONLY' WHERE id = {_machine};");
        Assert.Equal(GetFromMachineAction.NotLan, (await Read()).Error!.Message);
        _school.Execute($"UPDATE attendance_machine SET adapter_code = 'REALTIME_T52_LAN', ip_address = NULL WHERE id = {_machine};");
        Assert.Equal(GetFromMachineAction.NoAddress, (await Read()).Error!.Message);
        Assert.Equal(0, _link.Calls);
    }

    private sealed class Link : IMachineLink
    {
        public IReadOnlyList<LanPunch> Punches { get; set; } = [];

        public string? Failure { get; set; }

        public Task? Hold { get; set; }

        public int Calls { get; private set; }

        public TaskCompletionSource Started { get; } = new();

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

        public async Task<LinkRead> ReadAsync(MachineRow machine, CancellationToken cancellationToken)
        {
            Calls++;
            Started.TrySetResult();

            if (Hold is not null)
            {
                await Hold;
            }

            return Failure is null ? new LinkRead(true, Punches, string.Empty) : new LinkRead(false, [], Failure);
        }
    }
}
