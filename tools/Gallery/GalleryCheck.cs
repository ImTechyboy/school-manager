using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Theme;

namespace SchoolManager.Gallery;

/// <summary>
/// "--check folder" writes the pictures for TEST-043 and a report of problems: anything cut off,
/// any control the Tab key cannot reach or cannot outline, and controls that do not behave.
/// </summary>
internal static class GalleryCheck
{
    private static string? _progress;

    // What was pictured, by file name: the pictures that cannot be whole, and a fingerprint of each, to find two that are the same (BUG-733).
    private const double Around = 40;
    private const double Band = 800;
    private static readonly List<string> PictureProblems = [];
    private static readonly Dictionary<string, string> Pictured = [];

    /// <summary>
    /// Writes the name of the check that starts to progress.txt in the folder. If the Gallery gets stuck, the test shows the
    /// last lines of that file, so that the place where it stopped is known.
    /// </summary>
    internal static void Note(string what)
    {
        if (_progress is not null)
        {
            File.AppendAllText(_progress, $"{DateTime.UtcNow:HH:mm:ss} {what}{Environment.NewLine}");
        }
    }

    /// <summary>Runs one check, noting its name first, and keeps its problems.</summary>
    internal static List<string> Noted(string what, Func<IEnumerable<string>> check)
    {
        Note(what);
        Watchdog.Begin(what);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var found = new List<string>(check());
        Note($"{what} took {watch.Elapsed.TotalSeconds:0.0} seconds");
        return found;
    }

    public static int Run(ThemeService themes, string folder)
    {
        var problems = new List<string>();
        Directory.CreateDirectory(folder);
        _progress = Path.Combine(folder, "progress.txt");
        Watchdog.Start(folder);

        try
        {
            Directory.CreateDirectory(folder);

            // Shown far off the screen: keys and the cursor only work in a real window.
            var window = new MainWindow(themes)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -20000,
                Top = -20000,
                ShowInTaskbar = false,
            };
            window.Show();
            window.UpdateLayout();
            var page = (Controls)window.FindName("Page");

            foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
            {
                themes.Apply(theme);
                window.UpdateLayout();

                // The pictures must be a clean pair: not scrolled, and no control in use (BUG-042).
                if (page.Parent is ScrollViewer { VerticalOffset: not 0 } || page.IsKeyboardFocusWithin)
                {
                    problems.Add($"{theme}: the page was scrolled or in use when pictured");
                }

                foreach (var (name, scale) in new[] { ("100", 1.0), ("125", 1.25) })
                {
                    Save(page, scale, Path.Combine(folder, $"gallery-{theme}-{name}.png"));
                }

                problems.AddRange(Cut(page).Select(p => $"{theme}: {p}"));
            }

            // Opening moves the cursor and may scroll, so it comes after all the page pictures.
            foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
            {
                themes.Apply(theme);
                window.UpdateLayout();
                problems.AddRange(Opened(page, folder, theme));
            }

            problems.AddRange(Noted("CheckKeyboard", () => CheckKeyboard(window, page)));
            problems.AddRange(Noted("Behaviour", () => Behaviour(page)));
            problems.AddRange(Noted("MoneyBoxCheck.Run", () => MoneyBoxCheck.Run(page)));
            window.Close();
            problems.AddRange(Noted("PageCheck.Run", () => PageCheck.Run(themes, folder)));
            problems.AddRange(Noted("HomeCheck.Run", () => HomeCheck.Run(themes, folder)));
            problems.AddRange(Noted("ShellCheck.Run", () => ShellCheck.Run(themes, folder)));
            problems.AddRange(Noted("SettingsCheck.Run", () => SettingsCheck.Run(themes, folder)));
            problems.AddRange(Noted("DiscountCheck.Run", () => DiscountCheck.Run(themes, folder)));
            problems.AddRange(Noted("PhotoCheck.Run", () => PhotoCheck.Run()));
            problems.AddRange(Noted("BackupCheck.Run", () => BackupCheck.Run(themes, folder)));
            problems.AddRange(Noted("SetupCheck.Run", () => SetupCheck.Run(themes, folder)));
        }
        catch (Exception error)
        {
            problems.Add(error.ToString());
        }

        Watchdog.Stop();
        problems.AddRange(Watchdog.Problems);
        problems.AddRange(PictureProblems);
        problems.AddRange(SamePictures());
        File.WriteAllLines(Path.Combine(folder, "report.txt"), problems.Distinct());
        return problems.Count == 0 ? 0 : 1;
    }

    internal static void Save(FrameworkElement view, double scale, string file)
    {
        // The window of the test PC may be smaller than the content, and the part outside is then clipped by the layout (BUG-733): the
        // picture is drawn from the parts of the content instead, which are not clipped.
        var clipped = LayoutInformation.GetLayoutClip(view) is { } clip
            && (clip.Bounds.Width + 0.5 < view.RenderSize.Width || clip.Bounds.Height + 0.5 < view.RenderSize.Height);

        // The content of a window that does not start at 0 (a dialog has a margin of 16) is drawn by Render at its place in the window,
        // so the picture holds that margin too (BUG-764).
        var start = Window.GetWindow(view) is { } window && ReferenceEquals(window.Content, view) ? VisualTreeHelper.GetOffset(view) : default;
        var name = Path.GetFileName(file);
        var behind = Window.GetWindow(view) is { } owner && ReferenceEquals(owner.Content, view) ? owner.Background : null;

        RenderTargetBitmap Picture(Visual drawing)
        {
            var one = new RenderTargetBitmap(
                (int)Math.Round((view.ActualWidth + start.X) * scale), (int)Math.Round((view.ActualHeight + start.Y) * scale),
                96 * scale, 96 * scale, PixelFormats.Pbgra32);

            // What the window shows behind its content (the content of a window is drawn on the background of the window).
            if (behind is not null)
            {
                var floor = new DrawingVisual();

                using (var context = floor.RenderOpen())
                {
                    context.DrawRectangle(behind, null, new Rect(0, 0, view.ActualWidth + start.X, view.ActualHeight + start.Y));
                }

                one.Render(floor);
            }

            one.Render(drawing);
            return one;
        }

        RenderTargetBitmap picture;

        if (clipped)
        {
            picture = Picture(Unclipped(view, start));
            EmptySide(name, picture);
        }
        else
        {
            picture = Picture(view);

            // BUG-766: a window that fits the screen is drawn both ways, as it is and from its parts. Where the two are not the same, the
            // way that the pictures of a small screen are drawn is wrong, and so are all of them.
            var parts = Picture(Unclipped(view, start));

            if (Differ(picture, parts) is { } where)
            {
                PictureProblems.Add(
                    $"{name}: drawn from its parts, the picture differs from the picture of the window ({where}; the view is a {view.GetType().Name}, "
                    + $"its offset {start.X:0.#},{start.Y:0.#}, its effect {view.Effect?.GetType().Name ?? "none"}, its opacity {view.Opacity:0.##})");
            }
        }

        Remember(file, picture);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(picture));
        using var stream = File.Create(file);
        png.Save(stream);
    }

    // Where the pixels are not alike (a colour more than 8 away): their share and the box around them, or null where they are not more than a thousandth.
    private static string? Differ(RenderTargetBitmap one, RenderTargetBitmap other)
    {
        if (one.PixelWidth != other.PixelWidth || one.PixelHeight != other.PixelHeight)
        {
            return $"the sizes differ, {one.PixelWidth}x{one.PixelHeight} and {other.PixelWidth}x{other.PixelHeight}";
        }

        var first = new byte[one.PixelWidth * one.PixelHeight * 4];
        var second = new byte[first.Length];
        one.CopyPixels(first, one.PixelWidth * 4, 0);
        other.CopyPixels(second, other.PixelWidth * 4, 0);
        int different = 0, left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;

        for (var at = 0; at < first.Length; at += 4)
        {
            if (Math.Abs(first[at] - second[at]) > 8 || Math.Abs(first[at + 1] - second[at + 1]) > 8
                || Math.Abs(first[at + 2] - second[at + 2]) > 8 || Math.Abs(first[at + 3] - second[at + 3]) > 8)
            {
                different++;
                var x = at / 4 % one.PixelWidth;
                var y = at / 4 / one.PixelWidth;
                left = Math.Min(left, x);
                right = Math.Max(right, x);
                top = Math.Min(top, y);
                bottom = Math.Max(bottom, y);
            }
        }

        var share = different / (double)(first.Length / 4);
        return share > 0.001 ? $"{share:P1} of it, in x {left} to {right} and y {top} to {bottom} of {one.PixelWidth}x{one.PixelHeight}" : null;
    }

    // A picture drawn from the parts of a window that the screen holds smaller: its right and bottom side is not empty (DEC-158).
    private static void EmptySide(string name, RenderTargetBitmap picture)
    {
        if (picture.PixelWidth <= 8 || picture.PixelHeight <= 8)
        {
            return;
        }

        var pixels = new byte[picture.PixelWidth * picture.PixelHeight * 4];
        picture.CopyPixels(pixels, picture.PixelWidth * 4, 0);

        bool Empty(int x, int y, int width, int height)
        {
            for (var row = y; row < y + height; row++)
            {
                for (var column = x; column < x + width; column++)
                {
                    if (pixels[(row * picture.PixelWidth + column) * 4 + 3] != 0)
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        if (Empty(picture.PixelWidth - 4, 0, 4, picture.PixelHeight))
        {
            PictureProblems.Add($"{name}: the picture is not whole, its right side is empty");
        }

        if (Empty(0, picture.PixelHeight - 4, picture.PixelWidth, 4))
        {
            PictureProblems.Add($"{name}: the picture is not whole, its bottom side is empty");
        }
    }

    // A drawing that has the effect and the opacity of the view that it stands for.
    private sealed class Drawn : DrawingVisual
    {
        public Drawn(System.Windows.Media.Effects.Effect? effect, double opacity)
        {
            VisualEffect = effect;
            VisualOpacity = opacity;
        }
    }

    // The content as it is laid out: the own background of the view, and each of its parts at its place. The clip is on the view only.
    private static DrawingVisual Unclipped(FrameworkElement view, Vector start)
    {
        var drawing = new Drawn(view.Effect, view.Opacity);

        using (var context = drawing.RenderOpen())
        {
            context.PushTransform(new TranslateTransform(start.X, start.Y));

            if (view is Border frame)
            {
                // The own look of a border: its line, then its background inside the line.
                var outer = new Rect(view.RenderSize);
                var line = frame.BorderThickness;
                var inner = new Rect(outer.X + line.Left, outer.Y + line.Top, Math.Max(0, outer.Width - line.Left - line.Right), Math.Max(0, outer.Height - line.Top - line.Bottom));
                var radius = frame.CornerRadius;
                var around = new RectangleGeometry(outer, radius.TopLeft, radius.TopLeft);
                var inside = new RectangleGeometry(inner, Math.Max(0, radius.TopLeft - line.Left), Math.Max(0, radius.TopLeft - line.Left));

                if (frame.BorderBrush is not null && (line.Left > 0 || line.Top > 0 || line.Right > 0 || line.Bottom > 0))
                {
                    context.DrawGeometry(frame.BorderBrush, null, new CombinedGeometry(GeometryCombineMode.Exclude, around, inside));
                }

                if (frame.Background is not null)
                {
                    context.DrawGeometry(frame.Background, null, inside);
                }
            }
            else
            {
                var back = view switch
                {
                    Panel panel => panel.Background,
                    Control control => control.Background,
                    _ => null,
                };

                if (back is not null)
                {
                    context.DrawRectangle(back, null, new Rect(view.RenderSize));
                }
            }

            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(view); i++)
            {
                if (VisualTreeHelper.GetChild(view, i) is not UIElement { Visibility: Visibility.Visible } part)
                {
                    continue;
                }

                var offset = VisualTreeHelper.GetOffset(part);
                context.PushTransform(new TranslateTransform(offset.X, offset.Y));

                if (VisualTreeHelper.GetTransform(part) is { } transform)
                {
                    context.PushTransform(transform);
                }

                // A brush with an absolute view box holds the part at its place in the view already (BUG-762), so the view box starts at
                // the offset of the part, and the picture of it is put at 0 by the push above.
                // A part has room around it for its shadow and glow (an effect is drawn outside the size of its part, up to 40).
                // A brush makes a picture of its part first, and a tall part (the page of controls is 2292 high) is made smaller and
                // blurred by the limit of that picture, so the room is drawn in bands of not more than 800.
                var room = new Rect(-Around, -Around, part.RenderSize.Width + 2 * Around, part.RenderSize.Height + 2 * Around);

                for (var top = room.Top; top < room.Bottom; top += Band)
                {
                    for (var left = room.Left; left < room.Right; left += Band)
                    {
                        var piece = new Rect(left, top, Math.Min(Band, room.Right - left), Math.Min(Band, room.Bottom - top));
                        context.DrawRectangle(
                            new VisualBrush(part)
                            {
                                Stretch = Stretch.None,
                                AlignmentX = AlignmentX.Left,
                                AlignmentY = AlignmentY.Top,
                                ViewboxUnits = BrushMappingMode.Absolute,
                                Viewbox = new Rect(offset.X + piece.X, offset.Y + piece.Y, piece.Width, piece.Height),
                                ViewportUnits = BrushMappingMode.Absolute,
                                Viewport = piece,
                            },
                            null,
                            piece);
                    }
                }

                if (VisualTreeHelper.GetTransform(part) is not null)
                {
                    context.Pop();
                }

                context.Pop();
            }

            context.Pop();
        }

        return drawing;
    }

    // BUG-733: two pictures with different names that are the same show that a look or a scroll place did not take, and fail the run, so that
    // no picture is left to be found by eye. (A picture of a window that the screen holds smaller than its content is drawn from the parts of
    // the content, so it is whole by its making; its transparent sides are the window's own, as in a picture of a window that fits.)
    private static void Remember(string file, RenderTargetBitmap picture)
    {
        var name = Path.GetFileName(file);
        var pixels = new byte[picture.PixelWidth * picture.PixelHeight * 4];
        picture.CopyPixels(pixels, picture.PixelWidth * 4, 0);

        Pictured[name] = $"{picture.PixelWidth}x{picture.PixelHeight} {Convert.ToHexString(SHA256.HashData(pixels))}";
    }

    private static IEnumerable<string> SamePictures()
    {
        foreach (var same in Pictured.GroupBy(one => one.Value, one => one.Key).Where(group => group.Count() > 1))
        {
            yield return $"These pictures are the same, so one of them does not show what its name says: {string.Join(", ", same.Order())}";
        }
    }

    // The open list and the open calendar sit in pop-ups, so they get pictures of their own.
    private static IEnumerable<string> Opened(FrameworkElement page, string folder, AppTheme theme)
    {
        var list = Elements(page).OfType<ComboBox>().First(c => c.IsEnabled);
        list.IsDropDownOpen = true;

        if (!SavePopup(list, Path.Combine(folder, $"gallery-{theme}-open-list.png")))
        {
            yield return $"{theme}: the list does not open";
        }

        list.IsDropDownOpen = false;

        var date = Elements(page).OfType<DatePicker>().First(d => d.IsEnabled);
        date.IsDropDownOpen = true;

        if (!SavePopup(date, Path.Combine(folder, $"gallery-{theme}-open-calendar.png")))
        {
            yield return $"{theme}: the calendar does not open";
        }

        date.IsDropDownOpen = false;
    }

    private static bool SavePopup(Control control, string file)
    {
        control.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

        if (control.Template.FindName("PART_Popup", control) is not Popup { Child: FrameworkElement child })
        {
            return false;
        }

        child.UpdateLayout();

        if (child.ActualWidth < 100 || child.ActualHeight < 60)
        {
            return false;
        }

        var drawing = new DrawingVisual();

        using (var context = drawing.RenderOpen())
        {
            context.DrawRectangle(new VisualBrush(child), null, new Rect(0, 0, child.ActualWidth, child.ActualHeight));
        }

        var picture = new RenderTargetBitmap(
            (int)Math.Ceiling(child.ActualWidth), (int)Math.Ceiling(child.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        picture.Render(drawing);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(picture));
        using var stream = File.Create(file);
        png.Save(stream);
        return true;
    }

    // Walks the whole page with Tab. Every enabled control must be reached and must show where the cursor is.
    private static IEnumerable<string> CheckKeyboard(Window window, FrameworkElement page)
    {
        var wanted = Elements(page)
            .Where(e => e is ButtonBase or TextBox or PasswordBox or ComboBox or ListBoxItem)
            .Where(e => e.IsEnabled && e.Focusable && !Inside<DatePicker>(e) && !Inside<Calendar>(e)
                && !Inside<ComboBox>(e) && !Inside<ScrollBar>(e) && !Inside<SegmentedChoice>(e))
            .ToHashSet();
        var reached = new HashSet<FrameworkElement>();

        ((UIElement)window.FindName("ThemeButton")).Focus();

        for (var step = 0; step < 500; step++)
        {
            if (Keyboard.FocusedElement is not FrameworkElement focused || !focused.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)))
            {
                break;
            }

            if (Keyboard.FocusedElement is not FrameworkElement now || !reached.Add(now))
            {
                break;
            }

            // Text, password and list boxes draw their own 2-wide border. All others need a focus outline.
            var drawsOwn = now is TextBox or PasswordBox or ComboBox;

            if (!drawsOwn && now.FocusVisualStyle is null)
            {
                yield return $"{now.GetType().Name} has no focus outline";
            }
        }

        foreach (var missed in wanted.Where(w => !reached.Contains(w)))
        {
            yield return $"Tab does not reach {missed.GetType().Name} {(missed as ContentControl)?.Content}";
        }

        if (!reached.OfType<ListBoxItem>().Any())
        {
            yield return "Tab does not reach the payment choice";
        }

        if (!reached.Any(Inside<DatePicker>))
        {
            yield return "Tab does not reach a date box";
        }
    }

    private static IEnumerable<string> Behaviour(FrameworkElement page)
    {
        var paidBy = (SegmentedChoice)page.FindName("PaidBy");
        var first = (ListBoxItem)paidBy.ItemContainerGenerator.ContainerFromIndex(0);
        first.Focus();
        first.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(first), 0, Key.Right)
        {
            RoutedEvent = Keyboard.KeyDownEvent,
        });

        if (paidBy.SelectedIndex != 1)
        {
            yield return $"Right arrow left the payment choice on {paidBy.SelectedIndex}";
        }

        var rows = Enumerable.Range(0, paidBy.Items.Count)
            .Select(i => ((ListBoxItem)paidBy.ItemContainerGenerator.ContainerFromIndex(i)).TranslatePoint(default, page).Y)
            .Distinct()
            .Count();

        if (rows != 1)
        {
            yield return $"The payment choice is on {rows} rows";
        }

        // BUG-041: taking the choice away leaves it chosen.
        var chosen = (ListBoxItem)paidBy.ItemContainerGenerator.ContainerFromIndex(1);
        chosen.IsSelected = false;

        if (paidBy.SelectedIndex != 1)
        {
            yield return $"The payment choice could be cleared, to {paidBy.SelectedIndex}";
        }

        // BUG-040: Hindi letters need a line at least 1.5 times the size.
        var hindi = Elements(page).OfType<TextBox>().First(t => t.Text.StartsWith("श्रीमती", StringComparison.Ordinal));
        var text = Elements(hindi).Single(e => e.GetType().Name == "TextBoxView");

        if (text.ActualHeight < 22)
        {
            yield return $"The Hindi text box gives its text only {text.ActualHeight:0} of height";
        }

        var date = Elements(page).OfType<DatePicker>().First(d => d.IsEnabled);
        var box = Elements(date).OfType<DatePickerTextBox>().Single();

        if (box.Text != "24/12/2026")
        {
            yield return $"The date box shows {box.Text}";
        }

        date.Text = "01/02/2027";

        if (date.SelectedDate != new DateTime(2027, 2, 1))
        {
            yield return $"Typing 01/02/2027 chose {date.SelectedDate:yyyy-MM-dd}";
        }

        date.Text = "soon";
        var field = (FieldLabel)date.Parent;

        if (field.ShownError.Length == 0 || !FieldLabel.GetHasError(date))
        {
            yield return "A wrong date shows no error";
        }

        // BUG-039: the old date is back, and coming back to it must clear the message.
        var elsewhere = Elements(page).OfType<Button>().First(b => b.IsEnabled);

        foreach (var (start, typed) in new (DateTime?, string?)[] { (new DateTime(2026, 12, 24), "24/12/2026"), (null, null) })
        {
            date.SelectedDate = start;
            var input = Elements(date).OfType<DatePickerTextBox>().Single();
            input.Focus();
            input.Text = "soon";
            elsewhere.Focus();

            if (field.ShownError.Length == 0)
            {
                yield return "Leaving a wrong date shows no error";
            }

            input.Focus();

            if (typed is not null)
            {
                input.Text = typed;
            }

            elsewhere.Focus();

            if (field.ShownError.Length != 0)
            {
                yield return $"The date error stays after {typed ?? "an empty box"}";
            }
        }
    }

    /// <summary>
    /// Issue 235: the total row of a list table shows every amount whole (never "₹1,07,19,..."), and every
    /// amount lies inside the table. Nothing is said for a table that shows no total row.
    /// </summary>
    internal static IEnumerable<string> TotalRowProblems(FrameworkElement view)
    {
        foreach (var table in Elements(view).OfType<ListTable>().Where(table => table.IsVisible))
        {
            var row = Elements(table).OfType<StackPanel>().FirstOrDefault(panel => panel.Name == "PART_Totals");

            if (row is null || !row.IsVisible)
            {
                continue;
            }

            foreach (var cell in row.Children.OfType<TextBlock>().Where(cell => cell.Text.Length > 0))
            {
                var whole = new TextBlock
                {
                    Text = cell.Text, FontFamily = cell.FontFamily, FontSize = cell.FontSize, FontWeight = cell.FontWeight,
                    Padding = cell.Padding,
                };
                whole.SetResourceReference(FrameworkElement.StyleProperty, "CellNumber");
                whole.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

                if (whole.DesiredSize.Width > cell.ActualWidth + 0.5)
                {
                    yield return $"The total \"{cell.Text}\" is cut short: it needs {whole.DesiredSize.Width:0} and has {cell.ActualWidth:0}";
                }

                var right = cell.TranslatePoint(new Point(cell.ActualWidth, 0), table).X;

                if (right > table.ActualWidth + 0.5)
                {
                    yield return $"The total \"{cell.Text}\" is out of the table by {right - table.ActualWidth:0}";
                }

                // BUG-705: a side panel does not lie over the total either.
                foreach (var drawer in Elements(view).OfType<Drawer>().Where(drawer => drawer.IsOpen && drawer.IsVisible))
                {
                    var beyond = cell.TranslatePoint(new Point(cell.ActualWidth, 0), drawer).X;

                    if (beyond > 0.5)
                    {
                        yield return $"The side panel lies over the total \"{cell.Text}\" by {beyond:0}";
                    }
                }
            }
        }
    }

    // Issue 258 (BUG-749, BUG-751): the tabs of a real page do not touch. On one row there are 8 between two tabs, between rows 6. Every
    // tab strip in the view is measured, and "rows" is told on how many rows the tabs of each are.
    internal static IEnumerable<string> TabsApart(FrameworkElement view, string name, Action<int>? rows = null)
    {
        foreach (var strip in Elements(view).OfType<SegmentedChoice>().Where(one => one.IsTabStrip && one.IsVisible))
        {
            var tabs = strip.Items.Cast<object>()
                .Select(item => strip.ItemContainerGenerator.ContainerFromItem(item) as ListBoxItem)
                .Where(tab => tab is { IsVisible: true })
                .Select(tab => new Rect(tab!.TranslatePoint(default, view), tab.RenderSize))
                .ToList();
            rows?.Invoke(tabs.Select(one => Math.Round(one.Top)).Distinct().Count());

            for (var i = 0; i < tabs.Count; i++)
            {
                for (var j = i + 1; j < tabs.Count; j++)
                {
                    var (a, b) = (tabs[i], tabs[j]);
                    var across = Math.Max(b.Left - a.Right, a.Left - b.Right);
                    var down = Math.Max(b.Top - a.Bottom, a.Top - b.Bottom);

                    // Tabs on one row overlap in height: then 8 between them. Otherwise they are on rows, and 6 between those.
                    if (down < 0 ? across < 7.5 : down < 5.5)
                    {
                        yield return $"{name}: tab {i + 1} and tab {j + 1} of {strip.Name} touch ({across:0} across, {down:0} down)";
                    }
                }
            }
        }
    }

    // WPF gives an element a layout clip when it did not get the room it asked for.
    // BUG-737: a month in a list ("September 2026") is a name, and is never shortened with dots.
    internal static IEnumerable<string> MonthsCut(FrameworkElement view)
    {
        foreach (var cell in Elements(view).OfType<TextBlock>().Where(one => one.IsVisible && System.Text.RegularExpressions.Regex.IsMatch(one.Text, @"^[A-Z][a-z]+ \d{4}$")))
        {
            var shown = cell.ActualWidth;
            cell.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var wanted = cell.DesiredSize.Width;
            cell.InvalidateMeasure();

            if (wanted > shown + 0.5)
            {
                yield return $"\"{cell.Text}\" is shortened ({shown:0} of {wanted:0} wide)";
            }
        }
    }

    // The wheel test scrolls pages to the top. The places are put back, so that a picture taken after it shows what it was meant to (BUG-733).
    internal static IEnumerable<string> Cut(FrameworkElement view)
    {
        var places = Elements(view).Concat(Ancestors(view).OfType<FrameworkElement>()).OfType<ScrollViewer>().Distinct()
            .Select(scroll => (scroll, scroll.HorizontalOffset, scroll.VerticalOffset)).ToList();

        try
        {
            foreach (var problem in CutWhole(view))
            {
                yield return problem;
            }
        }
        finally
        {
            foreach (var (scroll, across, down) in places)
            {
                scroll.ScrollToHorizontalOffset(across);
                scroll.ScrollToVerticalOffset(down);
                scroll.UpdateLayout();
            }
        }
    }

    private static IEnumerable<string> CutWhole(FrameworkElement view)
    {
        foreach (var problem in Unreadable(view))
        {
            yield return problem;
        }

        foreach (var problem in SegmentsCut(view))
        {
            yield return problem;
        }

        foreach (var problem in WheelProblems(view, "Wheel"))
        {
            yield return problem;
        }

        foreach (var element in Elements(view))
        {
            if (element is ScrollContentPresenter or ScrollViewer or ScrollBar or Track or Thumb or RepeatButton
                || Inside<TextBox>(element) || Inside<DatePickerTextBox>(element))
            {
                continue;
            }

            var clip = LayoutInformation.GetLayoutClip(element);

            if (clip is not null
                && (clip.Bounds.Width + 0.5 < element.RenderSize.Width || clip.Bounds.Height + 0.5 < element.RenderSize.Height))
            {
                // A long name in a list box is cut with "..." on purpose.
                if (element is TextBlock { TextTrimming: not TextTrimming.None })
                {
                    continue;
                }

                var text = element is TextBlock block ? $" \"{block.Text}\"" : "";
                // The name and the sizes say which one, as a Windows check gives only this line.
                var name = element.Name.Length > 0 ? $" {element.Name}" : "";
                var within = (VisualTreeHelper.GetParent(element) as FrameworkElement)?.GetType().Name;
                yield return $"{element.GetType().Name}{name}{text} is cut off"
                    + $" ({element.RenderSize.Width:0}x{element.RenderSize.Height:0} shown as "
                    + $"{clip.Bounds.Width:0}x{clip.Bounds.Height:0} from {clip.Bounds.X:0},{clip.Bounds.Y:0}, in a {within})";
            }
        }
    }

    // BUG-680: a row of buttons wider than its panel is clipped without a layout clip, so each button is measured against the room.
    // The row of a staff member (Details, Leave, Salary, Advances, Payslips) lost its right edge and corners in a 480 wide drawer.
    private static IEnumerable<string> SegmentsCut(FrameworkElement view)
    {
        foreach (var row in Elements(view).OfType<SegmentedChoice>().Where(row => row.IsVisible && row.ActualWidth > 0))
        {
            if (VisualTreeHelper.GetParent(row) is not FrameworkElement room)
            {
                continue;
            }

            foreach (var item in row.Items.Cast<object>().Select(row.ItemContainerGenerator.ContainerFromItem).OfType<FrameworkElement>())
            {
                var corner = item.TranslatePoint(new Point(item.ActualWidth, item.ActualHeight), room);
                var start = item.TranslatePoint(new Point(0, 0), room);
                var roomWidth = room.ActualWidth;

                // The text must fit its button too, or it would be pushed to one side.
                var text = Elements(item).OfType<TextBlock>().FirstOrDefault();
                var cut = corner.X > roomWidth + 0.5 || start.X < -0.5
                    || (text is not null && text.ActualWidth > item.ActualWidth - 2);

                if (cut)
                {
                    yield return $"The button \"{text?.Text ?? item.ToString()}\" of a row of buttons is cut off: it ends at {corner.X:0} in {roomWidth:0}";
                }
            }
        }
    }

    // A wheel or touchpad scroll with the pointer over a closed list, a date box, a text box, a table, plain text or an empty part of a
    // page must scroll the page. WPF sends the wheel to the element under the pointer first (tunnelling), then up (bubbling), as this
    // does, from the deepest part of the element, as a real pointer is over its inside. When the page is shorter than its window it is
    // made taller for a moment, so that every page is tested, whatever its size.
    internal static IEnumerable<string> WheelProblems(FrameworkElement area, string where)
    {
        var targets = new List<(string Kind, FrameworkElement Element)>();

        foreach (var kind in new (string, Func<FrameworkElement, bool>)[]
        {
            ("a closed list", one => one is ComboBox { IsDropDownOpen: false }),
            ("a date box", one => one is DatePickerTextBox),
            ("a text box", one => one is TextBox and not DatePickerTextBox && !Inside<ComboBox>(one)),
            ("a table", one => one is DataGrid),
            ("plain text", one => one is TextBlock && !Inside<ComboBox>(one) && !Inside<DatePicker>(one) && !Inside<Button>(one) && !Inside<DataGrid>(one)),
            ("a part of the page with nothing on it", one => one is Panel { Background: null } && one.ActualWidth > 20 && one.ActualHeight > 5),
        })
        {
            if (Elements(area).FirstOrDefault(one => one.IsVisible && one.ActualWidth > 0 && kind.Item2(one)) is { } found)
            {
                targets.Add((kind.Item1, found));
            }
        }

        foreach (var (kind, target) in targets)
        {
            var scrollers = Ancestors(target).OfType<ScrollViewer>().ToList();
            var scroll = scrollers.FirstOrDefault(one => one.ScrollableHeight > 1);
            FrameworkElement? padded = null;
            var before = default(Thickness);

            if (scroll is null)
            {
                scroll = scrollers.LastOrDefault();

                if (scroll?.Content is not FrameworkElement content)
                {
                    continue;
                }

                (padded, before) = (content, content.Margin);
                content.Margin = new Thickness(before.Left, before.Top, before.Right, before.Bottom + 1500);
                scroll.UpdateLayout();
            }

            scroll.ScrollToVerticalOffset(0);
            scroll.UpdateLayout();
            // A pointer over the empty part of a page is over the panel itself, not over what is inside it (which may scroll by itself).
            var inside = target is Panel ? target : Deepest(target);
            var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120) { RoutedEvent = UIElement.PreviewMouseWheelEvent };
            inside.RaiseEvent(wheel);

            if (!wheel.Handled)
            {
                inside.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120) { RoutedEvent = UIElement.MouseWheelEvent });
            }

            scroll.UpdateLayout();
            var moved = scroll.VerticalOffset >= 1;
            scroll.ScrollToVerticalOffset(0);

            if (!moved)
            {
                yield return $"{where}: the wheel over {kind} ({target.GetType().Name}) does not scroll the page";
            }

            if (padded is not null)
            {
                padded.Margin = before;
                scroll?.UpdateLayout();
            }
        }
    }

    // BUG-701: with a list open, a wheel step that reaches it leaves the page where it is, and the choice as it is. This is done in a small window of
    // its own, because opening a list takes the keyboard, and a page that saves when a box loses it would change under the other checks.
    internal static IEnumerable<string> OpenListWheelProblems(string where)
    {
        var list = new ComboBox { ItemsSource = new[] { "A", "B", "C" }, SelectedIndex = 1, Width = 120 };
        var panel = new StackPanel();
        panel.Children.Add(list);
        panel.Children.Add(new Border { Height = 3000 });
        var scroll = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var window = new Window
        {
            Content = scroll, Width = 300, Height = 300, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000,
            ShowInTaskbar = false,
        };
        window.Show();
        window.UpdateLayout();
        list.IsDropDownOpen = true;
        window.UpdateLayout();
        list.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120) { RoutedEvent = UIElement.PreviewMouseWheelEvent });
        window.UpdateLayout();
        var (moved, choice) = (scroll.VerticalOffset, list.SelectedIndex);
        list.IsDropDownOpen = false;

        // The same step over the closed list moves the page, so the open case above is not passing because nothing can scroll.
        list.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120) { RoutedEvent = UIElement.PreviewMouseWheelEvent });
        window.UpdateLayout();
        var closed = scroll.VerticalOffset;
        window.Close();

        if (moved > 0.5 || choice != 1)
        {
            yield return $"{where}: a wheel step over an open list moved the page to {moved:0} and the choice to {choice}";
        }

        if (closed < 1)
        {
            yield return $"{where}: the wheel over a closed list does not scroll the page in the small window of the check";
        }
    }

    // BUG-699: a table that scrolls by pixels (ScrollUnit.Pixel) must move lines x 16 pixels for a notch, as a page does, and small steps add up
    // to the same. The table is made short for a moment, so that it has rows to scroll, whatever the file has.
    internal static IEnumerable<string> TableSpeedProblems(DataGrid table, string where)
    {
        var lines = SystemParameters.WheelScrollLines;

        if (lines < 0 || VirtualizingPanel.GetScrollUnit(table) != ScrollUnit.Pixel)
        {
            yield break;
        }

        var before = table.MaxHeight;
        table.MaxHeight = 80;
        table.UpdateLayout();
        var scroll = table.Template?.FindName("DG_ScrollViewer", table) as ScrollViewer;
        var cell = Elements(table).OfType<DataGridCell>().FirstOrDefault(one => one.IsVisible);

        if (scroll is null || cell is null || scroll.ScrollableHeight < lines * 16 * 2)
        {
            table.MaxHeight = before;
            yield return $"{where}: the table has too little to scroll for the wheel check ({scroll?.ScrollableHeight:0} of {lines * 32})";
            yield break;
        }

        double Moved(params int[] steps)
        {
            scroll.ScrollToVerticalOffset(0);
            scroll.UpdateLayout();
            var inside = Deepest(cell);

            foreach (var step in steps)
            {
                var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -step) { RoutedEvent = UIElement.PreviewMouseWheelEvent };
                inside.RaiseEvent(wheel);

                if (!wheel.Handled)
                {
                    inside.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -step) { RoutedEvent = UIElement.MouseWheelEvent });
                }
            }

            scroll.UpdateLayout();
            return scroll.VerticalOffset;
        }

        var (notch, small) = (Moved(120), Moved(30, 30, 30, 30));
        scroll.ScrollToVerticalOffset(0);
        table.MaxHeight = before;
        table.UpdateLayout();

        if (Math.Abs(notch - lines * 16) > 0.5 || Math.Abs(small - lines * 16) > 0.5)
        {
            yield return $"{where}: a table that scrolls by pixels moves {notch:0} for one notch and {small:0} for four steps of 30 (it should move {lines * 16} for both)";
        }
    }

    // A touchpad sends many small steps and a mouse a few big ones. The page must move in proportion to the wheel (120 is one notch, which
    // is the "lines to scroll" of Windows, 3 lines of 16 by default), not a whole notch for every step: 4 steps of 30, 12 of 10 and 1 of 120 move
    // the same, and 240 moves twice as far.
    internal static IEnumerable<string> WheelSpeedProblems(FrameworkElement area, string where)
    {
        var text = Elements(area).FirstOrDefault(one => one is TextBlock && one.IsVisible && one.ActualWidth > 0 && !Inside<DataGrid>(one) && !Inside<ComboBox>(one));
        var scroll = text is null ? null : Ancestors(text).OfType<ScrollViewer>().LastOrDefault(one => !one.CanContentScroll);

        if (text is null || scroll?.Content is not FrameworkElement content)
        {
            yield break;
        }

        var before = content.Margin;
        content.Margin = new Thickness(before.Left, before.Top, before.Right, before.Bottom + 3000);
        scroll.UpdateLayout();

        double Moved(params int[] steps)
        {
            scroll.ScrollToVerticalOffset(0);
            scroll.UpdateLayout();
            var inside = Deepest(text);

            foreach (var step in steps)
            {
                var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -step) { RoutedEvent = UIElement.PreviewMouseWheelEvent };
                inside.RaiseEvent(wheel);

                if (!wheel.Handled)
                {
                    inside.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -step) { RoutedEvent = UIElement.MouseWheelEvent });
                }
            }

            scroll.UpdateLayout();
            return scroll.VerticalOffset;
        }

        var notch = Moved(120);
        var (small, tiny, two) = (Moved(30, 30, 30, 30), Moved(Enumerable.Repeat(10, 12).ToArray()), Moved(240));
        content.Margin = before;
        scroll.ScrollToVerticalOffset(0);
        scroll.UpdateLayout();
        var lines = SystemParameters.WheelScrollLines;
        var expected = lines < 0 ? scroll.ViewportHeight : lines * 16;

        if (Math.Abs(notch - expected) > 1 || Math.Abs(small - notch) > 1 || Math.Abs(tiny - notch) > 1 || Math.Abs(two - (2 * notch)) > 1)
        {
            yield return $"{where}: one notch moves {notch:0.#}, four steps of 30 {small:0.#}, twelve of 10 {tiny:0.#}, 240 {two:0.#} (the page should move {expected:0.#} for a notch, in proportion)";
        }
    }

    private static UIElement Deepest(UIElement element)
    {
        var at = element;

        while (VisualTreeHelper.GetChildrenCount(at) > 0 && VisualTreeHelper.GetChild(at, 0) is UIElement inner)
        {
            at = inner;
        }

        return at;
    }

    private static IEnumerable<DependencyObject> Ancestors(DependencyObject element)
    {
        for (var up = VisualTreeHelper.GetParent(element); up is not null; up = VisualTreeHelper.GetParent(up))
        {
            yield return up;
        }
    }

    internal static IEnumerable<FrameworkElement> Elements(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);

            if (child is UIElement { Visibility: not Visibility.Visible })
            {
                continue;
            }

            if (child is FrameworkElement element)
            {
                yield return element;
            }

            foreach (var below in Elements(child))
            {
                yield return below;
            }
        }
    }

    private static bool Inside<T>(DependencyObject element)
    {
        for (var parent = VisualTreeHelper.GetParent(element); parent is not null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is T)
            {
                return true;
            }
        }

        return false;
    }

    // BUG-646, BUG-648: a control the theme does not style keeps the Windows light look, so in Dark the text sits on a white panel and cannot be read.
    // Every text that shows in Dark must reach contrast 3 against what is painted behind it. Paper keeps dark text on white, which passes.
    private static IEnumerable<string> Unreadable(FrameworkElement view)
    {
        if (System.Windows.Application.Current.TryFindResource("Background") is not SolidColorBrush page || Luminance(page.Color) > 0.2)
        {
            yield break;
        }

        foreach (var element in Elements(view))
        {
            if (element is not TextBlock { Text.Length: > 0 } block || !block.IsVisible || block.ActualWidth < 1
                || block.Foreground is not SolidColorBrush ink || Faded(block) || Behind(block) is not { } behind)
            {
                continue;
            }

            var text = Over(ink.Color, behind);
            var ratio = Contrast(text, behind);

            if (ratio < 3.0)
            {
                var chain = new List<string>();

                for (var up = VisualTreeHelper.GetParent(block); up is not null && chain.Count < 5; up = VisualTreeHelper.GetParent(up))
                {
                    chain.Add(up.GetType().Name);
                }

                yield return $"{block.GetType().Name} \"{block.Text}\" is hard to read in Dark: text {Hex(text)} on {Hex(behind)}, contrast {ratio:0.0}, inside {string.Join(" < ", chain)}";
            }
        }
    }

    private static bool Faded(UIElement element)
    {
        for (DependencyObject? up = element; up is not null; up = VisualTreeHelper.GetParent(up))
        {
            if (up is UIElement { Opacity: < 1 })
            {
                return true;
            }
        }

        return false;
    }

    // The colour painted behind a text, or null when it cannot be told (a picture or a gradient).
    private static Color? Behind(FrameworkElement block)
    {
        var layers = new List<Color>();

        for (var up = VisualTreeHelper.GetParent(block); up is not null; up = VisualTreeHelper.GetParent(up))
        {
            var brush = up switch
            {
                Border border => border.Background,
                Panel panel => panel.Background,
                Window window => window.Background,
                _ => null,
            };

            if (brush is null)
            {
                continue;
            }

            if (brush is not SolidColorBrush solid)
            {
                return null;
            }

            if (solid.Color.A == 0)
            {
                continue;
            }

            layers.Add(solid.Color);

            if (solid.Color.A == 255)
            {
                break;
            }
        }

        if (layers.Count == 0 || layers[^1].A != 255)
        {
            return null;
        }

        var result = layers[^1];

        for (var i = layers.Count - 2; i >= 0; i--)
        {
            result = Over(layers[i], result);
        }

        return result;
    }

    private static Color Over(Color top, Color bottom)
    {
        var a = top.A / 255.0;

        return Color.FromRgb(
            (byte)Math.Round(top.R * a + bottom.R * (1 - a)),
            (byte)Math.Round(top.G * a + bottom.G * (1 - a)),
            (byte)Math.Round(top.B * a + bottom.B * (1 - a)));
    }

    private static double Luminance(Color colour)
    {
        static double Part(byte value)
        {
            var c = value / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Part(colour.R) + 0.7152 * Part(colour.G) + 0.0722 * Part(colour.B);
    }

    private static double Contrast(Color one, Color other)
    {
        var a = Luminance(one);
        var b = Luminance(other);

        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private static string Hex(Color colour) => $"#{colour.R:X2}{colour.G:X2}{colour.B:X2}";
}
