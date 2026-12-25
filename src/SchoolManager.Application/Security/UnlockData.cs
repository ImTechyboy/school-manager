using SchoolManager.Application.Common;

namespace SchoolManager.Application.Security;

public enum SecretCheck
{
    Right,
    Wrong,

    /// <summary>Both shared key copies are missing or damaged, so no answer can be checked.</summary>
    CannotCheck,

    /// <summary>A shared key copy is busy or may not be read. Try again later.</summary>
    CannotRead,
}

public enum OpenCheck
{
    Opens,
    Damaged,
    Problem,
}

/// <summary>What the "Unlock this PC" box needs from the data. It keeps the key between the steps.</summary>
public interface IUnlockSteps
{
    /// <summary>Checks the answer against the shared key copies, as a password and as a Recovery Key.</summary>
    SecretCheck Try(string answer);

    /// <summary>After a right answer: does the data open with that key?</summary>
    (OpenCheck Result, string? Message) Open();

    /// <summary>Saves a new key copy for this Windows user.</summary>
    Result SaveForThisUser();
}

public enum UnlockState
{
    /// <summary>The data opens again. Go on to the login.</summary>
    Unlocked,
    WrongAnswer,

    /// <summary>The answer was right, and the data still does not open. A restore may be offered.</summary>
    DataDamaged,

    /// <summary>No answer can be checked. A restore may be offered, which asks for the backup's own secret.</summary>
    CannotCheck,

    /// <summary>Something else, such as busy data or a key that cannot be saved. No restore is offered.</summary>
    Problem,
}

public sealed record UnlockReport(UnlockState State, string? Message)
{
    public bool MayOfferRestore => State is UnlockState.DataDamaged or UnlockState.CannotCheck;
}

/// <summary>The four cases of DEC-41. UI-01 shows the box, and then offers the restore.</summary>
public sealed class UnlockData(IUnlockSteps steps)
{
    public const string WrongAnswer = "That password or Recovery Key is not right.";
    public const string NotUnlocked = "This data could not be unlocked.";
    public const string KeyNotRead =
        "The saved key could not be read. Close other programs that may be using it, then try again. "
        + "If this keeps happening, ask your computer person to check that you are allowed to open it.";

    private UnlockState? _last;

    public UnlockReport Unlock(string answer)
    {
        var report = Check(answer);
        _last = report.State;
        return report;
    }

    /// <summary>
    /// Looks again, just before a restore, whether the last answer still allows it (DEC-36, DEC-41).
    /// </summary>
    public bool MayStillRestore() => _last switch
    {
        UnlockState.DataDamaged => steps.Open().Result == OpenCheck.Damaged,
        UnlockState.CannotCheck => steps.Try(string.Empty) == SecretCheck.CannotCheck,
        _ => false,
    };

    private UnlockReport Check(string answer)
    {
        switch (steps.Try(answer ?? ""))
        {
            case SecretCheck.Wrong:
                return new UnlockReport(UnlockState.WrongAnswer, WrongAnswer);
            case SecretCheck.CannotCheck:
                return new UnlockReport(UnlockState.CannotCheck, NotUnlocked);
            case SecretCheck.CannotRead:
                return new UnlockReport(UnlockState.Problem, KeyNotRead);
        }

        var (opened, message) = steps.Open();

        if (opened != OpenCheck.Opens)
        {
            return new UnlockReport(
                opened == OpenCheck.Damaged ? UnlockState.DataDamaged : UnlockState.Problem, message);
        }

        var saved = steps.SaveForThisUser();

        return saved.IsSuccess
            ? new UnlockReport(UnlockState.Unlocked, null)
            : new UnlockReport(UnlockState.Problem, saved.Error!.Message);
    }
}
