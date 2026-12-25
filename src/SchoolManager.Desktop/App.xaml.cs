using System.IO;
using System.Windows;
using System.Windows.Threading;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.Reports;
using SchoolManager.Application.Security;
using SchoolManager.Data.Backup;
using SchoolManager.Data.Keys;
using SchoolManager.Data.Repositories;
using SchoolManager.Desktop.Common;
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
    private bool _showingProblem;

    public App() => DisplayCulture.Use();

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SchoolManager");
        _log = OpenLog(Path.Combine(root, "logs"));
        CatchEverything();
        var themes = new ThemeService(Resources);

        _instance = new SingleInstance();
        var files = new SchoolFiles(
            Path.Combine(root, "data", "school.db"), Path.Combine(root, "keys"), Path.Combine(root, "backups"));
        var clock = new SystemClock();
        _data = new PcData(files, new DpapiProtector(), Version(), clock);
        var check = new StartupCheck(_data, clock);

        // Another copy is asked about first, so no file is touched while it runs.
        var report = check.Run(() => AnotherCopyRunning(_instance));

        if (report.State == StartState.AnotherCopyRunning && _instance.CallMine())
        {
            Shutdown();
            return;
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

        if (report.Backups is not null)
        {
            _backups = new BackupRunner(new BackupSchedule(_data, _data, clock), _data, clock);
        }

        var user = TestUser(e.Args);
        var failing = FailingPage(e.Args);
        _window = new ShellWindow(new ShellServices(user, themes, _data, _backups, error => _log?.Problem(error))
        {
            Pages = page => failing?.Invoke(page) ?? Screen(page, user, clock),
            Report = new ProblemReport(_data, Path.Combine(root, "logs"), Version(), PcFacts, clock),
        });
        ScreenFit.Attach(_window);
        _window.ShowBackups(report.Backups);
        _window.Closed += (_, _) => Shutdown();
        MainWindow = _window;
        _window.Show();

        if (_backups is null)
        {
            return;
        }

        await _window.StartBackupsAsync();
        var weekly = await check.RunWeeklyCheckAsync();

        if (!weekly.IsSuccess)
        {
            _window.Warn(weekly.Error!.Message, weekly.Error.Code);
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
                new TestPagePrinter(new PrinterService())),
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

    // There is no login yet (TASK-017). "--role Accountant" shows the menu of another role.
    private static CurrentUser TestUser(string[] args)
    {
        var role = After(args, "--role") is { } text && Enum.TryParse<Role>(text, ignoreCase: true, out var asked)
            ? asked
            : Role.Principal;

        return new CurrentUser(CurrentUser.System.Id, "Test user", role);
    }

    // "--fail-page Students" makes that page fail, to try UI-47 (TEST-048).
    private static Func<PageId, FrameworkElement?>? FailingPage(string[] args) =>
        Enum.TryParse<PageId>(After(args, "--fail-page"), ignoreCase: true, out var failing)
            ? page => page == failing ? throw new InvalidOperationException("A test failure.") : null
            : null;

    private static string? After(string[] args, string name)
    {
        var at = Array.IndexOf(args, name);

        return at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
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
        if (_window is null)
        {
            return;
        }

        if (_window.WindowState == WindowState.Minimized)
        {
            SystemCommands.RestoreWindow(_window);
        }

        _window.Activate();
    }
}
