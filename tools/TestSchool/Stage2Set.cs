using Dapper;
using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;
using SchoolManager.Application.Exams;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Keys;
using SchoolManager.Data.Repositories;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Attendance;
using SchoolManager.Domain.Exams;
using SchoolManager.Domain.Fees;
using SchoolManager.Domain.Time;
using static SchoolManager.TestSchool.LargeSet;

namespace SchoolManager.TestSchool;

/// <summary>A school made by <see cref="Stage2Set"/>, and the lines that the tool prints under the logins.</summary>
internal sealed record Stage2Made(MadeSchool School, IReadOnlyList<string> Summary);

/// <summary>
/// A small made-up school for the hand checks of a new school year (check 7) and of a salary month (check 9). It is saved through
/// the app's own actions, like <see cref="LargeSet"/>, so every record is as the app would have made it. Four classes have 3 to 6
/// students each. Every class except Class 1 A has one exam with its marks, finalised results and a decision for each student, so
/// the principal does the same by hand in Class 1 A. Two students have unpaid fees of the school year. Two staff have a salary and
/// every day of November marked and final. No payroll is run: that is for the hand check. Nothing is dated after the PC's today.
/// </summary>
internal static class Stage2Set
{
    private const string Subject = "Maths";

    private static readonly string[] Classes = ["Class 1", "Class 2", "Class 3", "Class 4"];

    // Students of each class, and the first names of all of them in order. Every name ends in "Test".
    private static readonly int[] Counts = [4, 5, 6, 3];

    private static readonly string[] FirstNames =
    [
        "Asha", "Bina", "Chitra", "Deepa", "Esha", "Farah", "Gita", "Hari", "Indu", "Jaya", "Kiran", "Lata", "Mohan", "Nita",
        "Omi", "Pari", "Ravi", "Sita",
    ];

    // The unpaid ones are the second student of Class 2 and the second of Class 4 (by place in FirstNames).
    private static readonly int[] Unpaid = [5, 16];

    // The two who repeat are the last two of Class 3. Their marks are below the pass line, so the suggestion is Repeat too.
    private static readonly int[] Repeating = [13, 14];

    private const long BasicPaise = 2_000_000;
    private const long AllowancePaise = 200_000;

    /// <summary>Makes the school in an empty data folder, as <see cref="SchoolMaker.Make"/> does.</summary>
    /// <param name="pc">The PC's clock. Nothing is dated after its today.</param>
    /// <returns>Null if any data or key file is already there.</returns>
    public static async Task<Stage2Made?> MakeAsync(
        string root, IKeyProtector protector, IClock pc, string appVersion, Action<string>? progress = null)
    {
        var start = YearStart(pc.Today);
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

        return new Stage2Made(made, await FillAsync(database, pc, clock, progress));
    }

    private static async Task<IReadOnlyList<string>> FillAsync(
        DbConnectionFactory database, IClock pc, SetClock clock, Action<string>? progress)
    {
        var (today, start) = (pc.Today, YearStart(pc.Today));
        var principal = Principal(database, clock);
        var lines = new List<string>();

        var classes = new ClassStore(database, clock);
        Done(new SetupStore(database, clock).SaveYears(
            AcademicYear.For(start, start.Month), new SchoolYears(start.Month, start), principal));
        var setup = Done(classes.ReadClasses());
        var used = Classes.Select(name => setup.Classes.Single(one => one.Name == name)).ToList();

        // Class 5 is switched on, with no section, so the Class 4 students are promoted into it and not passed out. Waver adds
        // its section A in the classes step of the new year. It has the same Tuition amount, so its fees are made (BUG-702).
        var next = setup.Classes.Single(one => one.Name == "Class 5");
        Done(await new SaveClassesAction(classes).RunAsync(principal, new ClassChanges(
            [.. used.Select(one => one.Id), next.Id], [.. used.Select(one => new SectionRow(one.Id, null, "A"))])));

        // One main subject for every class.
        for (var at = 0; at < used.Count; at++)
        {
            Done(await new SaveSubjectsAction(classes).RunAsync(principal, new SubjectChanges(
                used[at].Id, null, at == 0 ? [new NewSubject(Subject, null, false)] : [], [new StudiedSubject(Subject, false)])));
        }

        // One fee, Tuition, due on the 10th of each month of the year.
        var fees = new FeeSetupStore(database, clock);
        var amounts = Done(fees.ReadAmounts());
        var tuition = amounts.Types.Single(type => type.Name == "Tuition").Id!.Value;
        var due = new FeeTiming(FeeFrequency.Monthly, 10);
        Done(await new SaveFeeAmountsAction(fees).RunAsync(principal, new FeeAmountChanges(
            [.. used.Append(next).Select(one => new FeePlan(new FeePlanKey(one.Id, null, tuition), due, false, Money.FromRupees(1000)))],
            amounts.Plans)));

        progress?.Invoke("Adding the students...");
        await AdmitAsync(database, clock, principal);

        // From here on it is today, which is never before the PC's own time.
        clock.Set(today, pc);
        progress?.Invoke("Collecting the fees...");
        var unpaid = await CollectAsync(database, clock, principal, today);

        progress?.Invoke("Setting up the exam, marks and results...");
        await ExamsAsync(database, clock, principal, used, lines);

        progress?.Invoke("Adding the staff and their days...");
        await StaffAsync(database, pc, principal, start, today, lines);

        var report = new StudentRepository(database, pc).ReadUnpaid();
        var owed = Done(report).Rows.ToDictionary(row => row.Name, row => row.Total);
        lines.Insert(0, "Students per class: " + string.Join(", ", Classes.Select((name, at) => $"{name} A {Counts[at]}")) + ".");
        lines.Insert(1, "Class 5 is switched on with no section: add its section A in the classes step of the new year. It has the same Tuition amount as the other classes.");
        lines.Insert(2, "Class 1 A has students and no exam. Every other class has the exam \"Final\" with the results finalised.");
        lines.Insert(3, "Unpaid fees of this school year, with today's late fines: "
            + string.Join("; ", unpaid.Select(one => $"{one.Name} ({one.Class}) "
                + (owed.TryGetValue(one.Name, out var total) ? IndianFormat.Rupees(total) : "nothing is due yet at today's date"))) + ".");
        Done(new SetupStore(database, clock).Finish(principal));

        return lines;
    }

    private static string NameOf(int number) => $"{FirstNames[number]} Test";

    private static async Task AdmitAsync(DbConnectionFactory database, SetClock clock, CurrentUser principal)
    {
        static string Day(DateOnly day) => day.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);
        var rows = new List<SheetRow>();
        var number = 0;

        for (var level = 0; level < Classes.Length; level++)
        {
            for (var at = 0; at < Counts[level]; at++, number++)
            {
                rows.Add(new SheetRow(number + 2, new Dictionary<StudentColumn, SheetCell>
                {
                    [StudentColumn.AdmissionNo] = new($"T{number + 1:000}"),
                    [StudentColumn.FullName] = new(NameOf(number)),
                    [StudentColumn.BirthDate] = new(Day(new DateOnly(clock.Today.Year - 6 - level, 1 + (number % 12), 1 + (number % 28)))),
                    [StudentColumn.Gender] = new(number % 2 == 0 ? "Male" : "Female"),
                    [StudentColumn.Class] = new(Classes[level]),
                    [StudentColumn.Section] = new("A"),
                    [StudentColumn.AdmissionDate] = new(Day(clock.Today)),
                    [StudentColumn.FatherName] = new("Suresh Test"),
                    [StudentColumn.FatherPhone] = new($"9{number + 1:000000000}"),
                }));
            }
        }

        var file = new StudentFile("stage2-set.xlsx", "stage2-set", rows, []);
        var store = new StudentRepository(database, clock);
        var check = ImportCheck.Run(file, Done(store.ReadFacts()), clock.Today);

        if (check.Problems.Count > 0)
        {
            throw new InvalidOperationException(string.Join(' ', check.Problems[0].Reasons));
        }

        var saved = Done(await new ImportStudentsAction(store, clock).RunAsync(principal, check, withPossible: true));

        if (saved != rows.Count)
        {
            throw new InvalidOperationException($"Only {saved} of {rows.Count} students were saved.");
        }
    }

    /// <summary>Everyone pays all that is due today, except the two students with unpaid fees. Gives those two.</summary>
    private static async Task<IReadOnlyList<(string Name, string Class)>> CollectAsync(
        DbConnectionFactory database, SetClock clock, CurrentUser principal, DateOnly today)
    {
        var ids = Ids(database);
        var receipts = new ReceiptRepository(database, clock);
        var preview = new PreviewPaymentAction(receipts);
        var collect = new CollectFeeAction(receipts);

        for (var number = 0; number < ids.Count; number++)
        {
            if (Unpaid.Contains(number))
            {
                continue;
            }

            var payment = new Payment(ids[number], Money.Zero, today);
            var dues = Done(await preview.RunAsync(principal, payment)).Due;

            if (dues <= Money.Zero)
            {
                continue;
            }

            payment = payment with { Amount = dues };
            var lines = Done(await preview.RunAsync(principal, payment)).Lines;
            Done(await collect.RunAsync(principal, new CollectFee(Guid.NewGuid(), payment, lines, PaymentMode.Cash)));
        }

        return [.. Unpaid.Select(number => (NameOf(number), $"{Classes[ClassOf(number)]} A"))];
    }

    private static int ClassOf(int number)
    {
        var level = 0;

        for (var left = number; left >= Counts[level]; left -= Counts[level++])
        {
        }

        return level;
    }

    private static List<long> Ids(DbConnectionFactory database)
    {
        using var connection = database.Open();

        return [.. connection.Query<long>("SELECT id FROM student ORDER BY admission_no;")];
    }

    private static async Task ExamsAsync(
        DbConnectionFactory database, SetClock clock, CurrentUser principal, IReadOnlyList<ClassRow> used, List<string> lines)
    {
        var exams = new ExamStore(database, clock);
        Done(await new AddExamAction(exams).RunAsync(principal, "Final"));
        var read = Done(exams.Read());
        var examId = read.Exams.Single(one => one.Name == "Final").Id;

        // One main subject, 100 marks, pass at 33, and the whole result is this one exam. Class 1 is left for the hand check.
        foreach (var one in used.Skip(1))
        {
            var paper = read.Classes.Single(choice => choice.ClassLevelId == one.Id && choice.StreamId is null).Subjects.Single();
            Done(await new SaveExamClassAction(exams).RunAsync(
                principal, new SaveExamClass(examId, one.Id, null, 100, 0, [new ExamSubjectRow(paper.ClassSubjectId, "", 10000, 3300, null)])));
        }

        var marks = new MarksStore(database, clock);
        var results = new ResultsStore(database, clock);
        var sections = Done(await new ReadMarkChoicesAction(marks).RunAsync(principal)).Exams.Single(one => one.ExamId == examId).Sections;
        var number = Counts[0];

        foreach (var section in sections)
        {
            var paper = section.Papers.Single();
            var sheet = Done(await new ReadMarkSheetAction(marks).RunAsync(principal, paper.ExamSubjectId, section.SectionId));

            foreach (var row in sheet.Rows)
            {
                // Marks from 45 to 94 pass. The two who repeat have 20 and 28.
                var score = Repeating.Contains(number) ? (number == Repeating[0] ? 20 : 28) : 45 + (number * 11 % 50);
                Done(await new SaveMarkAction(marks).RunAsync(
                    principal, paper.ExamSubjectId, section.SectionId, row.EnrolmentId, 0, new MarkEntry(MarkStatus.Scored, score * 100)));
                number++;
            }

            Done(await new WorkOutResultsAction(results).RunAsync(principal, section.SectionId));
            var worked = Done(await new ReadResultsAction(results).RunAsync(principal, section.SectionId));
            var repeat = new List<string>();

            // A decision for each student: the suggestion, so that no reason is needed.
            foreach (var line in worked.Lines)
            {
                var again = line.Result.Suggestion == ResultSuggestion.Repeat;
                Done(await new DecideResultAction(results).RunAsync(principal, section.SectionId, line.EnrolmentId, again ? "REPEAT" : "PROMOTE", null));

                if (again)
                {
                    repeat.Add(line.Name);
                }
            }

            Done(await new FinaliseResultsAction(results).RunAsync(principal, section.SectionId));

            if (repeat.Count > 0)
            {
                lines.Add($"In {section.Name} {string.Join(" and ", repeat)} repeat; everyone else is promoted.");
            }
        }
    }

    private static async Task StaffAsync(
        DbConnectionFactory database, IClock pc, CurrentUser principal, DateOnly start, DateOnly today, List<string> lines)
    {
        var data = new UnitOfWorkFactory(database, pc);
        var add = new AddStaffAction(data, pc);
        var staff = new[] { "Test Staff A", "Test Staff B" };
        var ids = new List<long>();

        foreach (var name in staff)
        {
            ids.Add(Done(await add.RunAsync(principal, new StaffDetails(name, null, "Teacher", null, null, null, start))));
        }

        // Basic and the Other allowance, which is a fixed amount. Every other part is left at zero.
        var parts = Done(data.Run(unit => Result.Success(unit.Salaries.Parts())));
        var basic = parts.Single(part => part.IsBasic);
        var allowance = parts.Single(part => part.Name == "Other allowance");

        if (allowance.PercentOfBasic)
        {
            throw new InvalidOperationException("The Other allowance of a new school is a share of Basic. It was a fixed amount.");
        }

        foreach (var id in ids)
        {
            Done(await new SaveStaffSalaryAction(data, pc).RunAsync(
                principal, id, start, [new SalaryLine(basic.Id, BasicPaise, null), new SalaryLine(allowance.Id, AllowancePaise, null)]));
        }

        // Every day of November, up to yesterday: a final day cannot be today, and no day is after today.
        var first = new DateOnly(start.Year, 11, 1);
        var days = Enumerable.Range(0, 30).Select(offset => first.AddDays(offset)).Where(day => day < today).ToList();

        // A day off is worked out only for somebody who has a shift, so both follow one school-day shift (Sunday is the weekly off).
        var shift = Done(await new SaveShiftAction(data, pc).RunAsync(
            principal, null, new ShiftDetails("School day", new TimeOnly(9, 0), new TimeOnly(15, 0), 10, 240, 2, [7])));

        foreach (var id in ids)
        {
            Done(await new AssignShiftAction(data, pc).RunAsync(principal, id, shift, first));
        }

        var everyone = new MarkEveryonePresentAction(data, pc);
        var read = new ReadStaffDayAction(data, pc);
        var working = new List<DateOnly>();

        // Everyone is Present on a working day. A weekly day off and a holiday come from the school's calendar.
        foreach (var day in days)
        {
            Done(await everyone.RunAsync(principal, day));

            if (Done(await read.RunAsync(principal, day)).All.First(one => one.StaffId == ids[0]).Status is DayStatus.Present)
            {
                working.Add(day);
            }
        }

        // Staff B has two absent days and one half day, spread over the month.
        if (working.Count >= 4)
        {
            var mark = new MarkStaffDayAction(data, pc);
            Done(await mark.RunAsync(principal, ids[1], working[working.Count / 4], DayStatus.Absent));
            Done(await mark.RunAsync(principal, ids[1], working[working.Count / 2], DayStatus.Absent));
            Done(await mark.RunAsync(principal, ids[1], working[working.Count * 3 / 4], DayStatus.HalfDay));
        }

        var finalise = new FinaliseDayAction(data, pc);

        foreach (var day in days)
        {
            foreach (var id in ids)
            {
                Done(await finalise.RunAsync(principal, id, day));
            }
        }

        // What the hand sum needs, counted from the days as stored. The net pay is left for the hand check.
        var stored = new List<StaffDayLine>[ids.Count];

        for (var at = 0; at < ids.Count; at++)
        {
            stored[at] = [];
        }

        foreach (var day in days)
        {
            var page = Done(await read.RunAsync(principal, day));

            for (var at = 0; at < ids.Count; at++)
            {
                stored[at].Add(page.All.First(one => one.StaffId == ids[at]));
            }
        }

        var month = first.ToString("MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture);

        if (days.Count < 30)
        {
            lines.Add($"{month} is not over yet: {days.Count} days are marked and final, up to yesterday.");
        }

        for (var at = 0; at < ids.Count; at++)
        {
            var own = stored[at];
            var present = own.Count(one => one.Status is DayStatus.Present or DayStatus.Late);
            var (absent, half) = (own.Count(one => one.Status is DayStatus.Absent), own.Count(one => one.Status is DayStatus.HalfDay));
            // Weekly offs and holidays are paid, so a day counts unless the person was absent, and a half day counts as half.
            var payable = own.Count - absent - (half / 2.0);
            lines.Add($"{staff[at]}: Basic {IndianFormat.Rupees(new Money(BasicPaise))}, Allowance {IndianFormat.Rupees(new Money(AllowancePaise))}; "
                + $"{month}: days in the month {own.Count}, present {present}, absent {absent}, half day {half}, "
                + $"payable days {payable.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)}.");
        }
    }
}
