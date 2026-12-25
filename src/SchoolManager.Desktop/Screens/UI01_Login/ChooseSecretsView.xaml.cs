using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Security;

namespace SchoolManager.Desktop.Screens.UI01_Login;

/// <summary>UI-01, first login: the user's own password and a PIN.</summary>
public partial class ChooseSecretsView : UserControl
{
    private readonly LoginService _login;
    private readonly Session _session;

    public ChooseSecretsView(LoginService login, Session session)
    {
        _login = login;
        _session = session;
        InitializeComponent();
        Loaded += (_, _) => Password.TakeCursor();
    }

    public event EventHandler<Session>? Done;

    public async Task SaveAsync()
    {
        var (password, pin) = (Password.Value, Pin.Value);
        Save.IsEnabled = false;
        Problem.Text = string.Empty;
        var result = await Task.Run(() => _login.ChooseSecrets(_session, password, pin));
        Save.IsEnabled = true;

        if (result.IsSuccess)
        {
            Done?.Invoke(this, result.Value);
            return;
        }

        Problem.Text = result.Error!.Message;
        (result.Error.Message == LoginService.BadPin ? Pin : Password).TakeCursor();
    }

    private async void OnSave(object sender, RoutedEventArgs e) => await SaveAsync();
}
