using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.Students;

public enum StudentStatus
{
    Active,
    Left,
    PassedOut,
}

/// <summary>What UI-10 looks for. Null or empty means all.</summary>
/// <param name="Text">A part of the name, Hindi name, admission number or parent's phone (RULE-44).</param>
public sealed record StudentFilter(
    long? ClassId = null, long? SectionId = null, StudentStatus? Status = StudentStatus.Active, string? Text = null);

/// <summary>One line of UI-10. The class is the latest one the student was in.</summary>
/// <param name="ClassOrder">Sorts Nursery before Class 1, and Class 2 before Class 10.</param>
/// <param name="Parent">The main contact.</param>
public sealed record StudentRow(
    long Id, string AdmissionNo, string Name, string? NameHindi, string ClassName, int ClassOrder, long? RollNo,
    string? Parent, string? Phone, StudentStatus Status);

/// <param name="Any">False if the user has no students at all, whatever the filters say.</param>
public sealed record StudentList(IReadOnlyList<StudentRow> Rows, bool Any);

public sealed record SubjectChoice(long Id, string Name);

/// <summary>A section of the current school year, with the optional subjects of its class.</summary>
/// <param name="GroupName">The class, and the stream if it has one, such as "Class 11 Science".</param>
/// <param name="InUse">False if the school has hidden the class.</param>
/// <param name="Finalised">True if the results of the section are finalised: nobody can join it until it is unlocked.</param>
public sealed record SectionChoice(
    long Id, long ClassId, long? StreamId, string ClassName, string GroupName, string Name, bool InUse,
    IReadOnlyList<SubjectChoice> OptionalSubjects, bool Finalised = false);

/// <summary>The latest class of a student.</summary>
/// <param name="IsThisYear">False if the student is not in a class of the current school year.</param>
public sealed record StudentPlace(
    long SectionId, long ClassId, long? StreamId, string ClassName, string Year, bool IsThisYear, long? RollNo,
    DateOnly JoinedOn, DateOnly? LeftOn);

public sealed record StudentDocument(long Id, string Title, string FileName, bool IsPicture, DateTimeOffset AddedAt);

public sealed record DocumentContent(string FileName, byte[] Content);

public enum FeeStatus
{
    Paid,
    PartPaid,
    Overdue,
    DueToday,
    NotDueYet,
    Cancelled,
}

/// <summary>One amount the student owes, or owed (TBL-30).</summary>
/// <param name="Id">0 for a late fine that is not saved yet (RULE-25).</param>
/// <param name="Net">What has to be paid, after discounts and with GST.</param>
/// <param name="Discount">Sibling and other discounts together.</param>
/// <param name="CancelReason">Null unless the fee is cancelled.</param>
/// <param name="EndsWithLeaving">Made from this year's plan, and no money was ever paid towards it.</param>
public sealed record StudentFeeLine(
    long Id, string FeeType, string Period, DateOnly DueOn, Money Net, Money Discount, Money Paid,
    string? CancelReason, bool EndsWithLeaving, DateOnly? PlannedOn = null)
{
    /// <summary>The late fine of <see cref="DueOn"/> (RULE-25), which can be removed while it is unpaid.</summary>
    public bool IsLateFine { get; init; }

    /// <summary>A late fine that is larger tomorrow, also after all of it is removed today.</summary>
    public bool GrowsTomorrow { get; init; }

    public Money Unpaid => CancelReason is null ? Net - Paid : Money.Zero;

    public FeeStatus StatusOn(DateOnly today) =>
        CancelReason is not null ? FeeStatus.Cancelled
        : Unpaid <= Money.Zero ? FeeStatus.Paid
        // Late counts first. The amount paid is shown beside it (DEC-68).
        : DueOn < today ? FeeStatus.Overdue
        : Paid > Money.Zero ? FeeStatus.PartPaid
        // A fee due today can be paid now: it is not "not due yet".
        : DueOn == today ? FeeStatus.DueToday
        : FeeStatus.NotDueYet;

    /// <summary>RULE-24 and DEC-68: whether this fee is cancelled if the student leaves on this day.</summary>
    public bool IsCancelledByLeaving(DateOnly leftOn) => 
        CancelReason is null && EndsWithLeaving && StudentFees.EndsWithLeaving(DueOn, PlannedOn, leftOn);
}

/// <param name="Mode">Cash, UPI and so on.</param>
/// <param name="Status">Valid, Cancelled, Bounced or, for a cheque that waits, Pending.</param>
/// <param name="Refunded">Paid back later.</param>
public sealed record StudentReceipt(
    string Number, DateOnly Date, Money Total, string Mode, string Status, string? Reason, Money Refunded);

/// <param name="IsFine">A removed late fine, not a discount.</param>
public sealed record StudentDiscount(
    DateTimeOffset At, string Fee, Money Amount, bool IsFine, string Reason, string ApprovedBy, bool IsCancelled);

public sealed record FeeChoice(long Id, string Name);

public sealed record StudentOptOut(long FeeTypeId, string FeeType, string Reason, DateTimeOffset At, string By);

/// <param name="CanOptOut">The fee types this student pays this year.</param>
public sealed record StudentMoney(
    IReadOnlyList<StudentFeeLine> Fees, IReadOnlyList<StudentReceipt> Receipts,
    IReadOnlyList<StudentDiscount> Discounts, IReadOnlyList<StudentOptOut> OptOuts,
    IReadOnlyList<FeeChoice> CanOptOut)
{
    public PreviousDues Previous { get; init; } = new(Money.Zero, false);
}

/// <summary>The one amount from before the school's fees start (RULE-26).</summary>
/// <param name="Amount">What was entered. Zero for none.</param>
/// <param name="IsPaidTowards">Once money is paid towards it, it cannot be changed.</param>
public sealed record PreviousDues(Money Amount, bool IsPaidTowards);

/// <summary>One change, in plain words.</summary>
/// <param name="Details">Each value that changed, such as "Name: Ravi → Ravi Kumar".</param>
public sealed record StudentHistoryLine(
    DateTimeOffset At, string By, string What, string? Reason, IReadOnlyList<string> Details);

/// <summary>One paper of a finalised result: "Maths", "Half-yearly", "60 of 100" or "Medical", and its percentage if it counted.</summary>
public sealed record ResultPaperLine(string Subject, string Exam, string Marks, string? Percent, bool Counted);

/// <summary>A finalised result of one year of a student (TBL-60), with every paper behind it.</summary>
/// <param name="Percent">The overall percentage such as "66.00%", or null if there is no result.</param>
/// <param name="Decision">"Promote" or "Repeat": the principal's decision, or the suggestion if there was none.</param>
public sealed record StudentResult(
    string Year, string Class, string? Percent, string? Grade, string Outcome, string? Decision, IReadOnlyList<ResultPaperLine> Papers);

/// <summary>
/// UI-11. A part the user may not see is null: it was never read. It is not only hidden by the screen.
/// </summary>
public sealed record StudentProfile(
    long Id, string AdmissionNo, long RowVersion, StudentDetails Student, IReadOnlyList<ParentDetails> Parents,
    StudentStatus Status, DateOnly? LeftOn, string? LeftReason, StudentPlace? Place,
    IReadOnlyList<SubjectChoice> OptionalSubjects)
{
    public IReadOnlyList<StudentSummary>? Siblings { get; init; }

    /// <summary>The name of the student's house, or null if there is none (TASK-087).</summary>
    public string? House { get; init; }

    public byte[]? Photo { get; init; }

    public IReadOnlyList<StudentDocument>? Documents { get; init; }

    public StudentMoney? Money { get; init; }

    public IReadOnlyList<StudentHistoryLine>? History { get; init; }

    /// <summary>The finalised results only, newest year first.</summary>
    public IReadOnlyList<StudentResult>? Results { get; init; }
}

/// <summary>Which parts of a profile to read.</summary>
/// <param name="TeacherId">Only students in the classes of this user. Null for every student.</param>
/// <param name="Siblings">Brothers and sisters may be in another teacher's class.</param>
/// <param name="Files">The photo and the list of documents.</param>
public sealed record ProfileScope(long? TeacherId, bool Siblings, bool Files, bool Money, bool History, bool Results = false);

public interface IStudentQueries
{
    /// <summary>In class order, then by roll number and name.</summary>
    Result<StudentList> List(StudentFilter filter, long? teacherId);

    Result<IReadOnlyList<SectionChoice>> Sections(long? teacherId);

    Result<StudentProfile> Profile(long studentId, ProfileScope scope);

    Result<DocumentContent> Document(long studentId, long documentId);
}

/// <summary>UI-10. A teacher gets only the students of their own classes.</summary>
public sealed class ReadStudentsAction(IStudentQueries queries) : IAction
{
    public static Permission Permission => new(Area.StudentDetails, Verb.View);

    public async Task<Result<StudentList>> RunAsync(CurrentUser user, StudentFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var allowed = RolePermissions.Check(user, Permission);

        return allowed.IsSuccess
            ? await Task.Run(() => queries.List(filter, TeacherId(user, allowed.Value)))
            : Result.Failure<StudentList>(allowed.Error!);
    }

    /// <summary>The classes and sections to choose from.</summary>
    public async Task<Result<IReadOnlyList<SectionChoice>>> SectionsAsync(CurrentUser user)
    {
        var allowed = RolePermissions.Check(user, Permission);

        return allowed.IsSuccess
            ? await Task.Run(() => queries.Sections(TeacherId(user, allowed.Value)))
            : Result.Failure<IReadOnlyList<SectionChoice>>(allowed.Error!);
    }

    internal static long? TeacherId(CurrentUser user, Grant grant) => grant == Grant.OwnClasses ? user.Id : null;
}

/// <summary>UI-11, with only the parts that the user's role may see (ARCHITECTURE.md section 8).</summary>
public sealed class ReadProfileAction(IStudentQueries queries) : IAction
{
    public static Permission Permission => new(Area.StudentDetails, Verb.View);

    public static Permission SeeFiles => new(Area.StudentDocuments, Verb.View);

    public static Permission SeeMoney => new(Area.FeesOwedAndReceipts, Verb.View);

    public static Permission SeeHistory => new(Area.History, Verb.View);

    public static Permission SeeResults => new(Area.FinalResults, Verb.View);

    /// <param name="quick">For the drawer of the list: no fees and no history.</param>
    public async Task<Result<StudentProfile>> RunAsync(CurrentUser user, long studentId, bool quick = false)
    {
        var allowed = RolePermissions.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return Result.Failure<StudentProfile>(allowed.Error!);
        }

        bool May(Permission part) => RolePermissions.For(user.Role, part) == Grant.Yes;

        var scope = new ProfileScope(
            ReadStudentsAction.TeacherId(user, allowed.Value),
            Siblings: allowed.Value == Grant.Yes,
            Files: May(SeeFiles),
            Money: !quick && May(SeeMoney),
            History: !quick && May(SeeHistory),
            Results: !quick && May(SeeResults));

        return await Task.Run(() => queries.Profile(studentId, scope));
    }
}

/// <summary>One document of a student, to look at.</summary>
public sealed class ReadDocumentAction(IStudentQueries queries) : IAction
{
    public static Permission Permission => ReadProfileAction.SeeFiles;

    public async Task<Result<DocumentContent>> RunAsync(CurrentUser user, long studentId, long documentId)
    {
        var allowed = StudentRules.Allowed(user, Permission);

        return allowed.IsSuccess
            ? await Task.Run(() => queries.Document(studentId, documentId))
            : Result.Failure<DocumentContent>(allowed.Error!);
    }
}

/// <summary>RULE-44: the words to look for in what is kept for searching.</summary>
public static class StudentSearch
{
    public static IReadOnlyList<string> Words(string? typed) =>
        PhoneNumber.TryDigits(typed, out var digits)
            ? [digits]
            : TextCleaner.Clean(typed).ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
}
