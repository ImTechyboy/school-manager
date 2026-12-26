using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI10_Students;
using SchoolManager.Desktop.Screens.UI20_FeeSetup;
using SchoolManager.Desktop.Screens.UI21_AutoFill;
using SchoolManager.Desktop.Screens.UI42_Settings;
using SchoolManager.Desktop.Shell;

namespace SchoolManager.Desktop.Screens.UI03_Setup;

/// <summary>Where UI-03 reads and saves, once the school's data is there.</summary>
public sealed record SetupParts(
    ISetupStore Setup, ISafetyStore Safety, IRecoveryKeys Keys, IRecoverySheet Sheet, string BackupFolder,
    LoginService Login, SettingsParts Settings);

/// <summary>
/// UI-03: ten steps, one at a time. Each is saved before the next one is shown, so setup goes on where
/// it was after the window was closed or the power went.
/// </summary>
public partial class SetupWindow : Window
{
    private readonly INewSchool? _pc;
    private readonly string _publicKey;
    private readonly Func<SetupParts?>? _open;
    private Func<Task<Result>>? _openPractice;
    private readonly IReadOnlyList<SetupStep> _steps;
    private readonly HashSet<SetupStep> _saved = [];
    private readonly HashSet<SetupStep> _skipped = [];
    private SetupParts? _parts;
    private CurrentUser _user;
    private int _step;
    private int _page;
    private bool _sheetMayExist;
    private bool _busy;
    private bool _closeNow;

    private SetupWindow(
        SetupParts? parts, SetupProgress? progress, CurrentUser user, IReadOnlyList<SetupStep> steps,
        INewSchool? pc, string publicKey, Func<SetupParts?>? open)
    {
        _parts = parts;
        _user = user;
        _steps = steps;
        _pc = pc;
        _publicKey = publicKey;
        _open = open;
        InitializeComponent();
        ScreenFit.Attach(this);

        if (progress is not null)
        {
            _skipped.UnionWith(progress.Skipped);
            _saved.UnionWith(Enum.GetValues<SetupStep>()
                .Where(step => (progress.Next is null || step < progress.Next) && !_skipped.Contains(step)));
            _step = Math.Max(0, steps.ToList().IndexOf(progress.Next ?? steps[0]));
            _sheetMayExist = progress.Next == SetupStep.Safety;
        }

        Next.Click += async (_, _) => await NextAsync();
        Skip.Click += async (_, _) => await SkipAsync();
        Back.Click += async (_, _) => await BackAsync();
        Loaded += async (_, _) => await ShowAsync();
    }

    /// <summary>The principal, from step 4 on.</summary>
    public Session? Session { get; private set; }

    /// <summary>"Restore a backup" was pressed on step 1.</summary>
    public bool RestoreAsked { get; private set; }

    /// <summary>"Try Practice mode" was pressed, and the practice school is open.</summary>
    public bool PracticeAsked { get; private set; }

    /// <summary>True once the last step is done.</summary>
    public bool Finished { get; private set; }

    /// <summary>What to open on the Students page once setup is finished. Null for Home.</summary>
    public StudentsPart? StudentsAsked { get; private set; }

    public SetupStep Step => _steps[_step];

    /// <summary>The forms on the page.</summary>
    public IReadOnlyList<SettingsSection> Forms => Body.Children.OfType<SettingsSection>().ToList();

    /// <summary>True while a page is read or saved.</summary>
    public bool IsBusy => _busy;

    /// <summary>Asked before a page is left with changes not saved. Screen checks answer here.</summary>
    public Func<bool>? AskToLeave { get; set; }

    /// <summary>
    /// Asked, with the question, before step 1 is left for Practice mode or a restore with something typed (DEC-103).
    /// True is Go on. Screen checks answer here.
    /// </summary>
    public Func<string, bool>? AskToGo { get; set; }

    private bool HasUnsaved => Forms.Any(form => form.HasUnsavedWork);

    private bool IsLastStep => _step + 1 == _steps.Count;

    /// <summary>A PC with no school yet.</summary>
    /// <param name="open">Opens the data that step 1 has made. Null if that did not work.</param>
    /// <param name="openPractice">Opens the practice school. Without it, "Try Practice mode" is off.</param>
    public static SetupWindow ForNewPc(
        INewSchool pc, string publicKey, Func<SetupParts?> open, Func<Task<Result>>? openPractice = null) =>
        new(null, null, Setup.FirstUser, Enum.GetValues<SetupStep>(), pc, publicKey, open)
        {
            _openPractice = openPractice,
        };

    /// <summary>Goes on with a setup that was not finished.</summary>
    /// <param name="session">Whoever logged in. Null only while the school has no principal.</param>
    public static SetupWindow ToGoOn(SetupParts parts, SetupProgress progress, Session? session)
    {
        ArgumentNullException.ThrowIfNull(parts);

        return new(
            parts, progress, session?.User ?? Setup.FirstUser, Enum.GetValues<SetupStep>(), null,
            parts.Settings.PublicKey, null)
        {
            Session = session,
        };
    }

    /// <summary>Only the steps that were skipped, from the card on Home.</summary>
    public static SetupWindow ForSkipped(SetupParts parts, SetupProgress progress, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(progress);

        return new(parts, progress, user, progress.Skipped, null, parts.Settings.PublicKey, null);
    }

    public static string NameOf(SetupStep step) => step == SetupStep.Years ? "School year" : step.ToString();

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);

        if (e.Cancel || _closeNow)
        {
            return;
        }

        e.Cancel = _busy || (HasUnsaved && !(AskToLeave?.Invoke() ?? ConfirmBox.Ask(
            this, "Close setup?", "What is typed on this page is not saved. Setup goes on from this step next time.",
            "Close", "Stay")));
    }

    private async Task NextAsync()
    {
        if (_busy)
        {
            return;
        }

        var had = Hold();

        try
        {
            foreach (var form in Forms)
            {
                if (!await form.SaveAsync())
                {
                    return;
                }
            }

            if (_page + 1 < Pages(Step).Count)
            {
                _page++;
                had = null;
                await ShowAsync();
            }
            else if (await RecordAsync())
            {
                had = null;
                await GoOnAsync();
            }
        }
        finally
        {
            Release(had);
        }
    }

    private async Task SkipAsync()
    {
        if (_busy || !MayLeave())
        {
            return;
        }

        var had = Hold();

        try
        {
            if (!_saved.Contains(Step) && !_skipped.Contains(Step))
            {
                if (!Says(await new RecordStepAction(_parts!.Settings.Work).RunAsync(_user, Step, skipped: true)))
                {
                    return;
                }

                _skipped.Add(Step);
            }

            had = null;
            await GoOnAsync();
        }
        finally
        {
            Release(had);
        }
    }

    private async Task BackAsync()
    {
        if (_busy || !MayLeave())
        {
            return;
        }

        if (_page > 0)
        {
            _page--;
        }
        else
        {
            _step--;
            _page = Pages(Step).Count - 1;
        }

        await ShowAsync();
    }

    private async Task GoOnAsync()
    {
        if (IsLastStep)
        {
            Finished = true;
            _closeNow = true;
            Close();
            return;
        }

        _step++;
        _page = 0;
        await ShowAsync();
    }

    // What the forms have not recorded by themselves. False if setup cannot go on.
    private async Task<bool> RecordAsync()
    {
        if (Step == SetupStep.Licence && _parts is null)
        {
            _parts = _open!();

            if (_parts is null)
            {
                _closeNow = true;
                Close();
                return false;
            }
        }
        else if (Step == SetupStep.Principal && Forms.OfType<PrincipalStep>().Single().Session is { } session)
        {
            Session = session;
            _user = session.User;
        }
        else if (Step == SetupStep.Finish)
        {
            return Says(await new FinishSetupAction(_parts!.Setup).RunAsync(_user));
        }
        else if ((Step == SetupStep.School || SetupProgress.MaySkip(Step)) && !_saved.Contains(Step)
            && !Says(await new RecordStepAction(_parts!.Settings.Work).RunAsync(_user, Step, skipped: false)))
        {
            return false;
        }

        _saved.Add(Step);
        _skipped.Remove(Step);
        return true;
    }

    private bool MayLeave() => !HasUnsaved || (AskToLeave?.Invoke() ?? ConfirmBox.LeaveWithoutSaving(this));

    private bool Says(Result result)
    {
        Problem.Text = result.Error?.Message ?? string.Empty;
        return result.IsSuccess;
    }

    // Gives the button that had the keyboard. It gets it back if the page stays (DEC-48).
    private Button? Hold()
    {
        var had = new[] { Next, Skip, Back }.FirstOrDefault(KeyboardPlace.IsOn);
        _busy = true;
        Next.IsEnabled = Skip.IsEnabled = Back.IsEnabled = false;
        return had;
    }

    private void Release(Button? had)
    {
        _busy = false;
        Next.IsEnabled = Skip.IsEnabled = Back.IsEnabled = true;

        if (had is not null && IsVisible)
        {
            KeyboardPlace.Return(had, had);
        }
    }

    private async Task ShowAsync()
    {
        var pages = Pages(Step);
        var (heading, make) = pages[_page];
        Hold();

        try
        {
            Problem.Text = string.Empty;
            Heading.Text = heading;
            Back.Visibility = _step + _page > 0 ? Visibility.Visible : Visibility.Hidden;
            Skip.Visibility = SetupProgress.MaySkip(Step) ? Visibility.Visible : Visibility.Collapsed;
            Next.Content = Step == SetupStep.Finish ? "Go to Home"
                : IsLastStep && _page + 1 == pages.Count ? "Finish"
                : "Next";
            ShowSteps();
            Body.Children.Clear();

            foreach (var part in make())
            {
                Body.Children.Add(part);
            }

            Scroll.ScrollToTop();
            UpdateLayout();
            await Task.WhenAll(Forms.Select(form => form.FirstRead));
        }
        finally
        {
            Release(null);
        }

        UpdateLayout();

        if (IsVisible && !Body.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)))
        {
            Next.Focus();
        }
    }

    private void ShowSteps()
    {
        StepList.Children.Clear();

        foreach (var step in _steps)
        {
            var mark = _saved.Contains(step) ? "✓ " : string.Empty;
            StepList.Children.Add(FormParts.Text(
                $"{mark}{(int)step}. {NameOf(step)}", step == Step ? "SectionTitle" : "Label", 10));
        }
    }

    private IReadOnlyList<(string Heading, Func<IEnumerable<FrameworkElement>> Make)> Pages(SetupStep step)
    {
        // Null only on step 1 of a new PC, whose page does not use it.
        var settings = _parts?.Settings!;

        return step switch
        {
            SetupStep.Licence => [("Licence", LicencePage)],
            SetupStep.School => [("School", () => [new SchoolSection(settings.School, _user, _publicKey, nameIsSet: true)])],
            SetupStep.Years => [("School year", () => [new YearsStep(_parts!.Setup, settings.Clock, _user)])],
            SetupStep.Principal =>
                [("Principal", () => [new PrincipalStep(settings.Work, _parts!.Login, _saved.Contains(step))])],
            SetupStep.Safety => [("Safety", () => [SafetyPage()])],
            SetupStep.Classes => [("Classes", () => [new ClassesStep(settings.Classes, _user)])],
            SetupStep.Fees =>
            [
                ("Fee types", () => [new FeeTypesForm(settings.Fees, _user)]),
                ("Class amounts", () => [new ClassAmountsForm(settings.Fees, _user)]),
            ],
            SetupStep.Payments =>
            [
                ("Payments", () =>
                [
                    new AutoFillForm(settings.Work, settings.Percents, _user),
                    FormParts.Text("Late fine", "SectionTitle", 8), new LateFineForm(settings.Work, _user),
                    FormParts.Text("Other rules", "SectionTitle", 8), new OtherRulesForm(settings.Work, _user),
                ]),
            ],
            SetupStep.Printing =>
                [("Printing", () => [new PrintingSection(settings.Work, settings.Pc, settings.Printer, _user)])],
            _ => [("The school is ready", FinishPage)],
        };
    }

    // Each time it is shown it has new codes, so a sheet of the last time is of no use (BUG-169).
    private SafetyStep SafetyPage()
    {
        var page = new SafetyStep(
            new SafetyParts(
                _parts!.Safety, _parts.Keys, _parts.Sheet, _parts.Settings.Clock, _parts.Login.SchoolName(),
                _parts.BackupFolder, _saved.Contains(SetupStep.Safety), _sheetMayExist, _parts.Login.PrincipalUsername()),
            _user);
        _sheetMayExist = true;
        return page;
    }

    private IEnumerable<FrameworkElement> LicencePage()
    {
        if (_parts is not null)
        {
            return [new LicenceSection(_parts.Settings.Licence, _user, _publicKey)];
        }

        _practiceWait = FormParts.Text(PracticeMode.GettingReady, "Body", 8);
        _practiceWait.Visibility = Visibility.Collapsed;
        _newSchool = new LicenceSection(_pc!, _publicKey);

        var restore = FormParts.Button("Restore a backup", "SecondButton", () =>
        {
            if (!_busy && MayLeaveTyped("Restoring a backup clears what you typed. Go on?"))
            {
                RestoreAsked = true;
                _closeNow = true;
                Close();
            }
        });
        restore.Name = "Restore";
        restore.HorizontalAlignment = HorizontalAlignment.Left;
        restore.Margin = new Thickness(0, 0, 0, 24);

        return
        [
            _newSchool,
            FormParts.Text("Moving from another PC?", "SectionTitle", 8),
            FormParts.Text("Restore the school's backup here. You need its backup password or Recovery Key.", "Label", 8),
            restore,
            FormParts.Text("Only trying it out?", "SectionTitle", 8),
            _practiceWait,
            PracticeButton(),
        ];
    }

    // Step 1 of a new school. What is typed here is lost when the person leaves for Practice mode or a restore.
    private LicenceSection _newSchool = null!;

    // Asks first only when something is typed (DEC-103).
    private bool MayLeaveTyped(string question) =>
        !_newSchool.HasTyped
        || (AskToGo?.Invoke(question) ?? ConfirmBox.Ask(this, question, string.Empty, "Go on", "Stay"));

    // Above the button, so that it is seen where the button was pressed (BUG-223). Made anew with each page.
    private TextBlock _practiceWait = new();

    // Nothing typed on this step is kept: Practice mode writes only to its own file (RULE-43).
    private Button PracticeButton()
    {
        var button = FormParts.Button("Try Practice mode", "SecondButton", () => { });
        button.Click += async (_, _) => await OpenPracticeAsync(button);
        button.Name = "Practice";
        button.HorizontalAlignment = HorizontalAlignment.Left;
        button.IsEnabled = _openPractice is not null;
        return button;
    }

    private async Task OpenPracticeAsync(Button button)
    {
        if (_busy || !MayLeaveTyped("Going to Practice mode clears what you typed. Go on?"))
        {
            return;
        }

        _busy = true;
        IsEnabled = false;
        Problem.Text = string.Empty;
        _practiceWait.Visibility = Visibility.Visible;
        var opened = await _openPractice!();
        IsEnabled = true;
        _busy = false;
        _practiceWait.Visibility = Visibility.Collapsed;

        if (opened.IsSuccess)
        {
            PracticeAsked = true;
            _closeNow = true;
            Close();
            return;
        }

        Problem.Text = opened.Error!.Message;
        KeyboardPlace.Return(button, button);
    }

    private IEnumerable<FrameworkElement> FinishPage()
    {
        if (_skipped.Count > 0)
        {
            yield return FormParts.Text(
                "Skipped for now: " + string.Join(", ", _skipped.Order().Select(NameOf)) + ". Home has a card to finish them.",
                below: 16);
        }

        yield return FormParts.Text("Next, bring in the students.", "SectionTitle", 8);
        yield return Way("Import students", "ImportStudents", "From an Excel sheet, all together.", StudentsPart.Import);
        yield return Way("Add a student", "AddStudent", "One at a time.", StudentsPart.Admission);
    }

    // Ends setup like "Go to Home", and opens a part of the Students page.
    private StackPanel Way(string text, string name, string note, StudentsPart part)
    {
        var button = FormParts.Button(text, "SecondButton", async () =>
        {
            if (!_busy)
            {
                StudentsAsked = part;
                await NextAsync();

                // Not saved: the next press may be "Go to Home" (BUG-128).
                if (!Finished)
                {
                    StudentsAsked = null;
                }
            }
        });
        button.Name = name;
        return Beside(button, note);
    }

    // Switched on by the ticket that builds what it opens.
    private static StackPanel Off(string text, string why)
    {
        var button = FormParts.Button(text, "SecondButton", () => { });
        button.IsEnabled = false;
        return Beside(button, why);
    }

    private static StackPanel Beside(Button button, string words)
    {
        var note = FormParts.Text(words, "Label");
        note.Margin = new Thickness(12, 0, 0, 0);
        note.VerticalAlignment = VerticalAlignment.Center;
        var row = FormParts.Row(button, note);
        row.Margin = new Thickness(0, 0, 0, 12);
        return row;
    }
}
