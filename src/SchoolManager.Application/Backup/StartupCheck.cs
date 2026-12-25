using SchoolManager.Application.Common;

namespace SchoolManager.Application.Backup;

public enum StartState
{
    Ready,

    /// <summary>No file was touched.</summary>
    AnotherCopyRunning,

    /// <summary>A cut-off restore could not be undone. The app shows the message and closes.</summary>
    RestoreNotPutBack,

    /// <summary>The data file or its folder is not there. A restore may be offered (DEC-36).</summary>
    DataMissing,

    /// <summary>The data is damaged, so it is not opened for editing. A restore may be offered.</summary>
    DataDamaged,

    /// <summary>
    /// The data cannot be unlocked: the saved key or the data itself is wrong. A restore comes only
    /// after the backup password or Recovery Key has been asked for (DEC-41, TASK-017).
    /// </summary>
    DataNotUnlocked,

    /// <summary>
    /// Anything else, such as busy or read-only data. It is not opened for editing, and a restore is
    /// never offered.
    /// </summary>
    DataProblem,
}

/// <param name="Message">What to show the user, if there is anything to say.</param>
/// <param name="RestoreUndone">True once, at the start that put the earlier data back.</param>
/// <param name="ClockLooksWrong">True if fee collection has to wait (RULE-23).</param>
/// <param name="Backups">Null unless the data is ready.</param>
/// <param name="Code">The SQLite error number behind a problem, for the log. It is never shown.</param>
public sealed record StartReport(
    StartState State, string? Message, bool RestoreUndone, bool ClockLooksWrong, BackupStatus? Backups,
    int? Code = null)
{
    public bool MayOfferRestore => State is StartState.DataMissing or StartState.DataDamaged;
}

/// <summary>
/// The checks at every start, in the order of ARCHITECTURE.md section 6 (DEC-36): another copy,
/// an unfinished restore, then the data, its quick check and its upgrade after an update.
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
            // Only a failure that says the app must close is a restore that was not put back (BUG-091).
            var state = undone.Error!.MustClose ? StartState.RestoreNotPutBack : StartState.DataProblem;
            return new StartReport(state, undone.Error.Message, false, false, null, undone.Error.Code);
        }

        if (data.IsNewPc())
        {
            return new StartReport(StartState.Ready, undone.Value ? Undone : null, undone.Value, false, null);
        }

        var check = data.QuickCheck();

        // Only sound data is upgraded, and nothing reads it before that.
        if (check.IsSuccess)
        {
            check = data.Upgrade();
        }

        var facts = check.IsSuccess ? data.Read() : null;

        if (facts is not { IsSuccess: true })
        {
            var state = (check as QuickCheckFailure)?.Fault switch
            {
                DataFault.Missing => StartState.DataMissing,
                DataFault.Damaged => StartState.DataDamaged,
                DataFault.NotUnlocked => StartState.DataNotUnlocked,
                _ => StartState.DataProblem,
            };

            var error = (check.Error ?? facts!.Error)!;
            return new StartReport(state, error.Message, undone.Value, false, null, error.Code);
        }

        var now = clock.UtcNow;
        var wrong = IsClockWrong(facts.Value.LastRecordAt, now);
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

    /// <summary>RULE-23. Saving a payment asks this too, so both always agree (DEC-39).</summary>
    // Saved times are whole seconds, so a record saved this very second is not "later".
    public static bool IsClockWrong(DateTimeOffset? lastRecordAt, DateTimeOffset now) => lastRecordAt > now;

    /// <summary>
    /// Looks at the data again: only missing or damaged data may be replaced before login (DEC-36).
    /// </summary>
    public bool MayRestoreBeforeLogin() => data.IsNewPc()
        || data.QuickCheck() is QuickCheckFailure { Fault: DataFault.Missing or DataFault.Damaged };

    /// <summary>The weekly full check. Run it in the background once the data is ready.</summary>
    public Task<Result<bool>> RunWeeklyCheckAsync() => Task.Run(() => data.FullCheckIfDue(clock.UtcNow));
}
