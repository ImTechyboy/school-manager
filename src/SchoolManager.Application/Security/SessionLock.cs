using SchoolManager.Application.Common;

namespace SchoolManager.Application.Security;

/// <summary>
/// Who is logged in, and whether the screen is locked (UI-02). Nothing of this is saved, so a restart
/// always asks for the full password. The screen keeps its open work behind the lock.
/// </summary>
public sealed class SessionLock(LoginService login)
{
    public Session? Session { get; private set; }

    public bool IsLocked { get; private set; }

    public void Start(Session session)
    {
        ArgumentNullException.ThrowIfNull(session);
        Session = session;
        IsLocked = false;
    }

    /// <summary>True once the mouse and keyboard have been left alone for the school's lock time.</summary>
    public static bool IsDue(TimeSpan idle, int minutes) => idle >= TimeSpan.FromMinutes(minutes);

    public void Lock() => IsLocked = Session is not null;

    public Result UnlockWithPin(string pin)
    {
        var session = Session ?? throw new InvalidOperationException("Nobody is logged in.");
        var checkedPin = login.CheckPin(session.User.Id, pin);
        IsLocked &= !checkedPin.IsSuccess;
        return checkedPin;
    }

    public Result UnlockWithPassword(string password)
    {
        var session = Session ?? throw new InvalidOperationException("Nobody is logged in.");
        var again = login.LogIn(login.UsernameOf(session.User.Id) ?? session.Username, password);

        if (again.IsSuccess)
        {
            Start(again.Value);
        }

        return again;
    }

    /// <summary>"Log in as someone else". The screen warns about unsaved work first.</summary>
    public void End()
    {
        Session = null;
        IsLocked = false;
    }
}
