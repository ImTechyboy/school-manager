using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Reports;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI46_About;
using SchoolManager.Desktop.Screens.UI47_Problem;
using SchoolManager.Desktop.Theme;

namespace SchoolManager.Desktop.Shell;

/// <summary>What the frame needs from the app.</summary>
/// <param name="Backups">Null when there is no data to back up.</param>
public sealed record ShellServices(
    CurrentUser User, ThemeService Themes, IUserChoices Choices, BackupRunner? Backups, Action<Exception> Log)
{
    /// <summary>Makes the content of a page. Without it, a page only says that it is not built yet.</summary>
    public Func<PageId, FrameworkElement?>? Pages { get; init; }

    /// <summary>For the quick search. Without it there is none.</summary>
    public ISearchQueries? Search { get; init; }

    /// <summary>For "Save problem report". Without it the button is off.</summary>
    public ProblemReport? Report { get; init; }

    /// <summary>Set in Practice mode, for the PRACTICE bar (RULE-43).</summary>
    public PracticeActions? Practice { get; init; }
}

/// <summary>The frame around every screen (UI_GUIDE.md section 2).</summary>
public partial class ShellWindow : Window
{
    private const double NarrowBelow = 1200;

    // Issue 236: a window may be as narrow as half of a 1366 x 768 screen at 125% (546 units). A page is made for 992 units: the
    // smallest window of DEC-20 (1080) less the folded menu (56) and the page edges (32), with no scroll bar of its own (975 with one).
    // Narrower than 1080 units a page keeps 992 and scrolls sideways, so that nothing is cut off. A page that is wide enough is not
    // touched.
    private const double SidewaysBelow = 1080;

    // Issue 253 (DEC-155, BUG-758): a page that fits a narrow window is never shorter than this when the window is under NarrowPageBelow wide,
    // so the filter boxes cannot push the list out of sight. It scrolls down, never sideways.
    private const double NarrowPageBelow = 700;
    private const double NarrowPageLeast = 460;
    private const double PageLeast = 992;
    private const double PageEdges = 32;
    private const double ScrollBarRoom = 17;

    // Under this the name of the app and of the user, the "Ctrl K" and the long words of the PRACTICE bar make room.
    private const double CompactBelow = 820;

    // WM_NCLBUTTONDOWN
    private const int TitleBarPressed = 0x00A1;

    // The second press of a quick double click comes as this message, and is a press like the first (BUG-698).
    private const int TitleBarDoublePressed = 0x00A3;

    // The message for a backup that cannot be written (ARCHITECTURE.md section 6).
    private const string BackupFailed =
        "The backup could not be saved. Check that the disk is connected, has free space and is not read-only, then try again.";

    private static readonly TimeSpan BackupEvery = TimeSpan.FromMinutes(3);

    private readonly ShellServices _services;
    private readonly DispatcherTimer _timer = new() { Interval = BackupEvery };
    private UserChoices _choices;
    private (bool Folded, PageId Current)? _railShows;
    private bool _backupFailed;
    private string? _warning;
    private bool _closing;
    private bool _closeNow;
    private IPageFooter? _footerPage;
    private IInputElement? _beforeSearch;
    private bool _redirecting;

    public ShellWindow(ShellServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
        _choices = services.Choices.Read(services.User.Id);
        InitializeComponent();

        if (services.Practice is { } practice)
        {
            AddPracticeBar(practice);
        }

        Bar.UserName.Text = services.User.Name;
        Bar.MenuButton.Click += (_, _) =>
        {
            CloseSearch();
            PressMenu();
        };
        Bar.AboutButton.Click += (_, _) =>
        {
            CloseSearch();
            CloseMenu();
            Go(PageId.About);
        };
        Bar.ThemeButton.Click += (_, _) => SwitchTheme();
        Bar.MinimiseButton.Click += (_, _) => WindowState = WindowState.Minimized;
        Bar.MaximiseButton.Click += (_, _) =>
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        Bar.CloseButton.Click += (_, _) => Close();
        StateChanged += (_, _) =>
        {
            Bar.MaximiseIcon.SetResourceReference(
                System.Windows.Shapes.Path.DataProperty,
                WindowState == WindowState.Maximized ? "IconRestore" : "IconMaximise");
            KeepInsideScreen();
        };
        SourceInitialized += (_, _) => KeepInsideScreen();
        SizeChanged += (_, _) => KeepInsideScreen();

        Rail.Chosen += (_, page) => Go(page);
        Menu.Chosen += (_, page) =>
        {
            CloseMenu();
            Go(page);
        };
        Rail.LockAsked += (_, _) => LockAsked?.Invoke(this, EventArgs.Empty);
        Menu.LockAsked += (_, _) =>
        {
            CloseMenu();
            LockAsked?.Invoke(this, EventArgs.Empty);
        };
        Outside.MouseDown += (_, _) => CloseMenu();
        SearchButton.Click += (_, _) => OpenSearch();
        Finder.CloseAsked += (_, _) => CloseSearch();
        Finder.Chosen += OnFound;

        if (services.Search is { } search)
        {
            Finder.Start(search, services.User);
        }
        else
        {
            SearchButton.Visibility = Visibility.Collapsed;
        }

        PreviewMouseDown += OnAnyMouseDown;
        PreviewKeyDown += OnAnyKey;
        Root.SizeChanged += (_, _) =>
        {
            Arrange();
            FitPage();
        };
        Holder.RequestBringIntoView += OnBringIntoView;

        // Another tab of Fees or of Staff is a new page: it starts at its left side (BUG-716).
        TitlePart.AddHandler(
            System.Windows.Controls.Primitives.Selector.SelectionChangedEvent,
            new SelectionChangedEventHandler((_, _) => PageScroll.ScrollToLeftEnd()));
        _timer.Tick += async (_, _) => await BackUpAsync(BackupMoment.WhileOpen);

        // The look follows the PC, not the person (Issue 255): the mode that is on screen stays when another user logs in, and is kept
        // on this user's row, so the login screen, which shows the last user's choice, shows the same mode the next time.
        var onScreen = services.Themes.Current == AppTheme.Dark;

        if (_choices.Dark != onScreen)
        {
            Choose(_choices with { Dark = onScreen });
        }

        // The button says what pressing it does, whoever put the other mode on screen.
        EventHandler showMode = (_, _) => Bar.ThemeButton.Content = _services.Themes.Current == AppTheme.Dark ? "Light" : "Dark";
        _services.Themes.Applied += showMode;
        Closed += (_, _) => _services.Themes.Applied -= showMode;

        ApplyTheme();
        Show(PageId.Home);
    }

    /// <summary>The user pressed Lock / Out.</summary>
    public event EventHandler? LockAsked;

    /// <summary>Something was chosen in the quick search. The app opens it.</summary>
    public event EventHandler<SearchHit>? SearchChosen;

    public PageId Current { get; private set; }

    public bool IsPractice => _services.Practice is not null;

    // Under the page, so that it stays on every page and the menu keeps its full height.
    private void AddPracticeBar(PracticeActions actions)
    {
        Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var bar = new PracticeBar(actions);
        Grid.SetRow(bar, 2);
        Grid.SetColumn(bar, 1);
        Grid.SetRowSpan(Rail, 2);

        // The menu and the search that lie over the page lie over the bar too.
        Grid.SetRowSpan(Over, 2);
        Grid.SetRowSpan(Finder, 2);
        Grid.SetRowSpan(Wait, 3);

        // Before them, so that they are drawn above it, and after the page, so that Tab comes to it last.
        Root.Children.Insert(Root.Children.IndexOf(Over), bar);
    }

    /// <summary>True if something on the page would be lost.</summary>
    public bool HoldsUnsavedWork => Page.Content is DependencyObject page && HasUnsaved(page);

    /// <summary>True once the window has begun to close.</summary>
    public bool IsClosingDown => _closing;

    /// <summary>For "Log in as someone else": closes without a question and without ending the app.</summary>
    public void CloseForSwitch()
    {
        _timer.Stop();
        _closeNow = true;
        Close();
    }

    /// <summary>
    /// While a restore replaces the data, nothing here may read or save it: no backup, no lock and
    /// no closing. After a restore that failed and changed nothing, all of it goes on.
    /// </summary>
    public void HoldStill(bool hold)
    {
        _closing = hold;
        _timer.IsEnabled = !hold;
    }

    public bool IsMenuOpen => Over.Visibility == Visibility.Visible;

    public bool IsSearchOpen => Finder.Visibility == Visibility.Visible;

    private bool Narrow => (Root.ActualWidth > 0 ? Root.ActualWidth : Width) < NarrowBelow;

    /// <summary>Asks first if the page holds unsaved work (DEC-38). False if the user stays.</summary>
    public Func<bool> AskToLeave { get; set; } = null!;

    public bool Go(PageId page)
    {
        if (!MayLeave())
        {
            return false;
        }

        Show(page);
        return true;
    }

    /// <summary>UI-47, in place of the page.</summary>
    public void ShowProblem(string number)
    {
        CloseMenu();
        CloseSearch();
        Wait.Visibility = Visibility.Collapsed;
        var failed = Current;
        ShowFooter(null);
        TitlePart.Content = null;
        Page.Content = new ProblemView(number, () => Show(failed), () => Show(PageId.Home), _services.Report);
        PageScroll.ScrollToLeftEnd();
    }

    /// <summary>Called once the window is up: the first backup, and then every few minutes.</summary>
    public async Task StartBackupsAsync()
    {
        _timer.Start();
        await BackUpAsync(BackupMoment.Start);
    }

    /// <summary>
    /// A problem found while the app is open, such as by the weekly check. It stays until the app
    /// is closed.
    /// </summary>
    public void Warn(string message, int? code = null)
    {
        _warning = message;
        _services.Log(new DataWarning(code));
        ShowNotice();
    }

    // The red message over the page. A warning about the data comes before one about backups.
    private void ShowNotice() =>
        Notice.Text = _warning ?? (Current == PageId.Home && _backupFailed ? BackupFailed : string.Empty);

    // Windows itself takes clicks on the empty part of the title bar, so they are heard here (DEC-21).
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        HwndSource.FromHwnd(new WindowInteropHelper(this).Handle).AddHook(
            (IntPtr window, int message, IntPtr w, IntPtr l, ref bool handled) => OnWindowMessage(message, w, l, ref handled));
    }

    private bool _maximisePressed;
    private const int HitTest = 0x0084;
    private const int NcLeftUp = 0x00A2;
    private const int NcMouseLeave = 0x02A2;
    private const int MaximiseButtonHit = 9;

    /// <summary>
    /// Windows 11 shows its snap layouts only over a button that answers "I am the maximise button" to the hit test of the title bar. The
    /// button is drawn by the app, so it answers for itself, and then Windows sends the mouse over it as title bar messages, not as
    /// clicks: the hover look and the click are done here (the click also works on Windows 10, which shows no layouts).
    /// </summary>
    public IntPtr OnWindowMessage(int message, IntPtr w, IntPtr l, ref bool handled)
    {
        switch (message)
        {
            case TitleBarPressed:
            case TitleBarDoublePressed:
                CloseMenu();
                _maximisePressed = w.ToInt32() == MaximiseButtonHit;

                if (_maximisePressed)
                {
                    handled = true;
                    ShowMaximiseHover(true);
                }

                break;

            case HitTest when IsOverMaximise(l):
                handled = true;
                ShowMaximiseHover(true);
                return new IntPtr(MaximiseButtonHit);

            case HitTest:
                ShowMaximiseHover(false);
                break;

            case NcLeftUp when w.ToInt32() == MaximiseButtonHit:
                handled = true;

                // Like every button: the press and the release are both on it (BUG-692).
                if (_maximisePressed)
                {
                    _maximisePressed = false;
                    Bar.MaximiseButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                }

                break;

            case NcLeftUp:
                _maximisePressed = false;
                break;

            case NcMouseLeave:
                _maximisePressed = false;
                ShowMaximiseHover(false);
                break;
        }

        return IntPtr.Zero;
    }

    // The point of a title bar message is in screen pixels, in the two halves of the long value.
    private bool IsOverMaximise(IntPtr point)
    {
        if (!Bar.MaximiseButton.IsVisible)
        {
            return false;
        }

        var (x, y) = ((short)(point.ToInt64() & 0xFFFF), (short)((point.ToInt64() >> 16) & 0xFFFF));
        var scale = VisualTreeHelper.GetDpi(this);
        var button = Bar.MaximiseButton;
        var top = button.PointToScreen(new Point(0, 0));
        return x >= top.X && x < top.X + (button.ActualWidth * scale.DpiScaleX) && y >= top.Y && y < top.Y + (button.ActualHeight * scale.DpiScaleY);
    }

    // Windows does not tell WPF that the pointer is over the button, so its quiet hover look is set here.
    private void ShowMaximiseHover(bool on)
    {
        if (on)
        {
            Bar.MaximiseButton.SetResourceReference(BackgroundProperty, "SurfaceAlt");
        }
        else
        {
            Bar.MaximiseButton.ClearValue(BackgroundProperty);
        }
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);

        if (e.Cancel || _closeNow)
        {
            return;
        }

        if (_closing || !MayLeave())
        {
            e.Cancel = true;
            return;
        }

        if (_services.Backups is not { } backups)
        {
            return;
        }

        // Closing waits for a backup that is due, then goes on, whether it worked or not (DEC-39).
        e.Cancel = true;
        _closing = true;
        _timer.Stop();
        CloseMenu();

        // Nothing can be typed from here on: the window will not ask about unsaved work again.
        Root.IsEnabled = false;

        try
        {
            await Dispatcher.Yield(DispatcherPriority.Background);
            var made = await backups.BackUpIfDueAsync(BackupMoment.Closing, () => Wait.Visibility = Visibility.Visible);

            if (!made.IsSuccess)
            {
                _services.Log(new BackupNotMade(made.Error!));
            }
        }
        catch (Exception error)
        {
            _services.Log(error);
        }
        finally
        {
            _closeNow = true;
            Close();
        }
    }

    /// <summary>Asks first if the page holds unsaved work. False if the user stays.</summary>
    public bool MayLeave() =>
        Page.Content is not DependencyObject page || !HasUnsaved(page) || (AskToLeave ?? AskWithBox)();

    private static bool HasUnsaved(DependencyObject page) => UnsavedWork.In(page);

    private bool AskWithBox() => ConfirmBox.LeaveWithoutSaving(this);

    private void Show(PageId page)
    {
        // Set first, so that "Try again" after a failure comes back to this page.
        Current = page;
        var item = page == PageId.About
            ? Navigation.About
            : Navigation.For(_services.User.Role).FirstOrDefault(i => i.Page == page);

        if (item is null)
        {
            Current = PageId.Home;
            item = Navigation.For(_services.User.Role)[0];
        }

        PageName.Text = item.Title;
        ShowNotice();
        Arrange();
        Page.Content = null;
        Page.Content = Current == PageId.About && _services.Report is { } report
            ? new AboutView(report)
            : _services.Pages?.Invoke(Current) ?? NotBuilt();
        TitlePart.Content = (Page.Content as IPageTitle)?.TitlePart;
        ShowFooter(Page.Content as IPageFooter);
        PageScroll.ScrollToTop();

        FitPage();

        // A new page starts at its left side, as it starts at its top (BUG-716).
        PageScroll.ScrollToLeftEnd();
    }

    // The page's main button, in the footer.
    private void ShowFooter(IPageFooter? page)
    {
        if (_footerPage is not null)
        {
            _footerPage.MainButtonChanged -= OnMainButtonChanged;
        }

        _footerPage = page;

        if (_footerPage is not null)
        {
            _footerPage.MainButtonChanged += OnMainButtonChanged;
        }

        FillFooter();
    }

    // A page that shows a form or a profile in place of its list changes whether it fits a narrow window.
    private void OnMainButtonChanged(object? sender, EventArgs e)
    {
        FillFooter();
        FitPage();
    }

    private void FillFooter()
    {
        Footer.Content = _footerPage?.MainButton;
        SecondFooter.Content = _footerPage?.SecondButton;
        StatusLine.Text = _footerPage?.Status ?? string.Empty;
    }

    private static FrameworkElement NotBuilt()
    {
        var text = new TextBlock { Text = "This page is not built yet.", Margin = new Thickness(0, 8, 0, 0) };
        text.SetResourceReference(StyleProperty, "Body");
        return text;
    }

    private void Arrange()
    {
        var wanted = (Narrow || _choices.SidebarFolded, Current);

        // Only on a real change, so that resizing does not take the cursor out of the menu.
        if (_railShows != wanted)
        {
            _railShows = wanted;
            Rail.Show(Navigation.For(_services.User.Role), wanted.Item1, Current);
        }

        if (!Narrow)
        {
            CloseMenu();
        }
    }

    // BUG-714 and BUG-720. In a window narrower than the page, a part that is wider than the window (a message bar, a wide first
    // box, a table row) would be scrolled in as far as its right end, and its left end, the words, would be out of sight. It is
    // shown from its left end instead, with the page edge to the left of it. A part that fits is left to scroll as it did.
    private void OnBringIntoView(object sender, RequestBringIntoViewEventArgs e)
    {
        if (_redirecting || PageScroll.HorizontalScrollBarVisibility == ScrollBarVisibility.Disabled
            || e.TargetObject is not FrameworkElement target)
        {
            return;
        }

        // BringIntoView() without a rectangle comes with an empty one, and it means the whole part.
        var rect = e.TargetRect.IsEmpty ? new Rect(target.RenderSize) : e.TargetRect;

        if (rect.Width <= PageScroll.ViewportWidth - PageEdges)
        {
            return;
        }

        e.Handled = true;
        _redirecting = true;

        try
        {
            target.BringIntoView(new Rect(rect.X - (PageEdges / 2), rect.Y, (PageEdges / 2) + 1, rect.Height));
        }
        finally
        {
            _redirecting = false;
        }
    }

    // Issue 236. At half a screen the page keeps its least width and the page area gets a sideways scroll bar, unless it fits by itself. The top bar, the
    // title line and the footer do not scroll, so the menu button, the main button and the window buttons stay in view.
    private void FitPage()
    {
        var width = Root.ActualWidth > 0 ? Root.ActualWidth : Width;

        // A page that fits a narrow window by itself (Issue 253, DEC-155) is given the room there is. Any other page keeps
        // its least width and scrolls sideways, so nothing of it is cut off.
        var sideways = width < SidewaysBelow && (Page.Content as IFitsNarrow)?.FitsNarrow != true;
        var compact = width < CompactBelow;

        PageScroll.HorizontalScrollBarVisibility = sideways ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        Holder.Width = sideways
            ? Math.Max(PageLeast, width - Sidebar.FoldedWidth - PageEdges - ScrollBarRoom)
            : double.NaN;
        PageRoom.SetLeast(PageScroll, !sideways && width < NarrowPageBelow ? NarrowPageLeast : PageRoom.SmallestHeight);
        Holder.InvalidateMeasure();

        Bar.Compact = compact;
        SearchButton.Width = compact ? 96 : 200;
        SearchKeys.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        (Root.Children.OfType<PracticeBar>().FirstOrDefault())?.Compact(compact);
    }

    private void PressMenu()
    {
        if (IsMenuOpen)
        {
            CloseMenu();
        }
        else if (Narrow)
        {
            Menu.Show(Navigation.For(_services.User.Role), folded: false, Current);
            Over.Visibility = Visibility.Visible;
            Over.UpdateLayout();
            Menu.TakeCursor();
        }
        else
        {
            Choose(_choices with { SidebarFolded = !_choices.SidebarFolded });
            Arrange();
        }
    }

    private void CloseMenu()
    {
        if (!IsMenuOpen)
        {
            return;
        }

        Over.Visibility = Visibility.Collapsed;
        Bar.MenuButton.Focus();
    }

    // A click in the top bar is outside the menu too. The menu button closes it by itself.
    private void OnAnyMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (IsMenuOpen && e.OriginalSource is Visual from && !Menu.IsAncestorOf(from)
            && from != Bar.MenuButton && !Bar.MenuButton.IsAncestorOf(from))
        {
            CloseMenu();
        }
    }

    private void OnAnyKey(object sender, KeyEventArgs e) => e.Handled |= Shortcut(
        // Windows gives a key pressed with Alt in another place.
        e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers);

    /// <summary>The keys that work anywhere in the window (UI_GUIDE.md section 8).</summary>
    /// <returns>True if the key did something.</returns>
    public bool Shortcut(Key key, ModifierKeys modifiers)
    {
        switch (Shortcuts.Of(key, modifiers))
        {
            case Common.Shortcut.Close when IsMenuOpen:
                CloseMenu();
                return true;

            case Common.Shortcut.Close when IsSearchOpen:
                CloseSearch();
                return true;

            case Common.Shortcut.Search when _services.Search is not null:
                OpenSearch();
                return true;

            case Common.Shortcut.Lock:
                CloseMenu();
                CloseSearch();
                LockAsked?.Invoke(this, EventArgs.Empty);
                return true;

            case Common.Shortcut.CollectFee when RolePermissions.For(_services.User.Role, CollectFeeAction.Permission) == Grant.Yes:
                // Pressed on the page itself, it does not throw away what is typed there.
                if (Current != PageId.Fees || !HoldsUnsavedWork)
                {
                    CloseMenu();
                    CloseSearch();
                    Go(PageId.Fees);
                }

                return true;

            // These three are for the page, so they wait while something lies over it.
            case Common.Shortcut.MainButton:
                return Press(Footer.Content as Button);

            case Common.Shortcut.NewItem:
                return Press(_footerPage?.NewButton);

            case Common.Shortcut.Print:
                return Press(_footerPage?.PrintButton);

            default:
                return false;
        }
    }

    private bool Press(Button? button)
    {
        if (IsMenuOpen || IsSearchOpen || button is not { IsEnabled: true, IsVisible: true })
        {
            return false;
        }

        button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        return true;
    }

    /// <summary>The quick search of Ctrl+K.</summary>
    public void OpenSearch()
    {
        // Nothing may be read while a restore replaces the data, or while the app closes.
        if (_closing)
        {
            return;
        }

        CloseMenu();

        if (!IsSearchOpen)
        {
            _beforeSearch = FocusManager.GetFocusedElement(this);
        }

        Finder.Open();
    }

    private void CloseSearch()
    {
        if (!IsSearchOpen)
        {
            return;
        }

        Finder.Close();
        (_beforeSearch ?? SearchButton).Focus();
        _beforeSearch = null;
    }

    private void OnFound(object? sender, SearchHit hit)
    {
        CloseSearch();
        var page = Page.Content;
        SearchChosen?.Invoke(this, hit);

        // A page that does not put the cursor somewhere itself gets it on its first box or button.
        if (Page.Content != page)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
            {
                if (!IsSearchOpen && !Page.IsKeyboardFocusWithin)
                {
                    Page.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
                }
            });
        }
    }

    private void SwitchTheme()
    {
        Choose(_choices with { Dark = !_choices.Dark });
        ApplyTheme();
    }

    // A maximised window can reach past its screen by a few pixels. How far is measured (not assumed, as ScreenFit may have fitted it already),
    // and the content is padded by that, so every edge is in view. It is done again when the size, state or scale changes.
    private void KeepInsideScreen() => Root.Margin = MaximisedEdge.Of(this);

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        KeepInsideScreen();
    }

    private void ApplyTheme()
    {
        _services.Themes.Apply(_choices.Dark ? AppTheme.Dark : AppTheme.Light);
        Bar.ThemeButton.Content = _choices.Dark ? "Light" : "Dark";
    }

    private void Choose(UserChoices choices)
    {
        _choices = choices;
        var saved = _services.Choices.Save(_services.User.Id, choices);

        if (!saved.IsSuccess && _warning is null)
        {
            Notice.Text = saved.Error!.Message;
        }
    }

    private async Task BackUpAsync(BackupMoment moment)
    {
        if (_services.Backups is not { } backups || _closing)
        {
            return;
        }

        var made = await backups.BackUpIfDueAsync(moment);
        var status = await backups.StatusAsync();

        if (!made.IsSuccess)
        {
            _services.Log(new BackupNotMade(made.Error!));
        }

        // If the data is too busy to be read, what was shown last is still the best answer (BUG-081).
        if (status is not null)
        {
            ShowBackups(status);
        }
    }

    /// <summary>The top bar, and on Home the red message that stays until a backup works.</summary>
    public void ShowBackups(BackupStatus? status)
    {
        Bar.ShowBackups(status);
        _backupFailed = status is { Failed: true };
        ShowNotice();
    }
}

/// <summary>A backup that could not be written, for the log. Only the error number goes there.</summary>
public sealed class BackupNotMade(AppError error) : Exception("A backup was not made."), ILogNote
{
    public string Note => error.Code is { } code ? $"code {code}" : string.Empty;
}

/// <summary>A problem with the data found while the app was open, for the log.</summary>
public sealed class DataWarning(int? code) : Exception("The data check failed."), ILogNote
{
    public string Note => code is null ? string.Empty : $"code {code}";
}
