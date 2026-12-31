using System.Globalization;
using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Application.DailyBook;
using SchoolManager.Application.Fees;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Repositories;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;
using SchoolManager.Domain.Time;

namespace SchoolManager.Data.SampleSchools;

/// <summary>
/// The made-up school of TEST_PLAN.md section 4, from April to 23 December 2026. It uses the app's own actions, one
/// day after the other, so its fees, receipts and history are as a real school's. The same every time.
/// </summary>
/// <param name="database">A new, upgraded database with nothing in it.</param>
/// <param name="zone">The time zone of the office day. Leave out for this PC's own, which is the one the app asks (BUG-197).</param>
internal sealed class SampleSchool(DbConnectionFactory database, TimeZoneInfo? zone = null)
{
    private const string Now = "yyyy-MM-dd'T'HH:mm:ss'Z'";

    private readonly SampleClock _clock = new(zone ?? TimeZoneInfo.Local);
    private readonly SamplePeople _people = new();
    private readonly Dictionary<string, CurrentUser> _users = [];

    private CurrentUser Principal => _users["principal"];

    private CurrentUser Office => _users["admissions"];

    private CurrentUser Accountant => _users["accountant"];

    public async Task FillAsync()
    {
        _clock.Start(SamplePeople.YearStart);
        StartSchool();
        await SetUpAsync();

        // Sana comes in August. Everybody else is in the first sheet.
        await ImportAsync("students.xlsx", _people.All.Where(one => one.JoinedOn == SamplePeople.YearStart));
        AddBus();
        await GiveScholarshipAsync();
        await CollectAsync();
        await FillDailyBookAsync();
    }

    private void StartSchool()
    {
        using var unit = new UnitOfWork(database, _clock);
        unit.Connection.Execute(
            """
            INSERT INTO school_profile (id, name, is_practice, setup_completed_at, created_at, created_by)
            VALUES (1, 'Sunrise Public School', 1, @now, @now, 1);
            """,
            new { now = Time },
            unit.Transaction);
        unit.History.Add(CurrentUser.System, new HistoryEntry(
            "ADD", "school_profile", 1, NewValues: new { name = "Sunrise Public School" }));

        // Making a hash takes a moment on purpose, and here all the passwords are the same.
        var (password, pin) = (PasswordHasher.Hash(PracticeMode.Password), PasswordHasher.Hash(PracticeMode.Pin));

        foreach (var user in PracticeMode.Users)
        {
            var id = unit.Users.Add(
                new NewUser(user.Username, user.Name, user.Role, password, pin, MustChangePassword: false),
                CurrentUser.System.Id);
            unit.History.Add(CurrentUser.System, new HistoryEntry(
                "ADD", "app_user", id, NewValues: new { username = user.Username, name = user.Name, role = user.Role.ToString() }));
            _users[user.Username] = new CurrentUser(id, user.Name, user.Role);
        }

        unit.Commit();
    }

    private async Task SetUpAsync()
    {
        var school = new SchoolStore(database, _clock);
        var page = Done(school.Read());
        Done(await new SaveSchoolAction(school).RunAsync(
            Principal,
            page.Profile with
            {
                NameHindi = "सनराइज पब्लिक स्कूल",
                Address = "12 Station Road, Rampur",
                AddressHindi = "12 स्टेशन रोड, रामपुर",
                Phone = "01234-567890",
                Email = "office@sunrise.example",
                Board = "CBSE",
            },
            page.Version, null, false));
        Done(new SetupStore(database, _clock).SaveYears(
            AcademicYear.For(SamplePeople.YearStart, SamplePeople.YearStart.Month),
            new SchoolYears(SamplePeople.YearStart.Month, SamplePeople.YearStart),
            Principal));

        var classes = new ClassStore(database, _clock);
        var setup = Done(classes.ReadClasses());
        var used = setup.Classes.ToDictionary(one => one.Name, one => one.Id);
        var streams = setup.Streams.ToDictionary(one => one.Name, one => one.Id);
        Done(await new SaveClassesAction(classes).RunAsync(Principal, new ClassChanges(
            [.. used.Values],
            [.. SamplePeople.Sections.Select(one => new SectionRow(
                used[one.Class], one.Stream is null ? null : streams[one.Stream], one.Section))])));

        // A few subjects in every class, so that Exams can be tried at once (Issue 247).
        (string Name, string Hindi)[] subjects = [("English", "अंग्रेज़ी"), ("Hindi", "हिन्दी"), ("Maths", "गणित"), ("Science", "विज्ञान")];
        var added = true;

        foreach (var (className, streamName) in SamplePeople.Sections.Select(one => (one.Class, one.Stream)).Distinct())
        {
            Done(await new SaveSubjectsAction(classes).RunAsync(Principal, new SubjectChanges(
                used[className],
                streamName is null ? null : streams[streamName],
                added ? [.. subjects.Select(one => new NewSubject(one.Name, one.Hindi, false))] : [],
                [.. subjects.Select(one => new StudiedSubject(one.Name, false))])));
            added = false;
        }

        var fees = new FeeSetupStore(database, _clock);
        var amounts = Done(fees.ReadAmounts());
        var types = amounts.Types.ToDictionary(one => one.Name, one => one.Id!.Value);
        var plans = amounts.Classes.SelectMany(one =>
        {
            var (tuition, exam, computer) = SamplePeople.Fees[used.Single(pair => pair.Value == one.ClassId).Key];
            FeePlan Plan(string type, FeeTiming timing, long rupees) =>
                new(new FeePlanKey(one.ClassId, one.StreamId, types[type]), timing, false, Money.FromRupees(rupees));

            return new[]
            {
                Plan("Tuition", Monthly, tuition), Plan("Computer", Monthly, computer),
                Plan("Exam", new FeeTiming(FeeFrequency.Term, SamplePeople.DueDay, 3), exam),
            };
        }).ToList();
        Done(await new SaveFeeAmountsAction(fees).RunAsync(Principal, new FeeAmountChanges(plans, amounts.Plans)));

        var work = new UnitOfWorkFactory(database, _clock);
        Done(await new SaveSiblingDiscountAction(fees).RunAsync(
            Principal, Done(fees.ReadSiblingDiscount()) with { SecondChild = 1000, LaterChildren = 2000 }));
        Done(await new SaveLateFineAction(work).RunAsync(
            Principal, new LateFineSettings(FineType.Daily, Money.FromRupees(10), 5, Money.FromRupees(200))));
        Done(await new SaveOtherFeeRulesAction(work).RunAsync(
            Principal, new OtherFeeRules(MidYearJoiner.FromJoiningMonth, Money.FromRupees(2000), Money.FromRupees(250))));
    }

    private async Task ImportAsync(string name, IEnumerable<SampleStudent> students)
    {
        var rows = students.OrderBy(one => one.AdmissionNo, StringComparer.Ordinal).ToList();
        var file = new StudentFile(name, "practice", [.. rows.Select((one, at) => new SheetRow(at + 2, one.Cells()))], []);
        var store = new StudentRepository(database, _clock);
        var check = ImportCheck.Run(file, Done(store.ReadFacts()), _clock.Today);

        if (check.Problems.Count > 0)
        {
            throw new InvalidOperationException($"{check.Problems[0].Row.Number}: {string.Join(' ', check.Problems[0].Reasons)}");
        }

        // The twins stay unlinked, so that staff can link them.
        var families = rows.Where(one => one.IsLinked).GroupBy(one => one.Phone).Where(group => group.Count() > 1);
        Done(await new ImportStudentsAction(store, _clock).RunAsync(
            Office, check, withPossible: true, linked: [.. families.Select(group => group.Key)]));

        using var connection = database.Open();
        var ids = connection.Query<(string Number, long Id)>("SELECT admission_no, id FROM student;")
            .ToDictionary(row => row.Number, row => row.Id);

        foreach (var one in rows)
        {
            one.Id = ids[one.AdmissionNo];
        }
    }

    // Buses have no actions before Stage 3, so their rows are written here (DEC-85).
    private void AddBus()
    {
        using var unit = new UnitOfWork(database, _clock);
        long Insert(string sql, object row) => unit.Connection.ExecuteScalar<long>(sql + " RETURNING id;", row, unit.Transaction);

        var by = Principal.Id;
        var vehicle = Insert(
            """
            INSERT INTO vehicle (registration_no, name, seats, driver_name, driver_phone, created_at, created_by)
            VALUES ('XX 00 AB 0001', 'Bus 1', 40, 'Raju Yadav', '9000000000', @now, @by)
            """,
            new { now = Time, by });
        var route = Insert(
            "INSERT INTO bus_route (name, vehicle_id, created_at, created_by) VALUES ('North route', @vehicle, @now, @by)",
            new { vehicle, now = Time, by });
        var stops = SamplePeople.Stops.Select((stop, at) => (stop.Fee, Id: Insert(
            """
            INSERT INTO bus_stop (route_id, name, stop_order, monthly_fee_paise, created_at, created_by)
            VALUES (@route, @Name, @order, @paise, @now, @by)
            """,
            new { route, stop.Name, order = at + 1, paise = Money.FromRupees(stop.Fee).Paise, now = Time, by })))
            .ToDictionary(stop => stop.Fee, stop => stop.Id);
        var riders = _people.All.Where(one => one is { BusFee: > 0, Id: > 0 }).ToList();
        var months = FeeSchedule.Make(SamplePeople.YearStart, Monthly);

        foreach (var one in riders)
        {
            var row = new
            {
                student = one.Id, stop = stops[one.BusFee], from = Text(SamplePeople.YearStart),
                paise = Money.FromRupees(one.BusFee).Paise, now = Time, by,
            };
            unit.Connection.Execute(
                """
                INSERT INTO student_transport (enrolment_id, bus_stop_id, from_date, created_at, created_by)
                SELECT id, @stop, @from, @now, @by FROM enrolment WHERE student_id = @student;
                """,
                row,
                unit.Transaction);
            unit.Connection.Execute(
                """
                INSERT INTO charge (student_id, enrolment_id, fee_head_id, source, period_label, due_date, gross_paise,
                    created_at, created_by)
                SELECT @student, (SELECT id FROM enrolment WHERE student_id = @student),
                    (SELECT id FROM fee_head WHERE kind = 'TRANSPORT'), 'TRANSPORT', @Label, @due, @paise, @now, @by;
                """,
                months.Select(month => new { row.student, month.Label, due = Text(month.DueOn), row.paise, row.now, row.by }),
                unit.Transaction);
        }

        unit.History.Add(Principal, new HistoryEntry(
            "ADD", "charge", NewValues: new { fees = riders.Count * months.Count, students = riders.Count }));
        DiscountRepository.Follow(unit, _clock, Principal, "c.source = 'TRANSPORT'");
        unit.Commit();
    }

    private async Task GiveScholarshipAsync()
    {
        var discounts = new DiscountRepository(database, _clock);
        var zoya = _people["Zoya Mirza"].Id;

        foreach (var type in Done(discounts.Read(zoya)).Types)
        {
            Done(await new AddDiscountAction(discounts).RunAsync(Principal, new NewDiscount(
                zoya, type.Id, 10_000, null, SamplePeople.YearStart, SamplePeople.YearStart.AddMonths(11), "Full scholarship")));
        }
    }

    private async Task CollectAsync()
    {
        var receipts = new ReceiptRepository(database, _clock);
        var random = new Random(SamplePeople.Seed);

        // Payments that follow each other are saved together. One by one takes several times as long.
        UnitOfWork? unit = null;

        void Save()
        {
            unit?.Commit();
            unit?.Dispose();
            unit = null;
        }

        foreach (var day in _people.Steps().GroupBy(step => step.On).OrderBy(day => day.Key))
        {
            _clock.Start(day.Key);

            foreach (var step in day)
            {
                _clock.GoOn();

                if (step.Kind == StepKind.Pay)
                {
                    unit ??= new UnitOfWork(database, _clock);
                    step.Student.LastReceipt = Pay(unit, receipts, random, step) ?? step.Student.LastReceipt;
                    continue;
                }

                Save();
                var receipt = step.Student.LastReceipt;

                switch (step.Kind)
                {
                    case StepKind.Join:
                        await ImportAsync("august.xlsx", [step.Student]);
                        break;

                    case StepKind.Clear:
                        Done(await new ClearChequeAction(receipts).RunAsync(Accountant, step.Student.Cheque));
                        break;

                    case StepKind.Bounce:
                        Done(await new BounceChequeAction(receipts).RunAsync(Accountant, step.Student.Cheque, "Not enough money"));
                        break;

                    case StepKind.Cancel:
                        Done(await new CancelReceiptAction(receipts).RunAsync(Accountant, receipt, "Wrong student chosen"));
                        break;

                    case StepKind.CancelByPrincipal:
                        Done(await new CancelReceiptAction(receipts).RunAsync(Principal, receipt, "The parent paid twice"));
                        break;

                    case StepKind.Refund:
                        var details = Done(receipts.ReadRefund(receipt, Principal));
                        var line = details.Lines.First(one => one.Left >= Money.FromRupees(500));
                        Done(await new RefundAction(receipts).RunAsync(
                            Principal,
                            new RefundMoney(
                                new Guid((int)receipt, 0, 0, new byte[8]), receipt,
                                [new RefundLine(line.ReceiptLineId, Money.FromRupees(500))], PaymentMode.Upi, "Paid twice by mistake", "482915")));
                        break;

                    case StepKind.Leave:
                        var students = new StudentRepository(database, _clock);
                        var version = Done(students.Read(step.Student.Id)).RowVersion;
                        Done(await new MarkLeftAction(students, _clock).RunAsync(
                            Office, new Leaving(step.Student.Id, version, _clock.Today, "Moved to another town")));
                        break;

                    default:
                        throw new InvalidOperationException($"{step.Kind} is not a step.");
                }
            }

            Save();
        }
    }

    // The expenses and cash movements of the worked example in TEST_PLAN.md section 4 (DEC-85), on the last day of
    // the school. The day before is counted as the book says, so the sample school has a counted day.
    private async Task FillDailyBookAsync()
    {
        if (_clock.Today < SamplePeople.LastDay)
        {
            _clock.Start(SamplePeople.LastDay);
        }

        _clock.GoOn();
        var book = new DailyBookRepository(database, _clock);
        var categories = Done(book.Categories()).ToDictionary(one => one.Name, one => one.Id);

        // The cash of the day before is counted and right, so the last day opens with a counted amount (DEC-94).
        var before = SamplePeople.LastDay.AddDays(-1);
        var expected = Done(await new ReadDailyBookAction(book).RunAsync(Accountant, before)).Expected;
        Done(await new CloseDayAction(book, _clock).RunAsync(Accountant, new NewCount(before, expected)));
        var expense = new AddExpenseAction(book, _clock);
        Done(await expense.RunAsync(
            Accountant, new NewExpense(_clock.Today, categories["Electricity"], "Power company", Money.FromRupees(800), PaymentMode.Cash)));
        Done(await expense.RunAsync(
            Accountant, new NewExpense(_clock.Today, categories["Stationery"], "Book depot", Money.FromRupees(300), PaymentMode.Upi)));
        var move = new AddCashMovementAction(book);
        Done(await move.RunAsync(Accountant, new NewCashMovement(MovementKind.ToBank, Money.FromRupees(5000))));
        Done(await move.RunAsync(Accountant, new NewCashMovement(MovementKind.Added, Money.FromRupees(1000))));
    }

    // Everything up to the step's day, or half of what is due. Null if nothing is owed.
    private long? Pay(UnitOfWork unit, ReceiptRepository receipts, Random random, SampleStep step)
    {
        var student = step.Student;
        var empty = new Payment(student.Id, Money.Zero, _clock.Today);
        var dues = Done(ReceiptRepository.Preview(unit, empty));

        // A month that is not due yet can only be paid in full.
        var half = step.IsHalf && dues.Due > Money.Zero;
        var ahead = dues.Ahead.Where(month => month.DueOn <= step.Through && !half).ToList();
        var owed = ahead.Aggregate(dues.Due, (sum, month) => sum + month.Owed);
        var amount = half ? Money.FromRupees(owed.Paise / Money.PaisePerRupee / 200 * 100) : owed;

        if (amount == Money.Zero)
        {
            return null;
        }

        var payment = empty with { Amount = amount, Ahead = [.. ahead.Select(month => month.DueOn)] };
        Span<byte> request = stackalloc byte[16];
        random.NextBytes(request);
        var reference = step.Mode == PaymentMode.Cash ? null : random.Next(100_000, 1_000_000).ToString(CultureInfo.InvariantCulture);
        var saved = Done(receipts.Save(
            unit,
            new CollectFee(new Guid(request), payment, Done(ReceiptRepository.Preview(unit, payment)).Lines, step.Mode, reference),
            null,
            Accountant));

        if (step.Mode == PaymentMode.Cheque)
        {
            student.Cheque = saved.Id;
        }

        return saved.Id;
    }

    private static FeeTiming Monthly { get; } = new(FeeFrequency.Monthly, SamplePeople.DueDay);

    private string Time => _clock.UtcNow.UtcDateTime.ToString(Now, CultureInfo.InvariantCulture);

    private static string Text(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static T Done<T>(Result<T> result) => result.IsSuccess ? result.Value : throw Failed(result);

    private static void Done(Result result)
    {
        if (!result.IsSuccess)
        {
            throw Failed(result);
        }
    }

    // A full disk is the PC's problem and is told. Anything else is a mistake in this class.
    private static Exception Failed(Result result) => result.Error is { Kind: AppErrorKind.Outside } outside
        ? new IOException(outside.Message)
        : new InvalidOperationException(result.Error!.Message);

    /// <summary>9:00 on a day, in the zone. The app asks this PC which day a time was on, so the zone is this PC's own (BUG-197).</summary>
    internal static DateTimeOffset NineOClock(DateOnly day, TimeZoneInfo zone)
    {
        var at = day.ToDateTime(new TimeOnly(9, 0));

        return new DateTimeOffset(at, zone.GetUtcOffset(at)).ToUniversalTime();
    }

    // An office day on this PC, a few minutes for each step.
    private sealed class SampleClock(TimeZoneInfo zone) : IClock
    {
        public DateOnly Today { get; private set; }

        public DateTimeOffset UtcNow { get; private set; }

        public void Start(DateOnly day)
        {
            Today = day;
            UtcNow = NineOClock(day, zone);
        }

        public void GoOn() => UtcNow = UtcNow.AddMinutes(1).AddSeconds(47);
    }
}
