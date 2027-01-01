using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using SchoolManager.Application.Reports;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI46_About;
using SchoolManager.Desktop.Screens.UI47_Problem;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;

namespace SchoolManager.Gallery;

/// <summary>The checks of TASK-016: the main window, its menu and the problem screen.</summary>
internal static class ShellCheck
{
    private static readonly string[] Always = ["Lock / Out"];

    // TEST-047: the menu of each role, from the table in ARCHITECTURE.md section 8. The
    // accountant opens Settings for the fee setup (DEC-53).
    private static readonly (Role Role, string[] Lines)[] Menus =
    [
        (Role.Principal,
            ["Home", "Students", "Fees", "Attendance", "Exams", "Transport", "Daily book", "Reports",
                "Staff & Payroll", "Certificates", "Backup", "Settings"]),
        (Role.Admin,
            ["Home", "Students", "Attendance", "Exams", "Transport", "Reports",
                "Staff & Payroll", "Certificates", "Backup", "Settings"]),
        (Role.Accountant,
            ["Home", "Students", "Fees", "Attendance", "Transport", "Daily book", "Reports", "Staff & Payroll",
                "Settings"]),
        (Role.AdmissionClerk, ["Home", "Students", "Reports", "Certificates"]),
        (Role.Receptionist, ["Home", "Students", "Attendance", "Transport"]),
        (Role.Teacher, ["Home", "Students", "Attendance", "Exams"]),
    ];

    public static IEnumerable<string> Run(ThemeService themes, string folder)
    {
        var problems = new List<string>();

        foreach (var (role, lines) in Menus)
        {
            problems.AddRange(Menu(themes, role, lines));
        }

        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            problems.AddRange(Sizes(themes, theme, folder));
            problems.AddRange(HalfScreen(themes, theme, folder));
            problems.AddRange(Maximised(themes, theme));
            problems.AddRange(Practice(themes, theme, folder));
        }

        problems.AddRange(Overlay(themes, folder));
        problems.AddRange(Leaving(themes));
        problems.AddRange(Warning(themes));
        problems.AddRange(Cursor(themes));
        problems.AddRange(ThemeAtLogin(themes));
        problems.AddRange(Helpers());
        problems.AddRange(Problem(themes, folder));
        problems.AddRange(About(themes, folder));
        problems.AddRange(Report(themes, folder));
        problems.AddRange(LoginCheck.Run(themes, folder));
        problems.AddRange(SearchCheck.Run(themes, folder));
        themes.Apply(AppTheme.Light);
        return problems;
    }

    private static IEnumerable<string> Menu(ThemeService themes, Role role, string[] lines)
    {
        var window = Open(themes, role, 1366, 720);
        var shown = Part<Sidebar>(window, "Rail").Buttons.Select(Name).ToArray();

        if (!shown.SequenceEqual(lines.Concat(Always)))
        {
            yield return $"The menu of the {role} is {string.Join(", ", shown)}";
        }

        window.Close();
    }

    private static IEnumerable<string> Sizes(ThemeService themes, AppTheme theme, string folder)
    {
        foreach (var (width, height, menu) in new[] { (1366, 720, 204), (1093, 566, 56), (1080, 560, 56) })
        {
            var window = Open(themes, Role.Principal, width, height, dark: theme == AppTheme.Dark);
            var size = $"{theme} {width}x{height}";

            if (Math.Abs(Part<Sidebar>(window, "Rail").ActualWidth - menu) > 0.5)
            {
                yield return $"{size}: the menu is {Part<Sidebar>(window, "Rail").ActualWidth:0} wide";
            }

            // Every line is inside the window. At 1366x720 nothing has to scroll.
            var root = (FrameworkElement)window.Content;

            foreach (var button in Part<Sidebar>(window, "Rail").Buttons)
            {
                var bottom = button.TranslatePoint(new Point(0, button.ActualHeight), root).Y;

                if (height == 720 && bottom > root.ActualHeight + 0.5)
                {
                    yield return $"{size}: {Name(button)} is below the window";
                }
            }

            var upper = (ScrollViewer)Part<Sidebar>(window, "Rail").FindName("UpperScroll");

            if (height == 720 && upper.ScrollableHeight > 0)
            {
                yield return $"{size}: the menu has to scroll";
            }

            GalleryCheck.Save(root, 1, Path.Combine(folder, $"shell-{theme}-{width}.png"));

            foreach (var problem in GalleryCheck.Cut(root))
            {
                yield return $"{size}: {problem}";
            }

            window.Close();
        }
    }

    // TEST-200, Issue 236: the window snapped to half of a screen. 1920x1080 at 100, 125 and 150%, and 1366x768 at 100 and 125%
    // (the 150% window of 455 units is left out, see the pull request), and the smallest window of 540. Every button of the frame is in
    // view, a page narrower than 1080 keeps its least width and scrolls sideways, its far right can be reached, and nothing is cut.
    private static IEnumerable<string> HalfScreen(ThemeService themes, AppTheme theme, string folder)
    {
        foreach (var (width, height) in new[] { (960, 1032), (768, 826), (683, 720), (640, 688), (546, 576), (540, 560), (1080, 560) })
        {
            var size = $"{theme} half screen {width}x{height}";
            var window = Open(
                themes, Role.Principal, width, height, dark: theme == AppTheme.Dark,
                pages: _ => new SidewaysPage(), practice: new PracticeActions(() => { }, () => { }));
            var root = (FrameworkElement)window.Content;
            var scroll = Part<ScrollViewer>(window, "PageScroll");
            var sideways = width < 1080;

            // The top bar: nothing is hidden or pushed out of the window.
            var bar = Part<TopBar>(window, "Bar");

            foreach (var name in new[] { "MenuButton", "AboutButton", "ThemeButton", "MinimiseButton", "MaximiseButton", "CloseButton" })
            {
                var button = (FrameworkElement)bar.FindName(name);

                foreach (var problem in Inside(button, root, name, size))
                {
                    yield return problem;
                }
            }

            // The title line, with the search and the tabs of the page, and the footer with its two buttons.
            foreach (var part in new[] { "SearchButton", "PageName", "FeesTabs", "SidewaysSave", "SidewaysPrint" })
            {
                var found = part == "SearchButton" || part == "PageName"
                    ? (FrameworkElement)window.FindName(part)
                    : GalleryCheck.Elements(window).OfType<FrameworkElement>().FirstOrDefault(e => e.Name == part)!;

                if (found is null)
                {
                    yield return $"{size}: {part} is not there";
                    continue;
                }

                foreach (var problem in Inside(found, root, part, size))
                {
                    yield return problem;
                }
            }

            var tabs = GalleryCheck.Elements(window).OfType<SegmentedChoice>().First();
            var titleBottom = scroll.TranslatePoint(default, root).Y;

            if (tabs.TranslatePoint(new Point(0, tabs.ActualHeight), root).Y > titleBottom + 0.5)
            {
                yield return $"{size}: the tabs of the page run into the page";
            }

            var status = Part<TextBlock>(window, "StatusLine");

            if (status.TextTrimming != TextTrimming.None || status.ActualWidth < 60)
            {
                yield return $"{size}: the footer text has no room ({status.ActualWidth:0} wide)";
            }

            // The page: wide enough pages are not touched, narrower ones scroll sideways, and the far right can be reached.
            var bars = scroll.ComputedHorizontalScrollBarVisibility == Visibility.Visible;

            if (bars != sideways)
            {
                yield return $"{size}: the page {(sideways ? "does not scroll" : "scrolls")} sideways";
            }

            var far = GalleryCheck.Elements(window).OfType<Button>().First(b => b.Name == "SidewaysFar");
            scroll.ScrollToRightEnd();
            window.UpdateLayout();
            var right = far.TranslatePoint(new Point(far.ActualWidth, 0), scroll).X;

            if (right > scroll.ViewportWidth + 0.5 || far.TranslatePoint(default, scroll).X < -0.5)
            {
                yield return $"{size}: the far right of the page cannot be reached ({right:0} in {scroll.ViewportWidth:0})";
            }

            // BUG-724: the page keeps its least width, 992, in every window under 1080.
            if (sideways)
            {
                var holder = (FrameworkElement)window.FindName("Holder");

                if (Math.Abs(holder.ActualWidth - 992) > 0.5)
                {
                    yield return $"{size}: the page is {holder.ActualWidth:0} wide, not 992";
                }
            }

            // BUG-714: a message that is shown is in view from its left end, also when the page was scrolled to the right.
            if (sideways)
            {
                var note = GalleryCheck.Elements(window).OfType<MessageBar>().First(b => b.Name == "SidewaysNote");
                scroll.ScrollToRightEnd();
                window.UpdateLayout();
                note.BringIntoView();
                window.UpdateLayout();

                if (note.TranslatePoint(default, scroll).X < -0.5)
                {
                    yield return $"{size}: a message is shown with its words out of sight, to the left";
                }

                // BUG-722: after a side panel is closed the page is where it was.
                var drawer = SidewaysPage.Newest!.Panel;
                scroll.ScrollToHorizontalOffset(Math.Min(120, scroll.ScrollableWidth));
                window.UpdateLayout();
                var before = scroll.HorizontalOffset;
                drawer.IsOpen = true;
                window.UpdateLayout();
                Pump();
                drawer.IsOpen = false;
                window.UpdateLayout();
                Pump();

                // The place is put back in a later step than the closing (BUG-778), so it is waited for (up to 5 seconds) and then read.
                PumpUntil(() => Math.Abs(scroll.HorizontalOffset - before) <= 0.5);
                window.UpdateLayout();

                if (Math.Abs(scroll.HorizontalOffset - before) > 0.5)
                {
                    yield return $"{size}: after a side panel closes the page is at {scroll.HorizontalOffset:0}, not {before:0} (waited for it)";
                }

                // A step that comes after the close, in the same layout, moves the page to its left end (a part brought into view): the place is put
                // back after that too. It is queued after the panel's own step, as it would come after it, so the check is red if the place is put back once.
                scroll.ScrollToHorizontalOffset(Math.Min(120, scroll.ScrollableWidth));
                window.UpdateLayout();
                var kept = scroll.HorizontalOffset;
                drawer.IsOpen = true;
                window.UpdateLayout();
                Pump();
                drawer.IsOpen = false;
                window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => scroll.ScrollToLeftEnd());
                window.UpdateLayout();
                Pump();
                PumpUntil(() => Math.Abs(scroll.HorizontalOffset - kept) <= 0.5);
                window.UpdateLayout();

                if (Math.Abs(scroll.HorizontalOffset - kept) > 0.5)
                {
                    yield return $"{size}: after a side panel closes and a later step moves the page to its left end, the page is at {scroll.HorizontalOffset:0}, not {kept:0}";
                }

                // BUG-729: a panel that closes because another page opens does not move that page.
                scroll.ScrollToHorizontalOffset(Math.Min(120, scroll.ScrollableWidth));
                window.UpdateLayout();
                drawer.IsOpen = true;
                window.UpdateLayout();
                Pump();
                drawer.IsOpen = false;
                window.Go(PageId.Students);
                window.UpdateLayout();
                Pump();

                if (scroll.HorizontalOffset > 0.5)
                {
                    yield return $"{size}: a page opened while a side panel closed is {scroll.HorizontalOffset:0} units to the right";
                }

                // BUG-716: another page, another tab and the problem page start at the left side of the page.
                scroll.ScrollToRightEnd();
                window.UpdateLayout();
                window.Go(PageId.Students);
                window.UpdateLayout();
                Pump();

                if (scroll.HorizontalOffset > 0.5)
                {
                    yield return $"{size}: the next page opens {scroll.HorizontalOffset:0} units to the right (window {scroll.ViewportWidth:0})";
                }

                // BUG-720: its first box, when wider than the window, shows from its left end, with the page edge beside it.
                var first = GalleryCheck.Elements(window).OfType<TextBox>().First(b => b.Name == "SidewaysBox");
                var wide = first.ActualWidth > scroll.ViewportWidth - 32;

                if (wide && first.TranslatePoint(default, scroll).X < 15.5)
                {
                    yield return $"{size}: the first box of a page touches the menu (at {first.TranslatePoint(default, scroll).X:0}, window {scroll.ViewportWidth:0})";
                }

                // The same when the page was scrolled to the right and the box is asked for again.
                scroll.ScrollToRightEnd();
                window.UpdateLayout();
                first.BringIntoView();
                window.UpdateLayout();

                if (wide && first.TranslatePoint(default, scroll).X < 15.5)
                {
                    yield return $"{size}: a box wider than the window is shown from its right end (at {first.TranslatePoint(default, scroll).X:0})";
                }

                scroll.ScrollToRightEnd();
                window.UpdateLayout();
                GalleryCheck.Elements(window).OfType<SegmentedChoice>().First().SelectedIndex = 1;
                window.UpdateLayout();
                Pump();

                if (scroll.HorizontalOffset > 0.5)
                {
                    yield return $"{size}: another tab opens {scroll.HorizontalOffset:0} units to the right";
                }

                scroll.ScrollToRightEnd();
                window.UpdateLayout();
                window.ShowProblem("7F3A");
                window.UpdateLayout();
                Pump();

                if (scroll.HorizontalOffset > 0.5)
                {
                    yield return $"{size}: the problem page opens {scroll.HorizontalOffset:0} units to the right";
                }

                window.Go(PageId.Students);
                window.UpdateLayout();
                Pump();
            }

            scroll.ScrollToLeftEnd();
            window.UpdateLayout();

            // The PRACTICE bar keeps both buttons.
            var practice = GalleryCheck.Elements(root).OfType<PracticeBar>().Single();

            foreach (var button in new[] { practice.Reset, practice.Leave })
            {
                foreach (var problem in Inside(button, root, button.Name, size))
                {
                    yield return problem;
                }
            }

            if (width is 768 or 546)
            {
                GalleryCheck.Save(root, 1, Path.Combine(folder, $"shell-half-{theme}-{width}.png"));
            }

            foreach (var problem in GalleryCheck.Cut(root))
            {
                yield return $"{size}: {problem}";
            }

            // The quick search is as wide as the window leaves it.
            window.OpenSearch();
            window.UpdateLayout();
            var box = GalleryCheck.Elements(Part<QuickSearch>(window, "Finder")).OfType<Border>().First(b => b.MaxWidth is > 0 and < 1000);

            foreach (var problem in Inside(box, root, "the search box", size))
            {
                yield return problem;
            }

            window.Close();
        }
    }

    // True when the part is in the window, and in view.
    private static IEnumerable<string> Inside(FrameworkElement part, FrameworkElement root, string name, string size)
    {
        var corner = part.TranslatePoint(new Point(part.ActualWidth, part.ActualHeight), root);
        var start = part.TranslatePoint(default, root);

        if (!part.IsVisible || part.ActualWidth < 1)
        {
            yield return $"{size}: {name} is not shown";
        }
        else if (start.X < -0.5 || start.Y < -0.5 || corner.X > root.ActualWidth + 0.5 || corner.Y > root.ActualHeight + 0.5)
        {
            yield return $"{size}: {name} is outside the window ({start.X:0},{start.Y:0} to {corner.X:0},{corner.Y:0} in {root.ActualWidth:0}x{root.ActualHeight:0})";
        }
    }

    // A page with tabs in the title line, a wide row and two footer buttons.
    private sealed class SidewaysPage : UserControl, IPageTitle, IPageFooter
    {
        private readonly SegmentedChoice _tabs = new() { Name = "FeesTabs", HorizontalAlignment = HorizontalAlignment.Left, ItemMinWidth = 100 };

        public SidewaysPage()
        {
            Newest = this;
            foreach (var name in new[] { "Collect fee", "Receipts", "Unpaid", "Cheques", "Refunds", "Discounts" })
            {
                _tabs.Items.Add(name);
            }

            _tabs.SelectedIndex = 0;
            MainButton = Pressed("Save", "MainButton", "SidewaysSave");
            SecondButton = Pressed("Print", "SecondButton", "SidewaysPrint");

            var total = new TextBlock { Text = "Total: ₹1,07,19,25,000", HorizontalAlignment = HorizontalAlignment.Left };
            total.SetResourceReference(StyleProperty, "Body");
            var far = Pressed("Far right", "SecondButton", "SidewaysFar");
            far.HorizontalAlignment = HorizontalAlignment.Right;

            // A bar as wide as the page, and a first box wider than a window of half a screen (BUG-714, BUG-720).
            Note.VerticalAlignment = VerticalAlignment.Top;
            Note.Text = "Saved.";
            var box = new TextBox { Name = "SidewaysBox", Width = 700, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            box.SetResourceReference(StyleProperty, "InputBox");
            Content = new Grid { Height = 200, Children = { Note, box, total, far, Panel } };
            Loaded += (_, _) => box.Focus();
        }

        // A closed drawer is collapsed, so the check cannot find it in the tree.
        public static SidewaysPage? Newest { get; private set; }

        public Drawer Panel { get; } = new() { Name = "SidewaysDrawer", Title = "Panel", HorizontalAlignment = HorizontalAlignment.Right, Content = new TextBox { Name = "SidewaysDrawerBox", Width = 300 } };

        public MessageBar Note { get; } = new() { Name = "SidewaysNote", Kind = MessageKind.Success };

        public event EventHandler? MainButtonChanged
        {
            add { }
            remove { }
        }

        public FrameworkElement TitlePart => _tabs;

        public Button? MainButton { get; }

        public Button? SecondButton { get; }

        public string Status => "Balanced: ₹1,07,19,25,000 / ₹1,07,19,25,000 ✓ and a long second part of the words";

        private static Button Pressed(string text, string style, string name)
        {
            var button = new Button { Content = text, Name = name };
            button.SetResourceReference(StyleProperty, style);
            return button;
        }
    }

    // A maximised window with a WindowChrome overhangs the screen by its resize border (top bar cut off at 100% and 125%). The content is
    // padded by that border while maximised, and not when restored.
    private static IEnumerable<string> Maximised(ThemeService themes, AppTheme theme)
    {
        var window = Open(themes, Role.Principal, 1366, 720, dark: theme == AppTheme.Dark);
        var root = (FrameworkElement)window.Content;
        var name = $"{theme} maximised";

        if (root.Margin != default)
        {
            yield return $"{name}: the window is padded before it is maximised";
        }

        // Windows 11 shows its snap layouts over the button that answers HTMAXBUTTON (9) to the hit test, and then sends its clicks as title
        // bar messages. The pointer over the maximise button answers 9 and shows the hover look; over the close button it does not.
        var bar = Part<TopBar>(window, "Bar");
        var (button, close) = ((Button)bar.FindName("MaximiseButton"), (Button)bar.FindName("CloseButton"));
        var dpi = VisualTreeHelper.GetDpi(window);
        IntPtr At(Button over)
        {
            var spot = over.PointToScreen(new Point(over.ActualWidth * dpi.DpiScaleX / 2, over.ActualHeight * dpi.DpiScaleY / 2));
            return new IntPtr(((int)spot.Y << 16) | ((int)spot.X & 0xFFFF));
        }

        var taken = false;

        if (window.OnWindowMessage(0x0084, IntPtr.Zero, At(button), ref taken) != 9 || !taken || button.Background is null || button.Background is not SolidColorBrush)
        {
            yield return $"{name}: the maximise button does not answer the maximise button to the hit test, or shows no hover";
        }

        taken = false;

        if (window.OnWindowMessage(0x0084, IntPtr.Zero, At(close), ref taken) == new IntPtr(9) || taken)
        {
            yield return $"{name}: the close button answers the maximise button to the hit test";
        }

        window.OnWindowMessage(0x02A2, IntPtr.Zero, IntPtr.Zero, ref taken);

        // BUG-692: letting go over the button without having pressed on it does nothing, like every other button.
        taken = false;
        window.OnWindowMessage(0x00A2, new IntPtr(9), At(button), ref taken);
        Pump();

        if (window.WindowState == WindowState.Maximized)
        {
            yield return $"{name}: letting go of the mouse over the maximise button, with no press on it, maximises";
        }

        taken = false;
        window.OnWindowMessage(0x00A1, new IntPtr(9), At(button), ref taken);
        window.OnWindowMessage(0x00A2, new IntPtr(9), At(button), ref taken);
        Pump();

        if (!taken || window.WindowState != WindowState.Maximized)
        {
            yield return $"{name}: a click on the maximise button, as a title bar message, does not maximise";
        }

        // BUG-698: a quick second click comes as a double click message, and restores, as two clicks do.
        taken = false;
        window.OnWindowMessage(0x00A3, new IntPtr(9), At(button), ref taken);
        window.OnWindowMessage(0x00A2, new IntPtr(9), At(button), ref taken);
        Pump();

        if (window.WindowState != WindowState.Normal)
        {
            yield return $"{name}: a quick second click on the maximise button (a double click message) does not restore the window";
        }

        window.WindowState = WindowState.Maximized;
        window.UpdateLayout();
        Pump();

        window.WindowState = WindowState.Normal;
        window.UpdateLayout();
        Pump();

        if (root.Margin != default)
        {
            yield return $"{name}: the window is still padded after it is restored";
        }

        window.Close();

        // BUG-688, BUG-690: the content of a maximised window fills the free area of its screen, exactly, however the window is opened:
        // as the app opens it (ScreenFit) and without. The corners of the content on the screen are compared with that area.
        foreach (var fit in new[] { true, false })
        {
            var shown = Open(themes, Role.Principal, 1366, 720, dark: theme == AppTheme.Dark, onScreen: true, fitScreen: fit);
            shown.WindowState = WindowState.Maximized;
            shown.UpdateLayout();
            Pump();
            var content = (FrameworkElement)shown.Content;
            var area = MaximisedEdge.FreeArea(shown);
            var scale = VisualTreeHelper.GetDpi(shown);
            var from = content.PointToScreen(new Point(0, 0));
            var to = content.PointToScreen(new Point(content.ActualWidth, content.ActualHeight));
            var how = fit ? "with ScreenFit" : "without ScreenFit";

            // On real Windows the window opened like the app hangs over its screen by 8 on every side (Windows CI, PR 229), so the content is
            // padded by that, and the corners compared below are what shows that the padding is right.

            // A window cannot be smaller than its own least size: on a screen smaller than that (the 1024 x 720 desktop of the CI machine)
            // only ScreenFit can make it fit, so that side is compared with the area only where the least size fits at all.
            var widthFits = shown.MinWidth * scale.DpiScaleX <= area.Right - area.Left + 1;
            var heightFits = shown.MinHeight * scale.DpiScaleY <= area.Bottom - area.Top + 1;

            if (Math.Abs(from.X - area.Left) > 1.5 || Math.Abs(from.Y - area.Top) > 1.5
                || (widthFits && Math.Abs(to.X - area.Right) > 1.5) || (heightFits && Math.Abs(to.Y - area.Bottom) > 1.5))
            {
                yield return $"{name} {how}: the content is on the screen from {from} to {to}, but the free area is {area} ({scale.DpiScaleX}x)";
            }

            shown.Close();
        }
    }

    // RULE-43: the PRACTICE bar stays under every page, at the smallest window, and its two buttons work.
    private static IEnumerable<string> Practice(ThemeService themes, AppTheme theme, string folder)
    {
        var reset = 0;
        var left = 0;
        var window = Open(
            themes, Role.Principal, 1080, 560, dark: theme == AppTheme.Dark,
            practice: new PracticeActions(() => reset++, () => left++));
        var root = (FrameworkElement)window.Content;
        var bar = GalleryCheck.Elements(root).OfType<PracticeBar>().SingleOrDefault();

        if (bar is null || !window.IsPractice)
        {
            yield return $"{theme}: there is no PRACTICE bar";
            window.Close();
            yield break;
        }

        foreach (var page in new[] { PageId.Students, PageId.Settings, PageId.About })
        {
            window.Go(page);
            window.UpdateLayout();

            if (!bar.IsVisible || bar.TranslatePoint(new Point(0, bar.ActualHeight), root).Y > root.ActualHeight + 0.5)
            {
                yield return $"{theme}: the PRACTICE bar is not on {page}";
            }
        }

        window.Go(PageId.Home);
        window.UpdateLayout();
        GalleryCheck.Save(root, 1, Path.Combine(folder, $"shell-practice-{theme}.png"));

        foreach (var problem in GalleryCheck.Cut(root))
        {
            yield return $"{theme} practice: {problem}";
        }

        Click(bar.Reset);
        Click(bar.Leave);
        Pump();

        if ((reset, left) != (1, 1))
        {
            yield return $"{theme}: the buttons of the PRACTICE bar did not do what they say";
        }

        window.Close();
    }

    // TEST-200: the menu button in a narrow window, and the four ways to close the menu.
    private static IEnumerable<string> Overlay(ThemeService themes, string folder)
    {
        // And in the windows of half a screen (Issue 236): 1920x1080 at 125%, and 1366x768 at 125%.
        foreach (var (width, height) in new[] { (1093, 566), (1080, 560), (768, 826), (546, 576) })
        {
            var window = Open(themes, Role.Principal, width, height);
            var button = (Button)Part<TopBar>(window, "Bar").FindName("MenuButton");
            var page = (FrameworkElement)window.FindName("PageScroll");
            var before = page.ActualWidth;
            var ways = new (string Name, Action Close)[]
            {
                ("Esc", () => Press((UIElement)FocusManager.GetFocusedElement(window)!, Key.Escape)),
                ("a click beside it", () => Click((UIElement)window.FindName("Outside"))),
                // WM_NCLBUTTONDOWN with "nowhere", so that Windows does not start to move the window.
                ("a click on the title bar", () => SendMessage(new WindowInteropHelper(window).Handle, 0x00A1, 0, 0)),
                ("the button", () => Click(button)),
                ("choosing a page", () => Click(Part<Sidebar>(window, "Menu").Buttons.First(b => Name(b) == "Students"))),
            };

            foreach (var (name, close) in ways)
            {
                Click(button);
                window.UpdateLayout();

                if (!window.IsMenuOpen || Math.Abs(Part<Sidebar>(window, "Menu").ActualWidth - 204) > 0.5
                    || Math.Abs(page.ActualWidth - before) > 0.5)
                {
                    yield return $"{width}: the menu did not open over the page";
                }

                if (FocusManager.GetFocusedElement(window) is not Visual at || !Part<Sidebar>(window, "Menu").IsAncestorOf(at))
                {
                    yield return $"{width}: the cursor did not move into the menu";
                }

                if (name == "Esc")
                {
                    GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"shell-menu-{width}.png"));

                    foreach (var problem in GalleryCheck.Cut(Part<Sidebar>(window, "Menu")))
                    {
                        yield return $"{width} menu: {problem}";
                    }
                }

                close();
                Pump();

                if (window.IsMenuOpen || FocusManager.GetFocusedElement(window) != button)
                {
                    yield return $"{width}: after {name} the menu is open or the cursor is not on the button";
                }
            }

            if (window.Current != PageId.Students)
            {
                yield return $"{width}: choosing a page in the menu did not go there";
            }

            window.Close();
        }
    }

    // TEST-220, second half: changing page with unsaved work asks, and staying keeps the text.
    private static IEnumerable<string> Leaving(ThemeService themes)
    {
        var box = new TextBox { Text = "Asha" };
        var drawer = new Drawer { Title = "Asha", Content = box };
        var window = Open(themes, Role.Principal, 1366, 720, pages: page => page == PageId.Students ? drawer : null);
        window.Go(PageId.Students);
        drawer.IsOpen = true;
        drawer.HasChanges = true;
        window.UpdateLayout();
        var asked = 0;
        var leave = false;
        window.AskToLeave = () =>
        {
            asked++;
            return leave;
        };

        var went = window.Go(PageId.Fees);

        if (went || asked != 1 || window.Current != PageId.Students || box.Text != "Asha" || !drawer.IsOpen)
        {
            yield return "Changing page with unsaved work did not ask and stay";
        }

        window.Close();

        if (asked != 2 || !window.IsVisible)
        {
            yield return "Closing with unsaved work did not ask and stay open";
        }

        leave = true;

        if (!window.Go(PageId.Fees) || window.Current != PageId.Fees)
        {
            yield return "Leave did not change the page";
        }

        window.Close();
    }

    // A warning about damaged data stays through a backup check and a change of page (BUG-073).
    private static IEnumerable<string> Warning(ThemeService themes)
    {
        const string Damaged = "The data file looks damaged. Please restore a backup. The damaged file will be kept.";
        var window = Open(themes, Role.Principal, 1366, 720);
        window.Warn(Damaged);
        window.ShowBackups(new BackupStatus(true, DateTimeOffset.UtcNow, false, false, false));

        if (Part<MessageBar>(window, "Notice").Text != Damaged)
        {
            yield return "A backup check removed the warning about damaged data";
        }

        window.Go(PageId.Students);
        window.Go(PageId.Home);

        if (Part<MessageBar>(window, "Notice").Text != Damaged)
        {
            yield return "Changing page removed the warning about damaged data";
        }

        window.Close();
    }

    // Choosing a page by keyboard keeps the cursor on its line of the menu (BUG-085).
    private static IEnumerable<string> Cursor(ThemeService themes)
    {
        var window = Open(themes, Role.Principal, 1366, 720);
        var line = Part<Sidebar>(window, "Rail").Buttons.First(b => Name(b) == "Fees");
        line.Focus();
        Click(line);
        Pump();

        if (FocusManager.GetFocusedElement(window) is not Button now || Name(now) != "Fees")
        {
            yield return "Choosing a page in the menu lost the cursor";
        }

        window.Close();
    }

    // The window's size for a screen, and what the log says about an error.
    private static IEnumerable<string> Helpers()
    {
        if (ScreenFit.SizeFor(new Size(1920, 1040)) != new Size(1366, 720)
            || ScreenFit.SizeFor(new Size(1093, 566)) != new Size(1093, 566))
        {
            yield return "The window does not take its size from the free part of the screen";
        }

        var said = AppLog.Describe(new InvalidOperationException(
            "Asha 9876543210", new IOException(@"C:\Users\Asha\school.db")));

        if (said.Contains("Asha", StringComparison.Ordinal) || !said.Contains("System.IO.IOException", StringComparison.Ordinal))
        {
            yield return $"The log says: {said}";
        }

        if (!AppLog.Describe(new StartProblem(StartState.DataDamaged, 11)).Contains("DataDamaged code 11", StringComparison.Ordinal))
        {
            yield return "The log does not give the error number of a start problem";
        }
    }

    // TEST-048: the problem screen takes the place of the page, and both ways back work.
    private static IEnumerable<string> Problem(ThemeService themes, string folder)
    {
        var window = Open(themes, Role.Principal, 1366, 720);
        window.Go(PageId.Fees);
        window.ShowProblem("7F3A");
        window.UpdateLayout();
        var view = GalleryCheck.Elements(window).OfType<ProblemView>().Single();
        var words = GalleryCheck.Elements(view).OfType<TextBlock>().Select(t => t.Text).ToList();

        foreach (var word in new[]
        {
            "Something went wrong. Your saved records are safe. Error number 7F3A.",
            "Try again", "Go to Home", "Save problem report",
        }.Where(w => !words.Contains(w)))
        {
            yield return $"The problem screen does not show \"{word}\"";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "shell-problem.png"));
        Click((Button)view.FindName("Again"));
        window.UpdateLayout();

        if (window.Current != PageId.Fees || GalleryCheck.Elements(window).OfType<ProblemView>().Any())
        {
            yield return "Try again did not bring the page back";
        }

        window.ShowProblem("7F3A");
        window.UpdateLayout();
        Click((Button)GalleryCheck.Elements(window).OfType<ProblemView>().Single().FindName("Home"));

        if (window.Current != PageId.Home)
        {
            yield return "Go to Home did not go home";
        }

        window.Close();
    }

    // TASK-049: every role reaches UI-46 from the top bar, with the keyboard too (DEC-44).
    private static IEnumerable<string> About(ThemeService themes, string folder)
    {
        foreach (var (role, _) in Menus)
        {
            var window = Open(themes, role, 1080, 560, report: NewReport(folder));
            var button = (Button)Part<TopBar>(window, "Bar").FindName("AboutButton");

            if (Name(button) != "About and problem report" || !Equals(button.ToolTip, "About and problem report"))
            {
                yield return "The info button has the wrong name or hover text";
            }

            var steps = 0;
            ((Button)Part<TopBar>(window, "Bar").FindName("MenuButton")).Focus();

            while (FocusManager.GetFocusedElement(window) is UIElement at && at != button && steps++ < 30)
            {
                at.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            }

            if (FocusManager.GetFocusedElement(window) != button)
            {
                yield return $"Tab does not reach the info button for the {role}";
            }

            Click(button);
            window.UpdateLayout();
            Pump();

            if (window.Current != PageId.About || !GalleryCheck.Elements(window).OfType<AboutView>().Any())
            {
                yield return $"The {role} cannot open the About page";
            }
            else
            {
                var about = GalleryCheck.Elements(window).OfType<AboutView>().Single();
                var licence = (TextBlock)about.FindName("Licence");
                PumpUntil(() => licence.Text.Length > 0);

                if (licence.Text != "Licence: no valid key")
                {
                    yield return $"The About page shows \"{licence.Text}\" for the licence";
                }
            }

            if (role == Role.Teacher && window.Current == PageId.About)
            {
                window.UpdateLayout();
                GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "shell-about.png"));
            }

            window.Close();
        }
    }

    // UI-46 and UI-47: the list is shown first, and what is saved is where the user chose.
    private static IEnumerable<string> Report(ThemeService themes, string folder)
    {
        var path = Path.Combine(folder, "problem-report.zip");
        File.Delete(path);
        var window = Open(themes, Role.Teacher, 1366, 720, report: NewReport(folder));
        window.ShowProblem("7F3A");
        window.UpdateLayout();
        var view = GalleryCheck.Elements(window).OfType<ProblemView>().Single();
        var button = (Button)view.FindName("Report");

        if (!button.IsEnabled)
        {
            yield return "Save problem report is off on the problem screen";
            window.Close();
            yield break;
        }

        Click(button);
        var panel = (ReportPanel)((ContentControl)view.FindName("ReportPlace")).Content;
        var list = (ItemsControl)panel.FindName("Files");

        // BUG-080: until the list is there, the button is off and the screen says why.
        if (button.IsEnabled || ((TextBlock)panel.FindName("Wait")).Visibility != Visibility.Visible)
        {
            yield return "Nothing shows while the report is being made";
        }

        PumpUntil(() => button.IsEnabled);

        if (((TextBlock)panel.FindName("Wait")).Visibility == Visibility.Visible)
        {
            yield return "The waiting words stayed after the report was made";
        }

        if (list.Items.Count < 3 || File.Exists(path))
        {
            yield return "The report was not listed before saving";
        }

        panel.ChoosePath = _ => path;
        window.UpdateLayout();
        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "shell-report.png"));
        Click((Button)panel.FindName("Save"));
        var message = (MessageBar)panel.FindName("Message");
        PumpUntil(() => message.Text.Length > 0);

        if (message.Text != ReportPanel.Saved || !File.Exists(path))
        {
            yield return "The report was not saved";
        }

        window.Close();
    }

    // The report is built on another thread, so the screen has to be given time to hear back.
    private static void PumpUntil(Func<bool> done)
    {
        for (var tries = 0; tries < 500 && !done(); tries++)
        {
            Thread.Sleep(10);
            Pump();
        }
    }

    private static ProblemReport NewReport(string folder) => new(
        new SampleData(), folder, "1.0.0", () => new PcFacts("Windows", 0, "1366 x 768", []), new SystemClock());

    // Windows keeps a window no wider than the screen, and the test PC's screen is small. So the content is
    // given the size itself: it is laid out at that size even where the window is smaller.
    internal static ShellWindow Open(
        ThemeService themes, Role role, int width, int height, bool dark = false,
        Func<PageId, FrameworkElement?>? pages = null, ProblemReport? report = null, ISearchQueries? search = null,
        PracticeActions? practice = null, bool onScreen = false, bool fitScreen = false,
        long userId = 1, IUserChoices? choices = null, bool applyLook = true)
    {
        // The login screen has put the look on screen before the window of a user opens (Issue 255).
        if (applyLook)
        {
            themes.Apply(dark ? AppTheme.Dark : AppTheme.Light);
        }

        var services = new ShellServices(
            new CurrentUser(userId, "Test user", role), themes, choices ?? new Choices(dark), null, _ => { })
        {
            Pages = pages,
            Report = report,
            Search = search ?? new SearchCheck.Shelf(),
            Practice = practice,
        };
        var window = new ShellWindow(services)
        {
            Width = width,
            Height = height,
            WindowStartupLocation = WindowStartupLocation.Manual,
            ShowInTaskbar = false,
        };

        // The window of the app sits on a screen and is sized by it. The other checks keep it offscreen at a fixed size.
        if (!onScreen)
        {
            (window.Left, window.Top) = (-20000, -20000);
            var content = (FrameworkElement)window.Content;
            content.Width = width;
            content.Height = height;
        }

        if (fitScreen)
        {
            ScreenFit.Attach(window);
        }

        window.Show();
        window.UpdateLayout();
        Pump();
        return window;
    }

    internal static T Part<T>(Window window, string name) => (T)window.FindName(name);

    private static string Name(Button button) => System.Windows.Automation.AutomationProperties.GetName(button);

    internal static void Click(UIElement on)
    {
        if (on is ButtonBase button)
        {
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            return;
        }

        on.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseDownEvent });
    }

    internal static void Press(UIElement on, Key key) =>
        on.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(on), 0, key)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent,
        });

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr w, IntPtr l);

    internal static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private sealed class SampleData : IReportData
    {
        public Result<ReportData> Read() =>
            Result.Success(new ReportData([new TableCount("student", 1)], [], ["Asha Verma"], [], ["98765 43210"], null, null));
    }

    private static Button ThemeButtonOf(Window window) => GalleryCheck.Elements(window).OfType<Button>().First(button => button.Name == "ThemeButton");

    // Issue 255: the look follows the PC. The mode on screen stays when another user logs in; the button saves it on the user's row.
    private static IEnumerable<string> ThemeAtLogin(ThemeService themes)
    {
        var rows = new ChoicesOfUsers();
        var first = Open(themes, Role.Principal, 1366, 720, dark: true, userId: 1, choices: rows);

        if (themes.Current != AppTheme.Dark || !rows.Read(1).Dark || ThemeButtonOf(first).Content is not "Light")
        {
            yield return "Theme at login: Dark on screen did not stay when the first user logged in";
        }

        first.Close();

        // Another user, whose row says Light because they never pressed the button, logs in while Dark is on screen.
        var second = Open(themes, Role.Accountant, 1366, 720, userId: 2, choices: rows, applyLook: false);

        if (themes.Current != AppTheme.Dark || !rows.Read(2).Dark || ThemeButtonOf(second).Content is not "Light")
        {
            yield return "Theme at login: the program went back to Light when another user logged in";
        }

        Click(ThemeButtonOf(second));

        if (themes.Current != AppTheme.Light || rows.Read(2).Dark || rows.Read(1).Dark is false)
        {
            yield return "Theme at login: the button did not save Light on the row of the current user only";
        }

        second.Close();
        var back = Open(themes, Role.Principal, 1366, 720, userId: 1, choices: rows, applyLook: false);

        if (themes.Current != AppTheme.Light || rows.Read(1).Dark || ThemeButtonOf(back).Content is not "Dark")
        {
            yield return "Theme at login: Light did not stay when the first user logged in again";
        }

        back.Close();
        themes.Apply(AppTheme.Light);
    }

    // Each user has a row of their own, as in the database. A user who never pressed the button has Light.
    internal sealed class ChoicesOfUsers : IUserChoices
    {
        private readonly Dictionary<long, UserChoices> _rows = [];

        public UserChoices Read(long userId) => _rows.TryGetValue(userId, out var row) ? row : new UserChoices(false, SidebarFolded: false);

        public Result Save(long userId, UserChoices choices)
        {
            _rows[userId] = choices;
            return Result.Success();
        }
    }

    private sealed class Choices(bool dark) : IUserChoices
    {
        private UserChoices _now = new(dark, SidebarFolded: false);

        public UserChoices Read(long userId) => _now;

        public Result Save(long userId, UserChoices choices)
        {
            _now = choices;
            return Result.Success();
        }
    }
}
