using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Desktop.Theme;

namespace SchoolManager.Stage0;

public partial class CollectFeeSample : UserControl
{
    /// <summary>Below this width, as on a 1366x768 screen at 125%, the sidebar folds by itself.</summary>
    private const int FoldBelow = 1200;

    private readonly ThemeService _themes;

    // What the user last chose with the fold button. A wide window goes back to it.
    private bool _userFolded;

    public CollectFeeSample(ThemeService themes)
    {
        _themes = themes;
        InitializeComponent();
        ReferenceBox.IsEnabled = false;
        SizeChanged += (_, e) =>
        {
            if (e.WidthChanged)
            {
                Fold(e.NewSize.Width < FoldBelow || _userFolded);
            }
        };
        Loaded += (_, _) => Amount.Focus();
    }

    private void Fold(bool folded)
    {
        Sidebar.Width = folded ? 56 : 204;
        Tag = folded ? "Folded" : null;
    }

    public void ShowTheme(AppTheme theme)
    {
        _themes.Apply(theme);
        ThemeButton.Content = theme == AppTheme.Light ? "Dark" : "Light";
    }

    private void OnTheme(object sender, RoutedEventArgs e) =>
        ShowTheme(_themes.Current == AppTheme.Light ? AppTheme.Dark : AppTheme.Light);

    private void OnFold(object sender, RoutedEventArgs e)
    {
        _userFolded = Sidebar.Width > 56;
        Fold(_userFolded);
    }

    // Arrow keys move between the five choices, and the choice follows.
    private void OnPaidByFocus(object sender, KeyboardFocusChangedEventArgs e) => ((RadioButton)sender).IsChecked = true;

    // The reference is for UPI, cheque, card and bank. It is greyed out and skipped by Tab for cash, as on the real page.
    // Cash is checked in the file, so this runs once before the box is built: the box is then still null.
    private void OnPaidByChosen(object sender, RoutedEventArgs e)
    {
        if (ReferenceBox is not null)
        {
            ReferenceBox.IsEnabled = !Equals(((RadioButton)sender).Content, "Cash");
        }
    }

    private void OnClose(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(Window.GetWindow(this));

    private void OnMinimise(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(Window.GetWindow(this));

    private void OnMaximise(object sender, RoutedEventArgs e)
    {
        var window = Window.GetWindow(this);

        if (window.WindowState == WindowState.Maximized)
        {
            SystemCommands.RestoreWindow(window);
        }
        else
        {
            SystemCommands.MaximizeWindow(window);
        }
    }
}
