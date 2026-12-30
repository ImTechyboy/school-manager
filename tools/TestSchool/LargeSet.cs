using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Keys;
using SchoolManager.Data.Repositories;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;
using SchoolManager.Domain.Time;

namespace SchoolManager.TestSchool;

/// <summary>
/// The large set for the speed and memory check (TEST-203): 5,000 students, 240,000 fee rows and 40,000
/// receipts. It is saved through the app's own actions, so every record is as the app would have made it.
/// </summary>
internal static class LargeSet
{
    public const int Students = 5_000;
    public const int FeesPerStudent = 48;
    public const int ReceiptsPerStudent = 8;

    /// <summary>The name the test licence key was made for, so that fees can be collected in this school.</summary>
    public const string SchoolName = "School Manager Test School";

    // Four fees, each due every month of the year, are 48 rows for a student.
    private static readonly long[] Monthly = [1000, 100, 200, 200];

    private static readonly string[] Sections = ["A", "B"];
    private static readonly PaymentMode[] Modes = [PaymentMode.Cash, PaymentMode.Upi, PaymentMode.Card, PaymentMode.Bank];

    private static readonly string[] FirstNames =
    [
        "Aarav", "Vivaan", "Aditya", "Krishna", "Ishaan", "Ananya", "Diya", "Saanvi", "Meera", "Kavya",
        "Rohan", "Arjun", "Kabir", "Dev", "Yash", "Riya", "Tara", "Nisha", "Pooja", "Neha",
    ];

    private static readonly string[] MiddleNames =
    [
        "Kumar", "Prasad", "Raj", "Lal", "Chand", "Devi", "Kumari", "Rani", "Bai", "Kant",
        "Nath", "Pal", "Ram", "Veer", "Jyoti", "Priya", "Shree", "Anand", "Mohan", "Prakash",
    ];

    private static readonly string[] LastNames =
    [
        "Sharma", "Verma", "Gupta", "Singh", "Meena", "Jain", "Saini", "Choudhary", "Khan", "Joshi",
        "Yadav", "Mishra", "Pandey", "Agarwal", "Rathore", "Sen", "Das", "Nair", "Iyer", "Gill",
    ];

    /// <summary>The school year starts on 1 April. The school is dated from then, and not from today.</summary>
    public static DateOnly YearStart(DateOnly today) => new(today.Month >= 4 ? today.Year : today.Year - 1, 4, 1);

    /// <summary>Makes the large school in an empty data folder, as <see cref="SchoolMaker.Make"/> does.</summary>
    /// <param name="pc">The PC's clock. Nothing is dated after its today.</param>
    /// <param name="students">Tests make a small one.</param>
    /// <returns>Null if any data or key file is already there.</returns>
    public static async Task<MadeSchool?> MakeAsync(
        string root, IKeyProtector protector, IClock pc, string appVersion, int students = Students,
        Action<string>? progress = null)
    {
        var (today, start) = (pc.Today, YearStart(pc.Today));
        var clock = new SetClock(start, pc);

        if (SchoolMaker.Make(root, protector, clock, appVersion, SchoolName) is not { } made)
        {
            return null;
        }

        // Said only now, when the folder is known to hold nothing but what this run is making.
        progress?.Invoke($"Do not close this window. If it is stopped, delete the folder {root} and start again. "
            + "Do this only on a test PC.");

        using var key = new KeyStore(Path.Combine(root, "keys"), protector).OpenForWindowsUser();
        var database = new DbConnectionFactory(Path.Combine(root, "data", "school.db"), key);
        await FillAsync(database, pc, clock, students, progress);
        return made;
    }

    private static async Task FillAsync(
        DbConnectionFactory database, IClock pc, SetClock clock, int students, Action<string>? progress)
    {
        var (today, start) = (pc.Today, YearStart(pc.Today));
        var principal = Principal(database, clock);

        var classes = new ClassStore(database, clock);
        Done(new SetupStore(database, clock).SaveYears(
            AcademicYear.For(start, start.Month), new SchoolYears(start.Month, start), principal));
        var setup = Done(classes.ReadClasses());

        // Nursery to Class 10. The last two classes have streams, which add nothing to a speed check.
        var used = setup.Classes.Take(13).ToList();
        Done(await new SaveClassesAction(classes).RunAsync(principal, new ClassChanges(
            [.. used.Select(one => one.Id)],
            [.. used.SelectMany(one => Sections.Select(section => new SectionRow(one.Id, null, section)))])));

        await SaveFeesAsync(database, clock, principal, used);
        progress?.Invoke($"Adding {students:N0} students...");
        var ids = await AdmitAsync(database, clock, principal, [.. used.Select(one => one.Name)], students);
        await CollectAsync(database, pc, clock, principal, ids, today, progress);

        // The last setup step, so the app opens at Home after the principal logs in, not at the wizard.
        Done(new SetupStore(database, clock).Finish(principal));
    }

    private static async Task SaveFeesAsync(
        DbConnectionFactory database, IClock clock, CurrentUser principal, IReadOnlyList<ClassRow> used)
    {
        var fees = new FeeSetupStore(database, clock);

        // A new school has Tuition, Exam and Computer, so a fourth is added.
        var changeable = Done(fees.ReadTypes()).Where(type => type.CanChange).ToList();
        Done(await new SaveFeeTypesAction(fees).RunAsync(
            principal, [.. changeable, new FeeType(null, "Activity", null, FeeKind.Regular, 0, false, true)]));

        var amounts = Done(fees.ReadAmounts());
        var types = amounts.Types.Where(type => type.Name is "Tuition" or "Exam" or "Computer" or "Activity")
            .Select(type => type.Id!.Value).ToList();

        if (types.Count != Monthly.Length)
        {
            throw new InvalidOperationException("The fee types of a new school have changed.");
        }

        var due = new FeeTiming(FeeFrequency.Monthly, 10);
        var plans = used.SelectMany(one => types.Select(
            (type, at) => new FeePlan(new FeePlanKey(one.Id, null, type), due, false, Money.FromRupees(Monthly[at]))));
        Done(await new SaveFeeAmountsAction(fees).RunAsync(principal, new FeeAmountChanges([.. plans], amounts.Plans)));
    }

    private static async Task<IReadOnlyList<long>> AdmitAsync(
        DbConnectionFactory database, SetClock clock, CurrentUser principal, IReadOnlyList<string> classes, int students)
    {
        static string Day(DateOnly day) => day.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);
        var rows = new List<SheetRow>(students);

        for (var at = 0; at < students; at++)
        {
            var level = at % classes.Count;
            var name = $"{FirstNames[at % 20]} {MiddleNames[at / 20 % 20]} {LastNames[at / 400 % 20]}";
            rows.Add(new SheetRow(at + 2, new Dictionary<StudentColumn, SheetCell>
            {
                [StudentColumn.AdmissionNo] = new($"L{at + 1:00000}"),
                [StudentColumn.FullName] = new(name),
                [StudentColumn.BirthDate] = new(Day(new DateOnly(clock.Today.Year - 4 - level, 1 + (at % 12), 1 + (at % 28)))),
                [StudentColumn.Gender] = new(at % 2 == 0 ? "Male" : "Female"),
                [StudentColumn.Class] = new(classes[level]),
                [StudentColumn.Section] = new(Sections[at / classes.Count % Sections.Length]),
                [StudentColumn.AdmissionDate] = new(Day(clock.Today)),
                [StudentColumn.FatherName] = new($"Suresh {LastNames[at / 400 % 20]}"),
                [StudentColumn.FatherPhone] = new($"9{at:000000000}"),
            }));
        }

        var file = new StudentFile("large-set.xlsx", "large-set", rows, []);
        var store = new StudentRepository(database, clock);
        var check = ImportCheck.Run(file, Done(store.ReadFacts()), clock.Today);

        if (check.Problems.Count > 0)
        {
            throw new InvalidOperationException(string.Join(' ', check.Problems[0].Reasons));
        }

        var saved = Done(await new ImportStudentsAction(store, clock).RunAsync(principal, check, withPossible: true));

        if (saved != students)
        {
            throw new InvalidOperationException($"Only {saved} of {students} students were saved.");
        }

        using var connection = database.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id FROM student WHERE admission_no LIKE 'L%' ORDER BY admission_no;";
        using var reader = command.ExecuteReader();
        var ids = new List<long>(students);

        while (reader.Read())
        {
            ids.Add(reader.GetInt64(0));
        }

        return ids;
    }

    // Each student pays eight times, spread evenly over the school year so far, in the order of the days.
    private static async Task CollectAsync(
        DbConnectionFactory database, IClock pc, SetClock clock, CurrentUser principal, IReadOnlyList<long> ids,
        DateOnly today, Action<string>? progress)
    {
        var receipts = new ReceiptRepository(database, clock);
        var preview = new PreviewPaymentAction(receipts);
        var collect = new CollectFeeAction(receipts);
        var start = YearStart(today);
        var days = today.DayNumber - start.DayNumber + 1;
        var total = ids.Count * ReceiptsPerStudent;

        // Each receipt is one month of the four fees: April first, and then each month after it.
        var amount = Money.FromRupees(Monthly.Sum());

        for (var at = 0; at < total; at++)
        {
            clock.Set(start.AddDays((int)((long)at * days / total)), pc);
            var payment = new Payment(ids[at % ids.Count], Money.Zero, clock.Today);
            var dues = Done(await preview.RunAsync(principal, payment));

            // A month that has not fallen due yet is paid ahead.
            payment = payment with { Amount = amount, Ahead = dues.Due < amount ? [dues.Ahead[0].DueOn] : [] };
            var lines = Done(await preview.RunAsync(principal, payment)).Lines;
            Done(await collect.RunAsync(
                principal, new CollectFee(Guid.NewGuid(), payment, lines, Modes[at % Modes.Length])));

            if ((at + 1) % 1_000 == 0)
            {
                progress?.Invoke($"{at + 1:N0} of {total:N0} receipts saved...");
            }
        }
    }

    internal static CurrentUser Principal(DbConnectionFactory database, IClock clock)
    {
        using var unit = new UnitOfWork(database, clock);
        var user = unit.Users.Find("principal") ?? throw new InvalidOperationException("The school has no principal.");
        return new CurrentUser(user.Id, "Test principal", Role.Principal);
    }

    internal static T Done<T>(Result<T> result) =>
        result.IsSuccess ? result.Value : throw new InvalidOperationException(result.Error!.Message);

    internal static void Done(Result result)
    {
        if (!result.IsSuccess)
        {
            throw new InvalidOperationException(result.Error!.Message);
        }
    }
}

/// <summary>A clock that is set to each day in turn, and never goes past the PC's own time.</summary>
internal sealed class SetClock : IClock
{
    public SetClock(DateOnly day, IClock pc) => Set(day, pc);

    public DateOnly Today { get; private set; }

    public DateTimeOffset UtcNow { get; private set; }

    public void Set(DateOnly day, IClock pc)
    {
        Today = day;
        var morning = new DateTimeOffset(day.ToDateTime(new TimeOnly(6, 0)), TimeSpan.Zero);
        UtcNow = morning < pc.UtcNow ? morning : pc.UtcNow;
    }
}
