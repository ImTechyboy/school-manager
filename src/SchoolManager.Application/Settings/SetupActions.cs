using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Licence;
using SchoolManager.Domain.Students;
using SchoolManager.Domain.Time;

namespace SchoolManager.Application.SchoolSettings;

/// <summary>The steps of UI-03, in their order.</summary>
public enum SetupStep
{
    Licence = 1,
    School,
    Years,
    Principal,
    Safety,
    Classes,
    Fees,
    Payments,
    Printing,
    Finish,
}

/// <summary>How far setup has come.</summary>
/// <param name="Next">The step to go on with. Null when setup is finished, or was never used for this school.</param>
/// <param name="Skipped">Steps that were skipped and not done since. Home reminds the principal of them.</param>
/// <param name="HasPrincipal">From then on, setup goes on only after a login.</param>
public sealed record SetupProgress(SetupStep? Next, IReadOnlyList<SetupStep> Skipped, bool HasPrincipal)
{
    /// <summary>Nothing after step 5 is needed to keep the school's data safe, so it can wait.</summary>
    public static bool MaySkip(SetupStep step) => step is >= SetupStep.Classes and <= SetupStep.Printing;

    /// <param name="saved">What the history says, oldest first.</param>
    public static SetupProgress From(IReadOnlyCollection<(SetupStep Step, bool Skipped)> saved, bool finished, bool hasPrincipal)
    {
        ArgumentNullException.ThrowIfNull(saved);
        var seen = saved.Select(row => row.Step).ToHashSet();
        var done = saved.Where(row => !row.Skipped).Select(row => row.Step).ToHashSet();

        return new SetupProgress(
            finished || seen.Count == 0 ? null : Enum.GetValues<SetupStep>().First(step => step == SetupStep.Finish || !seen.Contains(step)),
            Enum.GetValues<SetupStep>().Where(step => seen.Contains(step) && !done.Contains(step)).ToList(),
            hasPrincipal);
    }
}

/// <summary>Step 3. The current school year is worked out from today.</summary>
/// <param name="StartMonth">1 to 12.</param>
/// <param name="FeesFrom">The first day of a month (RULE-26). Null before it was saved.</param>
public sealed record SchoolYears(int StartMonth, DateOnly? FeesFrom);

/// <summary>The licence as the app shows it. The key itself is never shown again (RULE-16).</summary>
public sealed record LicenceState(string SchoolName, bool IsValid);

/// <summary>A PC with no school yet.</summary>
public interface INewSchool
{
    /// <summary>Makes the school's locked data with step 1 done, or leaves the PC as it was.</summary>
    Result Create(string schoolName, string licenceKey);
}

/// <summary>A school whose setup has not come past step 5.</summary>
public interface IUnfinishedSetup
{
    /// <summary>True only while nothing worth keeping was saved, and no printed code can help (DEC-76).</summary>
    Result<bool> MayStartAgain();

    /// <summary>Asks <see cref="MayStartAgain"/> again, then removes the school. The PC is new afterwards.</summary>
    Result StartAgain();
}

public interface ILicenceStore
{
    Result<(string SchoolName, string? Key)> ReadLicence();

    /// <summary>The history row says that a key was entered, and never which one.</summary>
    Result SaveLicence(string schoolName, string licenceKey, CurrentUser user);
}

public interface ISetupStore
{
    Result<SetupProgress> ReadProgress();

    Result<SchoolYears> ReadYears();

    /// <summary>Saves everything or nothing, with step 3 as done.</summary>
    Result SaveYears(AcademicYear year, SchoolYears years, CurrentUser user);

    /// <summary>Setup is complete. It never opens by itself again.</summary>
    Result Finish(CurrentUser user);
}

/// <summary>What steps 1 to 4 have in common: nobody can log in yet.</summary>
public static class Setup
{
    /// <summary>
    /// Whoever sits at the PC before there is a principal. They may do what a principal may, and the
    /// history says "System". Never use it once a principal is there.
    /// </summary>
    public static CurrentUser FirstUser { get; } = CurrentUser.System with { Role = Role.Principal };

    /// <summary>Setup keeps its place in the history, so no step can be lost or changed unseen.</summary>
    public static HistoryEntry Record(SetupStep step, bool skipped = false) =>
        new(StepAction, StepEntity, (long)step, NewValues: new { step = step.ToString(), skipped });

    public const string StepAction = "SETUP_STEP";
    public const string StepEntity = "setup";
}

/// <summary>Step 1 on a new PC.</summary>
public sealed class StartSchoolAction(INewSchool pc, string publicKey = LicenceKey.AppPublicKey) : IAction
{
    // Nobody can log in yet. What allows it is the licence key, and that the PC has no school.
    public static Permission Permission => new(Area.Settings, Verb.Edit);

    public async Task<Result> RunAsync(string schoolName, string licenceKey)
    {
        var name = TextCleaner.Clean(schoolName);

        return SaveLicenceAction.Problem(name, licenceKey, publicKey) is { } problem
            ? Result.Failure(problem)
            : await Task.Run(() => pc.Create(name, SaveLicenceAction.Plain(licenceKey)));
    }
}

/// <summary>For a principal who forgot the password before step 5 was finished (DEC-76).</summary>
public sealed class StartSetupAgainAction(IUnfinishedSetup pc) : IAction
{
    public const string TooLate = "Setup cannot be started again now. The school's data was not changed.";

    // Nobody can log in. What allows it is that there is nothing to lose yet.
    public static Permission Permission => new(Area.Settings, Verb.Edit);

    public Task<Result> RunAsync() => Task.Run(pc.StartAgain);
}

public sealed class ReadLicenceAction(ILicenceStore store, string publicKey = LicenceKey.AppPublicKey) : IAction
{
    public static Permission Permission => new(Area.Settings, Verb.View);

    public async Task<Result<LicenceState>> RunAsync(CurrentUser user)
    {
        var allowed = SettingsAccess.Check(user, Permission, SettingOwner.Principal);

        if (!allowed.IsSuccess)
        {
            return Result.Failure<LicenceState>(allowed.Error!);
        }

        var read = await Task.Run(store.ReadLicence);

        return read.IsSuccess
            ? Result.Success(new LicenceState(
                read.Value.SchoolName, LicenceKey.IsValid(read.Value.Key, read.Value.SchoolName, publicKey)))
            : Result.Failure<LicenceState>(read.Error!);
    }
}

/// <summary>A key entered later in Settings, or step 1 again.</summary>
public sealed class SaveLicenceAction(ILicenceStore store, string publicKey = LicenceKey.AppPublicKey) : IAction
{
    public const string NoName = "Enter the school's name.";
    public const string NoKey = "Enter the licence key.";
    public const string WrongKey = "This licence key is not right for this school name. Check both, then try again.";

    public static Permission Permission => new(Area.Settings, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, string schoolName, string licenceKey)
    {
        // Entering a key is what a school without one must still be able to do (RULE-16).
        var allowed = SettingsAccess.Check(user, Permission, SettingOwner.Principal, LicenceUse.EnterLicenceKey);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        var name = TextCleaner.Clean(schoolName);

        if (Problem(name, licenceKey, publicKey) is { } problem)
        {
            return Result.Failure(problem);
        }

        var saved = await Task.Run(() => store.SaveLicence(name, Plain(licenceKey), user));
        user.Licence?.Reset();

        return saved;
    }

    internal static AppError? Problem(string name, string? key, string publicKey)
    {
        var message = name.Length == 0 ? NoName
            : string.IsNullOrWhiteSpace(key) ? NoKey
            : LicenceKey.IsValid(key, name, publicKey) ? null
            : WrongKey;

        return message is null ? null : new AppError(AppErrorKind.Input, message);
    }

    // Without the spaces and line breaks that come with pasting.
    internal static string Plain(string key) => string.Concat(key.Where(letter => !char.IsWhiteSpace(letter)));
}

public sealed class ReadYearsAction(ISetupStore store) : IAction
{
    public static Permission Permission => new(Area.Settings, Verb.View);

    public async Task<Result<SchoolYears>> RunAsync(CurrentUser user)
    {
        var allowed = SettingsAccess.Check(user, Permission, SettingOwner.Principal);

        return allowed.IsSuccess ? await Task.Run(store.ReadYears) : Result.Failure<SchoolYears>(allowed.Error!);
    }
}

/// <summary>Step 3: the month the school year starts in, and "Fees start from" (RULE-26, DEC-32).</summary>
public sealed class SaveYearsAction(ISetupStore store, IClock clock) : IAction
{
    public const string WrongMonth = "Choose the month the school year starts in.";
    public const string WrongStart = "Choose the month that fees start from.";

    public static Permission Permission => new(Area.Settings, Verb.Edit);

    /// <summary>Each month of the current school year, up to this month.</summary>
    public static IReadOnlyList<DateOnly> FeeMonths(DateOnly today, int startMonth)
    {
        var first = AcademicYear.For(today, startMonth).Start;
        var months = ((today.Year - first.Year) * 12) + today.Month - first.Month + 1;

        return Enumerable.Range(0, months).Select(first.AddMonths).ToList();
    }

    public async Task<Result> RunAsync(CurrentUser user, SchoolYears years)
    {
        ArgumentNullException.ThrowIfNull(years);
        var allowed = SettingsAccess.Check(user, Permission, SettingOwner.Principal);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        if (years.StartMonth is < 1 or > 12)
        {
            return Result.Failure(new AppError(AppErrorKind.Input, WrongMonth));
        }

        var today = clock.Today;

        return years.FeesFrom is { } from && FeeMonths(today, years.StartMonth).Contains(from)
            ? await Task.Run(() => store.SaveYears(AcademicYear.For(today, years.StartMonth), years, user))
            : Result.Failure(new AppError(AppErrorKind.Input, WrongStart));
    }
}

/// <summary>Step 4: the first principal, who then goes on with setup.</summary>
public sealed class AddFirstPrincipalAction(IUnitOfWorkFactory work) : IAction
{
    public const string AlreadyThere = "This school already has a principal. Log in to go on.";

    public static Permission Permission => new(Area.Users, Verb.Create);

    public async Task<Result> RunAsync(CurrentUser user, string name, string username, string password, string pin)
    {
        var allowed = RolePermissions.Check<AddFirstPrincipalAction>(user);

        if (!allowed.IsSuccess || !UserRules.MayManage(user, Permission, Role.Principal))
        {
            return Result.Failure(allowed.Error ?? UserRules.NotAllowed<bool>().Error!);
        }

        var details = UserRules.Clean(new UserDetails(username, name, Role.Principal, StaffId: null));

        return await Task.Run(() => work.Run(unit =>
        {
            if (unit.Users.List().Any(other => other.Role == Role.Principal))
            {
                return UserRules.Refuse<bool>(AppErrorKind.Rule, AlreadyThere);
            }

            if (UserRules.Problem(unit, details, old: null) is { } problem)
            {
                return Result.Failure<bool>(problem);
            }

            if (LoginService.SecretProblem(password, pin) is { } secret)
            {
                return UserRules.Refuse<bool>(AppErrorKind.Input, secret);
            }

            var id = unit.Users.Add(
                new NewUser(
                    details.Username, details.DisplayName, Role.Principal, PasswordHasher.Hash(password),
                    PasswordHasher.Hash(pin), MustChangePassword: false),
                user.Id);
            unit.History.Add(user, new HistoryEntry("ADD", "app_user", id, NewValues: UserRules.History(details)));
            unit.History.Add(user, Setup.Record(SetupStep.Principal));
            unit.Commit();
            return Result.Success(true);
        }));
    }
}

/// <summary>
/// The two codes of RULE-41, kept only until step 5 ends. They cannot reach a log by accident.
/// </summary>
public sealed class SafetyCodes
{
    public SafetyCodes(string recoveryKey, string resetCode, DateTimeOffset madeAt)
    {
        RecoveryKey = recoveryKey;
        ResetCode = resetCode;
        MadeAt = madeAt;
    }

    public string RecoveryKey { get; }

    public string ResetCode { get; }

    public DateTimeOffset MadeAt { get; }

    /// <summary>The principal's username, printed on the sheet. Not secret, but the principal may forget it.</summary>
    public string Username { get; init; } = string.Empty;

    /// <summary>True once the sheet was printed, or saved as a PDF.</summary>
    public bool IsOnPaper { get; internal set; }

    public override string ToString() => string.Empty;
}

/// <summary>Puts the two codes on paper. It never logs them.</summary>
public interface IRecoverySheet
{
    IReadOnlyList<string> Printers();

    /// <summary>Slow, so it is not called on the screen's thread.</summary>
    TestPrint Print(string school, SafetyCodes codes, string printer);

    Result SavePdf(string school, SafetyCodes codes, string path);
}

/// <summary>Where step 5 saves.</summary>
public interface ISafetyStore
{
    /// <summary>
    /// Saves the protected key copies, the reset code's hash and the backup folder, with step 5 as
    /// done. All of it, or nothing.
    /// </summary>
    Result SaveSafety(string backupPassword, string recoveryKey, string resetCodeHash, string folder, CurrentUser user);
}

/// <summary>Step 5: the backup password, the backup folder and the sheet with the two codes.</summary>
public sealed class SaveSafetyAction(ISafetyStore store, IRecoveryKeys keys, IRecoverySheet sheet, IClock clock) : IAction
{
    public const string ShortPassword = "The backup password needs at least 8 characters.";
    public const string NoFolder = "Choose a folder for the backups.";
    public const string NotOnPaper = "Print the sheet, or save it as a PDF, first.";

    public static Permission Permission => new(Area.RestoreAndRecoveryKey, Verb.Create);

    /// <summary>What is wrong with the first part of the step, or null.</summary>
    public static AppError? Problem(string? backupPassword, string? folder)
    {
        var message = backupPassword is not { Length: >= LoginService.MinPasswordLength } ? ShortPassword
            : !Path.IsPathFullyQualified(folder ?? string.Empty) ? NoFolder
            : null;

        return message is null ? null : new AppError(AppErrorKind.Input, message);
    }

    /// <summary>New codes. Nothing is saved.</summary>
    public Result<SafetyCodes> Make(CurrentUser user, string username = "")
    {
        var allowed = RolePermissions.Check<SaveSafetyAction>(user);

        return allowed.IsSuccess
            ? Result.Success(new SafetyCodes(keys.NewKey(), RecoveryCodeService.NewCode(), clock.UtcNow) { Username = username })
            : Result.Failure<SafetyCodes>(allowed.Error!);
    }

    public async Task<TestPrint> PrintAsync(string school, SafetyCodes codes, string printer)
    {
        ArgumentNullException.ThrowIfNull(codes);
        var printed = await Task.Run(() => sheet.Print(school, codes, printer));
        codes.IsOnPaper |= printed.Printed;
        return printed;
    }

    public async Task<Result> SavePdfAsync(string school, SafetyCodes codes, string path)
    {
        ArgumentNullException.ThrowIfNull(codes);
        var saved = await Task.Run(() => sheet.SavePdf(school, codes, path));
        codes.IsOnPaper |= saved.IsSuccess;
        return saved;
    }

    /// <param name="typed">The last 6 characters of the Recovery Key, as read from the paper.</param>
    public async Task<Result> SaveAsync(CurrentUser user, SafetyCodes codes, string typed, string backupPassword, string folder)
    {
        ArgumentNullException.ThrowIfNull(codes);
        var allowed = RolePermissions.Check<SaveSafetyAction>(user);
        var problem = allowed.Error ?? Problem(backupPassword, folder);

        if (problem is null && !codes.IsOnPaper)
        {
            problem = new AppError(AppErrorKind.Rule, NotOnPaper);
        }

        if (problem is null && !NewRecoveryKeyAction.IsTypedBack(typed, codes.RecoveryKey))
        {
            problem = new AppError(AppErrorKind.Input, NewRecoveryKeyAction.NotTheSame);
        }

        return problem is null
            ? await Task.Run(() => store.SaveSafety(
                backupPassword, codes.RecoveryKey, RecoveryCodeService.HashOf(codes.ResetCode), folder, user))
            : Result.Failure(problem);
    }
}

/// <summary>Step 6: how many sections each class has.</summary>
public static class SetupSections
{
    /// <summary>One letter for each section.</summary>
    public const int Most = 26;

    /// <summary>The sections to add, named by the next free letters. Sections already there stay.</summary>
    public static IReadOnlyList<SectionRow> ToAdd(long classId, IEnumerable<SectionRow> saved, int wanted)
    {
        ArgumentNullException.ThrowIfNull(saved);
        var there = saved.Where(section => section.ClassId == classId).ToList();
        var names = there.Select(section => section.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        return Enumerable.Range('A', Most)
            .Select(letter => ((char)letter).ToString())
            .Where(name => !names.Contains(name))
            .Take(Math.Max(0, wanted - there.Count))
            .Select(name => new SectionRow(classId, StreamId: null, name))
            .ToList();
    }
}

/// <summary>Marks one of the steps 6 to 9 as done or skipped. Their own actions have saved the rest.</summary>
public sealed class RecordStepAction(IUnitOfWorkFactory work) : IAction
{
    public static Permission Permission => new(Area.Settings, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, SetupStep step, bool skipped)
    {
        var allowed = SettingsAccess.Check(user, Permission, SettingOwner.Principal);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        if (step != SetupStep.School && !SetupProgress.MaySkip(step) || (skipped && !SetupProgress.MaySkip(step)))
        {
            throw new ArgumentOutOfRangeException(nameof(step), "This step is recorded by its own action.");
        }

        return await Task.Run(() => work.Run(unit =>
        {
            unit.History.Add(user, Setup.Record(step, skipped));
            unit.Commit();
            return Result.Success(true);
        }));
    }
}

/// <summary>Step 10.</summary>
public sealed class FinishSetupAction(ISetupStore store) : IAction
{
    public const string NotYet = "Finish the earlier steps first.";

    public static Permission Permission => new(Area.Settings, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user)
    {
        var allowed = SettingsAccess.Check(user, Permission, SettingOwner.Principal);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        return await Task.Run(() =>
        {
            var read = store.ReadProgress();

            return !read.IsSuccess ? Result.Failure(read.Error!)
                : read.Value.Next is null ? Result.Success()
                : read.Value.Next == SetupStep.Finish ? store.Finish(user)
                : Result.Failure(new AppError(AppErrorKind.Rule, NotYet));
        });
    }
}
