using System.Windows;
using SchoolManager.Desktop.Theme;

namespace SchoolManager.Stage0;

public partial class MainWindow : Window
{
    public MainWindow(ThemeService themes)
    {
        InitializeComponent();

        // At 125% a 1366x768 screen is only about 1093x576, so the window may not be larger than the screen.
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);

        Content = new CollectFeeSample(themes);
        SizeChanged += (_, _) => KeepInsideScreen();
        StateChanged += (_, _) => KeepInsideScreen();
    }

    // A maximised window with its own title bar hangs a few units off each edge of the screen.
    private void KeepInsideScreen()
    {
        var content = (FrameworkElement)Content;
        var overhang = WindowState == WindowState.Maximized
            ? Math.Max(0, (ActualWidth - SystemParameters.WorkArea.Width) / 2)
            : 0;
        content.Margin = new Thickness(overhang);
    }
}
