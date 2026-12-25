using System.ComponentModel;
using System.Windows;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI03_Setup;
using SchoolManager.Desktop.Screens.UI04_Forgot;

namespace SchoolManager.Desktop.Screens.UI01_Login;

/// <summary>The card shown before any page: unlock, login, first login and forgot password.</summary>
public partial class EntryWindow : Window
{
    private EntryWindow()
    {
        InitializeComponent();
        ScreenFit.Attach(this);
    }

    /// <summary>Who logged in, or null while nobody has.</summary>
    public Session? Session { get; private set; }

    public UnlockReport? Unlocked { get; private set; }

    /// <summary>"Restore a backup" was pressed on step 1 of setup.</summary>
    public bool RestoreAsked { get; private set; }

    /// <summary>What is on the card.</summary>
    public object? View => Card.Content;

    /// <param name="print">Prints the new reset code. True if it was sent to a printer.</param>
    public static EntryWindow ForLogin(LoginService login, RecoveryCodeService codes, Func<string, string, bool> print)
    {
        var window = new EntryWindow();
        var school = login.SchoolName();

        if (school.Length > 0)
        {
            window.Heading.Text = school;
        }

        window.ShowLogin(login, codes, print);
        return window;
    }

    public static EntryWindow ForUnlock(UnlockData unlock, string why)
    {
        var window = new EntryWindow();
        var view = new UnlockView(unlock, why);
        view.Done += (_, report) =>
        {
            window.Unlocked = report;
            window.Close();
        };
        window.Card.Content = view;
        return window;
    }

    /// <summary>A PC with no school yet.</summary>
    public static EntryWindow ForSetup()
    {
        var window = new EntryWindow();
        var step = new LicenceStep();
        step.Chosen += (_, restore) =>
        {
            window.RestoreAsked = restore;
            window.Close();
        };
        window.Card.Content = step;
        return window;
    }

    // The new reset code is shown once, so leaving it unprinted is asked about.
    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);

        if (!e.Cancel && Card.Content is ForgotView { MayLeave: false })
        {
            e.Cancel = !ConfirmBox.Ask(
                this, "Leave without printing?", "This code is not shown again.", "Leave", "Stay");
        }
    }

    private void ShowLogin(LoginService login, RecoveryCodeService codes, Func<string, string, bool> print)
    {
        var view = new LoginView(login);
        view.LoggedIn += (_, session) =>
        {
            if (session.Notice is not { } notice)
            {
                GoOn(login, session);
                return;
            }

            var told = new NoticeView(notice);
            told.Read += (_, _) => GoOn(login, session);
            Card.Content = told;
        };
        view.ForgotAsked += (_, username) =>
        {
            var forgot = new ForgotView(codes, username, code => print(Heading.Text, code));
            forgot.Left += (_, _) =>
            {
                if (forgot.MayLeave
                    || ConfirmBox.Ask(this, "Leave without printing?", "This code is not shown again.", "Leave", "Stay"))
                {
                    ShowLogin(login, codes, print);
                }
            };
            Card.Content = forgot;
        };
        Card.Content = view;
    }

    private void GoOn(LoginService login, Session session)
    {
        if (!session.MustChooseSecrets)
        {
            Finish(session);
            return;
        }

        var choose = new ChooseSecretsView(login, session);
        choose.Done += (_, chosen) => Finish(chosen);
        Card.Content = choose;
    }

    private void Finish(Session session)
    {
        Session = session;
        Close();
    }
}
