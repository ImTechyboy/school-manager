using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SchoolManager.Desktop.Common;

/// <summary>
/// Makes a part exactly as high as the room it has on the page. Then only its own list scrolls, and the
/// table's headings and a drawer's buttons stay in view.
/// </summary>
public static class PageRoom
{
    private const double SmallestHeight = 280;
    private const double RoomBelow = 16;

    public static void Fill(FrameworkElement part)
    {
        ArgumentNullException.ThrowIfNull(part);
        ScrollViewer? scroll = null;

        void OnLayout(object? sender, EventArgs e)
        {
            if (scroll is not { Content: UIElement content } || !part.IsVisible || !content.IsAncestorOf(part))
            {
                return;
            }

            var height = Math.Max(
                SmallestHeight, scroll.ViewportHeight - part.TranslatePoint(default, content).Y - RoomBelow);

            if (double.IsNaN(part.Height) || Math.Abs(part.Height - height) > 1)
            {
                part.Height = height;
            }
        }

        part.Loaded += (_, _) =>
        {
            scroll = Above(part);
            part.LayoutUpdated -= OnLayout;
            part.LayoutUpdated += OnLayout;
        };
        part.Unloaded += (_, _) => part.LayoutUpdated -= OnLayout;
    }

    private static ScrollViewer? Above(DependencyObject from)
    {
        var at = VisualTreeHelper.GetParent(from);

        while (at is not null and not ScrollViewer)
        {
            at = VisualTreeHelper.GetParent(at);
        }

        return at as ScrollViewer;
    }
}
