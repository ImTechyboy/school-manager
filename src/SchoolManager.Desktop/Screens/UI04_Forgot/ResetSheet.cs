using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace SchoolManager.Desktop.Screens.UI04_Forgot;

/// <summary>The new reset code on paper. Paper is always black on white (UI_GUIDE.md section 4).</summary>
public static class ResetSheet
{
    /// <summary>Asks for a printer and prints. False if the user closed the printer box.</summary>
    public static bool Print(string school, string code)
    {
        var printers = new PrintDialog();

        if (printers.ShowDialog() != true)
        {
            return false;
        }

        var page = Page(school, code);
        var size = new Size(printers.PrintableAreaWidth, printers.PrintableAreaHeight);
        page.Measure(size);
        page.Arrange(new Rect(size));
        printers.PrintVisual(page, "Password reset code");
        return true;
    }

    public static FrameworkElement Page(string school, string code)
    {
        var lines = new StackPanel { Margin = new Thickness(48) };

        foreach (var (text, size) in new[]
        {
            (school, 20.0), ("Password reset code", 15.0), (code, 32.0),
            ("Keep this safe. It works once.", 15.0),
        })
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
