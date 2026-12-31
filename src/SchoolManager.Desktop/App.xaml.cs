using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using SchoolManager.Domain.Attendance;
using SchoolManager.Application.Certificates;
using SchoolManager.Application.Attendance;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.Exams;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Reports;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Application.Transport;
using SchoolManager.Data.Backup;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Keys;
using SchoolManager.Data.Repositories;
using SchoolManager.Data.SampleSchools;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens;
using SchoolManager.Desktop.Screens.UI01_Login;
using SchoolManager.Desktop.Screens.UI02_Lock;
using SchoolManager.Desktop.Screens.UI03_Setup;
using SchoolManager.Desktop.Screens.UI04_Forgot;
using SchoolManager.Desktop.Screens.UI05_HomeAccountant;
using SchoolManager.Desktop.Screens.UI06_HomePrincipal;
using SchoolManager.Desktop.Screens.UI07_HomeTeacher;
using SchoolManager.Desktop.Screens.UI08_HomeOffice;
using SchoolManager.Desktop.Screens.UI10_Students;
using SchoolManager.Desktop.Screens.UI34_Certificates;
using SchoolManager.Desktop.Screens.UI14_CollectFee;
using SchoolManager.Desktop.Screens.UI15_Unpaid;
using SchoolManager.Desktop.Screens.UI16_Receipts;
using SchoolManager.Desktop.Screens.UI17_Cheques;
using SchoolManager.Desktop.Screens.UI22_DailyBook;
using SchoolManager.Printing.Payslips;
using SchoolManager.Desktop.Screens.UI39_Payroll;
using SchoolManager.Desktop.Screens.UI31_Marks;
using SchoolManager.Desktop.Screens.UI33_ReportCards;
using SchoolManager.Desktop.Screens.UI25_MarkAttendance;
using SchoolManager.Desktop.Screens.UI27_StaffAttendance;
using SchoolManager.Desktop.Screens.UI36_Transport;
using SchoolManager.Desktop.Screens.UI37_Staff;
using SchoolManager.Desktop.Screens.UI40_Reports;
using SchoolManager.Desktop.Screens.UI41_Backup;
using SchoolManager.Desktop.Screens.UI42_Settings;
using SchoolManager.Desktop.Screens.UI45_NewYear;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;
using SchoolManager.Domain.Licence;
using SchoolManager.Printing.Certificates;
using SchoolManager.Printing.IdCards;
using SchoolManager.Printing.Common;
using SchoolManager.Printing.Receipts;
using SchoolManager.Printing.ReportCards;
using SchoolManager.Printing.Reports;

using SchoolManager.Attendance.Contracts;
using SchoolManager.Attendance.T52;

namespace SchoolManager.Desktop;

/// <summary>Where the parts are joined, and the order of the start (DEC-36).</summary>
public partial class App : System.Windows.Application
{
    private readonly BackupWork _backupWork = new();
    private SingleInstance? _instance;
    private AppLog? _log;
    private PcData? _data;
    private BackupRunner? _backups;
    private MachineLinkServices? _machineLink;
    private StudentsPart? _studentsAsked;

    // Set only while a button or a number of Home opens its page.
    private HomeAsk? _homeAsked;

    private DateOnly _homeDay;
    private TodayStatus? _homeFilter;
    private long? _homeSection;
    private ShellWindow? _window;
    private ScreenLock? _lock;
    private LoginService? _login;
    private bool _switching;
    private bool _someoneLoggedIn;
    private (string Message, int? Code)? _warning;
    private bool _showingProblem;
    private long? _collectFrom;

    // What the quick search opens on the next page.
    private SearchHit? _found;
    private bool _restoring;
    private bool _startAgain;
    private Task _weekly = Task.CompletedTask;

    // Practice mode (RULE-43). Once it is on, it stays on until the app starts again.
    private PracticeSchool? _practice;
    private PracticeData? _practiceData;

    // What the open main window was made with.
    private Parts? _shownWith;

    public App() => DisplayCulture.Use();

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // The login and the main window follow each other, so closing one window does not end the app.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        SessionEnding += (_, _) => LockWindow.WindowsIsEnding = true;

        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SchoolManager");
        _log = OpenLog(Path.Combine(root, "logs"));
        CatchEverything();
        var themes = new ThemeService(Resources);

        _instance = new SingleInstance();
        var files = new SchoolFiles(
            Path.Combine(root, "data", "school.db"), Path.Combine(root, "keys"), Path.Combine(root, "backups"));
        var clock = new SystemClock();
        var protector = new DpapiProtector();
        _data = new PcData(files, protector, Version(), clock) { Waiting = ShowBackupWait };
        _practice = new PracticeSchool(files, protector, Version(), clock);
        var check = new StartupCheck(_data, clock);

        // Another copy is asked about first, so no file is touched while it runs.
        var report = check.Run(() => AnotherCopyRunning(_instance));

        if (report.State == StartState.AnotherCopyRunning && _instance.CallMine())
        {
            Shutdown();
            return;
        }

        if (report.State == StartState.DataNotUnlocked)
        {
            if (report.RestoreUndone)
            {
                new NoticeWindow(StartupCheck.Undone, "Continue").ShowDialog();
            }

            if (!Unlock(files, protector, report.Message!))
            {
                Shutdown();
                return;
            }

            // A new one, because the old one may hold the wrong key.
            _data.Dispose();
            _data = new PcData(files, protector, Version(), clock) { Waiting = ShowBackupWait };
            check = new StartupCheck(_data, clock);
            report = check.Run(() => false);
        }

        if (report.State != StartState.Ready)
        {
            _log?.Problem(new StartProblem(report.State, report.Code));

            if (report.MayOfferRestore)
            {
                OfferRestore(() => AskToRestore(report.Message!), check.MayRestoreBeforeLogin);
            }
            else
            {
                new NoticeWindow(report.Message!, "Close").ShowDialog();
            }

            Shutdown();
            return;
        }

        if (report.Message is not null)
        {
            new NoticeWindow(report.Message, "Continue").ShowDialog();
        }

        Session? session = null;

        if (_data.IsNewPc())
        {
            session = SetUpNewPc(check, clock, out var practiceAsked);

            if (practiceAsked)
            {
                StartPractice(themes, root);
                return;
            }

            if (session is null)
            {
                Shutdown();
                return;
            }

            report = check.Run(() => false);
        }

        if (report.Backups is not null)
        {
            _backups = new BackupRunner(new BackupSchedule(_data, _data, clock), _data, clock);
        }

        var units = new UnitOfWorkFactory(_data.Database!, clock);
        _login = LoginFor(_data!.Database!, units, clock);
        var codes = new RecoveryCodeService(units, clock);
        var services = new Parts(themes, clock, root, codes);

        // The wizard goes on where it was. The principal logs in first, once there is one.
        if (session is null
            && new SetupStore(_data.Database!, clock).ReadProgress() is { IsSuccess: true, Value: { Next: not null } unfinished })
        {
            if (unfinished.HasPrincipal && (session = LogInToSetup(services)) is null)
            {
                Shutdown();
                return;
            }

            session = RunSetup(SetupWindow.ToGoOn(SetupFor(_data.Database!, clock), unfinished, session));

            if (session is null)
            {
                Shutdown();
                return;
            }
        }

        if (SignIn(services, report.Backups, session) is not { } window)
        {
            return;
        }

        OpenStudents(window);

        if (_backups is null)
        {
            return;
        }

        await window.StartBackupsAsync();

        // The restore waits for a check that is running, and none starts while it replaces the data.
        if (_restoring)
        {
            return;
        }

        var checking = check.RunWeeklyCheckAsync();
        _weekly = checking;
        var weekly = await checking;

        if (!weekly.IsSuccess)
        {
            _warning = (weekly.Error!.Message, weekly.Error.Code);
            _window?.Warn(weekly.Error.Message, weekly.Error.Code);
        }
    }

    private sealed record Parts(ThemeService Themes, IClock Clock, string Root, RecoveryCodeService Codes);

    // UI-03 on a PC with no school. Null if it was closed before its end, a backup was restored or
    // Practice mode was chosen.
    private Session? SetUpNewPc(StartupCheck check, IClock clock, out bool practiceAsked)
    {
        Session? session = null;
        var practice = false;
        OfferRestore(
            () =>
            {
                var setup = SetupWindow.ForNewPc(
                    _data!, LicenceKey.AppPublicKey, () => OpenNewSchool(check, clock), _practice!.OpenAsync);
                session = RunSetup(setup);
                practice = setup.PracticeAsked;
                return setup.RestoreAsked;
            },
            check.MayRestoreBeforeLogin);
        practiceAsked = practice;
        return session;
    }

    private bool InPractice => _practiceData is not null;

    // The data that the screens show: the school's, or the practice school's.
    private DbConnectionFactory? Data => InPractice ? _practice!.Database : _data?.Database;

    // The practice school has its own data, date and logins, and no licence key limits it (DEC-35).
    // The school's own runner of backups is kept, for work done there before.
    private void StartPractice(ThemeService themes, string root)
    {
        var database = _practice!.Database!;
        var units = new UnitOfWorkFactory(database, _practice.Clock);
        _practiceData = new PracticeData(database, _practice.Clock);
        _login = new LoginService(units, _practice.Clock);
        _warning = null;
        SignIn(new Parts(themes, _practice.Clock, root, new RecoveryCodeService(units, _practice.Clock)), null);
    }

    // From Home. The school's data is left as at a log out, and "Leave Practice mode" starts the app again.
    private async void PracticeFromHome()
    {
        var (shell, parts) = (_window!, _shownWith!);

        if (!shell.MayLeave() || !ConfirmBox.Ask(
            shell, "Start Practice mode?",
            "You are logged out of the school's data. Everything in Practice mode is made up.", "Start", "Stay"))
        {
            return;
        }

        CloseForSwitch();

        if (await GetPracticeReadyAsync(_practice!.OpenAsync))
        {
            StartPractice(parts.Themes, parts.Root);
        }
    }

    // While no window is open. If the practice school cannot be made, the app says why and starts again.
    private async Task<bool> GetPracticeReadyAsync(Func<Task<Result>> get)
    {
        var wait = MessageWindow(PracticeMode.GettingReady);
        wait.Show();
        var ready = await get();
        wait.Close();

        if (ready.IsSuccess)
        {
            return true;
        }

        new NoticeWindow(ready.Error!.Message, "Close").ShowDialog();
        _startAgain = true;
        EndFromLogin();
        return false;
    }

    // The app starts again, in the school's own data.
    private void LeavePractice()
    {
        if (!_window!.MayLeave())
        {
            return;
        }

        CloseForSwitch();
        _startAgain = true;
        EndFromLogin();
    }

    private async void ResetPractice(Parts parts)
    {
        var shell = _window!;

        if (!shell.MayLeave() || !ConfirmBox.Ask(
            shell, "Reset practice data?",
            "Everything done in Practice mode is undone. The school's real data is not touched.", "Reset", "Keep it"))
        {
            return;
        }

        CloseForSwitch();

        if (await GetPracticeReadyAsync(_practice!.ResetAsync))
        {
            StartPractice(parts.Themes, parts.Root);
        }
    }

    private void CloseForSwitch()
    {
        _switching = true;
        _window!.CloseForSwitch();
        _window = null;
        _switching = false;
    }

    private Session? RunSetup(SetupWindow setup)
    {
        MainWindow = setup;
        setup.ShowDialog();
        _studentsAsked = setup.StudentsAsked;
        return setup.Finished ? setup.Session : null;
    }

    // What was chosen in the last step of setup.
    private void OpenStudents(ShellWindow window)
    {
        if (_studentsAsked is not null)
        {
            window.Go(PageId.Students);
        }

        _studentsAsked = null;
    }

    // The data that step 1 has just made is opened as at any start.
    private SetupParts? OpenNewSchool(StartupCheck check, IClock clock)
    {
        var report = check.Run(() => false);

        if (report.State == StartState.Ready && _data!.Database is { } database)
        {
            return SetupFor(database, clock);
        }

        _log?.Problem(new StartProblem(report.State, report.Code));
        new NoticeWindow(report.Message!, "Close").ShowDialog();
        return null;
    }

    // Without a valid licence key a logged-in user can only do what RULE-16 allows. Setup and Practice
    // mode have no such login, so nothing there is limited.
    private LoginService LoginFor(DbConnectionFactory database, IUnitOfWorkFactory units, IClock clock) =>
        _login ??= new LoginService(units, clock, null, new LicenceGate(() =>
        {
            var read = new SetupStore(database, clock).ReadLicence();

            return read.IsSuccess ? LicenceKey.IsValid(read.Value.Key, read.Value.SchoolName) : (bool?)null;
        }));

    private SetupParts SetupFor(DbConnectionFactory database, IClock clock)
    {
        _login = LoginFor(database, new UnitOfWorkFactory(database, clock), clock);

        return new SetupParts(
            new SetupStore(database, clock), _data!, _data!, new RecoverySheetPrinter(new PrinterService()),
            _data!.OwnBackupFolder, _login, SettingsFor(database, clock));
    }

    // Steps that were skipped are shown on the principal's Home until they are done.
    private FinishSetupCard? SkippedSteps(DbConnectionFactory database, CurrentUser user, IClock clock)
    {
        if (InPractice || user.Role != Role.Principal
            || new SetupStore(database, clock).ReadProgress() is not { IsSuccess: true, Value: { Next: null, Skipped.Count: > 0 } progress })
        {
            return null;
        }

        return new FinishSetupCard(progress.Skipped, () =>
        {
            var shell = _window;
            var steps = SetupWindow.ForSkipped(SetupFor(database, clock), progress, user);
            steps.Owner = shell;
            steps.ShowDialog();

            // Not if somebody else has logged in meanwhile.
            if (shell is not null && shell == _window)
            {
                shell.Go(PageId.Home);
                _studentsAsked = steps.StudentsAsked;
                OpenStudents(shell);
            }
        });
    }

    // UI-05 to UI-08.
    private FrameworkElement? HomeScreen(DbConnectionFactory database, CurrentUser user, IClock clock)
    {
        var receipts = new ReceiptRepository(database, clock);
        Func<Task<Result<MoneyHome>>> money = () =>
            new ReadMoneyHomeAction(
                receipts, receipts, new StudentRepository(database, clock), new DailyBookRepository(database, clock), clock)
                .RunAsync(user);
        HomeView? home = user.Role switch
        {
            Role.Accountant => new AccountantHomeView(user.Name, clock, money),
            Role.Principal => new PrincipalHomeView(
                user.Name, clock, money,
                () => !InPractice && _backups is { } runner ? runner.StatusAsync() : Task.FromResult<BackupStatus?>(null),
                SkippedSteps(database, user, clock),
                () => new ReadAttendanceTodayAction(new AttendanceStore(database, clock), clock).RunAsync(user),
                () => new ReadLatePunchesAction(new UnitOfWorkFactory(database, clock), clock).RunAsync(user),
                () => new ReadLinkAlertsAction(new UnitOfWorkFactory(database, clock)).RunAsync(user),
                () => new ReadStaffTodayAction(new UnitOfWorkFactory(database, clock), clock).RunAsync(user)),
            Role.AdmissionClerk => new OfficeHomeView(
                user.Name, clock,
                () => new ReadAdmissionsHomeAction(new ReportRepository(database, clock)).RunAsync(user)),
            Role.Receptionist => new OfficeHomeView(
                user.Name, clock, null,
                () => new ReadAbsentTodayAction(new AttendanceStore(database, clock), clock).RunAsync(user),
                () => new ReadStaffTodayAction(new UnitOfWorkFactory(database, clock), clock).RunAsync(user)),
            Role.Teacher => new TeacherHomeView(
                user.Name, clock, () => new ReadTeacherHomeAction(new TeacherStore(database, clock)).RunAsync(user),
                () => new ReadAttendanceTodayAction(new AttendanceStore(database, clock), clock).RunAsync(user)),
            Role.Admin => new AdminHomeView(
                user.Name, clock, Navigation.For(user.Role).Select(item => item.Page).ToList(), InPractice,
                () => !InPractice && _backups is { } runner ? runner.StatusAsync() : Task.FromResult<BackupStatus?>(null),
                RolePermissions.For(user.Role, ReadHistoryAction.Permission) == Grant.No
                    ? null
                    : () => new ReadHistoryAction(new HistoryRepository(database)).RunAsync(user, new HistoryFilter(), 1)),
            _ => null,
        };

        if (home is not null)
        {
            home.Asked += (_, what) => OpenFromHome(what, home.AskedDay, home.AskedSection, home.AskedTodayFilter);

            if (!InPractice)
            {
                home.OfferPractice();
            }
        }

        return home;
    }

    private void OpenFromHome(HomeAsk what, DateOnly day, long? section = null, TodayStatus? filter = null)
    {
        if (_window is not { } window)
        {
            return;
        }

        if (what == HomeAsk.Practice)
        {
            PracticeFromHome();
            return;
        }

        if (what == HomeAsk.Search)
        {
            window.OpenSearch();
            return;
        }

        _homeAsked = what;
        _homeDay = day;
        _homeSection = section;
        _homeFilter = filter;
        window.Go(what switch
        {
            HomeAsk.Backup => PageId.Backup,
            HomeAsk.AddExpense or HomeAsk.CountCash or HomeAsk.CashInHand or HomeAsk.CashDay => PageId.DailyBook,
            HomeAsk.CollectedToday or HomeAsk.CollectedMonth => PageId.Reports,
            HomeAsk.MarkAttendance or HomeAsk.StaffAttendance or HomeAsk.StaffToday => PageId.Attendance,
            HomeAsk.EnterMarks => PageId.Exams,
            HomeAsk.NewAdmission or HomeAsk.ImportStudents or HomeAsk.OpenStudents => PageId.Students,
            HomeAsk.OpenStaff => PageId.Staff,
            HomeAsk.OpenCertificates => PageId.Certificates,
            HomeAsk.OpenExams => PageId.Exams,
            HomeAsk.OpenSettings => PageId.Settings,
            _ => PageId.Fees,
        });
        _homeAsked = null;
        _homeSection = null;
        _homeFilter = null;
    }

    private DailyBookView DailyBookScreen(DbConnectionFactory database, CurrentUser user, IClock clock)
    {
        var book = new DailyBookView(
            new DailyBookRepository(database, clock), user, clock, ReportsFor(database, clock));

        if (_homeAsked == HomeAsk.CashDay)
        {
            book.StartAt(_homeDay);
        }

        if (_homeAsked is HomeAsk.CashInHand or HomeAsk.CashDay)
        {
            KeyboardPlace.GiveFirst(book);
        }
        else if (_homeAsked is HomeAsk.AddExpense or HomeAsk.CountCash)
        {
            var count = _homeAsked == HomeAsk.CountCash;
            RoutedEventHandler open = null!;
            open = async (_, _) =>
            {
                book.Loaded -= open;
                await (count ? book.OpenCountAsync() : book.Side.OpenExpenseAsync());
            };
            book.Loaded += open;
        }

        return book;
    }

    private ReportsPage ReportsScreen(DbConnectionFactory database, CurrentUser user, IClock clock)
    {
        var page = new ReportsPage(ReportsFor(database, clock), user);

        if (_homeAsked is HomeAsk.CollectedToday or HomeAsk.CollectedMonth)
        {
            page.Open(
                ReportKind.DailyCollection, _homeAsked == HomeAsk.CollectedToday ? FirstPeriod.Today : FirstPeriod.ThisMonth);
        }

        return page;
    }

    private static bool AskToRestore(string message)
    {
        var notice = new NoticeWindow(message, "Close", "Restore a backup");
        notice.ShowDialog();
        return notice.Acted;
    }

    // Before login (DEC-36). "Cancel" in the restore comes back to the question. The app ends
    // afterwards in every case, and after a restore it starts again.
    private void OfferRestore(Func<bool> ask, Func<bool> stillAllowed)
    {
        while (ask())
        {
            var window = new RestoreWindow(
                new RestoreBeforeLogin(_data!, stillAllowed), _data!.OwnBackupFolder, file: null,
                "This backup becomes the school's data on this PC. If there is a damaged data file, it is kept.")
            {
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                ShowInTaskbar = true,
                Log = error => _log?.Unexpected(error),
            };
            MainWindow = window;
            window.ShowDialog();

            if (window.End != RestoreEnd.None)
            {
                _startAgain = window.End == RestoreEnd.Restored;
                return;
            }
        }
    }

    // From the Backup page.
    private void RestoreFromPage(CurrentUser user, string? file)
    {
        var shell = _window!;
        var window = new RestoreWindow(
            new RestoreAsUser(_data!, _backups!, user), _data!.OwnBackupFolder, file,
            "All data on this PC is replaced by this backup. The current data is saved as a backup first.")
        {
            Owner = shell,
            Log = error => _log?.Unexpected(error),
            BeforeReplacing = () =>
            {
                _restoring = true;
                shell.HoldStill(true);
                return Task.WhenAny(_weekly);
            },
            NotReplaced = () =>
            {
                _restoring = false;
                shell.HoldStill(false);
            },
        };
        window.ShowDialog();

        if (window.End != RestoreEnd.None)
        {
            // Closes without a last backup, so nothing more is saved (DEC-37). That ends the app.
            _startAgain = window.End == RestoreEnd.Restored;
            shell.CloseForSwitch();
        }
    }

    // "Unlock this PC" (DEC-41). True once the data opens again.
    private bool Unlock(SchoolFiles files, DpapiProtector protector, string why)
    {
        using var steps = new DataUnlocker(files.DatabasePath, new KeyStore(files.KeysFolder, protector));
        var unlock = new UnlockData(steps);
        var box = EntryWindow.ForUnlock(unlock, why);
        MainWindow = box;
        box.ShowDialog();

        if (box.Unlocked is { MayOfferRestore: true } report)
        {
            _log?.Problem(new StartProblem(StartState.DataNotUnlocked, null));
            OfferRestore(() => AskToRestore(report.Message!), unlock.MayStillRestore);
        }

        return box.Unlocked is { State: UnlockState.Unlocked };
    }

    // The login, then the main window for whoever logged in. Null when the login was closed, which
    // ends the app. Nothing typed after the program's name is read, here or anywhere (DEC-42).
    private ShellWindow? SignIn(Parts parts, BackupStatus? backups, Session? already = null)
    {
        var login = _login!;
        var practiceAsked = false;
        var session = already;

        if (session is null)
        {
            session = InPractice ? LogInToPractice(parts) : LogIn(parts, out practiceAsked);
        }

        if (practiceAsked)
        {
            StartPractice(parts.Themes, parts.Root);
            return null;
        }

        if (session is null)
        {
            EndFromLogin();
            return null;
        }

        // Work in Practice mode needs no backup.
        _someoneLoggedIn |= !InPractice;

        var user = session.User;
        _shownWith = parts;
        var window = new ShellWindow(new ShellServices(
            user, parts.Themes, InPractice ? _practiceData! : _data!, InPractice ? null : _backups,
            error => _log?.Problem(error))
        {
            Pages = page => page == PageId.Backup ? BackupScreen(user, parts) : Screen(page, user, parts.Clock),
            Search = Data is { } database ? new SearchRepository(database, parts.Clock) : null,
            Report = new ProblemReport(
                InPractice ? _practiceData! : _data!, Path.Combine(parts.Root, "logs"), Version(), PcFacts, parts.Clock),
            Practice = InPractice ? new PracticeActions(() => ResetPractice(parts), LeavePractice) : null,
        });
        window.SearchChosen += (_, hit) => OpenFound(window, hit);
        ScreenFit.Attach(window);
        window.ShowBackups(InPractice ? null : backups);
        var locked = new SessionLock(login);
        locked.Start(session);
        var screen = new ScreenLock(window, locked, login.LockMinutes);
        screen.SomeoneElse += (_, _) => Dispatcher.BeginInvoke(() => SwitchUser(parts));
        // The timer job reads the machines that the Principal switched on, while this window is open, also when the screen is locked.
        MachineJobTimer? machineJob = null;

        if (MachineLink is { } link && Data is { } machineData)
        {
            var factory = new UnitOfWorkFactory(machineData, parts.Clock);
            machineJob = new MachineJobTimer(new MachineJob(factory, new GetFromMachineAction(factory, link.Link, link.Gate, parts.Clock), parts.Clock), user);
        }

        window.Closed += (_, _) =>
        {
            machineJob?.Dispose();
            screen.Dispose();

            if (_switching)
            {
                return;
            }

            // Work done in the school's own data before Practice mode still gets its backup.
            if (InPractice)
            {
                EndFromLogin();
            }
            else
            {
                Shutdown();
            }
        };
        _window = window;
        _lock = screen;
        MainWindow = window;
        window.Show();

        if (_warning is { } warning)
        {
            window.Warn(warning.Message, warning.Code);
        }

        return window;
    }

    // A password forgotten before there is a reset code: the principal may begin at step 1 (DEC-76).
    private Session? LogInToSetup(Parts parts)
    {
        var may = _data!.MayStartAgain();
        return ShowLogin(parts, EntryWindow.ForLogin(
            _login!, parts.Codes, PrintCode,
            may is { IsSuccess: true, Value: true } ? new StartSetupAgainAction(_data).RunAsync : null)).Session;
    }

    private Session? LogIn(Parts parts, out bool practiceAsked)
    {
        var entry = ShowLogin(
            parts, EntryWindow.ForLogin(_login!, parts.Codes, PrintCode, openPractice: _practice!.OpenAsync));
        practiceAsked = entry.PracticeAsked;
        return entry.Session;
    }

    // "Leave Practice mode" on its login ends the app, which then starts again.
    private Session? LogInToPractice(Parts parts)
    {
        var entry = ShowLogin(parts, EntryWindow.ForLogin(_login!, parts.Codes, PrintCode, practice: true));
        _startAgain |= entry.LeftPractice;
        return entry.Session;
    }

    private EntryWindow ShowLogin(Parts parts, EntryWindow entry)
    {
        parts.Themes.Apply(_login!.StartsDark() ? AppTheme.Dark : AppTheme.Light);
        MainWindow = entry;
        entry.ShowDialog();
        _startAgain |= entry.StartedAgain;
        return entry;
    }

    // The backup before an update is made on this thread, so a window says so first (DEC-109).
    private WaitWindow? _backupWait;

    private void ShowBackupWait(bool on)
    {
        if (on && _backupWait is null)
        {
            _backupWait = new WaitWindow(PcData.MakingBackup);
            _backupWait.ShowNow();
        }
        else if (!on && _backupWait is not null)
        {
            _backupWait.Close();
            _backupWait = null;
        }
    }

    private bool PrintCode(string school, string username, string code) => Printed(() => ResetSheet.Print(school, username, code));

    private bool Printed(Func<bool> print)
    {
        try
        {
            return print();
        }
        catch (Exception error)
        {
            _log?.Unexpected(error);
            throw;
        }
    }

    // Closing from the login screen. If somebody worked since the start, a backup that is due is
    // made first, as when the main window closes (DEC-39, BUG-125).
    private async void EndFromLogin()
    {
        if (_someoneLoggedIn && _backups is { } backups)
        {
            var wait = BackupWaitWindow();

            try
            {
                var made = await backups.BackUpIfDueAsync(BackupMoment.Closing, wait.Show);

                if (!made.IsSuccess)
                {
                    _log?.Problem(new BackupNotMade(made.Error!));
                }
            }
            catch (Exception error)
            {
                _log?.Unexpected(error);
            }

            wait.Close();
        }

        Shutdown();
    }

    private static Window BackupWaitWindow() => MessageWindow("Making today's backup. Please wait.");

    private static Window MessageWindow(string words)
    {
        var text = new System.Windows.Controls.TextBlock
        {
            Text = words,
            Margin = new Thickness(32),
        };
        text.SetResourceReference(FrameworkElement.StyleProperty, "SectionTitle");
        var window = new Window
        {
            Title = "School Manager",
            Content = text,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
        };
        window.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "Surface");
        return window;
    }

    private async void SwitchUser(Parts parts)
    {
        CloseForSwitch();

        if (SignIn(parts, null) is { } window)
        {
            await window.StartBackupsAsync();
        }
    }

    private FrameworkElement? BackupScreen(CurrentUser user, Parts parts) =>
        InPractice
            ? FormParts.Text("Practice data is not backed up. Backups are made only of the school's real data.")
            : _data is not { Database: { } database } data || _backups is not { } runner
            ? null
            : new BackupPage(new BackupParts(
                user, data, data, data, new UnitOfWorkFactory(database, parts.Clock),
                new HistoryRepository(database), data, runner, _backupWork, parts.Clock)
            {
                Restore = file => RestoreFromPage(user, file),
                PrintKey = key => Printed(() => ResetSheet.PrintRecoveryKey(_login!.SchoolName(), key)),
                StatusChanged = status => _window?.ShowBackups(status),
            });

    // The screens built so far. The others say that they are not built yet.
    private FrameworkElement? Screen(PageId page, CurrentUser user, IClock clock)
    {
        if (Data is not { } database)
        {
            return null;
        }

        return page switch
        {
            PageId.Home => HomeScreen(database, user, clock),
            PageId.Students => StudentScreen(database, user, clock),
            PageId.Fees when StudentsPage.MayCollect(user) => FeesScreen(database, user, clock),
            PageId.DailyBook => DailyBookScreen(database, user, clock),
            PageId.Reports => ReportsScreen(database, user, clock),
            PageId.Settings => SettingsScreen(database, user, clock),
            PageId.Certificates when RolePermissions.For(user.Role, CertificateRules.View) != Grant.No =>
                new CertificatesPage(StudentPartsFor(database, clock, new StudentRepository(database, clock)), user),
            PageId.Exams when RolePermissions.For(user.Role, ReadExamSetupAction.Permission) != Grant.No
                || RolePermissions.For(user.Role, ReadMarkChoicesAction.Permission) != Grant.No =>
                ExamsScreen(database, user, clock),
            PageId.Attendance when MayMarkStudents(user) || MayReadStaffDays(user) => AttendanceScreen(database, user, clock),
            PageId.Transport when RolePermissions.For(user.Role, TransportRules.View) != Grant.No =>
                new TransportPage(new TransportStore(database, clock), new TransportStore(database, clock), user, () => clock.Today),
            PageId.Staff when RolePermissions.For(user.Role, StaffRules.ViewPermission) != Grant.No =>
                StaffAndPayroll(database, user, clock),
            _ => null,
        };
    }

    private void OpenFound(ShellWindow window, SearchHit hit)
    {
        _found = hit;
        _collectFrom = (hit as CollectHit)?.Student.Id;
        window.Go(hit switch
        {
            StudentHit => PageId.Students,
            PlaceHit { Place.Page: var page } => page,
            _ => PageId.Fees,
        });
        _found = null;
        _collectFrom = null;
    }

    private ExamsPage ExamsScreen(DbConnectionFactory database, CurrentUser user, IClock clock)
    {
        var marks = new MarksStore(database, clock);
        var results = new ResultsStore(database, clock);

        return new ExamsPage(
            marks, new ExamStore(database, clock), clock, user, results, _homeAsked == HomeAsk.EnterMarks ? _homeSection : null,
            new ReportCardsPage(
                new ReportCardStore(database, clock), results, new AttendanceStore(database, clock), marks,
                new PrintReportCardsAction(new PcSettingsFile(PcFile), new ReportCardPrinter(new PrinterService(), InPractice)), user));
    }

    private StudentParts StudentPartsFor(DbConnectionFactory database, IClock clock, StudentRepository students) =>
        new(
            students, students, students, new ChargeRepository(database, clock),
            new DiscountRepository(database, clock), new LateFineRepository(database, clock),
            new PrincipalApproval(_login!), new PhotoShrinker(),
            students, new StudentTemplate(), students, clock)
        {
            Reports = ReportsFor(database, clock),
            Attendance = new ReadStudentAttendanceAction(new AttendanceStore(database, clock)),
            Certificates = students,
            CertificatePaper = new CertificatePrinter(new PrinterService(), InPractice),
            Pc = new PcSettingsFile(PcFile),
            CertificateLook = new CertificateLookStore(database, clock),
            CertificatePictures = new CertificatePictures(),
            CertificateFit = new CertificateFit(),
            IdCards = students,
            IdCardPaper = new IdCardPrinter(new PrinterService(), InPractice),
            IdCardPdf = new IdCardPdfWriter(InPractice),
            IdCardLooks = new IdCardLookStore(database, clock),
            IdCardPreview = new IdCardPrinter(new PrinterService(), InPractice),
            IdCardFit = new IdCardPrinter(new PrinterService(), InPractice),
            Houses = new HouseStore(database, clock),
            Transport = new TransportStore(database, clock),
        };

    private static bool MayMarkStudents(CurrentUser user) => RolePermissions.For(user.Role, MarkAttendanceAction.Permission) != Grant.No;

    // The staff, and for those who may see salaries the payroll too.
    private StaffPayrollPage StaffAndPayroll(DbConnectionFactory database, CurrentUser user, IClock clock)
    {
        var payroll = new PayrollRepository(database, clock);
        var staff = new StaffPage(new UnitOfWorkFactory(database, clock), clock, user, payroll);
        var mayPayroll = RolePermissions.For(user.Role, PayrollRules.View) != Grant.No;

        return new(
            staff,
            mayPayroll
                ? new PayrollPage(new PayrollParts(payroll, new PayslipPrinter(new PrinterService(), InPractice), new PcSettingsFile(PcFile), clock), user)
                : null,
            day =>
            {
                // Staff attendance opens on the day that is not final.
                _homeAsked = HomeAsk.StaffAttendance;
                _homeDay = day;
                _window?.Go(PageId.Attendance);
                _homeAsked = null;
                _homeDay = default;
            });
    }

    private static bool MayReadStaffDays(CurrentUser user) => RolePermissions.For(user.Role, ReadStaffDayAction.Permission) != Grant.No;

    // Students and staff, each for those who have the right to it. The Receptionist's Home button opens the staff tab.
    private AttendancePages AttendanceScreen(DbConnectionFactory database, CurrentUser user, IClock clock) => new(
        MayMarkStudents(user) ? new AttendancePage(new AttendanceStore(database, clock), clock, user, _homeSection) : null,
        MayReadStaffDays(user) ? new StaffAttendancePage(new UnitOfWorkFactory(database, clock), clock, user, new SchoolManager.Printing.Reports.PunchSheets(), MachineLink)
        {
            StartDay = _homeAsked == HomeAsk.StaffAttendance && _homeDay != default ? _homeDay : null,
            StartToday = _homeAsked == HomeAsk.StaffToday,
            StartFilter = _homeFilter,
        } : null,
        _homeAsked is HomeAsk.StaffAttendance or HomeAsk.StaffToday);

    private StudentsPage StudentScreen(DbConnectionFactory database, CurrentUser user, IClock clock)
    {
        var students = new StudentRepository(database, clock);

        var page = new StudentsPage(StudentPartsFor(database, clock, students), user);
        page.CollectAsked += (_, id) =>
        {
            _collectFrom = id;
            _window?.Go(PageId.Fees);
            _collectFrom = null;
        };

        if (_homeAsked == HomeAsk.OpenStudents)
        {
            page.List.WantedSection = _homeSection;
        }

        if (_homeAsked is HomeAsk.NewAdmission or HomeAsk.ImportStudents)
        {
            page.Open(_homeAsked == HomeAsk.NewAdmission ? StudentsPart.Admission : StudentsPart.Import);
        }
        else if (_studentsAsked is { } part)
        {
            page.Open(part);
        }
        else if (_found is StudentHit { Student: var student })
        {
            page.OpenProfile(student.Id);
        }
        else if (_found is PlaceHit { Place: { IsPart: true } place })
        {
            page.Open(place.Title == Navigation.ImportStudents ? StudentsPart.Import : StudentsPart.Admission);
        }

        return page;
    }

    // Collect fee is always the first tab (DEC-79). A student is opened only once, by the button that asked.
    private FeesPage FeesScreen(DbConnectionFactory database, CurrentUser user, IClock clock)
    {
        var student = _collectFrom;
        FeesPage page = null!;
        page = new FeesPage(
        [
            new FeesTab(Navigation.CollectFee, () =>
            {
                var collect = CollectScreen(database, user, clock, student);
                student = null;
                return collect;
            }),
            new FeesTab(Navigation.Receipts, () =>
            {
                var receipts = ReceiptScreen(database, user, clock);
                receipts.CollectAsked += (_, _) => page.Open(Navigation.CollectFee);
                return receipts;
            }),
            new FeesTab(Navigation.Cheques, () => new ChequesView(new ReceiptRepository(database, clock), user)),
            new FeesTab(Navigation.UnpaidFees, () =>
            {
                var unpaid = UnpaidScreen(database, user, clock);
                unpaid.CollectAsked += (_, id) =>
                {
                    student = id;
                    page.Open(Navigation.CollectFee);
                };
                return unpaid;
            }),
        ]);

        switch (_homeAsked)
        {
            case HomeAsk.Receipts:
                page.Open(Navigation.Receipts);
                break;
            case HomeAsk.UnpaidFees:
                page.Open(Navigation.UnpaidFees);
                break;
            case HomeAsk.ChequesWaiting:
                page.Open(Navigation.Cheques);
                ((ChequesView)page.Screen).ShowWaiting();
                break;
        }

        if (_homeAsked is HomeAsk.Receipts or HomeAsk.UnpaidFees or HomeAsk.ChequesWaiting)
        {
            KeyboardPlace.GiveFirst(page.Screen);
        }

        if (_found is ReceiptHit { Receipt: var receipt })
        {
            page.Open(Navigation.Receipts);
            ((ReceiptsView)page.Screen).Find(receipt);
        }
        else if (_found is PlaceHit { Place: { IsPart: true } place })
        {
            page.Open(place.Title);
        }

        return page;
    }

    private ReceiptsView ReceiptScreen(DbConnectionFactory database, CurrentUser user, IClock clock)
    {
        var receipts = new ReceiptRepository(database, clock);
        return new(
            new ReceiptParts(
                receipts, receipts, receipts, new PcSettingsFile(PcFile), new ReceiptPrinter(new PrinterService(), InPractice), clock,
                error => _log?.Problem(error))
            {
                Reports = ReportsFor(database, clock),
            },
            user);
    }

    private ReportParts ReportsFor(DbConnectionFactory database, IClock clock)
    {
        var store = new ReportRepository(database, clock);
        var receipts = new ReceiptRepository(database, clock);
        var students = new StudentRepository(database, clock);
        return new(
            new ReportMaker(
                store, new FeeReportsAction(store, receipts, students, receipts), new DiscountReportAction(store),
                new StudentReportsAction(store, students),
                new MoneyReportsAction(store, new DailyBookRepository(database, clock)),
                new AttendanceReportsAction(store, new AttendanceStore(database, clock)),
                ExamReports(database, clock, store),
                new PayrollReportsAction(store, new PayrollRepository(database, clock))),
            new ReportOutput(new ReportFiles(new PrinterService(), InPractice), new PcSettingsFile(PcFile)));
    }

    // The class result sheet and the subject averages are made from the report cards of a section, so they use the same code.
    private static ExamReportsAction ExamReports(DbConnectionFactory database, IClock clock, IReportStore store)
    {
        var cardStore = new ReportCardStore(database, clock);

        return new(
            store, new ReadReportCardsAction(cardStore, new ResultsStore(database, clock), new AttendanceStore(database, clock)),
            new ReadReportCardClassesAction(cardStore), new ResultsStore(database, clock));
    }

    private UnpaidView UnpaidScreen(DbConnectionFactory database, CurrentUser user, IClock clock) =>
        new(
            new UnpaidParts(
                new StudentRepository(database, clock), new ReminderSlipsPrinter(new PrinterService(), InPractice),
                new PhoneListFile(InPractice),
                new PcSettingsFile(PcFile)),
            user);

    private CollectFeeView CollectScreen(DbConnectionFactory database, CurrentUser user, IClock clock, long? student) =>
        new(
            new CollectFeeParts(
                new StudentRepository(database, clock), new ReceiptRepository(database, clock),
                InPractice ? _practiceData! : _data!, new PcSettingsFile(PcFile),
                new ReceiptPrinter(new PrinterService(), InPractice), new PrincipalApproval(_login!), clock, _login!.SchoolName(),
                error => _log?.Problem(error)),
            user, student);

    // The link to the machines is made once, with the one gate, and never in Practice mode (TASK-078).
    private MachineLinkServices? MachineLink => InPractice ? null : _machineLink ??= new(new T52MachineLink(), new MachineReadGate());

    private static string PcFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SchoolManager", "pc.json");

    private SettingsPage SettingsScreen(DbConnectionFactory database, CurrentUser user, IClock clock) =>
        new(SettingsFor(database, clock) with { NewYear = NewYearFor(database, user, clock) }, user);

    // "New school year": its last step makes a backup first, in the folder of the backups (DEC-37).
    private NewYearParts? NewYearFor(DbConnectionFactory database, CurrentUser user, IClock clock)
    {
        if (InPractice || _data is not { } data)
        {
            return null;
        }

        return new NewYearParts(new NewYearStore(database, clock), data)
        {
            BackupFolder = async () =>
            {
                var overview = await new ShowBackupsAction(data, data, clock).RunAsync(user);

                if (overview.IsSuccess && overview.Value.Status.SetUp && Directory.Exists(Path.GetPathRoot(overview.Value.Facts.Folder)))
                {
                    return overview.Value.Facts.Folder;
                }

                var box = new Microsoft.Win32.OpenFolderDialog { Title = "Choose a folder for the backups" };

                if (box.ShowDialog() != true)
                {
                    return null;
                }

                var saved = await new ChooseBackupFolderAction(new UnitOfWorkFactory(database, clock)).RunAsync(user, box.FolderName);
                return saved.IsSuccess ? box.FolderName : null;
            },
            Alone = work => _backups is { } runner ? runner.AloneAsync(work) : work(),
            Today = () => clock.Today,

            // The backup made before the year starts is the last one: the top bar shows it at once, without the Backup page.
            AfterStart = async () =>
            {
                if (_backups is { } runner && await runner.StatusAsync() is { } status)
                {
                    _window?.ShowBackups(status);
                }
            },
        };
    }

    private SettingsParts SettingsFor(DbConnectionFactory database, IClock clock)
    {
        var store = new ClassStore(database, clock);

        return new SettingsParts(
            store, store, new SchoolStore(database, clock), new HolidayStore(database, clock),
            new UnitOfWorkFactory(database, clock),
            new PcSettingsFile(PcFile),
            new TestPagePrinter(new PrinterService(), InPractice),
            new FeeSetupStore(database, clock),
            new FeePercents(clock),
            clock,
            new SetupStore(database, clock),
            new HistoryRepository(database))
        {
            Teachers = new TeacherStore(database, clock),
            Exams = new ExamStore(database, clock),
            Houses = new HouseStore(database, clock),
            MachineLink = MachineLink,
        };
    }

    private bool AnotherCopyRunning(SingleInstance instance)
    {
        if (instance.IsTaken())
        {
            return true;
        }

        // Listening from the first moment, so a second start during the checks is not taken for
        // another user's.
        instance.Answer(() => Dispatcher.BeginInvoke(BringToFront));
        return false;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _instance?.Dispose();
        _backups?.Dispose();
        _practice?.Dispose();
        _data?.Dispose();

        // Only now, because one copy may run at a time and this one has just let go.
        if (_startAgain && Environment.ProcessPath is { } program)
        {
            try
            {
                System.Diagnostics.Process.Start(program)?.Dispose();
            }
            catch (Exception error) when (error is Win32Exception or IOException)
            {
                // The restore, or the removal of an unfinished school, is complete. The user opens the app by hand.
                _log?.Unexpected(error);
            }
        }

        _log?.Dispose();
        base.OnExit(e);
    }

    // Asked for when a report is made, because printers come and go.
    private static PcFacts PcFacts() => new(
        System.Runtime.InteropServices.RuntimeInformation.OSDescription,
        GC.GetGCMemoryInfo().TotalAvailableMemoryBytes,
        string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{SystemParameters.PrimaryScreenWidth:0} x {SystemParameters.PrimaryScreenHeight:0}"),
        new PrinterService().Printers());

    private static string Version() => typeof(App).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

    private static AppLog? OpenLog(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            return new AppLog(folder);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The app can work without a log.
            return null;
        }
    }

    private void CatchEverything()
    {
        DispatcherUnhandledException += OnUnexpected;
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception error)
            {
                _log?.Unexpected(error);
            }
        };
        TaskScheduler.UnobservedTaskException += (_, e) => _log?.Unexpected(e.Exception);
    }

    private void OnUnexpected(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        var number = _log?.Unexpected(e.Exception) ?? "0000";

        e.Handled = true;

        // A second failure while the first is being shown is only logged (BUG-077).
        if (_showingProblem)
        {
            return;
        }

        _showingProblem = true;

        try
        {
            if (_window is { IsLoaded: true })
            {
                _window.ShowProblem(number);
                _window.UpdateLayout();
            }
            else
            {
                new NoticeWindow(
                    $"Something went wrong. Your saved records are safe. Error number {number}.", "Close").ShowDialog();
                Shutdown();
            }
        }
        catch (Exception error)
        {
            // The problem cannot even be shown, so the app ends, or it would never stop.
            _log?.Unexpected(error);
            Shutdown();
            return;
        }

        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => _showingProblem = false);
    }

    private void BringToFront()
    {
        // While locked, the lock screen is the only window to show.
        if ((_lock?.Window ?? MainWindow) is not { } window)
        {
            return;
        }

        if (window.WindowState == WindowState.Minimized)
        {
            SystemCommands.RestoreWindow(window);
        }

        window.Activate();
    }
}

/// <summary>
/// Joins the T-52 reader to the link the Application layer knows (ARCHITECTURE.md section 3). It only reads. The address and port are
/// handed to the reader and are never written to a log or to a message here.
/// </summary>
internal sealed class T52MachineLink : IMachineLink
{
    private const string NoAddress = "This machine has no address or port yet.";

    public async Task<LinkRead> ReadAsync(MachineRow machine, CancellationToken cancellationToken)
    {
        if (Adapter(machine) is not { } adapter)
        {
            return new LinkRead(false, [], NoAddress);
        }

        var read = await adapter.ReadRecordsAsync(cancellationToken);
        return read.Succeeded
            ? new LinkRead(true, [.. read.Records.Select(record => new LanPunch(record.Time, record.EnrollNumber, record.Flag))], string.Empty)
            : new LinkRead(false, [], read.Message);
    }

    public async Task<LinkTest> TestAsync(MachineRow machine, CancellationToken cancellationToken)
    {
        if (Adapter(machine) is not { } adapter)
        {
            return new LinkTest(false, NoAddress);
        }

        var test = await adapter.TestConnectionAsync(cancellationToken);
        return new LinkTest(test.Succeeded, test.Message, test.MachineTime);
    }

    public async Task<LinkClockFix> FixClockAsync(MachineRow machine, Func<DateTime> pcNow, CancellationToken cancellationToken)
    {
        if (Adapter(machine) is not IMachineClock clock)
        {
            return new LinkClockFix(false, null, null, false, NoAddress);
        }

        var fix = await clock.FixClockAsync(pcNow, cancellationToken);
        return new LinkClockFix(fix.Succeeded, fix.MachineTime, fix.PcTime, fix.Resumed, fix.Message);
    }

    private static IAttendanceMachineAdapter? Adapter(MachineRow machine) =>
        machine.Details is { IpAddress: { } host, Port: { } port } ? new T52Adapter(host, port) : null;
}
