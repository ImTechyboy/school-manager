using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Data.Backup;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Keys;
using SchoolManager.Data.Repositories;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI01_Login;
using SchoolManager.Desktop.Screens.UI03_Setup;
using SchoolManager.Desktop.Screens.UI10_Students;
using SchoolManager.Desktop.Screens.UI20_FeeSetup;
using SchoolManager.Desktop.Screens.UI42_Settings;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Licence;
using SchoolManager.Domain.Time;
using SchoolManager.Printing.Certificates;
using SchoolManager.Printing.Common;

namespace SchoolManager.Gallery;

/// <summary>
/// TEST-061 and TEST-063: the wizard of UI-03 on real, locked data in a folder of its own. The licence key
/// pair is made here for one run, and is never saved or shown.
/// </summary>
internal static class SetupCheck
{
    private const string SchoolName = "Test School (made up)";
    private const string Password = "test-password-1";
    private const string BackupPassword = "test-backup-1";
    private const int LicenceTab = 7;

    public static IEnumerable<string> Run(ThemeService themes, string folder)
    {
        themes.Apply(AppTheme.Light);
        var problems = new List<string>();

        using (var pc = new Pc())
        {
            problems.AddRange(OnlyDefaults(themes, pc, folder));
        }

        using (var pc = new Pc())
        {
            problems.AddRange(Skipped(themes, pc, folder));
        }

        using (var pc = new Pc())
        {
            problems.AddRange(Again(pc, folder));
        }

        themes.Apply(AppTheme.Light);
        return problems;
    }

    // TEST-061. Only what has no default is typed. Setup is closed once on the way.
    private static IEnumerable<string> OnlyDefaults(ThemeService themes, Pc pc, string folder)
    {
        var problems = new List<string>();
        var setup = SetupWindow.ForNewPc(pc.Data, pc.PublicKey, pc.Open, () => Task.FromResult(Result.Success()));
        Show(setup);
        Type(setup, "LicenceName", SchoolName);
        Type(setup, "LicenceKey", LicenceKey.Create("Another School", pc.Signer));
        ShellCheck.Click(ShellCheck.Part<Button>(setup, "Next"));
        Rest(setup);

        if (setup.Step != SetupStep.Licence || !pc.Data.IsNewPc()
            || setup.Forms[0].Problem != SaveLicenceAction.WrongKey)
        {
            problems.Add("Step 1 goes on with a key for another school");
        }

        // No picture holds a key, not even one of a made-up pair.
        Type(setup, "LicenceKey", string.Empty);
        problems.AddRange(Look(setup, folder, "1-licence"));
        themes.Apply(AppTheme.Dark);
        problems.AddRange(Look(setup, folder, "1-licence-dark"));
        themes.Apply(AppTheme.Light);
        Type(setup, "LicenceKey", LicenceKey.Create(SchoolName, pc.Signer));
        Next(setup, SetupStep.School, problems);
        problems.AddRange(Look(setup, folder, "2-school"));

        if (FeeSetupCheck.Named<TextBox>(Body(setup), "SchoolName") is not { Text: SchoolName, IsEnabled: false })
        {
            problems.Add("Step 2 does not keep the name of step 1");
        }

        Type(setup, "Address", "12 Station Road");
        Next(setup, SetupStep.Years, problems);
        problems.AddRange(Look(setup, folder, "3-years"));
        Next(setup, SetupStep.Principal, problems);
        problems.AddRange(Look(setup, folder, "4-principal"));
        Type(setup, "PrincipalName", "Test principal");
        Type(setup, "PrincipalUsername", "principal");
        Secret(setup, "PrincipalPassword", Password);
        Secret(setup, "PrincipalPin", "2468");
        Next(setup, SetupStep.Safety, problems);
        problems.AddRange(Safety(themes, setup, pc, folder));

        // Closed here, and started again as the app does it.
        setup.Close();
        var progress = pc.Parts().Setup.ReadProgress().Value;
        var session = pc.Parts().Login.LogIn("principal", Password).Value;

        if (setup.IsVisible || setup.Finished || setup.Session?.User.Role != Role.Principal
            || progress.Next != SetupStep.Classes)
        {
            problems.Add("Closing setup after step 5 does not keep its place");
        }

        setup = SetupWindow.ToGoOn(pc.Parts(), progress, session);
        Show(setup);
        problems.AddRange(Look(setup, folder, "6-classes"));

        // Back shows what is there, and Next goes on without asking for it again.
        ShellCheck.Click(ShellCheck.Part<Button>(setup, "Back"));
        Rest(setup);
        problems.AddRange(Look(setup, folder, "5-safety-done"));
        Next(setup, SetupStep.Classes, problems);
        Next(setup, SetupStep.Fees, problems);
        problems.AddRange(Look(setup, folder, "7-fee-types"));
        ShellCheck.Click(ShellCheck.Part<Button>(setup, "Next"));
        Rest(setup);
        var amounts = GalleryCheck.Elements(Body(setup)).OfType<MoneyBox>().ToList();

        if (amounts.Count == 0 || setup.Forms is not [ClassAmountsForm])
        {
            problems.Add("The class amounts do not come after the fee types: " + setup.Forms[0].Problem);
            setup.AskToLeave = () => true;
            setup.Close();
            return problems;
        }

        amounts[0].Amount = Money.FromRupees(1500);
        problems.AddRange(Look(setup, folder, "7-class-amounts"));
        Next(setup, SetupStep.Payments, problems);
        problems.AddRange(Look(setup, folder, "8-payments"));
        Next(setup, SetupStep.Printing, problems);
        problems.AddRange(Look(setup, folder, "9-printing"));
        Next(setup, SetupStep.Finish, problems);
        problems.AddRange(Look(setup, folder, "10-finish"));
        ShellCheck.Click(ShellCheck.Part<Button>(setup, "Next"));
        Rest(setup);

        if (!setup.Finished || setup.IsVisible || setup.StudentsAsked is not null)
        {
            problems.Add("Go to Home does not end setup");
        }

        problems.AddRange(Saved(pc, session.User));

        // Home then opens for the principal, with no card, and Settings has the Licence section.
        var page = new SettingsPage(pc.Parts().Settings, session.User);
        var shell = ShellCheck.Open(themes, Role.Principal, 1080, 560, pages: at => at == PageId.Settings ? page : null);

        if (shell.Current != PageId.Home)
        {
            problems.Add("The main window does not open on Home");
        }

        shell.Go(PageId.Settings);
        shell.UpdateLayout();
        GalleryCheck.Elements(page).OfType<SegmentedChoice>().Single().SelectedIndex = LicenceTab;
        shell.UpdateLayout();
        var licence = SettingsCheck.Shown<LicenceSection>(page);
        SettingsCheck.Until(() => licence.IsReady);
        shell.UpdateLayout();
        GalleryCheck.Save((FrameworkElement)shell.Content, 1, Path.Combine(folder, "setup-licence-settings.png"));
        problems.AddRange(GalleryCheck.Cut(licence).Select(problem => $"Licence in Settings: {problem}"));

        if (FeeSetupCheck.Named<TextBox>(licence, "LicenceKey").Text.Length > 0
            || !SettingsCheck.Words(licence).Contains($"✓ The licence key for {SchoolName} is entered and works."))
        {
            problems.Add("The Licence section shows the key, or does not say that it works");
        }

        shell.Close();
        return problems;
    }

    // TEST-063, and the way through step 5.
    private static List<string> Safety(ThemeService themes, SetupWindow setup, Pc pc, string folder)
    {
        var problems = new List<string>();
        var step = setup.Forms.OfType<SafetyStep>().Single();
        var words = SettingsCheck.Words(step);

        if (!words.Contains(SafetyStep.BothLost) || !words.Contains(SafetyStep.WindowsPassword))
        {
            problems.Add("Step 5 does not show the Recovery Key warning and the Windows password reminder");
        }

        // BUG-169: shown a second time, it says that a sheet printed before is of no use.
        if (words.Contains(SafetyStep.OldSheet))
        {
            problems.Add("Step 5 speaks of an old sheet the first time it is shown");
        }

        ShellCheck.Click(ShellCheck.Part<Button>(setup, "Back"));
        Rest(setup);
        Next(setup, SetupStep.Safety, problems);
        step = setup.Forms.OfType<SafetyStep>().Single();

        if (!SettingsCheck.Words(step).Contains(SafetyStep.OldSheet))
        {
            problems.Add("After Back, step 5 does not say that a sheet printed before is of no use");
        }

        var key = FeeSetupCheck.Named<TextBlock>(step, "RecoveryKey");
        var code = FeeSetupCheck.Named<TextBlock>(step, "ResetCode");
        var (recovery, reset) = (key.Text, code.Text);

        // The codes of this run open nothing that is kept, but a picture still shows made-up ones.
        (key.Text, code.Text) = ("AAAA-BBBB-CCCC-DDDD-EEEE-FFFF-GGGG-HHHH-JJJJ-KKKK-MMMM-NNNN-PPPP", "QQQQ-RRRR-SSSS");
        problems.AddRange(Look(setup, folder, "5-safety"));
        themes.Apply(AppTheme.Dark);
        problems.AddRange(Look(setup, folder, "5-safety-dark"));
        themes.Apply(AppTheme.Light);
        (key.Text, code.Text) = (recovery, reset);

        Refused(string.Empty, SaveSafetyAction.ShortPassword);
        Secret(setup, "BackupPassword", BackupPassword);
        Refused("different passwords", "The two backup passwords are not the same. Type them again.");
        Secret(setup, "BackupPasswordAgain", BackupPassword);
        Refused("no paper", SaveSafetyAction.NotOnPaper);

        var file = Path.Combine(pc.Root, "sheet.pdf");
        step.AskFile = () => file;
        ShellCheck.Click(FeeSetupCheck.Named<Button>(step, "SavePdf"));
        SettingsCheck.Until(() => step.Message.Length > 0);

        if (step.Message != SafetyStep.MovePdf || !File.Exists(file))
        {
            problems.Add($"The sheet is not saved as a PDF, or the warning to move it is missing: {step.Problem}");
        }

        // The first Next hides the codes. Then only the right characters go on.
        ShellCheck.Click(ShellCheck.Part<Button>(setup, "Next"));
        Rest(setup);

        if (SettingsCheck.Words(step).Contains(recovery) || SettingsCheck.Words(step).Contains(reset))
        {
            problems.Add("The codes are still shown while part of the key is typed back");
        }

        if (System.Windows.Input.FocusManager.GetFocusedElement(setup) != FeeSetupCheck.Named<TextBox>(step, "TypedBack"))
        {
            problems.Add("The keyboard is not on the box for the 6 characters");
        }

        problems.AddRange(Look(setup, folder, "5-safety-type-back"));
        Type(setup, "TypedBack", "ZZZZZZ");
        Refused("wrong characters", NewRecoveryKeyAction.NotTheSame);
        Type(setup, "TypedBack", recovery[^7..]);
        Next(setup, SetupStep.Classes, problems);

        if (!pc.Has("password.json") || !pc.Has("recovery.json"))
        {
            problems.Add("Step 5 does not save the protected key copies");
        }

        return problems;

        void Refused(string when, string message)
        {
            ShellCheck.Click(ShellCheck.Part<Button>(setup, "Next"));
            Rest(setup);

            if (setup.Step != SetupStep.Safety || step.Problem != message)
            {
                problems.Add($"Step 5 with {when} says \"{step.Problem}\"");
            }
        }
    }

    private static IEnumerable<string> Saved(Pc pc, CurrentUser user)
    {
        var parts = pc.Parts();
        var school = parts.Settings.School.Read().Value.Profile;
        var classes = parts.Settings.Classes.ReadClasses().Value;
        var fees = new ReadFeeAmountsAction(parts.Settings.Fees).RunAsync(user);
        SettingsCheck.Until(() => fees.IsCompleted);
        var plans = fees.Result.Value.Plans;

        if (school.Name != SchoolName || school.Address != "12 Station Road")
        {
            yield return "The school is not saved";
        }

        var used = classes.Classes.Where(level => level.Used).ToList();

        if (used.Count == 0 || classes.Sections.Count != used.Count || classes.Sections.Any(section => section.Name != "A"))
        {
            yield return $"The classes do not have one section A each: {used.Count} classes, {classes.Sections.Count} sections";
        }

        if (plans is not [{ Amount: var amount, Timing.DueDay: 10 }] || amount != Money.FromRupees(1500))
        {
            yield return $"The fee amounts are not saved: {plans.Count}";
        }

        if (parts.Setup.ReadYears().Value is not { StartMonth: 4, FeesFrom: { } from }
            || from != new DateOnly(parts.Settings.Clock.Today.Year, parts.Settings.Clock.Today.Month, 1))
        {
            yield return "Fees do not start from this month";
        }

        if (parts.Setup.ReadProgress().Value is not { Next: null, Skipped.Count: 0 })
        {
            yield return "Setup is not saved as finished";
        }
    }

    // Steps 6 to 9 skipped, then finished from the card on Home. And step 1's other ways out.
    private static IEnumerable<string> Skipped(ThemeService themes, Pc pc, string folder)
    {
        var problems = new List<string>();
        var first = SetupWindow.ForNewPc(pc.Data, pc.PublicKey, pc.Open);
        Show(first);
        ShellCheck.Click(FeeSetupCheck.Named<Button>(Body(first), "Restore"));

        if (first.IsVisible || !first.RestoreAsked || first.Finished)
        {
            problems.Add("Restore a backup on step 1 does the wrong thing");
        }

        // BUG-223 and BUG-227: it says what it is doing, and keeps the keyboard if it fails.
        var opening = new TaskCompletionSource<Result>();
        first = SetupWindow.ForNewPc(pc.Data, pc.PublicKey, pc.Open, () => opening.Task);
        Show(first);
        var practice = FeeSetupCheck.Named<Button>(Body(first), "Practice");
        practice.Focus();
        ShellCheck.Click(practice);
        ShellCheck.Pump();
        var said = LoginCheck.Says(first, PracticeMode.GettingReady);
        opening.SetResult(Result.Failure(new AppError(AppErrorKind.Outside, "The disk is full.")));
        ShellCheck.Pump();

        if (!said || LoginCheck.Says(first, PracticeMode.GettingReady) || !first.IsVisible || first.PracticeAsked
            || System.Windows.Input.FocusManager.GetFocusedElement(first) != practice)
        {
            problems.Add("Step 1 does not say that Practice mode is being made, or does not come back from a failure");
        }

        first.AskToLeave = () => true;
        first.Close();

        // TASK-048: it ends setup without writing anything to the school.
        first = SetupWindow.ForNewPc(pc.Data, pc.PublicKey, pc.Open, () => Task.FromResult(Result.Success()));
        Show(first);
        ShellCheck.Click(FeeSetupCheck.Named<Button>(Body(first), "Practice"));
        ShellCheck.Pump();

        if (first.IsVisible || !first.PracticeAsked || first.Finished || !pc.Data.IsNewPc())
        {
            problems.Add("Try Practice mode on step 1 does the wrong thing");
        }

        first = SetupWindow.ForNewPc(pc.Data, pc.PublicKey, pc.Open);
        Show(first);
        Type(first, "LicenceName", SchoolName);
        var asked = 0;
        first.AskToLeave = () => asked++ > 0;
        first.Close();
        var stayed = first.IsVisible;
        first.Close();

        if (!stayed || first.IsVisible || first.RestoreAsked || asked != 2)
        {
            problems.Add("Closing setup does not ask about what was typed");
        }

        problems.AddRange(LeaveTyped(pc));

        var user = pc.UntilClasses();
        var parts = pc.Parts() with { Setup = new FinishFailsOnce(pc.Parts().Setup) };
        var setup = SetupWindow.ToGoOn(parts, parts.Setup.ReadProgress().Value, new Session(user, "principal", false));
        Show(setup);

        foreach (var next in new[] { SetupStep.Fees, SetupStep.Payments, SetupStep.Printing, SetupStep.Finish })
        {
            ShellCheck.Click(ShellCheck.Part<Button>(setup, "Skip"));
            Rest(setup);

            if (setup.Step != next)
            {
                problems.Add($"Skip goes to {setup.Step} and not {next}");
            }
        }

        problems.AddRange(Look(setup, folder, "10-finish-skipped"));
        var ways = new[] { "ImportStudents", "AddStudent" }
            .Select(name => FeeSetupCheck.Named<Button>((FrameworkElement)setup.Content, name)).ToList();

        if (!ways.TrueForAll(button => button.IsEnabled))
        {
            problems.Add("Import students and Add a student are off in the last step of setup");
        }

        // BUG-128: a press that did not end setup is forgotten.
        ShellCheck.Click(ways[1]);
        Rest(setup);

        if (setup.Finished || setup.StudentsAsked is not null)
        {
            problems.Add("Add a student is still asked for after setup could not be saved");
        }

        // It ends setup like Go to Home, and says what the app opens then.
        ShellCheck.Click(ways[0]);
        Rest(setup);
        var progress = pc.Parts().Setup.ReadProgress().Value;

        if (setup.StudentsAsked != StudentsPart.Import)
        {
            problems.Add("Import students in the last step of setup does not ask for the import");
        }

        if (!setup.Finished || progress is not { Next: null, Skipped.Count: 4 })
        {
            problems.Add("Skipped steps are not remembered");
        }

        var pressed = false;
        var shell = ShellCheck.Open(themes, Role.Principal, 1080, 560,
            pages: at => at == PageId.Home ? new FinishSetupCard(progress.Skipped, () => pressed = true) : null);
        shell.UpdateLayout();
        GalleryCheck.Save((FrameworkElement)shell.Content, 1, Path.Combine(folder, "setup-home-card.png"));
        ShellCheck.Click(FeeSetupCheck.Named<Button>((FrameworkElement)shell.Content, "FinishSetup"));

        if (!pressed)
        {
            problems.Add("Finish setup on Home does nothing");
        }

        shell.Close();
        var rest = SetupWindow.ForSkipped(pc.Parts(), progress, user);
        Show(rest);

        // One page for each step, and two for Fees.
        for (var pages = 0; pages < 5 && rest.IsVisible; pages++)
        {
            ShellCheck.Click(ShellCheck.Part<Button>(rest, "Next"));
            Rest(rest);
        }

        if (!rest.Finished || pc.Parts().Setup.ReadProgress().Value.Skipped.Count > 0)
        {
            problems.Add($"The skipped steps cannot be finished from Home: it stops at {rest.Step}");
            rest.AskToLeave = () => true;
            rest.Close();
        }

        return problems;
    }

    // BUG-239 (DEC-103): going to Practice mode or a restore with a name or key typed asks first. Stay keeps all.
    private static IEnumerable<string> LeaveTyped(Pc pc)
    {
        const string Practice = "Going to Practice mode clears what you typed. Go on?";
        const string Restore = "Restoring a backup clears what you typed. Go on?";
        var problems = new List<string>();

        // (what is typed, the button, the question, the answer)
        var cases = new (string Box, string Typed, string Button, string Question, bool GoOn)[]
        {
            ("LicenceName", SchoolName, "Practice", Practice, false),
            ("LicenceName", SchoolName, "Practice", Practice, true),
            ("LicenceKey", "ABCD-EFGH", "Practice", Practice, false),
            ("LicenceKey", "ABCD-EFGH", "Practice", Practice, true),
            ("LicenceName", SchoolName, "Restore", Restore, false),
            ("LicenceName", SchoolName, "Restore", Restore, true),
            ("LicenceKey", "ABCD-EFGH", "Restore", Restore, false),
            ("LicenceKey", "ABCD-EFGH", "Restore", Restore, true),
        };

        foreach (var (box, typed, button, question, goOn) in cases)
        {
            var name = $"{button} with {box} typed, {(goOn ? "Go on" : "Stay")}";
            var opened = 0;
            var window = SetupWindow.ForNewPc(
                pc.Data, pc.PublicKey, pc.Open, () => { opened++; return Task.FromResult(Result.Success()); });
            var asked = new List<string>();
            window.AskToGo = text =>
            {
                asked.Add(text);
                return goOn;
            };
            Show(window);
            Type(window, box, typed);
            ShellCheck.Click(FeeSetupCheck.Named<Button>(Body(window), button));
            ShellCheck.Pump();

            if (!asked.SequenceEqual([question]))
            {
                problems.Add($"{name}: asked {asked.Count} times: \"{string.Join(" / ", asked)}\"");
            }

            var went = button == "Practice" ? window.PracticeAsked && opened == 1 : window.RestoreAsked;

            if (goOn)
            {
                if (window.IsVisible || !went)
                {
                    problems.Add($"{name}: it does not go on");
                }
            }
            else
            {
                if (!window.IsVisible || window.PracticeAsked || window.RestoreAsked || opened != 0
                    || FeeSetupCheck.Named<TextBox>(Body(window), box).Text != typed)
                {
                    problems.Add($"{name}: Stay does not leave the window and what was typed as they were");
                }

                window.AskToLeave = () => true;
                window.Close();
            }
        }

        // Nothing typed, or only spaces: no question.
        foreach (var typed in new[] { string.Empty, "   " })
        {
            var window = SetupWindow.ForNewPc(
                pc.Data, pc.PublicKey, pc.Open, () => Task.FromResult(Result.Success()));
            var asked = 0;
            window.AskToGo = _ => asked++ >= 0;
            Show(window);
            Type(window, "LicenceName", typed);
            ShellCheck.Click(FeeSetupCheck.Named<Button>(Body(window), "Practice"));
            ShellCheck.Pump();

            if (asked != 0 || window.IsVisible || !window.PracticeAsked)
            {
                problems.Add($"Practice mode with \"{typed}\" typed asks, or does not open");
            }
        }

        return problems;
    }

    // TEST-250 (DEC-76): the login of an unfinished setup, when the password was forgotten.
    private static List<string> Again(Pc pc, string folder)
    {
        var problems = new List<string>();
        var parts = pc.UntilSafety();
        var codes = new RecoveryCodeService(parts.Settings.Work, parts.Settings.Clock);
        var plain = EntryWindow.ForLogin(parts.Login, codes, (_, _, _) => true);
        LoginCheck.Show(plain);

        if (((LoginView)plain.View!).OffersStartAgain)
        {
            problems.Add("Start setup again is offered where it may not be");
        }

        plain.Close();
        var window = EntryWindow.ForLogin(parts.Login, codes, (_, _, _) => true, new StartSetupAgainAction(pc.Data).RunAsync);
        LoginCheck.Show(window);
        var view = (LoginView)window.View!;
        window.UpdateLayout();
        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "setup-start-again.png"));
        problems.AddRange(GalleryCheck.Cut((FrameworkElement)window.Content).Select(problem => $"Start setup again: {problem}"));
        var button = GalleryCheck.Elements(view).OfType<Button>().Single(part => part.Name == "StartAgain");

        // "Keep them" changes nothing.
        window.AskToStartAgain = () => false;
        ShellCheck.Click(button);
        ShellCheck.Pump();

        if (!window.IsVisible || window.StartedAgain || pc.Data.IsNewPc())
        {
            problems.Add("Start setup again does not wait for the answer");
        }

        // A key copy that came meanwhile: refused, and the login stays.
        var copy = Path.Combine(pc.Root, "keys", "password.json");
        File.WriteAllText(copy, "{}");
        window.AskToStartAgain = () => true;
        button.Focus();
        ShellCheck.Click(button);
        SettingsCheck.Until(() => view.Trouble.Length > 0);

        if (view.Trouble != StartSetupAgainAction.TooLate || !window.IsVisible || pc.Data.IsNewPc()
            || System.Windows.Input.FocusManager.GetFocusedElement(window) != button)
        {
            problems.Add($"Start setup again is not refused after a key copy was saved: {view.Trouble}");
        }

        File.Delete(copy);
        ShellCheck.Click(button);
        SettingsCheck.Until(() => !window.IsVisible);

        if (window.IsVisible || !window.StartedAgain || window.Session is not null || !pc.Data.IsNewPc())
        {
            problems.Add($"Start setup again does not remove the unfinished school: {view.Trouble}");
        }

        return problems;
    }

    private static void Next(SetupWindow setup, SetupStep step, List<string> problems)
    {
        ShellCheck.Click(ShellCheck.Part<Button>(setup, "Next"));
        Rest(setup);

        if (setup.Step != step)
        {
            // Nothing after this can work.
            throw new InvalidOperationException(
                $"Setup stays at {setup.Step} and does not go to {step}: "
                + string.Join(' ', setup.Forms.Select(form => form.Problem).Append(ShellCheck.Part<MessageBar>(setup, "Problem").Text)) + ' '
                + string.Join(' ', problems));
        }
    }

    private static StackPanel Body(SetupWindow setup) => ShellCheck.Part<StackPanel>(setup, "Body");

    private static void Rest(SetupWindow setup)
    {
        // A step that makes the school's data (the key, the file) can take more than the 10 seconds of Until on a busy runner (as in Issue 251):
        // wait for it up to 60 seconds. A step that never ends is still stopped, by this wait and then by Until.
        var until = DateTime.UtcNow.AddSeconds(60);

        while (setup.IsBusy && DateTime.UtcNow < until)
        {
            ShellCheck.Pump();
            Thread.Sleep(10);
        }

        SettingsCheck.Until(() => !setup.IsBusy);
        setup.UpdateLayout();
    }

    private static void Type(SetupWindow setup, string box, string text) =>
        FeeSetupCheck.Named<TextBox>(Body(setup), box).Text = text;

    private static void Secret(SetupWindow setup, string box, string text) =>
        FeeSetupCheck.Named<SecretField>(Body(setup), box).Type(text);

    // At the smallest size of the window.
    private static IEnumerable<string> Look(SetupWindow setup, string folder, string name)
    {
        setup.UpdateLayout();
        ShellCheck.Pump();
        GalleryCheck.Save((FrameworkElement)setup.Content, 1, Path.Combine(folder, $"setup-{name}.png"));

        if (ShellCheck.Part<ScrollViewer>(setup, "Scroll").ScrollableWidth > 0.5)
        {
            yield return $"setup {name}: too wide";
        }

        foreach (var problem in GalleryCheck.Cut((FrameworkElement)setup.Content))
        {
            yield return $"setup {name}: {problem}";
        }
    }

    private static void Show(SetupWindow window)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -20000;
        window.Top = -20000;
        window.ShowInTaskbar = false;
        var content = (FrameworkElement)window.Content;
        content.Width = 1080;
        content.Height = 560;
        content.HorizontalAlignment = HorizontalAlignment.Left;
        content.VerticalAlignment = VerticalAlignment.Top;
        window.Show();
        ShellCheck.Pump();
        Rest(window);
    }

    /// <summary>The first try to end setup fails, as on a full disk.</summary>
    private sealed class FinishFailsOnce(ISetupStore store) : ISetupStore
    {
        private bool _failed;

        public Result<SetupProgress> ReadProgress() => store.ReadProgress();

        public Result<SchoolYears> ReadYears() => store.ReadYears();

        public Result SaveYears(AcademicYear year, SchoolYears years, CurrentUser user) => store.SaveYears(year, years, user);

        public Result Finish(CurrentUser user)
        {
            if (_failed)
            {
                return store.Finish(user);
            }

            _failed = true;
            return Result.Failure(new AppError(AppErrorKind.Outside, "The disk is full."));
        }
    }

    /// <summary>A PC with nothing on it, in a folder that is deleted afterwards.</summary>
    private sealed class Pc : IDisposable
    {
        private readonly SystemClock _clock = new();
        private readonly List<Task> _running = [];
        private SetupParts? _parts;

        public Pc()
        {
            Data = new PcData(
                new SchoolFiles(
                    Path.Combine(Root, "data", "school.db"), Path.Combine(Root, "keys"), Path.Combine(Root, "backups")),
                new DpapiProtector(), "1.0.0", _clock);
        }

        public string Root { get; } = Directory.CreateTempSubdirectory("setup-check-").FullName;

        public PcData Data { get; }

        public ECDsa Signer { get; } = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        public string PublicKey => Convert.ToBase64String(Signer.ExportSubjectPublicKeyInfo());

        public bool Has(string key) => File.Exists(Path.Combine(Root, "keys", key));

        public SetupParts? Open() => new StartupCheck(Data, _clock).Run(() => false).State == StartState.Ready ? Parts() : null;

        public SetupParts Parts()
        {
            var database = Data.Database!;
            var work = new UnitOfWorkFactory(database, _clock);
            var setup = new SetupStore(database, _clock);
            var classes = new ClassStore(database, _clock);

            return _parts ??= new SetupParts(
                setup, Data, Data, new RecoverySheetPrinter(new PrinterService()), Data.OwnBackupFolder,
                new LoginService(work, _clock),
                new SettingsParts(
                    classes, classes, new SchoolStore(database, _clock), new HolidayStore(database, _clock), work,
                    new PcSettingsFile(Path.Combine(Root, "pc.json")), new TestPagePrinter(new PrinterService()),
                    new FeeSetupStore(database, _clock), new FeePercents(_clock), _clock, setup, new HistoryRepository(database))
                {
                    PublicKey = PublicKey,
                });
        }

        /// <summary>Steps 1 to 4 without the screens.</summary>
        public SetupParts UntilSafety()
        {
            Must(new StartSchoolAction(Data, PublicKey).RunAsync(SchoolName, LicenceKey.Create(SchoolName, Signer)));
            var parts = Open()!;
            var (work, clock) = (parts.Settings.Work, parts.Settings.Clock);
            Must(new RecordStepAction(work).RunAsync(Setup.FirstUser, SetupStep.School, skipped: false));
            Must(new SaveYearsAction(parts.Setup, clock).RunAsync(
                Setup.FirstUser, new SchoolYears(4, new DateOnly(clock.Today.Year, clock.Today.Month, 1))));
            Must(new AddFirstPrincipalAction(work).RunAsync(Setup.FirstUser, "Test principal", "principal", Password, "2468"));
            return parts;
        }

        /// <summary>Steps 1 to 5.</summary>
        public CurrentUser UntilClasses()
        {
            var parts = UntilSafety();
            var clock = parts.Settings.Clock;
            var user = parts.Login.LogIn("principal", Password).Value.User;
            var safety = new SaveSafetyAction(parts.Safety, parts.Keys, parts.Sheet, clock);
            var codes = safety.Make(user).Value;
            Must(safety.SavePdfAsync(SchoolName, codes, Path.Combine(Root, "sheet.pdf")));
            Must(safety.SaveAsync(user, codes, codes.RecoveryKey[^7..], BackupPassword, parts.BackupFolder));
            return user;
        }

        public void Dispose()
        {
            // Work that a check gave up waiting for can still be running (step 1 makes the data in the background and
            // holds school.db.setup open until it is done). Its folder is not removed, nor its key disposed, before that.
            FinishWork();
            Data.Dispose();
            Signer.Dispose();
            DeleteRoot();
        }

        // Waits for the work that was started, with the window's messages pumped (the work continues on the window's thread). Before the
        // result is read, it gives a slow step its time. When the Pc is thrown away after a check gave up, it lets the check's own
        // error be the one that is reported, not a locked file.
        private void FinishWork()
        {
            var until = DateTime.UtcNow.AddSeconds(60);

            while (_running.Exists(work => !work.IsCompleted) && DateTime.UtcNow < until)
            {
                ShellCheck.Pump();
                Thread.Sleep(10);
            }

            if (_running.Exists(work => !work.IsCompleted))
            {
                GalleryCheck.Note("SetupCheck: background work was still running after 60 seconds");
            }
        }

        // A key file or the data written a moment ago can still be open on a busy runner: wait for it, up to 10 seconds.
        // A folder that stays locked, or any other error, is still raised, and says which files stayed.
        private void DeleteRoot()
        {
            const int Tries = 50;

            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    Directory.Delete(Root, recursive: true);
                    return;
                }
                catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
                {
                    if (attempt >= Tries)
                    {
                        throw new IOException(
                            $"SetupCheck: the temp folder was still in use after {Tries} tries of 200 ms ({problem.GetType().Name}). Left: {Left()}",
                            problem);
                    }

                    // Written to progress.txt, so a retry never passes without a trace. Only the kind of error, not its text (it names a key file).
                    // The first try and then every tenth, so that a long wait does not fill the file.
                    if (attempt == 1 || attempt % 10 == 0)
                    {
                        GalleryCheck.Note($"SetupCheck: the temp folder was still in use ({problem.GetType().Name}), try {attempt + 1} of {Tries}");
                    }

                    Thread.Sleep(200);
                }
            }
        }

        // The names of what is still there, for the error. Key files are only counted, because their names hold the Windows user.
        private string Left()
        {
            try
            {
                var files = Directory.Exists(Root) ? Directory.GetFiles(Root, "*", SearchOption.AllDirectories) : [];
                var keys = files.Count(file => Path.GetFileName(Path.GetDirectoryName(file)) == "keys");
                var others = files.Where(file => Path.GetFileName(Path.GetDirectoryName(file)) != "keys")
                    .Select(file => Path.GetRelativePath(Root, file));
                return $"{string.Join(", ", others)}{(keys > 0 ? $" and {keys} key file(s)" : string.Empty)}";
            }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
            {
                return "(could not be listed)";
            }
        }

        // What a check waits for here is also waited for when the Pc is thrown away, even if the check gave up on it.
        private void Must(Task<Result> work)
        {
            _running.Add(work);

            // Step 1 and the saves can take more than the 10 seconds of Until on a busy runner: wait for the work first (up to 60 seconds,
            // the watchdog of the Gallery stops a check that hangs), and then take its result.
            FinishWork();
            SettingsCheck.Until(() => work.IsCompleted);

            if (!work.Result.IsSuccess)
            {
                throw new InvalidOperationException(work.Result.Error!.Message);
            }
        }
    }
}
