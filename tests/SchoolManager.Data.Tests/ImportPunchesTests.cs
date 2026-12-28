using System.Diagnostics;
using System.Text;
using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Attendance;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TEST-149 to TEST-151: importing the punches of a file (TASK-059, DEC-06, REQ-50).</summary>
public sealed class ImportPunchesTests : IDisposable
{
    // 1 March 2027 is a Monday, and the school's clock says 10 March.
    private static readonly DateOnly Monday = new(2027, 3, 1);
    private static readonly ColumnMap Map = new(true, "User ID", "Date", "Time", null, DateOrder.DayFirst);

    private readonly LoginSchool _school = new();
    private readonly long _staff;
    private readonly long _machine;
    private readonly long _shift;

    public ImportPunchesTests()
    {
        _staff = new AddStaffAction(_school.Data, _school.Clock).RunAsync(
            Head, new StaffDetails("Sunita Verma", null, "Teacher", null, null, null, new DateOnly(2020, 4, 1))).GetAwaiter().GetResult().Value;
        _shift = new SaveShiftAction(_school.Data, _school.Clock).RunAsync(
            Head, null, new ShiftDetails("Early", new TimeOnly(8, 0), new TimeOnly(14, 0), 20, 240, 2, [7])).GetAwaiter().GetResult().Value;
        Assert.True(new AssignShiftAction(_school.Data, _school.Clock).RunAsync(Head, _staff, _shift, Monday).GetAwaiter().GetResult().IsSuccess);
        _machine = new SaveMachineAction(_school.Data, _school.Clock).RunAsync(Head, null, new MachineDetails("Gate", null, null)).GetAwaiter().GetResult().Value;
        Assert.True(new MatchMachineUserAction(_school.Data, _school.Clock).RunAsync(Head, _machine, "007", _staff).GetAwaiter().GetResult().IsSuccess);
    }

    private CurrentUser Head => As(Role.Principal);

    public void Dispose() => _school.Dispose();

    private CurrentUser As(Role role)
    {
        var row = _school.Data.Run(unit => Result.Success(unit.Users.List())).Value.Single(user => user.Username == "principal");
        return new CurrentUser(row.Id, row.DisplayName, role);
    }

    private static PunchTable File(string name, string text) => PunchFileReader.Read(name, Encoding.UTF8.GetBytes(text), null).Value;

    private Task<Result<PunchesImported>> Import(PunchTable table, CurrentUser? by = null) =>
        new ImportPunchesAction(_school.Data, _school.Clock).RunAsync(by ?? Head, _machine, table, Map);

    private StaffDayRow? Day(DateOnly day) =>
        _school.Data.Run(unit => Result.Success(unit.Attendance.StaffDays(day, day))).Value.SingleOrDefault(row => row.StaffId == _staff);

    // TEST-150: the same file twice adds nothing the second time, and a longer file adds only what is new.
    [Fact]
    public async Task The_same_file_twice_adds_nothing_the_second_time()
    {
        var text = "User ID,Date,Time\n007,01/03/2027,08:05\n007,01/03/2027,14:00\n42,01/03/2027,09:00\n";
        var table = File("march.csv", text);

        var check = await new ReadPunchCheckAction(_school.Data, _school.Clock).RunAsync(Head, _machine, table, Map);
        Assert.Equal((3, 0, false), (check.Value.New, check.Value.AlreadyThere, check.Value.SameFileBefore));
        Assert.Equal([new UnknownId("42", 1)], check.Value.Unknown);
        Assert.Equal(0, _school.Read<long>("SELECT count(*) FROM raw_punches;"));

        var first = await Import(table);
        Assert.Equal((3, 0, 0), (first.Value.Added, first.Value.Skipped, first.Value.Unreadable));
        Assert.Equal(1, first.Value.DaysWorkedOut > 0 ? 1 : 0);
        Assert.Equal((DayStatus.Present, new TimeOnly(8, 5), new TimeOnly(14, 0)), (Day(Monday)!.Status, Day(Monday)!.FirstIn, Day(Monday)!.LastOut));

        var again = await Import(table);
        Assert.Equal((0, 3), (again.Value.Added, again.Value.Skipped));
        Assert.Equal(3, _school.Read<long>("SELECT count(*) FROM raw_punches;"));
        Assert.Equal(2, _school.Read<long>("SELECT count(*) FROM import_batch WHERE kind = 'PUNCHES';"));
        Assert.True((await new ReadPunchCheckAction(_school.Data, _school.Clock).RunAsync(Head, _machine, table, Map)).Value.SameFileBefore);

        var longer = await Import(File("march2.csv", text + "007,02/03/2027,08:00\n007,02/03/2027,14:00\n"));
        Assert.Equal((2, 3), (longer.Value.Added, longer.Value.Skipped));
        Assert.Equal(DayStatus.Present, Day(Monday.AddDays(1))!.Status);

        // Somebody else on the shift, matched on this machine, has no punch in the file and shows Absent (BUG-367).
        var second = (await new AddStaffAction(_school.Data, _school.Clock).RunAsync(
            Head, new StaffDetails("Ravi Kumar", null, "Clerk", null, null, null, new DateOnly(2020, 4, 1)))).Value;
        Assert.True((await new AssignShiftAction(_school.Data, _school.Clock).RunAsync(Head, second, _shift, Monday)).IsSuccess);
        Assert.True((await new MatchMachineUserAction(_school.Data, _school.Clock).RunAsync(Head, _machine, "9", second)).IsSuccess);
        _school.Execute($"DELETE FROM daily_staff_attendance WHERE staff_id = {second};");
        Assert.True((await Import(File("march3.csv", text + "007,03/03/2027,08:00\n007,03/03/2027,14:00\n"))).IsSuccess);
        var wednesday = _school.Data.Run(unit => Result.Success(unit.Attendance.StaffDays(Monday.AddDays(2), Monday.AddDays(2)))).Value;
        Assert.Equal(DayStatus.Absent, wednesday.Single(row => row.StaffId == second).Status);
    }

    [Fact]
    public async Task Punches_of_an_ID_that_is_not_matched_are_kept_and_used_when_it_is_matched()
    {
        var result = await Import(File("a.csv", "User ID,Date,Time\n42,01/03/2027,08:00\n42,01/03/2027,14:00\n"));
        Assert.Equal([new UnknownId("42", 2)], result.Value.Unknown);
        Assert.Equal(2, _school.Read<long>("SELECT count(*) FROM raw_punches WHERE machine_user_id = '42';"));

        Assert.True((await new MatchMachineUserAction(_school.Data, _school.Clock).RunAsync(Head, _machine, "42", _staff)).IsSuccess);

        Assert.Equal(DayStatus.Present, Day(Monday)!.Status);
    }

    [Fact]
    public async Task The_column_map_is_saved_for_the_machine_and_the_import_is_in_the_history()
    {
        await Import(File("a.csv", "User ID,Date,Time\n007,01/03/2027,08:00\n"));

        var saved = ColumnMap.FromJson(_school.Data.Run(unit => Result.Success(unit.Attendance.ColumnMapJson(_machine))).Value);
        Assert.Equal(Map, saved);
        Assert.Equal(1, _school.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'import_batch' AND new_json LIKE '%a.csv%' AND new_json LIKE '%Gate%';"));
    }

    [Fact]
    public async Task Rows_that_cannot_be_read_and_punches_after_today_are_left_out_and_counted()
    {
        var result = await Import(File("a.csv", "User ID,Date,Time\n007,01/03/2027,08:00\n007,nonsense,09:00\n007,11/03/2027,09:00\n"));

        Assert.Equal((1, 2), (result.Value.Added, result.Value.Unreadable));
        var none = await Import(File("b.csv", "User ID,Date,Time\n007,nonsense,09:00\n"));
        Assert.Equal(PunchImportRules.NothingToRead, none.Error!.Message);

        // A day without a time is not saved at midnight, which could never be put right (BUG-365).
        var before = _school.Read<long>("SELECT count(*) FROM raw_punches;");
        var noTime = await new ImportPunchesAction(_school.Data, _school.Clock).RunAsync(
            Head, _machine, File("c.dat", "007\t2027-03-02\t0\n007\t2027-03-02\t1\n"), new ColumnMap(false, "Column 1", "Column 2", null, "Column 3", DateOrder.DayFirst));
        Assert.Equal(PunchImportRules.NothingToRead, noTime.Error!.Message);
        Assert.Equal(before, _school.Read<long>("SELECT count(*) FROM raw_punches;"));
    }

    [Fact]
    public async Task Only_those_with_the_Create_right_of_staff_attendance_import_and_the_machine_must_be_on()
    {
        var table = File("a.csv", "User ID,Date,Time\n007,01/03/2027,08:00\n");

        Assert.False((await Import(table, As(Role.Teacher))).IsSuccess);
        Assert.True((await Import(table, As(Role.Receptionist))).IsSuccess);

        Assert.True((await new SetMachineActiveAction(_school.Data, _school.Clock).RunAsync(Head, _machine, false)).IsSuccess);
        Assert.Equal(PunchImportRules.MachineOff, (await Import(File("c.csv", "User ID,Date,Time\n007,01/03/2027,09:00\n"))).Error!.Message);
    }

    // TEST-151: 100,000 rows, saved in one transaction.
    [Fact]
    public async Task A_hundred_thousand_rows_are_saved_in_a_few_seconds()
    {
        var text = new StringBuilder("User ID,Date,Time\n");

        for (var row = 0; row < 100_000; row++)
        {
            text.Append("007,").Append(Monday.AddDays(row % 9).ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture)).Append(',')
                .Append($"{row / 9 / 3600:00}:{row / 9 / 60 % 60:00}:{row / 9 % 60:00}\n");
        }

        var table = File("big.csv", text.ToString());
        var timer = Stopwatch.StartNew();
        var result = await Import(table);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(100_000 - result.Value.Skipped, result.Value.Added);
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(60), timer.Elapsed.ToString());
        Assert.Equal(0, (await Import(table)).Value.Added);
    }
}
