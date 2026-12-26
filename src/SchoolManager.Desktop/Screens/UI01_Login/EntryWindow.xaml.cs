using System.ComponentModel;
using System.Windows;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI04_Forgot;

namespace SchoolManager.Desktop.Screens.UI01_Login;

/// <summary>The card shown before any page: unlock, login, first login and forgot password.</summary>
public partial class EntryWindow : Window
{
    private Func<Task<Result>>? _startAgain;
    private bool _starting;

    private EntryWindow()
    {
        InitializeComponent();
        ScreenFit.Attach(this);
    }

    /// <summary>Who logged in, or null while nobody has.</summary>
    public Session? Session { get; private set; }

    public UnlockReport? Unlocked { get; private set; }

    /// <summary>The unfinished school was removed, so setup begins at step 1.</summary>
    public bool StartedAgain { get; private set; }

    /// <summary>Asked before that. Screen checks answer here.</summary>
    public Func<bool>? AskToStartAgain { get; set; }

    /// <summary>What is on the card.</summary>
    public object? View => Card.Content;

    /// <param name="print">Prints the new reset code, with the school and the username that reset. True if it was sent to a printer.</param>
    /// <param name="startAgain">Removes the unfinished school. Null if that may not be offered.</param>
    public static EntryWindow ForLogin(
        LoginService login, RecoveryCodeService codes, Func<string, string, string, bool> print, Func<Task<Result>>? startAgain = null)
    {
        var window = new EntryWindow { _startAgain = startAgain };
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

    // The new reset code is shown once, so leaving it unprinted is asked about.
    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        e.Cancel |= _starting;

        if (!e.Cancel && Card.Content is ForgotView { MayLeave: false })
        {
            e.Cancel = !ConfirmBox.Ask(
                this, "Leave without printing?", "This code is not shown again.", "Leave", "Stay");
        }
    }

    private void ShowLogin(LoginService login, RecoveryCodeService codes, Func<string, string, string, bool> print)
    {
        var view = new LoginView(login) { OffersStartAgain = _startAgain is not null };
        view.StartAgainAsked += async (_, _) => await StartAgainAsync(view);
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
            ForgotView? forgot = null;
            forgot = new ForgotView(codes, username, code => print(Heading.Text, forgot!.ResetUsername, code));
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

    private async Task StartAgainAsync(LoginView view)
    {
        if (!(AskToStartAgain?.Invoke() ?? ConfirmBox.Ask(
            this, "Start setup again?",
            "This removes the school's details and the login you made. Nothing else has been saved.",
            "Start again", "Keep them")))
        {
            return;
        }

        view.Trouble = string.Empty;
        view.IsEnabled = false;
        _starting = true;
        var done = await _startAgain!();
        _starting = false;
        view.IsEnabled = true;

        if (done.IsSuccess)
        {
            StartedAgain = true;
            Close();
            return;
        }

        view.Trouble = done.Error!.Message;
        KeyboardPlace.Return(view.StartAgain, view.StartAgain);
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
