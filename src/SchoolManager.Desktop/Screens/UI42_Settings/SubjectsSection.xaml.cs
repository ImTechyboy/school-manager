using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Screens.UI42_Settings;

public partial class SubjectsSection : UserControl, ISettingsSection
{
    private readonly SubjectsViewModel _model;
    private bool _puttingBack;

    // The class and stream last chosen, while they are still being read (BUG-111).
    private (Choice? Level, Choice Stream)? _asked;

    public SubjectsSection(SubjectsViewModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        InitializeComponent();
        DataContext = _model = model;
        Add.Click += (_, _) => _model.AddSubject();
        SaveButton = MakeSaveButton();
        Level.SelectionChanged += async (_, _) => await ChoiceChangedAsync();
        Stream.SelectionChanged += async (_, _) => await ChoiceChangedAsync();
        List.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler(async (_, e) =>
        {
            if (e.OriginalSource is Button { Tag: string what, DataContext: SubjectLine subject })
            {
                await CorrectAsync(what, subject);
            }
        }));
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

        // Compared with the last choice, not with what is on show: the first may still be reading.
        var last = _asked ?? (_model.Class, _model.Stream!);

        // Also raised while the lists are being filled, when nothing has to be done.
        if (_puttingBack || stream is null || (level == last.Level && stream == last.Stream)
            || (level is null && _model.Class is not null))
        {
            return;
        }

        if (_model.HasTicks && !(AskToLeave ?? AskWithBox)())
        {
            ShowChoice();
            return;
        }

        _asked = (level, stream);
        await _model.ShowAsync(level, stream);

        // Unless a later choice is being read, the boxes say whose ticks are on show.
        if (_asked == (level, stream))
        {
            _asked = null;
            ShowChoice();
        }
    }

    // Set from the model after every load: a box that was set by hand no longer follows it.
    private void ShowChoice()
    {
        _puttingBack = true;
        Level.SelectedItem = _model.Class;
        Stream.SelectedItem = _model.Stream;
        _puttingBack = false;
    }

    /// <summary>The new names of a subject, or null. Screen checks answer here.</summary>
    public Func<string, (string Name, string? Hindi)?>? AskName { get; set; }

    /// <summary>Asks before a subject is removed. Screen checks answer here.</summary>
    public Func<string, bool>? ConfirmRemove { get; set; }

    private async Task CorrectAsync(string what, SubjectLine subject)
    {
        var owner = Window.GetWindow(this);

        if (what == "Rename")
        {
            var names = AskName is { } ask
                ? ask(subject.Name)
                : RenameBox.Ask(owner, $"Rename {subject.Name}", subject.Name, subject.HindiName, askHindi: true);

            if (names is not { } typed)
            {
                return;
            }

            await _model.RenameAsync(subject, typed.Name, typed.Hindi);
        }
        else
        {
            var question = $"Remove {subject.Name}?";

            if (!(ConfirmRemove?.Invoke(question)
                ?? ConfirmBox.Ask(owner, question, string.Empty, "Remove subject", "Keep it")))
            {
                return;
            }

            await _model.RemoveAsync(subject);
        }

        Show();

        // The button that was pressed is gone with the old list.
        NewName.Focus();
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
