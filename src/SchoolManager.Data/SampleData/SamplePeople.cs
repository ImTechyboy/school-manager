using System.Globalization;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Students;

namespace SchoolManager.Data.SampleSchools;

internal enum StepKind
{
    Join,
    Pay,
    Clear,
    Bounce,
    Cancel,
    CancelByPrincipal,
    Refund,
    Leave,
}

/// <summary>One thing that happens to one student on one day.</summary>
/// <param name="Through">Pay everything due up to this day.</param>
internal sealed record SampleStep(
    DateOnly On, SampleStudent Student, StepKind Kind, DateOnly Through = default, PaymentMode Mode = PaymentMode.Cash,
    bool IsHalf = false);

internal sealed class SampleStudent
{
    public required string Name { get; init; }

    public string? NameHindi { get; init; }

    public string AdmissionNo { get; set; } = "";

    public required string Class { get; init; }

    public required string Section { get; init; }

    public required bool IsBoy { get; init; }

    public required DateOnly BornOn { get; init; }

    public required DateOnly AdmittedOn { get; init; }

    /// <summary>The first day in this school year.</summary>
    public DateOnly JoinedOn => AdmittedOn > SamplePeople.YearStart ? AdmittedOn : SamplePeople.YearStart;

    public required string Father { get; init; }

    public required string Phone { get; init; }

    /// <summary>Linked with the students who have the same phone.</summary>
    public bool IsLinked { get; init; } = true;

    /// <summary>Rupees for each month, or 0 for a student who does not take the bus.</summary>
    public int BusFee { get; init; }

    public int PreviousDues { get; init; }

    public long Id { get; set; }

    public long LastReceipt { get; set; }

    public long Cheque { get; set; }

    public Dictionary<StudentColumn, SheetCell> Cells()
    {
        var cells = new Dictionary<StudentColumn, SheetCell>
        {
            [StudentColumn.AdmissionNo] = new(AdmissionNo),
            [StudentColumn.FullName] = new(Name),
            [StudentColumn.BirthDate] = new(Day(BornOn)),
            [StudentColumn.Gender] = new(IsBoy ? "Male" : "Female"),
            [StudentColumn.Class] = new(Class),
            [StudentColumn.Section] = new(Section),
            [StudentColumn.AdmissionDate] = new(Day(AdmittedOn)),
            [StudentColumn.FatherName] = new(Father),
            [StudentColumn.FatherPhone] = new(Phone),
        };

        if (NameHindi is not null)
        {
            cells[StudentColumn.NameHindi] = new(NameHindi);
        }

        if (PreviousDues > 0)
        {
            cells[StudentColumn.PreviousDues] = new(PreviousDues.ToString(CultureInfo.InvariantCulture));
        }

        return cells;
    }

    private static string Day(DateOnly day) => day.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
}

/// <summary>
/// Who is in the sample school, what they pay, and when. Everybody is made up. The students that the tests name
/// (TEST_PLAN.md section 4) are written out, and the others come from a fixed seed.
/// </summary>
internal sealed class SamplePeople
{
    public const int Seed = 20_261_224;
    public const int DueDay = 10;

    private const int Size = 400;
    private const int FirstNumber = 901;

    /// <summary>By class, in rupees: tuition and computer each month, exam three times a year.</summary>
    public static readonly IReadOnlyDictionary<string, (int Tuition, int Exam, int Computer)> Fees =
        new Dictionary<string, (int, int, int)>
        {
            ["Nursery"] = (1200, 200, 100),
            ["LKG"] = (1300, 200, 100),
            ["UKG"] = (1400, 250, 150),
            ["Class 1"] = (2000, 400, 250),
            ["Class 2"] = (2200, 500, 300),
            ["Class 3"] = (2250, 500, 300),
            ["Class 4"] = (2300, 500, 300),
            // Odd amounts, for the rounding of a split.
            ["Class 5"] = (1500, 333, 250),
            ["Class 6"] = (2400, 550, 350),
            ["Class 7"] = (2450, 550, 350),
            ["Class 8"] = (2500, 600, 400),
            ["Class 9"] = (2800, 700, 450),
            ["Class 10"] = (3000, 800, 450),
            ["Class 11"] = (3500, 900, 500),
            ["Class 12"] = (3700, 1000, 500),
        };

    public static readonly IReadOnlyList<(string Name, int Fee)> Stops =
        [("Clock Tower", 700), ("Old Colony", 900), ("Green Park", 1000), ("Lake View", 1200)];

    /// <summary>Two for each class, and a third for Class 2.</summary>
    public static readonly IReadOnlyList<(string Class, string? Stream, string Section)> Sections =
    [
        .. Fees.Keys.SelectMany(name => name is "Class 11" or "Class 12"
            ? new (string, string?, string)[] { (name, "Science", "A"), (name, "Commerce", "A") }
            : [(name, null, "A"), (name, null, "B")]),
        ("Class 2", null, "C"),
    ];

    private static readonly string[] Boys =
    [
        "Aditya", "Akash", "Aman", "Ankit", "Arnav", "Bharat", "Chetan", "Deepak", "Gaurav", "Harsh", "Jatin", "Karan",
        "Kunal", "Lakshay", "Manav", "Mohit", "Nikhil", "Om", "Pranav", "Rahul", "Ravi", "Rishi", "Sahil", "Sameer",
        "Shivam", "Tarun", "Uday", "Varun", "Vikram", "Yusuf",
    ];

    private static readonly string[] Girls =
    [
        "Aditi", "Aisha", "Ananya", "Anjali", "Bhavna", "Charu", "Deepika", "Esha", "Fatima", "Gauri", "Isha", "Jaya",
        "Kavya", "Khushi", "Lata", "Mansi", "Naina", "Nandini", "Payal", "Priya", "Radhika", "Rashmi", "Sakshi", "Sneha",
        "Swati", "Tanvi", "Trisha", "Urvi", "Vidya", "Zara",
    ];

    private static readonly string[] Fathers =
    [
        "Ajay", "Anil", "Ashok", "Dinesh", "Farid", "Girish", "Hari", "Imtiaz", "Jagdish", "Kamal", "Mahesh", "Mukesh",
        "Naresh", "Prakash", "Rajesh", "Ramesh", "Sanjay", "Suresh", "Vijay", "Vinod",
    ];

    private static readonly string[] Surnames =
    [
        "Agarwal", "Ahmed", "Bansal", "Bhatt", "Chauhan", "Chopra", "D'Souza", "Dubey", "Ghosh", "Goel", "Jha", "Kapoor",
        "Kaur", "Kulkarni", "Kumar", "Malik", "Menon", "Mishra", "Naidu", "Pandey", "Pillai", "Rathore", "Reddy", "Saxena",
        "Sethi", "Sinha", "Thakur", "Tiwari", "Tripathi", "Yadav",
    ];

    // 24 December is "today", and it is still empty.
    internal static readonly DateOnly LastDay = new(2026, 12, 23);

    private readonly Random _random = new(Seed);
    private readonly List<SampleStudent> _named = [];
    private readonly List<SampleStudent> _others = [];
    private int _phones;

    public SamplePeople()
    {
        AddNamed();
        AddOthers();
        GiveNumbers();
    }

    public static DateOnly YearStart { get; } = new(2026, 4, 1);

    public IEnumerable<SampleStudent> All => _named.Concat(_others);

    public SampleStudent this[string name] => _named.Single(one => one.Name == name);

    /// <summary>What happens from April to December. The steps of one student are in order.</summary>
    public IEnumerable<SampleStep> Steps() => NamedSteps().Concat(OtherSteps().ToList());

    private void AddNamed()
    {
        Add("Asha Verma", "Class 8", "A", boy: false, number: 1042, bus: 1200);
        Add("Rohan Sharma", "Class 5", "B", boy: true, "रोहन शर्मा", number: 1107, bus: 900);
        Add("Meera Nair", "Class 2", "C", boy: false, number: 1215);
        Add("Kabir Singh", "Class 7", "B", boy: true, number: 1163, bus: 1000);
        Add("Aarav Gupta", "Class 9", "A", boy: true, family: "Gupta");
        Add("Diya Gupta", "Class 6", "B", boy: false, family: "Gupta");
        Add("Vihaan Gupta", "Class 1", "A", boy: true, family: "Gupta");
        Add("Riya Das", "Class 3", "A", boy: false, family: "Das", born: new(2017, 8, 19), linked: false);
        Add("Siya Das", "Class 3", "A", boy: false, family: "Das", born: new(2017, 8, 19), linked: false);
        Add("Sana Ali", "Class 4", "B", boy: false, number: 1019, admitted: new(2026, 8, 17));
        Add("Dev Patel", "Class 10", "A", boy: true, number: 1230);
        Add("Imran Khan", "Class 9", "B", boy: true, number: 988);
        Add("Neha Rao", "Class 6", "A", boy: false);
        Add("Arjun Mehta", "Class 4", "A", boy: true);
        Add("Pooja Iyer", "Class 7", "A", boy: false);
        Add("Farhan Sheikh", "Class 8", "B", boy: true, previousDues: 7300);
        Add("Venkatanarasimharajuvaripeta Lakshminarayanan", "Class 10", "B", boy: true);
        Add("Shrikrishna Kshatriya", "Class 3", "B", boy: true, "श्रीकृष्ण क्षत्रिय");
        Add("O'Brien Fernandes", "Class 1", "B", boy: true);
        Add("=Test", "Class 2", "A", boy: true);
        Add("Leela Joshi", "Class 5", "A", boy: false, born: new(2016, 2, 29));
        Add("Ishaan Roy", "Class 8", "A", boy: true);
        Add("Tara Bose", "Class 9", "A", boy: false);
        Add("Yash Jain", "Class 12 Science", "A", boy: true);
        Add("Zoya Mirza", "Class 6", "A", boy: false);
    }

    private readonly Dictionary<string, string> _families = [];

    private void Add(
        string name, string group, string section, bool boy, string? hindi = null, int? number = null, int bus = 0,
        string? family = null, DateOnly? born = null, DateOnly? admitted = null, int previousDues = 0, bool linked = true)
    {
        if (family is null || !_families.TryGetValue(family, out var phone))
        {
            phone = Phone();
            _families[family ?? name] = phone;
        }

        _named.Add(new SampleStudent
        {
            Name = name,
            NameHindi = hindi,
            AdmissionNo = number?.ToString("0000", CultureInfo.InvariantCulture) ?? "",
            Class = group,
            Section = section,
            IsBoy = boy,
            BornOn = born ?? BornFor(group),
            AdmittedOn = admitted ?? new DateOnly(2023, 4, 3),
            Father = $"{(family is null ? Pick(Fathers) : "Rajesh")} {name.Split(' ')[^1].TrimStart('=')}",
            Phone = phone,
            IsLinked = linked,
            BusFee = bus,
            PreviousDues = previousDues,
        });
    }

    private void AddOthers()
    {
        // The smallest section gets the next student, so that all of them are about the same size.
        var sizes = Sections.Select(one => (Group: one.Stream is null ? one.Class : $"{one.Class} {one.Stream}", one.Section))
            .ToDictionary(one => one, one => _named.Count(named => (named.Class, named.Section) == one));
        SampleStudent? older = null;

        while (_named.Count + _others.Count < Size)
        {
            var place = sizes.MinBy(pair => pair.Value).Key;
            sizes[place]++;
            var boy = _random.Next(2) == 0;

            // One in twelve is a younger or older child of the family before.
            var family = older is not null && older.Class != place.Group && _random.Next(12) == 0 ? older : null;
            var surname = family?.Name.Split(' ')[^1] ?? Pick(Surnames);
            older = new SampleStudent
            {
                Name = $"{Pick(boy ? Boys : Girls)} {surname}",
                Class = place.Group,
                Section = place.Section,
                IsBoy = boy,
                BornOn = BornFor(place.Group),
                AdmittedOn = AdmittedFor(place.Group),
                Father = family?.Father ?? $"{Pick(Fathers)} {surname}",
                Phone = family?.Phone ?? Phone(),
                BusFee = _random.Next(10) < 3 ? Stops[_random.Next(Stops.Count)].Fee : 0,
                PreviousDues = _random.Next(40) == 0 ? _random.Next(5, 40) * 100 : 0,
            };
            _others.Add(older);
        }
    }

    // The longer a student is in the school, the lower the number.
    private void GiveNumbers()
    {
        var taken = _named.Select(one => one.AdmissionNo).Where(number => number.Length > 0).ToHashSet();
        var free = Enumerable.Range(FirstNumber, Size + taken.Count).Select(number => number.ToString("0000", CultureInfo.InvariantCulture))
            .Where(number => !taken.Contains(number));

        foreach (var (one, number) in All.Where(one => one.AdmissionNo.Length == 0).OrderBy(one => one.AdmittedOn).Zip(free))
        {
            one.AdmissionNo = number;
        }
    }

    private static int YearsBefore(string group) =>
        Fees.Keys.ToList().FindIndex(name => group == name || (group.StartsWith(name, StringComparison.Ordinal) && group[name.Length] == ' '));

    // Three years old in Nursery, and one year older in each class.
    private DateOnly BornFor(string group) => new DateOnly(2022 - YearsBefore(group), 4, 1).AddDays(_random.Next(365));

    private DateOnly AdmittedFor(string group)
    {
        var years = _random.Next(0, YearsBefore(group) + 1);

        return new DateOnly(2026 - Math.Min(years, 8), 4, 1).AddDays(years == 0 ? 0 : _random.Next(60));
    }

    private string Phone() => $"90000{++_phones:00000}";

    private T Pick<T>(IReadOnlyList<T> from) => from[_random.Next(from.Count)];

    private IEnumerable<SampleStep> NamedSteps()
    {
        SampleStep Pay(SampleStudent who, int month, int day, PaymentMode mode = PaymentMode.Cash, int? through = null) =>
            new(new DateOnly(2026, month, day), who, StepKind.Pay, Due(through ?? month), mode);

        SampleStep Do(SampleStudent who, int month, int day, StepKind kind) => new(new DateOnly(2026, month, day), who, kind);

        // Paid up to the last month given, always in time.
        var paidUpTo = new Dictionary<string, int>
        {
            ["Asha Verma"] = 11, ["Rohan Sharma"] = 11, ["Meera Nair"] = 11, ["Kabir Singh"] = 10,
            ["Aarav Gupta"] = 11, ["Diya Gupta"] = 11, ["Vihaan Gupta"] = 11, ["Dev Patel"] = 10, ["Imran Khan"] = 10,
            ["Neha Rao"] = 11, ["Arjun Mehta"] = 10, ["Farhan Sheikh"] = 0, ["Zoya Mirza"] = 0, ["Sana Ali"] = 0,
        };

        foreach (var one in _named)
        {
            for (var month = 4; month <= paidUpTo.GetValueOrDefault(one.Name, 12); month++)
            {
                yield return Pay(one, month, 7 + (one.Name.Length % 3));
            }
        }

        var sana = this["Sana Ali"];
        yield return Do(sana, 8, 17, StepKind.Join);
        yield return Pay(sana, 8, 18);

        foreach (var month in new[] { 9, 10, 11, 12 })
        {
            yield return Pay(sana, month, 9);
        }

        yield return Do(this["Dev Patel"], 12, 15, StepKind.Leave);

        // The cheque for November bounces after December is paid.
        var imran = this["Imran Khan"];
        yield return Pay(imran, 11, 9, PaymentMode.Cheque);
        yield return Pay(imran, 12, 9);
        yield return Do(imran, 12, 11, StepKind.Bounce);

        yield return Pay(this["Neha Rao"], 12, 22, PaymentMode.Cheque);

        var arjun = this["Arjun Mehta"];
        yield return Pay(arjun, 11, 9);
        yield return Do(arjun, 11, 9, StepKind.Cancel);
        yield return Pay(arjun, 11, 10);
        yield return Pay(arjun, 12, 8);
        yield return Do(arjun, 12, 9, StepKind.CancelByPrincipal);
        yield return Pay(arjun, 12, 10, PaymentMode.Upi);

        // The principal pays back Rs 500 of the December receipt (DEC-85).
        yield return Do(this["Pooja Iyer"], 12, 12, StepKind.Refund);
    }

    private IEnumerable<SampleStep> OtherSteps()
    {
        foreach (var one in _others)
        {
            var habit = _random.Next(100);

            // Most pay each month, some for three months at once, and a few for the whole year.
            var (every, last) = habit switch
            {
                < 55 => (1, 12),
                < 80 => (3, 12),
                < 88 => (12, 12),
                _ => (1, _random.Next(7, 12)),
            };

            for (var month = 4; month <= last; month += every)
            {
                var mode = _random.Next(100) switch
                {
                    < 50 => PaymentMode.Cash,
                    < 85 => PaymentMode.Upi,
                    < 92 => PaymentMode.Cheque,
                    < 97 => PaymentMode.Bank,
                    _ => PaymentMode.Card,
                };
                var day = _random.Next(10) switch { < 7 => _random.Next(1, 11), < 9 => _random.Next(11, 16), _ => _random.Next(16, 28) };
                var on = OfficeDay(new DateOnly(2026, month, day));

                if (on > LastDay)
                {
                    continue;
                }

                yield return new(on, one, StepKind.Pay, Due(month + every - 1), mode, IsHalf: every == 1 && _random.Next(30) == 0);

                // The bank needs three days. The newest cheques are still pending.
                if (mode == PaymentMode.Cheque && OfficeDay(on.AddDays(3)) is var cleared && cleared <= LastDay)
                {
                    yield return new(cleared, one, StepKind.Clear);
                }
            }
        }
    }

    private static DateOnly OfficeDay(DateOnly day) => day.DayOfWeek == DayOfWeek.Sunday ? day.AddDays(1) : day;

    // Months after December are in the next year.
    private static DateOnly Due(int month) => new DateOnly(2026, 1, DueDay).AddMonths(month - 1);
}
