using System.Windows;
using System.Windows.Controls;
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
        Forgot.Click += (_, _) => ForgotAsked?.Invoke(this, Username.Text);
    }

    public event EventHandler<Session>? LoggedIn;

    /// <summary>With the username typed so far.</summary>
    public event EventHandler<string>? ForgotAsked;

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
