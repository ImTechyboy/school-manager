using System.Windows;
using System.Windows.Controls;

namespace SchoolManager.Desktop.Shell;

/// <summary>A message from the start-up checks, shown before any page.</summary>
public sealed class NoticeWindow : Window
{
    public NoticeWindow(string message, string button)
    {
        Title = "School Manager";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SetResourceReference(BackgroundProperty, "Surface");

        var text = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap };
        text.SetResourceReference(StyleProperty, "Body");
        var close = new Button
        {
            Content = button,
            IsDefault = true,
            IsCancel = true,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 24, 0, 0),
        };
        close.SetResourceReference(StyleProperty, "MainButton");
        close.Click += (_, _) => Close();

        var lines = new StackPanel { Margin = new Thickness(24), Width = 400 };
        lines.Children.Add(text);
        lines.Children.Add(close);
        Content = lines;
        Loaded += (_, _) => close.Focus();
    }
}
