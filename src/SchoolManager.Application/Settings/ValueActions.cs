using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;

namespace SchoolManager.Application.SchoolSettings;

// The settings of the Security, Calendar and Printing sections that are kept in app_setting (TBL-03).

public sealed record SecuritySettings(int AutoLockMinutes, bool TeacherLogins, int AttendanceEditDays);

public sealed class ReadSecurityAction(IUnitOfWorkFactory work) : IAction
{
    public static Permission Permission => new(Area.Settings, Verb.View);

    public async Task<Result<SecuritySettings>> RunAsync(CurrentUser user)
    {
        var allowed = SettingsAccess.Check(user, Permission, SettingOwner.Principal);

        return allowed.IsSuccess
            ? await Task.Run(() => work.Run(unit => Result.Success(new SecuritySettings(
                unit.Settings.Get(Settings.AutoLockMinutes),
                unit.Settings.Get(Settings.TeacherLogins),
                unit.Settings.Get(Settings.AttendanceEditDays)))))
            : Result.Failure<SecuritySettings>(allowed.Error!);
    }
}

public sealed class SaveSecurityAction(IUnitOfWorkFactory work) : IAction
{
    public static Permission Permission => new(Area.Settings, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, SecuritySettings values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var allowed = SettingsAccess.Check(user, Permission, SettingOwner.Principal);

        return allowed.IsSuccess
            ? await Task.Run(() => SettingChange.Run(work, change =>
            {
                change.Change(Settings.AutoLockMinutes, values.AutoLockMinutes, "Auto lock minutes must be from 1 to 60.");
                change.Change(Settings.TeacherLogins, values.TeacherLogins, "Choose whether teachers can log in.");
                change.Change(Settings.AttendanceEditDays, values.AttendanceEditDays, "The number of days cannot be below 0.");
            }, user))
            : allowed;
    }
}

public sealed class ReadWeeklyOffAction(IUnitOfWorkFactory work) : IAction
{
    public static Permission Permission => new(Area.Settings, Verb.View);

    public async Task<Result<IReadOnlyList<int>>> RunAsync(CurrentUser user)
    {
        var allowed = SettingsAccess.Check(user, Permission, Settings.WeeklyOffDays.Owner);

        return allowed.IsSuccess
            ? await Task.Run(() => work.Run(unit => Result.Success(unit.Settings.Get(Settings.WeeklyOffDays))))
            : Result.Failure<IReadOnlyList<int>>(allowed.Error!);
    }
}

public sealed class SaveWeeklyOffAction(IUnitOfWorkFactory work, IClock? clock = null) : IAction
{
    public static Permission Permission => new(Area.Settings, Verb.Edit);

    /// <param name="days">1 is Monday, 7 is Sunday.</param>
    public async Task<Result> RunAsync(CurrentUser user, IReadOnlyList<int> days)
    {
        ArgumentNullException.ThrowIfNull(days);
        var allowed = SettingsAccess.Check(user, Permission, Settings.WeeklyOffDays.Owner);
        IReadOnlyList<int> ordered = days.Order().ToList();

        return allowed.IsSuccess
            ? await Task.Run(() => SettingChange.Run(
                work,
                change => change.Change(Settings.WeeklyOffDays, ordered, "Tick at least one weekly day off."),
                user,
                changed =>
                {
                    // Staff days that follow the school's weekly days off are worked out again, never a final day or a hand mark.
                    var open = changed.Attendance.StaffDays(DateOnly.MinValue, DateOnly.MaxValue).Where(day => !day.IsFinal).ToList();

                    if (open.Count > 0)
                    {
                        WorkOutDaysAction.Refresh(changed, user, clock ?? new SystemClock(), open.Min(day => day.Day), open.Max(day => day.Day));
                    }
                }))
            : allowed;
    }
}

internal static class SettingChange
{
    /// <summary>Saves every value or none, with a history row for each one that differs.</summary>
    public static Result Run(IUnitOfWorkFactory work, Action<Recorder> write, CurrentUser user, Action<IUnitOfWork>? after = null) =>
        work.Run(unit =>
        {
            var recorder = new Recorder(unit, user);
            write(recorder);

            if (recorder.Refused is { } error)
            {
                return Result.Failure<bool>(error);
            }

            if (recorder.Changed)
            {
                after?.Invoke(unit);
            }

            unit.Commit();
            return Result.Success(true);
        });

    public sealed class Recorder(IUnitOfWork unit, CurrentUser user)
    {
        public AppError? Refused { get; private set; }

        /// <summary>True once a value was saved that differs from before.</summary>
        public bool Changed { get; private set; }

        public void Change<T>(Setting<T> setting, T value, string refusal)
        {
            if (Refused is not null)
            {
                return;
            }

            if (!setting.TryRead(setting.Write(value), out _))
            {
                Refused = new AppError(AppErrorKind.Input, refusal);
                return;
            }

            var before = setting.Write(unit.Settings.Get(setting));

            if (before == setting.Write(value))
            {
                return;
            }

            var saved = unit.Settings.Set(setting, value, user);

            if (!saved.IsSuccess)
            {
                Refused = saved.Error;
                return;
            }

            Changed = true;
            unit.History.Add(user, new HistoryEntry(
                "EDIT", "app_setting",
                OldValues: new { setting = setting.Key, value = before },
                NewValues: new { setting = setting.Key, value = setting.Write(value) }));
        }
    }
}
