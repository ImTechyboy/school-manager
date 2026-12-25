using System.Windows;
using SchoolManager.Desktop.Theme;

namespace SchoolManager.Gallery;

public partial class MainWindow : Window
{
    private readonly ThemeService _themes;

    public MainWindow(ThemeService themes)
    {
        _themes = themes;
        InitializeComponent();
    }

    private void OnTheme(object sender, RoutedEventArgs e)
    {
        var next = _themes.Current == AppTheme.Light ? AppTheme.Dark : AppTheme.Light;
        _themes.Apply(next);
        ThemeButton.Content = next == AppTheme.Light ? "Dark" : "Light";
    }
}
