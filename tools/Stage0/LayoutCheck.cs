using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SchoolManager.Desktop.Theme;

namespace SchoolManager.Stage0;

/// <summary>
/// "--check folder" lays the sample out without showing a window, so the answer does not depend
/// on the size of this PC's screen. It writes pictures for TEST-014 and a report of problems.
/// </summary>
internal static class LayoutCheck
{
    public static int Run(ThemeService themes, string folder)
    {
        var problems = new List<string>();

        try
        {
            Directory.CreateDirectory(folder);
            var sample = new CollectFeeSample(themes);

            // A theme change reaches only what sits in a window. This one is never shown.
            _ = new Window { Content = sample };

            // The same screen at 125% (about 1093x566 units above the taskbar), the smallest window,
            // then 1366x720, which also shows that the sidebar opens again (DEC-20).
            // The same view is kept while the theme changes, as it is when a person clicks Dark.
            foreach (var (name, width, height, scale, sidebar, button) in new[]
            {
                ("125", 1093.0, 566.0, 1.25, 56, 100),
                ("smallest", 1080.0, 560.0, 1.0, 56, 100),
                ("100", 1366.0, 720.0, 1.0, 204, 120),
            })
            {
                foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
                {
                    sample.ShowTheme(theme);
                    Layout(sample, width, height);
                    Save(sample, width, height, scale, Path.Combine(folder, $"collect-fee-{theme}-{name}.png"));

                    var where = $"{theme}, {name}";
                    var found = ((FrameworkElement)sample.FindName("Sidebar")).ActualWidth;

                    if (Math.Abs(found - sidebar) > 1)
                    {
                        problems.Add($"{where}: the sidebar is {found:0} wide, not {sidebar}");
                    }

                    problems.AddRange(Cut(sample).Select(p => $"{where}: {p}"));
                    problems.AddRange(Buttons(sample, button).Select(p => $"{where}: {p}"));
                    problems.AddRange(Colours(sample, theme).Select(p => $"{where}: {p}"));
                    problems.AddRange(Fonts(sample).Select(p => $"{where}: {p}"));

                    var main = (ScrollViewer)sample.FindName("MainArea");

                    if (name == "100" && main.ScrollableHeight > 0)
                    {
                        problems.Add($"{where}: the main area is {main.ScrollableHeight:0} too tall");
                    }
                }
            }
        }
        catch (Exception error)
        {
            problems.Add(error.ToString());
        }

        File.WriteAllLines(Path.Combine(folder, "report.txt"), problems.Distinct());
        return problems.Count == 0 ? 0 : 1;
    }

    private static void Layout(FrameworkElement view, double width, double height)
    {
        view.Width = width;
        view.Height = height;
        view.Measure(new Size(width, height));
        view.Arrange(new Rect(0, 0, width, height));
        view.UpdateLayout();
    }

    private static void Save(Visual view, double width, double height, double scale, string file)
    {
        var picture = new RenderTargetBitmap(
            (int)Math.Round(width * scale), (int)Math.Round(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        picture.Render(view);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(picture));
        using var stream = File.Create(file);
        png.Save(stream);
    }

    private static IEnumerable<FrameworkElement> Elements(DependencyObject root)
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

    // WPF gives an element a layout clip when it did not get the room it asked for.
    private static IEnumerable<string> Cut(FrameworkElement view)
    {
        foreach (var element in Elements(view))
        {
            if (element is ScrollContentPresenter or ScrollViewer or ScrollBar or Track or Thumb or RepeatButton
                || Inside<TextBox>(element) || Inside<ScrollBar>(element))
            {
                continue;
            }

            var clip = LayoutInformation.GetLayoutClip(element);
            var clipped = clip is not null
                && (clip.Bounds.Width + 0.5 < element.RenderSize.Width || clip.Bounds.Height + 0.5 < element.RenderSize.Height);
            var box = element.TransformToAncestor(view).TransformBounds(new Rect(element.RenderSize));
            var outside = !Inside<ScrollViewer>(element) && (box.Right > view.ActualWidth + 0.5 || box.Bottom > view.ActualHeight + 0.5);

            if (clipped || outside)
            {
                var text = element is TextBlock block ? $" \"{block.Text}\"" : "";
                yield return $"{element.GetType().Name}{text} is cut off";
            }
        }
    }

    private static IEnumerable<string> Buttons(FrameworkElement view, int narrowest)
    {
        var choices = Elements((DependencyObject)view.FindName("PaidBy")).OfType<RadioButton>().ToArray();
        var tops = choices.Select(c => c.TranslatePoint(default, view).Y).Distinct().Count();

        if (choices.Length != 5 || tops != 1)
        {
            yield return $"{choices.Length} payment buttons on {tops} rows";
        }

        foreach (var choice in choices.Where(c => c.ActualWidth < narrowest))
        {
            yield return $"the {choice.Content} button is only {choice.ActualWidth:0} wide";
        }
    }

    // Every colour drawn must come from the current theme, so a theme change can leave nothing behind.
    private static IEnumerable<string> Colours(FrameworkElement view, AppTheme theme)
    {
        var allowed = ThemeService.Colours(theme, SystemParameters.HighContrast).Values
            .OfType<SolidColorBrush>()
            .Select(b => b.Color)
            .ToHashSet();

        foreach (var element in Elements(view).Prepend(view))
        {
            foreach (var brush in Brushes(VisualTreeHelper.GetDrawing(element)))
            {
                if (brush is not SolidColorBrush solid || (solid.Color.A != 0 && !allowed.Contains(solid.Color)))
                {
                    yield return $"{element.GetType().Name} draws {brush}, which is not a {theme} colour";
                }
            }
        }
    }

    // Every letter must be drawn with a font from inside the app.
    private static IEnumerable<string> Fonts(FrameworkElement view)
    {
        foreach (var element in Elements(view))
        {
            foreach (var run in Drawings(VisualTreeHelper.GetDrawing(element)).OfType<GlyphRunDrawing>())
            {
                var file = run.GlyphRun.GlyphTypeface.FontUri.ToString();

                // The close, maximise and tick marks are symbols that Inter may not have.
                var symbol = run.GlyphRun.Characters.All(c => c is '✕' or '□' or '✓');

                if (!symbol && !file.Contains("schoolmanager.desktop;component/fonts", StringComparison.OrdinalIgnoreCase))
                {
                    yield return $"\"{new string([.. run.GlyphRun.Characters])}\" is drawn with {file}";
                }
            }
        }
    }

    private static IEnumerable<Drawing> Drawings(Drawing? drawing)
    {
        if (drawing is DrawingGroup group)
        {
            foreach (var child in group.Children.SelectMany(Drawings))
            {
                yield return child;
            }
        }
        else if (drawing is not null)
        {
            yield return drawing;
        }
    }

    private static IEnumerable<Brush> Brushes(Drawing? drawing)
    {
        foreach (var part in Drawings(drawing))
        {
            if (part is GlyphRunDrawing { ForegroundBrush: { } ink })
            {
                yield return ink;
            }
            else if (part is GeometryDrawing shape)
            {
                if (shape.Brush is { } fill)
                {
                    yield return fill;
                }

                if (shape.Pen is { Thickness: > 0, Brush: { } stroke })
                {
                    yield return stroke;
                }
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
}
