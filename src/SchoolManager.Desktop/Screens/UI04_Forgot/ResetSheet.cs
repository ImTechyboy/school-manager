using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace SchoolManager.Desktop.Screens.UI04_Forgot;

/// <summary>A new reset code or Recovery Key on paper. Paper is always black on white (UI_GUIDE.md section 4).</summary>
public static class ResetSheet
{
    /// <summary>Asks for a printer and prints. False if the user closed the printer box.</summary>
    public static bool Print(string school, string username, string code) =>
        Print(ResetCodePage(school, username, code), "Password reset code");

    /// <summary>The principal's username is on it, so forgetting it never locks a school out.</summary>
    public static FrameworkElement ResetCodePage(string school, string username, string code) => Page(
        school, "Password reset code", code, 32,
        (username.Length > 0 ? "Principal username: " + username + "\n" : string.Empty) + "Keep this safe. It works once.");

    /// <summary>The same for a new Recovery Key (UI-41).</summary>
    public static bool PrintRecoveryKey(string school, string key) => Print(RecoveryKeyPage(school, key), "Recovery Key");

    public static FrameworkElement RecoveryKeyPage(string school, string key) => Page(
        school, "Recovery Key", key, 22,
        "Keep this safe, away from the PC. It opens the school's data and backups on a new PC, and stays the same "
        + "until the principal makes a new one. Backups made before today still need the old Recovery Key.",
        "Keep a Windows login password switched on for this PC. Without it, a stolen PC can be opened.");

    private static bool Print(FrameworkElement page, string title)
    {
        var printers = new PrintDialog();

        if (printers.ShowDialog() != true)
        {
            return false;
        }

        var size = new Size(printers.PrintableAreaWidth, printers.PrintableAreaHeight);
        page.Measure(size);
        page.Arrange(new Rect(size));
        printers.PrintVisual(page, title);
        return true;
    }

    private static Border Page(string school, string title, string code, double codeSize, params string[] notes)
    {
        var lines = new StackPanel { Margin = new Thickness(48) };

        foreach (var (text, size) in new[] { (school, 20.0), (title, 15.0), (code, codeSize) }
            .Concat(notes.Select(note => (note, 15.0))))
        {
            lines.Children.Add(new TextBlock
            {
                Text = text,
                FontSize = size,
                Margin = new Thickness(0, 0, 0, 16),
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brushes.Black,
            });
        }

        var page = new Border { Background = Brushes.White, Child = lines };
        page.SetResourceReference(TextElement.FontFamilyProperty, "AppFont");
        return page;
    }
}
