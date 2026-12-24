using System.Windows;
using SchoolManager.Desktop.Theme;

namespace SchoolManager.Stage0;

public partial class App : System.Windows.Application
{
    private void OnStartup(object sender, StartupEventArgs e)
    {
        var themes = new ThemeService(Resources);

        if (e.Args is ["--check", var folder])
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Shutdown(LayoutCheck.Run(themes, folder));
            return;
        }

        if (e.Args is ["--checks"])
        {
            new CheckWindow().Show();
            return;
        }

        new MainWindow(themes).Show();
    }
}
