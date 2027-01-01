using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Application.Common;
using SchoolManager.Desktop.Common;

namespace SchoolManager.Desktop.Screens.UI42_Settings;

/// <summary>A form of UI-42 with its own Save, which the window shows in its footer.</summary>
public interface ISettingsSection : IUnsavedWork
{
    Button SaveButton { get; }
}

/// <summary>
/// What the forms other than classes and subjects share: the two messages, Save, and knowing whether
/// anything typed is not saved yet.
/// </summary>
public abstract class SettingsSection : UserControl, ISettingsSection
{
    public const string Saved = "Saved.";

    private readonly MessageBar _done = new() { Kind = MessageKind.Success, Margin = new Thickness(0, 0, 0, 8) };
    private readonly MessageBar _refused = new() { Kind = MessageKind.Problem, Margin = new Thickness(0, 0, 0, 8) };
    private readonly TaskCompletionSource _read = new();
    private string? _kept;
    private bool _saving;

    protected SettingsSection()
    {
        var page = new StackPanel();
        page.Children.Add(_done);
        page.Children.Add(_refused);
        page.Children.Add(Fields);
        Content = page;

        SaveButton = new Button { Content = "Save", IsEnabled = false };
        SaveButton.SetResourceReference(StyleProperty, "MainButton");
        SaveButton.Click += async (_, _) => await SaveAsync();

        // Once only: loading again would drop what has not been saved.
        async void Load(object sender, RoutedEventArgs e)
        {
            Loaded -= Load;

            try
            {
                await LoadAsync();
            }
            finally
            {
                _read.TrySetResult();
            }
        }

        Loaded += Load;
    }

    public Button SaveButton { get; }

    public bool HasUnsavedWork => _kept is not null && Snapshot() != _kept;

    /// <summary>True once the saved values are on the screen.</summary>
    public bool IsReady => _kept is not null;

    /// <summary>Ends once the form has been read for the first time, whether that worked or not.</summary>
    public Task FirstRead => _read.Task;

    public string Problem => _refused.Text;

    public string Message => _done.Text;

    protected StackPanel Fields { get; } = new();

    /// <summary>The box that a refused save was about. It gets the cursor (UI_GUIDE.md section 6).</summary>
    protected Control? Wrong { get; set; }

    /// <summary>False while what is on the screen cannot be saved. The form says why.</summary>
    protected virtual bool MaySave => true;

    /// <summary>Puts the saved values on the screen.</summary>
    protected abstract Task<Result> ReadAsync();

    /// <summary>Saves what is on the screen. Null when the user gave up at a question.</summary>
    protected abstract Task<Result?> WriteAsync();

    /// <summary>Everything that Save would save, as text, to compare.</summary>
    protected abstract string Snapshot();

    protected async Task LoadAsync()
    {
        var read = await ReadAsync();

        if (!read.IsSuccess)
        {
            Refuse(read.Error!.Message);
            return;
        }

        _kept = Snapshot();
        SaveButton.IsEnabled = MaySave;
    }

    /// <summary>For a form with a <see cref="MaySave"/> of its own, after each change.</summary>
    protected void CheckSave() => SaveButton.IsEnabled = IsReady && !_saving && MaySave;

    /// <summary>True if everything on the form is saved now.</summary>
    public async Task<bool> SaveAsync()
    {
        // A second Ctrl+S while the first is being saved does nothing.
        if (_saving || !IsReady || !MaySave)
        {
            return false;
        }

        _saving = true;
        var had = KeyboardPlace.IsOn(SaveButton);
        var box = Window.GetWindow(this) is { } window
            && FocusManager.GetFocusedElement(window) is FrameworkElement focused && Fields.IsAncestorOf(focused)
                ? focused
                : null;
        var controls = Controls();
        SaveButton.IsEnabled = false;
        // The page is read again after saving, so anything typed meanwhile would be lost.
        Fields.IsEnabled = false;
        Clear();

        try
        {
            var saved = await WriteAsync();

            if (saved is { IsSuccess: true })
            {
                await LoadAsync();
                Say(Saved);
                return true;
            }

            if (saved is not null)
            {
                Refuse(saved.Error!.Message);
            }

            return false;
        }
        finally
        {
            _saving = false;
            CheckSave();
            Fields.IsEnabled = true;

            if (Wrong is { } wrong)
            {
                Wrong = null;
                wrong.Focus();
            }
            else if (had)
            {
                KeyboardPlace.Return(SaveButton, SaveButton);
            }
            else if (box is not null)
            {
                KeyboardPlace.Return(box, Now(box, controls));
            }
        }
    }

    // Reading the page again can put new boxes on it. Then the one in the same place gets the keyboard
    // (DEC-52), or Save if the page has changed shape.
    private FrameworkElement Now(FrameworkElement was, List<Control> before)
    {
        var now = Controls();
        var place = before.FindIndex(control => control == was);

        return Fields.IsAncestorOf(was) ? was
            : place >= 0 && now.Count == before.Count ? now[place]
            : SaveButton;
    }

    private List<Control> Controls()
    {
        var found = new List<Control>();
        Collect(Fields);
        return found;

        void Collect(DependencyObject part)
        {
            foreach (var child in LogicalTreeHelper.GetChildren(part).OfType<DependencyObject>())
            {
                if (child is Control control)
                {
                    found.Add(control);
                }

                Collect(child);
            }
        }
    }

    protected void Clear()
    {
        _done.Text = string.Empty;
        _refused.Text = string.Empty;
    }

    protected void Say(string message)
    {
        _done.Text = message;
        _done.BringIntoView();
    }

    protected void Refuse(string problem)
    {
        _refused.Text = problem;
        _refused.BringIntoView();
    }

    protected bool Ask(string heading, string message, string act, string keep) =>
        ConfirmBox.Ask(Window.GetWindow(this), heading, message, act, keep);

    protected static TextBox Box(int longest)
    {
        var box = new TextBox { MaxLength = longest };
        box.SetResourceReference(StyleProperty, "InputBox");
        return box;
    }

    protected static FieldLabel Field(string label, FrameworkElement input, double width = 300, bool optional = false) =>
        new() { Label = label, Content = input, Width = width, IsOptional = optional, Margin = new Thickness(0, 0, 12, 8) };

    /// <summary>A field that is at most as wide as it says, and narrower in a narrow window, so it never runs past the right edge (Issue 253).</summary>
    protected static FrameworkElement Capped(string label, FrameworkElement input, double width)
    {
        var field = new FieldLabel { Label = label, Content = input, Margin = new Thickness(0, 0, 12, 8) };
        var holder = new Grid { HorizontalAlignment = HorizontalAlignment.Stretch };
        holder.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = width });
        holder.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        holder.Children.Add(field);
        return holder;
    }

    protected static CheckBox Tick(string text)
    {
        var tick = new CheckBox { Content = text, Margin = new Thickness(0, 0, 16, 8) };
        tick.SetResourceReference(StyleProperty, "Tick");
        return tick;
    }

    protected static TextBlock Text(string text, string style = "Label")
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        block.SetResourceReference(StyleProperty, style);
        return block;
    }

    protected static Button Second(string text)
    {
        var button = new Button { Content = text, Margin = new Thickness(0, 0, 12, 8) };
        button.SetResourceReference(StyleProperty, "SecondButton");
        return button;
    }

    protected static WrapPanel Row(params UIElement[] parts)
    {
        var row = new WrapPanel();

        foreach (var part in parts)
        {
            row.Children.Add(part);
        }

        return row;
    }
}
