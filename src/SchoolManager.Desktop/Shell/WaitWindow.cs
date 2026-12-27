using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace SchoolManager.Desktop.Shell;

/// <summary>
/// Says that the program is working, while a start-up step takes a while on the screen's own thread, so that the
/// program does not look frozen (DEC-109). It has no buttons.
/// </summary>
public sealed class WaitWindow : Window
{
    public WaitWindow(string message)
    {
        Title = "School Manager";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        SetResourceReference(BackgroundProperty, "Surface");

        var text = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(24), Width = 400 };
        text.SetResourceReference(StyleProperty, "Body");
        Content = text;
    }

    /// <summary>Shows it and draws it at once, as the work that follows does not let the screen draw.</summary>
    public void ShowNow()
    {
        Show();
        Dispatcher.Invoke(DispatcherPriority.Render, new Action(() => { }));
    }
}
