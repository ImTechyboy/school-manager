using System.Windows;
using System.Windows.Controls;

namespace SchoolManager.Desktop.Shell;

/// <summary>A message from the start-up checks, shown before any page.</summary>
public sealed class NoticeWindow : Window
{
    /// <param name="act">A second button that does something, such as "Restore a backup".</param>
    public NoticeWindow(string message, string button, string? act = null)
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
        };
        close.SetResourceReference(StyleProperty, act is null ? "MainButton" : "SecondButton");
        close.Click += (_, _) => Close();
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 24, 0, 0),
        };
        buttons.Children.Add(close);

        if (act is not null)
        {
            var doIt = new Button { Content = act, Margin = new Thickness(12, 0, 0, 0) };
            doIt.SetResourceReference(StyleProperty, "MainButton");
            doIt.Click += (_, _) =>
            {
                Acted = true;
                Close();
            };
            buttons.Children.Add(doIt);
        }

        var lines = new StackPanel { Margin = new Thickness(24), Width = 400 };
        lines.Children.Add(text);
        lines.Children.Add(buttons);
        Content = lines;
        Loaded += (_, _) => close.Focus();
    }

    /// <summary>The second button was pressed.</summary>
    public bool Acted { get; private set; }
}
