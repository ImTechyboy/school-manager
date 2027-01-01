using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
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
    private ScrollViewer? _page;
    private double _wasAcross;
    private FrameworkElement? _beside;
    private bool _fromTable;
    private readonly List<FrameworkElement> _clear = [];
    private readonly List<(FrameworkElement Part, Thickness Was)> _moved = [];
    private FrameworkElement? _host;

    /// <summary>The list needs at least this much of the page beside an open panel. With less, the panel takes the whole page.</summary>
    private const double ListLeast = 300;

    /// <summary>The width of the panel, as the style sets it.</summary>
    private const double PanelWidth = 430;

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
    public FrameworkElement? Beside
    {
        get => _beside;
        set
        {
            if (ReferenceEquals(_beside, value))
            {
                return;
            }

            // Another element while the panel is open (the tab was drawn again): the margin moves to it.
            var open = IsOpen;
            GiveBackRoom();
            _beside = value;

            if (open)
            {
                TakeRoom();
            }
        }
    }

    /// <summary>
    /// A part above or under the list, such as the boxes that filter it. While the panel is open it stops where the panel
    /// starts, like <see cref="Beside"/>, so no box of it is hidden under the panel (Issue 253).
    /// </summary>
    public void KeepClear(FrameworkElement part)
    {
        ArgumentNullException.ThrowIfNull(part);

        if (!_clear.Contains(part))
        {
            _clear.Add(part);
        }
    }

    // A page too narrow to leave the list its room has the panel over the whole page, so nothing of the list is half hidden.
    private bool TakesWholePage => _host is { ActualWidth: > 0 } host && host.ActualWidth - PanelWidth < ListLeast;

    private void TakeRoom()
    {
        _host ??= Parent as FrameworkElement;

        if (_host is not null)
        {
            _host.SizeChanged -= OnHostSized;
            _host.SizeChanged += OnHostSized;
        }

        if (TakesWholePage)
        {
            HorizontalAlignment = HorizontalAlignment.Stretch;
            Width = double.NaN;
            return;
        }

        ClearValue(WidthProperty);
        ClearValue(HorizontalAlignmentProperty);

        var parts = new List<FrameworkElement>(_clear);

        if (_beside is not null)
        {
            parts.Insert(0, _beside);
        }

        foreach (var part in parts.Where(part => !_moved.Exists(one => one.Part == part)))
        {
            _moved.Add((part, part.Margin));
            part.Margin = new Thickness(part.Margin.Left, part.Margin.Top, part.Margin.Right + PanelWidth, part.Margin.Bottom);
        }
    }

    private void GiveBackRoom()
    {
        foreach (var (part, was) in _moved)
        {
            part.Margin = was;
        }

        _moved.Clear();

        if (_host is not null)
        {
            _host.SizeChanged -= OnHostSized;
        }
    }

    // The window was snapped or made wider while the panel is open: the room is worked out again.
    private void OnHostSized(object sender, SizeChangedEventArgs e)
    {
        if (IsOpen && e.WidthChanged)
        {
            GiveBackRoom();
            TakeRoom();
        }
    }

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
            // In a window narrower than the page the list may be scrolled to the right; it is put back when the drawer closes (BUG-722).
            _page = FindPage();
            _wasAcross = _page?.HorizontalOffset ?? 0;
            Visibility = Visibility.Visible;
            _cameFrom = Keyboard.FocusedElement;
            _fromTable = Beside is ListTable table && _cameFrom is DependencyObject at && table.IsAncestorOf(at);

            TakeRoom();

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

        GiveBackRoom();

        StopListening();

        // A cell of a column that was hidden meanwhile is gone: the keyboard goes to the row (BUG-719).
        if (_cameFrom?.Focus() != true && _fromTable && Beside is ListTable back)
        {
            back.FocusRow();
        }

        _cameFrom = null;
        _fromTable = false;
        PutPageBack();
        Closed?.Invoke(this, EventArgs.Empty);
    }

    private ScrollViewer? FindPage()
    {
        DependencyObject? at = this;

        while (at is not null)
        {
            at = VisualTreeHelper.GetParent(at);

            if (at is ScrollViewer scroll)
            {
                return scroll;
            }
        }

        return null;
    }

    private void PutPageBack()
    {
        if (_page is not { } scroll)
        {
            return;
        }

        var across = _wasAcross;
        _page = null;
        scroll.ScrollToHorizontalOffset(across);

        // After the layout that follows the close, and after the cursor has gone back to the list.
        // Not when the close was because another page opened: the drawer has left the page, and that page starts at its left side.
        // And once more when the dispatcher has nothing else to do: a step that follows the close in the same layout (the cursor going back to the
        // list asks for its row to be brought into view, and the page moves to the left end of a wide part) may come after the first one and
        // would leave the page at 0 for good.
        void Restore()
        {
            if (ReferenceEquals(FindPage(), scroll))
            {
                scroll.ScrollToHorizontalOffset(across);
            }
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Restore);
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, Restore);
    }

    // On the window, so Esc works while the cursor is in the list. An open drop-down takes Esc first.
    private void Listen()
    {
        StopListening();
        _window = Window.GetWindow(this);

        if (_window is not null)
        {
            _window.PreviewKeyDown += OnWindowPreviewKey;
            _window.KeyDown += OnWindowKey;
        }
    }

    private void StopListening()
    {
        if (_window is not null)
        {
            _window.PreviewKeyDown -= OnWindowPreviewKey;
            _window.KeyDown -= OnWindowKey;
            _window = null;
        }
    }

    private readonly EscapeGate _escape = new();

    private void OnWindowPreviewKey(object sender, KeyEventArgs e) => _escape.Before(this, e);

    private void OnWindowKey(object sender, KeyEventArgs e)
    {
        if (_escape.IsForWindow(e))
        {
            e.Handled = true;
            RequestClose();
        }
    }
}
