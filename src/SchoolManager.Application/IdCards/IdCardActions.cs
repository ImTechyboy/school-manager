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

    /// <summary>Writes one row in the history for a class that was saved for a printer: who, when, which class, how many cards, and no name (TASK-089).</summary>
    Result RecordExport(CurrentUser user, string className, int cards, IdCardPageType pageType);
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

/// <summary>The two page types of the files for an outside printer (TASK-089, DEC-125).</summary>
public enum IdCardPageType
{
    /// <summary>A4 sheets of 9 upright cards with cut marks outside the cards. The default.</summary>
    Sheet,

    /// <summary>One card on each page, at the card size with 2 mm bleed on every side, for plastic card printers.</summary>
    Card,
}

public interface IIdCardPdf
{
    /// <summary>Writes the cards of one class as one PDF file. Slow, so it is not called on the screen's thread.</summary>
    Result Save(IdCardSheet sheet, IdCardPageType pageType, string path);

    /// <summary>True if a file is already there. A file that is there is never replaced (BUG-541).</summary>
    bool Exists(string path);
}

/// <summary>What to export: the whole school, or one class, or one house. Each class is saved as a file of its own in <paramref name="Folder"/>.</summary>
public sealed record IdCardExportRequest(string Folder, IdCardPageType PageType, long? SectionId = null, string? House = null);

public sealed record IdCardExported(string ClassName, string FileName, int Cards);

/// <param name="Files">The classes that were saved, in order.</param>
/// <param name="Cancelled">True if the person stopped it: the files already made stay.</param>
/// <param name="Flagged">The students whose card address nobody has checked. Their cards are in the files too.</param>
/// <param name="DoNotFit">The students who have a line that does not fit on their card in the saved look (DEC-125), also in the files.</param>
/// <param name="NoPhoto">How many of the cards that were saved have an empty photo box.</param>
/// <param name="Problem">Why it stopped half way. The files made before that stay, and are in <paramref name="Files"/>.</param>
public sealed record IdCardExport(
    IReadOnlyList<IdCardExported> Files, bool Cancelled, IReadOnlyList<IdCardStudent> Flagged,
    IReadOnlyList<IdCardStudent>? DoNotFit = null, int NoPhoto = 0, string? Problem = null);

public sealed record IdCardExportProgress(int Done, int Total, string ClassName);

/// <summary>
/// Saves finished ID cards class by class for an outside printer (TASK-089). Only the principal and an admin may. Each class is one
/// file named after the class, with no student's name, and one row in the history for it (who, when, class, number of cards).
/// </summary>
public sealed class ExportIdCardsAction(IIdCardStore store, IIdCardPdf pdf, IIdCardFit? fit = null) : IAction
{
    public const string NoFolder = "Choose a folder to save the files in.";
    public const string NoFullFolder = "Type the whole path of the folder, with its drive, such as C:\\Cards.";
    public const string NoCards = "There are no students to make cards for.";
    public const string OnlyPrincipalOrAdmin = "Only the principal or an admin can save the cards for a printer.";

    public static Permission Permission => IdCardRules.Print;

    public Task<Result<IdCardExport>> RunAsync(
        CurrentUser user, IdCardExportRequest request, IProgress<IdCardExportProgress>? progress = null, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return CertificateAccess.IfAllowedAsync(user, Permission, () =>
        {
            if (user.Role is not (Role.Principal or Role.Admin))
            {
                return Result.Failure<IdCardExport>(new AppError(AppErrorKind.Permission, OnlyPrincipalOrAdmin));
            }

            if (string.IsNullOrWhiteSpace(request.Folder))
            {
                return CertificateAccess.Wrong<IdCardExport>(NoFolder);
            }

            if (!Path.IsPathFullyQualified(request.Folder.Trim()))
            {
                return CertificateAccess.Wrong<IdCardExport>(NoFullFolder);
            }

            var listed = store.List(new StudentFilter(SectionId: request.SectionId, Status: StudentStatus.Active), user);

            if (!listed.IsSuccess)
            {
                return Result.Failure<IdCardExport>(listed.Error!);
            }

            var students = listed.Value
                .Where(student => request.House is not { } house || string.Equals(student.House, house, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (students.Count == 0)
            {
                return CertificateAccess.Wrong<IdCardExport>(NoCards);
            }

            var classes = students.GroupBy(student => student.ClassName).ToList();
            var flagged = students.Where(student => student.AddressCheck).ToList();
            var doNotFit = new List<IdCardStudent>();
            var noPhoto = 0;
            var files = new List<IdCardExported>();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var folder = request.Folder.Trim();

            // What was made stays and is told, whatever stops the rest: nobody is left to guess which classes have a file (BUG-549).
            Result<IdCardExport> Stopped(AppError error) => files.Count == 0
                ? Result.Failure<IdCardExport>(error)
                : Result.Success(new IdCardExport(files, false, flagged, doNotFit, noPhoto, error.Message));

            foreach (var group in classes)
            {
                if (cancel.IsCancellationRequested)
                {
                    return Result.Success(new IdCardExport(files, true, flagged, doNotFit, noPhoto));
                }

                progress?.Report(new IdCardExportProgress(files.Count, classes.Count, group.Key));
                var cards = group.OrderBy(student => student.AdmissionNo.Length).ThenBy(student => student.AdmissionNo, StringComparer.Ordinal).Select(student => student.Id).ToList();
                var sheet = store.Read(cards, user);

                if (!sheet.IsSuccess)
                {
                    return Stopped(sheet.Error!);
                }

                var name = FileName(group.Key, request.PageType, used, request.House, candidate => pdf.Exists(Path.Combine(folder, candidate)));
                var saved = pdf.Save(sheet.Value, request.PageType, Path.Combine(folder, name));

                if (!saved.IsSuccess)
                {
                    return Stopped(saved.Error!);
                }

                var logged = store.RecordExport(user, group.Key, cards.Count, request.PageType);

                if (!logged.IsSuccess)
                {
                    return Stopped(logged.Error!);
                }

                files.Add(new IdCardExported(group.Key, name, cards.Count));
                noPhoto += group.Count(student => !student.HasPhoto);

                // The cards are made in the saved look, so the lines that do not fit are found in that look (DEC-125).
                if (fit is not null)
                {
                    var bad = fit.DoNotFit([.. sheet.Value.Cards.Select(card => card.Student)], sheet.Value.Look ?? new IdCardLook(), sheet.Value.Hindi);
                    doNotFit.AddRange(group.Where(student => bad.Contains(student.Id)));
                }
            }

            progress?.Report(new IdCardExportProgress(files.Count, classes.Count, string.Empty));

            return Result.Success(new IdCardExport(files, false, flagged, doNotFit, noPhoto));
        }, LicenceUse.Export);
    }

    /// <summary>
    /// "Class 8 B - ID cards.pdf": the class and nothing of any student. A house export has the house in the name, so that it never
    /// replaces the file of a whole class. A name that is taken, here or in the folder, gets the next number (2), (3) and so on.
    /// </summary>
    public static string FileName(string className, IdCardPageType pageType, ISet<string> used, string? house = null, Func<string, bool>? taken = null)
    {
        ArgumentNullException.ThrowIfNull(className);
        ArgumentNullException.ThrowIfNull(used);
        var clean = Letters(className);
        var houseWords = string.IsNullOrWhiteSpace(house) ? string.Empty : $" - {Letters(house)} house";
        var stem = $"{(clean.Length == 0 ? "Class" : clean)}{houseWords} - ID cards{(pageType == IdCardPageType.Card ? " (single cards)" : string.Empty)}";
        var name = $"{stem}.pdf";

        for (var number = 2; used.Contains(name) || taken?.Invoke(name) == true; number++)
        {
            name = $"{stem} ({number}).pdf";
        }

        used.Add(name);

        return name;
    }

    // A letter that a file name may not have becomes a dash.
    private static string Letters(string text) =>
        new string([.. text.Select(letter => (Path.GetInvalidFileNameChars().Contains(letter) || "\\/:*?\"<>|".Contains(letter)) ? '-' : letter)]).Trim();
}
