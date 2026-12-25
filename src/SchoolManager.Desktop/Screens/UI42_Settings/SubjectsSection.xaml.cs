using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Screens.UI42_Settings;

public partial class SubjectsSection : UserControl, IUnsavedWork
{
    private readonly SubjectsViewModel _model;
    private bool _puttingBack;

    public SubjectsSection(SubjectsViewModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        InitializeComponent();
        DataContext = _model = model;
        Add.Click += (_, _) => _model.AddSubject();
        SaveButton = MakeSaveButton();
        Level.SelectionChanged += async (_, _) => await ChoiceChangedAsync();
        Stream.SelectionChanged += async (_, _) => await ChoiceChangedAsync();
        NewName.KeyDown += OnEnter;
        NewHindiName.KeyDown += OnEnter;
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

    /// <summary>Asks before ticks not yet saved are dropped. False if the user keeps editing.</summary>
    public Func<bool>? AskToLeave { get; set; }

    private async Task ChoiceChangedAsync()
    {
        var level = Level.SelectedItem as Choice;
        var stream = Stream.SelectedItem as Choice;

        // Also raised while the lists are being filled, when nothing has to be done.
        if (_puttingBack || stream is null || (level == _model.Class && stream == _model.Stream)
            || (level is null && _model.Class is not null))
        {
            return;
        }

        if (_model.HasTicks && !(AskToLeave ?? AskWithBox)())
        {
            _puttingBack = true;
            Level.SelectedItem = _model.Class;
            Stream.SelectedItem = _model.Stream;
            _puttingBack = false;
            return;
        }

        await _model.ShowAsync(level, stream);

        // If it could not be read, the boxes go back to the class whose ticks are on show.
        if (_model.Problem.Length > 0)
        {
            _puttingBack = true;
            Level.SelectedItem = _model.Class;
            Stream.SelectedItem = _model.Stream;
            _puttingBack = false;
        }
    }

    private bool AskWithBox() => ConfirmBox.LeaveWithoutSaving(Window.GetWindow(this));

    private void OnEnter(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _model.AddSubject();
            NewName.Focus();
            e.Handled = true;
        }
    }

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
