using SchoolManager.Application.Common;

namespace SchoolManager.Application.Backup;

public enum StartState
{
    Ready,

    /// <summary>No file was touched.</summary>
    AnotherCopyRunning,

    /// <summary>A cut-off restore could not be undone. The app shows the message and closes.</summary>
    RestoreNotPutBack,

    /// <summary>The data could not be opened or checked, so it is not opened for editing.</summary>
    DataProblem,
}

/// <param name="Message">What to show the user, if there is anything to say.</param>
/// <param name="RestoreUndone">True once, at the start that put the earlier data back.</param>
/// <param name="ClockLooksWrong">True if fee collection has to wait (RULE-23).</param>
/// <param name="Backups">Null unless the data is ready.</param>
public sealed record StartReport(
    StartState State, string? Message, bool RestoreUndone, bool ClockLooksWrong, BackupStatus? Backups);

/// <summary>
/// The checks at every start, in the order of ARCHITECTURE.md section 6 (DEC-36): another copy,
/// an unfinished restore, then the data and its quick check.
/// </summary>
public sealed class StartupCheck(IDailyData data, IClock clock)
{
    public const string AnotherCopy =
        "School Manager is already open for another Windows user on this PC. Close it there first.";

    public const string Undone =
        "The last restore did not finish, so your earlier data was put back. You can try the restore again.";

    public const string ClockWrong = "This PC's date looks wrong. Please check it before continuing.";

    /// <param name="anotherCopyRunning">Asked first. If it says yes, nothing else is done.</param>
    public StartReport Run(Func<bool> anotherCopyRunning)
    {
        ArgumentNullException.ThrowIfNull(anotherCopyRunning);

        if (anotherCopyRunning())
        {
            return new StartReport(StartState.AnotherCopyRunning, AnotherCopy, false, false, null);
        }

        var undone = data.UndoUnfinishedRestore();

        if (!undone.IsSuccess)
        {
            return new StartReport(StartState.RestoreNotPutBack, undone.Error!.Message, false, false, null);
        }

        var check = data.QuickCheck();
        var facts = check.IsSuccess ? data.Read() : null;

        if (facts is not { IsSuccess: true })
        {
            return new StartReport(StartState.DataProblem, (check.Error ?? facts!.Error)!.Message, undone.Value, false, null);
        }

        var now = clock.UtcNow;
        // Saved times are whole seconds, so a record saved this very second is not "later".
        var wrong = facts.Value.LastRecordAt > now;
        var message = (undone.Value, wrong) switch
        {
            (true, true) => $"{Undone} {ClockWrong}",
            (true, false) => Undone,
            (false, true) => ClockWrong,
            _ => null,
        };

        return new StartReport(
            StartState.Ready, message, undone.Value, wrong, BackupSchedule.Status(facts.Value, now));
    }

    /// <summary>The weekly full check. Run it in the background once the data is ready.</summary>
    public Task<Result<bool>> RunWeeklyCheckAsync() => Task.Run(() => data.FullCheckIfDue(clock.UtcNow));
}
