using System.IO;
using System.Windows;
using System.Windows.Threading;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.Reports;
using SchoolManager.Application.Security;
using SchoolManager.Data.Backup;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Keys;
using SchoolManager.Data.Repositories;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI01_Login;
using SchoolManager.Desktop.Screens.UI02_Lock;
using SchoolManager.Desktop.Screens.UI04_Forgot;
using SchoolManager.Desktop.Screens.UI42_Settings;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;
using SchoolManager.Printing.Common;

namespace SchoolManager.Desktop;

/// <summary>Where the parts are joined, and the order of the start (DEC-36).</summary>
public partial class App : System.Windows.Application
{
    private SingleInstance? _instance;
    private AppLog? _log;
    private PcData? _data;
    private BackupRunner? _backups;
    private ShellWindow? _window;
    private ScreenLock? _lock;
    private LoginService? _login;
    private bool _switching;
    private bool _someoneLoggedIn;
    private (string Message, int? Code)? _warning;
    private bool _showingProblem;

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
        _data = new PcData(files, protector, Version(), clock);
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
            _data = new PcData(files, protector, Version(), clock);
            check = new StartupCheck(_data, clock);
            report = check.Run(() => false);
        }

        if (report.State != StartState.Ready)
        {
            _log?.Problem(new StartProblem(report.State, report.Code));
            new NoticeWindow(report.Message!, "Close").ShowDialog();
            Shutdown();
            return;
        }

        if (report.Message is not null)
        {
            new NoticeWindow(report.Message, "Continue").ShowDialog();
        }

        if (_data.IsNewPc())
        {
            // TASK-023 puts the setup wizard here (DEC-43).
            new NoticeWindow("School Manager is not set up on this PC yet.", "Close").ShowDialog();
            Shutdown();
            return;
        }

        if (report.Backups is not null)
        {
            _backups = new BackupRunner(new BackupSchedule(_data, _data, clock), _data, clock);
        }

        var units = new UnitOfWorkFactory(_data.Database!, clock);
        _login = new LoginService(units, clock);
        var codes = new RecoveryCodeService(units, clock);
        var services = new Parts(themes, clock, root, codes);

        if (SignIn(services, report.Backups) is not { } window || _backups is null)
        {
            return;
        }

        await window.StartBackupsAsync();
        var weekly = await check.RunWeeklyCheckAsync();

        if (!weekly.IsSuccess)
        {
            _warning = (weekly.Error!.Message, weekly.Error.Code);
            _window?.Warn(weekly.Error.Message, weekly.Error.Code);
        }
    }

    private sealed record Parts(ThemeService Themes, IClock Clock, string Root, RecoveryCodeService Codes);

    // "Unlock this PC" (DEC-41). True once the data opens again. TASK-047 adds the restore.
    private bool Unlock(SchoolFiles files, DpapiProtector protector, string why)
    {
        using var steps = new DataUnlocker(files.DatabasePath, new KeyStore(files.KeysFolder, protector));
        var box = EntryWindow.ForUnlock(new UnlockData(steps), why);
        MainWindow = box;
        box.ShowDialog();

        if (box.Unlocked is { MayOfferRestore: true } report)
        {
            _log?.Problem(new StartProblem(StartState.DataNotUnlocked, null));
            new NoticeWindow(report.Message!, "Close").ShowDialog();
        }

        return box.Unlocked is { State: UnlockState.Unlocked };
    }

    // The login, then the main window for whoever logged in. Null when the login was closed, which
    // ends the app. Nothing typed after the program's name is read, here or anywhere (DEC-42).
    private ShellWindow? SignIn(Parts parts, BackupStatus? backups)
    {
        var login = _login!;
        parts.Themes.Apply(login.StartsDark() ? AppTheme.Dark : AppTheme.Light);
        var entry = EntryWindow.ForLogin(login, parts.Codes, PrintCode);
        MainWindow = entry;
        entry.ShowDialog();

        if (entry.Session is not { } session)
        {
            EndFromLogin();
            return null;
        }

        _someoneLoggedIn = true;

        var user = session.User;
        var window = new ShellWindow(new ShellServices(user, parts.Themes, _data!, _backups, error => _log?.Problem(error))
        {
            Pages = page => Screen(page, user, parts.Clock),
            Report = new ProblemReport(_data!, Path.Combine(parts.Root, "logs"), Version(), PcFacts, parts.Clock),
        });
        ScreenFit.Attach(window);
        window.ShowBackups(backups);
        var locked = new SessionLock(login);
        locked.Start(session);
        var screen = new ScreenLock(window, locked, login.LockMinutes);
        screen.SomeoneElse += (_, _) => Dispatcher.BeginInvoke(() => SwitchUser(parts));
        window.Closed += (_, _) =>
        {
            screen.Dispose();

            if (!_switching)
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

    private bool PrintCode(string school, string code)
    {
        try
        {
            return ResetSheet.Print(school, code);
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

    private static Window BackupWaitWindow()
    {
        var text = new System.Windows.Controls.TextBlock
        {
            Text = "Making today's backup. Please wait.",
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
        _switching = true;
        _window!.CloseForSwitch();
        _window = null;
        _switching = false;

        if (SignIn(parts, null) is { } window)
        {
            await window.StartBackupsAsync();
        }
    }

    // The screens built so far. The others say that they are not built yet.
    private SettingsPage? Screen(PageId page, CurrentUser user, IClock clock)
    {
        if (page != PageId.Settings || _data?.Database is not { } database)
        {
            return null;
        }

        var store = new ClassStore(database, clock);
        var here = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SchoolManager", "pc.json");

        return new SettingsPage(
            new SettingsParts(
                store, store, new SchoolStore(database, clock), new HolidayStore(database, clock),
                new SchoolManager.Data.Connection.UnitOfWorkFactory(database, clock),
                new SchoolManager.Application.SchoolSettings.PcSettingsFile(here),
                new TestPagePrinter(new PrinterService()),
                new FeeSetupStore(database, clock)),
            user);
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
        _data?.Dispose();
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
