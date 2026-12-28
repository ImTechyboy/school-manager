using System.Globalization;
using System.Text.RegularExpressions;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.Students;

/// <summary>A student already in the app, with what a row is compared with.</summary>
/// <param name="IsActive">False for one who has left. Such a student is never offered as a brother or sister.</param>
public sealed record KnownStudent(
    string AdmissionNo, string Name, string? NameHindi, DateOnly DateOfBirth, string? SrnApaarId, IReadOnlyList<string> Phones,
    long Id = 0, long? FamilyId = null, bool IsActive = true);

/// <summary>What the rows are checked against, read at one moment.</summary>
/// <param name="NextNumber">The number the app would give now.</param>
/// <param name="NumberDigits">Admission numbers have at least this many digits.</param>
public sealed record ImportFacts(
    IReadOnlyList<SectionChoice> Sections, DateOnly YearEnd, IReadOnlyList<KnownStudent> Students, long NextNumber,
    int NumberDigits)
{
    /// <summary>The houses of the school, to match the House column by name (TASK-087).</summary>
    public IReadOnlyList<HouseChoice> Houses { get; init; } = [];
}

/// <summary>A row that can be saved.</summary>
/// <param name="PreviousDues">Zero if nothing was owed before the first month of fees.</param>
public sealed record ImportStudent(int Row, string AdmissionNo, Admission Admission, Money PreviousDues);

/// <summary>A row that can be saved, but may be a student who is in the app or in the file already.</summary>
public sealed record PossibleDuplicate(ImportStudent Student, ProblemRow Problem);

/// <summary>
/// Every row of a file, checked (UI-13). A wrong value is never corrected by guessing: the row is told
/// with a plain reason. Nothing is saved here.
/// </summary>
public sealed partial class ImportCheck
{
    public const string AfterYear = "The admission date is after the end of this school year.";
    private const int LongestAllDigits = 15;

    private static readonly StudentColumn[] Names =
    [
        StudentColumn.FullName, StudentColumn.NameHindi, StudentColumn.FatherName, StudentColumn.MotherName, StudentColumn.GuardianName,
    ];

    private static readonly string[] DateForms =
        ["d/M/yyyy", "d-M-yyyy", "d.M.yyyy", "yyyy-M-d", "d MMM yyyy", "d-MMM-yyyy", "d MMMM yyyy"];

    private readonly HashSet<string> _taken;
    private readonly ImportFacts _facts;

    private ImportCheck(StudentFile file, ImportFacts facts, List<Line> lines)
    {
        File = file;
        _facts = facts;
        _taken = facts.Students.Select(one => one.AdmissionNo).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Ready = lines.Where(line => line.Reasons.Count == 0 && line.Doubts.Count == 0).Select(line => line.Student!).ToList();
        Possible = lines.Where(line => line.Reasons.Count == 0 && line.Doubts.Count > 0)
            .Select(line => new PossibleDuplicate(line.Student!, new ProblemRow(line.Row, line.Doubts))).ToList();
        Problems = lines.Where(line => line.Reasons.Count > 0)
            .Select(line => new ProblemRow(line.Row, [.. line.Reasons, .. line.Doubts])).ToList();
    }

    public StudentFile File { get; }

    public IReadOnlyList<ImportStudent> Ready { get; }

    /// <summary>Staff decide about these, as on the New admission page (RULE-17).</summary>
    public IReadOnlyList<PossibleDuplicate> Possible { get; }

    public IReadOnlyList<ProblemRow> Problems { get; }

    public IReadOnlyList<ImportStudent> Chosen(bool withPossible) =>
        withPossible ? Ready.Concat(Possible.Select(one => one.Student)).OrderBy(one => one.Row).ToList() : Ready;

    /// <summary>What is not imported, in the order of the file.</summary>
    public IReadOnlyList<ProblemRow> Left(bool withPossible) =>
        withPossible ? Problems : Problems.Concat(Possible.Select(one => one.Problem)).OrderBy(one => one.Row.Number).ToList();

    /// <summary>The number of the next new student after this import (DEC-74, DEC-76).</summary>
    public string NextNumber(bool withPossible)
    {
        var next = Math.Max(_facts.NextNumber, HighestNumber(File) + 1);
        var used = Chosen(withPossible).Select(one => one.AdmissionNo).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string number;

        do
        {
            number = next++.ToString(CultureInfo.InvariantCulture).PadLeft(_facts.NumberDigits, '0');
        }
        while (_taken.Contains(number) || used.Contains(number));

        return number;
    }

    /// <summary>
    /// The highest admission number of the file that has only digits, or 0. The rows with problems count too,
    /// so that nobody gets the number of a row that is corrected later (DEC-76).
    /// </summary>
    public static long HighestNumber(StudentFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return file.Rows.Select(row => row.Cells.GetValueOrDefault(StudentColumn.AdmissionNo))
            .Where(cell => cell.Kind == CellKind.Text).Select(cell => TextCleaner.Clean(cell.Text))
            .Where(number => number.Length is > 0 and <= LongestAllDigits && number.All(char.IsAsciiDigit))
            .Select(number => long.Parse(number, CultureInfo.InvariantCulture))
            .DefaultIfEmpty(0).Max();
    }

    public static ImportCheck Run(StudentFile file, ImportFacts facts, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(facts);

        var sections = facts.Sections.Where(section => section.InUse)
            .ToLookup(section => NameMatcher.NameKey(section.GroupName));
        var lines = file.Rows.Select(row => ReadLine(row, sections, facts.YearEnd, today, facts.Houses)).ToList();
        FindTaken(lines, facts.Students);
        FindRepeated(lines);
        FindPossible(lines, facts.Students);
        return new ImportCheck(file, facts, lines);
    }

    // The House column names a house of the school. An unknown house is a wrong row, never a new house (TASK-087).
    private static long? House(Line line, IReadOnlyList<HouseChoice> houses)
    {
        var text = line.Text(StudentColumn.House);

        if (text.Length == 0)
        {
            return null;
        }

        var heading = StudentColumns.Info(StudentColumn.House).Heading;
        var found = houses.FirstOrDefault(house => string.Equals(house.Name, text, StringComparison.OrdinalIgnoreCase));

        if (found is null)
        {
            line.Wrong(StudentColumn.House, $"{heading}: \"{text}\" is not a house of the school. Add it in Settings first.");
            return null;
        }

        if (!found.Active)
        {
            line.Wrong(StudentColumn.House, $"{heading}: \"{text}\" is not in use any more.");
            return null;
        }

        return found.Id;
    }

    private static Line ReadLine(
        SheetRow row, ILookup<string, SectionChoice> sections, DateOnly yearEnd, DateOnly today, IReadOnlyList<HouseChoice> houses)
    {
        var line = new Line(row);
        var number = line.Text(StudentColumn.AdmissionNo);

        if (number.Length == 0)
        {
            line.Wrong(StudentColumn.AdmissionNo, "Enter the admission number.");
        }
        else if (Shortened().IsMatch(number))
        {
            line.Wrong(StudentColumn.AdmissionNo, $"Excel changed the admission number to {number}. Type it again.");
        }
        else if (number.Length > LongestAllDigits && number.All(char.IsAsciiDigit))
        {
            line.Wrong(StudentColumn.AdmissionNo, $"This admission number is too long. Use {LongestAllDigits} digits at most.");
        }

        var name = line.Text(StudentColumn.FullName);

        if (name.Length == 0)
        {
            line.Wrong(StudentColumn.FullName, StudentMessages.NoName);
        }

        var born = line.Date(StudentColumn.BirthDate, StudentMessages.NoBirthDate);
        var admitted = line.Date(StudentColumn.AdmissionDate, StudentMessages.NoAdmissionDate);

        if (born > today)
        {
            line.Wrong(StudentColumn.BirthDate, StudentMessages.FutureBirthDate);
        }
        else if (admitted < born)
        {
            line.Wrong(StudentColumn.AdmissionDate, StudentMessages.AdmittedBeforeBirth);
        }

        if (admitted > yearEnd)
        {
            line.Wrong(StudentColumn.AdmissionDate, AfterYear);
        }

        var gender = Gender(line);
        var section = Section(line, sections);
        var parents = new List<ParentDetails>
        {
            line.Parent(ParentRelation.Father, StudentColumn.FatherName, StudentColumn.FatherPhone),
            line.Parent(ParentRelation.Mother, StudentColumn.MotherName, StudentColumn.MotherPhone),
            line.Parent(ParentRelation.Guardian, StudentColumn.GuardianName, StudentColumn.GuardianPhone),
        };

        if (parents.All(parent => parent.Phone is null))
        {
            line.Reasons.Add(StudentMessages.NoParent);
        }

        var dues = Money.Zero;
        var owed = line.Text(StudentColumn.PreviousDues);

        if (owed.Length > 0 && !IndianFormat.TryReadRupees(owed, out dues))
        {
            line.Wrong(StudentColumn.PreviousDues, $"Previous dues: {IndianFormat.WholeRupeesMessage}");
        }

        var id = line.Text(StudentColumn.SrnApaarId);

        if (Shortened().IsMatch(id))
        {
            line.Wrong(StudentColumn.SrnApaarId, $"SRN or APAAR ID: Excel changed the number to {id}. Type all its digits again.");
        }

        foreach (var column in Names)
        {
            if (!NameLetters.CanPrint(line.Text(column)))
            {
                line.Wrong(column, $"{StudentColumns.Info(column).Heading}: {StudentMessages.WrongLetters}");
            }
        }

        var houseId = House(line, houses);
        var card = line.Text(StudentColumn.IdCardAddress);

        if (!NameLetters.CanPrint(card))
        {
            line.Wrong(StudentColumn.IdCardAddress, $"{StudentColumns.Info(StudentColumn.IdCardAddress).Heading}: {StudentMessages.WrongLetters}");
        }

        line.AdmissionNo = number;

        // A card address that was typed is kept. Otherwise it is the full address cut, and the student is marked to check.
        line.Details = new StudentDetails(
            name, line.Text(StudentColumn.NameHindi), born, gender, admitted, line.Text(StudentColumn.Category),
            line.Text(StudentColumn.BloodGroup), id, line.Text(StudentColumn.Address),
            line.Text(StudentColumn.PreviousSchool), houseId, card, card.Length > 0, card.Length == 0);
        line.Phones = parents.Select(parent => parent.Phone).OfType<string>().Distinct().ToList();

        if (line.Reasons.Count > 0)
        {
            return line;
        }

        // The same rules as on the New admission page, so that nothing is accepted here and refused there.
        var student = StudentRules.Tidy(line.Details, today);
        var people = StudentRules.Tidy(parents);

        if (student.IsSuccess && people.IsSuccess)
        {
            line.Student = new ImportStudent(row.Number, number, new Admission(student.Value, people.Value, section), dues);
        }
        else
        {
            line.Reasons.Add((student.Error ?? people.Error)!.Message);
        }

        return line;
    }

    private static Gender? Gender(Line line)
    {
        var text = line.Text(StudentColumn.Gender);

        Gender? gender = text.ToUpperInvariant() switch
        {
            "MALE" or "M" => Students.Gender.Male,
            "FEMALE" or "F" => Students.Gender.Female,
            "OTHER" => Students.Gender.Other,
            _ => null,
        };

        if (gender is null)
        {
            line.Wrong(
                StudentColumn.Gender,
                text.Length == 0 ? StudentMessages.NoGender : $"\"{text}\" is not in the list of genders. Choose Male, Female or Other.");
        }

        return gender;
    }

    private static long? Section(Line line, ILookup<string, SectionChoice> sections)
    {
        var group = line.Text(StudentColumn.Class);
        var name = line.Text(StudentColumn.Section);

        if (group.Length == 0)
        {
            line.Wrong(StudentColumn.Class, "Choose the class.");
        }

        if (name.Length == 0)
        {
            line.Wrong(StudentColumn.Section, "Enter the section.");
        }

        if (group.Length == 0)
        {
            return null;
        }

        var found = sections[NameMatcher.NameKey(group)].ToList();

        if (found.Count == 0)
        {
            line.Wrong(StudentColumn.Class, $"\"{group}\" is not a class with a section in the app. Choose the class from the list.");
            return null;
        }

        var section = found.FirstOrDefault(one => NameMatcher.SameName(one.Name, name));

        if (section is null && name.Length > 0)
        {
            line.Wrong(
                StudentColumn.Section,
                $"{found[0].GroupName} has no section \"{name}\". It has {string.Join(", ", found.Select(one => one.Name))}.");
        }

        if (section is { Finalised: true })
        {
            line.Wrong(StudentColumn.Section, ChangeSectionAction.NewSectionFinalised);
            return null;
        }

        return section?.Id;
    }

    private static void FindTaken(List<Line> lines, IReadOnlyList<KnownStudent> students)
    {
        var numbers = students.ToDictionary(one => one.AdmissionNo, StringComparer.Ordinal);
        var anyCase = students.ToLookup(one => one.AdmissionNo, StringComparer.OrdinalIgnoreCase);
        var ids = students.Where(one => one.SrnApaarId is not null)
            .ToLookup(one => one.SrnApaarId!, StringComparer.OrdinalIgnoreCase);

        foreach (var line in lines)
        {
            if (line.AdmissionNo.Length > 0
                && (numbers.GetValueOrDefault(line.AdmissionNo) ?? anyCase[line.AdmissionNo].FirstOrDefault()) is { } same)
            {
                line.IsKnown = true;
                line.Reasons.Add(
                    NameMatcher.SameName(same.Name, line.Details.FullName) || same.DateOfBirth == line.Details.DateOfBirth
                        ? $"This student is already in the app: {Describe(same)}."
                        : $"Admission number {line.AdmissionNo} is already used in the app by {same.Name}.");
            }
            else if (line.Details.SrnApaarId is { Length: > 0 } id && ids[id].FirstOrDefault() is { } other)
            {
                line.Reasons.Add($"This SRN or APAAR ID is already used in the app by {Describe(other)}.");
            }
        }
    }

    // Which one of them is right is not for the app to guess, so every one is told.
    private static void FindRepeated(List<Line> lines)
    {
        Repeated(line => line.AdmissionNo, "admission number");
        Repeated(line => line.Details.SrnApaarId ?? "", "SRN or APAAR ID");

        void Repeated(Func<Line, string> value, string what)
        {
            foreach (var same in lines.Where(line => value(line).Length > 0)
                .GroupBy(value, StringComparer.OrdinalIgnoreCase).Where(group => group.Skip(1).Any()))
            {
                var rows = same.Select(line => IndianFormat.Count(line.Row.Number)).ToList();
                var told = rows.Count > 4 ? $"{string.Join(", ", rows.Take(3))} and {rows.Count - 3} more" : And(rows);

                foreach (var line in same)
                {
                    line.Reasons.Add($"Rows {told} have the same {what}.");
                }
            }
        }
    }

    // RULE-36. Only a warning, because twins and children with the same name are real.
    private static void FindPossible(List<Line> lines, IReadOnlyList<KnownStudent> students)
    {
        var knownNames = students.SelectMany(one => NameKeys(one.Name, one.NameHindi, one.DateOfBirth).Select(key => (key, one)))
            .ToLookup(pair => pair.key, pair => pair.one);
        var knownPhones = students.SelectMany(one => PhoneKeys(one.Name, one.NameHindi, one.Phones).Select(key => (key, one)))
            .ToLookup(pair => pair.key, pair => pair.one);
        var names = lines.SelectMany(line => Names(line).Select(key => (key, line))).ToLookup(pair => pair.key, pair => pair.line);
        var phones = lines.SelectMany(line => Phones(line).Select(key => (key, line))).ToLookup(pair => pair.key, pair => pair.line);

        foreach (var line in lines.Where(line => !line.IsKnown))
        {
            Tell(Names(line), knownNames, names, "Same name and date of birth.");
            Tell(Phones(line), knownPhones, phones, "Same phone number and first name.");

            void Tell<T>(IReadOnlyList<T> keys, ILookup<T, KnownStudent> known, ILookup<T, Line> inFile, string why)
            {
                if (keys.SelectMany(key => known[key]).FirstOrDefault() is { } student)
                {
                    line.Doubts.Add($"May be in the app already: {Describe(student)}. {why}");
                }

                if (keys.SelectMany(key => inFile[key]).FirstOrDefault(other => other != line) is { } twin)
                {
                    line.Doubts.Add($"May be the same student as row {IndianFormat.Count(twin.Row.Number)}. {why}");
                }
            }
        }

        static IReadOnlyList<(string, DateOnly)> Names(Line line) =>
            line.Details.DateOfBirth is { } born ? NameKeys(line.Details.FullName, line.Details.NameHindi, born) : [];

        static IReadOnlyList<(string, string)> Phones(Line line) =>
            PhoneKeys(line.Details.FullName, line.Details.NameHindi, line.Phones);
    }

    // English is compared with English and Hindi with Hindi. The letters keep them apart.
    private static List<(string, DateOnly)> NameKeys(string name, string? hindi, DateOnly born) =>
        new[] { NameMatcher.NameKey(name), NameMatcher.NameKey(hindi) }
            .Where(key => key.Length > 0).Distinct().Select(key => (key, born)).ToList();

    private static List<(string, string)> PhoneKeys(string name, string? hindi, IReadOnlyList<string> phones) =>
        new[] { NameMatcher.FirstNameKey(name), NameMatcher.FirstNameKey(hindi) }
            .Where(key => key.Length > 0).Distinct().SelectMany(key => phones.Select(phone => (key, phone))).ToList();

    private static string Describe(KnownStudent one) => $"{one.Name}, admission no. {one.AdmissionNo}";

    private static string And(List<string> rows) => $"{string.Join(", ", rows.SkipLast(1))} and {rows[^1]}";

    // 9.8E+09: the digits that Excel left out cannot be known.
    [GeneratedRegex(@"^\d([.,]\d+)?E\+?\d+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Shortened();

    private sealed class Line(SheetRow row)
    {
        private readonly HashSet<StudentColumn> _told = [];

        public SheetRow Row => row;

        public List<string> Reasons { get; } = [];

        public List<string> Doubts { get; } = [];

        public string AdmissionNo { get; set; } = "";

        public StudentDetails Details { get; set; } = null!;

        public IReadOnlyList<string> Phones { get; set; } = [];

        public ImportStudent? Student { get; set; }

        /// <summary>The admission number is in the app.</summary>
        public bool IsKnown { get; set; }

        /// <summary>One reason for a cell is enough.</summary>
        public void Wrong(StudentColumn column, string reason)
        {
            if (_told.Add(column))
            {
                Reasons.Add(reason);
            }
        }

        public string Text(StudentColumn column)
        {
            var cell = row.Cells.GetValueOrDefault(column);
            var info = StudentColumns.Info(column);
            var text = TextCleaner.Clean(cell.Text);

            if (cell.Kind == CellKind.Failed)
            {
                Wrong(column, $"{info.Heading}: the formula in this cell gives {text}. Type the value.");
            }
            else if (cell.Kind == CellKind.Date && column is not (StudentColumn.BirthDate or StudentColumn.AdmissionDate))
            {
                Wrong(column, $"{info.Heading}: Excel changed this to a date or a time. Type it again.");
            }
            else if (text.Length > info.Longest)
            {
                Wrong(column, $"{info.Heading}: this is too long. Use {info.Longest} letters at most.");
            }

            return text;
        }

        public DateOnly? Date(StudentColumn column, string ifEmpty)
        {
            var text = Text(column);

            if (text.Length == 0)
            {
                Wrong(column, ifEmpty);
                return null;
            }

            if (DateOnly.TryParseExact(text, DateForms, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                && date.Year >= 1900)
            {
                return date;
            }

            Wrong(
                column,
                $"{StudentColumns.Info(column).Heading}: \"{text}\" is not a date the app can read. Type day/month/year, such as 24/12/2016.");
            return null;
        }

        public ParentDetails Parent(ParentRelation relation, StudentColumn nameColumn, StudentColumn phoneColumn)
        {
            var name = Text(nameColumn);
            var phone = Text(phoneColumn);

            if (phone.Length == 0)
            {
                return new ParentDetails(relation, name, null);
            }

            var heading = StudentColumns.Info(phoneColumn).Heading;

            if (Shortened().IsMatch(phone))
            {
                Wrong(phoneColumn, $"{heading}: Excel changed the number to {phone}. Type all 10 digits again.");
            }
            else if (!PhoneNumber.TryDigits(phone, out var digits))
            {
                Wrong(phoneColumn, $"{heading}: {StudentMessages.WrongPhone}");
            }
            else
            {
                phone = digits;
            }

            if (name.Length == 0)
            {
                Wrong(nameColumn, $"{StudentColumns.Info(nameColumn).Heading}: {StudentMessages.NoParentName}");
            }

            return new ParentDetails(relation, name, phone);
        }
    }
}

/// <summary>Reads a filled sheet and checks every row (UI-13). Saves nothing.</summary>
public sealed class CheckImportAction(IStudentSheets sheets, IImportStore store, IClock clock) : IAction
{
    public static Permission Permission => ImportStudentsAction.Permission;

    public async Task<Result<ImportCheck>> RunAsync(CurrentUser user, string path)
    {
        var allowed = StudentRules.Allowed(user, Permission);

        return !allowed.IsSuccess
            ? Result.Failure<ImportCheck>(allowed.Error!)
            : await Task.Run(() =>
            {
                var facts = store.ReadFacts();

                if (!facts.IsSuccess)
                {
                    return Result.Failure<ImportCheck>(facts.Error!);
                }

                var file = sheets.Read(path);
                return file.IsSuccess
                    ? Result.Success(ImportCheck.Run(file.Value, facts.Value, clock.Today))
                    : Result.Failure<ImportCheck>(file.Error!);
            });
    }
}
