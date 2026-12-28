using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.Students;

public enum Gender
{
    Male,
    Female,
    Other,
}

public enum ParentRelation
{
    Father,
    Mother,
    Guardian,
}

/// <summary>
/// What is typed about the student. Everything from the category on may be left empty.
/// </summary>
/// <param name="HouseId">The house of the school, or null for none (TASK-087).</param>
/// <param name="IdCardAddress">
/// The short address for the ID card. Only used if <paramref name="IdCardAddressByHand"/> is true, else it is
/// the full address cut at a word end (see <see cref="CardAddress"/>).
/// </param>
/// <param name="IdCardAddressByHand">True if a user typed the box in this session. When read, true once it was ever typed.</param>
/// <param name="IdCardAddressCheck">
/// When read: the address is to be checked. When written: true flags a copy that nobody has looked at (an import
/// without the column).
/// </param>
public sealed record StudentDetails(
    string FullName,
    string? NameHindi,
    DateOnly? DateOfBirth,
    Gender? Gender,
    DateOnly? AdmissionDate,
    string? Category = null,
    string? BloodGroup = null,
    string? SrnApaarId = null,
    string? Address = null,
    string? PreviousSchool = null,
    long? HouseId = null,
    string? IdCardAddress = null,
    bool IdCardAddressByHand = false,
    bool IdCardAddressCheck = false);

/// <param name="Id">Null for a parent not saved yet.</param>
public sealed record ParentDetails(
    ParentRelation Relation,
    string? Name,
    string? Phone,
    bool IsMain = false,
    string? Occupation = null,
    string? NameHindi = null,
    string? Email = null,
    long? Id = null);

/// <summary>A paper such as a birth certificate: JPG, PNG or PDF, 2 MB at most.</summary>
public sealed record DocumentFile(string Title, string FileName, byte[] Content);

/// <param name="ClassSectionId">A section of the current year.</param>
/// <param name="OptionalSubjectIds">The class's optional subjects that the student takes.</param>
/// <param name="SiblingIds">Brothers and sisters that staff have confirmed.</param>
public sealed record Admission(
    StudentDetails Student,
    IReadOnlyList<ParentDetails> Parents,
    long? ClassSectionId,
    IReadOnlyList<long>? OptionalSubjectIds = null,
    IReadOnlyList<long>? SiblingIds = null,
    byte[]? Photo = null,
    IReadOnlyList<DocumentFile>? Documents = null,
    long? BusStopId = null);

/// <summary>A change to a student. Class, section and leaving have their own actions.</summary>
/// <param name="RowVersion">As read, so that two people cannot overwrite each other.</param>
/// <param name="Parents">Every parent. One already saved is never removed, only changed.</param>
/// <param name="OptionalSubjectIds">Null leaves them as they are.</param>
/// <param name="Photo">A new photo, or null to keep the one there is.</param>
public sealed record StudentChange(
    long StudentId,
    long RowVersion,
    StudentDetails Student,
    IReadOnlyList<ParentDetails> Parents,
    IReadOnlyList<long>? OptionalSubjectIds = null,
    IReadOnlyList<long>? SiblingIds = null,
    byte[]? Photo = null,
    IReadOnlyList<DocumentFile>? NewDocuments = null);

/// <summary>One saved student, as the edit screen needs it.</summary>
public sealed record StudentRecord(
    long Id,
    string AdmissionNo,
    long RowVersion,
    StudentDetails Student,
    IReadOnlyList<ParentDetails> Parents,
    long? ClassSectionId,
    IReadOnlyList<long> OptionalSubjectIds,
    IReadOnlyList<StudentSummary> Siblings,
    bool HasPhoto,
    IReadOnlyList<string> Documents);

public sealed record StudentSummary(long Id, string AdmissionNo, string Name, DateOnly DateOfBirth, string ClassName);

public enum DuplicateReason
{
    SameNameAndBirthDate,
    SamePhoneAndFirstName,
    SameSrnApaarId,
}

/// <summary>A saved student who may be the one being typed.</summary>
public sealed record Duplicate(StudentSummary Student, IReadOnlyList<DuplicateReason> Reasons);

/// <param name="Name">The English name, and the Hindi name if there is one.</param>
public sealed record DuplicateSearch(
    string? Name,
    string? NameHindi,
    DateOnly? DateOfBirth,
    IReadOnlyList<string?> Phones,
    string? SrnApaarId);

/// <summary>What one press of Save did.</summary>
/// <param name="StudentId">Null if nothing was saved because of the warnings.</param>
/// <param name="Duplicates">Shown with "Open" and "Continue anyway". Empty once saved.</param>
public sealed record AdmitOutcome(long? StudentId, string? AdmissionNo, IReadOnlyList<Duplicate> Duplicates);

/// <summary>What decides the fees of a student who is not saved yet. Everything may still be empty.</summary>
/// <param name="ClassSectionId">Null until a section is chosen. Then only the admission number is known.</param>
public sealed record AdmissionPlan(
    long? ClassSectionId, DateOnly? AdmissionDate, DateOnly? DateOfBirth, IReadOnlyList<long> SiblingIds);

/// <summary>One fee as it would be made.</summary>
/// <param name="Amount">What is to be paid: with GST, and after the sibling discount.</param>
public sealed record PlannedCharge(string FeeType, string Period, DateOnly DueOn, Money Amount, Money SiblingDiscount);

/// <param name="AdmissionNo">The number the student gets if nobody else is admitted first.</param>
/// <param name="HasFeePlan">False if no fee amounts are set for the class.</param>
/// <param name="ClassesWithoutSection">Classes in use that nobody can be admitted to yet.</param>
public sealed record AdmissionPreview(
    string AdmissionNo, IReadOnlyList<PlannedCharge> Fees, bool HasFeePlan, IReadOnlyList<string> ClassesWithoutSection)
{
    /// <summary>
    /// The month the fees really start, only if a section is chosen and the admission month is before it: no
    /// fees are made for the months between (DEC-101). It is the later of the month the school began using
    /// the app and the first month of the current school year (DEC-108).
    /// </summary>
    public DateOnly? FeesStartLater { get; init; }

    /// <summary>True if the school year decides that month, and not the month the school began.</summary>
    public bool FeesStartIsYear { get; init; }
}

public interface IStudentStore
{
    /// <summary>The number and the fees that <see cref="Admit"/> would give, made by the same code. Saves nothing.</summary>
    Result<AdmissionPreview> Preview(AdmissionPlan plan, CurrentUser user);

    /// <summary>
    /// Saves everything or nothing, with the history. Unless told to continue, it saves nothing when a
    /// student may be there already. An SRN or APAAR ID is never accepted twice.
    /// </summary>
    Result<AdmitOutcome> Admit(Admission admission, bool continueAnyway, CurrentUser user);

    Result Edit(StudentChange change, CurrentUser user);

    Result<StudentRecord> Read(long studentId);

    Result<IReadOnlyList<Duplicate>> FindDuplicates(DuplicateSearch search);

    /// <summary>Students with one of these parent phones, to suggest as brothers and sisters.</summary>
    Result<IReadOnlyList<StudentSummary>> FindByParentPhone(IReadOnlyList<string> phoneDigits, long? exceptStudentId);
}

/// <summary>Makes a photo at most 400 x 500 and 100 KB, as a JPEG.</summary>
public interface IPhotoShrinker
{
    public const int MaxBytes = 100 * 1024;

    Result<byte[]> Shrink(byte[] photo);
}

/// <summary>What is said about a wrong box, so that a screen can say it under the right one.</summary>
public static class StudentMessages
{
    public const string NoName = "Enter the student's name.";
    public const string WrongLetters = "Use English or Hindi letters. Other letters cannot be printed.";
    public const string NoBirthDate = "Enter the date of birth.";
    public const string FutureBirthDate = "Date of birth cannot be in the future.";
    public const string NoGender = "Choose the gender.";
    public const string NoAdmissionDate = "Enter the admission date.";
    public const string AdmittedBeforeBirth = "The admission date cannot be before the date of birth.";
    public const string NoParentName = "Enter the parent's name.";
    public const string WrongPhone = "Enter a 10-digit phone number.";
    public const string NoParent = "Enter one parent's name and phone number.";
    public const string NoMainPhone = "The main contact needs a phone number.";
    public const string NoTitle = "Enter a name for the document.";
    public const string TooLarge = "This file is larger than 2 MB.";
    public const string WrongKind = "Only JPG, PNG or PDF files can be added.";
    public const string NoCardAddress = IdCardAddress.Empty;
    public const string LongCardAddress = IdCardAddress.TooLong;
    public const string NoHouse = "Choose a house of the school.";
}

/// <summary>RULE-36 and RULE-44: what must be filled in, and how it is tidied before saving.</summary>
internal static class StudentRules
{
    public const int MaxDocumentBytes = 2 * 1024 * 1024;

    public static Result Allowed(CurrentUser user, Permission permission)
    {
        var allowed = RolePermissions.Check(user, permission);

        if (!allowed.IsSuccess)
        {
            // The check's own words, which say when it is the licence that is missing.
            return Result.Failure(allowed.Error!);
        }

        return allowed.Value == Grant.Yes
            ? Result.Success()
            : Result.Failure(new AppError(AppErrorKind.Permission, "You are not allowed to do this."));
    }

    public static Result<StudentDetails> Tidy(StudentDetails student, DateOnly today)
    {
        var tidy = student with
        {
            FullName = TextCleaner.Clean(student.FullName),
            NameHindi = OrNull(student.NameHindi),
            Category = OrNull(student.Category),
            BloodGroup = OrNull(student.BloodGroup),
            SrnApaarId = OrNull(student.SrnApaarId),
            Address = TextCleaner.Clean(student.Address),
            PreviousSchool = OrNull(student.PreviousSchool),
            IdCardAddress = TextCleaner.Clean(student.IdCardAddress),
        };

        var missing =
            tidy.FullName.Length == 0 ? StudentMessages.NoName
            : !NameLetters.CanPrint(tidy.FullName) || !NameLetters.CanPrint(tidy.NameHindi) ? StudentMessages.WrongLetters
            : tidy.DateOfBirth is null ? StudentMessages.NoBirthDate
            : tidy.DateOfBirth > today ? StudentMessages.FutureBirthDate
            : tidy.Gender is null ? StudentMessages.NoGender
            : tidy.AdmissionDate is null ? StudentMessages.NoAdmissionDate
            : tidy.AdmissionDate < tidy.DateOfBirth ? StudentMessages.AdmittedBeforeBirth
            : tidy.IdCardAddressByHand && tidy.IdCardAddress.Length == 0 && tidy.Address?.Length > 0 ? StudentMessages.NoCardAddress
            : tidy.IdCardAddressByHand && IdCardAddress.Length(tidy.IdCardAddress) > IdCardAddress.Longest ? StudentMessages.LongCardAddress
            : tidy.IdCardAddressByHand && !NameLetters.CanPrint(tidy.IdCardAddress) ? StudentMessages.WrongLetters
            : null;

        return missing is null ? Result.Success(tidy) : Refuse<StudentDetails>(missing);
    }

    /// <summary>
    /// Drops empty rows, turns each phone into its 10 digits and makes exactly one parent the main
    /// contact: the one chosen, or else the first with a name and a phone.
    /// </summary>
    public static Result<IReadOnlyList<ParentDetails>> Tidy(IReadOnlyList<ParentDetails> parents)
    {
        var tidy = new List<ParentDetails>();

        foreach (var parent in parents)
        {
            var one = parent with
            {
                Name = TextCleaner.Clean(parent.Name),
                NameHindi = OrNull(parent.NameHindi),
                Phone = OrNull(parent.Phone),
                Occupation = OrNull(parent.Occupation),
                Email = OrNull(parent.Email),
            };

            if (one.Id is null && one.Name.Length == 0 && one.Phone is null)
            {
                continue;
            }

            if (one.Name.Length == 0)
            {
                return Refuse<IReadOnlyList<ParentDetails>>(StudentMessages.NoParentName);
            }

            if (!NameLetters.CanPrint(one.Name) || !NameLetters.CanPrint(one.NameHindi))
            {
                return Refuse<IReadOnlyList<ParentDetails>>(StudentMessages.WrongLetters);
            }

            if (one.Phone is not null)
            {
                if (!PhoneNumber.TryDigits(one.Phone, out var digits))
                {
                    return Refuse<IReadOnlyList<ParentDetails>>(StudentMessages.WrongPhone);
                }

                one = one with { Phone = digits };
            }

            tidy.Add(one);
        }

        var complete = tidy.FindIndex(parent => parent.Phone is not null);

        if (complete < 0)
        {
            return Refuse<IReadOnlyList<ParentDetails>>(StudentMessages.NoParent);
        }

        var chosen = tidy.FindIndex(parent => parent.IsMain);
        var main = chosen < 0 ? complete : chosen;

        // Fee reminders and the unpaid list use this phone (DEC-50).
        if (tidy[main].Phone is null)
        {
            return Refuse<IReadOnlyList<ParentDetails>>(StudentMessages.NoMainPhone);
        }

        return Result.Success<IReadOnlyList<ParentDetails>>(
            tidy.Select((parent, index) => parent with { IsMain = index == main }).ToList());
    }

    public static Result<IReadOnlyList<DocumentFile>> Tidy(IReadOnlyList<DocumentFile>? documents)
    {
        var tidy = new List<DocumentFile>();

        foreach (var document in documents ?? [])
        {
            var title = TextCleaner.Clean(document.Title);

            var wrong =
                title.Length == 0 ? StudentMessages.NoTitle
                : document.Content.Length > MaxDocumentBytes ? StudentMessages.TooLarge
                : FileKind.MimeType(document.Content) is null ? StudentMessages.WrongKind
                : null;

            if (wrong is not null)
            {
                return Refuse<IReadOnlyList<DocumentFile>>(wrong);
            }

            // The name alone, without the folder it was in.
            var name = document.FileName[(document.FileName.LastIndexOfAny(['/', '\\']) + 1)..];
            tidy.Add(document with { Title = title, FileName = TextCleaner.Clean(name) });
        }

        return Result.Success<IReadOnlyList<DocumentFile>>(tidy);
    }

    public static Result<byte[]?> Tidy(byte[]? photo, IPhotoShrinker shrinker)
    {
        if (photo is null)
        {
            return Result.Success<byte[]?>(null);
        }

        var small = shrinker.Shrink(photo);

        if (!small.IsSuccess)
        {
            return Result.Failure<byte[]?>(small.Error!);
        }

        return small.Value.Length <= IPhotoShrinker.MaxBytes && FileKind.MimeType(small.Value) == FileKind.Jpeg
            ? Result.Success<byte[]?>(small.Value)
            : Refuse<byte[]?>("This photo could not be made small enough.");
    }

    public static Result<T> Refuse<T>(string message) => Result.Failure<T>(new AppError(AppErrorKind.Input, message));

    private static string? OrNull(string? text)
    {
        var clean = TextCleaner.Clean(text);
        return clean.Length == 0 ? null : clean;
    }
}

/// <summary>What kind of file it is, read from its first bytes and not from its name.</summary>
public static class FileKind
{
    public const string Jpeg = "image/jpeg";

    public static string? MimeType(ReadOnlySpan<byte> content) =>
        content.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? Jpeg
        : content.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47]) ? "image/png"
        : content.StartsWith("%PDF"u8) ? "application/pdf"
        : null;
}
