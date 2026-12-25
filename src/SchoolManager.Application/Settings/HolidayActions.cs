using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.SchoolSettings;

public enum HolidayFor
{
    Both,
    Students,
    Staff,
}

/// <summary>One holiday, as a range of dates (TBL-42).</summary>
public sealed record Holiday(long Id, string Name, DateOnly From, DateOnly To, HolidayFor AppliesTo, long Version);

public sealed record NewHoliday(string Name, DateOnly From, DateOnly To, HolidayFor AppliesTo);

public interface IHolidayStore
{
    /// <summary>The newest first.</summary>
    Result<IReadOnlyList<Holiday>> Read();

    /// <param name="marksConfirmed">
    /// False refuses with <see cref="AddHolidayAction.MarksThere"/> if attendance is already marked
    /// on one of the days (RULE-32). The marks are always kept.
    /// </param>
    Result Add(NewHoliday holiday, bool marksConfirmed, CurrentUser user);

    Result Remove(long id, long version, CurrentUser user);
}

/// <summary>Holidays count as marked A: the principal or an admin (DEC-49).</summary>
public sealed class ReadHolidaysAction(IHolidayStore store) : IAction
{
    public static Permission Permission => new(Area.Settings, Verb.View);

    public async Task<Result<IReadOnlyList<Holiday>>> RunAsync(CurrentUser user)
    {
        var allowed = SettingsAccess.Check(user, Permission, SettingOwner.PrincipalOrAdmin);

        return allowed.IsSuccess
            ? await Task.Run(store.Read)
            : Result.Failure<IReadOnlyList<Holiday>>(allowed.Error!);
    }
}

public sealed class AddHolidayAction(IHolidayStore store) : IAction
{
    public const string MarksThere =
        "Attendance is already marked on some of these days. The marks are kept, but they are not counted.";

    public static Permission Permission => new(Area.Settings, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, NewHoliday holiday, bool marksConfirmed)
    {
        ArgumentNullException.ThrowIfNull(holiday);
        var allowed = SettingsAccess.Check(user, Permission, SettingOwner.PrincipalOrAdmin);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        var name = TextCleaner.Clean(holiday.Name);

        if (name.Length == 0)
        {
            return Result.Failure(new AppError(AppErrorKind.Input, "Enter the holiday's name."));
        }

        if (holiday.To < holiday.From)
        {
            return Result.Failure(new AppError(AppErrorKind.Input, "The last day cannot be before the first day."));
        }

        return await Task.Run(() => store.Add(holiday with { Name = name }, marksConfirmed, user));
    }
}

public sealed class RemoveHolidayAction(IHolidayStore store) : IAction
{
    public static Permission Permission => new(Area.Settings, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, long id, long version)
    {
        var allowed = SettingsAccess.Check(user, Permission, SettingOwner.PrincipalOrAdmin);

        return allowed.IsSuccess ? await Task.Run(() => store.Remove(id, version, user)) : allowed;
    }
}
