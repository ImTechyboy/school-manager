using System.Windows;
using System.Windows.Controls;

namespace SchoolManager.Desktop.Screens.UI01_Login;

/// <summary>Something the user must be told right after the login, such as a password reset (DEC-33).</summary>
public sealed class NoticeView : UserControl
{
    public NoticeView(string notice)
    {
        Focusable = false;
        var text = new TextBlock { Text = notice, TextWrapping = TextWrapping.Wrap };
        text.SetResourceReference(StyleProperty, "Body");
        GoOnButton = new Button { Content = "Continue", IsDefault = true, Margin = new Thickness(0, 24, 0, 0) };
        GoOnButton.SetResourceReference(StyleProperty, "MainButton");
        GoOnButton.Click += (_, _) => Read?.Invoke(this, EventArgs.Empty);
        var lines = new StackPanel();
        lines.Children.Add(text);
        lines.Children.Add(GoOnButton);
        Content = lines;
        Loaded += (_, _) => GoOnButton.Focus();
    }

    public event EventHandler? Read;

    public Button GoOnButton { get; }
}
