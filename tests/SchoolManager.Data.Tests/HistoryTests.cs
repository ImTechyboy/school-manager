using System.Text.Json;
using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Application.DailyBook;
using SchoolManager.Application.Exams;
using SchoolManager.Application.Fees;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Attendance;
using SchoolManager.Application.Certificates;
using SchoolManager.Application.IdCards;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Application.Transport;
using SchoolManager.Data.Backup;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Repositories;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Exams;
using SchoolManager.Domain.Fees;
using SchoolManager.Domain.Payroll;
using SchoolManager.Domain.Students;
using SchoolManager.Domain.Attendance;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>Runs saving actions and looks at the history rows each one adds.</summary>
internal sealed class HistoryWatch(Func<DbConnectionFactory> database, Action<bool>? license = null)
{
    private readonly HashSet<string> _ran = [];

    public IEnumerable<string> Ran => _ran.Order(StringComparer.Ordinal);

    /// <summary>It must work, and add at least one row. All its rows are by this user and have plain words.</summary>
    /// <param name="worksWithoutAKey">True for an export of saved data: RULE-16 lets it work without a licence key, and it still writes its history row (TASK-089).</param>
    public async Task<T> Step<T>(string action, CurrentUser by, Func<Task<T>> run, bool worksWithoutAKey = false)
    {
        // By their hashes, because a restore brings back an older history and adds to that.
        if (license is not null && !worksWithoutAKey)
        {
            await RefusedWithoutAKey(action, run);
        }

        var before = Read<string>("SELECT row_hash FROM audit_log;").ToHashSet();
        var result = await run();

        if (result is Result { IsSuccess: false } failed)
        {
            Assert.Fail($"{action}: {failed.Error!.Message}");
        }

        var rows = Read<Row>("SELECT user_id AS User, action AS Action, entity AS Entity, old_json AS Old, new_json AS New, row_hash AS Hash FROM audit_log;")
            .Where(row => !before.Contains(row.Hash)).ToList();
        Assert.True(rows.Count > 0, $"{action} adds no history row.");
        Assert.All(rows, row =>
        {
            Assert.Equal((action, by.Id), (action, row.User));
            Assert.True(HistoryAccess.IsKnown(row.Entity), $"{action}: \"{row.Entity}\" is not in HistoryAccess.");
            Assert.True(HistoryText.What(row.Action, row.Entity, row.New) != HistoryText.Unknown, $"{action}: {row.Entity} {row.Action} has no words.");

            foreach (var name in Names(row.Old).Concat(Names(row.New)))
            {
                Assert.True(HistoryText.Knows(name), $"{action}: the value \"{name}\" of {row.Entity} has no words.");
            }
        });
        _ran.Add(action);
        return result;
    }

    // TEST-213: the same press without a licence key says why, and changes nothing.
    private async Task RefusedWithoutAKey<T>(string action, Func<Task<T>> run)
    {
        license!(false);

        try
        {
            using var connection = database().Open();
            var before = connection.QuerySingle<long>("PRAGMA data_version;");
            var result = await run();

            Assert.Equal((action, RolePermissions.NeedsLicence), (action, (result as Result)?.Error?.Message));
            Assert.Equal((action, before), (action, connection.QuerySingle<long>("PRAGMA data_version;")));
        }
        finally
        {
            license(true);
        }
    }

    private static IEnumerable<string> Names(string? json) => json is null
        ? []
        : JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!.SelectMany(pair => pair.Value.ValueKind == JsonValueKind.Object
            ? pair.Value.EnumerateObject().Select(inner => inner.Name).ToArray()
            : [pair.Key]);

    private List<T> Read<T>(string sql)
    {
        using var connection = database().Open();
        return connection.Query<T>(sql).ToList();
    }

    private sealed class Row
    {
        public long User { get; set; }

        public string Action { get; set; } = "";

        public string Entity { get; set; } = "";

        public string Hash { get; set; } = "";

        public string? Old { get; set; }

        public string? New { get; set; }
    }
}

/// <summary>TASK-046: what the history keeps, who reads what of it, and its check (UI-44, RULE-42, DEC-82).</summary>
public sealed class HistoryTests : FeeTests
{
    /// <summary>These run in SetupTests, on a PC that has no school yet.</summary>
    internal static readonly string[] OfSetup =
    [
        nameof(AddFirstPrincipalAction), nameof(FinishSetupAction), nameof(RecordStepAction), nameof(SaveLicenceAction),
        nameof(SaveSafetyAction), nameof(SaveYearsAction), nameof(StartSchoolAction),
    ];

    /// <summary>These run in BackupPageTests, on a PC with keys and a backup folder.</summary>
    internal static readonly string[] OfBackups =
    [
        nameof(Application.Backup.ChooseBackupFolderAction), nameof(Application.Backup.CopyBackupToUsbAction),
        nameof(Application.Backup.MakeBackupAction), nameof(Application.Backup.NewRecoveryKeyAction),
        nameof(Application.Backup.RestoreBackupAction),
    ];

    // They only read, check, print or write a file for the user. The data stays as it was.
    private static readonly string[] SaveNothing =
    [
        nameof(Application.Backup.OpenBackupAction), nameof(Application.Backup.ShowBackupsAction), nameof(CheckHistoryAction),
        nameof(Application.Reports.AttendanceReportsAction), nameof(Application.Reports.ExamReportsAction), nameof(TestMachineAction), nameof(GetFromMachinesAction),
        nameof(CheckImportAction), nameof(Application.Reports.DiscountReportAction), nameof(Application.Reports.FeeReportsAction),
        nameof(Application.Reports.MoneyReportsAction), nameof(Application.Reports.PayrollReportsAction), nameof(CheckSharesAction),
        nameof(FindDuplicates), nameof(PreviewAdmissionAction), nameof(PreviewPaymentAction),
        nameof(ReadRouteStudentsAction), nameof(ReadOldBusFeeAction), nameof(FindBusStudentAction),
        nameof(ReadVehiclesAction), nameof(ReadVehicleChoicesAction), nameof(ReadRoutesAction), nameof(ReadStopsAction),
        nameof(PrintReceiptAction), nameof(PrintRefundAction), nameof(PrintCertificateAction), nameof(PrintCertificateTestAction), nameof(PrintIdCardsAction), nameof(ReadIdCardLookAction), nameof(PreviewIdCardAction), nameof(PrintReportCardsAction), nameof(Application.Reports.ReadAdmissionsHomeAction),
        nameof(Application.Reports.ReadMoneyHomeAction), nameof(ReminderSlipsAction), nameof(PrintPayslipsAction), nameof(SavePhoneListAction),
        nameof(SaveStudentSheetAction), nameof(SearchQuery), nameof(Application.Reports.StudentReportsAction),
        // It puts away the half-made data of a setup that never finished, with its history.
        nameof(StartSetupAgainAction),
    ];

    // TEST-213 takes the key away and gives it back. The tests of one class run one after the other.
    private static bool _licensed = true;

    private static readonly LicenceGate Gate = new(() => _licensed);

    private static readonly CurrentUser Ravi = new(71, "Ravi", Role.Accountant) { Licence = Gate };
    private static readonly CurrentUser Head = new(72, "Head", Role.Principal) { Licence = Gate };
    private static readonly CurrentUser Office = new(73, "Office", Role.Admin) { Licence = Gate };

    private readonly HistoryRepository _history;
    private readonly ReceiptRepository _receipts;
    private readonly UnitOfWorkFactory _work;

    public HistoryTests()
    {
        _pc.Execute($"INSERT INTO app_user (id, username, display_name, role, password_hash, created_at, created_by) VALUES (71, 'ravi', 'Ravi', 'ACCOUNTANT', 'x', {By}), (72, 'head', 'Head', 'PRINCIPAL', 'x', {By}), (73, 'office', 'Office', 'ADMIN', 'x', {By});");
        _history = new HistoryRepository(_pc.Database);
        _receipts = new ReceiptRepository(_pc.Database, _clock);
        _work = new UnitOfWorkFactory(_pc.Database, _clock);
    }

    // TEST-256
    [Fact]
    public async Task An_admin_sees_who_and_when_but_not_the_values_of_money_and_settings_of_the_principal()
    {
        var student = await StudentWithFees();
        var from = Last();
        await Collect(student, 300);
        Assert.True((await Refund((await Collecting(student, 200)).Value.Id, 100)).IsSuccess);
        Assert.True((await Discount(Head, student)).IsSuccess);
        Assert.True((await new SaveSecurityAction(_work).RunAsync(Head, new SecuritySettings(5, false, 7))).IsSuccess);
        Assert.True((await new SaveWeeklyOffAction(_work).RunAsync(Head, [6, 7])).IsSuccess);
        await AdmitAs(Head, "Usha Rao");

        var principal = await Lines(Head, from);
        var admin = await Lines(Office, from);

        // The same rows, with the same people and times.
        Assert.Equal(principal.Select(line => (line.Id, line.At, line.User)), admin.Select(line => (line.Id, line.At, line.User)));
        Assert.All(principal, line => Assert.False(line.IsHidden));
        Assert.All(admin.Where(line => line.IsHidden), line => Assert.True(
            line is { About: null, Reason: null, Values.Count: 0 }, line.ToString()));

        var hidden = new[] { "Receipt saved", "Money paid back", "Discount given", "Setting changed" };
        Assert.All(hidden, what => Assert.Contains(principal, line => line.What == what && line.Values.Count > 0));

        foreach (var line in admin.Where(line => line.What is "Receipt saved" or "Money paid back" or "Discount given" or "Fees made" or "Fees changed"))
        {
            Assert.True(line is { IsHidden: true, About: null, Reason: null, Values.Count: 0 }, line.ToString());
        }

        var settings = admin.Where(line => line.What == "Setting changed").ToList();
        Assert.Equal([false, true], settings.Select(line => line.IsHidden).Order());
        var open = settings.Single(line => !line.IsHidden);
        Assert.Equal(("Weekly off days", new HistoryValue("Weekly off days", "Sunday", "Saturday, Sunday")), (open.About, open.Values.Single()));
        var lockTime = principal.Single(line => line.About == "Minutes before the screen locks");
        Assert.Equal(new HistoryValue("Minutes before the screen locks", "10", "5"), lockTime.Values.Single());

        var admitted = admin.Single(line => line.What == "Student admitted");
        Assert.Equal((false, "Usha Rao"), (admitted.IsHidden, admitted.About));
        Assert.Contains(new HistoryValue("Name", null, "Usha Rao"), admitted.Values);
    }

    // DEC-82: the query leaves the values out, not only the screen.
    [Fact]
    public void Only_what_is_named_is_open_to_an_admin()
    {
        var access = HistoryAccess.For(Role.Admin);

        Assert.True(HistoryAccess.For(Role.Principal).Everything);
        Assert.False(access.Everything);
        Assert.Empty(access.Entities.Intersect(HistoryAccess.Of(HistoryKind.Fees)).Except(["financial_year"]));
        Assert.Equal(
            Settings.All.Where(setting => setting.Owner == SettingOwner.PrincipalOrAdmin).Select(setting => setting.Key),
            access.Settings);
        Assert.Contains("student", access.Entities);
        Assert.Contains("refund", HistoryAccess.Of(HistoryKind.Fees));
        Assert.DoesNotContain("staff_advance", access.Entities);
        Assert.DoesNotContain("staff_salary", access.Entities);

        // A kind of record that nobody has thought of yet.
        Add(Head, new HistoryEntry("ADD", "payslip", 5, "Raise", NewValues: new { netPaise = 5000 }));
        Assert.True(Page(access).Lines[0] is { IsHidden: true, Reason: null });
        Assert.False(Page(HistoryAccess.For(Role.Principal)).Lines[0].IsHidden);
    }

    [Theory]
    [InlineData(Role.Accountant)]
    [InlineData(Role.AdmissionClerk)]
    [InlineData(Role.Receptionist)]
    [InlineData(Role.Teacher)]
    public async Task Nobody_else_opens_the_history(Role role)
    {
        var user = new CurrentUser(1, "Other", role);

        Assert.Equal(AppErrorKind.Permission, (await new ReadHistoryAction(_history).RunAsync(user, new(), 1)).Error!.Kind);
        Assert.Equal(AppErrorKind.Permission, (await new ReadHistoryAction(_history).UsersAsync(user)).Error!.Kind);
        Assert.Equal(AppErrorKind.Permission, (await new CheckHistoryAction(_history).RunAsync(user)).Error!.Kind);
    }

    [Fact]
    public void The_filters_and_the_pages_follow_each_other()
    {
        var first = Last();

        foreach (var day in Enumerable.Range(1, 60))
        {
            _clock.Today = Date("2030-01-01").AddDays(day - 1);
            Add(day % 2 == 0 ? Ravi : Head, new HistoryEntry("LOGIN", day % 3 == 0 ? "backup_log" : "app_user", 71));
        }

        var filter = new HistoryFilter(Date("2030-01-01"), Date("2030-03-01"));
        Assert.Equal((60, 50, true), (Page(filter: filter).Count, Page(filter: filter).Lines.Count, Page(filter: filter).Any));
        Assert.Equal([first + 60, first + 59], Page(filter: filter).Lines.Take(2).Select(line => line.Id));
        Assert.Equal((2, first + 10, 10), (Page(filter: filter, page: 2).Page, Page(filter: filter, page: 2).Lines[0].Id, Page(filter: filter, page: 2).Lines.Count));
        Assert.Equal(2, Page(filter: filter, page: 99).Page);
        Assert.Equal(first + 1, Page(filter: filter with { OldestFirst = true }).Lines[0].Id);

        // Both days are in, and a day is counted in the time of this PC.
        Assert.Equal(3, Page(filter: new HistoryFilter(Date("2030-01-10"), Date("2030-01-12"))).Count);
        Assert.Equal(30, Page(filter: filter with { UserId = 71 }).Count);
        Assert.Equal(20, Page(filter: filter with { Kind = HistoryKind.Backups }).Count);
        Assert.Equal(10, Page(filter: filter with { Kind = HistoryKind.Backups, UserId = 71 }).Count);
        // The first and the last day there are (BUG-138).
        Assert.Equal(Page().Count, Page(filter: new HistoryFilter(DateOnly.MinValue, DateOnly.MaxValue)).Count);

        var none = Page(filter: new HistoryFilter(Date("2031-01-01")));
        Assert.Equal((0, 1, true), (none.Count, none.Page, none.Any));

        Assert.Equal(["Head", "Office", "Ravi", "System"], _history.Users().Value.Select(user => user.Name));
    }

    // TEST-123. SetupTests and BackupPageTests run the rest.
    [Fact]
    public async Task Every_saving_action_adds_a_history_row_with_its_user()
    {
        var watch = new HistoryWatch(() => _pc.Database, licensed =>
        {
            _licensed = licensed;
            Gate.Reset();
        });
        var (discounts, fines, classes) = (new DiscountRepository(_pc.Database, _clock), new LateFineRepository(_pc.Database, _clock), new ClassStore(_pc.Database, _clock));

        await watch.Step(nameof(ConfirmClockAction), Head,
            () => new ConfirmClockAction(new DailyData(_pc.Database, _pc.Reader(), _clock)).RunAsync(Head));
        await Setting();
        await People();
        await Classes();
        await Fees();
        await Students();
        await Exams();
        await Attendance();
        await Payroll();
        await NewYear();

        var all = typeof(IAction).Assembly.GetTypes().Where(type => type is { IsClass: true } && type.IsAssignableTo(typeof(IAction)))
            .Select(type => type.Name).Where(name => !name.StartsWith("Read", StringComparison.Ordinal));
        Assert.Equal(all.Except(SaveNothing).Except(OfSetup).Except(OfBackups).Order(StringComparer.Ordinal), watch.Ran);
        return;

        async Task Setting()
        {
            var school = new SchoolStore(_pc.Database, _clock);
            var page = school.Read().Value;
            await watch.Step(nameof(SaveSchoolAction), Head,
                () => new SaveSchoolAction(school).RunAsync(Head, page.Profile with { Phone = "0141-222" }, page.Version, null, false));
            await watch.Step(nameof(SaveSecurityAction), Head, () => new SaveSecurityAction(_work).RunAsync(Head, new(5, true, 3)));
            await watch.Step(nameof(SaveWeeklyOffAction), Office, () => new SaveWeeklyOffAction(_work).RunAsync(Office, [6, 7]));
            await watch.Step(nameof(SavePrintingAction), Office,
                () => new SavePrintingAction(_work, new Pc()).RunAsync(Office, new PcSettings("Office", ReceiptLayout.Thermal), true));
            await watch.Step(nameof(SaveLateFineAction), Head,
                () => new SaveLateFineAction(_work).RunAsync(Head, new(FineType.Fixed, Rupees(50), 0, Money.Zero)));
            await watch.Step(nameof(SaveOtherFeeRulesAction), Head,
                () => new SaveOtherFeeRulesAction(_work).RunAsync(Head, new(MidYearJoiner.FullYear, Rupees(500), Rupees(100))));
            var percents = new FeePercents(_clock);
            var fill = (await new ReadAutoFillAction(_work, percents).RunAsync(Head)).Value;
            await watch.Step(nameof(SaveAutoFillAction), Head,
                () => new SaveAutoFillAction(_work, percents).RunAsync(Head, fill with { Mode = SplitMode.Proportional }));

            var holidays = new HolidayStore(_pc.Database, _clock);
            var diwali = new NewHoliday("Diwali", new(2026, 11, 8), new(2026, 11, 9), HolidayFor.Both);
            await watch.Step(nameof(AddHolidayAction), Office, () => new AddHolidayAction(holidays).RunAsync(Office, diwali, true));
            var saved = holidays.Read().Value.Single(one => one.Name == "Diwali");
            await watch.Step(nameof(ChangeHolidayAction), Office,
                () => new ChangeHolidayAction(holidays).RunAsync(Office, saved.Id, saved.Version, diwali with { Name = "Deepavali" }, true));
            await watch.Step(nameof(RemoveHolidayAction), Office,
                () => new RemoveHolidayAction(holidays).RunAsync(Office, saved.Id, saved.Version + 1));

            var houses = new HouseStore(_pc.Database, _clock);
            await watch.Step(nameof(AddHouseAction), Office, () => new AddHouseAction(houses).RunAsync(Office, "Ashoka", HouseColour.Red));
            var ashoka = houses.Read().Value.Single(one => one.Name == "Ashoka");
            await watch.Step(nameof(ChangeHouseAction), Office,
                () => new ChangeHouseAction(houses).RunAsync(Office, ashoka.Id, ashoka.Version, "Ashok", HouseColour.Blue));
            await watch.Step(nameof(SetHouseActiveAction), Office,
                () => new SetHouseActiveAction(houses).RunAsync(Office, ashoka.Id, ashoka.Version + 1, false));

            var transport = new TransportStore(_pc.Database, _clock);
            await watch.Step(nameof(AddVehicleAction), Office,
                () => new AddVehicleAction(transport).RunAsync(Office, new VehicleDetails("RJ14 PA 1234", "Big bus", 40, "Ramesh", "9876500001")));
            var bus = transport.Vehicles().Value.Single();
            await watch.Step(nameof(ChangeVehicleAction), Office,
                () => new ChangeVehicleAction(transport).RunAsync(Office, bus.Id, bus.Version, new VehicleDetails("RJ14 PA 1234", "Big bus", 45, "Ramesh", "9876500001")));
            await watch.Step(nameof(AddRouteAction), Office, () => new AddRouteAction(transport).RunAsync(Office, "North", bus.Id));
            var north = transport.Routes().Value.Single();
            await watch.Step(nameof(ChangeRouteAction), Office, () => new ChangeRouteAction(transport).RunAsync(Office, north.Id, north.Version, "North side", null));
            await watch.Step(nameof(AddStopAction), Office,
                () => new AddStopAction(transport).RunAsync(Office, north.Id, new StopDetails("Gandhi Nagar", 1, "07:15", "14:30", Money.FromRupees(800))));
            var gandhi = transport.Stops(north.Id).Value.Single();
            await watch.Step(nameof(ChangeStopAction), Office,
                () => new ChangeStopAction(transport).RunAsync(Office, gandhi.Id, gandhi.Version, new StopDetails("Gandhi Nagar", 1, "07:15", "14:30", Money.FromRupees(900))));
            await watch.Step(nameof(SetStopActiveAction), Office, () => new SetStopActiveAction(transport).RunAsync(Office, gandhi.Id, gandhi.Version + 1, false));
            await watch.Step(nameof(SetRouteActiveAction), Office, () => new SetRouteActiveAction(transport).RunAsync(Office, north.Id, north.Version + 1, false));
            await watch.Step(nameof(SetVehicleActiveAction), Office, () => new SetVehicleActiveAction(transport).RunAsync(Office, bus.Id, bus.Version + 1, false));
        }

        async Task People()
        {
            var details = new UserDetails("meena", "Meena", Role.Receptionist, null);
            await watch.Step(nameof(AddUserAction), Office, () => new AddUserAction(_work).RunAsync(Office, details));
            (long Id, long Version) Meena() => (Number("SELECT id FROM app_user WHERE username = 'meena';"), Number("SELECT row_version FROM app_user WHERE username = 'meena';"));
            await watch.Step(nameof(EditUserAction), Office,
                () => new EditUserAction(_work, _clock).RunAsync(Office, Meena().Id, Meena().Version, details with { DisplayName = "Meena Rao" }));
            await watch.Step(nameof(ResetPasswordAction), Office, () => new ResetPasswordAction(_work, _clock).RunAsync(Office, Meena().Id, Meena().Version));
            await watch.Step(nameof(SwitchOffUserAction), Office, () => new SwitchOffUserAction(_work, _clock).RunAsync(Office, Meena().Id, Meena().Version));
            await watch.Step(nameof(SwitchOnUserAction), Office, () => new SwitchOnUserAction(_work, _clock).RunAsync(Office, Meena().Id, Meena().Version));

            var teacher = new StaffDetails("Sunita Verma", null, "Teacher", null, null, null, new(2020, 4, 1));
            await watch.Step(nameof(AddStaffAction), Head, () => new AddStaffAction(_work, _clock).RunAsync(Head, teacher, null));
            (long Id, long Version) Sunita() => (Number("SELECT id FROM staff;"), Number("SELECT row_version FROM staff;"));
            await watch.Step(nameof(EditStaffAction), Head,
                () => new EditStaffAction(_work, _clock).RunAsync(Head, Sunita().Id, Sunita().Version, teacher with { Designation = "Senior teacher" }));
            await watch.Step(nameof(LinkStaffLoginAction), Head,
                () => new LinkStaffLoginAction(_work, _clock).RunAsync(Head, Sunita().Id, Meena().Id));
            await watch.Step(nameof(MarkStaffLeftAction), Head,
                () => new MarkStaffLeftAction(_work, _clock).RunAsync(Head, Sunita().Id, Sunita().Version, _clock.Today, "Moved away", true));
            await watch.Step(nameof(RejoinStaffAction), Head,
                () => new RejoinStaffAction(_work, _clock).RunAsync(Head, Sunita().Id, Sunita().Version, _clock.Today));

            var bonus = new SalaryPartInput("Bonus", SalaryKind.Earning, false, false);
            await watch.Step(nameof(AddSalaryPartAction), Head, () => new AddSalaryPartAction(_work, _clock).RunAsync(Head, bonus));
            (long Id, long Version) Bonus() => (Number("SELECT id FROM salary_component WHERE name = 'Bonus';"), Number("SELECT row_version FROM salary_component WHERE name = 'Bonus';"));
            await watch.Step(nameof(ChangeSalaryPartAction), Head,
                () => new ChangeSalaryPartAction(_work, _clock).RunAsync(Head, Bonus().Id, Bonus().Version, bonus with { ReducesWithAbsence = true }));
            await watch.Step(nameof(SetSalaryPartActiveAction), Head,
                () => new SetSalaryPartActiveAction(_work, _clock).RunAsync(Head, Bonus().Id, Bonus().Version, false));
            await watch.Step(nameof(SaveStaffSalaryAction), Head,
                () => new SaveStaffSalaryAction(_work, _clock).RunAsync(Head, Sunita().Id, _clock.Today, [new(Number("SELECT id FROM salary_component WHERE is_basic = 1;"), 2_000_000, null)]));

            await watch.Step(nameof(AddStaffAdvanceAction), Head,
                () => new AddStaffAdvanceAction(_work, _clock).RunAsync(Head, Sunita().Id, _clock.Today, 500_000, 100_000, PaymentMode.Upi, null));
            await watch.Step(nameof(CancelStaffAdvanceAction), Head,
                () => new CancelStaffAdvanceAction(_work, _clock).RunAsync(Head, Number("SELECT id FROM staff_advance;"), "Given twice"));

            var shift = new ShiftDetails("Early", new(7, 0), new(13, 0), 10, 240, 2, [7]);
            await watch.Step(nameof(SaveShiftAction), Head, () => new SaveShiftAction(_work, _clock).RunAsync(Head, null, shift));
            var early = Number("SELECT id FROM shift_group WHERE name = 'Early';");
            await watch.Step(nameof(SetShiftActiveAction), Head, () => new SetShiftActiveAction(_work, _clock).RunAsync(Head, early, false));
            await new SetShiftActiveAction(_work, _clock).RunAsync(Head, early, true);
            await watch.Step(nameof(AssignShiftAction), Head, () => new AssignShiftAction(_work, _clock).RunAsync(Head, Sunita().Id, early, _clock.Today));
            await watch.Step(nameof(SaveMachineAction), Head,
                () => new SaveMachineAction(_work, _clock).RunAsync(Head, null, new MachineDetails("Front gate", "192.168.1.50", 5005)));
            var gate = Number("SELECT id FROM attendance_machine WHERE name = 'Front gate';");
            await watch.Step(nameof(SetMachineActiveAction), Head, () => new SetMachineActiveAction(_work, _clock).RunAsync(Head, gate, false));
            await watch.Step(nameof(MatchMachineUserAction), Head, () => new MatchMachineUserAction(_work, _clock).RunAsync(Head, gate, "7", Sunita().Id));
            await watch.Step(nameof(UnmatchMachineUserAction), Head,
                () => new UnmatchMachineUserAction(_work, _clock).RunAsync(Head, Number("SELECT id FROM machine_user;")));
            await watch.Step(nameof(AddLeaveAction), Head,
                () => new AddLeaveAction(_work, _clock).RunAsync(Head, Sunita().Id, _clock.Today, _clock.Today, true, "Family"));
            await watch.Step(nameof(CancelLeaveAction), Head,
                () => new CancelLeaveAction(_work, _clock).RunAsync(Head, Sunita().Id, Number("SELECT id FROM staff_leave;")));
            await watch.Step(nameof(SaveLeaveByAction), Head, () => new SaveLeaveByAction(_work).RunAsync(Head, LeaveBy.AllOffice));
            _pc.Execute("DELETE FROM daily_staff_attendance;");
            await watch.Step(nameof(WorkOutDaysAction), Head, () => new WorkOutDaysAction(_work, _clock).RunAsync(Head, _clock.Today, _clock.Today));
            _pc.Execute($"INSERT INTO daily_staff_attendance (staff_id, attendance_date, status, source, created_at, created_by) VALUES ({Sunita().Id}, '{_clock.Today.AddDays(-1):yyyy-MM-dd}', 'PRESENT', 'MACHINE', {By});");
            await watch.Step(nameof(FinaliseDayAction), Head, () => new FinaliseDayAction(_work, _clock).RunAsync(Head, Sunita().Id, _clock.Today.AddDays(-1)));
            await watch.Step(nameof(MarkStaffDayAction), Head, () => new MarkStaffDayAction(_work, _clock).RunAsync(Head, Sunita().Id, _clock.Today, SchoolManager.Domain.Attendance.DayStatus.Late));
            await watch.Step(nameof(MarkEveryonePresentAction), Head, () => new MarkEveryonePresentAction(_work, _clock).RunAsync(Head, _clock.Today.AddDays(-2)));
            await watch.Step(nameof(SaveFirstPunchCutoffAction), Head, () => new SaveFirstPunchCutoffAction(_work, _clock).RunAsync(Head, 120));
            await watch.Step(nameof(SaveStaffTodayOrderAction), Head, () => new SaveStaffTodayOrderAction(_work).RunAsync(Head, StaffTodayOrder.ByName));
            var lateDay = _clock.Today.AddDays(-3);
            _pc.Execute($"INSERT INTO daily_staff_attendance (staff_id, attendance_date, status, source, review_reason, created_at, created_by) VALUES ({Sunita().Id}, '{lateDay:yyyy-MM-dd}', 'ABSENT', 'MACHINE', 'Late punch needs approval: first punch 11:42', {By});");
            await watch.Step(nameof(DecideLatePunchAction), Head, () => new DecideLatePunchAction(_work, _clock).RunAsync(Head, Sunita().Id, lateDay, LateChoice.Late, "Meeting"));
            await watch.Step(nameof(SaveMachineAction), Head, () => new SaveMachineAction(_work, _clock).RunAsync(Head, null, new MachineDetails("Back gate", null, null)));
            var back = Number("SELECT id FROM attendance_machine WHERE name = 'Back gate';");
            var file = PunchFileReader.Read("back.csv", System.Text.Encoding.UTF8.GetBytes($"User ID,Date,Time\n9,{_clock.Today.AddDays(-1):yyyy-MM-dd},08:00\n"), null).Value;
            await watch.Step(nameof(ImportPunchesAction), Head,
                () => new ImportPunchesAction(_work, _clock).RunAsync(Head, back, file, new ColumnMap(true, "User ID", "Date", "Time", null, DateOrder.DayFirst)));
            _pc.Execute($"UPDATE attendance_machine SET adapter_code = 'REALTIME_T52_LAN', ip_address = '127.0.0.1', port = 5005 WHERE id = {back};");
            await watch.Step(nameof(GetFromMachineAction), Head,
                () => new GetFromMachineAction(_work, new OneLanPunch(_clock.Today.AddDays(-1).ToDateTime(new TimeOnly(8, 30))), new MachineReadGate(), _clock).RunAsync(Head, back));
            await watch.Step(nameof(SaveMachineLinkAction), Head,
                () => new SaveMachineLinkAction(_work, _clock).RunAsync(Head, back, new MachineLinkSettings(GetFromMachineAction.LanCodeText, 2, 10)));
            await watch.Step(nameof(SetMachineLinkAction), Head, () => new SetMachineLinkAction(_work, _clock).RunAsync(Head, back, true));
            await watch.Step(nameof(FixMachineClockAction), Head, () => new FixMachineClockAction(_work, new OneLanPunch(_clock.Today.ToDateTime(new TimeOnly(8, 30))), new MachineReadGate(), _clock).RunAsync(Head, back, true));
            await watch.Step(nameof(FinaliseDateAction), Head, () => new FinaliseDateAction(_work, _clock).RunAsync(Head, _clock.Today.AddDays(-2)));
        }

        async Task Classes()
        {
            var level = Number("SELECT id FROM class_level WHERE name = 'Class 3';");
            await watch.Step(nameof(SaveClassesAction), Head,
                () => new SaveClassesAction(classes).RunAsync(Head, new ClassChanges([1, 2, level], [new SectionRow(level, null, "A")])));
            await watch.Step(nameof(SaveSubjectsAction), Head, () => new SaveSubjectsAction(classes).RunAsync(Head, new SubjectChanges(
                level, null, [new NewSubject("Yoga", null, true)], [new StudiedSubject("Yoga", true)])));
            await watch.Step(nameof(SaveSubjectsAction), Head,
                () => new SaveSubjectsAction(classes).RunAsync(Head, new SubjectChanges(level, null, [new NewSubject("Chess", null, true)], [])
                {
                    ReadVersions = classes.ReadSubjects(level, null).Value.ReadVersions,
                }));
            var yoga = classes.ReadSubjects(null, null).Value.Subjects.Single(one => one.Name == "Chess");
            await watch.Step(nameof(RenameSubjectAction), Head, () => new RenameSubjectAction(classes).RunAsync(Head, yoga.Id, yoga.Version, "Chess club", null));
            await watch.Step(nameof(RemoveSubjectAction), Head, () => new RemoveSubjectAction(classes).RunAsync(Head, yoga.Id, yoga.Version + 1));
            var section = classes.ReadClasses().Value.Sections.Single(one => one.ClassId == level);
            var teachers = new TeacherStore(_pc.Database, _clock);
            var sunita = Number("SELECT id FROM staff;");
            await watch.Step(nameof(SetClassTeacherAction), Head,
                () => new SetClassTeacherAction(teachers).RunAsync(Head, section.Id, section.Version, sunita));
            await watch.Step(nameof(AddSectionTeacherAction), Head,
                () => new AddSectionTeacherAction(teachers).RunAsync(Head, section.Id, sunita, null));
            var given = teachers.ReadTeachers().Value.Sections.Single(one => one.SectionId == section.Id);
            await watch.Step(nameof(RemoveSectionTeacherAction), Head,
                () => new RemoveSectionTeacherAction(teachers).RunAsync(Head, given.Teachers.Single().Id));
            section = classes.ReadClasses().Value.Sections.Single(one => one.ClassId == level);
            await watch.Step(nameof(SetClassTeacherAction), Head,
                () => new SetClassTeacherAction(teachers).RunAsync(Head, section.Id, section.Version, null));
            section = classes.ReadClasses().Value.Sections.Single(one => one.ClassId == level);
            await watch.Step(nameof(RenameSectionAction), Head, () => new RenameSectionAction(classes).RunAsync(Head, section.Id, section.Version, "B"));
            await watch.Step(nameof(RemoveSectionAction), Head, () => new RemoveSectionAction(classes).RunAsync(Head, section.Id, section.Version + 1));
        }

        async Task Exams()
        {
            var exams = new ExamStore(_pc.Database, _clock);
            var level = Number("SELECT min(id) FROM class_level;");
            _pc.Execute($"""
                INSERT INTO subject (id, name, kind, created_at, created_by) VALUES (871, 'Maths', 'MAIN', {By});
                INSERT INTO class_subject (id, academic_year_id, class_level_id, subject_id, created_at, created_by) VALUES (871, 1, {level}, 871, {By});
                """);
            await watch.Step(nameof(AddExamAction), Head, () => new AddExamAction(exams).RunAsync(Head, "Half-yearly"));
            var exam = exams.Read().Value.Exams.Single();
            await watch.Step(nameof(RenameExamAction), Head, () => new RenameExamAction(exams).RunAsync(Head, exam.Id, exam.Version, "Half yearly"));
            exam = exams.Read().Value.Exams.Single();
            var subjects = new[] { new ExamSubjectRow(871, "Maths", 8000, 3300, null) };
            await watch.Step(nameof(SaveExamClassAction), Head,
                () => new SaveExamClassAction(exams).RunAsync(Head, new SaveExamClass(exam.Id, level, null, 40, 0, subjects)));
            var saved = exams.Read().Value.Exams.Single().Classes.Single();
            await watch.Step(nameof(SaveExamClassAction), Head,
                () => new SaveExamClassAction(exams).RunAsync(Head, new SaveExamClass(exam.Id, level, null, 50, saved.Version, subjects)));
            saved = exams.Read().Value.Exams.Single().Classes.Single();

            // Marks, an activity grade and a remark of one student.
            _pc.Execute($"""
                INSERT INTO subject (id, name, kind, created_at, created_by) VALUES (872, 'Art', 'ACTIVITY', {By});
                INSERT INTO class_subject (id, academic_year_id, class_level_id, subject_id, created_at, created_by) VALUES (872, 1, {level}, 872, {By});
                INSERT INTO class_section (id, academic_year_id, class_level_id, name, created_at, created_by) VALUES (8710, 1, {level}, 'M', {By});
                INSERT INTO student (id, admission_no, full_name, search_text, date_of_birth, gender, admission_date, status, created_at, created_by)
                VALUES (8710, 'MK8710', 'Mira', 'mira', '2015-01-01', 'FEMALE', '2026-04-01', 'ACTIVE', {By});
                INSERT INTO enrolment (id, student_id, academic_year_id, class_section_id, roll_no, joined_on, created_at, created_by)
                VALUES (8710, 8710, 1, 8710, 1, '2026-04-01', {By});
                """);
            var marks = new MarksStore(_pc.Database, _clock);
            var paper = marks.Choices(null).Value.Exams.Single().Sections.Single(one => one.SectionId == 8710).Papers.Single().ExamSubjectId;
            await watch.Step(nameof(SaveMarkAction), Head,
                () => new SaveMarkAction(marks).RunAsync(Head, paper, 8710, 8710, 0, new MarkEntry(MarkStatus.Scored, 7200)));
            await watch.Step(nameof(ActivityGradeAction), Head,
                () => new ActivityGradeAction(marks).RunAsync(Head, exam.Id, 872, 8710, 8710, 0, "A1"));
            await watch.Step(nameof(RemarkAction), Head,
                () => new RemarkAction(marks).RunAsync(Head, exam.Id, 8710, 8710, 0, "Good work"));
            // Results: worked out, decided, finalised and unlocked again (the shares of the class are made 100 first).
            _pc.Execute("UPDATE exam_class SET share_percent = 100;");
            var results = new ResultsStore(_pc.Database, _clock);
            await watch.Step(nameof(WorkOutResultsAction), Head, () => new WorkOutResultsAction(results).RunAsync(Head, 8710));
            await watch.Step(nameof(DecideResultAction), Head, () => new DecideResultAction(results).RunAsync(Head, 8710, 8710, "REPEAT", "Long illness"));
            await watch.Step(nameof(FinaliseResultsAction), Head, () => new FinaliseResultsAction(results).RunAsync(Head, 8710));
            await watch.Step(nameof(UnlockResultsAction), Head, () => new UnlockResultsAction(results).RunAsync(Head, 8710, "Marks were wrong"));
            _pc.Execute("DELETE FROM final_result WHERE enrolment_id = 8710;");
            await watch.Step(nameof(SaveMarkAction), Head,
                () => new SaveMarkAction(marks).RunAsync(Head, paper, 8710, 8710, 1, new MarkEntry(MarkStatus.NotEntered, null)));
            await watch.Step(nameof(ActivityGradeAction), Head,
                () => new ActivityGradeAction(marks).RunAsync(Head, exam.Id, 872, 8710, 8710, 1, null));
            await watch.Step(nameof(RemarkAction), Head,
                () => new RemarkAction(marks).RunAsync(Head, exam.Id, 8710, 8710, 1, ""));
            await watch.Step(nameof(RemoveExamClassAction), Head, () => new RemoveExamClassAction(exams).RunAsync(Head, saved.Id, saved.Version));
            await watch.Step(nameof(SaveGradeScaleAction), Head,
                () => new SaveGradeScaleAction(exams).RunAsync(Head, [new GradeBand("Pass", 3300), new GradeBand("Fail", 0)]));
            await watch.Step(nameof(RemoveExamAction), Head, () => new RemoveExamAction(exams).RunAsync(Head, exam.Id, exam.Version));
        }

        async Task NewYear()
        {
            // A new school year: the dates, the classes, one more section, the fee amounts, and the last step.
            _pc.Execute($"INSERT INTO final_result (enrolment_id, outcome, suggestion, decision, detail_json, finalised_at, created_at, created_by) SELECT id, 'PASS', 'PROMOTE', 'PROMOTE', '{{}}', '2027-03-20T09:00:00Z', {By} FROM enrolment WHERE left_on IS NULL AND id NOT IN (SELECT enrolment_id FROM final_result);");
            var year = new NewYearStore(_pc.Database, _clock);
            await watch.Step(nameof(SaveNewYearDatesAction), Head, () => new SaveNewYearDatesAction(year).RunAsync(Head, new("2027-28", new DateOnly(2027, 4, 1), new DateOnly(2028, 3, 31))));
            await watch.Step(nameof(CopyNewYearClassesAction), Head, () => new CopyNewYearClassesAction(year).RunAsync(Head));
            await watch.Step(nameof(AddNewYearSectionAction), Head, () => new AddNewYearSectionAction(year).RunAsync(Head, 1, null, "Z"));
            // The classes that grew: a section in every class for the students who move up.
            _pc.Execute($"INSERT INTO class_section (academic_year_id, class_level_id, name, created_at, created_by) SELECT 2, l.id, s.name, {By} FROM class_level l CROSS JOIN (SELECT DISTINCT name FROM class_section WHERE academic_year_id = 1) s WHERE l.is_active = 1 AND NOT EXISTS (SELECT 1 FROM class_section c WHERE c.academic_year_id = 2 AND c.class_level_id = l.id AND c.name = s.name COLLATE NOCASE);");
            await watch.Step(nameof(CopyNewYearFeesAction), Head, () => new CopyNewYearFeesAction(year).RunAsync(Head));
            var plan = Number("SELECT min(id) FROM fee_plan WHERE academic_year_id = 2;");
            var paise = Number($"SELECT max(amount_paise) + 10000 FROM fee_plan_due WHERE fee_plan_id = {plan};");
            await watch.Step(nameof(SaveNewYearFeesAction), Head, () => new SaveNewYearFeesAction(year).RunAsync(Head, [new NewYearFeeChange(plan, paise)]));
            _pc.Execute($"INSERT INTO class_section (academic_year_id, class_level_id, stream_id, name, created_at, created_by) SELECT 2, 1, (SELECT min(id) FROM stream), 'Y', {By};");
            var streamed = Number("SELECT max(id) FROM class_section;");
            await watch.Step(nameof(SaveNewYearPlaceAction), Head, () => new SaveNewYearPlaceAction(year).RunAsync(Head, 11, null, streamed));
            await watch.Step(nameof(StartNewYearAction), Head, () => new StartNewYearAction(year, new TestBackups()).RunAsync(Head, "C:\\Backups"));
        }

        async Task Payroll()
        {
            var payroll = new PayrollRepository(_pc.Database, _clock);
            _clock.Today = Date("2026-06-10");
            _pc.Execute($"INSERT INTO staff (staff_no, full_name, designation, joined_on, created_at, created_by) VALUES ('S9001', 'Payroll Person', 'Teacher', '2026-04-01', {By});");
            var staff = Number("SELECT id FROM staff WHERE staff_no = 'S9001';");
            _pc.Execute($"INSERT INTO staff_salary (staff_id, from_date, created_at, created_by) VALUES ({staff}, '2026-04-01', {By});");
            _pc.Execute("INSERT INTO staff_salary_line (staff_salary_id, component_id, amount_paise) VALUES ((SELECT max(id) FROM staff_salary), (SELECT id FROM salary_component WHERE is_basic = 1), 3000000);");

            for (var day = 1; day <= 31; day++)
            {
                _pc.Execute($"INSERT INTO daily_staff_attendance (staff_id, attendance_date, status, source, is_final, created_at, created_by) VALUES ({staff}, '2026-05-{day:D2}', 'PRESENT', 'MANUAL', 1, {By});");
            }

            // Other staff of this test who have a salary have final days too, or the run would wait for them (DEC-120).
            var other = Number("SELECT min(id) FROM staff;");

            for (var day = 1; day <= 31; day++)
            {
                _pc.Execute($"INSERT INTO daily_staff_attendance (staff_id, attendance_date, status, source, is_final, created_at, created_by) VALUES ({other}, '2026-05-{day:D2}', 'PRESENT', 'MANUAL', 1, {By}) ON CONFLICT (staff_id, attendance_date) DO UPDATE SET status = 'PRESENT', is_final = 1;");
            }

            await watch.Step(nameof(PreparePayrollRunAction), Ravi, () => new PreparePayrollRunAction(payroll, _clock).RunAsync(Ravi, 2026, 5));
            var slip = (await new ReadPayrollAction(payroll, _clock).RunAsync(Head, 2026, 5)).Value!.Payslips.Single(one => one.StaffNo == "S9001").Id;
            await watch.Step(nameof(AddPayslipCorrectionAction), Ravi,
                () => new AddPayslipCorrectionAction(payroll).RunAsync(Ravi, slip, "April pay was short", PartKind.Earning, Money.FromRupees(100)));
            var line = (await new ReadPayrollAction(payroll, _clock).RunAsync(Head, 2026, 5)).Value!.Payslips.Single(one => one.StaffNo == "S9001").Lines.Single(one => one.IsCorrection).Id;
            await watch.Step(nameof(RemovePayslipCorrectionAction), Ravi, () => new RemovePayslipCorrectionAction(payroll).RunAsync(Ravi, line));
            await watch.Step(nameof(FinalisePayrollRunAction), Head, () => new FinalisePayrollRunAction(payroll, _clock).RunAsync(Head, 2026, 5));
            await watch.Step(nameof(MarkPayslipPaidAction), Ravi,
                () => new MarkPayslipPaidAction(payroll, _clock).RunAsync(Ravi, slip, _clock.Today, PaymentMode.Upi, "UPI 55"));
            await watch.Step(nameof(UndoPayslipPaymentAction), Head,
                () => new UndoPayslipPaymentAction(payroll).RunAsync(Head, slip, "Paid another way"));
        }

        async Task Attendance()
        {
            _clock.Today = Date("2026-04-21");
            var store = new AttendanceStore(_pc.Database, _clock);
            var section = Number("SELECT class_section_id FROM enrolment WHERE left_on IS NULL ORDER BY joined_on DESC LIMIT 1;");
            _clock.Today = Date(Rows("SELECT max(joined_on) FROM enrolment WHERE left_on IS NULL AND class_section_id = " + section + ";").Single());

            for (var round = 0; round < 2; round++)
            {
                var sheet = (await new ReadAttendanceAction(store, _clock).RunAsync(Head, section, _clock.Today)).Value;
                var marks = sheet.Students.Select(one => new AttendanceMark(one.EnrolmentId, round == 0 ? AttendanceStatus.Present : AttendanceStatus.Late)).ToList();
                await watch.Step(nameof(MarkAttendanceAction), Head,
                    () => new MarkAttendanceAction(store, _clock).RunAsync(Head, section, _clock.Today, sheet.Version, marks));
            }
        }

        async Task Fees()
        {
            _ = (Type("Computer"), Type("Tuition"));
            var types = _setup.ReadTypes().Value.Where(type => type.CanChange).ToList();
            await watch.Step(nameof(SaveFeeTypesAction), Head, () => new SaveFeeTypesAction(_setup).RunAsync(
                Head, [.. types.Select(type => type.Name == "Computer" ? type with { SiblingDiscount = !type.SiblingDiscount } : type)]));
            await watch.Step(nameof(SaveFeeAmountsAction), Head, () => new SaveFeeAmountsAction(_setup).RunAsync(
                Head, new FeeAmountChanges([Plan(1, "Tuition", 1000), Plan(1, "Computer", 200), Plan(2, "Tuition", 1200)], _setup.ReadAmounts().Value.Plans)));
            var sibling = _setup.ReadSiblingDiscount().Value;
            await watch.Step(nameof(SaveSiblingDiscountAction), Head, () => new SaveSiblingDiscountAction(_setup).RunAsync(
                Head, sibling with { SecondChild = 1000, LaterChildren = 2000, OlderChildLeaves = SiblingLeaves.StopNextMonth }));
        }

        async Task Students()
        {
            var asha = 0L;
            await watch.Step(nameof(AdmitStudentAction), Office, async () =>
            {
                var admitted = await Admitting(Office, "Asha Rao", "2016-05-01");
                asha = admitted.IsSuccess ? admitted.Value.StudentId!.Value : asha;
                return admitted;
            });
            var older = await AdmitAs(Head, "Dev Rao", "2012-05-01");
            var version = () => Number($"SELECT row_version FROM student WHERE id = {asha};");
            var saved = _students.Read(asha).Value;
            await watch.Step(nameof(EditStudentAction), Office, () => new EditStudentAction(_students, new NoPhotos(), _clock).RunAsync(
                Office, new StudentChange(asha, saved.RowVersion, saved.Student with { Address = "12 Station Road", BloodGroup = "B+" },
                    [saved.Parents[0] with { Phone = "9876500001" }])));
            await watch.Step(nameof(LinkSiblingAction), Office, () => new LinkSiblingAction(_students).RunAsync(Office, asha, older));
            await watch.Step(nameof(RemoveSiblingAction), Office, () => new RemoveSiblingAction(_students).RunAsync(Office, asha, older));

            // A stop is given, and then the bus is stopped. The route and its stop are set up with the actions above.
            _pc.Execute($"INSERT INTO bus_route (id, name, created_at, created_by) VALUES (900, 'South', {By});");
            _pc.Execute($"INSERT INTO bus_stop (id, route_id, name, stop_order, monthly_fee_paise, created_at, created_by) VALUES (900, 900, 'Mansarovar', 1, 100000, {By});");
            var buses = new TransportStore(_pc.Database, _clock);
            await watch.Step(nameof(AssignStopAction), Office, () => new AssignStopAction(buses).RunAsync(Office, asha, 900, _clock.Today));
            await watch.Step(nameof(StopBusAction), Office, () => new StopBusAction(buses).RunAsync(Office, asha, _clock.Today));
            await watch.Step(nameof(ChangeSectionAction), Office, () => new ChangeSectionAction(_students).RunAsync(Office, new SectionChange(asha, version(), 12)));
            await watch.Step(nameof(ChangeSectionAction), Office, () => new ChangeSectionAction(_students).RunAsync(Office, new SectionChange(asha, version(), 11)));
            await watch.Step(nameof(PreviousDuesAction), Head, () => new PreviousDuesAction(_charges).RunAsync(Head, asha, Rupees(700), Money.Zero));

            await watch.Step(nameof(OptOutAction), Head, () => new OptOutAction(_charges).RunAsync(Head, asha, Type("Computer"), "Has one"));
            await watch.Step(nameof(OptOutAction), Head, () => new OptOutAction(_charges).UndoAsync(Head, asha, Type("Computer")));
            await watch.Step(nameof(AddDiscountAction), Ravi, () => Discount(Ravi, asha));
            await watch.Step(nameof(AddDiscountAction), Head, () => Discount(Head, asha));
            var given = (await new ReadDiscountsAction(discounts).RunAsync(Head, asha)).Value;
            await watch.Step(nameof(EndDiscountAction), Head, () => new EndDiscountAction(discounts).RunAsync(Head, given[0].Id, "Job found"));
            await watch.Step(nameof(CancelDiscountAction), Head, () => new CancelDiscountAction(discounts).RunAsync(Head, given[1].Id, "Wrong child"));

            On("2026-04-20");
            await watch.Step(nameof(RemoveFineAction), Head, () => new RemoveFineAction(fines).RunAsync(Head, asha, Date("2026-04-10"), Rupees(10), "Was ill"));
            SavedReceipt receipt = null!;
            await watch.Step(nameof(CollectFeeAction), Ravi, async () =>
            {
                var collected = await Collecting(asha, 1000);
                receipt = collected.IsSuccess ? collected.Value : receipt;
                return collected;
            });
            // Printing a saved receipt again needs no key (BUG-158).
            _licensed = false;
            Gate.Reset();
            var again = await new PrintReceiptAction(_receipts, new Pc(), null!).RunAsync(Ravi, receipt.Print, duplicate: true);
            Assert.True(again.IsSuccess, again.Error?.Message);
            _licensed = true;
            Gate.Reset();

            await watch.Step(nameof(CancelReceiptAction), Ravi, () => new CancelReceiptAction(_receipts).RunAsync(Ravi, receipt.Id, "Paid twice"));
            var refunded = (await Collecting(asha, 300)).Value.Id;
            await watch.Step(nameof(RefundAction), Head, () => Refund(refunded, 100));
            var book = new DailyBookRepository(_pc.Database, _clock);
            var category = book.Categories().Value[0].Id;
            var paid = (await new AddExpenseAction(book, _clock).RunAsync(Ravi, new NewExpense(_clock.Today, category, "Power company", Rupees(800), PaymentMode.Cash))).Value;
            await watch.Step(nameof(AddExpenseAction), Ravi, () => new AddExpenseAction(book, _clock).RunAsync(Ravi, new NewExpense(_clock.Today, category, "Power company", Rupees(300), PaymentMode.Upi, "UPI 7")));
            await watch.Step(nameof(CancelExpenseAction), Ravi, () => new CancelExpenseAction(book).RunAsync(Ravi, paid.Id, "Typed twice"));
            var moved = (await new AddCashMovementAction(book).RunAsync(Ravi, new NewCashMovement(MovementKind.Added, Rupees(100)))).Value;
            await watch.Step(nameof(AddCashMovementAction), Ravi, () => new AddCashMovementAction(book).RunAsync(Ravi, new NewCashMovement(MovementKind.ToBank, Rupees(200), "Deposit")));
            await watch.Step(nameof(CancelCashMovementAction), Ravi, () => new CancelCashMovementAction(book).RunAsync(Ravi, moved, "Typed twice"));
            var counted = _clock.Today.AddDays(-1);
            await watch.Step(nameof(CloseDayAction), Ravi, () => new CloseDayAction(book, _clock).RunAsync(Ravi, new NewCount(counted, Rupees(5), "Found in the box")));
            await watch.Step(nameof(ReopenDayAction), Head, () => new ReopenDayAction(book).RunAsync(Head, counted, "Counted wrong"));
            var cheque = (await Collecting(asha, 1000, PaymentMode.Cheque)).Value.Id;
            await watch.Step(nameof(ClearChequeAction), Ravi, () => new ClearChequeAction(_receipts).RunAsync(Ravi, cheque));
            await watch.Step(nameof(BounceChequeAction), Head, () => new BounceChequeAction(_receipts).RunAsync(Head, cheque, "No money"));
            Assert.Equal(1, Number("SELECT count(*) FROM charge WHERE source = 'BOUNCE';"));
            var bounced = (await Lines(Head, 0)).First(line => line.What == "Cheque bounced");
            Assert.Contains(new HistoryValue("Cheque", "Cleared", "Bounced"), bounced.Values);
            Assert.Contains(new HistoryValue("Charge for the bounced cheque", null, "₹100"), bounced.Values);
            SavedCertificate certificate = null!;
            await watch.Step(nameof(IssueCertificateAction), Office, async () =>
            {
                var issued = await new IssueCertificateAction(_students, _clock, null).RunAsync(
                    Office, new IssueCertificate(asha, version(), CertificateKind.Character, null, null, "Good"));
                certificate = issued.IsSuccess ? issued.Value : certificate;
                return issued;
            });
            await watch.Step(nameof(SaveIdCardLookAction), Head, () => new SaveIdCardLookAction(new IdCardLookStore(_pc.Database, _clock)).RunAsync(Head, new(IdCardStyle.Round, 4, true)));
            await watch.Step(nameof(ExportIdCardsAction), Head, () => new ExportIdCardsAction(_students, new NoPdf()).RunAsync(Head, new(Path.GetTempPath(), IdCardPageType.Sheet), null, TestContext.Current.CancellationToken), worksWithoutAKey: true);
            await watch.Step(nameof(SaveCertificateLookAction), Head, () => new SaveCertificateLookAction(new CertificateLookStore(_pc.Database, _clock)).RunAsync(Head, new(CertificateDesign.Classic)));
            await watch.Step(nameof(CancelCertificateAction), Head, () => new CancelCertificateAction(_students).RunAsync(Head, certificate.Id, "Wrong name"));
            await watch.Step(nameof(MarkLeftAction), Office, () => new MarkLeftAction(_students, _clock).RunAsync(Office, new Leaving(asha, version(), _clock.Today, "Moved")));
            On("2026-04-21");
            await watch.Step(nameof(TakeBackAction), Office, () => new TakeBackAction(_students, _clock).RunAsync(Office, new Returning(asha, version(), _clock.Today)));

            // Fees that were never made, as after an older version of the app.
            _pc.Execute($"INSERT INTO student (id, admission_no, full_name, date_of_birth, gender, admission_date, search_text, created_at, created_by) VALUES (900, 'X900', 'Ila Rao', '2016-05-01', 'FEMALE', '2026-04-01', 'ila rao', {By});");
            _pc.Execute($"INSERT INTO enrolment (student_id, academic_year_id, class_section_id, joined_on, created_at, created_by) VALUES (900, 1, 11, '2026-04-01', {By});");
            await watch.Step(nameof(CreateChargesAction), Head, () => new CreateChargesAction(_charges).RunAsync(Head));

            var group = Rows("SELECT name FROM class_level WHERE id = 1;").Single();
            var file = new StudentFile("students.xlsx", "abc", [new SheetRow(2, new Dictionary<StudentColumn, SheetCell>
            {
                [StudentColumn.AdmissionNo] = new("7001"),
                [StudentColumn.FullName] = new("Esha Shah"),
                [StudentColumn.BirthDate] = new("01/05/2016"),
                [StudentColumn.Gender] = new("Female"),
                [StudentColumn.Class] = new(group),
                [StudentColumn.Section] = new("Q"),
                [StudentColumn.AdmissionDate] = new("01/04/2024"),
                [StudentColumn.FatherName] = new("Ajay Shah"),
                [StudentColumn.FatherPhone] = new("9000000001"),
            })], []);
            var check = ImportCheck.Run(file, _students.ReadFacts().Value, _clock.Today);
            Assert.Empty(check.Problems);
            await watch.Step(nameof(ImportStudentsAction), Office,
                () => new ImportStudentsAction(_students, _clock).RunAsync(Office, check, true, stop: TestContext.Current.CancellationToken));
        }
    }

    // A login is not an action with a permission, so it is not in the list above.
    [Fact]
    public void Every_setting_has_a_plain_name() =>
        Assert.All(Settings.All, setting => Assert.NotNull(HistoryText.SettingName(setting.Key)));

    // TEST-124
    [Fact]
    public async Task A_row_removed_from_the_middle_is_reported()
    {
        EmptyHistory();

        foreach (var name in new[] { "One", "Two", "Three" })
        {
            Add(Head, new HistoryEntry("ADD", "family", NewValues: new { label = name }));
        }

        var check = new CheckHistoryAction(_history);
        Assert.True((await check.RunAsync(Office)) is { IsSuccess: true, Value: null });
        var last = Last();

        _pc.Execute($"DELETE FROM audit_log WHERE id = {last - 1};");

        Assert.Equal(last, (await check.RunAsync(Head)).Value);
    }

    // DEC-34: a check that takes long must not stop the clerks.
    [Fact]
    public void Others_save_while_the_history_is_read()
    {
        EmptyHistory();
        Add(Head, new HistoryEntry("ADD", "family", NewValues: new { label = "One" }));
        using var connection = _pc.Database.Open();
        using var saving = connection.BeginTransaction(deferred: false);

        Assert.Null(_history.FirstBadRow().Value);
        Assert.NotEmpty(Page().Lines);
        saving.Rollback();
    }

    [Fact]
    public async Task Values_are_shown_in_plain_words()
    {
        var student = await StudentWithFees();
        var from = Last();
        await Collect(student, 300);
        var receipt = (await Lines(Head, from)).Single(line => line.What == "Receipt saved");

        Assert.Matches("^2026-27/[0-9]+, Asha Rao$", receipt.About);
        Assert.Contains(new HistoryValue("Total", null, "₹300"), receipt.Values);
        Assert.Contains(new HistoryValue("Paid by", null, "Cash"), receipt.Values);
        Assert.Contains(new HistoryValue("Receipt date", null, IndianFormat.Date(_clock.Today)), receipt.Values);
        Assert.Contains(new HistoryValue("Student", null, "Asha Rao"), receipt.Values);

        Assert.True((await Refund((await Collecting(student, 200)).Value.Id, 100)).IsSuccess);
        var refund = (await Lines(Head, from)).Single(line => line.What == "Money paid back");
        Assert.Equal(("2026-27/R-0001, Asha Rao", "Asked"), (refund.About, refund.Reason));
        Assert.Contains(new HistoryValue("Total", null, "₹100"), refund.Values);
        Assert.Contains(new HistoryValue("Paid back by", null, "UPI"), refund.Values);
        Assert.Contains(new HistoryValue("Paid back for", null, "Tuition, April: ₹100, due again"), refund.Values);

        Assert.Equal(
            [new HistoryValue("Late fine amount", "₹50", "₹100")],
            HistoryText.Values("""{"setting":"fees.fine_amount_paise","value":"5000"}""", """{"setting":"fees.fine_amount_paise","value":"10000"}""", (_, _) => null));
        Assert.Equal(
            [new HistoryValue("Automatic split", null, "Tuition, April 2026: ₹300\nExam, April 2026: ₹0")],
            HistoryText.Values(null, """{"automaticSplit":[{"fee":"Tuition","period":"April 2026","amountPaise":30000},{"fee":"Exam","period":"April 2026","amountPaise":0}]}""", (_, _) => null));
        Assert.Equal(
            [new HistoryValue("Phone", "1", "2"), new HistoryValue("Logo", null, "Picture 4")],
            HistoryText.Values("""{"school":{"Phone":"1","Email":null},"logoId":null}""", """{"school":{"Phone":"2","Email":null},"logoId":4}""", (_, _) => null));
    }

    private long Last() => Number("SELECT ifnull(max(id), 0) FROM audit_log;");

    // The test school comes with a made-up row that the app did not write. Its guard stays off after this.
    private void EmptyHistory() => _pc.Execute("DROP TRIGGER tr_audit_log_no_delete; DELETE FROM audit_log;");

    private void Add(CurrentUser user, HistoryEntry entry) => Assert.True(_work.Run(unit =>
    {
        unit.History.Add(user, entry);
        unit.Commit();
        return Result.Success(true);
    }).IsSuccess);

    private HistoryPage Page(HistoryAccess? access = null, HistoryFilter? filter = null, int page = 1)
    {
        var read = _history.Read(filter ?? new HistoryFilter(), page, access ?? HistoryAccess.For(Role.Principal));
        Assert.True(read.IsSuccess, read.Error?.Message);
        return read.Value;
    }

    private async Task<List<HistoryLine>> Lines(CurrentUser user, long after)
    {
        var read = await new ReadHistoryAction(_history).RunAsync(user, new HistoryFilter(), 1);
        Assert.True(read.IsSuccess, read.Error?.Message);
        return read.Value.Lines.Where(line => line.Id > after).ToList();
    }

    private async Task<long> StudentWithFees()
    {
        // The test school has records of December 2026, and these tests start in April.
        Assert.True(new DailyData(_pc.Database, _pc.Reader(), _clock).ConfirmClock(Principal).Value);
        await Save(Plan(1, "Tuition", 1000));
        var student = await Admit("2026-04-01");
        On("2026-04-10");
        return student;
    }

    private Task<Result<AdmitOutcome>> Admitting(CurrentUser by, string name, string born = "2016-05-01") =>
        new AdmitStudentAction(_students, new NoPhotos(), _clock).RunAsync(
            by,
            new Admission(
                new StudentDetails(name, null, Date(born), Gender.Female, Date("2026-04-01")),
                [new ParentDetails(ParentRelation.Father, "Mohan", "9876500000")],
                11),
            continueAnyway: true);

    private async Task<long> AdmitAs(CurrentUser by, string name, string born = "2016-05-01")
    {
        var admitted = await Admitting(by, name, born);
        Assert.True(admitted.IsSuccess, admitted.Error?.Message);
        return admitted.Value.StudentId!.Value;
    }

    private Task<Result<DiscountResult>> Discount(CurrentUser by, long student) =>
        new AddDiscountAction(new DiscountRepository(_pc.Database, _clock)).RunAsync(
            by, new NewDiscount(student, Type("Tuition"), null, Rupees(20), Date("2026-04-01"), Date("2026-06-01"), "Staff child"));

    private async Task<Result<SavedReceipt>> Collecting(long student, long rupees, PaymentMode mode = PaymentMode.Cash)
    {
        var payment = new Payment(student, Rupees(rupees), _clock.Today);
        var preview = await new PreviewPaymentAction(_receipts).RunAsync(Ravi, payment);

        if (!preview.IsSuccess)
        {
            return Result.Failure<SavedReceipt>(preview.Error!);
        }

        return await new CollectFeeAction(_receipts).RunAsync(Ravi, new CollectFee(Guid.NewGuid(), payment, preview.Value.Lines, mode));
    }

    private async Task<Result<SavedRefund>> Refund(long receipt, long rupees)
    {
        var read = await new ReadRefundAction(_receipts).RunAsync(Head, receipt);

        if (!read.IsSuccess)
        {
            return Result.Failure<SavedRefund>(read.Error!);
        }

        var line = read.Value.Lines[0].ReceiptLineId;
        return await new RefundAction(_receipts).RunAsync(Head, new RefundMoney(
            Guid.NewGuid(), receipt, [new(line, Rupees(rupees), RefundEffect.DueAgain)], PaymentMode.Upi, "Asked"));
    }

    private async Task Collect(long student, long rupees)
    {
        var saved = await Collecting(student, rupees);
        Assert.True(saved.IsSuccess, saved.Error?.Message);
    }

    private static Money Rupees(long rupees) => Money.FromRupees(rupees);

    private sealed class OneLanPunch(DateTime at) : IMachineLink
    {
        public Task<LinkRead> ReadAsync(MachineRow machine, CancellationToken cancellationToken) =>
            Task.FromResult(new LinkRead(true, [new LanPunch(at, "9", "01000090")], string.Empty));

        public Task<LinkTest> TestAsync(MachineRow machine, CancellationToken cancellationToken) => Task.FromResult(new LinkTest(true, "ok"));

        public Task<LinkClockFix> FixClockAsync(MachineRow machine, Func<DateTime> pcNow, CancellationToken cancellationToken)
        {
            var now = pcNow();
            return Task.FromResult(new LinkClockFix(true, now, now, true, string.Empty));
        }
    }

    private sealed class Pc : IPcSettings
    {
        public PcSettings Read() => new(null, ReceiptLayout.A4);

        public Result Save(PcSettings settings) => Result.Success();
    }

    private sealed class NoPdf : IIdCardPdf
    {
        public Result Save(IdCardSheet sheet, IdCardPageType pageType, string path) => Result.Success();

        public bool Exists(string path) => false;
    }
}
