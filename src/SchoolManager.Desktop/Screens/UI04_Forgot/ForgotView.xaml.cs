using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Security;

namespace SchoolManager.Desktop.Screens.UI04_Forgot;

/// <summary>UI-04: the principal's reset code, then a new password and a new code to print.</summary>
public partial class ForgotView : UserControl
{
    private const string NotPrinted = "The page could not be printed. Check the printer, then try again.";

    private readonly RecoveryCodeService _codes;
    private readonly Func<string, bool> _print;

    /// <param name="print">Prints the new code. True if it was sent to a printer.</param>
    public ForgotView(RecoveryCodeService codes, string username, Func<string, bool> print)
    {
        _codes = codes;
        _print = print;
        InitializeComponent();
        Username.Text = username;
        Back.Click += (_, _) => Left?.Invoke(this, EventArgs.Empty);
        Loaded += (_, _) =>
        {
            Control first = Username.Text.Length == 0 ? Username : Code;
            first.Focus();
        };
    }

    public event EventHandler? Left;

    /// <summary>The principal whose password was just reset. It goes on the sheet, since a school may have two.</summary>
    public string ResetUsername { get; private set; } = string.Empty;

    /// <summary>False while a new code is on the screen and has not been printed.</summary>
    public bool MayLeave { get; private set; } = true;

    public async Task ChangeAsync()
    {
        var (username, code, password) = (Username.Text, Code.Text, Password.Value);
        Change.IsEnabled = false;
        Problem.Text = string.Empty;
        var result = await Task.Run(() => _codes.Reset(username, code, password));
        Change.IsEnabled = true;

        if (!result.IsSuccess)
        {
            Problem.Text = result.Error!.Message;

            // The button was off while the app worked, so the keyboard needs a place again (DEC-48).
            if (result.Error.Message == LoginService.ShortPassword)
            {
                Password.TakeCursor();
            }
            else
            {
                Code.Focus();
            }

            return;
        }

        MayLeave = false;
        ResetUsername = username.Trim();
        NewCode.Text = result.Value;
        Password.Clear();
        Asking.Visibility = Visibility.Collapsed;
        Changed.Visibility = Visibility.Visible;
        Change.IsDefault = false;
        Print.IsDefault = true;
        Print.Focus();
    }

    private async void OnChange(object sender, RoutedEventArgs e) => await ChangeAsync();

    private void OnPrint(object sender, RoutedEventArgs e)
    {
        Problem.Text = string.Empty;

        try
        {
            MayLeave |= _print(NewCode.Text);
        }
        // Every kind of error, or the new code could be lost with the window (BUG-127). The app logs it.
        catch (Exception)
        {
            Problem.Text = NotPrinted;
        }
    }
}
