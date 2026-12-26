using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Screens.UI42_Settings;

public partial class ClassesSection : UserControl, ISettingsSection
{
    private readonly ClassesViewModel _model;

    /// <param name="teachers">The class and subject teachers, or null where they are not offered.</param>
    public ClassesSection(ClassesViewModel model, FrameworkElement? teachers = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        InitializeComponent();
        TeacherHost.Content = teachers;
        DataContext = _model = model;
        Add.Click += (_, _) => _model.AddSection();
        SaveButton = MakeSaveButton();
        List.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler(async (_, e) =>
        {
            if (e.OriginalSource is Button { Tag: string what, DataContext: SectionItem section })
            {
                await CorrectAsync(what, section);
            }
        }));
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

    public bool HasUnsavedWork => _model.HasChanges || TeacherHost.Content is TeachersPanel { HasUnsavedWork: true };

    /// <summary>The new name of a section, or null. Screen checks answer here.</summary>
    public Func<string, string?>? AskName { get; set; }

    /// <summary>Asks before a section is removed. Screen checks answer here.</summary>
    public Func<string, bool>? ConfirmRemove { get; set; }

    private async Task CorrectAsync(string what, SectionItem section)
    {
        var owner = Window.GetWindow(this);

        if (what == "Rename")
        {
            var name = AskName is { } ask ? ask(section.Name) : RenameBox.Ask(owner, $"Rename section {section.Label}", section.Name)?.Name;

            if (name is null)
            {
                return;
            }

            await _model.RenameAsync(section, name);
        }
        else
        {
            var question = $"Remove section {section.Label}?";

            if (!(ConfirmRemove?.Invoke(question)
                ?? ConfirmBox.Ask(owner, question, string.Empty, "Remove section", "Keep it")))
            {
                return;
            }

            await _model.RemoveAsync(section);
        }

        Show();

        // The button that was pressed is gone with the old list.
        SectionName.Focus();
    }

    // The page may be scrolled down, so the answer is brought into sight.
    private void Show()
    {
        if (_model.Problem.Length > 0)
        {
            Refused.BringIntoView();
        }
        else if (_model.Message.Length > 0)
        {
            Done.BringIntoView();
        }
    }

    private async Task SaveAsync()
    {
        var had = KeyboardPlace.IsOn(SaveButton);
        await _model.SaveAsync();
        Show();

        if (had)
        {
            KeyboardPlace.Return(SaveButton, SaveButton);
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
