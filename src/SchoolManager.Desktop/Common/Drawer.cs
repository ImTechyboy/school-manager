using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace SchoolManager.Desktop.Common;

/// <summary>
/// The side drawer (UI_GUIDE.md sections 6 and 7): 430 wide, from the right, over a list that stays in
/// view. One column of fields is the content, and <see cref="Buttons"/> stay at the bottom. Esc closes it,
/// and asks first when <see cref="HasChanges"/> is set. A screen closes it after saving by setting
/// <see cref="IsOpen"/>, which never asks.
/// </summary>
public sealed class Drawer : ContentControl, IUnsavedWork
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(string), typeof(Drawer), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty ButtonsProperty = DependencyProperty.Register(
        nameof(Buttons), typeof(object), typeof(Drawer));

    public static readonly DependencyProperty HasChangesProperty = DependencyProperty.Register(
        nameof(HasChanges), typeof(bool), typeof(Drawer),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public static readonly DependencyProperty IsOpenProperty = DependencyProperty.Register(
        nameof(IsOpen), typeof(bool), typeof(Drawer),
        new FrameworkPropertyMetadata(
            false,
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (sender, _) => ((Drawer)sender).OpenOrClose()));

    private Window? _window;
    private IInputElement? _cameFrom;
    private Thickness? _besideWas;

    public Drawer()
    {
        Visibility = Visibility.Collapsed;

        // A drawer that left the screen no longer takes Esc (BUG-063).
        Unloaded += (_, _) => StopListening();
        Loaded += (_, _) =>
        {
            if (IsOpen)
            {
                Listen();
            }
        };
    }

    public event EventHandler? Closed;

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public object? Buttons
    {
        get => GetValue(ButtonsProperty);
        set => SetValue(ButtonsProperty, value);
    }

    /// <summary>
    /// The list in the same cell as this drawer. While the drawer is open the list stops where the drawer starts,
    /// so nothing of it is covered, such as the total row (Issue 235).
    /// </summary>
    public FrameworkElement? Beside { get; set; }

    public bool HasChanges
    {
        get => (bool)GetValue(HasChangesProperty);
        set => SetValue(HasChangesProperty, value);
    }

    public bool IsOpen
    {
        get => (bool)GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    bool IUnsavedWork.HasUnsavedWork => IsOpen && HasChanges;

    /// <summary>Asks "Leave without saving?" and gives true for Leave. Replaced only by checks.</summary>
    public Func<Window?, bool> AskToLeave { get; set; } = ConfirmBox.LeaveWithoutSaving;

    /// <summary>Closes the drawer as the user would. False when they chose to keep editing.</summary>
    public bool RequestClose()
    {
        if (IsOpen && HasChanges && !AskToLeave(Window.GetWindow(this)))
        {
            return false;
        }

        SetCurrentValue(IsOpenProperty, false);
        return true;
    }

    /// <summary>For a drawer with nothing to fill in: the keyboard goes to Close (DEC-48).</summary>
    public void FocusClose() => (GetTemplateChild("PART_Close") as UIElement)?.Focus();

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        if (GetTemplateChild("PART_Close") is ButtonBase close)
        {
            close.Click += (_, _) => RequestClose();
        }
    }

    private void OpenOrClose()
    {
        if (IsOpen)
        {
            Visibility = Visibility.Visible;
            _cameFrom = Keyboard.FocusedElement;

            if (Beside is { } list && _besideWas is null)
            {
                _besideWas = list.Margin;
                list.Margin = new Thickness(list.Margin.Left, list.Margin.Top, list.Margin.Right + Width, list.Margin.Bottom);
            }

            Listen();

            // After what the click or Enter that opened it still has to do, so the cursor is not taken back.
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                // The first box of the fields, not the Close button above them.
                if (IsOpen && Content is UIElement fields)
                {
                    fields.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
                }
            });
            return;
        }

        Visibility = Visibility.Collapsed;
        SetCurrentValue(HasChangesProperty, false);

        if (Beside is { } beside && _besideWas is { } was)
        {
            beside.Margin = was;
            _besideWas = null;
        }

        StopListening();

        _cameFrom?.Focus();
        _cameFrom = null;
        Closed?.Invoke(this, EventArgs.Empty);
    }

    // On the window, so Esc works while the cursor is in the list. An open drop-down takes Esc first.
    private void Listen()
    {
        StopListening();
        _window = Window.GetWindow(this);

        if (_window is not null)
        {
            _window.KeyDown += OnWindowKey;
        }
    }

    private void StopListening()
    {
        if (_window is not null)
        {
            _window.KeyDown -= OnWindowKey;
            _window = null;
        }
    }

    private void OnWindowKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !e.Handled)
        {
            e.Handled = true;
            RequestClose();
        }
    }
}
