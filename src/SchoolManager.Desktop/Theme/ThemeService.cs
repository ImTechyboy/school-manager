using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Theme;

public enum AppTheme
{
    Light,
    Dark,
}

/// <summary>
/// Puts the theme into the application's resources. A theme change swaps the one colour
/// dictionary, so every DynamicResource colour changes at once. While Windows High Contrast
/// is on, the Windows system colours are used under the same names.
/// </summary>
public sealed class ThemeService : IDisposable
{
    private static readonly string[] SharedFiles =
    [
        "Type.xaml",
        "Controls/Button.xaml",
        "Controls/TextBox.xaml",
        "Controls/CheckBox.xaml",
        "Controls/ScrollBar.xaml",
        "Controls/StatusPill.xaml",
        "Controls/PasswordBox.xaml",
        "Controls/ComboBox.xaml",
        "Controls/RadioButton.xaml",
        "Controls/DatePicker.xaml",
        "Controls/SegmentedChoice.xaml",
        "Controls/MessageBar.xaml",
        "Controls/FieldLabel.xaml",
        "Icons.xaml",
        "HouseColours.xaml",
        "Controls/DataGrid.xaml",
        "Controls/Pages.xaml",
        "Controls/Shell.xaml",
        "Controls/Tabs.xaml",
    ];

    private readonly ResourceDictionary _resources;
    private ResourceDictionary _colours;

    public ThemeService(ResourceDictionary resources, AppTheme theme = AppTheme.Light)
    {
        _resources = resources;
        Current = theme;

        // The lists look and behave the same everywhere: a closed one does not take the mouse wheel (TEST-247).
        ClosedListWheel.Set();
        _colours = Colours(theme, SystemParameters.HighContrast);
        _resources.MergedDictionaries.Add(_colours);

        foreach (var file in SharedFiles)
        {
            _resources.MergedDictionaries.Add(Load(file));
        }

        SystemParameters.StaticPropertyChanged += OnSystemChanged;
    }

    public AppTheme Current { get; private set; }

    /// <summary>Raised after a theme is put on screen, so that what shows the mode (the Light / Dark button) says what is on screen.</summary>
    public event EventHandler? Applied;

    public void Apply(AppTheme theme)
    {
        Current = theme;
        Swap(Colours(theme, SystemParameters.HighContrast));
        Applied?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The colour dictionary for a theme. High Contrast replaces both themes.</summary>
    public static ResourceDictionary Colours(AppTheme theme, bool highContrast) =>
        highContrast ? HighContrastColours() : Load($"Colors.{theme}.xaml");

    public void Dispose() => SystemParameters.StaticPropertyChanged -= OnSystemChanged;

    private void OnSystemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast))
        {
            Apply(Current);
        }
    }

    private void Swap(ResourceDictionary colours)
    {
        var index = _resources.MergedDictionaries.IndexOf(_colours);
        _resources.MergedDictionaries[index] = colours;
        _colours = colours;
    }

    private static ResourceDictionary Load(string file) => new()
    {
        Source = new Uri($"pack://application:,,,/SchoolManager.Desktop;component/Theme/{file}", UriKind.Absolute),
    };

    private static ResourceDictionary HighContrastColours()
    {
        var window = SystemColors.WindowColor;
        var text = SystemColors.WindowTextColor;
        var highlight = SystemColors.HighlightColor;
        var onHighlight = SystemColors.HighlightTextColor;
        // Paper is a picture of the printed page, which is always black on white.
        var paper = Load("Colors.Light.xaml");

        var colours = new ResourceDictionary
        {
            ["Paper"] = paper["Paper"],
            ["PaperText"] = paper["PaperText"],
        };

        void Add(Color colour, params string[] names)
        {
            var brush = new SolidColorBrush(colour);
            brush.Freeze();

            foreach (var name in names)
            {
                colours[name] = brush;
            }
        }

        Add(window, "Background", "Surface", "SurfaceAlt", "SuccessSoft", "WarningSoft", "DangerSoft", "InfoSoft", "OnDanger");
        Add(text, "Line", "Edge", "Text", "TextMuted", "Success", "Warning", "Danger", "Info");
        Add(highlight, "Primary", "PrimaryHover", "Selected");
        Add(onHighlight, "OnPrimary", "OnSelected");

        return colours;
    }
}
