using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;

namespace SchoolManager.Desktop.Screens.UI01_Login;

/// <summary>UI-01: username and password.</summary>
public partial class LoginView : UserControl
{
    private readonly LoginService _login;

    public LoginView(LoginService login)
    {
        _login = login;
        InitializeComponent();
        Loaded += (_, _) => Username.Focus();
        StartAgain.Click += (_, _) => StartAgainAsked?.Invoke(this, EventArgs.Empty);
        Forgot.Click += (_, _) => ForgotAsked?.Invoke(this, Username.Text);
        TryPractice.Click += (_, _) => PracticeAsked?.Invoke(this, EventArgs.Empty);
        LeavePractice.Click += (_, _) => LeaveAsked?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler<Session>? LoggedIn;

    /// <summary>With the username typed so far.</summary>
    public event EventHandler<string>? ForgotAsked;

    public event EventHandler? StartAgainAsked;

    public event EventHandler? PracticeAsked;

    public event EventHandler? LeaveAsked;

    public bool OffersPractice
    {
        get => TryPractice.Visibility == Visibility.Visible;
        set => TryPractice.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Says that the practice school is being made, or takes the words away (BUG-223).</summary>
    public bool GettingPracticeReady
    {
        set
        {
            PracticeNote.Text = value ? PracticeMode.GettingReady : string.Empty;
            PracticeNote.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    /// <summary>The login of the practice school: it says who can log in, and has no forgotten password (DEC-85).</summary>
    public void ShowAsPractice()
    {
        PracticeNote.Text =
            $"PRACTICE. Every person here is made up. Log in as {string.Join(", ", PracticeMode.Users.Select(u => u.Username))}, "
            + $"with the password \"{PracticeMode.Password}\" (PIN {PracticeMode.Pin}).";
        PracticeNote.Visibility = Visibility.Visible;
        Forgot.Visibility = Visibility.Collapsed;
        LeavePractice.Visibility = Visibility.Visible;
    }

    /// <summary>Only for a setup that was left before the end of step 5 (DEC-76).</summary>
    public bool OffersStartAgain
    {
        get => StartAgain.Visibility == Visibility.Visible;
        set => StartAgain.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>What went wrong, or empty.</summary>
    public string Trouble
    {
        get => Problem.Text;
        set => Problem.Text = value;
    }

    public async Task LogInAsync()
    {
        var (username, password) = (Username.Text, Password.Value);
        LogIn.IsEnabled = false;
        Problem.Text = string.Empty;

        // Checking a password takes a while on purpose, so it is kept off the screen's thread.
        var result = await Task.Run(() => _login.LogIn(username, password));
        LogIn.IsEnabled = true;

        if (result.IsSuccess)
        {
            LoggedIn?.Invoke(this, result.Value);
            return;
        }

        Problem.Text = result.Error!.Message;
        Password.Clear();

        if (string.IsNullOrWhiteSpace(username))
        {
            Username.Focus();
        }
        else
        {
            Password.TakeCursor();
        }
    }

    private async void OnLogIn(object sender, RoutedEventArgs e) => await LogInAsync();
}
