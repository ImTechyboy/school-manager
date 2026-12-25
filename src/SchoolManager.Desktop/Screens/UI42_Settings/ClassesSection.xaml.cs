using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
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
        SaveButton = MakeSaveButton();
        SectionName.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                _model.AddSection();
                e.Handled = true;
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

    public Button SaveButton { get; }

    public bool HasUnsavedWork => _model.HasChanges;

    private async Task SaveAsync()
    {
        await _model.SaveAsync();

        // The page may be scrolled down, so the answer is brought into sight.
        if (_model.Problem.Length > 0)
        {
            Refused.BringIntoView();
        }
        else if (_model.Message.Length > 0)
        {
            Done.BringIntoView();
        }
    }

    private Button MakeSaveButton()
    {
        var save = new Button { Content = "Save" };
        save.SetResourceReference(StyleProperty, "MainButton");
        save.SetBinding(IsEnabledProperty, new Binding(nameof(_model.CanSave)) { Source = _model });
        save.Click += async (_, _) => await SaveAsync();
        return save;
    }
}
