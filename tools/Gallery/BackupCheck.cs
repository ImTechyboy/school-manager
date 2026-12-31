using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI01_Login;
using SchoolManager.Desktop.Screens.UI04_Forgot;
using SchoolManager.Desktop.Screens.UI41_Backup;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;

namespace SchoolManager.Gallery;

/// <summary>The checks of TASK-047: the Backup page, its boxes and the restore, on made-up data.</summary>
internal static class BackupCheck
{
    private const string Key = "0123-4567-89AB-CDEF-GHJK-MNPQ-RSTV-WXYZ";

    public static IEnumerable<string> Run(ThemeService themes, string folder)
    {
        var problems = new List<string>();
        var disk = Directory.CreateDirectory(Path.Combine(folder, "backups")).FullName;

        foreach (var (at, kind) in new[]
        {
            ("20261225-130000", "DAILY"), ("20261225-091500", "PRE_RESTORE"), ("20261224-130000", "DAILY"),
            ("20261220-160500", "MANUAL"), ("20261201-100000", "PRE_UPDATE"),
        })
        {
            File.WriteAllBytes(Path.Combine(disk, $"SchoolManager-{at}-{kind}.smbackup"), new byte[150_000]);
        }

        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            themes.Apply(theme);
            problems.AddRange(Looks(themes, theme, folder, disk));
        }

        themes.Apply(AppTheme.Light);
        problems.AddRange(Roles(themes, disk));
        problems.AddRange(HalfWidth(themes, disk));
        problems.AddRange(Work(themes, disk));
        problems.AddRange(LeavingThePage(themes, disk));
        problems.AddRange(Drives());
        problems.AddRange(Restoring(disk));
        problems.AddRange(NewKey());
        problems.AddRange(BeforeLogin());
        problems.AddRange(HoldingStill(themes));
        return problems;
    }

    private static IEnumerable<string> Looks(ThemeService themes, AppTheme theme, string folder, string disk)
    {
        var (window, page) = Open(themes, new School(disk), Role.Principal, 1366, 720, theme == AppTheme.Dark);

        foreach (var problem in Picture((FrameworkElement)window.Content, page, folder, $"backup-page-{theme}"))
        {
            yield return problem;
        }

        var words = Words(page);

        foreach (var word in new[]
        {
            "24 Dec 2026, 1:00 PM", "None yet", "25 Dec 2026, 9:15 AM", "Before a restore", "146.5 KB",
            "Keep a Windows login password switched on for this PC. Without it, a stolen PC can be opened.",
        }.Where(word => !words.Contains(word)))
        {
            yield return $"The Backup page does not show \"{word}\"";
        }

        window.Close();

        var restore = Window(new Steps(), Path.Combine(disk, "SchoolManager-20261224-130000-DAILY.smbackup"));
        Show(restore);

        foreach (var problem in Picture(Body(restore), Body(restore), folder, $"backup-restore-file-{theme}"))
        {
            yield return problem;
        }

        Secret(restore).Type("a password");
        Wait(restore.CheckAsync());

        foreach (var problem in Picture(Body(restore), Body(restore), folder, $"backup-restore-confirm-{theme}"))
        {
            yield return problem;
        }

        restore.Close();
        var usb = new UsbBox(TwoDrives, 100L << 20);
        Show(usb);

        foreach (var problem in Picture(Body(usb), Body(usb), folder, $"backup-usb-{theme}"))
        {
            yield return problem;
        }

        usb.Close();
        var key = new RecoveryKeyBox(Key, _ => true, _ => Task.FromResult(Result.Success()));
        Show(key);

        foreach (var problem in Picture(Body(key), Body(key), folder, $"backup-key-{theme}"))
        {
            yield return problem;
        }

        key.Close();

        if (theme == AppTheme.Dark)
        {
            yield break;
        }

        var (small, narrow) = Open(themes, new School(disk), Role.Principal, 1080, 560);

        foreach (var problem in Picture((FrameworkElement)small.Content, narrow, folder, "backup-page-smallest"))
        {
            yield return problem;
        }

        small.Close();
        var paper = ResetSheet.RecoveryKeyPage("Test School (made up)", Key);
        var host = new Window { Content = paper, Width = 794, Height = 1123, WindowStyle = WindowStyle.None };
        Show(host);

        foreach (var problem in Picture(paper, paper, folder, "backup-key-paper"))
        {
            yield return problem;
        }

        host.Close();
    }

    // Only a principal restores or makes a new key.
    private static IEnumerable<string> Roles(ThemeService themes, string disk)
    {
        foreach (var (role, expected) in new[] { (Role.Principal, true), (Role.Admin, false) })
        {
            var (window, page) = Open(themes, new School(disk), role);

            if (Part<Button>(page, "Restore").IsVisible != expected || Part<Button>(page, "NewKey").IsVisible != expected
                || !Part<Button>(page, "Usb").IsVisible || !Part<Button>(page, "History").IsVisible
                || !page.MainButton.IsVisible)
            {
                yield return $"The Backup page shows the wrong buttons to the {role}";
            }

            window.Close();
        }
    }

    private static IEnumerable<string> Work(ThemeService themes, string disk)
    {
        // DEC-37: with no backup folder, the page asks for one first.
        var school = new School(string.Empty);
        var (window, page) = Open(themes, school, Role.Principal);
        Wait(page.BackUpAsync());

        if (school.Made.Count > 0 || !Problem(page).Contains("Choose a folder", StringComparison.Ordinal))
        {
            yield return "Back up now went on without a backup folder";
        }

        school.Answer = disk;
        page.MainButton.Focus();
        Wait(page.BackUpAsync());

        if (school.Folder != disk || school.Made is not [(BackupKind.Manual, var to)] || to != disk
            || Done(page) != "The backup is ready." || Problem(page).Length > 0)
        {
            yield return $"Back up now with a new folder says \"{Done(page)}{Problem(page)}\"";
        }

        // DEC-48: the button was off while the app worked.
        if (!page.MainButton.IsEnabled || !ReferenceEquals(FocusManager.GetFocusedElement(window), page.MainButton))
        {
            yield return "After a backup the keyboard is not on Back up now";
        }

        // The folder's disk is not on this PC, as after a move. "Cancel" tries the old one.
        school.Folder = OperatingSystem.IsWindows() ? @"B:\backups" : disk;
        Wait(page.RefreshAsync());

        // BUG-131.
        if (OperatingSystem.IsWindows()
            && !Words(page).Contains("The backup folder could not be read. Check that its disk is connected."))
        {
            yield return "With the backup disk unplugged the page does not say so";
        }

        school.OtherFolder = true;
        school.Answer = disk;
        Wait(page.BackUpAsync());

        if (school.Folder != disk || school.Asked != 1)
        {
            yield return "A backup folder on a missing disk is not asked about";
        }

        // A failed backup: the message here, and the red message on Home until one works.
        school.Fails = true;
        Wait(page.BackUpAsync());

        if (Problem(page) != School.Failure || school.Shown is not { Failed: true })
        {
            yield return "A failed backup is not shown";
        }

        school.Fails = false;
        Wait(page.BackUpAsync());

        if (Problem(page).Length > 0 || school.Shown is not { Failed: false })
        {
            yield return "A failed backup still shows after one that worked";
        }

        Wait(page.CopyToAsync(new UsbDrive(disk, "OFFICE (E:)", 1L << 30)));

        if (school.Made[^1] is not (BackupKind.Usb, var usb) || usb != Path.Combine(disk, "School Manager backups")
            || !Done(page).Contains("OFFICE (E:)", StringComparison.Ordinal))
        {
            yield return "Copy to USB did not copy to the chosen drive";
        }

        Wait(page.CheckHistoryAsync());

        if (!Done(page).StartsWith("The history is good.", StringComparison.Ordinal))
        {
            yield return "A good history is not said to be good";
        }

        school.BadRow = 1234;
        Wait(page.CheckHistoryAsync());

        if (Done(page).Length > 0 || !Problem(page).StartsWith("Row 1,234 of the history was changed", StringComparison.Ordinal))
        {
            yield return $"A changed history row says \"{Problem(page)}\"";
        }

        // The chosen row is the one the restore starts with.
        Wait(page.RefreshAsync());
        var list = Part<ListTable>(page, "List");
        list.SelectedIndex = 2;
        ShellCheck.Click(Part<Button>(page, "Restore"));

        if (Path.GetFileName(school.RestoreAsked) != "SchoolManager-20261224-130000-DAILY.smbackup")
        {
            yield return "Restore does not start with the chosen backup";
        }

        window.Close();
    }

    // BUG-133: another page is opened while a USB copy runs.
    private static IEnumerable<string> LeavingThePage(ThemeService themes, string disk)
    {
        var school = new School(disk) { Fails = true };
        var (window, page) = Open(themes, school, Role.Principal);
        var drive = new UsbDrive(disk, "OFFICE (E:)", 1L << 30);

        using (school.Hold = new ManualResetEventSlim())
        {
            var copy = page.CopyToAsync(drive);
            var back = Again();

            if (ReferenceEquals(back, page) || !Part<StackPanel>(back, "Working").IsVisible || back.MainButton.IsEnabled
                || Part<Button>(back, "Usb").IsEnabled
                || !Words(back).Contains("Copying to USB. Please wait, and do not take the USB drive out."))
            {
                yield return "Coming back during a USB copy does not show that it runs";
            }

            window.Go(PageId.Home);
            ShellCheck.Pump();
            school.Hold.Set();
            Wait(copy);
        }

        // Twice, because it was not put right by looking at it.
        for (var visit = 1; visit <= 2; visit++)
        {
            var back = Again();

            if (Problem(back) != School.Failure || Part<StackPanel>(back, "Working").IsVisible || !back.MainButton.IsEnabled)
            {
                yield return $"A USB copy that failed on another page is not shown on visit {visit}: \"{Problem(back)}\"";
            }
        }

        // This one ends while the new page is on the screen.
        school.Fails = false;

        using (school.Hold = new ManualResetEventSlim())
        {
            var copy = Again().CopyToAsync(drive);
            var back = Again();
            school.Shown = null;
            school.Hold.Set();
            Wait(copy);
            Until(() => school.Shown is not null);

            if (Problem(back).Length > 0 || !Done(back).Contains("OFFICE (E:)", StringComparison.Ordinal) || !back.MainButton.IsEnabled)
            {
                yield return $"A USB copy that ends after coming back says \"{Done(back)}{Problem(back)}\"";
            }
        }

        if (Done(Again()).Length > 0)
        {
            yield return "A finished copy is still told on the next visit";
        }

        window.Close();

        BackupPage Again()
        {
            window.Go(PageId.Home);
            ShellCheck.Pump();
            window.Go(PageId.Backup);
            window.UpdateLayout();
            ShellCheck.Pump();
            return GalleryCheck.Elements((FrameworkElement)window.Content).OfType<BackupPage>().Single();
        }
    }

    private static IEnumerable<string> Drives()
    {
        IReadOnlyList<UsbDrive> drives = [];
        var box = new UsbBox(() => drives, 100L << 20);
        Show(box);
        var copy = Part<Button>(box, "Copy");

        if (copy.IsEnabled || !Words(box).Contains("No USB drive was found. Plug one in, then press Look again."))
        {
            yield return "Without a USB drive the box does not say so";
        }

        drives = TwoDrives();
        ShellCheck.Click(Part<Button>(box, "Again"));
        ShellCheck.Pump();
        var lines = Part<StackPanel>(box, "Drives").Children.OfType<RadioButton>().ToList();

        if (!copy.IsEnabled || box.Chosen?.Name != "OFFICE (F:)" || lines is not [{ IsEnabled: false }, { IsEnabled: true }])
        {
            yield return "Only a USB drive with enough free space may be chosen";
        }

        box.Close();

        // The real search must at least work on any PC. A test PC runs from its own disk.
        if (UsbDrives.Find().Any(drive => drive.Root == Path.GetPathRoot(Environment.SystemDirectory)))
        {
            yield return "The disk of Windows is offered as a USB drive";
        }
    }

    // The steps of UI-41, and the three ways a restore ends (DEC-37, TEST-219).
    private static IEnumerable<string> Restoring(string disk)
    {
        var steps = new Steps { OpenAnswer = "That password is not right." };
        var held = 0;
        var window = Window(steps, null, () => held++, () => held--);
        window.PickFile = () => Path.Combine(disk, "one.smbackup");
        Show(window);
        Wait(window.CheckAsync());

        if (Problem(window) != "Choose a backup file first." || steps.Opened > 0)
        {
            yield return "A restore goes on without a file";
        }

        ShellCheck.Click(Part<Button>(window, "Choose"));
        Secret(window).Type("wrong");
        Wait(window.CheckAsync());

        if (Problem(window) != steps.OpenAnswer || !Part<StackPanel>(window, "Choosing").IsVisible || Secret(window).Value.Length > 0)
        {
            yield return "A wrong backup password does not come back to the first step";
        }

        steps.OpenAnswer = null;
        steps.Another = true;
        Secret(window).Type("right");
        Wait(window.CheckAsync());
        var word = Part<TextBox>(window, "Word");
        var restore = Part<Button>(window, "Restore");
        var shown = Words(window);

        if (!shown.Contains("Hill School (made up)") || !shown.Contains("24 Dec 2026, 1:00 PM")
            || !shown.Any(text => text.StartsWith("This backup has another school's name.", StringComparison.Ordinal)))
        {
            yield return "The school, the date or the warning about another school is missing";
        }

        word.Text = "restore";
        var small = restore.IsEnabled;
        word.Text = "RESTORE";

        if (small || !restore.IsEnabled || restore.IsDefault)
        {
            yield return "The restore can start without the word RESTORE";
        }

        // An ordinary failure: back to the first step, and the file must be opened again.
        steps.RestoreAnswer = new AppError(AppErrorKind.Outside, "The backup could not be restored. Your current data has not changed.");
        steps.During = () =>
        {
            window.Close();
            return window.IsVisible && held == 1;
        };
        Wait(window.RestoreAsync());

        if (!steps.StayedOpen)
        {
            yield return "The window can be closed while the data is replaced, or the app was not held still";
        }

        if (Problem(window) != steps.RestoreAnswer.Message || held != 0 || window.End != RestoreEnd.None
            || !Part<StackPanel>(window, "Choosing").IsVisible || steps.Live != 0)
        {
            yield return "After a failed restore the backup is not opened again";
        }

        Wait(window.RestoreAsync());

        if (steps.Restored != 1)
        {
            yield return "A failed restore can be tried again without opening the file";
        }

        // It cannot be undone: only one button, and the app stays held.
        steps.RestoreAnswer = new AppError(AppErrorKind.Outside, "The last restore did not finish.", MustClose: true);
        Secret(window).Type("right");
        Wait(window.CheckAsync());
        word.Text = "RESTORE";
        Wait(window.RestoreAsync());
        var buttons = GalleryCheck.Elements(window).OfType<Button>().Where(button => button.IsVisible).ToList();

        if (window.End != RestoreEnd.MustClose || held != 1 || buttons is not [{ Content: "Close School Manager" }]
            || !Words(window).Contains("The last restore did not finish."))
        {
            yield return "A restore that cannot be undone does not end with Close School Manager only";
        }

        window.Close();
        steps.RestoreAnswer = null;
        var last = Window(steps, Path.Combine(disk, "one.smbackup"));
        Show(last);
        Secret(last).Type("right");
        Wait(last.CheckAsync());
        Part<TextBox>(last, "Word").Text = "RESTORE";
        Wait(last.RestoreAsync());

        if (last.End != RestoreEnd.Restored)
        {
            yield return "A restore that worked does not say so";
        }

        last.Close();

        if (steps.Live != 0)
        {
            yield return "An unlocked copy of a backup was left behind";
        }
    }

    private static IEnumerable<string> NewKey()
    {
        var typed = new List<string>();
        var held = false;
        RecoveryKeyBox box = null!;
        box = new RecoveryKeyBox(Key, _ => throw new ArgumentException("no printer"), text =>
        {
            typed.Add(text);
            box.Close();
            held = box.IsVisible && !Part<TextBox>(box, "Typed").IsEnabled;
            return Task.FromResult(typed.Count == 1
                ? Result.Failure(new AppError(AppErrorKind.Input, NewRecoveryKeyAction.NotTheSame))
                : Result.Success());
        });
        Show(box);
        ShellCheck.Click(Part<Button>(box, "Print"));

        if (Problem(box).Length == 0 || !Words(box).Contains(Key))
        {
            yield return "A print error does not keep the Recovery Key on the screen";
        }

        ShellCheck.Click(Part<Button>(box, "Next"));

        if (Words(box).Contains(Key))
        {
            yield return "The Recovery Key can be read while it is typed back";
        }

        Part<TextBox>(box, "Typed").Text = "WRONG1";
        Wait(box.UseAsync());

        if (box.Saved || !box.IsVisible || Problem(box) != NewRecoveryKeyAction.NotTheSame)
        {
            yield return "Wrong characters of the Recovery Key are accepted";
        }

        // DEC-52 and DEC-48.
        if (!held || !Part<TextBox>(box, "Typed").IsEnabled
            || !ReferenceEquals(FocusManager.GetFocusedElement(box), Part<TextBox>(box, "Typed")))
        {
            yield return "While the new Recovery Key is saved its box can be typed in or closed, or the keyboard is lost after it";
        }

        Part<TextBox>(box, "Typed").Text = "VWXYZ";
        Wait(box.UseAsync());

        if (!box.Saved || box.IsVisible)
        {
            yield return "The right characters do not save the Recovery Key";
        }
    }

    private static IEnumerable<string> BeforeLogin()
    {
        foreach (var act in new[] { null, "Restore a backup" })
        {
            var notice = new NoticeWindow("The data file looks damaged.", "Close", act);
            Show(notice);
            var buttons = GalleryCheck.Elements(notice).OfType<Button>().ToList();
            ShellCheck.Click(buttons[^1]);

            if (buttons.Count != (act is null ? 1 : 2) || notice.IsVisible || notice.Acted != act is not null)
            {
                yield return "The message about damaged data offers the wrong buttons";
            }
        }
    }

    private static IEnumerable<string> HoldingStill(ThemeService themes)
    {
        var window = ShellCheck.Open(themes, Role.Principal, 1366, 720);
        window.HoldStill(true);
        window.Close();

        if (!window.IsVisible || !window.IsClosingDown)
        {
            yield return "The main window can be closed while the data is replaced";
        }

        window.HoldStill(false);
        window.Close();

        if (window.IsVisible)
        {
            yield return "The main window cannot be closed after a failed restore";
        }
    }

    private static IReadOnlyList<UsbDrive> TwoDrives() =>
        [new(@"E:\", "OLD STICK (E:)", 20L << 20), new(@"F:\", "OFFICE (F:)", 12L << 30)];

    // Issue 253 (DEC-155): half a screen and the smallest window. The page scrolls down only, and nothing runs past the right edge.
    private static IEnumerable<string> HalfWidth(ThemeService themes, string disk)
    {
        foreach (var (width, height) in new[] { (683, 720), (546, 576), (540, 560) })
        {
            var (window, page) = Open(themes, new School(disk), Role.Principal, width, height);
            var scroll = (ScrollViewer)window.FindName("PageScroll");

            if (scroll.ComputedHorizontalScrollBarVisibility == Visibility.Visible || scroll.ScrollableWidth > 0.5)
            {
                yield return $"Backup at {width} wide: the page scrolls sideways";
            }

            foreach (var part in GalleryCheck.Elements(page).OfType<FrameworkElement>()
                .Where(one => one.IsVisible && one.ActualWidth > 0 && one is TextBlock or Button or ListTable)
                .Where(one => one.TranslatePoint(new Point(one.ActualWidth, 0), scroll).X > scroll.ViewportWidth + 0.5)
                .Take(5))
            {
                yield return $"Backup at {width} wide: {(part is TextBlock text ? text.Text : part.Name)} ends past the right edge";
            }

            foreach (var problem in GalleryCheck.Cut(page))
            {
                yield return $"Backup at {width} wide: {problem}";
            }

            window.Close();
        }
    }

    private static (ShellWindow Window, BackupPage Page) Open(
        ThemeService themes, School school, Role role, int width = 1366, int height = 720, bool dark = false)
    {
        var parts = new BackupParts(
            new CurrentUser(2, "Test user", role), school, school, school, school, new Rows(school), school,
            new BackupRunner(new BackupSchedule(school, school, school), school, school), new BackupWork(), school)
        {
            Restore = file => school.RestoreAsked = file,
            PrintKey = _ => true,
            StatusChanged = status => school.Shown = status,
            Drives = TwoDrives,
            AskFolder = _ => school.Answer,
            AskOtherFolder = _ =>
            {
                school.Asked++;
                return school.OtherFolder;
            },
        };
        BackupPage? page = null;
        var window = ShellCheck.Open(
            themes, role, width, height, dark, pages: at => at == PageId.Backup ? page = new BackupPage(parts) : null);
        window.Go(PageId.Backup);
        window.UpdateLayout();
        Until(() => school.Shown is not null);
        window.UpdateLayout();
        ShellCheck.Pump();
        return (window, page!);
    }

    private static RestoreWindow Window(Steps steps, string? file, Action? hold = null, Action? letGo = null) => new(
        steps, string.Empty, file, "All data on this PC is replaced by this backup. The current data is saved as a backup first.")
    {
        BeforeReplacing = () =>
        {
            hold?.Invoke();
            return Task.CompletedTask;
        },
        NotReplaced = letGo,
    };

    private static void Show(Window window)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -20000;
        window.Top = -20000;
        window.ShowInTaskbar = false;

        // Windows keeps a window no larger than the screen of the test PC.
        if (window.SizeToContent == SizeToContent.Manual && window.Content is FrameworkElement content)
        {
            content.Width = window.Width;
            content.Height = window.Height;
        }

        window.Show();
        window.UpdateLayout();
        ShellCheck.Pump();
    }

    private static IEnumerable<string> Picture(FrameworkElement picture, FrameworkElement part, string folder, string name)
    {
        picture.UpdateLayout();
        ShellCheck.Pump();
        GalleryCheck.Save(picture, 1, Path.Combine(folder, $"{name}.png"));
        return GalleryCheck.Cut(part).Select(problem => $"{name}: {problem}").ToList();
    }

    private static FrameworkElement Body(Window window) => (FrameworkElement)window.Content;

    private static SecretField Secret(FrameworkElement window) => Part<SecretField>(window, "Secret");

    private static string Problem(FrameworkElement on) => Part<MessageBar>(on, "Problem").Text;

    private static string Done(FrameworkElement on) => Part<MessageBar>(on, "Done").Text;

    private static T Part<T>(FrameworkElement on, string name) => (T)on.FindName(name);

    private static List<string> Words(FrameworkElement root) =>
        GalleryCheck.Elements(root).OfType<TextBlock>().Select(text => text.Text).ToList();

    private static void Wait(Task work)
    {
        Until(() => work.IsCompleted);
        work.GetAwaiter().GetResult();
        ShellCheck.Pump();
    }

    private static void Until(Func<bool> done)
    {
        var until = DateTime.UtcNow.AddSeconds(10);

        while (!done() && DateTime.UtcNow < until)
        {
            ShellCheck.Pump();
            Thread.Sleep(10);
        }

        if (!done())
        {
            throw new TimeoutException("The Backup page did not finish its work.");
        }
    }

    private sealed class Steps : IRestoreSteps
    {
        public string? OpenAnswer { get; set; }

        public AppError? RestoreAnswer { get; set; }

        public bool Another { get; set; }

        /// <summary>Tried while the data is being replaced.</summary>
        public Func<bool>? During { get; set; }

        public bool StayedOpen { get; private set; }

        public int Opened { get; private set; }

        public int Restored { get; private set; }

        /// <summary>Unlocked copies not yet removed.</summary>
        public int Live { get; private set; }

        public Task<Result<IOpenedBackup>> OpenAsync(string file, string secret)
        {
            Opened++;

            if (OpenAnswer is { } message)
            {
                return Task.FromResult(Result.Failure<IOpenedBackup>(new AppError(AppErrorKind.Outside, message)));
            }

            Live++;
            return Task.FromResult(Result.Success<IOpenedBackup>(new OneBackup(this)));
        }

        public Task<Result> RestoreAsync(IOpenedBackup backup)
        {
            Restored++;

            if (During is { } during)
            {
                StayedOpen = during();
                During = null;
            }

            return Task.FromResult(RestoreAnswer is { } error ? Result.Failure(error) : Result.Success());
        }

        private sealed class OneBackup(Steps steps) : IOpenedBackup
        {
            public BackupContents Contents { get; } = new(
                "Hill School (made up)", new DateTimeOffset(new DateTime(2026, 12, 24, 13, 0, 0)), "1.0.0", steps.Another);

            public void Dispose() => steps.Live--;
        }
    }

    // Only the check of the history is used here.
    private sealed class Rows(School school) : IHistoryRecords
    {
        public Result<long?> FirstBadRow() => Result.Success(school.BadRow);

        public Result<HistoryPage> Read(HistoryFilter filter, int page, HistoryAccess access) => throw new NotSupportedException();

        public Result<IReadOnlyList<HistoryUser>> Users() => throw new NotSupportedException();
    }

    // The data, the backups and the clock of a made-up school.
    private sealed class School(string folder) : IDailyData, IBackupPlace, IBackups, IUnitOfWorkFactory, IUnitOfWork,
        IHistory, ISettings, IRecoveryKeys, IClock
    {
        public SchoolManager.Application.Payroll.ISalaries Salaries => throw new NotSupportedException();

        public const string Failure = "The backup could not be saved.";

        private bool _failed;

        public string Folder { get; set; } = folder;

        /// <summary>What the user chooses when asked for a folder.</summary>
        public string? Answer { get; set; }

        public bool OtherFolder { get; set; }

        public int Asked { get; set; }

        public bool Fails { get; set; }

        /// <summary>A backup waits for it, as on a slow USB drive.</summary>
        public ManualResetEventSlim? Hold { get; set; }

        public long? BadRow { get; set; }

        public string? RestoreAsked { get; set; }

        public BackupStatus? Shown { get; set; }

        public List<(BackupKind Kind, string Folder)> Made { get; } = [];

        public DateTimeOffset UtcNow => new DateTimeOffset(new DateTime(2026, 12, 25, 10, 0, 0)).ToUniversalTime();

        public DateOnly Today => new(2026, 12, 25);

        public string OwnBackupFolder => string.Empty;

        public long DatabaseBytes => 50L << 20;

        public IHistory History => this;

        public ISettings Settings => this;

        public INumberSeries Numbers => throw new NotSupportedException();

        public IUsers Users => throw new NotSupportedException();

        public SchoolManager.Application.Payroll.IStaff Staff => throw new NotSupportedException();

        public SchoolManager.Application.Attendance.IAttendanceSetup Attendance => throw new NotSupportedException();

        public Result<BackupFacts> Read()
        {
            var last = new DateTimeOffset(new DateTime(2026, 12, 24, 13, 0, 0));
            return Result.Success(new BackupFacts(
                Folder, new TimeOnly(13, 0), 14, 12, 7, null, last, last, null, last, last, _failed));
        }

        public Result<BackupInfo> Make(BackupKind kind, string folder, CurrentUser user)
        {
            Hold?.Wait(TimeSpan.FromSeconds(10));
            Made.Add((kind, folder));
            _failed = Fails;
            return Fails
                ? Result.Failure<BackupInfo>(new AppError(AppErrorKind.Outside, Failure))
                : Result.Success(new BackupInfo(folder, 1, string.Empty));
        }

        public Result<T> Run<T>(Func<IUnitOfWork, Result<T>> work) => work(this);

        public long Add(CurrentUser user, HistoryEntry entry) => 1;

        public T Get<T>(Setting<T> setting) => setting.TryRead(Folder, out var value) ? value : default!;

        public Result Set<T>(Setting<T> setting, T value, CurrentUser user)
        {
            Folder = setting.Write(value);
            return Result.Success();
        }

        public void Commit()
        {
        }

        public void Dispose()
        {
        }

        public string NewKey() => Key;

        public Result Save(string printedKey, CurrentUser user) => Result.Success();

        public Result QuickCheck() => Result.Success();

        public Result<bool> UndoUnfinishedRestore() => Result.Success(false);

        public Result<bool> FullCheckIfDue(DateTimeOffset now) => Result.Success(false);

        public Result<IOpenedBackup> Open(string file, string secret, CurrentUser user) => throw new NotSupportedException();

        public Result Restore(IOpenedBackup backup, CurrentUser user) => throw new NotSupportedException();
    }
}
