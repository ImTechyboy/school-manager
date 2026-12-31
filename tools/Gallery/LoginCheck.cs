using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Screens.UI01_Login;
using SchoolManager.Desktop.Screens.UI02_Lock;
using SchoolManager.Desktop.Screens.UI04_Forgot;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;

namespace SchoolManager.Gallery;

/// <summary>The checks of TASK-017: login, first login, unlock, forgot password and the lock.</summary>
internal static class LoginCheck
{
    private const string Right = "test-password-1";
    private const string Pin = "1234";

    public static IEnumerable<string> Run(ThemeService themes, string folder)
    {
        var problems = new List<string>();

        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            themes.Apply(theme);
            problems.AddRange(Cards(theme, folder));
        }

        themes.Apply(AppTheme.Light);
        problems.AddRange(Flow());
        problems.AddRange(PracticeTakesAWhile());
        problems.AddRange(ToldOfReset());
        problems.AddRange(WrongCode());
        problems.AddRange(PrintFails());
        problems.AddRange(SheetAfterReset());
        problems.AddRange(AfterSleep(themes));
        problems.AddRange(Lock(themes, folder));
        return problems;
    }

    // Each card at the smallest size of the app, with nothing cut off.
    private static IEnumerable<string> Cards(AppTheme theme, string folder)
    {
        var school = new FakeSchool();
        var login = new LoginService(school, school);
        var codes = new RecoveryCodeService(school, school);
        var session = new Session(new CurrentUser(2, "Test principal", Role.Principal), "principal", true);
        var forgot = EntryWindow.ForLogin(login, codes, (_, _, _) => true);
        var choose = EntryWindow.ForLogin(login, codes, (_, _, _) => true);
        var unlock = EntryWindow.ForUnlock(new UnlockData(new FakeSteps()), "This data could not be unlocked.");
        var cards = new (string Name, EntryWindow Window, Action? Change)[]
        {
            ("login", EntryWindow.ForLogin(login, codes, (_, _, _) => true, openPractice: () => Task.FromResult(Result.Success())), null),
            ("practice-login", EntryWindow.ForLogin(login, codes, (_, _, _) => true, practice: true), null),
            ("first-login", choose, () => ((ContentControl)choose.FindName("Card")).Content = new ChooseSecretsView(login, session)),
            ("unlock", unlock, null),
            ("forgot", forgot, () => ((ContentControl)forgot.FindName("Card")).Content = new ForgotView(codes, "principal", _ => true)),
        };

        foreach (var (name, window, change) in cards)
        {
            Show(window);
            change?.Invoke();
            var root = (FrameworkElement)window.Content;
            window.UpdateLayout();
            ShellCheck.Pump();
            GalleryCheck.Save(root, 1, Path.Combine(folder, $"login-{name}-{theme}.png"));

            foreach (var problem in GalleryCheck.Cut(root))
            {
                yield return $"{theme} {name}: {problem}";
            }

            window.Close();
        }
    }

    // BUG-223 and BUG-227: the login says what it is doing, and keeps the keyboard if it fails.
    private static IEnumerable<string> PracticeTakesAWhile()
    {
        var school = new FakeSchool();
        var login = new LoginService(school, school);
        var opening = new TaskCompletionSource<Result>();
        var window = EntryWindow.ForLogin(
            login, new RecoveryCodeService(school, school), (_, _, _) => true, openPractice: () => opening.Task);
        Show(window);
        var button = FeeSetupCheck.Named<Button>((FrameworkElement)window.Content, "TryPractice");
        button.Focus();
        ShellCheck.Click(button);
        ShellCheck.Pump();

        if (!Says(window, PracticeMode.GettingReady))
        {
            yield return "The login does not say that the practice school is being made";
        }

        opening.SetResult(Result.Failure(new AppError(AppErrorKind.Outside, "The disk is full.")));
        ShellCheck.Pump();

        if (Says(window, PracticeMode.GettingReady) || !window.IsVisible || window.PracticeAsked
            || FocusManager.GetFocusedElement(window) != button)
        {
            yield return "After Practice mode could not be opened, the login is not as before with the keyboard on the button";
        }

        window.Close();
    }

    internal static bool Says(Window window, string words) => GalleryCheck.Elements((FrameworkElement)window.Content)
        .OfType<TextBlock>().Any(text => text.IsVisible && text.Text == words);

    private static IEnumerable<string> Flow()
    {
        var school = new FakeSchool();
        var login = new LoginService(school, school);
        var window = EntryWindow.ForLogin(login, new RecoveryCodeService(school, school), (_, _, _) => true);
        Show(window);
        var view = (LoginView)window.View!;
        Box(view, "Username").Text = "principal";
        Secret(view, "Password").Type("not the password");
        Wait(view.LogInAsync());

        if (Message(view) != "Username or password is wrong.")
        {
            yield return $"A wrong password says \"{Message(view)}\"";
        }

        Secret(view, "Password").Type(Right);
        Wait(view.LogInAsync());

        if (window.Session is null || window.IsVisible)
        {
            yield return "The right password does not log in";
        }
    }

    // DEC-33: a principal whose password was reset is told before anything else.
    private static IEnumerable<string> ToldOfReset()
    {
        var school = new FakeSchool { Resets = [new PasswordReset("Test admin", DateTimeOffset.UtcNow)] };
        var window = EntryWindow.ForLogin(
            new LoginService(school, school), new RecoveryCodeService(school, school), (_, _, _) => true);
        Show(window);
        var view = (LoginView)window.View!;
        Box(view, "Username").Text = "principal";
        Secret(view, "Password").Type(Right);
        Wait(view.LogInAsync());
        window.UpdateLayout();

        if (window.Session is not null || window.View is not NoticeView told)
        {
            yield return "A principal is not told that their password was reset";
            window.Close();
            yield break;
        }

        if (!GalleryCheck.Elements(told).OfType<TextBlock>().Any(text =>
            text.Text.StartsWith("Test admin reset your password on ", StringComparison.Ordinal)))
        {
            yield return "The message about the reset does not say who did it";
        }

        foreach (var problem in GalleryCheck.Cut((FrameworkElement)window.Content))
        {
            yield return $"told of a reset: {problem}";
        }

        ShellCheck.Click(told.GoOnButton);
        ShellCheck.Pump();

        if (window.Session is null)
        {
            yield return "Continue after the message does not go on";
        }
    }

    // DEC-48: after a refused code the keyboard is in the code box again.
    private static IEnumerable<string> WrongCode()
    {
        var school = new FakeSchool();
        var window = EntryWindow.ForLogin(
            new LoginService(school, school), new RecoveryCodeService(school, school), (_, _, _) => true);
        Show(window);
        var view = new ForgotView(new RecoveryCodeService(school, school), "principal", _ => true);
        ((ContentControl)window.FindName("Card")).Content = view;
        window.UpdateLayout();
        ShellCheck.Pump();
        Box(view, "Code").Text = "not a code";
        Secret(view, "Password").Type("a new password");
        Wait(view.ChangeAsync());

        if (Message(view) != RecoveryCodeService.WrongCode
            || !ReferenceEquals(System.Windows.Input.FocusManager.GetFocusedElement(window), Box(view, "Code")))
        {
            yield return $"A wrong reset code says \"{Message(view)}\", or leaves the keyboard nowhere";
        }

        window.Close();
    }

    // BUG-127: whatever goes wrong while printing, the new code stays on the screen.
    private static IEnumerable<string> PrintFails()
    {
        var school = new FakeSchool();
        var codes = new RecoveryCodeService(school, school);
        var view = new ForgotView(codes, "principal", _ => throw new ArgumentException("no printer"));
        ((TextBlock)view.FindName("NewCode")).Text = "AAAA-BBBB";
        ((Button)view.FindName("Print")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        if (!Message(view).StartsWith("The page could not be printed.", StringComparison.Ordinal)
            || ((TextBlock)view.FindName("NewCode")).Text != "AAAA-BBBB")
        {
            yield return "A print error does not keep the new code on the screen";
        }
    }

    // BUG-233: the sheet after a reset names the principal who reset, as typed on the forgotten password page.
    private static IEnumerable<string> SheetAfterReset()
    {
        const string Code = "AAAA-BBBB-CCCC";
        var school = new FakeSchool { ResetHash = RecoveryCodeService.HashOf(Code) };
        var printed = new List<(string School, string User, string Code)>();
        var window = EntryWindow.ForLogin(
            new LoginService(school, school), new RecoveryCodeService(school, school),
            (name, user, code) =>
            {
                printed.Add((name, user, code));
                return true;
            });
        Show(window);

        // The wrong name is typed on the login, and put right on the next page.
        Box((LoginView)window.View!, "Username").Text = "someone else";
        ShellCheck.Click(FeeSetupCheck.Named<Button>((LoginView)window.View!, "Forgot"));
        ShellCheck.Pump();

        if (((ContentControl)window.FindName("Card")).Content is not ForgotView view)
        {
            yield return "Forgot password does not open the page for it";
            window.Close();
            yield break;
        }

        Box(view, "Username").Text = " principal ";
        Box(view, "Code").Text = Code;
        Secret(view, "Password").Type("a new password");
        Wait(view.ChangeAsync());
        var next = ((TextBlock)view.FindName("NewCode")).Text;
        ((Button)view.FindName("Print")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        if (next.Length == 0 || printed.Count != 1)
        {
            yield return $"After a reset, the sheet was sent {printed.Count} times, with the new code \"{next}\"";
        }
        else if (printed[0] != ("Test School (made up)", "principal", next))
        {
            yield return $"The sheet after a reset has the school \"{printed[0].School}\", the username \"{printed[0].User}\" "
                + "and a code that is not the new one";
        }

        window.Close();
    }

    // BUG-119: after sleep the first key locks the screen. BUG-121: Ctrl+L locks too.
    private static IEnumerable<string> AfterSleep(ThemeService themes)
    {
        var school = new FakeSchool();
        var session = new SessionLock(new LoginService(school, school));
        session.Start(new Session(new CurrentUser(2, "Test principal", Role.Principal), "principal", false));
        var shell = ShellCheck.Open(themes, Role.Principal, 1093, 566);
        var now = 0L;

        using (var screen = new ScreenLock(shell, session, () => 10, () => now))
        {
            now = 120 * 60_000;
            InputManager.Current.ProcessInput(new KeyEventArgs(
                Keyboard.PrimaryDevice, PresentationSource.FromVisual(shell)!, 0, Key.A)
            {
                RoutedEvent = Keyboard.PreviewKeyDownEvent,
            });
            ShellCheck.Pump();

            if (screen.Window is null)
            {
                yield return "A key pressed after sleep does not lock the screen";
            }

            screen.Open();
            shell.Shortcut(Key.L, ModifierKeys.Control);
            ShellCheck.Pump();

            if (screen.Window is null)
            {
                yield return "Ctrl+L does not lock";
            }
        }

        // BUG-123: the login and lock windows fit a small screen at 125%.
        if (ScreenFit.SizeFor(new Size(1093, 566), new Size(1080, 640)) != new Size(1080, 566))
        {
            yield return "A small window is larger than a small screen";
        }

        shell.Close();
    }

    private static IEnumerable<string> Lock(ThemeService themes, string folder)
    {
        var school = new FakeSchool();
        var login = new LoginService(school, school);
        var session = new SessionLock(login);
        session.Start(new Session(new CurrentUser(2, "Test principal", Role.Principal), "principal", false));
        var shell = ShellCheck.Open(themes, Role.Principal, 1093, 566);
        var work = new Window { Owner = shell, Width = 200, Height = 100, Left = -20000, Top = -20000, ShowInTaskbar = false };
        work.Show();
        var now = 0L;
        using var screen = new ScreenLock(shell, session, () => 10, () => now);

        now = 9 * 60_000;
        screen.Check();

        if (screen.Window is not null)
        {
            yield return "The screen locked before its time";
        }

        now = 10 * 60_000;
        screen.Check();
        ShellCheck.Pump();

        if (screen.Window is not { } locked)
        {
            yield return "The screen did not lock after the lock time";
            yield break;
        }

        if (Visible(shell) || Visible(work))
        {
            yield return "A window of the app still shows behind the lock";
        }

        locked.UpdateLayout();
        var root = (FrameworkElement)locked.Content;
        GalleryCheck.Save(root, 1, Path.Combine(folder, "lock.png"));

        foreach (var problem in GalleryCheck.Cut(root))
        {
            yield return $"lock: {problem}";
        }

        locked.Close();

        if (!locked.IsVisible)
        {
            yield return "The lock screen can be closed";
        }

        ((SecretField)locked.FindName("Pin")).Type("0000");
        Wait(locked.UnlockAsync());
        var message = ((Desktop.Common.MessageBar)locked.FindName("Problem")).Text;

        if (message != "Wrong PIN. 4 tries left." || Visible(shell))
        {
            yield return $"A wrong PIN says \"{message}\"";
        }

        ((SecretField)locked.FindName("Pin")).Type(Pin);
        Wait(locked.UnlockAsync());

        if (screen.Window is not null || !Visible(shell) || !Visible(work) || !work.IsVisible)
        {
            yield return "The right PIN does not bring the work back";
        }

        work.Close();
        shell.Close();
    }

    internal static void Show(Window window)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -20000;
        window.Top = -20000;
        window.ShowInTaskbar = false;
        var content = (FrameworkElement)window.Content;
        content.Width = 1080;
        content.Height = 560;
        GalleryCheck.Whole(window);
        window.Show();
        window.UpdateLayout();
        ShellCheck.Pump();
    }

    private static void Wait(Task work)
    {
        for (var tries = 0; tries < 1000 && !work.IsCompleted; tries++)
        {
            Thread.Sleep(10);
            ShellCheck.Pump();
        }

        work.GetAwaiter().GetResult();
        ShellCheck.Pump();
    }

    private static TextBox Box(FrameworkElement view, string name) => (TextBox)view.FindName(name);

    private static SecretField Secret(FrameworkElement view, string name) => (SecretField)view.FindName(name);

    private static string Message(FrameworkElement view) => ((Desktop.Common.MessageBar)view.FindName("Problem")).Text;

    private static bool Visible(Window window) => IsWindowVisible(new WindowInteropHelper(window).Handle);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr window);

    private sealed class FakeSteps : IUnlockSteps
    {
        public SecretCheck Try(string answer) => SecretCheck.Wrong;

        public (OpenCheck Result, string? Message) Open() => (OpenCheck.Opens, null);

        public Result SaveForThisUser() => Result.Success();
    }

    // One user in memory. It stands in for the data, which the Gallery does not use.
    private sealed class FakeSchool : IUnitOfWorkFactory, IUnitOfWork, IUsers, IHistory, ISettings, IClock
    {
        public SchoolManager.Application.Payroll.ISalaries Salaries => throw new NotSupportedException();

        private UserAccount _user = new(
            2, "principal", "Test principal", Role.Principal, PasswordHasher.Hash(Right), PasswordHasher.Hash(LoginCheck.Pin),
            false, 0, 0, null, true);

        public IHistory History => this;

        public INumberSeries Numbers => throw new NotSupportedException();

        public ISettings Settings => this;

        public IUsers Users => this;

        SchoolManager.Application.Payroll.IStaff SchoolManager.Application.Common.IUnitOfWork.Staff => throw new NotSupportedException();

        SchoolManager.Application.Attendance.IAttendanceSetup SchoolManager.Application.Common.IUnitOfWork.Attendance => throw new NotSupportedException();

        public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;

        public DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

        public Result<T> Run<T>(Func<IUnitOfWork, Result<T>> work) => work(this);

        public void Commit()
        {
        }

        public void Dispose()
        {
        }

        public UserAccount? Find(string username) => username == _user.Username ? _user : null;

        public UserAccount? Get(long id) => id == _user.Id ? _user : null;

        public IReadOnlyList<UserRow> List() => [];

        public IReadOnlyList<StaffChoice> Staff() => [];

        public long Add(NewUser user, long by) => throw new NotSupportedException();

        public void Change(long id, long version, UserDetails details, long by, DateTimeOffset at) =>
            throw new NotSupportedException();

        public void SetActive(long id, long version, bool active, long by, DateTimeOffset at) => throw new NotSupportedException();

        public IReadOnlyList<PasswordReset> Resets { get; init; } = [];

        public IReadOnlyList<PasswordReset> ResetsToTell(long id) => Resets;

        public void SetTries(long id, int failedPasswords, int failedPins, DateTimeOffset? waitUntil) =>
            _user = _user with { FailedPasswords = failedPasswords, FailedPins = failedPins, WaitUntil = waitUntil };

        public void LoggedIn(long id, DateTimeOffset at)
        {
        }

        public string? SchoolName() => "Test School (made up)";

        public string? PrincipalUsername() => "principal";

        public bool LastLoginWasDark() => false;

        public void SetSecrets(
            long id, string passwordHash, string? pinHash, bool mustChangePassword, long by, DateTimeOffset at) =>
            _user = _user with { PasswordHash = passwordHash, PinHash = pinHash, MustChangePassword = mustChangePassword };

        public string? ResetHash { get; init; }

        public string? ResetCodeHash() => ResetHash;

        public void UseResetCode(string newHash, DateTimeOffset at)
        {
        }

        public void ReplaceResetCode(string hash, DateTimeOffset at)
        {
        }

        public void AddResetCode(string hash, DateTimeOffset at)
        {
        }

        public long Add(CurrentUser user, HistoryEntry entry) => 1;

        public T Get<T>(Setting<T> setting) => setting.TryRead("10", out var value) ? value : default!;

        public Result Set<T>(Setting<T> setting, T value, CurrentUser user) => Result.Success();
    }
}
