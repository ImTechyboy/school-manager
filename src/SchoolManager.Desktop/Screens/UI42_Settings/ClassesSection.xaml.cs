using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Screens.UI42_Settings;

public partial class ClassesSection : UserControl, IUnsavedWork
{
    private readonly ClassesViewModel _model;

    public ClassesSection(ClassesViewModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        InitializeComponent();
        DataContext = _model = model;
        Add.Click += (_, _) => _model.AddSection();
        Save.Click += async (_, _) => await SaveAsync();
        SectionName.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                _model.AddSection();
                e.Handled = true;
            }
        };

        // Ctrl+S is the main button (UI_GUIDE.md section 8).
        PreviewKeyDown += async (_, e) =>
        {
            if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control)
            {
                e.Handled = true;
                await SaveAsync();
            }
        };
        
        // Once only: loading again would drop what has not been saved.
        async void Load(object sender, RoutedEventArgs e)
        {
            Loaded -= Load;
            await _model.LoadAsync();
        }

        Loaded += Load;
    }

    public bool HasUnsavedWork => _model.HasChanges;

    private async Task SaveAsync()
    {
        // A second press while the first is being saved does nothing.
        Save.IsEnabled = false;

        try
        {
            await _model.SaveAsync();
        }
        finally
        {
            Save.IsEnabled = true;
        }
    }
}
