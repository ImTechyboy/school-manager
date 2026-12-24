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

        // Closing the checks also closes a sample left open.
        ShutdownMode = ShutdownMode.OnMainWindowClose;

        // For the automatic tests: the checks that need no person, with results kept in the given folder.
        var window = e.Args is ["--run-checks", var into] ? new MainWindow(themes, into) : new MainWindow(themes);
        MainWindow = window;

        if (e.Args is [StartCheck.Argument])
        {
            window.ContentRendered += (_, _) => window.Close();
        }

        window.Show();
    }
}
