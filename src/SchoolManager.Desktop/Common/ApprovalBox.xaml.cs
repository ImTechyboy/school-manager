using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;

namespace SchoolManager.Desktop.Common;

/// <summary>The small box for a principal's approval. The person logged in stays logged in.</summary>
public partial class ApprovalBox : Window
{
    private readonly PrincipalApproval _approval;

    public ApprovalBox(PrincipalApproval approval)
    {
        _approval = approval;
        InitializeComponent();
        Loaded += (_, _) => Username.Focus();
    }

    /// <summary>Who approved, or null while nobody has.</summary>
    public Approval? Approval { get; private set; }

    /// <summary>Shows the box. Null when it was cancelled.</summary>
    public static Approval? Ask(Window? owner, PrincipalApproval approval)
    {
        var box = new ApprovalBox(approval);

        if (owner is { IsVisible: true })
        {
            box.Owner = owner;
        }
        else
        {
            box.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        return box.ShowDialog() == true ? box.Approval : null;
    }

    /// <summary>Checks what is typed. True when a principal approved; otherwise the box says why not.</summary>
    public async Task<bool> TryApproveAsync()
    {
        var (username, password, reason) = (Username.Text, Password.Password, Reason.Text);
        Approve.IsEnabled = false;
        Problem.Text = string.Empty;

        Result<Approval> result;

        try
        {
            // Checking a password takes a while on purpose, so it is kept off the screen's thread.
            result = await Task.Run(() => _approval.CheckAsync(username, password, reason));
        }
        finally
        {
            Approve.IsEnabled = true;
        }

        // Windows moves the cursor off a button that was turned off, a moment later. That is let
        // happen first, or it can take the cursor away from the box chosen below.
        await Dispatcher.Yield(DispatcherPriority.Background);

        if (result.IsSuccess)
        {
            Approval = result.Value;
            return true;
        }

        Problem.Text = result.Error!.Message;

        // The first wrong box gets the cursor (UI_GUIDE.md section 6).
        if (string.IsNullOrWhiteSpace(username))
        {
            Username.Focus();
        }
        else if (password.Length == 0)
        {
            Password.Focus();
        }
        else if (result.Error.Message == PrincipalApproval.NoReason)
        {
            Reason.Focus();
        }
        else
        {
            Password.Clear();
            Password.Focus();
        }

        return false;
    }

    private async void OnApprove(object sender, RoutedEventArgs e)
    {
        // Cancel may have closed the box while the password was being checked.
        if (await TryApproveAsync() && IsVisible)
        {
            DialogResult = true;
        }
    }

    // Enter goes to the next box, and presses a button only when the button has the cursor.
    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.OriginalSource is TextBox or PasswordBox)
        {
            e.Handled = true;

            // Cancel stands before Approve, but the last box leads to Approve.
            if (e.OriginalSource == Reason)
            {
                Approve.Focus();
                return;
            }

            ((UIElement)e.OriginalSource).MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        }
    }
}
