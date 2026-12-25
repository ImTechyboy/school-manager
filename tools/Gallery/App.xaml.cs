using System.Windows;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Theme;

namespace SchoolManager.Gallery;

public partial class App : System.Windows.Application
{
    private void OnStartup(object sender, StartupEventArgs e)
    {
        DisplayCulture.Use();
        var themes = new ThemeService(Resources);

        if (e.Args is ["--check", var folder])
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Shutdown(GalleryCheck.Run(themes, folder));
            return;
        }

        new MainWindow(themes).Show();
    }
}
