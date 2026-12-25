using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Shell;

namespace SchoolManager.Desktop.Screens.UI02_Lock;

/// <summary>UI-02. It stands in place of the app's windows, which are hidden until it is opened.</summary>
public partial class LockWindow : Window
{
    private readonly SessionLock _session;
    private bool _done;

    public LockWindow(SessionLock session)
    {
        _session = session;
        InitializeComponent();
        ScreenFit.Attach(this);
        UserName.Text = session.Session!.User.Name;
        SomeoneElse.Click += (_, _) => SomeoneElseAsked?.Invoke(this, EventArgs.Empty);
        Loaded += (_, _) => Box.TakeCursor();
    }

    public event EventHandler? Opened;

    public event EventHandler? SomeoneElseAsked;

    /// <summary>Set while Windows shuts down, which nothing here may hold up.</summary>
    public static bool WindowsIsEnding { get; set; }

    private bool ByPassword => PasswordField.Visibility == Visibility.Visible;

    private UI01_Login.SecretField Box => ByPassword ? Password : Pin;

    public void Finish()
    {
        _done = true;
        Close();
    }

    public async Task UnlockAsync()
    {
        var (byPassword, typed) = (ByPassword, Box.Value);
        Unlock.IsEnabled = false;
        Problem.Text = string.Empty;
        var result = await Task.Run(() => byPassword
            ? _session.UnlockWithPassword(typed)
            : _session.UnlockWithPin(typed));
        Unlock.IsEnabled = true;

        if (result.IsSuccess)
        {
            Opened?.Invoke(this, EventArgs.Empty);
            return;
        }

        Problem.Text = result.Error!.Message;
        Box.Clear();

        if (result.Error.Message == LoginService.EnterPassword)
        {
            AskForPassword();
        }

        Box.TakeCursor();
    }

    // Only the PIN, the password or "Log in as someone else" leads away from here.
    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        e.Cancel = !_done && !WindowsIsEnding;
    }

    private void AskForPassword()
    {
        PinField.Visibility = Visibility.Collapsed;
        UsePassword.Visibility = Visibility.Collapsed;
        PasswordField.Visibility = Visibility.Visible;
    }

    private async void OnUnlock(object sender, RoutedEventArgs e) => await UnlockAsync();

    private void OnUsePassword(object sender, RoutedEventArgs e)
    {
        Problem.Text = string.Empty;
        AskForPassword();
        Box.TakeCursor();
    }
}
