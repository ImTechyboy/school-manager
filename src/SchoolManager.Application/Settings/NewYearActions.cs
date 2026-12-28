using System.Globalization;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;

namespace SchoolManager.Application.SchoolSettings;

/// <summary>The first and last day of a school year, and its name such as "2027-28" (TBL-04).</summary>
public sealed record NewYearDates(string Label, DateOnly From, DateOnly To);

/// <summary>A class that a section can be added to in the new year.</summary>
public sealed record NewYearClass(long ClassId, long? StreamId, string Name);

/// <summary>
/// What happens to the students of one class when the year starts (UI-45, RULE-11 and RULE-35).
/// </summary>
/// <param name="NoDecision">Students with no decision of the principal and no suggestion of a finalised result.</param>
public sealed record NewYearMove(string Class, int Promote, int Repeat, int PassedOut, int NoDecision);

/// <summary>
/// Where the new school year stands, step by step. Each step is saved in the new year, which is not the current one until
/// the last step, so every step can be left and continued later.
/// </summary>
/// <param name="Next">Null until the dates are saved.</param>
/// <param name="SectionsToCopy">Sections of this year that the new year does not have yet.</param>
/// <param name="SubjectsToCopy">Subjects of classes that the new year does not have yet.</param>
/// <param name="FeePlansToCopy">Fee amounts of this year that the new year does not have yet.</param>
/// <param name="NextSections">The sections of the new year, such as "Class 9 A".</param>
/// <param name="Problems">What the check found. Starting the year is refused while there is one.</param>
/// <param name="Places">The classes whose students must be placed in a stream of the next class (Class 10 to Class 11).</param>
/// <param name="Fees">The fee amounts copied into the new year, which can be changed until it starts.</param>
/// <param name="Notes">What the principal should know, which does not stop the year.</param>
public sealed record NewYearState(
    NewYearDates Current,
    NewYearDates? Next,
    int SectionsToCopy,
    int SubjectsToCopy,
    int FeePlansToCopy,
    IReadOnlyList<NewYearClass> Classes,
    IReadOnlyList<string> NextSections,
    IReadOnlyList<NewYearMove> Moves,
    IReadOnlyList<string> Problems,
    IReadOnlyList<NewYearPlace> Places,
    IReadOnlyList<NewYearFee> Fees,
    IReadOnlyList<string> Notes);

/// <summary>A section of the next class that students can be placed in.</summary>
public sealed record NewYearChoice(long SectionId, string Name);

/// <param name="Own">The section chosen for this student alone, or null if the student follows the whole section.</param>
public sealed record NewYearStudentPlace(long EnrolmentId, string Name, long? Own);

/// <summary>
/// A class that moves up into a class with streams (RULE-11): where its students go. The whole section can be placed at once, and a
/// single student can be placed differently.
/// </summary>
/// <param name="Chosen">Where the whole section goes, or null.</param>
public sealed record NewYearPlace(long SectionId, string Class, IReadOnlyList<NewYearChoice> Choices, long? Chosen, IReadOnlyList<NewYearStudentPlace> Students);

/// <param name="Paise">The amount of each instalment, in whole rupees.</param>
public sealed record NewYearFee(long PlanId, string Class, string Fee, long Paise);

public sealed record NewYearFeeChange(long PlanId, long Paise);

/// <param name="Promoted">Students who moved to the next class.</param>
/// <param name="Repeated">Students who stay in the same class.</param>
/// <param name="PassedOut">Class 12 students who passed.</param>
/// <param name="FeesMade">Fees made for the new year.</param>
public sealed record NewYearStarted(int Promoted, int Repeated, int PassedOut, int FeesMade);

/// <summary>Reads and saves the steps of a new school year (TBL-04, TBL-15, TBL-17, TBL-18, TBL-23, TBL-26).</summary>
public interface INewYearStore
{
    Result<NewYearState> Read();

    /// <summary>Makes or changes the new year. It is not current. Changed dates make the copied fee amounts be copied again.</summary>
    Result SaveDates(NewYearDates dates, CurrentUser user);

    /// <summary>Copies the sections, their teachers and the subjects of the classes that the new year lacks. Gives the number of sections made.</summary>
    Result<int> CopyClasses(CurrentUser user);

    Result AddSection(long classId, long? streamId, string name, CurrentUser user);

    /// <summary>Copies the fee amounts and the sibling discount that the new year lacks. Gives the number of fee amounts made.</summary>
    Result<int> CopyFees(CurrentUser user);

    /// <summary>Places the students of a section (or one student, if <paramref name="enrolmentId"/> is given) in a section of the next class. Null takes the place away.</summary>
    Result SavePlace(long sectionId, long? enrolmentId, long? newSectionId, CurrentUser user);

    /// <summary>Changes the amounts of the fees copied into the new year. They can still be changed after the year has started, as always (DEC-53).</summary>
    Result SaveFees(IReadOnlyList<NewYearFeeChange> changes, CurrentUser user);

    /// <summary>
    /// The last step, in one transaction for the whole school: moves the students up, makes their fees, and makes the new year current.
    /// If anything fails, nothing has changed.
    /// </summary>
    Result<NewYearStarted> Start(CurrentUser user);
}

internal static class NewYearAccess
{
    // The principal decides who moves up (REQ-56), so only the principal starts a year.
    public static Permission Permission => new(Area.FinalResults, Verb.Approve);
}

/// <summary>Step 1: the dates of the new year.</summary>
public sealed class ReadNewYearAction(INewYearStore store) : IAction
{
    public static Permission Permission => NewYearAccess.Permission;

    public async Task<Result<NewYearState>> RunAsync(CurrentUser user)
    {
        var allowed = RolePermissions.Check(user, Permission);

        return allowed.IsSuccess ? await Task.Run(store.Read) : Result.Failure<NewYearState>(allowed.Error!);
    }
}

public sealed class SaveNewYearDatesAction(INewYearStore store) : IAction
{
    public const string NoLabel = "Type the name of the new year, such as 2027-28.";

    public const string NotFirstDay = "A school year starts on the first day of a month.";

    public const string EndBeforeStart = "The last day must be after the first day.";

    public static Permission Permission => NewYearAccess.Permission;

    public const string NotAYear = "A school year is about 12 months long. Check the first and the last day.";

    public static string Gap(DateOnly end) =>
        string.Create(CultureInfo.InvariantCulture, $"The new year must start right after the current year ends on {end:d MMMM yyyy}, with no months between.");

    public static string AfterCurrent(DateOnly end) =>
        string.Create(CultureInfo.InvariantCulture, $"The new year must start after the current year ends on {end:d MMMM yyyy}.");

    public async Task<Result> RunAsync(CurrentUser user, NewYearDates dates)
    {
        ArgumentNullException.ThrowIfNull(dates);
        var allowed = RolePermissions.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        if (string.IsNullOrWhiteSpace(dates.Label))
        {
            return Result.Failure(new AppError(AppErrorKind.Input, NoLabel));
        }

        if (dates.From.Day != 1)
        {
            return Result.Failure(new AppError(AppErrorKind.Input, NotFirstDay));
        }

        if (dates.To <= dates.From)
        {
            return Result.Failure(new AppError(AppErrorKind.Input, EndBeforeStart));
        }

        // Between 11 and 13 months, so a typing mistake in the year is caught.
        var days = dates.To.DayNumber - dates.From.DayNumber + 1;

        return days is < 330 or > 400
            ? Result.Failure(new AppError(AppErrorKind.Input, NotAYear))
            : await Task.Run(() => store.SaveDates(dates with { Label = dates.Label.Trim() }, user));
    }
}

/// <summary>Step 4: where the students of a class go when the next class has streams.</summary>
public sealed class SaveNewYearPlaceAction(INewYearStore store) : IAction
{
    public static Permission Permission => NewYearAccess.Permission;

    public async Task<Result> RunAsync(CurrentUser user, long sectionId, long? enrolmentId, long? newSectionId)
    {
        var allowed = RolePermissions.Check(user, Permission);

        return allowed.IsSuccess ? await Task.Run(() => store.SavePlace(sectionId, enrolmentId, newSectionId, user)) : allowed;
    }
}

/// <summary>Step 3: the amounts of the fees in the new year.</summary>
public sealed class SaveNewYearFeesAction(INewYearStore store) : IAction
{
    public const string WholeRupees = "A fee amount is a whole number of rupees, more than 0.";

    public static Permission Permission => NewYearAccess.Permission;

    public async Task<Result> RunAsync(CurrentUser user, IReadOnlyList<NewYearFeeChange> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var allowed = RolePermissions.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        return changes.Any(one => one.Paise <= 0 || one.Paise % 100 != 0 || one.Paise > 100_000_000)
            ? Result.Failure(new AppError(AppErrorKind.Input, WholeRupees))
            : await Task.Run(() => store.SaveFees(changes, user));
    }
}

/// <summary>Step 2: sections, their teachers and the subjects of the classes.</summary>
public sealed class CopyNewYearClassesAction(INewYearStore store) : IAction
{
    public static Permission Permission => NewYearAccess.Permission;

    public async Task<Result<int>> RunAsync(CurrentUser user)
    {
        var allowed = RolePermissions.Check(user, Permission);

        return allowed.IsSuccess ? await Task.Run(() => store.CopyClasses(user)) : Result.Failure<int>(allowed.Error!);
    }
}

/// <summary>A section the new year needs more, such as when a class grew.</summary>
public sealed class AddNewYearSectionAction(INewYearStore store) : IAction
{
    public const string NoName = "Type the name of the section, such as C.";

    public const string TooLong = "A section name can have 20 letters at most.";

    public static Permission Permission => NewYearAccess.Permission;

    public async Task<Result> RunAsync(CurrentUser user, long classId, long? streamId, string name)
    {
        var allowed = RolePermissions.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        var clean = (name ?? string.Empty).Trim();

        if (clean.Length == 0)
        {
            return Result.Failure(new AppError(AppErrorKind.Input, NoName));
        }

        return clean.Length > 20
            ? Result.Failure(new AppError(AppErrorKind.Input, TooLong))
            : await Task.Run(() => store.AddSection(classId, streamId, clean, user));
    }
}

/// <summary>Step 3: fee amounts. Old unpaid fees are not touched here (RULE-11).</summary>
public sealed class CopyNewYearFeesAction(INewYearStore store) : IAction
{
    public static Permission Permission => NewYearAccess.Permission;

    public async Task<Result<int>> RunAsync(CurrentUser user)
    {
        var allowed = RolePermissions.Check(user, Permission);

        return allowed.IsSuccess ? await Task.Run(() => store.CopyFees(user)) : Result.Failure<int>(allowed.Error!);
    }
}

/// <summary>
/// The last step. A backup is made first: if it fails, nothing is changed. Then one transaction for the whole school moves the
/// students, makes their fees and makes the new year current. Old unpaid fees keep their due dates and show as arrears.
/// </summary>
public sealed class StartNewYearAction(INewYearStore store, IBackups backups) : IAction
{
    public const string BackupFailed = "The backup could not be made, so nothing was changed. Fix the backup first.";

    public const string NoFolder = "Choose the backup folder first (Backup), so the school is backed up before the new year starts.";

    public static Permission Permission => NewYearAccess.Permission;

    /// <param name="backupFolder">Where the backup is made. Empty until a backup folder is chosen.</param>
    public async Task<Result<NewYearStarted>> RunAsync(CurrentUser user, string backupFolder)
    {
        var allowed = RolePermissions.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return Result.Failure<NewYearStarted>(allowed.Error!);
        }

        if (string.IsNullOrWhiteSpace(backupFolder))
        {
            return Result.Failure<NewYearStarted>(new AppError(AppErrorKind.Rule, NoFolder));
        }

        return await Task.Run(() =>
        {
            // The check comes first, so a year that cannot start does not make a backup for nothing.
            var state = store.Read();

            if (!state.IsSuccess)
            {
                return Result.Failure<NewYearStarted>(state.Error!);
            }

            if (state.Value.Problems.Count > 0)
            {
                return Result.Failure<NewYearStarted>(new AppError(AppErrorKind.Rule, state.Value.Problems[0]));
            }

            var backup = backups.Make(BackupKind.Manual, backupFolder, user);

            return backup.IsSuccess
                ? store.Start(user)
                : Result.Failure<NewYearStarted>(new AppError(AppErrorKind.Rule, BackupFailed));
        });
    }
}
