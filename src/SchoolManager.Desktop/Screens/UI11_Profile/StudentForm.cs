using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Students;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Students;

namespace SchoolManager.Desktop.Screens.UI11_Profile;

/// <summary>
/// One form of the profile's drawer. It knows its boxes, what is wrong with them, and whether anything
/// was changed. The drawer's button saves it. The rules are in the actions.
/// </summary>
public abstract class StudentForm : UserControl
{
    private readonly MessageBar _problem = new() { Kind = MessageKind.Problem, Margin = new Thickness(0, 0, 0, 8) };
    private readonly List<(FieldLabel Field, Func<string?>? Check, Func<string?>? OnSave)> _fields = [];
    private readonly StackPanel _page = new();
    private string? _asOpened;

    protected StudentForm(string title, string saveText)
    {
        Title = title;
        SaveText = saveText;
        Focusable = false;
        _page.Children.Add(_problem);
        _page.Children.Add(Fields);
        Content = _page;
        AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => Typed()));
        AddHandler(Selector.SelectionChangedEvent, new SelectionChangedEventHandler((_, _) => Typed()));
        AddHandler(DatePicker.SelectedDateChangedEvent, new EventHandler<SelectionChangedEventArgs>((_, _) => Typed()));
        AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler((_, _) => Typed()));
        AddHandler(ToggleButton.UncheckedEvent, new RoutedEventHandler((_, _) => Typed()));
    }

    public string Title { get; }

    public string SaveText { get; }

    /// <summary>Shown on the page after saving.</summary>
    public virtual string DoneText => "Saved.";

    /// <summary>Why the drawer's button is off, or null when the form can be saved. The form says the same on its page.</summary>
    public virtual string? CannotSave => null;

    public bool HasChanges => _asOpened is not null && Snapshot() != _asOpened;

    public event EventHandler? Changed;

    /// <summary>The page has to be read again once the form is closed, although nothing was saved.</summary>
    public bool IsOld { get; protected set; }

    public string Problem => _problem.Text;

    protected StackPanel Fields { get; } = new();

    public abstract Task<Result> SaveAsync();

    /// <summary>Everything that can be changed, as text, to compare.</summary>
    protected abstract string Snapshot();

    /// <summary>The box that a refusal of the action is about. Null shows it above the form.</summary>
    protected virtual FieldLabel? FieldFor(string message) => null;

    /// <summary>True for a refusal that means the page shows something that has changed since.</summary>
    public virtual bool MeansOld(string message) => message == ConcurrentChange.Message;

    /// <summary>Called by a form once its boxes are filled.</summary>
    protected void Opened() => _asOpened = Snapshot();

    /// <summary>For a change that no box tells about, such as a chosen file.</summary>
    protected void Typed()
    {
        if (_asOpened is not null)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <param name="check">Gives what is wrong with the box, when the user leaves it and on Save.</param>
    /// <param name="onSave">What is wrong only once the whole form is filled.</param>
    protected FieldLabel Add(
        string label, FrameworkElement box, Func<string?>? check = null, bool optional = false, Panel? into = null,
        Func<string?>? onSave = null)
    {
        ArgumentNullException.ThrowIfNull(box);
        var field = new FieldLabel { Label = label, Content = box, IsOptional = optional, Margin = new Thickness(0, 0, 0, 8) };
        _fields.Add((field, check, onSave));

        if (check is not null)
        {
            box.IsKeyboardFocusWithinChanged += (_, e) =>
            {
                // A drop-down list or calendar that opens has the keyboard, and the user has not left yet.
                if (e.NewValue is false && IsEnabled && IsVisible && box is not (ComboBox { IsDropDownOpen: true } or DatePicker { IsDropDownOpen: true }))
                {
                    field.Error = check() ?? string.Empty;
                }
            };
        }

        (into ?? Fields).Children.Add(field);
        return field;
    }

    /// <summary>Takes the boxes of a part that is drawn again out of the checks.</summary>
    protected void Forget(Panel part)
    {
        ArgumentNullException.ThrowIfNull(part);
        _fields.RemoveAll(one => part.Children.Contains(one.Field));
        part.Children.Clear();
    }

    /// <summary>Shows everything that is wrong, and puts the cursor in the first wrong box.</summary>
    public bool Check()
    {
        // A date being typed is read only when the cursor leaves it.
        if (Keyboard.FocusedElement is DatePickerTextBox { TemplatedParent: DatePicker date })
        {
            CommitDate(date);
        }

        _problem.Text = string.Empty;

        foreach (var (field, check, onSave) in _fields)
        {
            field.Error = check?.Invoke() ?? onSave?.Invoke() ?? string.Empty;
        }

        return !FocusFirstError();
    }

    public void Refuse(string message)
    {
        if (FieldFor(message) is { } field)
        {
            // The cursor goes there once the boxes are on again.
            field.Error = message;
        }
        else
        {
            _problem.Text = message;
            _problem.BringIntoView();
        }
    }

    public bool FocusFirstError()
    {
        var wrong = _fields.Select(one => one.Field).FirstOrDefault(field => field.ShownError.Length > 0);

        if (wrong?.Content is UIElement content && !content.Focus())
        {
            // A group of boxes cannot take the keyboard itself: it goes to the first box inside.
            content.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }

        wrong?.BringIntoView();
        return wrong is not null;
    }

    protected static string? Missing(string? text, string message) => string.IsNullOrWhiteSpace(text) ? message : null;

    /// <summary>DEC-77: receipts cannot be printed with other letters.</summary>
    protected static string? WrongLetters(string? name) => NameLetters.CanPrint(name) ? null : StudentMessages.WrongLetters;

    protected static DateOnly? DayOf(DatePicker date) =>
        date?.SelectedDate is { } day ? DateOnly.FromDateTime(day) : null;

    // Enter is the key with which the box itself reads what was typed.
    private static void CommitDate(DatePicker date)
    {
        if (PresentationSource.FromVisual(date) is { } source && Keyboard.FocusedElement is UIElement box)
        {
            box.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Enter) { RoutedEvent = Keyboard.KeyDownEvent });
        }
    }
}
