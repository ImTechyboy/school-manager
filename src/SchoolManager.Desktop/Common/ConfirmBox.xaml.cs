using System.Windows;

namespace SchoolManager.Desktop.Common;

/// <summary>A confirmation. Esc and Enter both keep things as they are: the cursor starts there.</summary>
public partial class ConfirmBox : Window
{
    public ConfirmBox(string heading, string message, string act, string keep)
    {
        InitializeComponent();
        Heading.Text = heading;
        Message.Text = message;
        Message.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        Act.Content = act;
        Keep.Content = keep;
        Loaded += (_, _) => Keep.Focus();
    }

    /// <summary>True when the user chose to act.</summary>
    /// <param name="heading">The question.</param>
    /// <param name="message">What will happen, or empty.</param>
    /// <param name="act">What the button does, such as "Cancel receipt".</param>
    /// <param name="keep">The other button.</param>
    public static bool Ask(Window? owner, string heading, string message, string act, string keep)
    {
        var box = new ConfirmBox(heading, message, act, keep);

        if (owner is { IsVisible: true })
        {
            box.Owner = owner;
        }
        else
        {
            box.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        return box.ShowDialog() == true;
    }

    public static bool LeaveWithoutSaving(Window? owner) =>
        Ask(owner, "Leave without saving?", string.Empty, "Leave", "Keep editing");

    private void OnAct(object sender, RoutedEventArgs e) => DialogResult = true;
}
