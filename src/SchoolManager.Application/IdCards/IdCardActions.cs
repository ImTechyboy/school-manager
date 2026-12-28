using SchoolManager.Application.Certificates;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Domain.Licence;

namespace SchoolManager.Application.IdCards;

/// <summary>One line of UI-35: a student who can be given a card.</summary>
/// <param name="HasPhoto">False for a student with no photo yet. These are listed first, so that they are not forgotten.</param>
/// <param name="House">The name of the student's house, or null for a student with none (TASK-087).</param>
/// <param name="HouseColour">The colour of that house.</param>
/// <param name="Address">The ID card address, one line of 28 characters at most (TASK-087).</param>
/// <param name="AddressCheck">True while nobody has said that the ID card address is right: the list "Check these before printing".</param>
public sealed record IdCardStudent(
    long Id, string Name, string? NameHindi, string AdmissionNo, string ClassName, string? Parent, string? Phone, bool HasPhoto,
    string? House = null, HouseColour? HouseColour = null, string? Address = null, bool AddressCheck = false);

/// <summary>What one card shows. The photo is null if the student has none.</summary>
public sealed record IdCardFace(IdCardStudent Student, byte[]? Photo);

/// <summary>The cards to print and what they share.</summary>
/// <param name="Year">The school year, such as "2026-27".</param>
/// <param name="Hindi">True if the school chose to print Hindi names.</param>
/// <param name="Logo">Null if the school has none.</param>
/// <param name="Look">The style and colour of the cards. Missing means the first look, a band header in the first colour.</param>
public sealed record IdCardSheet(
    SchoolSnapshot School, byte[]? Logo, string Year, bool Hindi, IReadOnlyList<IdCardFace> Cards, IdCardLook? Look = null);

public interface IIdCardStore
{
    /// <summary>The students in school who match, those with no photo first.</summary>
    Result<IReadOnlyList<IdCardStudent>> List(StudentFilter filter, CurrentUser user);

    /// <summary>The cards of these students, in the order given.</summary>
    Result<IdCardSheet> Read(IReadOnlyList<long> studentIds, CurrentUser user);
}

public interface IIdCardPaper
{
    /// <summary>On A4, 9 to a page. Slow, so it is not called on the screen's thread.</summary>
    TestPrint Print(IdCardSheet sheet, string printer);
}

public static class IdCardRules
{
    public const string NoStudent = "Choose at least one student.";
    public const string NoSchool = "Finish the school's setup first.";

    /// <summary>The cards on each A4 page.</summary>
    public const int PerPage = 9;

    public static Permission View => new(Area.Certificates, Verb.View);

    public static Permission Print => new(Area.Certificates, Verb.Export);

    public static int Pages(int cards) => (cards + PerPage - 1) / PerPage;
}

public sealed class ReadIdCardStudentsAction(IIdCardStore store) : IAction
{
    public static Permission Permission => IdCardRules.View;

    public Task<Result<IReadOnlyList<IdCardStudent>>> RunAsync(CurrentUser user, StudentFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);

        return CertificateAccess.IfAllowedAsync(user, Permission, () => store.List(filter with { Status = StudentStatus.Active }, user));
    }
}

/// <summary>Prints the cards of the chosen students on this PC's printer. It changes nothing, so it works without a key (RULE-16).</summary>
public sealed class PrintIdCardsAction(IIdCardStore store, IPcSettings pc, IIdCardPaper paper) : IAction
{
    public static Permission Permission => IdCardRules.Print;

    public Task<Result<TestPrint>> RunAsync(CurrentUser user, IReadOnlyList<long> studentIds)
    {
        ArgumentNullException.ThrowIfNull(studentIds);

        return CertificateAccess.IfAllowedAsync(user, Permission, () =>
        {
            var ids = studentIds.Distinct().ToList();

            if (ids.Count == 0)
            {
                return CertificateAccess.Wrong<TestPrint>(IdCardRules.NoStudent);
            }

            var here = pc.Read();

            if (string.IsNullOrWhiteSpace(here.Printer))
            {
                return Result.Success(new TestPrint(false, PrintReceiptAction.NoPrinter));
            }

            var sheet = store.Read(ids, user);

            return sheet.IsSuccess ? Result.Success(paper.Print(sheet.Value, here.Printer)) : Result.Failure<TestPrint>(sheet.Error!);
        }, LicenceUse.Export);
    }
}
